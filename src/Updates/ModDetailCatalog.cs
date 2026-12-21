using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.API.Config;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods.Updates
{
    /// <summary>Where one mod's browser detail (<c>api/mod/&lt;id&gt;</c>) stands this session.</summary>
    public enum ModDetailState
    {
        NotRequested,
        Loading,
        Loaded,

        /// <summary>The DB answered <c>{"statuscode":"404"}</c> for the id.</summary>
        NotOnDb,

        /// <summary>The request failed. Retried on a later open, at most every <see cref="ModDetailCatalog.RetryAfter"/>.</summary>
        Failed
    }

    /// <summary>
    /// Per-mod detail (<c>api/mod/&lt;id&gt;</c>) for the browser's detail view: description HTML, the
    /// link fields and the release list. Lazy, one request the first time a mod's detail is opened,
    /// cached for the session, a failed request retried on a later open.
    /// <para>
    /// Unlike <see cref="ModReleaseCatalog"/>, this is NOT gated on
    /// <see cref="ModUpdateService.IsKnownToModDb"/>: the browser lists mods that are not installed, so
    /// any id the list offers may be fetched. The two caches both hit <c>api/mod/&lt;id&gt;</c>;
    /// collapsing them (and <see cref="ModPageLinks"/>) into one is a worthwhile follow-up but out of
    /// this phase's scope, so this cache is purely additive.
    /// </para>
    /// <para>
    /// Modelled on <see cref="ModReleaseCatalog"/>: main-thread-only state, pool fetch posting back,
    /// a <see cref="Stamp"/> an open view polls, a generation guard so a Refresh cannot be clobbered.
    /// </para>
    /// </summary>
    public static class ModDetailCatalog
    {
        private sealed class Entry
        {
            public ModDetailState State;
            public ModDetail Detail;
            public DateTime FailedAtUtc;
            public int Generation;

            /// <summary>
            /// The rendered description VTML (screenshots gallery first, then the description), built once
            /// on first demand and reused for every recompose/reopen. Null until built; it lives on the
            /// Entry so it is dropped exactly when the raw detail is (Refresh / generation bump).
            /// </summary>
            public string DescriptionVtml;

            /// <summary>The language <see cref="DescriptionVtml"/> was built in: it has a few words of ours.</summary>
            public string DescriptionLocale;
        }

        internal static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

        private static readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private static int generation;

        /// <summary>Changes whenever any detail arrives, fails, or the cache is cleared.</summary>
        public static int Stamp { get; private set; }

        public static ModDetailState StateOf(string modId)
        {
            if (string.IsNullOrEmpty(modId)) return ModDetailState.NotRequested;
            return Entries.TryGetValue(modId, out Entry entry) ? entry.State : ModDetailState.NotRequested;
        }

        /// <summary>The loaded detail, or null when it is not (yet) loaded.</summary>
        public static ModDetail DetailOf(string modId)
        {
            if (string.IsNullOrEmpty(modId)) return null;
            return Entries.TryGetValue(modId, out Entry entry) && entry.State == ModDetailState.Loaded ? entry.Detail : null;
        }

        /// <summary>
        /// The rendered description VTML for a loaded mod - the screenshots gallery (item at the top),
        /// then the HTML description run through <see cref="ModBrowseRules.HtmlToVtml"/>. Built once per
        /// mod id and cached (the HTML-to-VTML regex pass is the expensive part of a recompose), reused
        /// on every recompose and reopen, and dropped with the rest of the cache on Refresh / exit.
        /// Null when the mod's detail is not loaded. Making it safe to show and the "no description" fallback are
        /// left to the caller so this stays a pure cache of the costly render. Never throws.
        /// </summary>
        public static string DescriptionVtmlOf(string modId)
        {
            if (string.IsNullOrEmpty(modId)) return null;
            if (!Entries.TryGetValue(modId, out Entry entry) || entry.State != ModDetailState.Loaded || entry.Detail == null) return null;

            string locale = Lang.CurrentLocale;
            if (entry.DescriptionVtml == null || entry.DescriptionLocale != locale)
            {
                entry.DescriptionLocale = locale;
                try
                {
                    string description = ModBrowseRules.HtmlToVtml(entry.Detail.DescriptionHtml);
                    string gallery = ModBrowseRules.ScreenshotsVtml(entry.Detail.ScreenshotUrls);

                    // Screenshots at the top of the description (iteration 3), then the description body.
                    if (!string.IsNullOrEmpty(gallery) && !string.IsNullOrWhiteSpace(description))
                        entry.DescriptionVtml = gallery + "\n\n" + description;
                    else if (!string.IsNullOrEmpty(gallery))
                        entry.DescriptionVtml = gallery;
                    else
                        entry.DescriptionVtml = description ?? "";
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Warning("[BetterMods] Could not render the description of " + modId + ": " + e.Message);
                    entry.DescriptionVtml = "";
                }
            }

            return entry.DescriptionVtml;
        }

        /// <summary>
        /// Starts fetching <paramref name="modId"/>'s detail unless it is loaded, loading, known not to
        /// be on the DB, or failed very recently. Main thread only. Never throws.
        /// </summary>
        public static void Request(string modId)
        {
            try
            {
                if (string.IsNullOrEmpty(modId)) return;

                if (Entries.TryGetValue(modId, out Entry existing))
                {
                    if (existing.State != ModDetailState.Failed) return;
                    if (DateTime.UtcNow - existing.FailedAtUtc < RetryAfter) return;
                }

                Entry entry = new Entry { State = ModDetailState.Loading, Generation = generation };
                Entries[modId] = entry;
                Stamp++;

                // Read on the main thread: ClientSettings is not ours to touch from the pool.
                string modDbUrl = ClientSettings.ModDbUrl;

                Task.Run(() => ModDbClient.FetchModAsync(modDbUrl, modId, CancellationToken.None))
                    .ContinueWith(task => Post(() => Finish(modId, entry, task)), TaskScheduler.Default);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not ask the mod DB for the detail of " + modId + ": " + e.Message);
            }
        }

        /// <summary>Forgets every cached detail ("Refresh"). A request in flight is dropped when it lands. Main thread.</summary>
        public static void Clear()
        {
            Entries.Clear();
            generation++;
            Stamp++;
        }

        private static void Finish(string modId, Entry entry, Task<string> task)
        {
            if (entry.Generation != generation || !Entries.TryGetValue(modId, out Entry current) || current != entry) return;

            Stamp++;

            if (task.IsFaulted || task.IsCanceled)
            {
                string reason = task.Exception?.GetBaseException() is ModDbException known ? known.Message : "unexpected error";
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not read the mod DB detail of " + modId + ": " + reason);
                entry.State = ModDetailState.Failed;
                entry.FailedAtUtc = DateTime.UtcNow;
                return;
            }

            // FetchModAsync answers null for an HTTP 404; the DB itself answers 200 {"statuscode":"404"}.
            ModDetail detail = ModBrowseRules.ParseModDetail(task.Result, out bool notOnDb);
            if (task.Result == null || notOnDb)
            {
                entry.State = ModDetailState.NotOnDb;
                return;
            }

            if (detail == null)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] The mod DB's detail for " + modId + " could not be read.");
                entry.State = ModDetailState.Failed;
                entry.FailedAtUtc = DateTime.UtcNow;
                return;
            }

            entry.Detail = detail;
            entry.State = ModDetailState.Loaded;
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
                    BetterModsModSystem.Logger?.Error("[BetterMods] Reading a mod's DB detail failed.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }
    }
}
