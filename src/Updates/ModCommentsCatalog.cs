using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods.Updates
{
    /// <summary>
    /// Per-asset comments (<c>api/comments/&lt;assetid&gt;</c>) for the browser's read-only comments
    /// panel. Lazy: one request the first time a mod's detail is opened, cached for the session, a
    /// failed request retried on a later open. Keyed on the ASSET id (the id the endpoint takes), not
    /// the mod id.
    /// <para>
    /// The list is capped and ordered newest-first the moment it lands
    /// (<see cref="ModBrowseRules.OrderAndCap"/> at <see cref="ModBrowseRules.MaxComments"/>), so the
    /// view only ever reads a small, ready list. A 404 (or a logical empty answer) is a successful load
    /// of zero comments, not a failure.
    /// </para>
    /// <para>
    /// Modelled on <see cref="ModDetailCatalog"/>: main-thread-only state, pool fetch posting back, a
    /// <see cref="Stamp"/> an open view polls, a generation guard so a Refresh cannot be clobbered.
    /// </para>
    /// </summary>
    public static class ModCommentsCatalog
    {
        private sealed class Entry
        {
            public ModCommentsState State;
            public List<ModComment> Comments;
            public DateTime FailedAtUtc;
            public int Generation;
        }

        internal static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

        private static readonly Dictionary<int, Entry> Entries = new Dictionary<int, Entry>();
        private static int generation;

        /// <summary>Changes whenever any comment list arrives, fails, or the cache is cleared.</summary>
        public static int Stamp { get; private set; }

        public static ModCommentsState StateOf(int assetId)
        {
            if (assetId <= 0) return ModCommentsState.NotRequested;
            return Entries.TryGetValue(assetId, out Entry entry) ? entry.State : ModCommentsState.NotRequested;
        }

        /// <summary>The loaded comments (already newest-first and capped), or null when not (yet) loaded.</summary>
        public static IReadOnlyList<ModComment> CommentsOf(int assetId)
        {
            if (assetId <= 0) return null;
            return Entries.TryGetValue(assetId, out Entry entry) && entry.State == ModCommentsState.Loaded ? entry.Comments : null;
        }

        /// <summary>
        /// Starts fetching <paramref name="assetId"/>'s comments unless they are loaded, loading, or
        /// failed very recently. Main thread only. Never throws.
        /// </summary>
        public static void Request(int assetId)
        {
            try
            {
                if (assetId <= 0) return;

                if (Entries.TryGetValue(assetId, out Entry existing))
                {
                    if (existing.State != ModCommentsState.Failed) return;
                    if (DateTime.UtcNow - existing.FailedAtUtc < RetryAfter) return;
                }

                Entry entry = new Entry { State = ModCommentsState.Loading, Generation = generation };
                Entries[assetId] = entry;
                Stamp++;

                // Read on the main thread: ClientSettings is not ours to touch from the pool.
                string modDbUrl = ClientSettings.ModDbUrl;

                Task.Run(() => ModDbClient.FetchCommentsAsync(modDbUrl, assetId, CancellationToken.None))
                    .ContinueWith(task => Post(() => Finish(assetId, entry, task)), TaskScheduler.Default);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not ask the mod DB for the comments of asset " + assetId + ": " + e.Message);
            }
        }

        /// <summary>Forgets every cached list ("Refresh"). A request in flight is dropped when it lands. Main thread.</summary>
        public static void Clear()
        {
            Entries.Clear();
            generation++;
            Stamp++;
        }

        private static void Finish(int assetId, Entry entry, Task<string> task)
        {
            if (entry.Generation != generation || !Entries.TryGetValue(assetId, out Entry current) || current != entry) return;

            Stamp++;

            if (task.IsFaulted || task.IsCanceled)
            {
                string reason = task.Exception?.GetBaseException() is ModDbException known ? known.Message : "unexpected error";
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not read the mod DB comments of asset " + assetId + ": " + reason);
                entry.State = ModCommentsState.Failed;
                entry.FailedAtUtc = DateTime.UtcNow;
                return;
            }

            // FetchCommentsAsync answers null for an HTTP 404; ParseComments also folds a logical
            // {"statuscode":"404"} into an empty list. Either way, "no comments" is a successful load.
            if (task.Result == null)
            {
                entry.Comments = new List<ModComment>();
                entry.State = ModCommentsState.Loaded;
                return;
            }

            List<ModComment> parsed = ModBrowseRules.ParseComments(task.Result);
            if (parsed == null)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] The mod DB's comments for asset " + assetId + " could not be read.");
                entry.State = ModCommentsState.Failed;
                entry.FailedAtUtc = DateTime.UtcNow;
                return;
            }

            entry.Comments = ModBrowseRules.OrderAndCap(parsed, ModBrowseRules.MaxComments);
            entry.State = ModCommentsState.Loaded;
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
                    BetterModsModSystem.Logger?.Error("[BetterMods] Reading a mod's DB comments failed.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }
    }
}
