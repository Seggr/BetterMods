using System.Collections.Generic;
using System.Linq;
using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// The structured facet filter (<see cref="ModBrowseRules.ModBrowseFilter"/> +
    /// <see cref="ModBrowseRules.Filter(System.Collections.Generic.IReadOnlyList{ModListItem}, string, ModBrowseRules.ModBrowseFilter, System.Collections.Generic.IReadOnlyCollection{string}, System.Collections.Generic.IReadOnlyCollection{string})"/>),
    /// the distinct-facet helpers, and the game-version tag parse/pick.
    /// </summary>
    public class ModBrowseFilterRulesTests
    {
        private static ModListItem Item(
            string name, string side = null, string type = null,
            string[] modIds = null, string[] tags = null, string summary = null, string author = null)
        {
            ModListItem item = new ModListItem
            {
                Name = name,
                Side = side,
                Type = type,
                Summary = summary,
                Author = author
            };
            if (modIds != null) item.ModIdStrs.AddRange(modIds);
            if (tags != null) item.Tags.AddRange(tags);
            return item;
        }

        private static List<ModListItem> Items() => new List<ModListItem>
        {
            Item("Alpha", side: "client", type: "mod", modIds: new[] { "alpha" }, tags: new[] { "QoL", "Utility" }),
            Item("Beta",  side: "Server", type: "mod", modIds: new[] { "beta" },  tags: new[] { "Worldgen" }),
            Item("Gamma", side: "universal", type: "externaltool", modIds: new[] { "gamma" }, tags: new[] { "QoL" })
        };

        private static string[] Names(IEnumerable<ModListItem> items) => items.Select(i => i.Name).ToArray();

        private static ModListItem[] Filter(ModBrowseRules.ModBrowseFilter f,
            string text = null, string[] installed = null, string[] hasUpdate = null)
            => ModBrowseRules.Filter(Items(), text, f, installed, hasUpdate).ToArray();

        // ================================================================ ModBrowseFilter.IsEmpty

        [Fact]
        public void IsEmpty_DefaultInstance_IsTrue()
        {
            Assert.True(new ModBrowseRules.ModBrowseFilter().IsEmpty);
            // An empty tag collection still counts as "any".
            Assert.True(new ModBrowseRules.ModBrowseFilter { AnyTags = new string[0] }.IsEmpty);
        }

        [Fact]
        public void IsEmpty_AnyNarrowingField_IsFalse()
        {
            Assert.False(new ModBrowseRules.ModBrowseFilter { Side = "client" }.IsEmpty);
            Assert.False(new ModBrowseRules.ModBrowseFilter { Type = "mod" }.IsEmpty);
            Assert.False(new ModBrowseRules.ModBrowseFilter { AnyTags = new[] { "QoL" } }.IsEmpty);
            Assert.False(new ModBrowseRules.ModBrowseFilter { Installed = ModBrowseRules.ModInstalledFilter.InstalledOnly }.IsEmpty);
        }

        // ================================================================ Side / Type

        [Fact]
        public void Filter_Side_IsExactCaseInsensitive()
        {
            Assert.Equal(new[] { "Alpha" }, Names(Filter(new ModBrowseRules.ModBrowseFilter { Side = "client" })));
            // Case-insensitive against the item's own casing ("Server").
            Assert.Equal(new[] { "Beta" }, Names(Filter(new ModBrowseRules.ModBrowseFilter { Side = "SERVER" })));
        }

        [Fact]
        public void Filter_Type_IsExactCaseInsensitive()
        {
            Assert.Equal(new[] { "Alpha", "Beta" }, Names(Filter(new ModBrowseRules.ModBrowseFilter { Type = "mod" })));
            Assert.Equal(new[] { "Gamma" }, Names(Filter(new ModBrowseRules.ModBrowseFilter { Type = "ExternalTool" })));
        }

        // ================================================================ AnyTags (OR of selected)

        [Fact]
        public void Filter_AnyTags_IsOrOfSelected()
        {
            Assert.Equal(new[] { "Alpha", "Gamma" },
                Names(Filter(new ModBrowseRules.ModBrowseFilter { AnyTags = new[] { "QoL" } })));
            // Any-of: either tag hits.
            Assert.Equal(new[] { "Alpha", "Beta", "Gamma" },
                Names(Filter(new ModBrowseRules.ModBrowseFilter { AnyTags = new[] { "QoL", "Worldgen" } })));
        }

        [Fact]
        public void Filter_NullOrEmptyAnyTags_MatchesEverything()
        {
            Assert.Equal(new[] { "Alpha", "Beta", "Gamma" },
                Names(Filter(new ModBrowseRules.ModBrowseFilter { AnyTags = null })));
            Assert.Equal(new[] { "Alpha", "Beta", "Gamma" },
                Names(Filter(new ModBrowseRules.ModBrowseFilter { AnyTags = new string[0] })));
        }

        // ================================================================ Installed / HasUpdate joins

        [Fact]
        public void Filter_InstalledOnly_JoinsInjectedSet()
        {
            ModBrowseRules.ModBrowseFilter f = new ModBrowseRules.ModBrowseFilter { Installed = ModBrowseRules.ModInstalledFilter.InstalledOnly };
            Assert.Equal(new[] { "Alpha", "Gamma" }, Names(Filter(f, installed: new[] { "alpha", "gamma" })));
        }

        [Fact]
        public void Filter_HasUpdateOnly_JoinsInjectedSet()
        {
            ModBrowseRules.ModBrowseFilter f = new ModBrowseRules.ModBrowseFilter { Installed = ModBrowseRules.ModInstalledFilter.HasUpdateOnly };
            Assert.Equal(new[] { "Beta" }, Names(Filter(f, hasUpdate: new[] { "beta" })));
        }

        [Fact]
        public void Filter_InstalledModes_NullSet_MatchNothing()
        {
            Assert.Empty(Filter(new ModBrowseRules.ModBrowseFilter { Installed = ModBrowseRules.ModInstalledFilter.InstalledOnly }, installed: null));
            Assert.Empty(Filter(new ModBrowseRules.ModBrowseFilter { Installed = ModBrowseRules.ModInstalledFilter.HasUpdateOnly }, hasUpdate: null));
        }

        [Fact]
        public void Filter_NotInstalledOnly_ExcludesInstalled_KeepsTheRest()
        {
            ModBrowseRules.ModBrowseFilter f = new ModBrowseRules.ModBrowseFilter { Installed = ModBrowseRules.ModInstalledFilter.NotInstalledOnly };
            // "alpha" is installed -> dropped; "beta" and "gamma" remain, in input order.
            Assert.Equal(new[] { "Beta", "Gamma" }, Names(Filter(f, installed: new[] { "alpha" })));
        }

        [Fact]
        public void Filter_NotInstalledOnly_NullOrEmptyInstalledSet_KeepsEverything()
        {
            // Unlike the Installed/HasUpdate modes, "not installed" against an empty set means nothing is
            // known installed, so every item counts as not-installed and passes.
            ModBrowseRules.ModBrowseFilter f = new ModBrowseRules.ModBrowseFilter { Installed = ModBrowseRules.ModInstalledFilter.NotInstalledOnly };
            Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, Names(Filter(f, installed: null)));
            Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, Names(Filter(f, installed: new string[0])));
        }

        [Fact]
        public void Filter_NotInstalledOnly_IdLessItem_CountsAsNotInstalled()
        {
            // An item carrying no primary mod id cannot be installed, so NotInstalledOnly includes it.
            List<ModListItem> items = new List<ModListItem>
            {
                Item("NoId"),                              // PrimaryModId == null
                Item("Installed", modIds: new[] { "has" }),
                Item("Fresh", modIds: new[] { "fresh" })
            };
            ModBrowseRules.ModBrowseFilter f = new ModBrowseRules.ModBrowseFilter { Installed = ModBrowseRules.ModInstalledFilter.NotInstalledOnly };
            List<ModListItem> result = ModBrowseRules.Filter(items, null, f, new[] { "has" }, null);
            // "has" is installed -> dropped; the id-less item and the fresh one survive.
            Assert.Equal(new[] { "NoId", "Fresh" }, result.Select(i => i.Name).ToArray());
        }

        // ================================================================ combined with text / order / safety

        [Fact]
        public void Filter_CombinesWithText_AndKeepsAndOfTerms()
        {
            // Text AND the type facet.
            Assert.Equal(new[] { "Alpha" },
                Names(Filter(new ModBrowseRules.ModBrowseFilter { Type = "mod" }, text: "alpha")));
            // AND-of-terms within the text still holds: both terms must land somewhere.
            Assert.Empty(Filter(new ModBrowseRules.ModBrowseFilter(), text: "alpha worldgen"));
        }

        [Fact]
        public void Filter_InputOrderPreserved_AndNeverThrows()
        {
            // The whole list, empty filter -> input order.
            Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, Names(Filter(new ModBrowseRules.ModBrowseFilter())));
            // A null filter leaves only the (here absent) text match, still input order.
            Assert.Equal(new[] { "Alpha", "Beta", "Gamma" },
                ModBrowseRules.Filter(Items(), null, (ModBrowseRules.ModBrowseFilter)null, null, null).Select(i => i.Name).ToArray());
            // Null item list is tolerated.
            Assert.Empty(ModBrowseRules.Filter(null, "x", new ModBrowseRules.ModBrowseFilter(), null, null));
        }

        // ================================================================ DistinctSides / Types / Tags

        [Fact]
        public void DistinctSides_DedupesCaseInsensitive_SkipsBlanks_Ordered()
        {
            List<ModListItem> items = new List<ModListItem>
            {
                Item("a", side: "Client"),
                Item("b", side: "client"),  // dup of Client (case-insensitive)
                Item("c", side: "Server"),
                Item("d", side: "   "),      // blank -> skipped
                Item("e", side: null)        // null -> skipped
            };
            Assert.Equal(new[] { "Client", "Server" }, ModBrowseRules.DistinctSides(items));
        }

        [Fact]
        public void DistinctTypes_DedupesCaseInsensitive_SkipsBlanks_Ordered()
        {
            List<ModListItem> items = new List<ModListItem>
            {
                Item("a", type: "mod"),
                Item("b", type: "MOD"),
                Item("c", type: "externaltool"),
                Item("d", type: null)
            };
            Assert.Equal(new[] { "externaltool", "mod" }, ModBrowseRules.DistinctTypes(items));
        }

        [Fact]
        public void DistinctTags_DedupesCaseInsensitive_SkipsBlanks_Ordered()
        {
            List<ModListItem> items = new List<ModListItem>
            {
                Item("a", tags: new[] { "QoL", "Worldgen" }),
                Item("b", tags: new[] { "qol", "  " }),
                Item("c", tags: new[] { "Utility" })
            };
            Assert.Equal(new[] { "QoL", "Utility", "Worldgen" }, ModBrowseRules.DistinctTags(items));
        }

        [Fact]
        public void Distinct_NullInput_IsEmpty()
        {
            Assert.Empty(ModBrowseRules.DistinctSides(null));
            Assert.Empty(ModBrowseRules.DistinctTypes(null));
            Assert.Empty(ModBrowseRules.DistinctTags(null));
        }

        // ================================================================ ParseGameVersionTags

        [Fact]
        public void ParseGameVersionTags_RealShape_PreservesLongTagId()
        {
            string json = """
            {"statuscode":"200","gameversions":[{"tagid":-281530811482111,"name":"1.22.7","color":"#CCCCCC"}]}
            """;
            List<ModBrowseRules.GameVersionTag> tags = ModBrowseRules.ParseGameVersionTags(json);
            Assert.NotNull(tags);
            ModBrowseRules.GameVersionTag tag = Assert.Single(tags);

            Assert.Equal("1.22.7", tag.Name);
            // The tag id overflows int; it must survive as a long.
            Assert.Equal(-281530811482111L, tag.TagId);
            Assert.True(tag.TagId < int.MinValue);
        }

        [Fact]
        public void ParseGameVersionTags_BadJsonOrStatus_IsNull()
        {
            Assert.Null(ModBrowseRules.ParseGameVersionTags(null));
            Assert.Null(ModBrowseRules.ParseGameVersionTags("   "));
            Assert.Null(ModBrowseRules.ParseGameVersionTags("not json"));
            Assert.Null(ModBrowseRules.ParseGameVersionTags("""{"statuscode":"500","gameversions":[]}"""));
            Assert.Null(ModBrowseRules.ParseGameVersionTags("""{"statuscode":"200"}"""));
        }

        [Fact]
        public void ParseGameVersionTags_SkipsEntriesMissingNameOrTagId()
        {
            string json = """
            {
              "statuscode":"200",
              "gameversions":[
                {"tagid":-100,"name":"1.22.7"},
                {"tagid":-200,"name":"   "},
                {"name":"1.22.6"},
                {"tagid":0,"name":"1.22.5"},
                {"tagid":"notanumber","name":"1.22.4"},
                {"tagid":-300,"name":"1.22.3"}
              ]
            }
            """;
            List<ModBrowseRules.GameVersionTag> tags = ModBrowseRules.ParseGameVersionTags(json);
            Assert.NotNull(tags);
            Assert.Equal(new[] { "1.22.7", "1.22.3" }, tags.Select(t => t.Name).ToArray());
            Assert.Equal(new[] { -100L, -300L }, tags.Select(t => t.TagId).ToArray());
        }

        // ================================================================ PickGameVersionTagIds

        private static List<ModBrowseRules.GameVersionTag> VersionTags() => new List<ModBrowseRules.GameVersionTag>
        {
            new ModBrowseRules.GameVersionTag { Name = "1.22.0",       TagId = -100 },
            new ModBrowseRules.GameVersionTag { Name = "1.22.7",       TagId = -200 },
            new ModBrowseRules.GameVersionTag { Name = "1.22.0-pre.1", TagId = -300 },
            new ModBrowseRules.GameVersionTag { Name = "1.21.0",       TagId = -400 },
            new ModBrowseRules.GameVersionTag { Name = "1.23.0",       TagId = -500 },
            new ModBrowseRules.GameVersionTag { Name = "1.22.7",       TagId = -200 }  // duplicate id
        };

        [Fact]
        public void PickGameVersionTagIds_PicksRunningMajorMinorLine_DedupedInOrder()
        {
            // 1.22.* only (incl the pre tag), 1.21/1.23 excluded, the duplicate -200 collapsed, input order.
            Assert.Equal(new[] { -100L, -200L, -300L },
                ModBrowseRules.PickGameVersionTagIds(VersionTags(), "1.22.7"));
        }

        [Fact]
        public void PickGameVersionTagIds_Empty_WhenNoneMatchOrNoMajorMinor()
        {
            Assert.Empty(ModBrowseRules.PickGameVersionTagIds(VersionTags(), "1.24.0")); // nothing on that line
            Assert.Empty(ModBrowseRules.PickGameVersionTagIds(VersionTags(), ""));        // no major.minor
            Assert.Empty(ModBrowseRules.PickGameVersionTagIds(VersionTags(), null));
            Assert.Empty(ModBrowseRules.PickGameVersionTagIds(null, "1.22.7"));           // no tags
        }
    }
}
