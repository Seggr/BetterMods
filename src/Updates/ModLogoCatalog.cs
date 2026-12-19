using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods.Updates
{
    /// <summary>Where one mod's logo thumbnail stands this session.</summary>
    public enum LogoState
    {
        /// <summary>No logo, or one we refuse to show (bad url, decode failure, over-cap). A permanent marker: never refetched.</summary>
        None,

        Loading,
        Loaded
    }

    /// <summary>
    /// The browser's logo thumbnails: a bounded, session-lifetime cache of decoded GL textures, one per
    /// mod id, fetched lazily the first time a visible row asks for one.
    /// <para>
    /// Modelled on <see cref="ModDbListCatalog"/> / <see cref="ModDetailCatalog"/>: all state is
    /// main-thread only, the fetch runs on the pool and posts back, and every change bumps
    /// <see cref="Stamp"/> (which the open browser polls alongside the other catalogs' stamps). The GL
    /// work is strictly main-thread: bytes are fetched and the image is DECODED off-thread
    /// (<see cref="BitmapExternal"/>, Bgra8888/Unpremul), but the texture upload
    /// (<see cref="IRenderAPI.LoadTexture(IBitmap, ref LoadedTexture, bool, int, bool)"/>) and every
    /// <see cref="LoadedTexture.Dispose"/> happen on the main thread.
    /// </para>
    /// <para>
    /// A null url, a disallowed host, a decode failure or an over-cap image is recorded as
    /// <see cref="LogoState.None"/> so the row draws its placeholder and the image is never fetched
    /// again. The cache is bounded (<see cref="Capacity"/>); the least-recently-shown texture is evicted
    /// and disposed to make room. <see cref="Clear"/> disposes everything and resets - wired into the
    /// browser's Refresh and its genuine exit, NOT its transient confirm-screen hops.
    /// </para>
    /// </summary>
    public static class ModLogoCatalog
    {
        private sealed class Entry
        {
            public LogoState State;
            public LoadedTexture Texture;
            public int Width;
            public int Height;
            public long Access;
            public int Generation;
        }

        /// <summary>Most textures kept at once. Logos are small; this bounds GL memory.</summary>
        public const int Capacity = 64;

        /// <summary>Preferred maximum side, in pixels; larger images are uploaded as-is and letterboxed at draw.</summary>
        private const int PreferredSidePx = 512;

        /// <summary>Hard maximum side, in pixels; a larger decoded image is refused.</summary>
        private const int RejectSidePx = 1024;

        private static readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private static int generation;
        private static long accessClock;

        /// <summary>Changes whenever a logo arrives, fails, is evicted, or the cache is cleared.</summary>
        public static int Stamp { get; private set; }

        /// <summary>
        /// The texture for <paramref name="modId"/>, or null when it is loading, has no logo, or failed.
        /// On a first miss for a row with an allowed <paramref name="logoUrl"/>, kicks off the fetch.
        /// Main thread only (called from a row's render). Never throws.
        /// </summary>
        public static LoadedTexture TryGet(ICoreClientAPI capi, string modId, string logoUrl)
        {
            try
            {
                if (capi == null || string.IsNullOrEmpty(modId)) return null;

                if (Entries.TryGetValue(modId, out Entry existing))
                {
                    existing.Access = ++accessClock;
                    return existing.State == LogoState.Loaded ? existing.Texture : null;
                }

                // First sight of this mod id. A url we will not or cannot fetch is a permanent "none".
                if (!ModLogoRules.IsAllowedLogoUrl(logoUrl))
                {
                    Insert(modId, new Entry { State = LogoState.None, Generation = generation, Access = ++accessClock });
                    return null;
                }

                int gen = generation;
                Entry entry = new Entry { State = LogoState.Loading, Generation = gen, Access = ++accessClock };
                Insert(modId, entry);
                Stamp++;

                string url = logoUrl;
                Task.Run(() => FetchDecodeAsync(url))
                    .ContinueWith(task => Post(() => Finish(gen, modId, entry, capi, task)), TaskScheduler.Default);

                return null;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not look up a mod logo: {0}", e.Message);
                return null;
            }
        }

        /// <summary>Forgets and disposes every cached logo ("Refresh" / browser exit). Main thread. Never throws.</summary>
        public static void Clear()
        {
            try
            {
                generation++;
                foreach (Entry entry in Entries.Values) DisposeEntry(entry);
                Entries.Clear();
                Stamp++;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not clear the mod logo cache: {0}", e.Message);
            }
        }

        /// <summary>
        /// Off-thread: fetch the bytes and decode to a <see cref="BitmapExternal"/> (no GL). Returns null
        /// for a fetch failure, an undecodable image, or one outside the size rules; the decoded bitmap
        /// otherwise, for the main thread to upload and then dispose.
        /// </summary>
        private static async Task<BitmapExternal> FetchDecodeAsync(string url)
        {
            byte[] bytes = await ModDbClient.FetchLogoBytesAsync(url, CancellationToken.None).ConfigureAwait(false);
            if (bytes == null || bytes.Length == 0) return null;

            // The byte[] ctor never throws: it falls back to a 1x1 orange bitmap on a decode failure, so
            // a 1x1 result is treated as "could not decode" (a genuine 1x1 logo is not worth showing).
            BitmapExternal bmp = new BitmapExternal(bytes, bytes.Length, BetterModsModSystem.Logger);
            int w = bmp.Width;
            int h = bmp.Height;

            LogoSizeDecision decision = ModLogoRules.DecideDecodedSize(w, h, PreferredSidePx, RejectSidePx);
            if (decision == LogoSizeDecision.Reject || (w == 1 && h == 1))
            {
                try { bmp.Dispose(); } catch (Exception) { }
                return null;
            }

            return bmp;
        }

        /// <summary>Main thread: upload the decoded bitmap, or record a permanent "none" on any failure.</summary>
        private static void Finish(int gen, string modId, Entry entry, ICoreClientAPI capi, Task<BitmapExternal> task)
        {
            BitmapExternal bmp = task.Status == TaskStatus.RanToCompletion ? task.Result : null;

            // Superseded by Clear() or an eviction: the slot is not ours any more, so just drop the image.
            if (gen != generation || !Entries.TryGetValue(modId, out Entry current) || current != entry)
            {
                DisposeBitmap(bmp);
                return;
            }

            Stamp++;

            if (task.IsFaulted || task.IsCanceled || bmp == null)
            {
                if (task.IsFaulted)
                {
                    string reason = task.Exception?.GetBaseException() is ModDbException known ? known.Message : "unexpected error";
                    BetterModsModSystem.Logger?.Warning("[BetterMods] Could not load the logo for {0}: {1}", modId, reason);
                }

                entry.State = LogoState.None;
                return;
            }

            try
            {
                LoadedTexture texture = new LoadedTexture(capi);
                capi.Render.LoadTexture(bmp, ref texture);
                entry.Texture = texture;
                entry.Width = bmp.Width;
                entry.Height = bmp.Height;
                entry.State = LogoState.Loaded;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not upload the logo for {0}: {1}", modId, e.Message);
                entry.State = LogoState.None;
            }
            finally
            {
                DisposeBitmap(bmp);
            }
        }

        /// <summary>Adds <paramref name="entry"/>, first evicting the least-recently-shown entry when full. Main thread.</summary>
        private static void Insert(string modId, Entry entry)
        {
            if (Entries.Count >= Capacity)
            {
                Dictionary<string, long> access = new Dictionary<string, long>(Entries.Count, StringComparer.OrdinalIgnoreCase);
                foreach (KeyValuePair<string, Entry> pair in Entries) access[pair.Key] = pair.Value.Access;

                string victim = ModLogoRules.PickEviction(access, Capacity - 1);
                if (victim != null && Entries.TryGetValue(victim, out Entry evicted))
                {
                    Entries.Remove(victim);
                    DisposeEntry(evicted);
                    Stamp++;
                }
            }

            Entries[modId] = entry;
        }

        /// <summary>Disposes an entry's texture. Main thread (every caller already runs there).</summary>
        private static void DisposeEntry(Entry entry)
        {
            if (entry?.Texture == null) return;
            try { entry.Texture.Dispose(); }
            catch (Exception) { }
            entry.Texture = null;
        }

        private static void DisposeBitmap(BitmapExternal bmp)
        {
            if (bmp == null) return;
            try { bmp.Dispose(); }
            catch (Exception) { }
        }

        /// <summary>
        /// Next frame, main thread. The queue invokes actions bare, so a throw would take the game
        /// down - hence the wrapper.
        /// </summary>
        private static void Post(Action action)
        {
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Finishing a mod logo load failed.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }
    }
}
