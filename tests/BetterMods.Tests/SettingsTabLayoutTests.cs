using System.Collections.Generic;
using BetterMods.Gui;
using Xunit;

namespace BetterMods.Tests
{
    public class SettingsTabLayoutTests
    {
        private const double Gap = 10;
        private const double Arrow = 20;

        // ---------------------------------------------------------------- TotalWidth

        [Fact]
        public void TotalWidth_SumsWithGaps_NegativeAsZero()
        {
            Assert.Equal(0.0, SettingsTabLayout.TotalWidth(null, Gap));
            Assert.Equal(0.0, SettingsTabLayout.TotalWidth(new double[0], Gap));
            Assert.Equal(50.0, SettingsTabLayout.TotalWidth(new double[] { 50 }, Gap));
            Assert.Equal(80.0, SettingsTabLayout.TotalWidth(new double[] { 50, 20 }, Gap));
            Assert.Equal(30.0, SettingsTabLayout.TotalWidth(new double[] { -5, 20 }, Gap));
        }

        // ---------------------------------------------------------------- PageStarts

        [Fact]
        public void PageStarts_PacksGreedily()
        {
            // 100 + 10 + 100 = 210 fits 240; a third does not.
            Assert.Equal(new[] { 0, 2 }, SettingsTabLayout.PageStarts(new double[] { 100, 100, 100, 100 }, 240, Gap));
            Assert.Equal(new[] { 0 }, SettingsTabLayout.PageStarts(new double[] { 50, 50 }, 110, Gap));
            Assert.Equal(new[] { 0, 1 }, SettingsTabLayout.PageStarts(new double[] { 50, 51 }, 110, Gap));
        }

        [Fact]
        public void PageStarts_EveryPageHoldsAtLeastOneTab()
        {
            Assert.Equal(new[] { 0, 1, 2 }, SettingsTabLayout.PageStarts(new double[] { 500, 500, 10 }, 100, Gap));
        }

        [Fact]
        public void PageStarts_TooSmallAPage_UsesTheMinimum()
        {
            // Room 0 is treated as MinPageWidth (60): two 25-wide tabs (25 + 10 + 25 = 60) share a page.
            Assert.Equal(new[] { 0, 2 }, SettingsTabLayout.PageStarts(new double[] { 25, 25, 25 }, 0, Gap));
        }

        [Fact]
        public void PageStarts_NoTabs_Empty()
        {
            Assert.Empty(SettingsTabLayout.PageStarts(null, 100, Gap));
            Assert.Empty(SettingsTabLayout.PageStarts(new double[0], 100, Gap));
        }

        // ---------------------------------------------------------------- PageOf

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 0)]
        [InlineData(2, 1)]
        [InlineData(4, 1)]
        [InlineData(5, 2)]
        [InlineData(99, 2)]
        [InlineData(-1, 0)]
        public void PageOf(int index, int expected)
        {
            Assert.Equal(expected, SettingsTabLayout.PageOf(new[] { 0, 2, 5 }, index));
        }

        [Fact]
        public void PageOf_NoPages_IsZero()
        {
            Assert.Equal(0, SettingsTabLayout.PageOf(null, 3));
            Assert.Equal(0, SettingsTabLayout.PageOf(new List<int>(), 3));
        }

        // ---------------------------------------------------------------- Layout

        [Fact]
        public void Layout_NoTabs_IsNull()
        {
            Assert.Null(SettingsTabLayout.Layout(null, 0, 300, Gap, Arrow, 0));
            Assert.Null(SettingsTabLayout.Layout(new double[0], 0, 300, Gap, Arrow, 0));
        }

        [Fact]
        public void Layout_AllFit_NoArrows()
        {
            SettingsTabRow row = SettingsTabLayout.Layout(new double[] { 50, 70, -3 }, 100, 300, Gap, Arrow, 3);

            Assert.False(row.Paged);
            Assert.Equal(0, row.Page);
            Assert.Equal(1, row.PageCount);
            Assert.False(row.HasPrevious);
            Assert.False(row.HasNext);
            Assert.Equal(new[] { 0, 1, 2 }, row.Visible);
            Assert.Equal(new[] { 100.0, 160.0, 240.0 }, row.X);
            Assert.Equal(new[] { 50.0, 70.0, 0.0 }, row.Widths);
            Assert.Equal(240.0, row.EndX);
        }

        [Fact]
        public void Layout_ExactFit_IsNotPaged()
        {
            SettingsTabRow row = SettingsTabLayout.Layout(new double[] { 145, 145 }, 0, 300, Gap, Arrow, 0);
            Assert.False(row.Paged);
            Assert.Equal(300.0, row.EndX);
        }

        [Fact]
        public void Layout_Paged_FirstPage()
        {
            // Page room: 300 - 0 - 2 * (20 + 10) = 240 -> pages [0,1] and [2,3].
            SettingsTabRow row = SettingsTabLayout.Layout(new double[] { 100, 100, 100, 100 }, 0, 300, Gap, Arrow, 0);

            Assert.True(row.Paged);
            Assert.Equal(0, row.Page);
            Assert.Equal(2, row.PageCount);
            Assert.False(row.HasPrevious);
            Assert.True(row.HasNext);
            Assert.Equal(new[] { 0, 1 }, row.Visible);
            Assert.Equal(new[] { 30.0, 140.0 }, row.X);
            Assert.Equal(new[] { 100.0, 100.0 }, row.Widths);
            Assert.Equal(0.0, row.PrevX);
            Assert.Equal(280.0, row.NextX);
            Assert.Equal(Arrow, row.ArrowWidth);
            Assert.Equal(300.0, row.EndX);
        }

        [Fact]
        public void Layout_Paged_LastPage_NextDisabled()
        {
            SettingsTabRow row = SettingsTabLayout.Layout(new double[] { 100, 100, 100, 100, 100 }, 0, 300, Gap, Arrow, 2);

            Assert.Equal(2, row.Page);
            Assert.Equal(3, row.PageCount);
            Assert.True(row.HasPrevious);
            Assert.False(row.HasNext);
            Assert.Equal(new[] { 4 }, row.Visible);
            Assert.Equal(new[] { 30.0 }, row.X);
        }

        [Fact]
        public void Layout_Paged_MiddlePage_BothArrows()
        {
            SettingsTabRow row = SettingsTabLayout.Layout(new double[] { 100, 100, 100, 100, 100 }, 0, 300, Gap, Arrow, 1);
            Assert.True(row.HasPrevious);
            Assert.True(row.HasNext);
            Assert.Equal(new[] { 2, 3 }, row.Visible);
        }

        [Theory]
        [InlineData(-5, 0)]
        [InlineData(7, 1)]
        public void Layout_PageClamped(int page, int expected)
        {
            SettingsTabRow row = SettingsTabLayout.Layout(new double[] { 100, 100, 100, 100 }, 0, 300, Gap, Arrow, page);
            Assert.Equal(expected, row.Page);
        }

        [Fact]
        public void Layout_TabWiderThanPage_IsCutToThePage()
        {
            SettingsTabRow row = SettingsTabLayout.Layout(new double[] { 500, 50 }, 0, 300, Gap, Arrow, 0);

            Assert.True(row.Paged);
            Assert.Equal(2, row.PageCount);
            Assert.Equal(new[] { 0 }, row.Visible);
            Assert.Equal(new[] { 240.0 }, row.Widths);
            Assert.True(row.X[0] + row.Widths[0] <= row.NextX);
        }

        [Fact]
        public void Layout_RowShorterThanMinimumPage_StillPages()
        {
            // Room after the arrows is negative; the page keeps MinPageWidth and overruns maxEndX.
            SettingsTabRow row = SettingsTabLayout.Layout(new double[] { 100, 100 }, 0, 50, Gap, Arrow, 0);

            Assert.True(row.Paged);
            Assert.Equal(new[] { 0 }, row.Visible);
            Assert.Equal(new[] { SettingsTabLayout.MinPageWidth }, row.Widths);
            Assert.Equal(30.0 + SettingsTabLayout.MinPageWidth + Gap, row.NextX);
        }

        [Fact]
        public void PageWidth_LeavesRoomForBothArrows_AtLeastTheMinimum()
        {
            Assert.Equal(240.0, SettingsTabLayout.PageWidth(0, 300, Gap, Arrow));
            Assert.Equal(SettingsTabLayout.MinPageWidth, SettingsTabLayout.PageWidth(0, 50, Gap, Arrow));
        }

        // ---------------------------------------------------------------- InGameRowEnd

        [Theory]
        // vanilla, needed, preferredMax, screenRoom, expected
        [InlineData(500, 400, 900, 1000, 500)]   // mod tabs need less than vanilla's own row
        [InlineData(500, 700, 900, 1000, 700)]   // as far as needed
        [InlineData(500, 1200, 900, 1000, 900)]  // capped by the preferred max
        [InlineData(500, 1200, 900, 800, 800)]   // capped by the screen
        [InlineData(500, 1200, 900, 300, 500)]   // never shorter than vanilla's row
        public void InGameRowEnd(double vanilla, double needed, double preferredMax, double screenRoom, double expected)
        {
            Assert.Equal(expected, SettingsTabLayout.InGameRowEnd(vanilla, needed, preferredMax, screenRoom));
        }
    }
}
