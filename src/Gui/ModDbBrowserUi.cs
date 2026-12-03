using System.Text;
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
    /// <para>ASCII only - Cairo's toy font API does no glyph fallback.</para>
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

        /// <summary>A list row's heading line: name, author and download count, ASCII and elided.</summary>
        public static string RowTitle(ModListItem item)
        {
            if (item == null) return "";

            StringBuilder sb = new StringBuilder();
            sb.Append(item.Name ?? "(unnamed)");
            if (!string.IsNullOrWhiteSpace(item.Author)) sb.Append("  -  by ").Append(item.Author);
            sb.Append("   (").Append(Count(item.Downloads)).Append(" downloads)");
            return ModUpdateRules.AsciiLine(sb.ToString(), 120);
        }

        /// <summary>A list row's second line: the summary, ASCII and elided; empty when there is none.</summary>
        public static string RowSummary(ModListItem item)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Summary)) return "";
            return ModUpdateRules.AsciiLine(item.Summary, 160);
        }

        // ---- custom row element pieces (GuiElementModRow) -----------------------
        // The row element pixel-elides each piece to the space it has, so these stay generously capped:
        // the char cap is only a safety fold to ASCII, not the display width.

        /// <summary>The row's bold title line: an "[installed]" marker then the mod name, ASCII.</summary>
        public static string RowName(ModListItem item, bool installed)
        {
            string name = item?.Name;
            string line = ModUpdateRules.AsciiLine(string.IsNullOrWhiteSpace(name) ? "(unnamed)" : name, 200);
            return installed ? "[installed]  " + line : line;
        }

        /// <summary>The row's right-aligned meta: the download count. ASCII.</summary>
        public static string RowMeta(ModListItem item)
        {
            if (item == null) return "";
            return Count(item.Downloads) + " downloads";
        }

        /// <summary>The row's second line: the author and the summary, ASCII. Empty when it has neither.</summary>
        public static string RowSubline(ModListItem item)
        {
            if (item == null) return "";

            string author = string.IsNullOrWhiteSpace(item.Author) ? null : "by " + item.Author;
            string summary = string.IsNullOrWhiteSpace(item.Summary) ? null : item.Summary;
            string joined = author != null && summary != null
                ? author + "  -  " + summary
                : author ?? summary ?? "";
            return ModUpdateRules.AsciiLine(joined, 300);
        }

        /// <summary>
        /// Splits the row subline into its three draw spans so the row can make the author name its own
        /// clickable hit-target: the literal <c>"by "</c> prefix, the author name (the clickable span,
        /// ASCII-folded for display), and the <c>" - summary"</c> remainder (empty when there is no
        /// summary). The three pieces concatenated read the same as <see cref="RowSubline"/>; the row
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

            author = ModUpdateRules.AsciiLine(item.Author, 120);
            if (author.Length == 0) return false;

            prefix = "by ";
            string sum = string.IsNullOrWhiteSpace(item.Summary) ? null : ModUpdateRules.AsciiLine(item.Summary, 300);
            summary = string.IsNullOrEmpty(sum) ? "" : " - " + sum;
            return true;
        }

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

                string label = ModUpdateRules.AsciiLine(r.Version, 28);
                if (!ModReleaseRules.IsTaggedFor(r, running))
                {
                    string tag = ModReleaseRules.NewestTag(r);
                    label += tag == null
                        ? "  (untested)"
                        : "  (for " + ModUpdateRules.AsciiLine(ModUpdateRules.GameVersionLabel(tag, running), 16) + ")";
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
            if (!string.IsNullOrWhiteSpace(author)) sb.Append("by ").Append(author).Append("   ");
            sb.Append(Count(downloads)).Append(" downloads   ").Append(Count(follows)).Append(" follows");
            return ModUpdateRules.AsciiLine(sb.ToString(), 160);
        }

        /// <summary>
        /// The detail header as clickable VTML (iteration 4): the author name as a link that filters the
        /// list to that exact author (<see cref="ModBrowseRules.AuthorFilterHref"/>), the download/follow
        /// counts, and the "Engage In Mod Drama" link that opens the mod's page on the website
        /// (<see cref="ModBrowseRules.DramaLinkHref"/>) - which is where the in-game comments used to be.
        /// The author text is ASCII-folded and VTML-escaped; the hrefs are private schemes the surfaces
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
                string safe = ModUpdateRules.AsciiLine(author, 60).Replace("<", "&lt;").Replace(">", "&gt;");
                sb.Append("by <a href=\"").Append(ModBrowseRules.AuthorFilterHref(author)).Append("\">").Append(safe).Append("</a>   ");
            }

            sb.Append(Count(downloads)).Append(" downloads   ").Append(Count(follows)).Append(" follows");
            sb.Append("      <a href=\"").Append(ModBrowseRules.DramaLinkHref).Append("\">Engage In Mod Drama</a>");
            return sb.ToString();
        }

        /// <summary>The count line under the search box ("N mods" / "N of M mods").</summary>
        public static string CountText(int shown, int total, bool filtering)
        {
            if (filtering) return shown + " of " + total + (total == 1 ? " mod" : " mods");
            return total + (total == 1 ? " mod" : " mods");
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
        /// The sort dropdown's options, in display order: each a (sort, direction) pair folded into one
        /// readable label. The dropdown's value is the option's index as a string; its name is the label.
        /// </summary>
        public static readonly (ModBrowseSort Sort, ModBrowseSortDirection Dir, string Label)[] SortOptions =
        {
            (ModBrowseSort.Downloads, ModBrowseSortDirection.Descending, "Downloads (most)"),
            (ModBrowseSort.Follows, ModBrowseSortDirection.Descending, "Follows (most)"),
            (ModBrowseSort.TrendingPoints, ModBrowseSortDirection.Descending, "Trending"),
            (ModBrowseSort.LastReleased, ModBrowseSortDirection.Descending, "Updated (newest)"),
            (ModBrowseSort.Comments, ModBrowseSortDirection.Descending, "Comments (most)"),
            (ModBrowseSort.Name, ModBrowseSortDirection.Ascending, "Name A-Z")
        };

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
            if (string.IsNullOrWhiteSpace(side)) return "Unknown";
            switch (side.Trim().ToLowerInvariant())
            {
                case "client": return "Client";
                case "server": return "Server";
                case "both":
                case "universal": return "Universal";
                default: return Capitalise(side.Trim());
            }
        }

        /// <summary>The friendly label for a mod DB <c>type</c> value (<c>externaltool</c> reads as "External tool"); unknowns are capitalised.</summary>
        public static string TypeDisplay(string type)
        {
            if (string.IsNullOrWhiteSpace(type)) return "Unknown";
            switch (type.Trim().ToLowerInvariant())
            {
                case "mod": return "Mod";
                case "externaltool": return "External tool";
                case "theme": return "Theme";
                default: return Capitalise(type.Trim());
            }
        }

        /// <summary>The installed-filter dropdown's label for each mode.</summary>
        public static string InstalledName(ModBrowseRules.ModInstalledFilter mode)
        {
            switch (mode)
            {
                case ModBrowseRules.ModInstalledFilter.InstalledOnly: return "Installed only";
                case ModBrowseRules.ModInstalledFilter.HasUpdateOnly: return "Has update only";
                case ModBrowseRules.ModInstalledFilter.NotInstalledOnly: return "Not installed";
                default: return "All mods";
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
            return "Page " + (pageZeroBased + 1) + " of " + (pageCount < 1 ? 1 : pageCount);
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

        /// <summary>
        /// Folds a VTML string to ASCII without touching its markup: every character past the printable
        /// ASCII range becomes '?', control characters other than newline become spaces, and the tags
        /// (which are ASCII) are left intact. The game's toy-font richtext has no glyph fallback, so the
        /// description text must be ASCII before it reaches Cairo.
        /// </summary>
        public static string AsciiVtml(string vtml)
        {
            if (string.IsNullOrEmpty(vtml)) return "";

            StringBuilder sb = new StringBuilder(vtml.Length);
            foreach (char c in vtml)
            {
                if (c == '\n')
                {
                    sb.Append(c);
                }
                else if (c < 0x20 || c == 0x7f)
                {
                    sb.Append(' ');
                }
                else if (c > 0x7e)
                {
                    sb.Append('?');
                }
                else
                {
                    sb.Append(c);
                }
            }

            return sb.ToString();
        }

        private static string Count(int value)
        {
            if (value >= 1_000_000) return (value / 1_000_000.0).ToString("0.#") + "M";
            if (value >= 1_000) return (value / 1_000.0).ToString("0.#") + "k";
            return value.ToString();
        }
    }
}
