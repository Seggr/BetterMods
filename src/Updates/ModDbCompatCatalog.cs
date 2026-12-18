using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterMods.Localization;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods.Updates
{
    /// <summary>
    /// The "compatible with my game version only" variant of the browser's mod list. The plain
    /// <c>api/mods</c> list carries no per-item version data, so compatibility can only come from a
    /// SERVER query: this catalog first fetches <c>api/gameversions</c> once (to turn the running
    /// game version's major.minor into the DB's negative tag ids), then fetches a SECOND
    /// <c>api/mods</c> list narrowed by those tag ids, and holds it for the session beside
    /// <see cref="ModDbListCatalog"/>'s full list so toggling the filter never refetches.
    /// <para>
    /// Modelled on <see cref="ModDbListCatalog"/>: main-thread state, the work runs on the pool and
    /// posts back, every completion bumps <see cref="Stamp"/>. A failed <c>api/gameversions</c>, a
    /// version with no matching tag, or a failed compat fetch all set <see cref="Unavailable"/> so the
    /// surface can disable just the compat toggle and fall back to the full list - never a crash.
    /// </para>
    /// </summary>
    public static class ModDbCompatCatalog
    {
        private static ModListState state = ModListState.NotRequested;
        private static List<ModListItem> items;
        private static TrMessage error;
        private static bool unavailable;
        private static int generation;

        /// <summary>Changes whenever the compat list arrives, fails, or is cleared.</summary>
        public static int Stamp { get; private set; }

        public static ModListState State => state;

        /// <summary>The compat list, or null until it is loaded. Read only.</summary>
        public static IReadOnlyList<ModListItem> Items => state == ModListState.Loaded ? items : null;

        /// <summary>The failure reason when <see cref="State"/> is <see cref="ModListState.Failed"/>, else null.</summary>
        public static string Error => error?.Local;

        /// <summary>
        /// True once a request has established that the compat list cannot be built here (the game
        /// version list could not be read, no tag matched the running version, or the compat fetch
        /// failed). The surface disables the compat toggle while this holds.
        /// </summary>
        public static bool Unavailable => unavailable;

        /// <summary>
        /// Starts fetching the compat list unless it is loaded or already loading. Main thread only.
        /// Never throws.
        /// </summary>
        public static void Request()
        {
            try
            {
                if (state == ModListState.Loading || state == ModListState.Loaded) return;

                int gen = ++generation;
                state = ModListState.Loading;
                error = null;
                Stamp++;

                // Read on the main thread: ClientSettings and the running version are not ours to touch
                // from the pool.
                string modDbUrl = ClientSettings.ModDbUrl;
                string running = ModUpdateService.GameVersionChecked;

                Task.Run(() => FetchAsync(modDbUrl, running, CancellationToken.None))
                    .ContinueWith(task => Post(() => Finish(gen, task)), TaskScheduler.Default);
            }
            catch (Exception e)
            {
                state = ModListState.Failed;
                unavailable = true;
                error = Tr.Both(() => Tr.T("could not ask the mod DB"));
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not ask the mod DB for the compatible mod list: {0}", e.Message);
            }
        }

        /// <summary>Forgets the compat list ("Refresh"). A request in flight is dropped when it lands. Main thread.</summary>
        public static void Clear()
        {
            generation++;
            state = ModListState.NotRequested;
            items = null;
            error = null;
            unavailable = false;
            Stamp++;
        }

        /// <summary>
        /// Fetches the game-version tags, picks the ones for the running version, then fetches the
        /// narrowed mod list. Throws <see cref="ModDbException"/> ("no compatible tag") when no tag
        /// matches, so the continuation can mark the toggle unavailable.
        /// </summary>
        private static async Task<string> FetchAsync(string modDbUrl, string running, CancellationToken cancel)
        {
            string gameVersionsJson = await ModDbClient.FetchGameVersionsAsync(modDbUrl, cancel).ConfigureAwait(false);
            List<ModBrowseRules.GameVersionTag> tags = ModBrowseRules.ParseGameVersionTags(gameVersionsJson);
            if (tags == null) throw new ModDbException(() => Tr.T("the game version list could not be read"));

            List<long> tagIds = ModBrowseRules.PickGameVersionTagIds(tags, running);
            if (tagIds.Count == 0) throw new ModDbException(() => Tr.T("no mod DB tag matches this game version"));

            string query = ModBrowseRules.BuildModsQuery(null, null, null, tagIds, null, null, null);
            return await ModDbClient.FetchModsAsync(modDbUrl, query, cancel).ConfigureAwait(false);
        }

        private static void Finish(int gen, Task<string> task)
        {
            // Superseded by Clear() or a retry.
            if (gen != generation) return;

            Stamp++;

            if (task.IsFaulted || task.IsCanceled)
            {
                TrMessage reason = ModDbException.Reason(task.Exception);
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not build the compatible mod list: {0}", reason.English);
                state = ModListState.Failed;
                error = reason;
                unavailable = true;
                return;
            }

            List<ModListItem> parsed = ModBrowseRules.ParseMods(task.Result);
            if (parsed == null)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] The compatible mod list could not be read.");
                state = ModListState.Failed;
                error = Tr.Both(() => Tr.T("the mod DB answer could not be read"));
                unavailable = true;
                return;
            }

            items = parsed;
            state = ModListState.Loaded;
            unavailable = false;
            BetterModsModSystem.Logger?.Notification("[BetterMods] Loaded {0} compatible mods from the mod DB.", parsed.Count);
        }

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
                    BetterModsModSystem.Logger?.Error("[BetterMods] Reading the compatible mod list failed.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }
    }
}
