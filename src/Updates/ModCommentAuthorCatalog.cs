using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods.Updates
{
    /// <summary>
    /// Per-mod comment-author names, scraped once from the mod's PUBLIC HTML page and joined to the
    /// comment list on the comment id. The read API (<c>api/comments</c>) carries only a numeric
    /// <c>userid</c> per comment and <c>api/mod</c> carries no userid at all (NOTES), so the only place
    /// a name can be paired to a comment is the public page, whose comment blocks carry both the
    /// <c>cmt-&lt;id&gt;</c> anchor and the author link. <see cref="ModBrowseRules.ParseCommentAuthors"/>
    /// does the pairing; this catalog does the fetch.
    /// <para>
    /// Keyed on the ASSET id (the same key <see cref="ModCommentsCatalog"/> uses), so the comments panel
    /// joins the two without a second lookup. Lazy: one request the first time a mod's detail opens,
    /// cached for the session, a failed request retried on a later open. Any fetch/parse failure, or a
    /// mod with no page, is a successful load of an EMPTY map - the comments then show "User #&lt;id&gt;"
    /// as before, never a crash.
    /// </para>
    /// <para>
    /// Modelled on <see cref="ModCommentsCatalog"/>: main-thread-only state, a pool fetch posting back, a
    /// <see cref="Stamp"/> an open view polls so names fill in when the scrape returns, and a generation
    /// guard so a Refresh cannot be clobbered by an in-flight request.
    /// </para>
    /// </summary>
    public static class ModCommentAuthorCatalog
    {
        private sealed class Entry
        {
            public bool Loading;
            public bool Loaded;
            public bool Failed;
            public Dictionary<int, string> Names;
            public DateTime FailedAtUtc;
            public int Generation;
        }

        internal static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(60);

        private static readonly Dictionary<int, Entry> Entries = new Dictionary<int, Entry>();
        private static int generation;

        /// <summary>Changes whenever a name map arrives, fails, or the cache is cleared.</summary>
        public static int Stamp { get; private set; }

        /// <summary>The scraped commentid -&gt; name map for <paramref name="assetId"/> (may be empty), or null when not (yet) loaded.</summary>
        public static IReadOnlyDictionary<int, string> NamesOf(int assetId)
        {
            if (assetId <= 0) return null;
            return Entries.TryGetValue(assetId, out Entry entry) && entry.Loaded ? entry.Names : null;
        }

        /// <summary>
        /// Starts scraping <paramref name="assetId"/>'s mod page for comment-author names unless they are
        /// loaded, loading, or failed very recently. The page address is built from
        /// <paramref name="urlAlias"/> / <paramref name="assetId"/> under the configured mod DB root.
        /// Main thread only. Never throws.
        /// </summary>
        public static void Request(int assetId, string urlAlias)
        {
            try
            {
                if (assetId <= 0) return;

                if (Entries.TryGetValue(assetId, out Entry existing))
                {
                    if (!existing.Failed) return;
                    if (DateTime.UtcNow - existing.FailedAtUtc < RetryAfter) return;
                }

                // Read on the main thread: ClientSettings is not ours to touch from the pool.
                string modDbUrl = ClientSettings.ModDbUrl;
                string pageUrl = ModUpdateRules.BuildModPageUrl(modDbUrl, urlAlias, assetId);
                if (pageUrl == null)
                {
                    // No usable page address: a successful load of no names, so the panel stops asking.
                    Entries[assetId] = new Entry { Loaded = true, Names = new Dictionary<int, string>(), Generation = generation };
                    Stamp++;
                    return;
                }

                Entry entry = new Entry { Loading = true, Generation = generation };
                Entries[assetId] = entry;
                Stamp++;

                Task.Run(() => ModDbClient.FetchModPageHtmlAsync(modDbUrl, pageUrl, CancellationToken.None))
                    .ContinueWith(task => Post(() => Finish(assetId, entry, task)), TaskScheduler.Default);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not ask the mod DB for the comment authors of asset " + assetId + ": " + e.Message);
            }
        }

        /// <summary>Forgets every cached map ("Refresh"). A request in flight is dropped when it lands. Main thread.</summary>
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
            entry.Loading = false;

            if (task.IsFaulted || task.IsCanceled)
            {
                string reason = task.Exception?.GetBaseException() is ModDbException known ? known.Message : "unexpected error";
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not read the comment authors of asset " + assetId + ": " + reason);
                entry.Failed = true;
                entry.FailedAtUtc = DateTime.UtcNow;
                return;
            }

            // A 404 (FetchModPageHtmlAsync answers null) or a page with no comment blocks is a successful
            // load of no names, not a failure.
            entry.Names = task.Result == null ? new Dictionary<int, string>() : ModBrowseRules.ParseCommentAuthors(task.Result);
            entry.Loaded = true;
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
                    BetterModsModSystem.Logger?.Error("[BetterMods] Reading a mod's comment authors failed.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }
    }
}
