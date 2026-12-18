using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BetterMods.Localization;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods.Updates
{
    /// <summary>Where the browser's all-mods list stands this session.</summary>
    public enum ModListState
    {
        NotRequested,
        Loading,
        Loaded,

        /// <summary>The request failed (offline, timeout, unreadable answer). Retried on the next open or Refresh.</summary>
        Failed
    }

    /// <summary>
    /// The mod DB's whole mod list (<c>api/mods</c>), for the in-game browser's list view.
    /// <para>
    /// One request per session: the list is a few megabytes and the endpoint has no paging, so the
    /// browser fetches it once, holds it, and does all filtering, sorting and paging on the client
    /// (<see cref="ModBrowseRules"/>). "Refresh" (<see cref="Clear"/>) forgets it so the next open
    /// re-fetches. A failed request is remembered as <see cref="ModListState.Failed"/> and retried on
    /// a later open.
    /// </para>
    /// <para>
    /// Modelled on <see cref="ModReleaseCatalog"/>: all state is main-thread only, the request runs on
    /// the pool and posts back, and every completed request bumps <see cref="Stamp"/>, which an open
    /// view polls to redraw itself.
    /// </para>
    /// </summary>
    public static class ModDbListCatalog
    {
        private static ModListState state = ModListState.NotRequested;
        private static List<ModListItem> items;
        private static TrMessage error;
        private static int generation;

        /// <summary>Changes whenever the list arrives, fails, or is cleared.</summary>
        public static int Stamp { get; private set; }

        public static ModListState State => state;

        /// <summary>The loaded list, or null until it is loaded. Read only.</summary>
        public static IReadOnlyList<ModListItem> Items => state == ModListState.Loaded ? items : null;

        /// <summary>The failure reason when <see cref="State"/> is <see cref="ModListState.Failed"/>, else null.</summary>
        public static string Error => error?.Local;

        /// <summary>
        /// Starts fetching the list unless it is loaded or already loading. Main thread only. Never
        /// throws.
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

                // Read on the main thread: ClientSettings is not ours to touch from the pool.
                string modDbUrl = ClientSettings.ModDbUrl;
                string query = ModBrowseRules.BuildModsQuery(null, null, null, null, null, null, null);

                Task.Run(() => ModDbClient.FetchModsAsync(modDbUrl, query, CancellationToken.None))
                    .ContinueWith(task => Post(() => Finish(gen, task)), TaskScheduler.Default);
            }
            catch (Exception e)
            {
                state = ModListState.Failed;
                error = Tr.Both(() => Tr.T("could not ask the mod DB"));
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not ask the mod DB for its mod list: {0}", e.Message);
            }
        }

        /// <summary>Forgets the list ("Refresh"). A request in flight is dropped when it lands. Main thread.</summary>
        public static void Clear()
        {
            generation++;
            state = ModListState.NotRequested;
            items = null;
            error = null;
            Stamp++;
        }

        private static void Finish(int gen, Task<string> task)
        {
            // Superseded by Clear() or a retry.
            if (gen != generation) return;

            Stamp++;

            if (task.IsFaulted || task.IsCanceled)
            {
                TrMessage reason = ModDbException.Reason(task.Exception);
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not read the mod DB mod list: {0}", reason.English);
                state = ModListState.Failed;
                error = reason;
                return;
            }

            List<ModListItem> parsed = ModBrowseRules.ParseMods(task.Result);
            if (parsed == null)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] The mod DB's mod list could not be read.");
                state = ModListState.Failed;
                error = Tr.Both(() => Tr.T("the mod DB answer could not be read"));
                return;
            }

            items = parsed;
            state = ModListState.Loaded;
            BetterModsModSystem.Logger?.Notification("[BetterMods] Loaded {0} mods from the mod DB.", parsed.Count);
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
                    BetterModsModSystem.Logger?.Error("[BetterMods] Reading the mod DB mod list failed.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }
    }
}
