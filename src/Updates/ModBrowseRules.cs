using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using BetterMods.Localization;
using Newtonsoft.Json.Linq;

namespace BetterMods.Updates
{
    /// <summary>One mod as the mod DB's all-mods list (<c>api/mods</c>) describes it.</summary>
    public sealed class ModListItem
    {
        /// <summary>Numeric <c>modid</c>, 0 when absent.</summary>
        public int ModId;

        /// <summary>Numeric <c>assetid</c>, 0 when absent (the id <c>api/comments</c> is keyed on).</summary>
        public int AssetId;

        /// <summary>The mod id strings (<c>modidstrs</c>); the first is what install is keyed on. Never null.</summary>
        public List<string> ModIdStrs = new List<string>();

        /// <summary>Display name (<c>name</c>). Never null for a parsed item.</summary>
        public string Name;

        /// <summary>One-line blurb (<c>summary</c>), may be null.</summary>
        public string Summary;

        /// <summary>Author display name (<c>author</c>), may be null.</summary>
        public string Author;

        /// <summary>The DB url alias (<c>urlalias</c>), may be null.</summary>
        public string UrlAlias;

        /// <summary>Logo image url (<c>logo</c>), may be null. Unused in the text-only phase.</summary>
        public string Logo;

        /// <summary>Which side the mod runs on (<c>side</c>): client / server / universal. May be null.</summary>
        public string Side;

        /// <summary>Asset type (<c>type</c>): mod, externaltool, ... May be null.</summary>
        public string Type;

        /// <summary>The mod's tags (<c>tags</c>), as the DB spells them. Never null.</summary>
        public List<string> Tags = new List<string>();

        public int Downloads;
        public int Follows;
        public int Comments;
        public int TrendingPoints;

        /// <summary><c>lastreleased</c> as the DB sends it (<c>yyyy-MM-dd HH:mm:ss</c>), may be null.</summary>
        public string LastReleased;

        /// <summary>The id string install uses, or null when the item carries none.</summary>
        public string PrimaryModId => ModIdStrs != null && ModIdStrs.Count > 0 ? ModIdStrs[0] : null;
    }

    /// <summary>
    /// The per-mod detail (<c>api/mod/&lt;id&gt;</c>) the list lacks: the description HTML, the link
    /// fields, and the release list. Releases are parsed by <see cref="ModReleaseRules.ParseReleases"/>.
    /// </summary>
    public sealed class ModDetail
    {
        public int ModId;
        public int AssetId;
        public string Name;
        public string Author;
        public string UrlAlias;

        /// <summary>The description as HTML (<c>text</c>), may be null.</summary>
        public string DescriptionHtml;

        public string HomepageUrl;
        public string SourceCodeUrl;
        public string IssueTrackerUrl;
        public string WikiUrl;

        public List<string> Tags = new List<string>();

        public int Downloads;
        public int Follows;
        public int Comments;

        /// <summary>Every release the DB lists, in the DB's order (upload order, not version order). Never null.</summary>
        public List<ModRelease> Releases = new List<ModRelease>();

        /// <summary>
        /// The full-resolution screenshot image urls (<c>screenshots[].mainfile</c>), in the DB's order.
        /// moddbcdn-hosted, so they load as inline images. Never null.
        /// </summary>
        public List<string> ScreenshotUrls = new List<string>();

        /// <summary>
        /// The logo image url (<c>logofile</c>, else <c>logofiledb</c> - live, 2026-12-08, both carry the same
        /// moddbcdn url), or null. Not validated here: the logo cache refuses a host it does not allow.
        /// </summary>
        public string LogoUrl;
    }

    /// <summary>
    /// One comment from the mod DB's per-asset list (<c>api/comments/&lt;assetid&gt;</c>). Read-only in
    /// the browser; the mod DB carries no author name for a comment, only the numeric <c>userid</c>.
    /// </summary>
    public sealed class ModComment
    {
        /// <summary>Numeric <c>commentid</c>, 0 when absent (the tiebreak when two comments share a timestamp).</summary>
        public int CommentId;

        /// <summary>Numeric <c>assetid</c> the comment belongs to, 0 when absent.</summary>
        public int AssetId;

        /// <summary>Numeric <c>userid</c> of the author, 0 when absent. The DB gives no name with it.</summary>
        public int UserId;

        /// <summary>The comment body as HTML (<c>text</c>), may be null.</summary>
        public string BodyHtml;

        /// <summary><c>created</c> as the DB sends it (<c>yyyy-MM-dd HH:mm:ss</c>), may be null.</summary>
        public string Created;

        /// <summary><c>lastmodified</c> as the DB sends it, may be null.</summary>
        public string LastModified;
    }

    /// <summary>
    /// Where one asset's comment list (<c>api/comments/&lt;assetid&gt;</c>) stands this session
    /// (<see cref="ModCommentsCatalog"/>). Defined here, with the pure comment logic, so the GUI-free
    /// text builders (<c>ModDbBrowserUi</c>) and the tests can name it without the game-coupled catalog.
    /// </summary>
    public enum ModCommentsState
    {
        NotRequested,
        Loading,
        Loaded,

        /// <summary>The request failed. Retried on a later open, at most every <see cref="ModCommentsCatalog.RetryAfter"/>.</summary>
        Failed
    }

    /// <summary>The order the browser lists mods in (client-side; the server ignores <c>orderby</c> here).</summary>
    public enum ModBrowseSort
    {
        Downloads,
        Follows,
        Comments,
        TrendingPoints,
        LastReleased,
        Name
    }

    /// <summary>Ascending or descending for <see cref="ModBrowseSort"/>.</summary>
    public enum ModBrowseSortDirection
    {
        Descending,
        Ascending
    }

    /// <summary>
    /// The pure half of the in-game mod DB browser: building the <c>api/mods</c> query, reading the
    /// list and the per-mod detail, client-side filter/sort/paging, and the conservative HTML-to-VTML
    /// conversion the description panel renders. No game types, no I/O, never throws.
    /// </summary>
    public static class ModBrowseRules
    {
        // ---------------------------------------------------------------- query

        /// <summary>
        /// The query string for one <c>api/mods</c> request (everything after <c>mods?</c>).
        /// <para>
        /// Emits, in order and only when present: <c>text</c>, each <c>tagids[]</c>, <c>gv</c>, each
        /// <c>gameversions[]</c> (the NEGATIVE tag ids from <c>api/gameversions</c>), <c>orderby</c>,
        /// <c>orderdirection</c>, <c>limit</c>. There is deliberately NO offset/paging parameter: the
        /// endpoint has none (NOTES, "Browsing, comments and the write API"). An all-null call yields
        /// the empty string, i.e. the whole list.
        /// </para>
        /// </summary>
        public static string BuildModsQuery(
            string text,
            IEnumerable<int> tagIds,
            string gv,
            IEnumerable<long> gameVersionTagIds,
            string orderBy,
            string orderDirection,
            int? limit)
        {
            List<string> parts = new List<string>();

            if (!string.IsNullOrWhiteSpace(text))
            {
                parts.Add("text=" + Uri.EscapeDataString(text.Trim()));
            }

            if (tagIds != null)
            {
                foreach (int tagId in tagIds)
                {
                    parts.Add("tagids[]=" + tagId.ToString(CultureInfo.InvariantCulture));
                }
            }

            if (!string.IsNullOrWhiteSpace(gv))
            {
                parts.Add("gv=" + Uri.EscapeDataString(gv.Trim()));
            }

            if (gameVersionTagIds != null)
            {
                foreach (long tagId in gameVersionTagIds)
                {
                    parts.Add("gameversions[]=" + tagId.ToString(CultureInfo.InvariantCulture));
                }
            }

            if (!string.IsNullOrWhiteSpace(orderBy))
            {
                parts.Add("orderby=" + Uri.EscapeDataString(orderBy.Trim()));
            }

            if (!string.IsNullOrWhiteSpace(orderDirection))
            {
                parts.Add("orderdirection=" + Uri.EscapeDataString(orderDirection.Trim()));
            }

            if (limit.HasValue && limit.Value > 0)
            {
                parts.Add("limit=" + limit.Value.ToString(CultureInfo.InvariantCulture));
            }

            return string.Join("&", parts);
        }

        // ---------------------------------------------------------------- list parse

        /// <summary>
        /// Reads an <c>api/mods</c> answer (verified live 2026-12-02:
        /// <c>{"statuscode":"200","mods":[{"modid":14016,"assetid":83425,"downloads":0,"follows":0,
        /// "trendingpoints":0,"comments":2,"name":"...","summary":"...","modidstrs":["noshivers"],
        /// "author":"...","urlalias":"noshivers","side":"server","type":"mod","logo":"https://...png",
        /// "tags":["Accessibility",...],"lastreleased":"2026-12-03 01:34:19"}]}</c>) into one item per
        /// entry. Returns null for a body that is not that shape; an item with no usable name is skipped.
        /// </summary>
        public static List<ModListItem> ParseMods(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;

            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (Exception)
            {
                return null;
            }

            string status = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(root, "statuscode"));
            if (status != null && status != "200") return null;
            if (!(ModUpdateRules.GetIgnoreCase(root, "mods") is JArray array)) return null;

            List<ModListItem> items = new List<ModListItem>(array.Count);
            foreach (JToken token in array)
            {
                if (!(token is JObject obj)) continue;

                string name = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(obj, "name"))?.Trim();
                if (string.IsNullOrEmpty(name)) continue;

                ModListItem item = new ModListItem
                {
                    ModId = ModUpdateRules.ReadInt(ModUpdateRules.GetIgnoreCase(obj, "modid")),
                    AssetId = ModUpdateRules.ReadInt(ModUpdateRules.GetIgnoreCase(obj, "assetid")),
                    Name = name,
                    Summary = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(obj, "summary")),
                    Author = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(obj, "author")),
                    UrlAlias = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(obj, "urlalias")),
                    Logo = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(obj, "logo")),
                    Side = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(obj, "side")),
                    Type = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(obj, "type")),
                    Downloads = ModUpdateRules.ReadInt(ModUpdateRules.GetIgnoreCase(obj, "downloads")),
                    Follows = ModUpdateRules.ReadInt(ModUpdateRules.GetIgnoreCase(obj, "follows")),
                    Comments = ModUpdateRules.ReadInt(ModUpdateRules.GetIgnoreCase(obj, "comments")),
                    TrendingPoints = ModUpdateRules.ReadInt(ModUpdateRules.GetIgnoreCase(obj, "trendingpoints")),
                    LastReleased = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(obj, "lastreleased"))
                };

                ReadStringArray(ModUpdateRules.GetIgnoreCase(obj, "modidstrs"), item.ModIdStrs);
                ReadStringArray(ModUpdateRules.GetIgnoreCase(obj, "tags"), item.Tags);

                items.Add(item);
            }

            return items;
        }

        /// <summary>
        /// Reads an <c>api/mod/&lt;id&gt;</c> answer into a <see cref="ModDetail"/> (same endpoint and
        /// shape <see cref="ModReleaseRules.ParseReleases"/> reads, with the description and link
        /// fields the release list ignores). An unknown id answers HTTP 200 <c>{"statuscode":"404"}</c>
        /// - <paramref name="notOnDb"/>. Returns null (and <paramref name="notOnDb"/> false) for a body
        /// that is not that shape.
        /// </summary>
        public static ModDetail ParseModDetail(string json, out bool notOnDb)
        {
            notOnDb = false;
            if (string.IsNullOrWhiteSpace(json)) return null;

            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (Exception)
            {
                return null;
            }

            string status = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(root, "statuscode"));
            if (status == "404")
            {
                notOnDb = true;
                return null;
            }

            if (status != null && status != "200") return null;
            if (!(ModUpdateRules.GetIgnoreCase(root, "mod") is JObject mod)) return null;

            ModDetail detail = new ModDetail
            {
                ModId = ModUpdateRules.ReadInt(ModUpdateRules.GetIgnoreCase(mod, "modid")),
                AssetId = ModUpdateRules.ReadInt(ModUpdateRules.GetIgnoreCase(mod, "assetid")),
                Name = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(mod, "name")),
                Author = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(mod, "author")),
                UrlAlias = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(mod, "urlalias")),
                DescriptionHtml = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(mod, "text")),
                HomepageUrl = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(mod, "homepageurl")),
                SourceCodeUrl = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(mod, "sourcecodeurl")),
                IssueTrackerUrl = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(mod, "issuetrackerurl")),
                WikiUrl = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(mod, "wikiurl")),
                Downloads = ModUpdateRules.ReadInt(ModUpdateRules.GetIgnoreCase(mod, "downloads")),
                Follows = ModUpdateRules.ReadInt(ModUpdateRules.GetIgnoreCase(mod, "follows")),
                Comments = ModUpdateRules.ReadInt(ModUpdateRules.GetIgnoreCase(mod, "comments"))
            };

            string logo = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(mod, "logofile"));
            if (string.IsNullOrWhiteSpace(logo)) logo = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(mod, "logofiledb"));
            detail.LogoUrl = string.IsNullOrWhiteSpace(logo) ? null : logo.Trim();

            ReadStringArray(ModUpdateRules.GetIgnoreCase(mod, "tags"), detail.Tags);
            ReadScreenshotUrls(ModUpdateRules.GetIgnoreCase(mod, "screenshots"), detail.ScreenshotUrls);

            List<ModRelease> releases = ModReleaseRules.ParseReleases(json, out bool _);
            if (releases != null) detail.Releases = releases;

            return detail;
        }

        /// <summary>
        /// Reads the <c>screenshots</c> array into full-resolution image urls. Confirmed live
        /// (2026-12-03): each entry is an object <c>{"fileid":..,"mainfile":"https://moddbcdn.../x.jpg",
        /// "filename":"x.jpg","thumbnailfilename":"https://moddbcdn.../x_55_60.jpg","created":".."}</c> -
        /// the <c>mainfile</c> is the full-res CDN url. A bare string entry is also accepted. An entry
        /// with no usable url is skipped. Never throws.
        /// </summary>
        private static void ReadScreenshotUrls(JToken token, List<string> into)
        {
            if (!(token is JArray array)) return;

            foreach (JToken entry in array)
            {
                string url = null;
                if (entry is JObject obj)
                {
                    url = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(obj, "mainfile"))
                          ?? ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(obj, "fileurl"));
                }
                else
                {
                    url = ModUpdateRules.ReadString(entry);
                }

                url = url?.Trim();
                if (!string.IsNullOrEmpty(url)) into.Add(url);
            }
        }

        private static void ReadStringArray(JToken token, List<string> into)
        {
            if (!(token is JArray array)) return;

            foreach (JToken entry in array)
            {
                string value = ModUpdateRules.ReadString(entry)?.Trim();
                if (!string.IsNullOrEmpty(value)) into.Add(value);
            }
        }

        // ---------------------------------------------------------------- filter / sort / page

        /// <summary>
        /// The items whose name, summary, author, mod id or a tag contains <paramref name="text"/>
        /// (case-insensitive, each whitespace-separated term must match somewhere), and - when
        /// <paramref name="tagFilter"/> is non-empty - that carry every tag in it. Null/blank text and
        /// a null/empty tag filter both match everything. The input order is kept. Never throws.
        /// </summary>
        public static List<ModListItem> Filter(IReadOnlyList<ModListItem> items, string text, IReadOnlyCollection<string> tagFilter)
        {
            List<ModListItem> result = new List<ModListItem>();
            if (items == null) return result;

            string[] terms = SplitTerms(text);
            HashSet<string> wantedTags = NormalizeTags(tagFilter);

            foreach (ModListItem item in items)
            {
                if (item == null) continue;
                if (!MatchesTags(item, wantedTags)) continue;
                if (!MatchesTerms(item, terms)) continue;
                result.Add(item);
            }

            return result;
        }

        private static string[] SplitTerms(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return Array.Empty<string>();
            return text.Trim().ToLowerInvariant().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        }

        private static HashSet<string> NormalizeTags(IReadOnlyCollection<string> tagFilter)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (tagFilter == null) return set;

            foreach (string tag in tagFilter)
            {
                if (!string.IsNullOrWhiteSpace(tag)) set.Add(tag.Trim());
            }

            return set;
        }

        private static bool MatchesTags(ModListItem item, HashSet<string> wantedTags)
        {
            if (wantedTags.Count == 0) return true;
            if (item.Tags == null) return false;

            HashSet<string> has = new HashSet<string>(item.Tags, StringComparer.OrdinalIgnoreCase);
            foreach (string tag in wantedTags)
            {
                if (!has.Contains(tag)) return false;
            }

            return true;
        }

        private static bool MatchesTerms(ModListItem item, string[] terms)
        {
            if (terms.Length == 0) return true;

            string haystack = Haystack(item);
            foreach (string term in terms)
            {
                if (haystack.IndexOf(term, StringComparison.Ordinal) < 0) return false;
            }

            return true;
        }

        private static string Haystack(ModListItem item)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(item.Name ?? "").Append('\n');
            sb.Append(item.Summary ?? "").Append('\n');
            sb.Append(item.Author ?? "").Append('\n');
            sb.Append(item.UrlAlias ?? "").Append('\n');
            if (item.ModIdStrs != null) sb.Append(string.Join(" ", item.ModIdStrs)).Append('\n');
            if (item.Tags != null) sb.Append(string.Join(" ", item.Tags));
            return sb.ToString().ToLowerInvariant();
        }

        /// <summary>
        /// A stable copy of <paramref name="items"/> in the requested order. Ties, and items the key
        /// cannot be read for, keep their input order (the sort is stabilised by original index).
        /// Never throws: on any failure the input order is returned unchanged.
        /// </summary>
        public static List<ModListItem> Sort(IReadOnlyList<ModListItem> items, ModBrowseSort sort, ModBrowseSortDirection direction)
        {
            List<ModListItem> result = new List<ModListItem>();
            if (items == null) return result;
            result.AddRange(items);

            try
            {
                int sign = direction == ModBrowseSortDirection.Ascending ? 1 : -1;

                List<int> order = new List<int>(result.Count);
                for (int i = 0; i < result.Count; i++) order.Add(i);

                order.Sort((a, b) =>
                {
                    int cmp = Compare(result[a], result[b], sort);
                    if (cmp != 0) return sign * cmp;
                    return a.CompareTo(b);
                });

                List<ModListItem> sorted = new List<ModListItem>(result.Count);
                foreach (int index in order) sorted.Add(result[index]);
                return sorted;
            }
            catch (Exception)
            {
                return result;
            }
        }

        private static int Compare(ModListItem a, ModListItem b, ModBrowseSort sort)
        {
            switch (sort)
            {
                case ModBrowseSort.Downloads: return a.Downloads.CompareTo(b.Downloads);
                case ModBrowseSort.Follows: return a.Follows.CompareTo(b.Follows);
                case ModBrowseSort.Comments: return a.Comments.CompareTo(b.Comments);
                case ModBrowseSort.TrendingPoints: return a.TrendingPoints.CompareTo(b.TrendingPoints);
                case ModBrowseSort.LastReleased: return CompareDates(a.LastReleased, b.LastReleased);
                case ModBrowseSort.Name: return string.Compare(a.Name ?? "", b.Name ?? "", StringComparison.OrdinalIgnoreCase);
                default: return 0;
            }
        }

        /// <summary>Compares the DB's <c>yyyy-MM-dd HH:mm:ss</c> timestamps; an unreadable one sorts oldest.</summary>
        private static int CompareDates(string a, string b)
        {
            bool okA = TryParseDbDate(a, out DateTime da);
            bool okB = TryParseDbDate(b, out DateTime db);
            if (!okA && !okB) return 0;
            if (!okA) return -1;
            if (!okB) return 1;
            return da.CompareTo(db);
        }

        private static bool TryParseDbDate(string value, out DateTime date)
        {
            date = default;
            if (string.IsNullOrWhiteSpace(value)) return false;
            return DateTime.TryParseExact(value.Trim(), "yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out date);
        }

        /// <summary>The number of pages <paramref name="count"/> items make at <paramref name="pageSize"/>; at least 1.</summary>
        public static int PageCount(int count, int pageSize)
        {
            if (pageSize <= 0) return 1;
            if (count <= 0) return 1;
            return (count + pageSize - 1) / pageSize;
        }

        /// <summary>
        /// Page <paramref name="page"/> (zero-based) of <paramref name="items"/> at
        /// <paramref name="pageSize"/>. An out-of-range page is clamped into range. Never throws.
        /// </summary>
        public static List<ModListItem> Page(IReadOnlyList<ModListItem> items, int page, int pageSize)
        {
            List<ModListItem> result = new List<ModListItem>();
            if (items == null || items.Count == 0 || pageSize <= 0) return result;

            int pages = PageCount(items.Count, pageSize);
            int clamped = Math.Clamp(page, 0, pages - 1);

            int start = clamped * pageSize;
            int end = Math.Min(start + pageSize, items.Count);
            for (int i = start; i < end; i++) result.Add(items[i]);
            return result;
        }

        // ---------------------------------------------------------------- facet filters (side / type / tags / installed)

        /// <summary>Which installed-state slice the list is narrowed to (a client-side join against local data).</summary>
        public enum ModInstalledFilter
        {
            /// <summary>No installed-state narrowing.</summary>
            All,

            /// <summary>Only mods whose primary id is in the injected installed set.</summary>
            InstalledOnly,

            /// <summary>Only mods whose primary id is in the injected has-update set.</summary>
            HasUpdateOnly,

            /// <summary>Only mods whose primary id is NOT in the injected installed set (an id-less item counts as not installed).</summary>
            NotInstalledOnly
        }

        /// <summary>
        /// The browser's structured filter state, over and above the free-text search. All of it is
        /// pure: the installed/has-update join is done against sets the surface injects (so no game
        /// coupling leaks in), the side/type are exact case-insensitive matches on the list item's own
        /// fields, and the tags are OR-of-selected (distinct from the search's AND-of-terms). An empty
        /// instance (the default) matches everything.
        /// </summary>
        public sealed class ModBrowseFilter
        {
            /// <summary>Required <c>side</c> (case-insensitive), or null/blank for any.</summary>
            public string Side;

            /// <summary>Required <c>type</c> (case-insensitive), or null/blank for any.</summary>
            public string Type;

            /// <summary>
            /// Required EXACT <c>author</c> (case-insensitive, trimmed), or null/blank for any. Set when
            /// the player clicks an author name in the detail view to see all of that author's mods; this
            /// is distinct from the free-text search, which matches the author as a substring.
            /// </summary>
            public string Author;

            /// <summary>Show a mod that carries ANY of these tags; null/empty matches every mod.</summary>
            public IReadOnlyCollection<string> AnyTags;

            /// <summary>Which installed-state slice to show.</summary>
            public ModInstalledFilter Installed = ModInstalledFilter.All;

            /// <summary>True when nothing here narrows the list (every field is "any").</summary>
            public bool IsEmpty =>
                string.IsNullOrWhiteSpace(Side)
                && string.IsNullOrWhiteSpace(Type)
                && string.IsNullOrWhiteSpace(Author)
                && (AnyTags == null || AnyTags.Count == 0)
                && Installed == ModInstalledFilter.All;
        }

        /// <summary>
        /// The items whose <c>author</c> EXACTLY equals <paramref name="author"/> (case-insensitive,
        /// trimmed on both sides). A null/blank <paramref name="author"/> matches everything. Input order
        /// is kept. Pure; never throws. (The detail view's clickable author name uses this to show all of
        /// one author's mods.)
        /// </summary>
        public static List<ModListItem> ByAuthor(IReadOnlyList<ModListItem> items, string author)
        {
            List<ModListItem> result = new List<ModListItem>();
            if (items == null) return result;

            string wanted = string.IsNullOrWhiteSpace(author) ? null : author.Trim();
            foreach (ModListItem item in items)
            {
                if (item == null) continue;
                if (wanted != null && !string.Equals((item.Author ?? "").Trim(), wanted, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(item);
            }

            return result;
        }

        /// <summary>
        /// The items that pass both the free-text <paramref name="text"/> (same rules as the simple
        /// <see cref="Filter(IReadOnlyList{ModListItem}, string, IReadOnlyCollection{string})"/>) and the
        /// structured <paramref name="filter"/>: an exact side, an exact type, ANY of a set of tags, and
        /// an installed/has-update slice joined against <paramref name="installedIds"/> /
        /// <paramref name="hasUpdateIds"/> (the surface's local data; a null set is treated as empty, so
        /// that slice then matches nothing). A null/empty filter and null sets leave only the text match.
        /// Input order is kept. Never throws.
        /// </summary>
        public static List<ModListItem> Filter(
            IReadOnlyList<ModListItem> items, string text, ModBrowseFilter filter,
            IReadOnlyCollection<string> installedIds, IReadOnlyCollection<string> hasUpdateIds)
        {
            List<ModListItem> result = new List<ModListItem>();
            if (items == null) return result;

            string[] terms = SplitTerms(text);
            HashSet<string> anyTags = NormalizeTags(filter?.AnyTags);
            HashSet<string> installed = NormalizeTags(installedIds);
            HashSet<string> hasUpdate = NormalizeTags(hasUpdateIds);

            string side = string.IsNullOrWhiteSpace(filter?.Side) ? null : filter.Side.Trim();
            string type = string.IsNullOrWhiteSpace(filter?.Type) ? null : filter.Type.Trim();
            string author = string.IsNullOrWhiteSpace(filter?.Author) ? null : filter.Author.Trim();
            ModInstalledFilter installedMode = filter?.Installed ?? ModInstalledFilter.All;

            foreach (ModListItem item in items)
            {
                if (item == null) continue;
                if (!MatchesTerms(item, terms)) continue;
                if (side != null && !string.Equals(item.Side ?? "", side, StringComparison.OrdinalIgnoreCase)) continue;
                if (type != null && !string.Equals(item.Type ?? "", type, StringComparison.OrdinalIgnoreCase)) continue;
                if (author != null && !string.Equals((item.Author ?? "").Trim(), author, StringComparison.OrdinalIgnoreCase)) continue;
                if (anyTags.Count > 0 && !MatchesAnyTag(item, anyTags)) continue;

                if (installedMode != ModInstalledFilter.All)
                {
                    string id = item.PrimaryModId;
                    switch (installedMode)
                    {
                        case ModInstalledFilter.InstalledOnly:
                            if (id == null || !installed.Contains(id)) continue;
                            break;
                        case ModInstalledFilter.HasUpdateOnly:
                            if (id == null || !hasUpdate.Contains(id)) continue;
                            break;
                        case ModInstalledFilter.NotInstalledOnly:
                            // An id-less item cannot be installed, so it counts as not installed.
                            if (id != null && installed.Contains(id)) continue;
                            break;
                    }
                }

                result.Add(item);
            }

            return result;
        }

        private static bool MatchesAnyTag(ModListItem item, HashSet<string> anyTags)
        {
            if (item.Tags == null) return false;
            foreach (string tag in item.Tags)
            {
                if (tag != null && anyTags.Contains(tag.Trim())) return true;
            }

            return false;
        }

        /// <summary>The distinct non-blank <c>side</c> values across <paramref name="items"/>, case-insensitively deduped, ordered.</summary>
        public static List<string> DistinctSides(IReadOnlyList<ModListItem> items) => DistinctField(items, true);

        /// <summary>The distinct non-blank <c>type</c> values across <paramref name="items"/>, case-insensitively deduped, ordered.</summary>
        public static List<string> DistinctTypes(IReadOnlyList<ModListItem> items) => DistinctField(items, false);

        /// <summary>The distinct non-blank tags across <paramref name="items"/>, case-insensitively deduped, ordered.</summary>
        public static List<string> DistinctTags(IReadOnlyList<ModListItem> items)
        {
            SortedSet<string> set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            if (items != null)
            {
                foreach (ModListItem item in items)
                {
                    if (item?.Tags == null) continue;
                    foreach (string tag in item.Tags)
                    {
                        if (!string.IsNullOrWhiteSpace(tag)) set.Add(tag.Trim());
                    }
                }
            }

            return new List<string>(set);
        }

        private static List<string> DistinctField(IReadOnlyList<ModListItem> items, bool side)
        {
            SortedSet<string> set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            if (items != null)
            {
                foreach (ModListItem item in items)
                {
                    string value = (side ? item?.Side : item?.Type)?.Trim();
                    if (!string.IsNullOrWhiteSpace(value)) set.Add(value);
                }
            }

            return new List<string>(set);
        }

        // ---------------------------------------------------------------- game-version tags (compat filter)

        /// <summary>One entry of the mod DB's <c>api/gameversions</c> list: the display name and its (negative) tag id.</summary>
        public sealed class GameVersionTag
        {
            /// <summary>The version name as the DB spells it, e.g. <c>1.22.7</c> or <c>1.22.0-pre.1</c>.</summary>
            public string Name;

            /// <summary>The DB's tag id for that version - the NEGATIVE value <c>gameversions[]</c> wants, carried through as-is.</summary>
            public long TagId;
        }

        /// <summary>
        /// Reads an <c>api/gameversions</c> answer (verified live: <c>{"statuscode":"200","gameversions":
        /// [{"tagid":-281530811482111,"name":"1.22.7","color":"#CCCCCC"},...]}</c>) into name+tagid pairs.
        /// Returns null for a body that is not that shape; an entry with no name or a zero/unreadable
        /// tagid is skipped. Never throws.
        /// </summary>
        public static List<GameVersionTag> ParseGameVersionTags(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;

            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (Exception)
            {
                return null;
            }

            string status = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(root, "statuscode"));
            if (status != null && status != "200") return null;
            if (!(ModUpdateRules.GetIgnoreCase(root, "gameversions") is JArray list)) return null;

            List<GameVersionTag> tags = new List<GameVersionTag>(list.Count);
            foreach (JToken token in list)
            {
                if (!(token is JObject obj)) continue;

                string name = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(obj, "name"))?.Trim();
                if (string.IsNullOrEmpty(name)) continue;

                long tagId = ReadLong(ModUpdateRules.GetIgnoreCase(obj, "tagid"));
                if (tagId == 0L) continue;

                tags.Add(new GameVersionTag { Name = name, TagId = tagId });
            }

            return tags;
        }

        /// <summary>
        /// The tag ids to pass as <c>gameversions[]</c> to narrow <c>api/mods</c> to the running game
        /// version's <c>major.minor</c> line: every tag whose name shares <paramref name="runningVersion"/>'s
        /// major.minor (so <c>1.22.7</c> picks up <c>1.22.0 .. 1.22.7</c> and the <c>1.22</c> pre/rc tags).
        /// Deduped, input order kept. Empty when nothing matches or the running version has no major.minor.
        /// Never throws.
        /// </summary>
        public static List<long> PickGameVersionTagIds(IEnumerable<GameVersionTag> tags, string runningVersion)
        {
            List<long> result = new List<long>();
            if (tags == null) return result;

            string wanted = ModUpdateRules.MajorMinor(runningVersion);
            if (string.IsNullOrWhiteSpace(wanted)) return result;

            HashSet<long> seen = new HashSet<long>();
            foreach (GameVersionTag tag in tags)
            {
                if (tag == null || string.IsNullOrWhiteSpace(tag.Name)) continue;
                if (!string.Equals(ModUpdateRules.MajorMinor(tag.Name), wanted, StringComparison.OrdinalIgnoreCase)) continue;
                if (seen.Add(tag.TagId)) result.Add(tag.TagId);
            }

            return result;
        }

        private static long ReadLong(JToken token)
        {
            try
            {
                if (token == null || token.Type == JTokenType.Null) return 0L;
                if (token.Type == JTokenType.Integer || token.Type == JTokenType.Float) return token.Value<long>();
                if (token.Type == JTokenType.String
                    && long.TryParse(token.Value<string>(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed))
                {
                    return parsed;
                }
            }
            catch (Exception)
            {
                // Fall through to 0.
            }

            return 0L;
        }

        // ---------------------------------------------------------------- HTML -> VTML

        /// <summary>A match cap so a pathological author description cannot hang the converter (it falls back to <see cref="ModUpdateRules.StripHtml"/>).</summary>
        private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);

        private static readonly Regex TagPattern = new Regex(@"<\s*(/?)\s*([a-zA-Z][a-zA-Z0-9]*)((?:[^>""']|""[^""]*""|'[^']*')*?)\s*(/?)\s*>",
            RegexOptions.CultureInvariant | RegexOptions.Singleline, RegexTimeout);

        private static readonly Regex AttrPattern = new Regex(@"([a-zA-Z][a-zA-Z0-9\-]*)\s*=\s*(?:""([^""]*)""|'([^']*)')",
            RegexOptions.CultureInvariant, RegexTimeout);

        private static readonly Regex BlankRuns = new Regex(@"[ \t]+", RegexOptions.CultureInvariant);
        private static readonly Regex NewlineRuns = new Regex(@"\n{3,}", RegexOptions.CultureInvariant);

        /// <summary><c>&lt;script&gt;</c>/<c>&lt;style&gt;</c> with their content, dropped whole so the raw script/style body never leaks as text.</summary>
        private static readonly Regex ScriptStyle = new Regex(@"<(script|style)\b[^>]*>.*?</\s*\1\s*>",
            RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.IgnoreCase, RegexTimeout);

        /// <summary>Hard cap on the HTML the converter will walk; larger falls straight back to <see cref="ModUpdateRules.StripHtml"/>.</summary>
        private const int MaxHtmlLength = 256 * 1024;

        /// <summary>
        /// Server-provided HTML description turned into VTML the game's <c>VtmlUtil</c> can render.
        /// <para>
        /// Only the tags <c>VtmlUtil.Richtextify</c> understands survive (<c>br</c>, <c>i</c>,
        /// <c>strong</c>, <c>code</c>, <c>clear</c>, and <c>a</c> with a sanitised absolute http/https
        /// <c>href</c>); the common block and inline tags are mapped to those (<c>p</c>/<c>div</c>/
        /// <c>li</c>/<c>h1..h6</c> to line breaks, <c>h*</c>/<c>b</c> to <c>strong</c>, <c>em</c> to
        /// <c>i</c>, <c>pre</c> to <c>code</c>, <c>ul</c>/<c>ol</c> to breaks); every other tag is
        /// dropped and its text kept. Entities are decoded, then the stray <c>&lt;</c> <c>&gt;</c>
        /// <c>&amp;</c> the game would mis-tokenise are re-escaped in the text.
        /// </para>
        /// <para>
        /// Never throws and never returns null: on any trouble (or over
        /// <see cref="MaxHtmlLength"/>) it falls back to <see cref="ModUpdateRules.StripHtml"/> plain
        /// text, so no author HTML can crash the VTML parser or Cairo. Link clicks are still gated at
        /// render time; this only decides which <c>&lt;a href&gt;</c> are worth keeping.
        /// </para>
        /// </summary>
        public static string HtmlToVtml(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";

            try
            {
                if (html.Length > MaxHtmlLength) return ModUpdateRules.StripHtml(html);

                string cleaned = ScriptStyle.Replace(html, " ");

                StringBuilder sb = new StringBuilder(cleaned.Length);
                int pos = 0;

                // Whether each open <a> this walk has seen was kept (its href survived sanitising), so
                // the matching </a> is emitted only for a kept anchor and a dropped one leaves no stray
                // close tag.
                Stack<bool> anchors = new Stack<bool>();

                foreach (Match match in TagPattern.Matches(cleaned))
                {
                    if (match.Index > pos)
                    {
                        sb.Append(EncodeText(cleaned.Substring(pos, match.Index - pos)));
                    }

                    string name = match.Groups[2].Value.ToLowerInvariant();
                    sb.Append(name == "a" ? ConvertAnchor(match, anchors) : ConvertTag(match));
                    pos = match.Index + match.Length;
                }

                if (pos < cleaned.Length)
                {
                    sb.Append(EncodeText(cleaned.Substring(pos)));
                }

                return Tidy(sb.ToString());
            }
            catch (Exception)
            {
                return ModUpdateRules.StripHtml(html);
            }
        }

        private static string ConvertTag(Match match)
        {
            bool closing = match.Groups[1].Value == "/";
            string name = match.Groups[2].Value.ToLowerInvariant();

            switch (name)
            {
                // Pass straight through, both ends.
                case "i":
                case "strong":
                case "code":
                    return closing ? "</" + name + ">" : "<" + name + ">";

                case "clear":
                    return closing ? "" : "<clear />";

                case "br":
                    return "\n";

                // Emphasis aliases.
                case "em":
                    return closing ? "</i>" : "<i>";
                case "b":
                    return closing ? "</strong>" : "<strong>";

                // Pre-formatted: the monospaced font is the closest VTML has.
                case "pre":
                    return closing ? "</code>" : "<code>";

                // Headings: bold, with a break on either side.
                case "h1":
                case "h2":
                case "h3":
                case "h4":
                case "h5":
                case "h6":
                    return closing ? "</strong>\n" : "\n<strong>";

                // Blocks and list items: a line break where they close (and open, for separation).
                case "p":
                case "div":
                case "ul":
                case "ol":
                case "tr":
                case "blockquote":
                    return "\n";

                case "li":
                    return closing ? "\n" : "\n- ";

                // Inline images: an allowed-host src becomes the custom <bmimg> tag the registered
                // converter draws; any other absolute http/https src becomes a clickable placeholder
                // link (never auto-fetched); an unresolvable src is dropped. A closing </img> (rare) has
                // nothing to do. See ConvertImage.
                case "img":
                    return closing ? "" : ConvertImage(match);

                // Everything else (span, table, font, figure, ...) is dropped; its text, if any, is kept
                // because only the tag itself is removed here. <a> is handled by ConvertAnchor.
                default:
                    return "";
            }
        }

        /// <summary>The mod DB root a relative image/link src is resolved against.</summary>
        private const string ModDbBaseUrl = "https://mods.vintagestory.at/";

        /// <summary>
        /// The custom (namespaced) VTML tag an inline image is emitted as. Unique enough never to shadow a
        /// vanilla tag (<c>br</c>/<c>i</c>/<c>a</c>/<c>icon</c>/<c>itemstack</c>/<c>font</c>/<c>clear</c>/
        /// <c>code</c>/<c>strong</c>/<c>hk</c>/<c>hotkey</c>) or any other mod's tag. The registered
        /// converter (<see cref="BetterMods.Gui.BmImgTag"/>) reads the <c>src</c> attribute from it.
        /// </summary>
        public const string BmImgTag = "bettermods-img";

        /// <summary>
        /// One <c>&lt;img&gt;</c> from the author's HTML. Reads <c>src</c>, resolves a relative value
        /// against <see cref="ModDbBaseUrl"/>, and emits (each on its own line):
        /// <list type="bullet">
        /// <item>an allowed mod DB host (<see cref="ModLogoRules.IsAllowedImageHost"/>) -&gt; the custom
        /// <see cref="BmImgTag"/> tag, which the converter auto-loads and draws inline;</item>
        /// <item>any other absolute http/https host -&gt; a clickable <c>[image: host]</c> link, which
        /// rides the same onLink trusted-open flow as a description link, so the player chooses to open
        /// it - it is NEVER auto-fetched (a description is third-party HTML and an auto-fetch would leak
        /// the player's IP to an attacker-influenced host);</item>
        /// <item>a missing or unresolvable src -&gt; nothing.</item>
        /// </list>
        /// Pure; never throws (a bad regex group just yields the empty string).
        /// </summary>
        private static string ConvertImage(Match match)
        {
            string src = null;
            foreach (Match attr in AttrPattern.Matches(match.Groups[3].Value ?? ""))
            {
                if (string.Equals(attr.Groups[1].Value, "src", StringComparison.OrdinalIgnoreCase))
                {
                    src = attr.Groups[2].Success ? attr.Groups[2].Value : attr.Groups[3].Value;
                    break;
                }
            }

            if (string.IsNullOrWhiteSpace(src)) return "";

            string decoded = DecodeEntities(src).Trim();
            if (!Uri.TryCreate(decoded, UriKind.Absolute, out Uri uri))
            {
                if (!Uri.TryCreate(new Uri(ModDbBaseUrl, UriKind.Absolute), decoded, out uri)) return "";
            }

            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return "";

            string safe = uri.AbsoluteUri;
            if (safe.IndexOfAny(new[] { '"', '<', '>' }) >= 0) return "";

            if (ModLogoRules.IsAllowedImageHost(safe))
            {
                return "\n<" + BmImgTag + " src=\"" + safe + "\" />\n";
            }

            // Disallowed host: a clickable placeholder, never an auto-fetch.
            return "\n<a href=\"" + safe + "\">" + Tr.T("[image: {0}]", VtmlEscape(uri.IdnHost)) + "</a>\n"; // tr: link to a picture; {0} is a web site
        }

        /// <summary>
        /// The detail's screenshots as an inline gallery block to append under the description: a bold
        /// "Screenshots" heading followed by one <see cref="BmImgTag"/> tag per allowed-host screenshot
        /// url, each on its own line. Empty string when there are none worth showing. A screenshot on a
        /// disallowed host (there are none in practice - they are all moddbcdn) is skipped, not linked.
        /// Pure; never throws.
        /// </summary>
        public static string ScreenshotsVtml(IEnumerable<string> screenshotUrls)
        {
            if (screenshotUrls == null) return "";

            StringBuilder sb = new StringBuilder();
            foreach (string raw in screenshotUrls)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out Uri uri)) continue;
                if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) continue;

                string safe = uri.AbsoluteUri;
                if (safe.IndexOfAny(new[] { '"', '<', '>' }) >= 0) continue;
                if (!ModLogoRules.IsAllowedImageHost(safe)) continue;

                if (sb.Length == 0) sb.Append("<strong>").Append(Tr.T("Screenshots")).Append("</strong>\n");
                sb.Append('\n').Append('<').Append(BmImgTag).Append(" src=\"").Append(safe).Append("\" />\n");
            }

            return sb.ToString();
        }

        /// <summary>
        /// An <c>&lt;a&gt;</c> open or close, balanced through <paramref name="anchors"/>: an open tag
        /// whose href survives sanitising emits <c>&lt;a href="..."&gt;</c> and records "kept", one
        /// that does not emits nothing and records "dropped" (its text is still kept), and a close
        /// emits <c>&lt;/a&gt;</c> only for a kept open - so a dropped anchor never leaves a stray
        /// close tag and a stray close with no open emits nothing.
        /// </summary>
        private static string ConvertAnchor(Match match, Stack<bool> anchors)
        {
            bool closing = match.Groups[1].Value == "/";
            bool selfClosing = match.Groups[4].Value == "/";

            if (closing)
            {
                if (anchors.Count == 0) return "";
                return anchors.Pop() ? "</a>" : "";
            }

            string open = OpenAnchor(match.Groups[3].Value);
            bool kept = open.Length > 0;

            // A self-closing <a/> carries its own close; a normal open waits for </a>.
            if (selfClosing) return kept ? open + "</a>" : "";

            anchors.Push(kept);
            return open;
        }

        /// <summary>
        /// <c>&lt;a&gt;</c> with a sanitised absolute http/https <c>href</c>, or the empty string (the
        /// link text is kept) when the href is missing or not a plain web address. The href is escaped
        /// into a double-quoted VTML attribute; a value that cannot be expressed safely is dropped.
        /// </summary>
        private static string OpenAnchor(string attributes)
        {
            string href = null;
            foreach (Match attr in AttrPattern.Matches(attributes ?? ""))
            {
                if (string.Equals(attr.Groups[1].Value, "href", StringComparison.OrdinalIgnoreCase))
                {
                    href = attr.Groups[2].Success ? attr.Groups[2].Value : attr.Groups[3].Value;
                    break;
                }
            }

            if (string.IsNullOrWhiteSpace(href)) return "";

            string decoded = DecodeEntities(href).Trim();
            if (!Uri.TryCreate(decoded, UriKind.Absolute, out Uri uri)) return "";
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return "";

            // The href lives inside a double-quoted attribute and must carry nothing that could close
            // the tag or the attribute. AbsoluteUri is already percent-escaped; the belt-and-braces
            // check drops anything left that would break the markup.
            string safe = uri.AbsoluteUri;
            if (safe.IndexOfAny(new[] { '"', '<', '>' }) >= 0) return "";

            return "<a href=\"" + safe + "\">";
        }

        /// <summary>
        /// Text between tags: entities decoded, then the two characters the VTML tokenizer would
        /// mis-read put back as the escapes it decodes. <c>VtmlParser.Tokenize</c> turns <c>&lt;</c>,
        /// <c>&gt;</c> and <c>&nbsp;</c> back into <c>&lt;</c>, <c>&gt;</c> and a space in a text run,
        /// and nothing else - notably NOT <c>&amp;</c> - so a bare <c>&amp;</c> is left as is (escaping
        /// it would render the literal "&amp;amp;").
        /// </summary>
        private static string EncodeText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";

            string decoded = DecodeEntities(text);
            return decoded
                .Replace("<", "&lt;")
                .Replace(">", "&gt;");
        }

        private static readonly Regex NumericEntity = new Regex(@"&#(x[0-9a-fA-F]{1,6}|[0-9]{1,7});", RegexOptions.CultureInvariant);

        private static string DecodeEntities(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('&') < 0) return text ?? "";

            text = NumericEntity.Replace(text, m =>
            {
                string value = m.Groups[1].Value;
                bool hex = value.StartsWith("x", StringComparison.OrdinalIgnoreCase);
                if (!int.TryParse(hex ? value.Substring(1) : value,
                        hex ? NumberStyles.HexNumber : NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
                {
                    return " ";
                }

                return ModUpdateRules.EntityText(code);
            });

            return text
                .Replace("&nbsp;", " ")
                .Replace("&quot;", "\"")
                .Replace("&#39;", "'")
                .Replace("&apos;", "'")
                .Replace("&lt;", "<")
                .Replace("&gt;", ">")
                .Replace("&amp;", "&");
        }

        /// <summary>Collapses the runs of spaces and blank lines the tag removal leaves, single-spaces list items, and trims.</summary>
        private static string Tidy(string vtml)
        {
            string text = vtml.Replace("\r", "");
            text = BlankRuns.Replace(text, " ");
            text = NewlineRuns.Replace(text, "\n\n");
            text = CollapseListBlankLines(text);
            return text.Trim();
        }

        /// <summary>
        /// Removes a blank line that sits BETWEEN two consecutive list-item lines, so a bullet list
        /// renders single-spaced (one line break between items) instead of double-spaced. A blank line
        /// before the FIRST bullet (its previous line is not a bullet) is kept, so the list still reads
        /// as separated from the paragraph above it. The emitted bullet prefix is "- " (see the <c>li</c>
        /// case in <see cref="ConvertTag"/>). Pure; never throws.
        /// </summary>
        private static string CollapseListBlankLines(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('\n') < 0) return text ?? "";

            string[] lines = text.Split('\n');
            List<string> output = new List<string>(lines.Length);
            for (int i = 0; i < lines.Length; i++)
            {
                bool blank = lines[i].Trim().Length == 0;
                bool prevIsBullet = output.Count > 0 && IsBulletLine(output[output.Count - 1]);
                bool nextIsBullet = i + 1 < lines.Length && IsBulletLine(lines[i + 1]);
                if (blank && prevIsBullet && nextIsBullet) continue;
                output.Add(lines[i]);
            }

            return string.Join("\n", output);
        }

        private static bool IsBulletLine(string line)
        {
            return line != null && line.TrimStart().StartsWith("- ", StringComparison.Ordinal);
        }

        // ---------------------------------------------------------------- comments

        /// <summary>
        /// The most comments the browser keeps and shows per mod. The <c>api/comments</c> endpoint is
        /// unpaged and flat (config lib's run to ~260 KB), so the client caps it; 50 newest covers the
        /// recent conversation without turning the scroll panel into a second mod list. Reading more is
        /// a "Respond on mod DB" trip to the real page.
        /// </summary>
        public const int MaxComments = 50;

        /// <summary>
        /// Reads an <c>api/comments/&lt;assetid&gt;</c> answer (verified shape per NOTES: a
        /// <c>{"statuscode":"200","comments":[{"commentid":..,"assetid":..,"userid":..,"text":"&lt;html&gt;",
        /// "created":"yyyy-MM-dd HH:mm:ss","lastmodified":".."}]}</c> wrapper) into one item per entry, in
        /// the DB's order. Also accepts a bare top-level array. Returns an empty list for a well-formed
        /// answer that logically has no comments (including a <c>{"statuscode":"404"}</c>), and null for a
        /// body that is not JSON of a recognisable shape. Never throws.
        /// </summary>
        public static List<ModComment> ParseComments(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;

            JToken rootToken;
            try
            {
                rootToken = JToken.Parse(json);
            }
            catch (Exception)
            {
                return null;
            }

            JArray array;
            if (rootToken is JArray bare)
            {
                array = bare;
            }
            else if (rootToken is JObject root)
            {
                string status = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(root, "statuscode"));
                if (status == "404") return new List<ModComment>();
                if (status != null && status != "200") return null;

                if (!(ModUpdateRules.GetIgnoreCase(root, "comments") is JArray list)) return null;
                array = list;
            }
            else
            {
                return null;
            }

            List<ModComment> items = new List<ModComment>(array.Count);
            foreach (JToken token in array)
            {
                if (!(token is JObject obj)) continue;

                items.Add(new ModComment
                {
                    CommentId = ModUpdateRules.ReadInt(ModUpdateRules.GetIgnoreCase(obj, "commentid")),
                    AssetId = ModUpdateRules.ReadInt(ModUpdateRules.GetIgnoreCase(obj, "assetid")),
                    UserId = ModUpdateRules.ReadInt(ModUpdateRules.GetIgnoreCase(obj, "userid")),
                    BodyHtml = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(obj, "text")),
                    Created = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(obj, "created")),
                    LastModified = ModUpdateRules.ReadString(ModUpdateRules.GetIgnoreCase(obj, "lastmodified"))
                });
            }

            return items;
        }

        /// <summary>
        /// <paramref name="comments"/> newest first (by <c>created</c>, the higher <c>commentid</c>
        /// breaking a tie, an unreadable date sorting oldest), then cut to <paramref name="cap"/>. A
        /// non-positive cap keeps every comment. Stable for equal keys. Never throws: on any failure the
        /// input order is returned, still capped.
        /// </summary>
        public static List<ModComment> OrderAndCap(IReadOnlyList<ModComment> comments, int cap)
        {
            List<ModComment> result = new List<ModComment>();
            if (comments == null) return result;
            foreach (ModComment comment in comments)
            {
                if (comment != null) result.Add(comment);
            }

            try
            {
                List<int> order = new List<int>(result.Count);
                for (int i = 0; i < result.Count; i++) order.Add(i);

                order.Sort((a, b) =>
                {
                    int cmp = CompareDates(result[b].Created, result[a].Created);
                    if (cmp != 0) return cmp;
                    cmp = result[b].CommentId.CompareTo(result[a].CommentId);
                    if (cmp != 0) return cmp;
                    return a.CompareTo(b);
                });

                List<ModComment> sorted = new List<ModComment>(result.Count);
                foreach (int index in order) sorted.Add(result[index]);
                result = sorted;
            }
            catch (Exception)
            {
                // Keep the input order.
            }

            if (cap > 0 && result.Count > cap) result.RemoveRange(cap, result.Count - cap);
            return result;
        }

        /// <summary>
        /// The label shown for a comment's author. The mod DB gives no name with a comment, only the
        /// numeric <c>userid</c> (and <c>api/mod</c> carries no userid either - NOTES), so the default is
        /// a stable <c>User #&lt;id&gt;</c>. When a name for that userid IS already known from loaded data
        /// (<paramref name="knownNames"/>), it is used instead. An absent/zero userid is "Unknown user".
        /// </summary>
        public static string AuthorLabel(int userId, IReadOnlyDictionary<int, string> knownNames)
        {
            if (userId <= 0) return Tr.T("Unknown user");

            if (knownNames != null && knownNames.TryGetValue(userId, out string name) && !string.IsNullOrWhiteSpace(name))
            {
                return name.Trim();
            }

            return Tr.T("User #{0}", userId.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>How many body lines a collapsed comment shows before its "[more]" link.</summary>
        public const int DefaultCommentPreviewLines = 2;

        // ---- private comment-panel href scheme -----------------------------------
        // The comments panel's own in-panel toggles ride the richtext onLink mechanism with a private
        // scheme the surfaces intercept BEFORE the external-link trust/open path, so they never reach a
        // browser. Real "<a href=...>" links in comment bodies stay http/https and open as before.

        /// <summary>The href of the whole-panel show/hide toggle in the comments header.</summary>
        public const string PanelToggleHref = "bettermods:comments";

        private const string CommentTogglePrefix = "bettermods:comment:";

        /// <summary>The href of comment <paramref name="commentId"/>'s per-comment "[more]"/"[less]" toggle.</summary>
        public static string CommentToggleHref(int commentId)
        {
            return CommentTogglePrefix + commentId.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>True when <paramref name="href"/> is the whole-panel show/hide toggle.</summary>
        public static bool IsPanelToggleHref(string href)
        {
            return string.Equals(href, PanelToggleHref, StringComparison.Ordinal);
        }

        /// <summary>
        /// True (with the comment id) when <paramref name="href"/> is a per-comment "[more]"/"[less]"
        /// toggle this class emitted. Any other href (including a real web link) is false.
        /// </summary>
        public static bool TryParseCommentToggleHref(string href, out int commentId)
        {
            commentId = 0;
            if (string.IsNullOrEmpty(href) || !href.StartsWith(CommentTogglePrefix, StringComparison.Ordinal)) return false;
            return int.TryParse(href.Substring(CommentTogglePrefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out commentId) && commentId > 0;
        }

        /// <summary>The colour the comment author's name is drawn in, to set the conversation header apart from the body.</summary>
        private const string CommentAuthorColor = "#e8c37a";

        /// <summary>The dim rule drawn between two comments, so each reads as its own entry in the conversation.</summary>
        private const string CommentSeparator = "<font opacity=\"0.25\">--------------------------------</font>";

        /// <summary>
        /// The conversation header for one comment: a coloured, bold author name, then (on its own line,
        /// dimmer and smaller) the timestamp. Two lines so the body that follows reads as the message
        /// under a speaker. <paramref name="authorLabel"/> is taken as given.
        /// </summary>
        private static string CommentHeading(ModComment comment, string authorLabel)
        {
            string who = VtmlEscape(string.IsNullOrWhiteSpace(authorLabel) ? Tr.T("Unknown user") : authorLabel.Trim());
            string when = VtmlEscape(string.IsNullOrWhiteSpace(comment?.Created) ? "" : comment.Created.Trim());

            string author = "<font color=\"" + CommentAuthorColor + "\"><strong>" + who + "</strong></font>";
            return string.IsNullOrEmpty(when)
                ? author
                : author + "\n<font scale=\"85%\" opacity=\"0.55\">" + when + "</font>";
        }

        /// <summary>
        /// One comment as VTML: a bold author-and-date heading line, then the whole body run through
        /// <see cref="HtmlToVtml"/>. <paramref name="authorLabel"/> is taken as given (already resolved by
        /// <see cref="AuthorLabel"/>). No toggle link. Never throws; an empty body becomes "(no text)".
        /// </summary>
        public static string FormatCommentVtml(ModComment comment, string authorLabel)
        {
            if (comment == null) return "";

            string body = HtmlToVtml(comment.BodyHtml);
            if (string.IsNullOrWhiteSpace(body)) body = Tr.T("(no text)"); // tr: a comment without text

            return CommentHeading(comment, authorLabel) + "\n" + body;
        }

        /// <summary>
        /// One comment as VTML for the flat list, honouring its collapsed/expanded state. A comment
        /// longer than <paramref name="previewLines"/> body lines (and carrying a usable comment id) is
        /// "collapsible": collapsed it shows the first <paramref name="previewLines"/> lines and a
        /// "[more]" toggle, expanded it shows the whole body and a "[less]" toggle; both toggles ride the
        /// <see cref="CommentToggleHref"/> private scheme. A short comment shows whole, with no toggle.
        /// Never throws.
        /// </summary>
        private static string FormatCommentListEntry(ModComment comment, string authorLabel, bool expanded, int previewLines)
        {
            string heading = CommentHeading(comment, authorLabel);

            string body = HtmlToVtml(comment.BodyHtml);
            if (string.IsNullOrWhiteSpace(body)) body = Tr.T("(no text)"); // tr: a comment without text

            string[] lines = body.Split('\n');
            bool collapsible = comment.CommentId > 0 && previewLines > 0 && lines.Length > previewLines;

            if (!collapsible)
            {
                return heading + "\n" + body;
            }

            if (expanded)
            {
                return heading + "\n" + body + "  " + ToggleLink(comment.CommentId, Tr.T("[less]")); // tr: link: show less of a comment
            }

            string preview = CloseOpenTags(string.Join("\n", lines, 0, previewLines)).TrimEnd();
            return heading + "\n" + preview + "  " + ToggleLink(comment.CommentId, Tr.T("[more]")); // tr: link: show all of a comment
        }

        private static string ToggleLink(int commentId, string text)
        {
            return "<a href=\"" + CommentToggleHref(commentId) + "\">" + text + "</a>";
        }

        /// <summary>The inline tags <see cref="CloseOpenTags"/> balances when a preview cut leaves one open.</summary>
        private static readonly Regex PreviewTags = new Regex(@"<\s*(/?)\s*(i|strong|code|a)\b[^>]*?(/?)\s*>",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, RegexTimeout);

        /// <summary>
        /// Appends a closer for every inline VTML tag a preview cut left open, so a truncated
        /// <c>&lt;strong&gt;</c>/<c>&lt;a&gt;</c> cannot bleed into (or swallow) the "[more]" link. The
        /// preview is a prefix of well-nested HtmlToVtml output, so a close always matches the open on
        /// top of the stack. Never throws; returns the input unchanged on any trouble.
        /// </summary>
        private static string CloseOpenTags(string vtml)
        {
            if (string.IsNullOrEmpty(vtml)) return vtml ?? "";

            try
            {
                Stack<string> open = new Stack<string>();
                foreach (Match m in PreviewTags.Matches(vtml))
                {
                    if (m.Groups[3].Value == "/") continue; // self-closing: nothing to balance
                    if (m.Groups[1].Value == "/")
                    {
                        if (open.Count > 0) open.Pop();
                    }
                    else
                    {
                        open.Push(m.Groups[2].Value.ToLowerInvariant());
                    }
                }

                if (open.Count == 0) return vtml;

                StringBuilder sb = new StringBuilder(vtml);
                while (open.Count > 0) sb.Append("</").Append(open.Pop()).Append('>');
                return sb.ToString();
            }
            catch (Exception)
            {
                return vtml;
            }
        }

        /// <summary>
        /// The label for a comment's author: the scraped name for this COMMENT id when
        /// <paramref name="commentAuthorNames"/> (commentid -&gt; name, from
        /// <see cref="ParseCommentAuthors"/>) carries one, else the <see cref="AuthorLabel"/> fallback
        /// ("User #&lt;userid&gt;"). The mod DB's comment API gives no name, only a userid, and its mod
        /// page gives no userid, so the name join is keyed on the comment id, not the user id.
        /// </summary>
        private static string ResolveAuthorLabel(ModComment comment, IReadOnlyDictionary<int, string> commentAuthorNames)
        {
            if (commentAuthorNames != null && comment.CommentId > 0
                && commentAuthorNames.TryGetValue(comment.CommentId, out string name) && !string.IsNullOrWhiteSpace(name))
            {
                return name.Trim();
            }

            return AuthorLabel(comment.UserId, null);
        }

        /// <summary>
        /// Every comment in <paramref name="ordered"/> as one VTML block, each heading and body separated
        /// by a blank line. Authors are resolved by COMMENT id through <paramref name="commentAuthorNames"/>
        /// (<see cref="ParseCommentAuthors"/>), falling back to "User #&lt;userid&gt;". Each comment longer
        /// than <paramref name="previewLines"/> lines is collapsed to a preview with a "[more]" toggle
        /// unless its id is in <paramref name="expandedCommentIds"/>, in which case it shows whole with a
        /// "[less]" toggle. Empty string for no comments. Never throws.
        /// </summary>
        public static string BuildCommentsVtml(
            IReadOnlyList<ModComment> ordered,
            IReadOnlyDictionary<int, string> commentAuthorNames,
            IReadOnlyCollection<int> expandedCommentIds,
            int previewLines = DefaultCommentPreviewLines)
        {
            if (ordered == null || ordered.Count == 0) return "";

            HashSet<int> expanded = expandedCommentIds == null ? null : new HashSet<int>(expandedCommentIds);

            StringBuilder sb = new StringBuilder();
            foreach (ModComment comment in ordered)
            {
                if (comment == null) continue;
                // A dim rule between entries so the conversation reads as a stack of distinct messages.
                if (sb.Length > 0) sb.Append('\n').Append(CommentSeparator).Append("\n\n");

                bool isExpanded = expanded != null && expanded.Contains(comment.CommentId);
                sb.Append(FormatCommentListEntry(comment, ResolveAuthorLabel(comment, commentAuthorNames), isExpanded, previewLines));
            }

            return sb.ToString();
        }

        // ---- mod-page comment author scrape --------------------------------------

        /// <summary>A comment element's id anchor on a mod's public HTML page (<c>id="cmt-&lt;digits&gt;"</c>, the digits == the API comment id).</summary>
        private static readonly Regex CommentIdAnchor = new Regex("id=\"cmt-([0-9]{1,9})\"",
            RegexOptions.CultureInvariant, RegexTimeout);

        /// <summary>A comment's author-name link within its block: <c>&lt;a href="/show/user/&lt;token&gt;"&gt;NAME&lt;/a&gt;</c>.</summary>
        private static readonly Regex AuthorLink = new Regex("<a\\b[^>]*\\bhref=\"/show/user/[^\"]*\"[^>]*>(.*?)</a>",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline, RegexTimeout);

        /// <summary>Hard cap on the page HTML the scraper will walk; larger returns an empty map.</summary>
        private const int MaxCommentPageLength = 8 * 1024 * 1024;

        /// <summary>
        /// The author display name of each comment on a mod's public HTML page, keyed by the API comment
        /// id. Confirmed live (2026-12-03, <c>mods.vintagestory.at/carrycapacity</c>): each comment is a
        /// <c>&lt;div id="cmt-&lt;digits&gt;" class="editbox comment" ...&gt;</c> whose title carries a
        /// permalink anchor (<c>href="#cmt-&lt;digits&gt;"</c>, no name) followed by the author link
        /// <c>&lt;a href="/show/user/&lt;token&gt;"&gt;NAME&lt;/a&gt;</c> (the token is NOT the numeric
        /// userid). For each id anchor this takes the first <c>/show/user/</c> link within that comment's
        /// block (bounded by the next id anchor), so a profile link in a body, or the mod's own sidebar
        /// author link, cannot be mis-paired. Robust: tolerates markup variation and returns an empty or
        /// partial map on any miss; never throws.
        /// </summary>
        public static Dictionary<int, string> ParseCommentAuthors(string html)
        {
            Dictionary<int, string> map = new Dictionary<int, string>();
            if (string.IsNullOrEmpty(html) || html.Length > MaxCommentPageLength) return map;

            try
            {
                MatchCollection ids = CommentIdAnchor.Matches(html);
                for (int k = 0; k < ids.Count; k++)
                {
                    Match idm = ids[k];
                    if (!int.TryParse(idm.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int commentId) || commentId <= 0) continue;
                    if (map.ContainsKey(commentId)) continue;

                    int blockStart = idm.Index;
                    int blockEnd = k + 1 < ids.Count ? ids[k + 1].Index : html.Length;

                    Match author = AuthorLink.Match(html, blockStart, blockEnd - blockStart);
                    if (!author.Success) continue;

                    string name = CleanAuthorName(author.Groups[1].Value);
                    if (!string.IsNullOrEmpty(name)) map[commentId] = name;
                }
            }
            catch (Exception)
            {
                // A regex timeout or any other trouble degrades to whatever was paired so far.
            }

            return map;
        }

        /// <summary>The author-link inner text as a clean one-line name: tags stripped, entities decoded, whitespace collapsed, length-capped.</summary>
        private static string CleanAuthorName(string inner)
        {
            if (string.IsNullOrEmpty(inner)) return "";

            string text = ModUpdateRules.StripHtml(inner).Replace('\n', ' ').Replace('\r', ' ');
            text = BlankRuns.Replace(text, " ").Trim();
            if (text.Length > 80) text = text.Substring(0, ModUpdateRules.CutPoint(text, 80)).Trim();
            return text;
        }

        /// <summary>Escapes the two characters VTML's tokenizer would mis-read (<c>&lt;</c>, <c>&gt;</c>) in a plain run; a bare <c>&amp;</c> is left as is, as <see cref="EncodeText"/> does.</summary>
        private static string VtmlEscape(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("<", "&lt;").Replace(">", "&gt;");
        }

        // ---------------------------------------------------------------- detail-view link schemes

        // The detail view's own links ride the richtext onLink mechanism with private schemes the
        // surfaces intercept BEFORE the external-link trust/open path, so they never reach a browser.
        // Real "<a href=...>" links in a description stay http/https and open as before.

        /// <summary>The href of the detail header's "Engage In Mod Drama" link (opens the mod page externally).</summary>
        public const string DramaLinkHref = "bettermods:drama";

        private const string AuthorHrefPrefix = "bettermods:author:";
        private const string TocHrefPrefix = "bettermods:toc:";

        /// <summary>True when <paramref name="href"/> is the "Engage In Mod Drama" link.</summary>
        public static bool IsDramaLinkHref(string href) => string.Equals(href, DramaLinkHref, StringComparison.Ordinal);

        /// <summary>The href of the clickable author name in the detail header (filters the list to that exact author).</summary>
        public static string AuthorFilterHref(string author)
        {
            return AuthorHrefPrefix + Uri.EscapeDataString(author ?? "");
        }

        /// <summary>True (with the author name) when <paramref name="href"/> is an author-filter link this class emitted.</summary>
        public static bool TryParseAuthorFilterHref(string href, out string author)
        {
            author = null;
            if (string.IsNullOrEmpty(href) || !href.StartsWith(AuthorHrefPrefix, StringComparison.Ordinal)) return false;
            try { author = Uri.UnescapeDataString(href.Substring(AuthorHrefPrefix.Length)); }
            catch (Exception) { return false; }
            return true;
        }

        /// <summary>The href of TOC entry <paramref name="index"/> (jumps the description to that header).</summary>
        public static string TocHref(int index)
        {
            return TocHrefPrefix + index.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>True (with the header index) when <paramref name="href"/> is a TOC jump link this class emitted.</summary>
        public static bool TryParseTocHref(string href, out int index)
        {
            index = -1;
            if (string.IsNullOrEmpty(href) || !href.StartsWith(TocHrefPrefix, StringComparison.Ordinal)) return false;
            return int.TryParse(href.Substring(TocHrefPrefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out index) && index >= 0;
        }

        // ---------------------------------------------------------------- description headers (TOC)

        /// <summary>One heading found in a rendered description, for the detail view's table-of-contents nav.</summary>
        public sealed class DescriptionHeader
        {
            /// <summary>The heading as it appears in the VTML (its inner markup kept).</summary>
            public string Vtml;

            /// <summary>The heading as plain text (markup stripped, entities decoded, one line), for the TOC label and for matching the laid-out richtext component.</summary>
            public string PlainText;
        }

        /// <summary>A standalone VTML line that is entirely a single bold run, i.e. a section heading.</summary>
        private static readonly Regex StrongLine = new Regex(@"^<strong>(.+?)</strong>$",
            RegexOptions.CultureInvariant | RegexOptions.Singleline, RegexTimeout);

        /// <summary>Strips any VTML/HTML tags from a run, leaving its plain inner text.</summary>
        private static readonly Regex AnyTag = new Regex(@"<[^>]*>", RegexOptions.CultureInvariant, RegexTimeout);

        /// <summary>Most headers a TOC will list (a guard against a pathological description).</summary>
        private const int MaxHeaders = 60;

        /// <summary>
        /// The section headings in a rendered description VTML, in document order, for the detail view's
        /// TOC nav. <see cref="HtmlToVtml"/> maps real heading tags (<c>h1..h6</c>) AND bold runs
        /// (<c>b</c>/<c>strong</c>) to a standalone <c>&lt;strong&gt;...&lt;/strong&gt;</c> line, so a
        /// heading is detected as a line that is ENTIRELY one bold run - this catches both real headings
        /// and the bold-standalone-line section titles the mod DB descriptions tend to use. The plain
        /// text is capped and blank/duplicate-adjacent lines dropped. Pure; never throws.
        /// </summary>
        public static List<DescriptionHeader> ExtractHeaders(string vtml)
        {
            List<DescriptionHeader> headers = new List<DescriptionHeader>();
            if (string.IsNullOrEmpty(vtml)) return headers;

            try
            {
                foreach (string rawLine in vtml.Split('\n'))
                {
                    if (headers.Count >= MaxHeaders) break;

                    string line = rawLine.Trim();
                    if (line.Length == 0) continue;

                    Match m = StrongLine.Match(line);
                    if (!m.Success) continue;

                    string inner = m.Groups[1].Value;
                    string plain = AnyTag.Replace(inner, "").Replace("&lt;", "<").Replace("&gt;", ">").Trim();
                    plain = BlankRuns.Replace(plain, " ");
                    if (plain.Length == 0) continue;
                    if (plain.Length > 80) plain = plain.Substring(0, ModUpdateRules.CutPoint(plain, 80)).Trim();

                    headers.Add(new DescriptionHeader { Vtml = inner, PlainText = plain });
                }
            }
            catch (Exception)
            {
                // A regex timeout or any other trouble degrades to whatever was found so far.
            }

            return headers;
        }
    }
}
