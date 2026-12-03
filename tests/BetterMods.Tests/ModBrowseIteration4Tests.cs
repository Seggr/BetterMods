using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Gui;
using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// Iteration 4 of the in-game mod DB browser: the exact-author list slice
    /// (<see cref="ModBrowseRules.ByAuthor"/>), the <c>Author</c> facet on
    /// <see cref="ModBrowseRules.ModBrowseFilter"/>, the description table-of-contents
    /// (<see cref="ModBrowseRules.ExtractHeaders"/>), the single-spaced bullet fix in
    /// <see cref="ModBrowseRules.HtmlToVtml"/>, the private detail-view link schemes, and the
    /// detail header's VTML (<see cref="ModDbBrowserUi.DetailHeaderVtml"/>).
    /// </summary>
    public class ModBrowseIteration4Tests
    {
        private static ModListItem Item(
            string name, string author = null, string side = null, string type = null,
            string[] modIds = null, string[] tags = null, int downloads = 0, int follows = 0)
        {
            ModListItem item = new ModListItem
            {
                Name = name,
                Author = author,
                Side = side,
                Type = type,
                Downloads = downloads,
                Follows = follows
            };
            if (modIds != null) item.ModIdStrs.AddRange(modIds);
            if (tags != null) item.Tags.AddRange(tags);
            return item;
        }

        private static string[] Names(IEnumerable<ModListItem> items) => items.Select(i => i.Name).ToArray();

        // ================================================================ ByAuthor

        private static List<ModListItem> AuthorItems() => new List<ModListItem>
        {
            Item("A", author: "Maltiez", modIds: new[] { "a" }),
            Item("B", author: "maltiez"),              // different case, same author
            Item("C", author: "  Maltiez  "),          // padded, same author (item side trimmed)
            Item("D", author: "Other"),
            Item("E", author: null),                   // null author
            null                                       // a null entry in the list
        };

        [Fact]
        public void ByAuthor_ExactMatch_IsCaseInsensitiveAndTrimmedBothSides()
        {
            Assert.Equal(new[] { "A", "B", "C" }, Names(ModBrowseRules.ByAuthor(AuthorItems(), "Maltiez")));
            // The wanted author is trimmed and matched case-insensitively too.
            Assert.Equal(new[] { "A", "B", "C" }, Names(ModBrowseRules.ByAuthor(AuthorItems(), "   maltiez   ")));
        }

        [Fact]
        public void ByAuthor_DoesNotMatchOnSubstring()
        {
            // Unlike the free-text search, ByAuthor is an EXACT match: "Malt" is not "Maltiez".
            Assert.Empty(ModBrowseRules.ByAuthor(AuthorItems(), "Malt"));
        }

        [Fact]
        public void ByAuthor_NullOrBlankAuthor_MatchesEverything()
        {
            // Null/blank wanted author keeps every item (the null entry is skipped, not matched).
            Assert.Equal(new[] { "A", "B", "C", "D", "E" }, Names(ModBrowseRules.ByAuthor(AuthorItems(), null)));
            Assert.Equal(new[] { "A", "B", "C", "D", "E" }, Names(ModBrowseRules.ByAuthor(AuthorItems(), "   ")));
        }

        [Fact]
        public void ByAuthor_NullAuthorItem_NeverMatchesANamedAuthor()
        {
            // Item "E" carries a null author; asking for a concrete author excludes it (and never throws).
            Assert.DoesNotContain("E", Names(ModBrowseRules.ByAuthor(AuthorItems(), "Maltiez")));
            Assert.DoesNotContain("E", Names(ModBrowseRules.ByAuthor(AuthorItems(), "Other")));
        }

        [Fact]
        public void ByAuthor_NullList_IsEmpty()
        {
            Assert.Empty(ModBrowseRules.ByAuthor(null, "Maltiez"));
        }

        // ================================================================ Filter with the Author facet

        private static List<ModListItem> FacetItems() => new List<ModListItem>
        {
            Item("Alpha", author: "Maltiez", side: "client", type: "mod", modIds: new[] { "alpha" }, tags: new[] { "QoL" }),
            Item("Beta",  author: "maltiez", side: "server", type: "mod", modIds: new[] { "beta" },  tags: new[] { "Worldgen" }),
            Item("Gamma", author: "Other",   side: "client", type: "mod", modIds: new[] { "gamma" }, tags: new[] { "QoL" })
        };

        private static string[] Facet(ModBrowseRules.ModBrowseFilter f, string text = null,
            string[] installed = null, string[] hasUpdate = null)
            => Names(ModBrowseRules.Filter(FacetItems(), text, f, installed, hasUpdate));

        [Fact]
        public void Filter_Author_IsExactCaseInsensitiveTrimmed()
        {
            // Both Maltiez mods, matched case-insensitively; "Other" excluded.
            Assert.Equal(new[] { "Alpha", "Beta" },
                Facet(new ModBrowseRules.ModBrowseFilter { Author = "Maltiez" }));
            Assert.Equal(new[] { "Alpha", "Beta" },
                Facet(new ModBrowseRules.ModBrowseFilter { Author = "  maltiez  " }));
        }

        [Fact]
        public void Filter_Author_IntersectsWithText()
        {
            // Author AND free text: only the mod whose name also carries the term.
            Assert.Equal(new[] { "Alpha" },
                Facet(new ModBrowseRules.ModBrowseFilter { Author = "Maltiez" }, text: "alpha"));
        }

        [Fact]
        public void Filter_Author_IntersectsWithSide()
        {
            Assert.Equal(new[] { "Beta" },
                Facet(new ModBrowseRules.ModBrowseFilter { Author = "Maltiez", Side = "server" }));
        }

        [Fact]
        public void Filter_Author_IntersectsWithTypeAndTags()
        {
            // type=mod keeps both Maltiez mods, the Worldgen tag then narrows to Beta.
            Assert.Equal(new[] { "Beta" },
                Facet(new ModBrowseRules.ModBrowseFilter { Author = "Maltiez", Type = "mod", AnyTags = new[] { "Worldgen" } }));
        }

        [Fact]
        public void Filter_Author_IntersectsWithInstalled()
        {
            ModBrowseRules.ModBrowseFilter f = new ModBrowseRules.ModBrowseFilter
            {
                Author = "Maltiez",
                Installed = ModBrowseRules.ModInstalledFilter.InstalledOnly
            };
            Assert.Equal(new[] { "Beta" }, Facet(f, installed: new[] { "beta" }));
        }

        [Fact]
        public void Filter_Author_BlankIsAny_IncludedInIsEmpty()
        {
            // A blank Author narrows nothing, so the filter is still "empty" and the whole list passes.
            Assert.True(new ModBrowseRules.ModBrowseFilter { Author = "   " }.IsEmpty);
            Assert.Equal(new[] { "Alpha", "Beta", "Gamma" },
                Facet(new ModBrowseRules.ModBrowseFilter { Author = "   " }));
            // A set Author makes it non-empty.
            Assert.False(new ModBrowseRules.ModBrowseFilter { Author = "Maltiez" }.IsEmpty);
        }

        // ================================================================ ExtractHeaders

        [Fact]
        public void ExtractHeaders_PicksRealHeadingsAndStandaloneBold_NotInlineBold()
        {
            // h2 -> a standalone bold line (a heading); a standalone <b> -> also a heading; an inline <b>
            // in the middle of a sentence must NOT be picked up.
            string vtml = ModBrowseRules.HtmlToVtml(
                "<h2>Features</h2><p>Intro with <b>inline</b> bold.</p><b>Standalone</b>");

            List<ModBrowseRules.DescriptionHeader> headers = ModBrowseRules.ExtractHeaders(vtml);

            Assert.Equal(new[] { "Features", "Standalone" }, headers.Select(h => h.PlainText).ToArray());
            Assert.DoesNotContain(headers, h => h.PlainText.Contains("inline"));
        }

        [Fact]
        public void ExtractHeaders_StripsInnerMarkupToPlainText_KeepsVtml()
        {
            // A heading line that itself carries inline markup: Vtml keeps it, PlainText strips it.
            List<ModBrowseRules.DescriptionHeader> headers =
                ModBrowseRules.ExtractHeaders("<strong>Hello <i>world</i></strong>");

            ModBrowseRules.DescriptionHeader h = Assert.Single(headers);
            Assert.Equal("Hello <i>world</i>", h.Vtml);
            Assert.Equal("Hello world", h.PlainText);
        }

        [Fact]
        public void ExtractHeaders_IgnoresBlankAndNonStrongLines()
        {
            List<ModBrowseRules.DescriptionHeader> headers =
                ModBrowseRules.ExtractHeaders("a normal paragraph\n\n<strong>Heading</strong>\nmore text");

            ModBrowseRules.DescriptionHeader h = Assert.Single(headers);
            Assert.Equal("Heading", h.PlainText);
        }

        [Fact]
        public void ExtractHeaders_HonoursLengthCap()
        {
            string line = "<strong>" + new string('a', 100) + "</strong>";
            ModBrowseRules.DescriptionHeader h = Assert.Single(ModBrowseRules.ExtractHeaders(line));
            Assert.Equal(80, h.PlainText.Length);
        }

        [Fact]
        public void ExtractHeaders_HonoursMaxHeadersCap()
        {
            // 70 standalone bold lines; the TOC caps at 60.
            string vtml = string.Join("\n",
                Enumerable.Range(0, 70).Select(i => "<strong>H" + i + "</strong>"));
            Assert.Equal(60, ModBrowseRules.ExtractHeaders(vtml).Count);
        }

        [Fact]
        public void ExtractHeaders_NullOrEmpty_IsEmpty()
        {
            Assert.Empty(ModBrowseRules.ExtractHeaders(null));
            Assert.Empty(ModBrowseRules.ExtractHeaders(""));
        }

        // ================================================================ HtmlToVtml bullet spacing

        [Fact]
        public void HtmlToVtml_ConsecutiveListItems_AreSingleSpaced_NoSourceNewlines()
        {
            // The real case: two bullets with nothing between them in the source.
            Assert.Equal("- Download Carry On\n- Download CarryOnLib",
                ModBrowseRules.HtmlToVtml("<ul><li>Download Carry On</li><li>Download CarryOnLib</li></ul>"));
        }

        [Fact]
        public void HtmlToVtml_ConsecutiveListItems_AreSingleSpaced_WithSourceNewlines()
        {
            // Same contract when the author's HTML has newlines between the <li> tags.
            Assert.Equal("- Download Carry On\n- Download CarryOnLib",
                ModBrowseRules.HtmlToVtml("<ul>\n<li>Download Carry On</li>\n<li>Download CarryOnLib</li>\n</ul>"));
        }

        [Fact]
        public void HtmlToVtml_BlankLineBeforeFirstBullet_IsPreserved()
        {
            // The separation from the paragraph above the list stays a blank line; only the gaps BETWEEN
            // items collapse to a single newline.
            Assert.Equal("Intro\n\n- one\n- two",
                ModBrowseRules.HtmlToVtml("<p>Intro</p><ul><li>one</li><li>two</li></ul>"));
        }

        // ================================================================ detail-view link schemes

        [Theory]
        [InlineData("Maltiez")]
        [InlineData("Author Name")]      // spaces
        [InlineData("A & B")]            // ampersand
        [InlineData("Café déjà vu")]     // non-ascii
        [InlineData("")]                 // empty
        public void AuthorFilterHref_RoundTrips(string author)
        {
            string href = ModBrowseRules.AuthorFilterHref(author);
            Assert.StartsWith("bettermods:author:", href);
            Assert.True(ModBrowseRules.TryParseAuthorFilterHref(href, out string parsed));
            Assert.Equal(author, parsed);
        }

        [Fact]
        public void AuthorFilterHref_EscapesSpacesAndAmpersands()
        {
            // The name is percent-escaped into the href, so a space/ampersand cannot break the scheme.
            string href = ModBrowseRules.AuthorFilterHref("A & B");
            Assert.DoesNotContain(" ", href);
            Assert.Equal("bettermods:author:A%20%26%20B", href);
        }

        [Fact]
        public void TryParseAuthorFilterHref_RejectsOtherHrefs()
        {
            Assert.False(ModBrowseRules.TryParseAuthorFilterHref(null, out _));
            Assert.False(ModBrowseRules.TryParseAuthorFilterHref("https://mods.vintagestory.at/x", out _));
            Assert.False(ModBrowseRules.TryParseAuthorFilterHref(ModBrowseRules.DramaLinkHref, out _));
            Assert.False(ModBrowseRules.TryParseAuthorFilterHref(ModBrowseRules.TocHref(0), out _));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(59)]
        public void TocHref_RoundTrips(int index)
        {
            string href = ModBrowseRules.TocHref(index);
            Assert.True(ModBrowseRules.TryParseTocHref(href, out int parsed));
            Assert.Equal(index, parsed);
        }

        [Fact]
        public void TryParseTocHref_RejectsNegativeAndOtherHrefs()
        {
            // A negative index is not a valid TOC jump.
            Assert.False(ModBrowseRules.TryParseTocHref("bettermods:toc:-1", out _));
            Assert.False(ModBrowseRules.TryParseTocHref("bettermods:toc:notanumber", out _));
            Assert.False(ModBrowseRules.TryParseTocHref(null, out _));
            Assert.False(ModBrowseRules.TryParseTocHref(ModBrowseRules.AuthorFilterHref("x"), out _));
        }

        [Fact]
        public void IsDramaLinkHref_OnlyTrueForTheDramaScheme()
        {
            Assert.True(ModBrowseRules.IsDramaLinkHref(ModBrowseRules.DramaLinkHref));
            Assert.False(ModBrowseRules.IsDramaLinkHref("bettermods:drama:extra"));
            Assert.False(ModBrowseRules.IsDramaLinkHref(ModBrowseRules.TocHref(0)));
            Assert.False(ModBrowseRules.IsDramaLinkHref(null));
        }

        // ================================================================ ModDbBrowserUi.DetailHeaderVtml

        [Fact]
        public void DetailHeaderVtml_WithAuthor_HasAuthorLinkDramaAndCounts()
        {
            string vtml = ModDbBrowserUi.DetailHeaderVtml(
                Item("x", author: "Maltiez", downloads: 1500, follows: 1200), null);

            // The clickable author name rides the author-filter scheme.
            Assert.Contains("<a href=\"" + ModBrowseRules.AuthorFilterHref("Maltiez") + "\">Maltiez</a>", vtml);
            // The drama link and its literal label are always present.
            Assert.Contains(ModBrowseRules.DramaLinkHref, vtml);
            Assert.Contains("Engage In Mod Drama", vtml);
            // Counts are compacted.
            Assert.Contains("1.5k downloads", vtml);
            Assert.Contains("1.2k follows", vtml);
        }

        [Fact]
        public void DetailHeaderVtml_NoAuthor_OmitsAuthorLink_KeepsDramaAndCounts()
        {
            string vtml = ModDbBrowserUi.DetailHeaderVtml(
                Item("x", author: null, downloads: 10, follows: 2), null);

            Assert.DoesNotContain("bettermods:author:", vtml);
            Assert.DoesNotContain("by <a", vtml);
            Assert.Contains("Engage In Mod Drama", vtml);
            Assert.Contains("10 downloads", vtml);
            Assert.Contains("2 follows", vtml);
        }

        [Fact]
        public void DetailHeaderVtml_PrefersDetailAuthorAndFallsBackToItemCounts()
        {
            // The detail's author wins; its zero counts fall back to the list item's.
            ModDetail detail = new ModDetail { Author = "FromDetail", Downloads = 0, Follows = 0 };
            string vtml = ModDbBrowserUi.DetailHeaderVtml(
                Item("x", author: "FromItem", downloads: 500, follows: 7), detail);

            Assert.Contains("<a href=\"" + ModBrowseRules.AuthorFilterHref("FromDetail") + "\">FromDetail</a>", vtml);
            Assert.Contains("500 downloads", vtml);
            Assert.Contains("7 follows", vtml);
        }
    }
}
