using System.Collections.Generic;
using System.Linq;
using BetterMods.Profiles;
using Xunit;

namespace BetterMods.Tests
{
    public class ModListViewTests
    {
        // ---------------------------------------------------------------- helpers

        private static ModListRow<string> Row(
            string item,
            string name = null,
            string modId = null,
            bool enabled = false,
            bool hasUpdate = false,
            bool locked = false,
            string[] keys = null,
            string enableKey = "default")
        {
            string id = modId ?? item.ToLowerInvariant();
            string[] rowKeys = keys ?? new[] { id + "@1.0.0", id + "@2.0.0" };
            string key = enableKey == "default" ? id + "@2.0.0" : enableKey;
            return new ModListRow<string>(item, id, name ?? item, enabled, hasUpdate, locked, rowKeys, key);
        }

        private static string[] Items(IEnumerable<ModListRow<string>> rows)
        {
            return rows.Select(r => r.Item).ToArray();
        }

        // ---------------------------------------------------------------- Filter

        private static List<ModListRow<string>> FilterRows()
        {
            return new List<ModListRow<string>>
            {
                Row("a", name: "Better Ruins", modId: "betterruins"),
                Row("b", name: "Carry On", modId: "carryon"),
                Row("c", name: "Prospector Info", modId: "prospectorinfo"),
                Row("d", name: "XLib", modId: "xlibrary")
            };
        }

        [Fact]
        public void Filter_MatchesName()
        {
            Assert.Equal(new[] { "b" }, Items(ModListView.Filter(FilterRows(), "Carry")));
        }

        [Fact]
        public void Filter_MatchesModId()
        {
            // "library" is only in the ModId, not in the name "XLib".
            Assert.Equal(new[] { "d" }, Items(ModListView.Filter(FilterRows(), "library")));
        }

        [Fact]
        public void Filter_IsCaseInsensitive()
        {
            Assert.Equal(new[] { "a" }, Items(ModListView.Filter(FilterRows(), "bEtTeR rUiNs")));
            Assert.Equal(new[] { "c" }, Items(ModListView.Filter(FilterRows(), "PROSPECTORINFO")));
        }

        [Fact]
        public void Filter_IgnoresSurroundingWhitespace()
        {
            Assert.Equal(new[] { "b" }, Items(ModListView.Filter(FilterRows(), "  carry \t")));
        }

        [Fact]
        public void Filter_KeepsIncomingOrder()
        {
            // "o" is in Carry On, Prospector Info, and the ModIds carryon / prospectorinfo.
            Assert.Equal(new[] { "b", "c" }, Items(ModListView.Filter(FilterRows(), "o")));
        }

        [Fact]
        public void Filter_NoMatch_ReturnsEmpty()
        {
            Assert.Empty(ModListView.Filter(FilterRows(), "zzz"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("\t\n")]
        public void Filter_BlankOrNull_KeepsEveryRow(string text)
        {
            Assert.Equal(new[] { "a", "b", "c", "d" }, Items(ModListView.Filter(FilterRows(), text)));
        }

        [Fact]
        public void Filter_DropsNullRows_AndToleratesNullInput()
        {
            List<ModListRow<string>> rows = FilterRows();
            rows.Insert(1, null);
            Assert.Equal(new[] { "a", "b", "c", "d" }, Items(ModListView.Filter(rows, null)));
            Assert.Empty(ModListView.Filter<string>(null, "x"));
        }

        // ---------------------------------------------------------------- IsFiltering

        [Theory]
        [InlineData(null, false)]
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData("\t", false)]
        [InlineData("a", true)]
        [InlineData("  a  ", true)]
        public void IsFiltering_TrueOnlyForNonBlankText(string text, bool expected)
        {
            Assert.Equal(expected, ModListView.IsFiltering(text));
        }

        // ---------------------------------------------------------------- Sort

        private static List<ModListRow<string>> SortRows()
        {
            return new List<ModListRow<string>>
            {
                Row("charlie", name: "Charlie", enabled: false, hasUpdate: true),
                Row("alpha", name: "alpha", enabled: true, hasUpdate: false),
                Row("delta", name: "Delta", enabled: true, hasUpdate: true),
                Row("bravo", name: "Bravo", enabled: false, hasUpdate: false)
            };
        }

        [Fact]
        public void Sort_Name_IsCaseInsensitive()
        {
            Assert.Equal(new[] { "alpha", "bravo", "charlie", "delta" },
                Items(ModListView.Sort(SortRows(), ModListSort.Name)));
        }

        [Fact]
        public void Sort_EnabledFirst_EnabledThenRest_EachByName()
        {
            Assert.Equal(new[] { "alpha", "delta", "bravo", "charlie" },
                Items(ModListView.Sort(SortRows(), ModListSort.EnabledFirst)));
        }

        [Fact]
        public void Sort_UpdatesFirst_UpdatesThenRest_EachByName()
        {
            Assert.Equal(new[] { "charlie", "delta", "alpha", "bravo" },
                Items(ModListView.Sort(SortRows(), ModListSort.UpdatesFirst)));
        }

        // Rows whose names compare equal (case-insensitively) must keep their incoming order.
        private static List<ModListRow<string>> TieRows()
        {
            return new List<ModListRow<string>>
            {
                Row("z1", name: "Same", enabled: true, hasUpdate: true),
                Row("a", name: "Aardvark", enabled: false, hasUpdate: false),
                Row("z2", name: "SAME", enabled: true, hasUpdate: true),
                Row("z3", name: "same", enabled: true, hasUpdate: true),
                Row("z4", name: "Same", enabled: false, hasUpdate: false),
                Row("z5", name: "same", enabled: false, hasUpdate: false)
            };
        }

        [Fact]
        public void Sort_Name_TiesKeepIncomingOrder()
        {
            Assert.Equal(new[] { "a", "z1", "z2", "z3", "z4", "z5" },
                Items(ModListView.Sort(TieRows(), ModListSort.Name)));
        }

        [Fact]
        public void Sort_EnabledFirst_TiesKeepNameOrder()
        {
            Assert.Equal(new[] { "z1", "z2", "z3", "a", "z4", "z5" },
                Items(ModListView.Sort(TieRows(), ModListSort.EnabledFirst)));
        }

        [Fact]
        public void Sort_UpdatesFirst_TiesKeepNameOrder()
        {
            Assert.Equal(new[] { "z1", "z2", "z3", "a", "z4", "z5" },
                Items(ModListView.Sort(TieRows(), ModListSort.UpdatesFirst)));
        }

        [Fact]
        public void Sort_TiesKeepIncomingOrder_WhenInputReversed()
        {
            List<ModListRow<string>> rows = TieRows();
            rows.Reverse();
            Assert.Equal(new[] { "a", "z5", "z4", "z3", "z2", "z1" },
                Items(ModListView.Sort(rows, ModListSort.Name)));
        }

        [Fact]
        public void Sort_DropsNullRows_AndToleratesNullInput()
        {
            List<ModListRow<string>> rows = SortRows();
            rows.Add(null);
            Assert.Equal(4, ModListView.Sort(rows, ModListSort.EnabledFirst).Count);
            Assert.Empty(ModListView.Sort<string>(null, ModListSort.Name));
        }

        [Fact]
        public void Sort_DoesNotMutateInput()
        {
            List<ModListRow<string>> rows = SortRows();
            string[] before = Items(rows);
            ModListView.Sort(rows, ModListSort.Name);
            Assert.Equal(before, Items(rows));
        }

        [Fact]
        public void Apply_FiltersThenSorts()
        {
            List<ModListRow<string>> rows = SortRows();
            // " L " matches Charlie, alpha and Delta, not Bravo.
            Assert.Equal(new[] { "alpha", "delta", "charlie" },
                Items(ModListView.Apply(rows, " L ", ModListSort.EnabledFirst)));
            Assert.Equal(new[] { "alpha", "delta", "bravo", "charlie" },
                Items(ModListView.Apply(rows, null, ModListSort.EnabledFirst)));
            Assert.Equal(new[] { "delta" },
                Items(ModListView.Apply(rows, "delt", ModListSort.UpdatesFirst)));
        }

        // ---------------------------------------------------------------- NextSort / labels

        [Theory]
        [InlineData(ModListSort.Name, ModListSort.EnabledFirst)]
        [InlineData(ModListSort.EnabledFirst, ModListSort.UpdatesFirst)]
        [InlineData(ModListSort.UpdatesFirst, ModListSort.Name)]
        public void NextSort_Cycles(ModListSort from, ModListSort expected)
        {
            Assert.Equal(expected, ModListView.NextSort(from));
        }

        [Fact]
        public void NextSort_ThreeStepsReturnsToStart()
        {
            foreach (ModListSort mode in new[] { ModListSort.Name, ModListSort.EnabledFirst, ModListSort.UpdatesFirst })
            {
                Assert.Equal(mode, ModListView.NextSort(ModListView.NextSort(ModListView.NextSort(mode))));
            }
        }

        [Fact]
        public void SortLabels_AreDistinctAndAscii()
        {
            IReadOnlyList<string> labels = ModListView.AllSortLabels();
            Assert.Equal(3, labels.Distinct().Count());
            Assert.All(labels, l => Assert.True(l.All(ch => ch < 128), l));
        }

        // ---------------------------------------------------------------- MasterState / CanToggle / ClickEnables

        [Fact]
        public void MasterState_IgnoresLockedRows_AllUnlockedOn()
        {
            var rows = new[]
            {
                Row("a", enabled: true),
                Row("b", enabled: true),
                Row("locked-off", enabled: false, locked: true)
            };
            Assert.Equal(MasterToggleState.All, ModListView.MasterState(rows));
            Assert.True(ModListView.CanToggle(rows));
            Assert.False(ModListView.ClickEnables(ModListView.MasterState(rows)));
        }

        [Fact]
        public void MasterState_IgnoresLockedRows_NoUnlockedOn()
        {
            var rows = new[]
            {
                Row("a", enabled: false),
                Row("b", enabled: false),
                Row("locked-on", enabled: true, locked: true)
            };
            Assert.Equal(MasterToggleState.None, ModListView.MasterState(rows));
            Assert.True(ModListView.CanToggle(rows));
            Assert.True(ModListView.ClickEnables(ModListView.MasterState(rows)));
        }

        [Fact]
        public void MasterState_MixedUnlocked_IsSome()
        {
            var rows = new[]
            {
                Row("a", enabled: true),
                Row("b", enabled: false),
                Row("locked-on", enabled: true, locked: true)
            };
            Assert.Equal(MasterToggleState.Some, ModListView.MasterState(rows));
            Assert.True(ModListView.CanToggle(rows));
            Assert.True(ModListView.ClickEnables(ModListView.MasterState(rows)));
        }

        [Fact]
        public void MasterState_EveryRowLocked_IsNone_AndCannotToggle()
        {
            var rows = new[]
            {
                Row("a", enabled: true, locked: true),
                Row("b", enabled: true, locked: true),
                Row("c", enabled: false, locked: true)
            };
            Assert.Equal(MasterToggleState.None, ModListView.MasterState(rows));
            Assert.False(ModListView.CanToggle(rows));
        }

        [Fact]
        public void MasterState_EmptyOrNull_IsNone_AndCannotToggle()
        {
            Assert.Equal(MasterToggleState.None, ModListView.MasterState(new ModListRow<string>[0]));
            Assert.Equal(MasterToggleState.None, ModListView.MasterState<string>(null));
            Assert.False(ModListView.CanToggle(new ModListRow<string>[0]));
            Assert.False(ModListView.CanToggle<string>(null));
        }

        [Fact]
        public void MasterState_SkipsNullRows()
        {
            var rows = new[] { Row("a", enabled: true), null };
            Assert.Equal(MasterToggleState.All, ModListView.MasterState(rows));
        }

        [Fact]
        public void CanToggle_FalseWhenOnlyUnlockedRowsHaveNoKeys()
        {
            var rows = new[]
            {
                Row("keyless", keys: new string[0]),
                Row("locked", locked: true)
            };
            Assert.False(ModListView.CanToggle(rows));
        }

        [Theory]
        [InlineData(MasterToggleState.None, true)]
        [InlineData(MasterToggleState.Some, true)]
        [InlineData(MasterToggleState.All, false)]
        public void ClickEnables_UnlessAllOn(MasterToggleState state, bool expected)
        {
            Assert.Equal(expected, ModListView.ClickEnables(state));
        }

        // ---------------------------------------------------------------- BulkSelections

        [Fact]
        public void BulkSelections_Enable_UsesEnableKey_AndSkipsLockedUnchangedKeyless()
        {
            var off = Row("off", modId: "off", enabled: false,
                keys: new[] { "off@1.0.0", "off@2.0.0", "off@3.0.0" }, enableKey: "off@1.0.0");
            var alreadyOn = Row("on", enabled: true);
            var locked = Row("locked", enabled: false, locked: true);
            var keyless = Row("keyless", enabled: false, keys: new string[0]);
            var blankKeysOnly = Row("blank", enabled: false, keys: new[] { "", "  ", null });
            var off2 = Row("off2", modId: "off2", enabled: false, keys: new[] { "off2@0.5.0" }, enableKey: "off2@0.5.0");

            var changed = new List<ModListRow<string>>();
            var selections = ModListView.BulkSelections(
                new[] { off, alreadyOn, locked, keyless, blankKeysOnly, null, off2 }, true, changed);

            Assert.Equal(2, selections.Count);
            Assert.Equal(new[] { "off@1.0.0", "off@2.0.0", "off@3.0.0" }, selections[0].Key);
            Assert.Equal("off@1.0.0", selections[0].Value);
            Assert.Equal(new[] { "off2@0.5.0" }, selections[1].Key);
            Assert.Equal("off2@0.5.0", selections[1].Value);
            Assert.Equal(new[] { "off", "off2" }, Items(changed));
        }

        [Fact]
        public void BulkSelections_Enable_SkipsRowsWithoutEnableKey()
        {
            var noKey = Row("nokey", enabled: false, enableKey: null);
            var blankKey = Row("blankkey", enabled: false, enableKey: "   ");
            var good = Row("good", enabled: false);

            var changed = new List<ModListRow<string>>();
            var selections = ModListView.BulkSelections(new[] { noKey, blankKey, good }, true, changed);

            Assert.Single(selections);
            Assert.Equal("good@2.0.0", selections[0].Value);
            Assert.Equal(new[] { "good" }, Items(changed));
        }

        [Fact]
        public void BulkSelections_Disable_WritesNull_AndSkipsLockedUnchangedKeyless()
        {
            var on = Row("on", modId: "on", enabled: true, keys: new[] { "on@1.0.0", "", "on@2.0.0" });
            var alreadyOff = Row("off", enabled: false);
            var lockedOn = Row("locked", enabled: true, locked: true);
            var keylessOn = Row("keyless", enabled: true, keys: new string[0]);
            var onNoEnableKey = Row("noenablekey", modId: "nek", enabled: true, keys: new[] { "nek@1.0.0" }, enableKey: null);

            var changed = new List<ModListRow<string>>();
            var selections = ModListView.BulkSelections(
                new[] { on, alreadyOff, lockedOn, keylessOn, onNoEnableKey }, false, changed);

            Assert.Equal(2, selections.Count);
            // Blank keys are dropped from the write.
            Assert.Equal(new[] { "on@1.0.0", "on@2.0.0" }, selections[0].Key);
            Assert.Null(selections[0].Value);
            // Disabling does not need an EnableKey.
            Assert.Equal(new[] { "nek@1.0.0" }, selections[1].Key);
            Assert.Null(selections[1].Value);
            Assert.Equal(new[] { "on", "noenablekey" }, Items(changed));
        }

        [Fact]
        public void BulkSelections_EveryRowLocked_WritesNothing()
        {
            var rows = new[]
            {
                Row("a", enabled: false, locked: true),
                Row("b", enabled: true, locked: true)
            };
            var changed = new List<ModListRow<string>>();
            Assert.Empty(ModListView.BulkSelections(rows, true, changed));
            Assert.Empty(ModListView.BulkSelections(rows, false, changed));
            Assert.Empty(changed);
        }

        [Fact]
        public void BulkSelections_NullInputAndNullChanged_AreTolerated()
        {
            Assert.Empty(ModListView.BulkSelections<string>(null, true));
            Assert.Single(ModListView.BulkSelections(new[] { Row("a", enabled: false) }, true));
        }

        [Fact]
        public void BulkSelections_KeyListIsACopy()
        {
            var keys = new[] { "a@1.0.0" };
            var row = Row("a", enabled: true, keys: keys);
            var selections = ModListView.BulkSelections(new[] { row }, false);
            selections[0].Key.Add("mutated");
            Assert.Single(row.Keys);
        }

        // ---------------------------------------------------------------- CountText

        [Fact]
        public void CountText_WithoutFilter()
        {
            Assert.Equal("3 of 10 on", ModListView.CountText(4, 3, 10, false));
        }

        [Fact]
        public void CountText_WithFilter()
        {
            Assert.Equal("4 shown" + ModListView.CountSeparator + "3 of 10 on", ModListView.CountText(4, 3, 10, true));
            Assert.Equal("4 shown · 3 of 10 on", ModListView.CountText(4, 3, 10, true));
        }

        [Fact]
        public void CountText_NegativeInputsCountAsZero()
        {
            Assert.Equal("0 shown · 0 of 0 on", ModListView.CountText(-1, -2, -3, true));
        }

        [Fact]
        public void CountText_FromRows_CountsWholeListIncludingLocked()
        {
            var all = new List<ModListRow<string>>
            {
                Row("a", enabled: true),
                Row("b", enabled: false),
                Row("c", enabled: true, locked: true),
                null
            };
            Assert.Equal("2 of 3 on", ModListView.CountText(all, 1, false));
            Assert.Equal("1 shown · 2 of 3 on", ModListView.CountText(all, 1, true));
            Assert.Equal("0 of 0 on", ModListView.CountText<string>(null, 0, false));
        }

        [Fact]
        public void CountText_FromRows_MatchesFilterUsage()
        {
            List<ModListRow<string>> all = FilterRows();
            string text = "carry";
            List<ModListRow<string>> shown = ModListView.Filter(all, text);
            Assert.Equal("1 shown · 0 of 4 on", ModListView.CountText(all, shown.Count, ModListView.IsFiltering(text)));
            Assert.Equal("0 of 4 on", ModListView.CountText(all, all.Count, ModListView.IsFiltering("  ")));
        }
    }
}
