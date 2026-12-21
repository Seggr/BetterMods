using BetterMods.Gui;
using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    public class ModDbBrowserUiTests
    {
        private static ModListItem Item(string name, string author = null, string summary = null,
            int downloads = 0, int follows = 0)
        {
            return new ModListItem { Name = name, Author = author, Summary = summary, Downloads = downloads, Follows = follows };
        }

        private static ModRelease Rel(string version, params string[] tags)
        {
            ModRelease r = new ModRelease { Version = version };
            if (tags != null) r.Tags.AddRange(tags);
            return r;
        }

        // ---------------------------------------------------------------- BuildVersionOptions

        [Fact]
        public void BuildVersionOptions_Values_AreTheVersionsInOrder()
        {
            ModRelease[] sorted = { Rel("2.0.0", "1.23.0"), Rel("1.9.0", "1.22.7"), Rel("1.8.0") };
            ModDbBrowserUi.BuildVersionOptions(sorted, "1.23.0", out string[] values, out _);
            Assert.Equal(new[] { "2.0.0", "1.9.0", "1.8.0" }, values);
        }

        [Fact]
        public void BuildVersionOptions_Names_CarryCompatHint()
        {
            // Running 1.23.0: the matching release has no hint; a 1.22-tagged one reads "(for 1.22)";
            // an untagged one reads "(untested)".
            ModRelease[] sorted = { Rel("2.0.0", "1.23.0"), Rel("1.9.0", "1.22.7"), Rel("1.8.0") };
            ModDbBrowserUi.BuildVersionOptions(sorted, "1.23.0", out _, out string[] names);
            Assert.Equal(new[] { "2.0.0", "1.9.0  (for 1.22)", "1.8.0  (untested)" }, names);
        }

        [Fact]
        public void BuildVersionOptions_WithinRunningMinor_HintIsTheFullTaggedVersion()
        {
            // On 1.23.1, a 1.23.0-tagged release is still "untested" for this patch, so the hint spells
            // out the full version (major.minor alone would read as the player's own line).
            ModRelease[] sorted = { Rel("1.0.0", "1.23.0") };
            ModDbBrowserUi.BuildVersionOptions(sorted, "1.23.1", out _, out string[] names);
            Assert.Equal(new[] { "1.0.0  (for 1.23.0)" }, names);
        }

        [Fact]
        public void BuildVersionOptions_NullOrEmpty_YieldsEmptyArrays()
        {
            ModDbBrowserUi.BuildVersionOptions(null, "1.23.0", out string[] values, out string[] names);
            Assert.Empty(values);
            Assert.Empty(names);

            ModDbBrowserUi.BuildVersionOptions(new ModRelease[0], "1.23.0", out values, out names);
            Assert.Empty(values);
            Assert.Empty(names);
        }

        // ---------------------------------------------------------------- RowTitle

        [Fact]
        public void RowTitle_Name_Author_And_CompactDownloads()
        {
            // DisplayLine collapses the padding runs to single spaces; 64378 -> "64.4k".
            Assert.Equal("ConfigLib - by Maltiez (64.4k downloads)",
                ModDbBrowserUi.RowTitle(Item("ConfigLib", author: "Maltiez", downloads: 64378)));
        }

        [Fact]
        public void RowTitle_NoAuthor_OmitsByClause()
        {
            Assert.Equal("ConfigLib (0 downloads)", ModDbBrowserUi.RowTitle(Item("ConfigLib")));
        }

        [Fact]
        public void RowTitle_NullItem_IsEmpty()
        {
            Assert.Equal("", ModDbBrowserUi.RowTitle(null));
        }

        [Fact]
        public void RowTitle_KeepsNonLatinName()
        {
            Assert.Equal("Café (0 downloads)", ModDbBrowserUi.RowTitle(Item("Café")));
        }

        // ---------------------------------------------------------------- RowSummary

        [Fact]
        public void RowSummary_ReturnsSummary()
        {
            Assert.Equal("A handy mod", ModDbBrowserUi.RowSummary(Item("x", summary: "A handy mod")));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void RowSummary_BlankOrMissing_IsEmpty(string summary)
        {
            Assert.Equal("", ModDbBrowserUi.RowSummary(Item("x", summary: summary)));
            Assert.Equal("", ModDbBrowserUi.RowSummary(null));
        }

        // ---------------------------------------------------------------- DetailHeader

        [Fact]
        public void DetailHeader_FromDetail()
        {
            ModDetail detail = new ModDetail { Author = "Maltiez", Downloads = 1500, Follows = 1200 };
            Assert.Equal("by Maltiez 1.5k downloads 1.2k follows",
                ModDbBrowserUi.DetailHeader(Item("x"), detail));
        }

        [Fact]
        public void DetailHeader_FallsBackToListItemWhenDetailBlankOrNull()
        {
            // detail null -> use the list item.
            Assert.Equal("by Bob 500 downloads 7 follows",
                ModDbBrowserUi.DetailHeader(Item("x", author: "Bob", downloads: 500, follows: 7), null));

            // detail present but its counts are 0 -> fall back to the list item's counts.
            ModDetail zeroed = new ModDetail { Author = null, Downloads = 0, Follows = 0 };
            Assert.Equal("by Bob 500 downloads 7 follows",
                ModDbBrowserUi.DetailHeader(Item("x", author: "Bob", downloads: 500, follows: 7), zeroed));
        }

        [Fact]
        public void DetailHeader_NoAuthor_OmitsByClause()
        {
            Assert.Equal("10 downloads 2 follows",
                ModDbBrowserUi.DetailHeader(Item("x", downloads: 10, follows: 2), null));
        }

        // ---------------------------------------------------------------- CountText

        [Theory]
        [InlineData(3, 10, true, "3 of 10 mods")]
        [InlineData(5, 1, true, "5 of 1 mod")]
        [InlineData(0, 10, false, "10 mods")]
        [InlineData(0, 1, false, "1 mod")]
        [InlineData(0, 0, false, "0 mods")]
        public void CountText_Cases(int shown, int total, bool filtering, string expected)
        {
            Assert.Equal(expected, ModDbBrowserUi.CountText(shown, total, filtering));
        }

        // ---------------------------------------------------------------- SortLabel / SortName

        [Theory]
        [InlineData(ModBrowseSort.Downloads, ModBrowseSortDirection.Descending, "Sort: Downloads v")]
        [InlineData(ModBrowseSort.Downloads, ModBrowseSortDirection.Ascending, "Sort: Downloads ^")]
        [InlineData(ModBrowseSort.Name, ModBrowseSortDirection.Ascending, "Sort: Name ^")]
        [InlineData(ModBrowseSort.TrendingPoints, ModBrowseSortDirection.Descending, "Sort: Trending v")]
        [InlineData(ModBrowseSort.LastReleased, ModBrowseSortDirection.Descending, "Sort: Updated v")]
        public void SortLabel_Cases(ModBrowseSort sort, ModBrowseSortDirection dir, string expected)
        {
            Assert.Equal(expected, ModDbBrowserUi.SortLabel(sort, dir));
        }

        [Theory]
        [InlineData(ModBrowseSort.Downloads, "Downloads")]
        [InlineData(ModBrowseSort.Follows, "Follows")]
        [InlineData(ModBrowseSort.Comments, "Comments")]
        [InlineData(ModBrowseSort.TrendingPoints, "Trending")]
        [InlineData(ModBrowseSort.LastReleased, "Updated")]
        [InlineData(ModBrowseSort.Name, "Name")]
        public void SortName_Cases(ModBrowseSort sort, string expected)
        {
            Assert.Equal(expected, ModDbBrowserUi.SortName(sort));
        }

        // ---------------------------------------------------------------- PageText

        [Theory]
        [InlineData(0, 3, "Page 1 of 3")]
        [InlineData(2, 3, "Page 3 of 3")]
        [InlineData(0, 0, "Page 1 of 1")]
        [InlineData(5, -2, "Page 6 of 1")]
        public void PageText_OneBased_AndClampsPageCount(int pageZeroBased, int pageCount, string expected)
        {
            Assert.Equal(expected, ModDbBrowserUi.PageText(pageZeroBased, pageCount));
        }

        // ---------------------------------------------------------------- DisplayVtml

        [Fact]
        public void DisplayVtml_KeepsUnicode_NewlinesAndMarkup()
        {
            Assert.Equal("<strong>Café 太郎</strong>\nLine ?",
                ModUpdateRules.DisplayVtml("<strong>Ca\u200bfé 太郎</strong>\nLine\u00a0\U0001F600"));
        }

        [Fact]
        public void DisplayVtml_ControlCharsBecomeSpaces_SpacesNotCollapsed()
        {
            Assert.Equal("a b", ModUpdateRules.DisplayVtml("a\tb"));
            // Unlike DisplayLine, DisplayVtml preserves runs of spaces (markup layout matters).
            Assert.Equal("a    b", ModUpdateRules.DisplayVtml("a    b"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void DisplayVtml_NullOrEmpty_IsEmpty(string vtml)
        {
            Assert.Equal("", ModUpdateRules.DisplayVtml(vtml));
        }

        // ---------------------------------------------------------------- CommentsLabel

        [Theory]
        [InlineData(ModCommentsState.Loading, 0, 0, "Comments (loading...)")]
        [InlineData(ModCommentsState.NotRequested, 0, 0, "Comments (loading...)")]
        [InlineData(ModCommentsState.Failed, 0, 0, "Comments (unavailable)")]
        [InlineData(ModCommentsState.Loaded, 0, 0, "Comments (none)")]
        [InlineData(ModCommentsState.Loaded, 1, 1, "Comments (1 comment)")]
        [InlineData(ModCommentsState.Loaded, 5, 5, "Comments (5 comments)")]
        // The list is capped client-side: when fewer are shown than exist, say so.
        [InlineData(ModCommentsState.Loaded, 50, 123, "Comments (showing 50 of 123 comments)")]
        [InlineData(ModCommentsState.Loaded, 1, 2, "Comments (showing 1 of 2 comments)")]
        public void CommentsLabel_Cases(ModCommentsState state, int shown, int total, string expected)
        {
            Assert.Equal(expected, ModDbBrowserUi.CommentsLabel(state, shown, total));
        }

        [Fact]
        public void CommentsLabel_LoadedNegativeTotal_IsNone()
        {
            Assert.Equal("Comments (none)", ModDbBrowserUi.CommentsLabel(ModCommentsState.Loaded, 0, -1));
        }

        // ---------------------------------------------------------------- CommentsPlaceholder

        [Theory]
        [InlineData(ModCommentsState.Loading, "Loading comments...")]
        [InlineData(ModCommentsState.NotRequested, "Loading comments...")]
        [InlineData(ModCommentsState.Failed, "Could not load comments from the mod DB.")]
        [InlineData(ModCommentsState.Loaded, "No comments yet.")]
        public void CommentsPlaceholder_Cases(ModCommentsState state, string expected)
        {
            Assert.Equal(expected, ModDbBrowserUi.CommentsPlaceholder(state));
        }

        // ---------------------------------------------------------------- RowName

        [Fact]
        public void RowName_NotInstalled_IsJustTheName()
        {
            Assert.Equal("ConfigLib", ModDbBrowserUi.RowName(Item("ConfigLib"), installed: false));
        }

        [Fact]
        public void RowName_Installed_PrefixesMarker()
        {
            Assert.Equal("[installed]  ConfigLib", ModDbBrowserUi.RowName(Item("ConfigLib"), installed: true));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void RowName_BlankName_IsUnnamed(string name)
        {
            Assert.Equal("(unnamed)", ModDbBrowserUi.RowName(Item(name), installed: false));
            Assert.Equal("[installed]  (unnamed)", ModDbBrowserUi.RowName(Item(name), installed: true));
        }

        [Fact]
        public void RowName_NullItem_IsUnnamed()
        {
            // Unlike RowMeta/RowSubline, RowName has no null-item early return: a null name
            // folds to "(unnamed)" the same as a blank one.
            Assert.Equal("(unnamed)", ModDbBrowserUi.RowName(null, installed: false));
        }

        [Fact]
        public void RowName_KeepsNonLatinName()
        {
            Assert.Equal("Café", ModDbBrowserUi.RowName(Item("Café"), installed: false));
            Assert.Equal("[installed]  Café", ModDbBrowserUi.RowName(Item("Café"), installed: true));
            Assert.Equal("(unnamed)", ModDbBrowserUi.RowName(Item("\u200b"), installed: false));
        }

        // ---------------------------------------------------------------- RowMeta

        [Theory]
        [InlineData(0, "0 downloads")]
        [InlineData(42, "42 downloads")]
        [InlineData(1500, "1.5k downloads")]
        [InlineData(64378, "64.4k downloads")]
        [InlineData(2_000_000, "2M downloads")]
        public void RowMeta_CompactDownloads(int downloads, string expected)
        {
            Assert.Equal(expected, ModDbBrowserUi.RowMeta(Item("x", downloads: downloads)));
        }

        [Fact]
        public void RowMeta_NullItem_IsEmpty()
        {
            Assert.Equal("", ModDbBrowserUi.RowMeta(null));
        }

        // ---------------------------------------------------------------- RowSubline

        [Fact]
        public void RowSubline_AuthorAndSummary_JoinedAndCollapsed()
        {
            // The "  -  " join survives DisplayLine as a single-spaced " - " (runs collapse).
            Assert.Equal("by Bob - A handy mod",
                ModDbBrowserUi.RowSubline(Item("x", author: "Bob", summary: "A handy mod")));
        }

        [Fact]
        public void RowSubline_AuthorOnly()
        {
            Assert.Equal("by Bob", ModDbBrowserUi.RowSubline(Item("x", author: "Bob")));
        }

        [Fact]
        public void RowSubline_SummaryOnly_HasNoByClause()
        {
            Assert.Equal("A handy mod", ModDbBrowserUi.RowSubline(Item("x", summary: "A handy mod")));
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData("", "   ")]
        public void RowSubline_NeitherAuthorNorSummary_IsEmpty(string author, string summary)
        {
            Assert.Equal("", ModDbBrowserUi.RowSubline(Item("x", author: author, summary: summary)));
        }

        [Fact]
        public void RowSubline_NullItem_IsEmpty()
        {
            Assert.Equal("", ModDbBrowserUi.RowSubline(null));
        }

        [Fact]
        public void RowSubline_KeepsNonLatinText()
        {
            Assert.Equal("by José - Déjà",
                ModDbBrowserUi.RowSubline(Item("x", author: "José", summary: "Déjà")));
        }

        // ---------------------------------------------------------------- RowSublineSpans

        [Fact]
        public void RowSublineSpans_AuthorAndSummary_ThreeSpans()
        {
            bool has = ModDbBrowserUi.RowSublineSpans(Item("x", author: "Bob", summary: "A handy mod"),
                out string prefix, out string author, out string summary);
            Assert.True(has);
            Assert.Equal("by ", prefix);
            Assert.Equal("Bob", author);
            Assert.Equal(" - A handy mod", summary);
        }

        [Fact]
        public void RowSublineSpans_AuthorOnly_SummarySpanEmpty()
        {
            bool has = ModDbBrowserUi.RowSublineSpans(Item("x", author: "Bob"),
                out string prefix, out string author, out string summary);
            Assert.True(has);
            Assert.Equal("by ", prefix);
            Assert.Equal("Bob", author);
            Assert.Equal("", summary);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void RowSublineSpans_NoAuthor_ReturnsFalseAndEmptyOuts(string author)
        {
            bool has = ModDbBrowserUi.RowSublineSpans(Item("x", author: author, summary: "A handy mod"),
                out string prefix, out string a, out string summary);
            Assert.False(has);
            Assert.Equal("", prefix);
            Assert.Equal("", a);
            Assert.Equal("", summary);
        }

        [Fact]
        public void RowSublineSpans_NullItem_ReturnsFalseAndEmptyOuts()
        {
            bool has = ModDbBrowserUi.RowSublineSpans(null, out string prefix, out string a, out string summary);
            Assert.False(has);
            Assert.Equal("", prefix);
            Assert.Equal("", a);
            Assert.Equal("", summary);
        }

        [Fact]
        public void RowSublineSpans_AuthorFoldsToEmpty_ReturnsFalse()
        {
            // Control chars pass IsNullOrWhiteSpace but DisplayLine maps them to spaces and trims them
            // away, leaving an empty author span -> no clickable target, so no spans.
            bool has = ModDbBrowserUi.RowSublineSpans(Item("x", author: "\u0001\u0002", summary: "A handy mod"),
                out string prefix, out string author, out string summary);
            Assert.False(has);
            Assert.Equal("", prefix);
            Assert.Equal("", author);
            Assert.Equal("", summary);
        }

        [Fact]
        public void RowSublineSpans_KeepsNonLatinAuthor()
        {
            bool has = ModDbBrowserUi.RowSublineSpans(Item("x", author: "José"),
                out _, out string author, out _);
            Assert.True(has);
            Assert.Equal("José", author);
        }

        [Theory]
        [InlineData("Bob", "A handy mod")]
        [InlineData("Bob", null)]
        [InlineData("José", "Déjà")]
        public void RowSublineSpans_SpansConcatenateToRowSubline(string author, string summary)
        {
            ModListItem item = Item("x", author: author, summary: summary);
            Assert.True(ModDbBrowserUi.RowSublineSpans(item, out string p, out string a, out string s));
            Assert.Equal(ModDbBrowserUi.RowSubline(item), p + a + s);
        }

        // ---------------------------------------------------------------- DefaultSortIndex

        [Fact]
        public void DefaultSortIndex_PointsAtTrending()
        {
            Assert.Equal(ModBrowseSort.TrendingPoints,
                ModDbBrowserUi.SortOptions[ModDbBrowserUi.DefaultSortIndex].Sort);
        }

        [Fact]
        public void DefaultSortIndex_IsWithinSortOptions()
        {
            Assert.InRange(ModDbBrowserUi.DefaultSortIndex, 0, ModDbBrowserUi.SortOptions.Length - 1);
        }

        // ---------------------------------------------------------------- element keys

        [Fact]
        public void RowKey_And_VersionKey_AreIndexed()
        {
            Assert.Equal("bettermods-browse-row-3", ModDbBrowserUi.RowKey(3));
            Assert.Equal("bettermods-browse-ver-2", ModDbBrowserUi.VersionKey(2));
        }
    }
}
