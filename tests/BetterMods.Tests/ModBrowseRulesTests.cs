using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    public class ModBrowseRulesTests
    {
        // ================================================================ BuildModsQuery

        [Fact]
        public void BuildModsQuery_AllNull_IsEmpty()
        {
            Assert.Equal("", ModBrowseRules.BuildModsQuery(null, null, null, null, null, null, null));
        }

        [Fact]
        public void BuildModsQuery_BlankStringsAndNonPositiveLimit_AreOmitted()
        {
            Assert.Equal("", ModBrowseRules.BuildModsQuery("   ", null, "\t", null, " ", "", 0));
            Assert.Equal("", ModBrowseRules.BuildModsQuery(null, null, null, null, null, null, -5));
        }

        [Fact]
        public void BuildModsQuery_EmitsEveryParamInOrder()
        {
            string query = ModBrowseRules.BuildModsQuery(
                "foo bar",
                new[] { 3, 7 },
                "1.22.7",
                new long[] { -2815, -100 },
                "downloads",
                "desc",
                50);

            Assert.Equal(
                "text=foo%20bar&tagids[]=3&tagids[]=7&gv=1.22.7&gameversions[]=-2815&gameversions[]=-100&orderby=downloads&orderdirection=desc&limit=50",
                query);
        }

        [Fact]
        public void BuildModsQuery_TrimsAndEscapesText()
        {
            Assert.Equal("text=a%26b%20c", ModBrowseRules.BuildModsQuery("  a&b c  ", null, null, null, null, null, null));
        }

        [Fact]
        public void BuildModsQuery_NeverEmitsPagingOrOffset()
        {
            // Across a spread of inputs there must never be an offset/page/skip/start parameter:
            // the api/mods endpoint has none.
            foreach (int? limit in new int?[] { null, 0, 1, 500 })
            {
                string query = ModBrowseRules.BuildModsQuery(
                    "search", new[] { 1 }, "1.22.7", new long[] { -1 }, "follows", "asc", limit);
                Assert.DoesNotContain("offset", query, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("page", query, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("skip", query, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("start", query, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Fact]
        public void BuildModsQuery_IndividualParams()
        {
            Assert.Equal("text=hi", ModBrowseRules.BuildModsQuery("hi", null, null, null, null, null, null));
            Assert.Equal("tagids[]=5&tagids[]=6", ModBrowseRules.BuildModsQuery(null, new[] { 5, 6 }, null, null, null, null, null));
            Assert.Equal("gv=1.22.7", ModBrowseRules.BuildModsQuery(null, null, "1.22.7", null, null, null, null));
            Assert.Equal("gameversions[]=-9", ModBrowseRules.BuildModsQuery(null, null, null, new long[] { -9 }, null, null, null));
            Assert.Equal("orderby=name", ModBrowseRules.BuildModsQuery(null, null, null, null, "name", null, null));
            Assert.Equal("orderdirection=asc", ModBrowseRules.BuildModsQuery(null, null, null, null, null, "asc", null));
            Assert.Equal("limit=25", ModBrowseRules.BuildModsQuery(null, null, null, null, null, null, 25));
        }

        // ================================================================ ParseMods

        private const string ListJson = """
        {
          "statuscode": "200",
          "mods": [
            {
              "modid": 14016,
              "assetid": 83425,
              "downloads": 1234,
              "follows": 56,
              "trendingpoints": 7,
              "comments": 2,
              "name": "No Shivers",
              "summary": "Removes the shiver effect.",
              "modidstrs": ["noshivers", "noshiversalt"],
              "author": "SomeAuthor",
              "urlalias": "noshivers",
              "side": "server",
              "type": "mod",
              "logo": "https://mods.vintagestory.at/files/logo.png",
              "tags": ["Accessibility", "QoL"],
              "lastreleased": "2026-12-03 01:34:19"
            }
          ]
        }
        """;

        [Fact]
        public void ParseMods_MapsEveryField()
        {
            List<ModListItem> items = ModBrowseRules.ParseMods(ListJson);
            Assert.NotNull(items);
            ModListItem item = Assert.Single(items);

            Assert.Equal(14016, item.ModId);
            Assert.Equal(83425, item.AssetId);
            Assert.Equal(1234, item.Downloads);
            Assert.Equal(56, item.Follows);
            Assert.Equal(7, item.TrendingPoints);
            Assert.Equal(2, item.Comments);
            Assert.Equal("No Shivers", item.Name);
            Assert.Equal("Removes the shiver effect.", item.Summary);
            Assert.Equal("SomeAuthor", item.Author);
            Assert.Equal("noshivers", item.UrlAlias);
            Assert.Equal("server", item.Side);
            Assert.Equal("mod", item.Type);
            Assert.Equal("https://mods.vintagestory.at/files/logo.png", item.Logo);
            Assert.Equal("2026-12-03 01:34:19", item.LastReleased);

            Assert.Equal(new[] { "noshivers", "noshiversalt" }, item.ModIdStrs);
            Assert.Equal("noshivers", item.PrimaryModId); // install id = modidstrs[0]
            Assert.Equal(new[] { "Accessibility", "QoL" }, item.Tags);
        }

        [Fact]
        public void ParseMods_SkipsItemWithNoName()
        {
            string json = """
            {
              "statuscode": "200",
              "mods": [
                { "modid": 1, "name": "Has Name", "modidstrs": ["a"] },
                { "modid": 2, "modidstrs": ["b"] },
                { "modid": 3, "name": "   ", "modidstrs": ["c"] }
              ]
            }
            """;
            List<ModListItem> items = ModBrowseRules.ParseMods(json);
            Assert.NotNull(items);
            Assert.Equal(new[] { "Has Name" }, items.Select(i => i.Name).ToArray());
        }

        [Fact]
        public void ParseMods_StatusNot200_IsNull()
        {
            Assert.Null(ModBrowseRules.ParseMods("""{ "statuscode": "500", "mods": [] }"""));
        }

        [Fact]
        public void ParseMods_BadOrAbsentShape_IsNull()
        {
            Assert.Null(ModBrowseRules.ParseMods(null));
            Assert.Null(ModBrowseRules.ParseMods("   "));
            Assert.Null(ModBrowseRules.ParseMods("not json"));
            Assert.Null(ModBrowseRules.ParseMods("""{ "statuscode": "200" }"""));   // no mods array
            Assert.Null(ModBrowseRules.ParseMods("""{ "mods": "notanarray" }"""));
        }

        [Fact]
        public void ParseMods_StatusAbsent_StillParses()
        {
            // The parser accepts a missing statuscode (treats null as fine).
            List<ModListItem> items = ModBrowseRules.ParseMods("""{ "mods": [ { "name": "X" } ] }""");
            Assert.NotNull(items);
            Assert.Single(items);
        }

        // ================================================================ ParseModDetail

        private const string DetailJson = """
        {
          "statuscode": "200",
          "mod": {
            "modid": 9551,
            "assetid": 9552,
            "name": "ConfigLib",
            "author": "Maltiez",
            "urlalias": "configlib",
            "text": "<p>A config library.</p>",
            "homepageurl": "https://example.com/home",
            "sourcecodeurl": "https://github.com/x/y",
            "issuetrackerurl": "https://github.com/x/y/issues",
            "wikiurl": "https://wiki.example.com",
            "downloads": 64378,
            "follows": 200,
            "comments": 12,
            "tags": ["Library", "Utility"],
            "releases": [
              { "modversion": "1.13.2", "filename": "configlib_1.13.2.zip", "fileid": 119253, "tags": ["1.22.0", "1.22.7"] },
              { "modversion": "1.13.1", "filename": "configlib_1.13.1.zip", "fileid": 119000, "tags": ["1.21.0"] }
            ]
          }
        }
        """;

        [Fact]
        public void ParseModDetail_MapsFieldsAndReleases()
        {
            ModDetail detail = ModBrowseRules.ParseModDetail(DetailJson, out bool notOnDb);
            Assert.False(notOnDb);
            Assert.NotNull(detail);

            Assert.Equal(9551, detail.ModId);
            Assert.Equal(9552, detail.AssetId);
            Assert.Equal("ConfigLib", detail.Name);
            Assert.Equal("Maltiez", detail.Author);
            Assert.Equal("configlib", detail.UrlAlias);
            Assert.Equal("<p>A config library.</p>", detail.DescriptionHtml);
            Assert.Equal("https://example.com/home", detail.HomepageUrl);
            Assert.Equal("https://github.com/x/y", detail.SourceCodeUrl);
            Assert.Equal("https://github.com/x/y/issues", detail.IssueTrackerUrl);
            Assert.Equal("https://wiki.example.com", detail.WikiUrl);
            Assert.Equal(64378, detail.Downloads);
            Assert.Equal(200, detail.Follows);
            Assert.Equal(12, detail.Comments);
            Assert.Equal(new[] { "Library", "Utility" }, detail.Tags);

            // Releases come through ModReleaseRules, in DB (upload) order.
            Assert.Equal(new[] { "1.13.2", "1.13.1" }, detail.Releases.Select(r => r.Version).ToArray());
            Assert.Equal(new[] { "1.22.0", "1.22.7" }, detail.Releases[0].Tags);
            Assert.Equal(119253, detail.Releases[0].FileId);
        }

        [Fact]
        public void ParseModDetail_LogoUrl_FromLogofile()
        {
            ModDetail detail = ModBrowseRules.ParseModDetail("""
                { "statuscode": "200", "mod": { "name": "X",
                  "logofile": " https://moddbcdn.vintagestory.at/a.png ", "logofiledb": "https://moddbcdn.vintagestory.at/b.png" } }
                """, out _);

            Assert.Equal("https://moddbcdn.vintagestory.at/a.png", detail.LogoUrl);
        }

        [Theory]
        [InlineData("null")]
        [InlineData("\"\"")]
        [InlineData("\"  \"")]
        public void ParseModDetail_LogoUrl_FallsBackToLogofiledb(string logofile)
        {
            ModDetail detail = ModBrowseRules.ParseModDetail(
                "{ \"statuscode\": \"200\", \"mod\": { \"logofile\": " + logofile + ", \"logofiledb\": \"https://moddbcdn.vintagestory.at/b.png\" } }", out _);

            Assert.Equal("https://moddbcdn.vintagestory.at/b.png", detail.LogoUrl);
        }

        [Fact]
        public void ParseModDetail_LogoUrl_NullWhenAbsentOrBlank()
        {
            Assert.Null(ModBrowseRules.ParseModDetail(DetailJson, out _).LogoUrl);
            Assert.Null(ModBrowseRules.ParseModDetail(
                """{ "statuscode": "200", "mod": { "logofile": null, "logofiledb": "" } }""", out _).LogoUrl);
        }

        [Fact]
        public void ParseModDetail_404_IsNotOnDb()
        {
            ModDetail detail = ModBrowseRules.ParseModDetail("""{ "statuscode": "404" }""", out bool notOnDb);
            Assert.Null(detail);
            Assert.True(notOnDb);
        }

        [Fact]
        public void ParseModDetail_OtherStatusOrBadShape_IsNullAndNotFlagged()
        {
            ModDetail a = ModBrowseRules.ParseModDetail("""{ "statuscode": "500" }""", out bool notOnDbA);
            Assert.Null(a);
            Assert.False(notOnDbA);

            Assert.Null(ModBrowseRules.ParseModDetail(null, out bool nb)); Assert.False(nb);
            Assert.Null(ModBrowseRules.ParseModDetail("garbage", out bool nc)); Assert.False(nc);
            Assert.Null(ModBrowseRules.ParseModDetail("""{ "statuscode": "200" }""", out bool nd)); Assert.False(nd); // no mod object
        }

        // ================================================================ Filter

        private static ModListItem Item(
            string name, string summary = null, string author = null, string urlAlias = null,
            string[] modIds = null, string[] tags = null,
            int downloads = 0, int follows = 0, int comments = 0, int trending = 0, string lastReleased = null)
        {
            ModListItem item = new ModListItem
            {
                Name = name,
                Summary = summary,
                Author = author,
                UrlAlias = urlAlias,
                Downloads = downloads,
                Follows = follows,
                Comments = comments,
                TrendingPoints = trending,
                LastReleased = lastReleased
            };
            if (modIds != null) item.ModIdStrs.AddRange(modIds);
            if (tags != null) item.Tags.AddRange(tags);
            return item;
        }

        private static List<ModListItem> FilterItems()
        {
            return new List<ModListItem>
            {
                Item("Carry On", summary: "Pick up blocks", author: "CopyGirl", modIds: new[] { "carryon" }, tags: new[] { "QoL", "Utility" }),
                Item("Better Ruins", summary: "More ruins", author: "Th3Dilli", modIds: new[] { "betterruins" }, tags: new[] { "Worldgen" }),
                Item("Prospector Info", author: "Nameless", modIds: new[] { "prospectorinfo" }, tags: new[] { "QoL" })
            };
        }

        private static string[] Names(IEnumerable<ModListItem> items) => items.Select(i => i.Name).ToArray();

        [Fact]
        public void Filter_MultiTerm_AllTermsMustMatch()
        {
            Assert.Equal(new[] { "Carry On" }, Names(ModBrowseRules.Filter(FilterItems(), "carry on", null)));
            Assert.Equal(new[] { "Better Ruins" }, Names(ModBrowseRules.Filter(FilterItems(), "ruins more", null)));
            // "info" is in a name, "qol" is only in a tag - both terms must land somewhere.
            Assert.Equal(new[] { "Prospector Info" }, Names(ModBrowseRules.Filter(FilterItems(), "info qol", null)));
        }

        [Fact]
        public void Filter_MatchesSummaryAuthorModIdAndTag()
        {
            Assert.Equal(new[] { "Carry On" }, Names(ModBrowseRules.Filter(FilterItems(), "copygirl", null)));   // author
            Assert.Equal(new[] { "Carry On" }, Names(ModBrowseRules.Filter(FilterItems(), "carryon", null)));    // mod id
            Assert.Equal(new[] { "Better Ruins" }, Names(ModBrowseRules.Filter(FilterItems(), "worldgen", null))); // tag
        }

        [Fact]
        public void Filter_TagFilter_RequiresEveryTag_CaseInsensitive()
        {
            Assert.Equal(new[] { "Carry On", "Prospector Info" },
                Names(ModBrowseRules.Filter(FilterItems(), null, new[] { "qol" })));
            Assert.Equal(new[] { "Carry On" },
                Names(ModBrowseRules.Filter(FilterItems(), null, new[] { "QoL", "Utility" })));
        }

        [Fact]
        public void Filter_TextAndTagCombine()
        {
            Assert.Equal(new[] { "Prospector Info" },
                Names(ModBrowseRules.Filter(FilterItems(), "prospector", new[] { "QoL" })));
        }

        [Fact]
        public void Filter_BlankTextAndEmptyTags_MatchEverything_AndKeepOrder()
        {
            Assert.Equal(new[] { "Carry On", "Better Ruins", "Prospector Info" },
                Names(ModBrowseRules.Filter(FilterItems(), "   ", null)));
            Assert.Equal(new[] { "Carry On", "Better Ruins", "Prospector Info" },
                Names(ModBrowseRules.Filter(FilterItems(), null, new string[0])));
        }

        [Fact]
        public void Filter_NoMatch_IsEmpty_AndNullInputTolerated()
        {
            Assert.Empty(ModBrowseRules.Filter(FilterItems(), "zzz", null));
            Assert.Empty(ModBrowseRules.Filter(null, "x", null));
        }

        // ================================================================ Sort

        private static List<ModListItem> SortItems()
        {
            return new List<ModListItem>
            {
                Item("Banana", downloads: 100, follows: 5, comments: 2, trending: 50, lastReleased: "2026-01-01 00:00:00"),
                Item("apple",  downloads: 300, follows: 1, comments: 9, trending: 10, lastReleased: "2026-06-01 12:00:00"),
                Item("Cherry", downloads: 200, follows: 9, comments: 5, trending: 30, lastReleased: "2025-12-31 23:59:59")
            };
        }

        private static string[] SortedNames(ModBrowseSort sort, ModBrowseSortDirection dir)
            => Names(ModBrowseRules.Sort(SortItems(), sort, dir));

        [Fact]
        public void Sort_Downloads()
        {
            Assert.Equal(new[] { "apple", "Cherry", "Banana" }, SortedNames(ModBrowseSort.Downloads, ModBrowseSortDirection.Descending));
            Assert.Equal(new[] { "Banana", "Cherry", "apple" }, SortedNames(ModBrowseSort.Downloads, ModBrowseSortDirection.Ascending));
        }

        [Fact]
        public void Sort_Follows()
        {
            Assert.Equal(new[] { "Cherry", "Banana", "apple" }, SortedNames(ModBrowseSort.Follows, ModBrowseSortDirection.Descending));
            Assert.Equal(new[] { "apple", "Banana", "Cherry" }, SortedNames(ModBrowseSort.Follows, ModBrowseSortDirection.Ascending));
        }

        [Fact]
        public void Sort_Comments()
        {
            Assert.Equal(new[] { "apple", "Cherry", "Banana" }, SortedNames(ModBrowseSort.Comments, ModBrowseSortDirection.Descending));
            Assert.Equal(new[] { "Banana", "Cherry", "apple" }, SortedNames(ModBrowseSort.Comments, ModBrowseSortDirection.Ascending));
        }

        [Fact]
        public void Sort_TrendingPoints()
        {
            Assert.Equal(new[] { "Banana", "Cherry", "apple" }, SortedNames(ModBrowseSort.TrendingPoints, ModBrowseSortDirection.Descending));
            Assert.Equal(new[] { "apple", "Cherry", "Banana" }, SortedNames(ModBrowseSort.TrendingPoints, ModBrowseSortDirection.Ascending));
        }

        [Fact]
        public void Sort_Name_IsCaseInsensitive()
        {
            Assert.Equal(new[] { "apple", "Banana", "Cherry" }, SortedNames(ModBrowseSort.Name, ModBrowseSortDirection.Ascending));
            Assert.Equal(new[] { "Cherry", "Banana", "apple" }, SortedNames(ModBrowseSort.Name, ModBrowseSortDirection.Descending));
        }

        [Fact]
        public void Sort_LastReleased()
        {
            Assert.Equal(new[] { "apple", "Banana", "Cherry" }, SortedNames(ModBrowseSort.LastReleased, ModBrowseSortDirection.Descending));
            Assert.Equal(new[] { "Cherry", "Banana", "apple" }, SortedNames(ModBrowseSort.LastReleased, ModBrowseSortDirection.Ascending));
        }

        [Fact]
        public void Sort_Ties_KeepInputOrder_InBothDirections()
        {
            List<ModListItem> items = new List<ModListItem>
            {
                Item("first", downloads: 100),
                Item("second", downloads: 100),
                Item("third", downloads: 100)
            };
            Assert.Equal(new[] { "first", "second", "third" },
                Names(ModBrowseRules.Sort(items, ModBrowseSort.Downloads, ModBrowseSortDirection.Descending)));
            Assert.Equal(new[] { "first", "second", "third" },
                Names(ModBrowseRules.Sort(items, ModBrowseSort.Downloads, ModBrowseSortDirection.Ascending)));
        }

        [Fact]
        public void Sort_LastReleased_UnreadableDatesSortLast_WhenDescending()
        {
            List<ModListItem> items = new List<ModListItem>
            {
                Item("X", lastReleased: "2026-05-05 00:00:00"),
                Item("Y", lastReleased: null),
                Item("Z", lastReleased: "2026-01-01 00:00:00"),
                Item("W", lastReleased: "garbage")
            };
            // Newest-first (descending) puts the two readable dates first; the unreadable ones trail,
            // in their original input order.
            Assert.Equal(new[] { "X", "Z", "Y", "W" },
                Names(ModBrowseRules.Sort(items, ModBrowseSort.LastReleased, ModBrowseSortDirection.Descending)));
        }

        [Fact]
        public void Sort_NullInput_IsEmpty()
        {
            Assert.Empty(ModBrowseRules.Sort(null, ModBrowseSort.Name, ModBrowseSortDirection.Ascending));
        }

        // ================================================================ Page / PageCount

        [Theory]
        [InlineData(0, 10, 1)]
        [InlineData(10, 10, 1)]
        [InlineData(11, 10, 2)]
        [InlineData(25, 10, 3)]
        [InlineData(5, 0, 1)]
        [InlineData(-4, 10, 1)]
        public void PageCount_CeilingAtLeastOne(int count, int pageSize, int expected)
        {
            Assert.Equal(expected, ModBrowseRules.PageCount(count, pageSize));
        }

        private static List<ModListItem> NumberedItems(int n)
        {
            List<ModListItem> items = new List<ModListItem>();
            for (int i = 0; i < n; i++) items.Add(Item("m" + i));
            return items;
        }

        [Fact]
        public void Page_ReturnsRequestedSlice()
        {
            List<ModListItem> items = NumberedItems(25);
            Assert.Equal(new[] { "m0", "m1", "m2", "m3", "m4", "m5", "m6", "m7", "m8", "m9" },
                Names(ModBrowseRules.Page(items, 0, 10)));
            Assert.Equal(new[] { "m20", "m21", "m22", "m23", "m24" },
                Names(ModBrowseRules.Page(items, 2, 10)));
        }

        [Fact]
        public void Page_OutOfRange_IsClamped()
        {
            List<ModListItem> items = NumberedItems(25);
            // Page 99 clamps to the last page (index 2).
            Assert.Equal(new[] { "m20", "m21", "m22", "m23", "m24" }, Names(ModBrowseRules.Page(items, 99, 10)));
            // A negative page clamps to the first.
            Assert.Equal(new[] { "m0", "m1", "m2", "m3", "m4", "m5", "m6", "m7", "m8", "m9" },
                Names(ModBrowseRules.Page(items, -3, 10)));
        }

        [Fact]
        public void Page_EmptyNullOrBadPageSize_IsEmpty()
        {
            Assert.Empty(ModBrowseRules.Page(new List<ModListItem>(), 0, 10));
            Assert.Empty(ModBrowseRules.Page(null, 0, 10));
            Assert.Empty(ModBrowseRules.Page(NumberedItems(5), 0, 0));
            Assert.Empty(ModBrowseRules.Page(NumberedItems(5), 0, -1));
        }

        // ================================================================ HtmlToVtml

        [Fact]
        public void HtmlToVtml_NullOrEmpty_IsEmpty()
        {
            Assert.Equal("", ModBrowseRules.HtmlToVtml(null));
            Assert.Equal("", ModBrowseRules.HtmlToVtml(""));
        }

        [Fact]
        public void HtmlToVtml_BlockTags_BecomeBreaks()
        {
            Assert.Equal("Hello", ModBrowseRules.HtmlToVtml("<p>Hello</p>"));
            Assert.Equal("A\n\nB", ModBrowseRules.HtmlToVtml("<div>A</div><div>B</div>"));
        }

        [Fact]
        public void HtmlToVtml_InlineMappings()
        {
            Assert.Equal("<strong>x</strong>", ModBrowseRules.HtmlToVtml("<b>x</b>"));
            Assert.Equal("<i>y</i>", ModBrowseRules.HtmlToVtml("<em>y</em>"));
            Assert.Equal("<code>z</code>", ModBrowseRules.HtmlToVtml("<pre>z</pre>"));
            // Tags VtmlUtil already understands pass straight through.
            Assert.Equal("<strong>a</strong> <i>b</i> <code>c</code>",
                ModBrowseRules.HtmlToVtml("<strong>a</strong> <i>b</i> <code>c</code>"));
        }

        [Fact]
        public void HtmlToVtml_Headings_AreBoldWithBreaks()
        {
            Assert.Equal("<strong>Title</strong>", ModBrowseRules.HtmlToVtml("<h1>Title</h1>"));
            Assert.Equal("<strong>H3</strong>", ModBrowseRules.HtmlToVtml("<h3>H3</h3>"));
        }

        [Fact]
        public void HtmlToVtml_ListItems_GetBullets()
        {
            string vtml = ModBrowseRules.HtmlToVtml("<ul><li>one</li><li>two</li></ul>");
            Assert.Contains("- one", vtml);
            Assert.Contains("- two", vtml);
        }

        [Fact]
        public void HtmlToVtml_KeepsSanitisedAbsoluteHttpLink()
        {
            Assert.Equal("<a href=\"https://mods.vintagestory.at/configlib\">ConfigLib</a>",
                ModBrowseRules.HtmlToVtml("<a href=\"https://mods.vintagestory.at/configlib\">ConfigLib</a>"));
            Assert.Equal("<a href=\"http://example.com/x\">x</a>",
                ModBrowseRules.HtmlToVtml("<a href=\"http://example.com/x\">x</a>"));
        }

        [Fact]
        public void HtmlToVtml_JavascriptHref_IsDropped_NoOrphanClose()
        {
            string vtml = ModBrowseRules.HtmlToVtml("<a href=\"javascript:alert(1)\">bad</a>");
            Assert.Equal("bad", vtml);
            Assert.DoesNotContain("<a", vtml);
            Assert.DoesNotContain("</a>", vtml);
        }

        [Fact]
        public void HtmlToVtml_RelativeHref_IsDropped_NoOrphanClose()
        {
            string vtml = ModBrowseRules.HtmlToVtml("<a href=\"/relative/page\">rel</a>");
            Assert.Equal("rel", vtml);
            Assert.DoesNotContain("<a", vtml);
            Assert.DoesNotContain("</a>", vtml);
        }

        [Fact]
        public void HtmlToVtml_DroppedAnchorWithNestedMarkup_StaysBalanced()
        {
            string vtml = ModBrowseRules.HtmlToVtml("<a href=\"javascript:x\">a <b>bold</b> c</a>");
            Assert.Equal("a <strong>bold</strong> c", vtml);
            Assert.DoesNotContain("</a>", vtml);
        }

        [Fact]
        public void HtmlToVtml_StrayCloseAnchor_EmitsNothing()
        {
            Assert.Equal("helloworld", ModBrowseRules.HtmlToVtml("hello</a>world"));
        }

        [Fact]
        public void HtmlToVtml_ScriptAndStyleContent_Dropped()
        {
            Assert.Equal("Hello", ModBrowseRules.HtmlToVtml("<script>alert('x')</script>Hello"));
            Assert.Equal("Body", ModBrowseRules.HtmlToVtml("<style>.x{color:red}</style>Body"));
            Assert.DoesNotContain("alert", ModBrowseRules.HtmlToVtml("<script>alert('x')</script>Hello"));
        }

        [Fact]
        public void HtmlToVtml_EscapesAngleBrackets_ButLeavesAmpersandBare()
        {
            string vtml = ModBrowseRules.HtmlToVtml("a < 1 & 2 > b");
            Assert.Contains("&lt;", vtml);
            Assert.Contains("&gt;", vtml);
            Assert.Contains("& 2", vtml);          // a bare ampersand is left as is
            Assert.DoesNotContain("&amp;", vtml);
        }

        [Fact]
        public void HtmlToVtml_OversizedInput_FallsBackToStripHtml()
        {
            string html = "<p>" + new string('a', 300_000) + "</p>";
            string vtml = ModBrowseRules.HtmlToVtml(html);
            Assert.Equal(ModUpdateRules.StripHtml(html), vtml);
            Assert.DoesNotContain("<p>", vtml);
        }

        [Fact]
        public void HtmlToVtml_GarbageInput_DoesNotThrow()
        {
            string[] garbage =
            {
                "<a href=<<< <b <<< >>> </b></a> <<<>>>",
                "<<<<<<",
                ">>>>>>",
                "<a href=\"",
                "<h7>not a heading</h7>",
                "&#xZZZ; &#; &#99999999;"
            };
            foreach (string g in garbage)
            {
                string vtml = ModBrowseRules.HtmlToVtml(g);
                Assert.NotNull(vtml);
            }
        }

        // ================================================================ ModReleaseRules
        //   (the browser detail view's install row; pure, game-free, used by both surfaces)

        private static ModRelease Release(string version, params string[] tags)
        {
            ModRelease release = new ModRelease { Version = version };
            if (tags != null) release.Tags.AddRange(tags);
            return release;
        }

        private static string[] Versions(IEnumerable<ModRelease> releases) => releases.Select(r => r.Version).ToArray();

        [Fact]
        public void SortReleasesNewestFirst_OrdersNewestFirst()
        {
            // DB (upload) order in, version order out.
            List<ModRelease> input = new List<ModRelease>
            {
                Release("1.13.1"),
                Release("1.13.2"),
                Release("1.12.0"),
                Release("2.0.0-rc.1"),
                Release("2.0.0")
            };
            Assert.Equal(new[] { "2.0.0", "2.0.0-rc.1", "1.13.2", "1.13.1", "1.12.0" },
                Versions(ModReleaseRules.SortReleasesNewestFirst(input)));
        }

        [Fact]
        public void SortReleasesNewestFirst_DropsBlankVersions()
        {
            List<ModRelease> input = new List<ModRelease>
            {
                Release("1.0.0"),
                Release(null),
                Release("   "),
                Release(""),
                Release("2.0.0"),
                null
            };
            Assert.Equal(new[] { "2.0.0", "1.0.0" }, Versions(ModReleaseRules.SortReleasesNewestFirst(input)));
        }

        [Fact]
        public void SortReleasesNewestFirst_UnreadableVersions_AlwaysSortLast()
        {
            List<ModRelease> input = new List<ModRelease>
            {
                Release("banana"),    // uncomparable, first
                Release("1.0.0"),
                Release("cherry"),    // uncomparable, middle
                Release("2.0.0"),
                Release("apple")      // uncomparable, last
            };
            Assert.Equal(new[] { "2.0.0", "1.0.0", "banana", "cherry", "apple" },
                Versions(ModReleaseRules.SortReleasesNewestFirst(input)));
        }

        [Fact]
        public void SortReleasesNewestFirst_StableForEqualVersions()
        {
            // Two releases of the same version keep their input order (FileId tells them apart here).
            List<ModRelease> input = new List<ModRelease>
            {
                new ModRelease { Version = "1.0.0", FileId = 1 },
                new ModRelease { Version = "1.0.0", FileId = 2 },
                new ModRelease { Version = "1.0.0", FileId = 3 }
            };
            Assert.Equal(new[] { 1, 2, 3 },
                ModReleaseRules.SortReleasesNewestFirst(input).Select(r => r.FileId).ToArray());
        }

        [Fact]
        public void SortReleasesNewestFirst_NullInput_IsEmpty_AndFreshList()
        {
            Assert.Empty(ModReleaseRules.SortReleasesNewestFirst(null));

            List<ModRelease> input = new List<ModRelease> { Release("1.0.0"), Release("2.0.0") };
            List<ModRelease> sorted = ModReleaseRules.SortReleasesNewestFirst(input);
            Assert.NotSame(input, sorted);               // a fresh list
            Assert.Equal(new[] { "1.0.0", "2.0.0" }, Versions(input)); // input untouched
        }

        [Fact]
        public void PickRecommended_NewestTaggedForRunning()
        {
            // 2.0.0 is newest overall but is not tagged for 1.22.7; 1.13.2 is, so it wins.
            List<ModRelease> sorted = new List<ModRelease>
            {
                Release("2.0.0", "1.23.0"),
                Release("1.13.2", "1.22.0", "1.22.7"),
                Release("1.13.1", "1.21.0")
            };
            Assert.Equal("1.13.2", ModReleaseRules.PickRecommended(sorted, "1.22.7").Version);
        }

        [Fact]
        public void PickRecommended_NoneTaggedForRunning_FallsBackToNewestOverall()
        {
            List<ModRelease> sorted = new List<ModRelease>
            {
                Release("2.0.0", "1.23.0"),
                Release("1.13.2", "1.22.0")
            };
            // Nothing is tagged for 1.21.0, so the first (newest) release is offered.
            Assert.Equal("2.0.0", ModReleaseRules.PickRecommended(sorted, "1.21.0").Version);
        }

        [Fact]
        public void PickRecommended_EmptyOrNull_IsNull()
        {
            Assert.Null(ModReleaseRules.PickRecommended(new List<ModRelease>(), "1.22.7"));
            Assert.Null(ModReleaseRules.PickRecommended(null, "1.22.7"));
        }

        // ---------------------------------------------------------------- PickDefaultReleaseIndex

        [Fact]
        public void PickDefaultReleaseIndex_ExactTagMatch_Wins_NewestSuchFirst()
        {
            // The list is newest-first; two releases are tagged for exactly 1.22.7, the newer (index 1) wins.
            List<ModRelease> sorted = new List<ModRelease>
            {
                Release("2.0.0", "1.23.0"),        // index 0: not exact
                Release("1.9.0", "1.22.0", "1.22.7"), // index 1: exact, newest such
                Release("1.8.0", "1.22.7")         // index 2: exact, older
            };
            Assert.Equal(1, ModReleaseRules.PickDefaultReleaseIndex(sorted, "1.22.7"));
        }

        [Fact]
        public void PickDefaultReleaseIndex_ExactTag_BeatsANumericallyCloserNewerRelease()
        {
            // Index 0 is newest and numerically closest, but index 1 is tagged for exactly 1.22.7 - that wins.
            List<ModRelease> sorted = new List<ModRelease>
            {
                Release("2.0.0", "1.23.0"),
                Release("1.0.0", "1.22.7")
            };
            Assert.Equal(1, ModReleaseRules.PickDefaultReleaseIndex(sorted, "1.22.7"));
        }

        [Fact]
        public void PickDefaultReleaseIndex_NoExact_PicksSmallestGameVersionDistance()
        {
            // Running 1.22.7. None is tagged for it exactly:
            //   1.25.0 -> major.minor far; 1.23.0 -> one minor off; 1.22.0 -> same minor, 7 patches off (closest).
            List<ModRelease> sorted = new List<ModRelease>
            {
                Release("3.0.0", "1.25.0"),
                Release("2.0.0", "1.23.0"),
                Release("1.0.0", "1.22.0")
            };
            Assert.Equal(2, ModReleaseRules.PickDefaultReleaseIndex(sorted, "1.22.7"));
        }

        [Fact]
        public void PickDefaultReleaseIndex_DistanceTie_KeepsTheNewest()
        {
            // Both tagged 1.21.0 -> identical distance to 1.22.7; the newer (lower index) wins.
            List<ModRelease> sorted = new List<ModRelease>
            {
                Release("2.0.0", "1.21.0"),
                Release("1.0.0", "1.21.0")
            };
            Assert.Equal(0, ModReleaseRules.PickDefaultReleaseIndex(sorted, "1.22.7"));
        }

        [Fact]
        public void PickDefaultReleaseIndex_UsesTheClosestOfAReleasesTags()
        {
            // Index 1 carries a far tag AND 1.22.6 (one patch off 1.22.7); its closest tag beats index 0's 1.23.0.
            List<ModRelease> sorted = new List<ModRelease>
            {
                Release("2.0.0", "1.23.0"),
                Release("1.0.0", "1.10.0", "1.22.6")
            };
            Assert.Equal(1, ModReleaseRules.PickDefaultReleaseIndex(sorted, "1.22.7"));
        }

        [Fact]
        public void PickDefaultReleaseIndex_NoReadableTag_IsZero()
        {
            // No exact match and no tag that parses as a version triplet -> fall back to the newest (index 0).
            List<ModRelease> sorted = new List<ModRelease>
            {
                Release("2.0.0"),            // no tags
                Release("1.0.0", "banana")   // unreadable tag
            };
            Assert.Equal(0, ModReleaseRules.PickDefaultReleaseIndex(sorted, "1.22.7"));
        }

        [Fact]
        public void PickDefaultReleaseIndex_UnreadableRunningVersion_IsZero()
        {
            // The running version is no triplet, so every distance is "unknown" -> the newest (index 0).
            List<ModRelease> sorted = new List<ModRelease>
            {
                Release("2.0.0", "1.23.0"),
                Release("1.0.0", "1.22.0")
            };
            Assert.Equal(0, ModReleaseRules.PickDefaultReleaseIndex(sorted, "garbage"));
        }

        [Fact]
        public void PickDefaultReleaseIndex_EmptyOrNull_IsZero()
        {
            Assert.Equal(0, ModReleaseRules.PickDefaultReleaseIndex(new List<ModRelease>(), "1.22.7"));
            Assert.Equal(0, ModReleaseRules.PickDefaultReleaseIndex(null, "1.22.7"));
        }
    }
}
