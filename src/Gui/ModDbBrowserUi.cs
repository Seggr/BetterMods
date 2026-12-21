using System.Text;
using BetterMods.Localization;
using BetterMods.Updates;

namespace BetterMods.Gui
{
    /// <summary>
    /// The shared vocabulary of the in-game mod DB browser: the element keys both surfaces compose by,
    /// and the pure text builders that decide what a list row, the detail header and the controls say.
    /// <para>
    /// Phase 1 ships only the main-menu surface (<see cref="GuiScreenModDbBrowser"/>); the in-game
    /// dialog is Phase 2. The keys and builders live here, not on the screen, so that second surface
    /// reuses them unchanged - the same split as <see cref="ModsScreenProfileUi"/> and
    /// <see cref="GuiDialogModProfiles"/>. No GUI or I/O dependency; safe to unit-test.
    /// </para>
    /// <para>Our own wording is ASCII (Cairo's toy font API does no glyph fallback); text from outside goes through <c>ModUpdateRules.DisplayLine</c>.</para>
    /// <para>The builders neither surface uses any more (<see cref="SortLabel"/> and the comments panel's) are English only.</para>
    /// </summary>
    internal static class ModDbBrowserUi
    {
        // ---- shared element keys ------------------------------------------------

        public const string TitleKey = "bettermods-browse-title";
        public const string SearchKey = "bettermods-browse-search";
        public const string SortKey = "bettermods-browse-sort";
        public const string CountKey = "bettermods-browse-count";
        public const string StatusKey = "bettermods-browse-status";
        public const string ScrollbarKey = "scrollbar";
        public const string BodyKey = "bettermods-browse-body";
        public const string BackKey = "bettermods-browse-back";
        public const string RefreshKey = "bettermods-browse-refresh";
        public const string PrevKey = "bettermods-browse-prev";
        public const string NextKey = "bettermods-browse-next";
        public const string PageKey = "bettermods-browse-page";
        public const string OpenPageKey = "bettermods-browse-openpage";
        public const string InstallKey = "bettermods-browse-install";

        /// <summary>The detail view's install-version dropdown (iteration 3: replaces the per-version button row).</summary>
        public const string InstallVersionKey = "bettermods-browse-installversion";

        // Filter bar (iteration 2): the sort control is now a dropdown (still SortKey), joined by the
        // side/type/tags/installed/compat dropdowns and a Clear filters button. Both surfaces compose
        // the whole bar through ModDbBrowserLayout.AddTopBar, so these keys live here beside the rest.
        public const string SideKey = "bettermods-browse-side";
        public const string TypeKey = "bettermods-browse-type";
        public const string TagsKey = "bettermods-browse-tags";
        public const string InstalledKey = "bettermods-browse-installed";
        public const string CompatKey = "bettermods-browse-compat";
        public const string ClearKey = "bettermods-browse-clear";

        // Comments panel (removed in iteration 4 - the in-game comments were dropped and the detail view
        // links out to the mod page's comments instead; see "Engage In Mod Drama"). The keys stay so the
        // now-unwired comments layout helper still compiles.
        public const string CommentsLabelKey = "bettermods-browse-commentslabel";
        public const string CommentsBodyKey = "bettermods-browse-commentsbody";
        public const string CommentsScrollbarKey = "bettermods-browse-commentsscroll";
        public const string RespondKey = "bettermods-browse-respond";

        /// <summary>The detail header richtext (author name link + stats + the "Engage In Mod Drama" link).</summary>
        public const string DetailHeaderKey = "bettermods-browse-detailheader";

        /// <summary>The detail view's left-hand table-of-contents nav richtext (iteration 4).</summary>
        public const string TocBodyKey = "bettermods-browse-toc";

        /// <summary>The TOC nav's scrollbar (iteration 5): present only when the entry list overflows its column.</summary>
        public const string TocScrollbarKey = "bettermods-browse-tocscroll";

        /// <summary>The element key of list row <paramref name="index"/>'s entry button.</summary>
        public static string RowKey(int index) => "bettermods-browse-row-" + index;

        /// <summary>The element key of detail version button <paramref name="index"/>.</summary>
        public static string VersionKey(int index) => "bettermods-browse-ver-" + index;

        // ---- text builders ------------------------------------------------------

        /// <summary>A list row's heading line: name, author and download count, made safe to show and elided.</summary>
        public static string RowTitle(ModListItem item)
        {
            if (item == null) return "";

            StringBuilder sb = new StringBuilder();
            sb.Append(item.Name ?? Tr.T("(unnamed)"));
            if (!string.IsNullOrWhiteSpace(item.Author)) sb.Append("  -  ").Append(ByAuthor(item.Author));
            sb.Append("   (").Append(Downloads(item.Downloads)).Append(')');
            return ModUpdateRules.DisplayLine(sb.ToString(), 120);
        }

        /// <summary>A list row's second line: the summary, made safe to show and elided; empty when there is none.</summary>
        public static string RowSummary(ModListItem item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Summary)) return "";
            return ModUpdateRules.DisplayLine(item.Summary, 160);
        }

        // ---- custom row element pieces (GuiElementModRow) -----------------------
        // The row element pixel-elides each piece to the space it has, so these stay generously capped:
        // the char cap only bounds the work, it is not the display width.

        /// <summary>The row's bold title line: an "[installed]" marker then the mod name.</summary>
        public static string RowName(ModListItem item, bool installed)
        {
            string name = item?.Name;
            string line = ModUpdateRules.DisplayLine(name, 200);
            if (line.Length == 0) line = Tr.T("(unnamed)"); // tr: a mod without a name
            return installed ? Tr.T("[installed]") + "  " + line : line; // tr: in front of the name of a mod the player has
        }

        /// <summary>The row's right-aligned meta: the download count.</summary>
        public static string RowMeta(ModListItem item)
        {
            if (item == null) return "";
            return Downloads(item.Downloads);
        }

        /// <summary>The row's second line: the author and the summary. Empty when it has neither.</summary>
        public static string RowSubline(ModListItem item)
        {
            if (item == null) return "";

            string author = string.IsNullOrWhiteSpace(item.Author) ? null : ByAuthor(item.Author);
            string summary = string.IsNullOrWhiteSpace(item.Summary) ? null : item.Summary;
            string joined = author != null && summary != null
                ? author + "  -  " + summary
                : author ?? summary ?? "";
            return ModUpdateRules.DisplayLine(joined, 300);
        }

        /// <summary>
        /// Splits the row subline into its three draw spans so the row can make the author name its own
        /// clickable hit-target: what stands before the name (<c>"by "</c>), the author name (the clickable
        /// span, made safe to show), and the remainder: what a translation puts after the name, then
        /// <c>" - summary"</c> when there is one. The three pieces concatenated read the same as <see cref="RowSubline"/>; the row
        /// pixel-elides each piece to the width it has. Returns false (and leaves the outs empty) when the
        /// item carries no author, in which case the row draws the summary-only subline as a single
        /// non-clickable run. Pure; never throws.
        /// </summary>
        public static bool RowSublineSpans(ModListItem item, out string prefix, out string author, out string summary)
        {
            prefix = "";
            author = "";
            summary = "";
            if (item == null || string.IsNullOrWhiteSpace(item.Author)) return false;

            author = ModUpdateRules.DisplayLine(item.Author, 120);
            if (author.Length == 0) return false;

            // A control character marks where the translation puts the name; DisplayLine left none in it.
            string[] around = ByAuthor("\u0001").Split('\u0001');
            prefix = around[0];
            string suffix = around.Length > 1 ? around[1] : "";

            string sum = string.IsNullOrWhiteSpace(item.Summary) ? null : ModUpdateRules.DisplayLine(item.Summary, 300);
            summary = string.IsNullOrEmpty(sum) ? suffix : suffix + " - " + sum;
            return true;
        }

        private static string ByAuthor(string author) => Tr.T("by {0}", author); // tr: {0} is the mod's author

        private static string Downloads(int value)
        {
            // tr: {1} is the number, shortened from 1000 on: 12.3k
            return Tr.N(PluralCount(value), "{1} downloads", "{1} downloads", Count(value));
        }

        private static string Follows(int value)
        {
            // tr: how many people follow the mod on the mod DB; {1} is the number, shortened from 1000 on: 12.3k
            return Tr.N(PluralCount(value), "{1} follows", "{1} follows", Count(value));
        }

        /// <summary>The number whose plural form fits what <see cref="Count"/> shows: "1k" is a thousand, also for 1001.</summary>
        private static int PluralCount(int value) => value >= 1_000 ? 1_000 : value;

        /// <summary>
        /// The install-version dropdown's parallel value/name arrays for <paramref name="sortedNewestFirst"/>
        /// (newest first). The value is the release version (unique, what the installer keys on); the name
        /// is the version plus, when it is not tagged for <paramref name="running"/>, a short "(for 1.22)"
        /// / "(untested)" hint so the player sees compatibility in the list. Never throws.
        /// </summary>
        public static void BuildVersionOptions(System.Collections.Generic.IReadOnlyList<ModRelease> sortedNewestFirst, string running, out string[] values, out string[] names)
        {
            int n = sortedNewestFirst?.Count ?? 0;
            values = new string[n];
            names = new string[n];
            for (int i = 0; i < n; i++)
            {
                ModRelease r = sortedNewestFirst[i];
                values[i] = r.Version;

                string label = ModUpdateRules.DisplayLine(r.Version, 28);
                if (!ModReleaseRules.IsTaggedFor(r, running))
                {
                    string tag = ModReleaseRules.NewestTag(r);
                    label += tag == null
                        // tr: after a mod version that names no game version
                        ? "  " + Tr.T("(untested)")
                        // tr: after a mod version; {0} is a game version
                        : "  " + Tr.T("(for {0})", ModUpdateRules.DisplayLine(ModUpdateRules.GameVersionLabel(tag, running), 16));
                }

                names[i] = label;
            }
        }

        /// <summary>The detail header line: author, downloads and follows.</summary>
        public static string DetailHeader(ModListItem item, ModDetail detail)
        {
            string author = detail?.Author ?? item?.Author;
            int downloads = detail?.Downloads > 0 ? detail.Downloads : item?.Downloads ?? 0;
            int follows = detail?.Follows > 0 ? detail.Follows : item?.Follows ?? 0;

            StringBuilder sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(author)) sb.Append(ByAuthor(author)).Append("   ");
            sb.Append(Downloads(downloads)).Append("   ").Append(Follows(follows));
            return ModUpdateRules.DisplayLine(sb.ToString(), 160);
        }

        /// <summary>
        /// The detail header as clickable VTML (iteration 4): the author name as a link that filters the
        /// list to that exact author (<see cref="ModBrowseRules.AuthorFilterHref"/>), the download/follow
        /// counts, and the "Engage In Mod Drama" link that opens the mod's page on the website
        /// (<see cref="ModBrowseRules.DramaLinkHref"/>) - which is where the in-game comments used to be.
        /// The author text is made safe to show and VTML-escaped; the hrefs are private schemes the surfaces
        /// intercept before any browser-open. Pure; never throws.
        /// </summary>
        public static string DetailHeaderVtml(ModListItem item, ModDetail detail)
        {
            string author = detail?.Author ?? item?.Author;
            int downloads = detail?.Downloads > 0 ? detail.Downloads : item?.Downloads ?? 0;
            int follows = detail?.Follows > 0 ? detail.Follows : item?.Follows ?? 0;

            StringBuilder sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(author))
            {
                string safe = ModUpdateRules.DisplayLine(author, 60).Replace("<", "&lt;").Replace(">", "&gt;");
                sb.Append(ByAuthor("<a href=\"" + ModBrowseRules.AuthorFilterHref(author) + "\">" + safe + "</a>")).Append("   ");
            }

            sb.Append(Downloads(downloads)).Append("   ").Append(Follows(follows));
            // tr: a joke; the link opens the comments on the mod's web page
            sb.Append("      <a href=\"").Append(ModBrowseRules.DramaLinkHref).Append("\">").Append(Tr.T("Engage In Mod Drama")).Append("</a>");
            return sb.ToString();
        }

        /// <summary>The count line under the search box ("N mods" / "N of M mods").</summary>
        public static string CountText(int shown, int total, bool filtering)
        {
            // tr: {0} is how many there are, {1} how many the filters leave
            if (filtering) return Tr.N(total, "{1} of {0} mod", "{1} of {0} mods", shown);
            return Tr.N(total, "{0} mod", "{0} mods");
        }

        /// <summary>The sort button's label for the current order.</summary>
        public static string SortLabel(ModBrowseSort sort, ModBrowseSortDirection direction)
        {
            string arrow = direction == ModBrowseSortDirection.Descending ? " v" : " ^";
            return "Sort: " + SortName(sort) + arrow;
        }

        public static string SortName(ModBrowseSort sort)
        {
            switch (sort)
            {
                case ModBrowseSort.Downloads: return "Downloads";
                case ModBrowseSort.Follows: return "Follows";
                case ModBrowseSort.Comments: return "Comments";
                case ModBrowseSort.TrendingPoints: return "Trending";
                case ModBrowseSort.LastReleased: return "Updated";
                case ModBrowseSort.Name: return "Name";
                default: return "Downloads";
            }
        }

        /// <summary>
        /// The sort dropdown's options, in display order: each a (sort, direction) pair. The dropdown's
        /// value is the option's index as a string; its name is <see cref="SortOptionLabel"/>.
        /// </summary>
        public static readonly (ModBrowseSort Sort, ModBrowseSortDirection Dir)[] SortOptions =
        {
            (ModBrowseSort.Downloads, ModBrowseSortDirection.Descending),
            (ModBrowseSort.Follows, ModBrowseSortDirection.Descending),
            (ModBrowseSort.TrendingPoints, ModBrowseSortDirection.Descending),
            (ModBrowseSort.LastReleased, ModBrowseSortDirection.Descending),
            (ModBrowseSort.Comments, ModBrowseSortDirection.Descending),
            (ModBrowseSort.Name, ModBrowseSortDirection.Ascending)
        };

        /// <summary>What the sort dropdown calls the option for <paramref name="sort"/>, its direction included.</summary>
        public static string SortOptionLabel(ModBrowseSort sort)
        {
            switch (sort)
            {
                case ModBrowseSort.Follows: return Tr.T("Follows (most)"); // tr: sort order; max 20
                case ModBrowseSort.TrendingPoints: return Tr.T("Trending"); // tr: sort order; max 20
                case ModBrowseSort.LastReleased: return Tr.T("Updated (newest)"); // tr: sort order; max 20
                case ModBrowseSort.Comments: return Tr.T("Comments (most)"); // tr: sort order; max 20
                case ModBrowseSort.Name: return Tr.T("Name A-Z"); // tr: sort order; max 20
                default: return Tr.T("Downloads (most)"); // tr: sort order; max 20
            }
        }

        /// <summary>
        /// Index into <see cref="SortOptions"/> of the order the browser opens on. Trending
        /// (<see cref="ModBrowseSort.TrendingPoints"/>) matches the mod DB's own default landing order;
        /// falls back to 0 if that option is ever removed. Drives both the first list build and the
        /// Sort dropdown's initial selection on both surfaces.
        /// </summary>
        public static readonly int DefaultSortIndex = ResolveDefaultSortIndex();

        private static int ResolveDefaultSortIndex()
        {
            for (int i = 0; i < SortOptions.Length; i++)
            {
                if (SortOptions[i].Sort == ModBrowseSort.TrendingPoints) return i;
            }
            return 0;
        }

        /// <summary>The friendly label for a mod DB <c>side</c> value (<c>both</c> reads as "Universal"); unknowns are capitalised.</summary>
        public static string SideDisplay(string side)
        {
            if (string.IsNullOrWhiteSpace(side)) return Tr.T("Unknown");
            switch (side.Trim().ToLowerInvariant())
            {
                case "client": return Tr.T("Client"); // tr: where a mod runs; max 12
                case "server": return Tr.T("Server"); // tr: where a mod runs; max 12
                case "both":
                case "universal": return Tr.T("Universal"); // tr: a mod that runs on client and server; max 12
                default: return Capitalise(side.Trim());
            }
        }

        /// <summary>The friendly label for a mod DB <c>type</c> value (<c>externaltool</c> reads as "External tool"); unknowns are capitalised.</summary>
        public static string TypeDisplay(string type)
        {
            if (string.IsNullOrWhiteSpace(type)) return Tr.T("Unknown");
            switch (type.Trim().ToLowerInvariant())
            {
                case "mod": return Tr.T("Mod"); // tr: a kind of download on the mod DB; max 15
                case "externaltool": return Tr.T("External tool"); // tr: a kind of download on the mod DB; max 15
                case "theme": return Tr.T("Theme"); // tr: a kind of download on the mod DB; max 15
                default: return Capitalise(type.Trim());
            }
        }

        /// <summary>The installed-filter dropdown's label for each mode.</summary>
        public static string InstalledName(ModBrowseRules.ModInstalledFilter mode)
        {
            switch (mode)
            {
                case ModBrowseRules.ModInstalledFilter.InstalledOnly: return Tr.T("Installed only"); // tr: which mods to show; max 16
                case ModBrowseRules.ModInstalledFilter.HasUpdateOnly: return Tr.T("Has update only"); // tr: which mods to show; max 16
                case ModBrowseRules.ModInstalledFilter.NotInstalledOnly: return Tr.T("Not installed"); // tr: which mods to show; max 16
                default: return Tr.T("All mods"); // tr: which mods to show; max 16
            }
        }

        private static string Capitalise(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return char.ToUpperInvariant(text[0]) + (text.Length > 1 ? text.Substring(1) : "");
        }

        /// <summary>"Page i of n", one-based.</summary>
        public static string PageText(int pageZeroBased, int pageCount)
        {
            return Tr.T("Page {0} of {1}", pageZeroBased + 1, pageCount < 1 ? 1 : pageCount); // tr: max 24
        }

        /// <summary>The comments panel's heading line, including the count once it is known.</summary>
        public static string CommentsLabel(ModCommentsState state, int shown, int total)
        {
            switch (state)
            {
                case ModCommentsState.Loading:
                case ModCommentsState.NotRequested:
                    return "Comments (loading...)";
                case ModCommentsState.Failed:
                    return "Comments (unavailable)";
                default:
                    if (total <= 0) return "Comments (none)";
                    string count = total == 1 ? "1 comment" : total + " comments";
                    // The DB caps the list client-side; say so when more exist than are shown.
                    return shown < total ? "Comments (showing " + shown + " of " + count + ")" : "Comments (" + count + ")";
            }
        }

        /// <summary>The body the comments panel shows for a state that has no comments to list (loading, failed, empty).</summary>
        public static string CommentsPlaceholder(ModCommentsState state)
        {
            switch (state)
            {
                case ModCommentsState.Loading:
                case ModCommentsState.NotRequested:
                    return "Loading comments...";
                case ModCommentsState.Failed:
                    return "Could not load comments from the mod DB.";
                default:
                    return "No comments yet.";
            }
        }

        private static string Count(int value)
        {
            if (value >= 1_000_000) return (value / 1_000_000.0).ToString("0.#") + "M";
            if (value >= 1_000) return (value / 1_000.0).ToString("0.#") + "k";
            return value.ToString();
        }
    }
}
