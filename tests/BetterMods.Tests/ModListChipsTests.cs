using System;
using System.Collections.Generic;
using BetterMods.Profiles;
using Xunit;

namespace BetterMods.Tests
{
    public class ModListChipsTests
    {
        private static ModChipFacts Facts(bool enabled = false, bool update = false, bool code = false, bool content = false)
        {
            return new ModChipFacts(enabled, update, code, content);
        }

        // ---------------------------------------------------------------- Matches

        [Fact]
        public void Matches_EveryChip()
        {
            ModChipFacts on = Facts(enabled: true);
            ModChipFacts off = Facts();

            Assert.True(ModListChips.Matches(ModListChip.All, on));
            Assert.True(ModListChips.Matches(ModListChip.All, off));

            Assert.True(ModListChips.Matches(ModListChip.Enabled, on));
            Assert.False(ModListChips.Matches(ModListChip.Enabled, off));

            Assert.False(ModListChips.Matches(ModListChip.Disabled, on));
            Assert.True(ModListChips.Matches(ModListChip.Disabled, off));

            Assert.True(ModListChips.Matches(ModListChip.Updates, Facts(update: true)));
            Assert.False(ModListChips.Matches(ModListChip.Updates, off));

            Assert.True(ModListChips.Matches(ModListChip.Code, Facts(code: true)));
            Assert.False(ModListChips.Matches(ModListChip.Code, Facts(content: true)));

            Assert.True(ModListChips.Matches(ModListChip.Content, Facts(content: true)));
            Assert.False(ModListChips.Matches(ModListChip.Content, Facts(code: true)));
        }

        // ---------------------------------------------------------------- Apply

        private static readonly Dictionary<string, ModChipFacts> Rows = new Dictionary<string, ModChipFacts>
        {
            ["a"] = Facts(enabled: true, code: true),
            ["b"] = Facts(update: true, content: true),
            ["c"] = Facts(enabled: true, update: true, content: true),
            ["d"] = Facts()
        };

        private static readonly string[] Order = { "d", "c", "b", "a" };

        [Fact]
        public void Apply_KeepsIncomingOrder()
        {
            Assert.Equal(new[] { "c", "a" }, ModListChips.Apply(Order, k => Rows[k], ModListChip.Enabled));
            Assert.Equal(new[] { "d", "b" }, ModListChips.Apply(Order, k => Rows[k], ModListChip.Disabled));
            Assert.Equal(new[] { "c", "b" }, ModListChips.Apply(Order, k => Rows[k], ModListChip.Updates));
            Assert.Equal(new[] { "a" }, ModListChips.Apply(Order, k => Rows[k], ModListChip.Code));
            Assert.Equal(new[] { "c", "b" }, ModListChips.Apply(Order, k => Rows[k], ModListChip.Content));
        }

        [Fact]
        public void Apply_DropsNulls()
        {
            string[] items = { "a", null, "b", null };
            Assert.Equal(new[] { "a", "b" }, ModListChips.Apply(items, k => Rows[k], ModListChip.All));
            Assert.Equal(new[] { "a" }, ModListChips.Apply(items, k => Rows[k], ModListChip.Enabled));
        }

        [Fact]
        public void Apply_All_KeepsEverything_WithoutCallingFacts()
        {
            int calls = 0;
            List<string> kept = ModListChips.Apply(Order, k => { calls++; return Rows[k]; }, ModListChip.All);
            Assert.Equal(Order, kept);
            Assert.Equal(0, calls);
        }

        [Fact]
        public void Apply_ThrowingFacts_KeepsTheItem()
        {
            List<string> kept = ModListChips.Apply(Order, k => k == "d" ? throw new InvalidOperationException("boom") : Rows[k], ModListChip.Enabled);
            Assert.Equal(new[] { "d", "c", "a" }, kept);
        }

        [Fact]
        public void Apply_NullListOrFacts()
        {
            Assert.Empty(ModListChips.Apply<string>(null, k => Rows[k], ModListChip.Enabled));
            Assert.Equal(Order, ModListChips.Apply(Order, null, ModListChip.Enabled));
        }

        // ---------------------------------------------------------------- Counts

        [Fact]
        public void Counts_PerChip()
        {
            int[] counts = ModListChips.Counts(Rows.Values);

            Assert.Equal(6, counts.Length);
            Assert.Equal(4, counts[(int)ModListChip.All]);
            Assert.Equal(2, counts[(int)ModListChip.Enabled]);
            Assert.Equal(2, counts[(int)ModListChip.Disabled]);
            Assert.Equal(2, counts[(int)ModListChip.Updates]);
            Assert.Equal(1, counts[(int)ModListChip.Code]);
            Assert.Equal(2, counts[(int)ModListChip.Content]);
        }

        [Fact]
        public void Counts_NullOrEmpty_AllZero()
        {
            Assert.Equal(new int[6], ModListChips.Counts(null));
            Assert.Equal(new int[6], ModListChips.Counts(new ModChipFacts[0]));
        }

        // ---------------------------------------------------------------- Select / labels

        [Fact]
        public void Select_SingleSelection()
        {
            Assert.Equal(ModListChip.Code, ModListChips.Select(ModListChip.All, ModListChip.Code));
            Assert.Equal(ModListChip.Code, ModListChips.Select(ModListChip.Code, ModListChip.Code));
            Assert.Equal(ModListChip.Enabled, ModListChips.Select(ModListChip.Enabled, (ModListChip)99));
            Assert.Equal(ModListChip.Enabled, ModListChips.Select(ModListChip.Enabled, (ModListChip)(-1)));
        }

        [Fact]
        public void All_InDisplayOrder()
        {
            Assert.Equal(new[] { ModListChip.All, ModListChip.Enabled, ModListChip.Disabled, ModListChip.Updates, ModListChip.Code, ModListChip.Content },
                ModListChips.All);
        }

        [Fact]
        public void Text_LabelAndCount()
        {
            Assert.Equal("Enabled  6", ModListChips.Text(ModListChip.Enabled, 6));
            Assert.Equal("All  0", ModListChips.Text(ModListChip.All, 0));
            Assert.Equal("Updates  0", ModListChips.Text(ModListChip.Updates, -3));
            Assert.Equal("All  2", ModListChips.Text((ModListChip)99, 2));
        }

        [Theory]
        [InlineData(0, 9)]
        [InlineData(9, 9)]
        [InlineData(10, 99)]
        [InlineData(123, 999)]
        [InlineData(-5, 9)]
        public void WidestCount_Cases(int total, int expected)
        {
            Assert.Equal(expected, ModListChips.WidestCount(total));
        }
    }
}
