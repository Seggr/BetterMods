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
    /// <summary>Where one inline image stands this session (same three states as <see cref="LogoState"/>).</summary>
    public enum ImageState
    {
        /// <summary>No image, or one we refuse to show (bad url, disallowed host, decode failure, over-cap). Permanent: never refetched.</summary>
        None,

        Loading,
        Loaded
    }

    /// <summary>
    /// The browser description's inline images: a bounded, session-lifetime cache of decoded GL textures
    /// keyed by image URL, fetched lazily the first time a visible <c>bmimg</c> component asks for one.
    /// <para>
    /// A near-twin of <see cref="ModLogoCatalog"/>, deliberately a separate catalog so the logo feature
    /// keeps its own CDN-only host-lock and small-thumbnail size rules untouched. The differences are:
    /// the key is the image URL (not a mod id), the host allow-list is the wider two-host
    /// <see cref="ModLogoRules.IsAllowedImageHost"/>, the fetch is <see cref="ModDbClient.FetchImageBytesAsync"/>,
    /// and the accepted size is larger (screenshots are not thumbnails). Everything else - main-thread-only
    /// GL, off-thread fetch/decode, LRU eviction, dispose on evict/<see cref="Clear"/>, the stamp the open
    /// browser polls, and crash-proofing - matches the logo catalog exactly.
    /// </para>
    /// </summary>
    public static class ModImageCatalog
    {
        private sealed class Entry
        {
            public ImageState State;
            public LoadedTexture Texture;
            public int Width;
            public int Height;
            public long Access;
            public int Generation;
        }

        /// <summary>Most textures kept at once. Bounds GL memory for a description with many images.</summary>
        public const int Capacity = 24;

        /// <summary>Preferred maximum side, in pixels; larger images are uploaded as-is and scaled down at draw.</summary>
        private const int PreferredSidePx = 1280;

        /// <summary>Hard maximum side, in pixels; a larger decoded image is refused.</summary>
        private const int RejectSidePx = 4096;

        private static readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private static int generation;
        private static long accessClock;

        /// <summary>Changes whenever an image arrives, fails, is evicted, or the cache is cleared.</summary>
        public static int Stamp { get; private set; }

        /// <summary>
        /// The texture for <paramref name="url"/>, or null when it is loading, is on a disallowed host, or
        /// failed. On a first miss for an allowed-host <paramref name="url"/>, kicks off the fetch. Main
        /// thread only (called from a component's render). Never throws.
        /// </summary>
        public static LoadedTexture TryGet(ICoreClientAPI capi, string url)
        {
            try
            {
                if (capi == null || string.IsNullOrEmpty(url)) return null;

                if (Entries.TryGetValue(url, out Entry existing))
                {
                    existing.Access = ++accessClock;
                    return existing.State == ImageState.Loaded ? existing.Texture : null;
                }

                // First sight of this url. A url we will not or cannot fetch is a permanent "none".
                if (!ModLogoRules.IsAllowedImageHost(url))
                {
                    Insert(url, new Entry { State = ImageState.None, Generation = generation, Access = ++accessClock });
                    return null;
                }

                int gen = generation;
                Entry entry = new Entry { State = ImageState.Loading, Generation = gen, Access = ++accessClock };
                Insert(url, entry);
                Stamp++;

                string captured = url;
                Task.Run(() => FetchDecodeAsync(captured))
                    .ContinueWith(task => Post(() => Finish(gen, captured, entry, capi, task)), TaskScheduler.Default);

                return null;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not look up an inline image: {0}", e.Message);
                return null;
            }
        }

        /// <summary>
        /// The native pixel size of <paramref name="url"/>'s image when it is loaded, for the component to
        /// reserve a correctly-proportioned box. False while loading, on a miss, or when it has no image.
        /// Main thread only. Never throws.
        /// </summary>
        public static bool TryGetSize(string url, out int width, out int height)
        {
            width = 0;
            height = 0;
            try
            {
                if (string.IsNullOrEmpty(url)) return false;
                if (Entries.TryGetValue(url, out Entry entry) && entry.State == ImageState.Loaded && entry.Width > 0 && entry.Height > 0)
                {
                    width = entry.Width;
                    height = entry.Height;
                    return true;
                }
            }
            catch (Exception)
            {
                // Fall through to false.
            }

            return false;
        }

        /// <summary>Forgets and disposes every cached image ("Refresh" / browser exit). Main thread. Never throws.</summary>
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
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not clear the inline image cache: {0}", e.Message);
            }
        }

        /// <summary>
        /// Off-thread: fetch the bytes and decode to a <see cref="BitmapExternal"/> (no GL). Returns null
        /// for a fetch failure, an undecodable image, or one outside the size rules; the decoded bitmap
        /// otherwise, for the main thread to upload and then dispose.
        /// </summary>
        private static async Task<BitmapExternal> FetchDecodeAsync(string url)
        {
            byte[] bytes = await ModDbClient.FetchImageBytesAsync(url, CancellationToken.None).ConfigureAwait(false);
            if (bytes == null || bytes.Length == 0) return null;

            // The byte[] ctor never throws: it falls back to a 1x1 orange bitmap on a decode failure, so
            // a 1x1 result is treated as "could not decode".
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
        private static void Finish(int gen, string url, Entry entry, ICoreClientAPI capi, Task<BitmapExternal> task)
        {
            BitmapExternal bmp = task.Status == TaskStatus.RanToCompletion ? task.Result : null;

            // Superseded by Clear() or an eviction: the slot is not ours any more, so just drop the image.
            if (gen != generation || !Entries.TryGetValue(url, out Entry current) || current != entry)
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
                    BetterModsModSystem.Logger?.Warning("[BetterMods] Could not load an inline image: {0}", reason);
                }

                entry.State = ImageState.None;
                return;
            }

            try
            {
                LoadedTexture texture = new LoadedTexture(capi);
                capi.Render.LoadTexture(bmp, ref texture);
                entry.Texture = texture;
                entry.Width = bmp.Width;
                entry.Height = bmp.Height;
                entry.State = ImageState.Loaded;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not upload an inline image: {0}", e.Message);
                entry.State = ImageState.None;
            }
            finally
            {
                DisposeBitmap(bmp);
            }
        }

        /// <summary>Adds <paramref name="entry"/>, first evicting the least-recently-shown entry when full. Main thread.</summary>
        private static void Insert(string url, Entry entry)
        {
            if (Entries.Count >= Capacity)
            {
                Dictionary<string, long> access = new Dictionary<string, long>(Entries.Count, StringComparer.Ordinal);
                foreach (KeyValuePair<string, Entry> pair in Entries) access[pair.Key] = pair.Value.Access;

                string victim = ModLogoRules.PickEviction(access, Capacity - 1);
                if (victim != null && Entries.TryGetValue(victim, out Entry evicted))
                {
                    Entries.Remove(victim);
                    DisposeEntry(evicted);
                    Stamp++;
                }
            }

            Entries[url] = entry;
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
        /// Next frame, main thread. The queue invokes actions bare, so a throw would take the game down -
        /// hence the wrapper.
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
                    BetterModsModSystem.Logger?.Error("[BetterMods] Finishing an inline image load failed.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }
    }
}
