using System.Collections.Generic;
using System.Linq;
using BetterMods.Gui;
using Xunit;

namespace BetterMods.Tests
{
    public class ModManagerLayoutRulesTests
    {
        private static void AssertRect(double x, double y, double w, double h, ModRect actual)
        {
            Assert.Equal(new ModRect(x, y, w, h), actual);
        }

        // ---------------------------------------------------------------- ModRect

        [Fact]
        public void ModRect_NegativeOrNonFiniteValues_Clamp()
        {
            ModRect r = new ModRect(double.NaN, double.PositiveInfinity, -5, double.NaN);
            AssertRect(0, 0, 0, 0, r);
        }

        [Fact]
        public void ModRect_Contains_TopLeftInclusive_BottomRightExclusive()
        {
            ModRect r = new ModRect(10, 20, 30, 40);
            Assert.True(r.Contains(10, 20));
            Assert.False(r.Contains(40, 30));
            Assert.False(r.Contains(20, 60));
            Assert.False(new ModRect(0, 0, 0, 10).Contains(0, 0));
        }

        // ---------------------------------------------------------------- Compute

        [Fact]
        public void Compute_NoNotices_Regions()
        {
            ModManagerFrame f = ModManagerLayoutRules.Compute(800, 600, 0, 20);

            AssertRect(0, 0, 800, 28, f.Header);
            AssertRect(0, 570, 800, 30, f.StatusBar);
            AssertRect(0, 36, 184, 526, f.Sidebar);
            AssertRect(190, 36, 1, 526, f.Divider);
            AssertRect(196, 36, 604, 28, f.Toolbar);
            AssertRect(196, 72, 604, 26, f.Chips);
            Assert.Equal(0, f.Notices.Height);
            // list width = main (604) - scrollbar (20) - 3
            AssertRect(196, 106, 581, 456, f.List);
            // scrollbar 3 right of the list, ends at the content's right edge
            AssertRect(780, 106, 20, 456, f.Scrollbar);
            Assert.Equal(f.List.Right + 3, f.Scrollbar.X);
            Assert.Equal(800, f.Scrollbar.Right);
        }

        [Fact]
        public void Compute_WithNotices_PushesListDown()
        {
            ModManagerFrame f = ModManagerLayoutRules.Compute(800, 600, 40, 20);

            AssertRect(196, 106, 604, 40, f.Notices);
            AssertRect(196, 154, 581, 408, f.List);
            AssertRect(780, 154, 20, 408, f.Scrollbar);
        }

        [Fact]
        public void Compute_BodyStartsUnderHeader_StatusBarAtBottom()
        {
            ModManagerFrame f = ModManagerLayoutRules.Compute(1000, 700, 0, 10);
            Assert.Equal(36, f.Sidebar.Y);
            Assert.Equal(36, f.Toolbar.Y);
            Assert.Equal(670, f.StatusBar.Y);
            Assert.Equal(f.StatusBar.Y - 8, f.Sidebar.Bottom);
            Assert.Equal(f.StatusBar.Y - 8, f.List.Bottom);
        }

        [Fact]
        public void Compute_TinyBox_NeverNegative()
        {
            ModManagerFrame f = ModManagerLayoutRules.Compute(10, 10, 0, 20);
            Assert.Equal(36, f.StatusBar.Y);
            Assert.Equal(0, f.List.Width);
            Assert.Equal(0, f.List.Height);
            Assert.Equal(0, f.Toolbar.Width);
        }

        // ---------------------------------------------------------------- Fits

        [Fact]
        public void Fits_MinimumWidth_576()
        {
            Assert.Equal(576, ModManagerLayoutRules.MinContentWidth);
            Assert.False(ModManagerLayoutRules.Fits(575, 1000, 0));
            Assert.True(ModManagerLayoutRules.Fits(576, 1000, 0));
        }

        [Fact]
        public void Fits_NeedsOneProfileItemInSidebar()
        {
            // sidebar bottom = h - 38; one item (30) needs sidebar bottom >= 264
            Assert.False(ModManagerLayoutRules.Fits(800, 301, 0));
            Assert.True(ModManagerLayoutRules.Fits(800, 302, 0));
        }

        [Fact]
        public void Fits_NeedsListHeight120()
        {
            // list height = h - 152 - notices; at h=1000 the sidebar is never the limit
            Assert.Equal(120, ModManagerLayoutRules.Compute(800, 1000, 728, 0).List.Height);
            Assert.True(ModManagerLayoutRules.Fits(800, 1000, 728));
            Assert.False(ModManagerLayoutRules.Fits(800, 1000, 729));
        }

        [Fact]
        public void Fits_NonFinite_IsFalse()
        {
            Assert.False(ModManagerLayoutRules.Fits(double.NaN, 1000, 0));
            Assert.False(ModManagerLayoutRules.Fits(800, double.PositiveInfinity, 0));
        }

        // ---------------------------------------------------------------- Sidebar

        private static readonly ModRect SidebarRect = new ModRect(0, 36, 184, 526); // bottom 562

        [Fact]
        public void Sidebar_ThreeButtons()
        {
            ModSidebarLayout s = ModManagerLayoutRules.Sidebar(SidebarRect, 5, 32);

            AssertRect(0, 36, 184, 18, s.GroupLabel);
            AssertRect(0, 60, 184, 158, s.Profiles);
            AssertRect(0, 224, 184, 28, s.NewProfile);
            AssertRect(0, 534, 184, 28, s.Import);
            AssertRect(0, 500, 184, 28, s.Export);
            AssertRect(0, 466, 184, 28, s.Apply);
            AssertRect(0, 428, 184, 32, s.Hint);
        }

        [Fact]
        public void Sidebar_TwoButtons_DropsImport()
        {
            ModSidebarLayout s = ModManagerLayoutRules.Sidebar(SidebarRect, 5, 32, 2);

            AssertRect(0, 562, 184, 0, s.Import);
            AssertRect(0, 534, 184, 28, s.Export);
            AssertRect(0, 500, 184, 28, s.Apply);
            AssertRect(0, 462, 184, 32, s.Hint);
        }

        [Fact]
        public void Sidebar_OneButton_KeepsOnlyApply()
        {
            ModSidebarLayout s = ModManagerLayoutRules.Sidebar(SidebarRect, 5, 32, 1);

            AssertRect(0, 562, 184, 0, s.Import);
            AssertRect(0, 562, 184, 0, s.Export);
            AssertRect(0, 534, 184, 28, s.Apply);
            AssertRect(0, 496, 184, 32, s.Hint);
        }

        [Fact]
        public void Sidebar_ButtonCountClamps()
        {
            ModSidebarLayout zero = ModManagerLayoutRules.Sidebar(SidebarRect, 5, 32, 0);
            ModSidebarLayout one = ModManagerLayoutRules.Sidebar(SidebarRect, 5, 32, 1);
            Assert.Equal(one.Apply, zero.Apply);
            Assert.Equal(one.Export, zero.Export);

            ModSidebarLayout nine = ModManagerLayoutRules.Sidebar(SidebarRect, 5, 32, 9);
            ModSidebarLayout three = ModManagerLayoutRules.Sidebar(SidebarRect, 5, 32, 3);
            Assert.Equal(three.Import, nine.Import);
            Assert.Equal(three.Apply, nine.Apply);
        }

        [Fact]
        public void Sidebar_ListHeightClampsAboveNewProfile()
        {
            // room: hint.Y (428) - 6 - 28 - 6 - listTop (60) = 328
            ModSidebarLayout s = ModManagerLayoutRules.Sidebar(SidebarRect, 20, 32);
            Assert.Equal(328, s.Profiles.Height);
            Assert.Equal(s.Hint.Y - 6, s.NewProfile.Bottom);
        }

        [Fact]
        public void Sidebar_NoProfiles_NoHint()
        {
            ModSidebarLayout s = ModManagerLayoutRules.Sidebar(SidebarRect, 0, 0);
            Assert.Equal(0, s.Profiles.Height);
            Assert.Equal(66, s.NewProfile.Y);
            AssertRect(0, 466, 184, 0, s.Hint);
        }

        [Fact]
        public void ProfileListHeight_ItemsAndGaps()
        {
            Assert.Equal(0, ModManagerLayoutRules.ProfileListHeight(0));
            Assert.Equal(0, ModManagerLayoutRules.ProfileListHeight(-3));
            Assert.Equal(30, ModManagerLayoutRules.ProfileListHeight(1));
            Assert.Equal(158, ModManagerLayoutRules.ProfileListHeight(5));
        }

        [Fact]
        public void ProfileItem_PitchAndScroll()
        {
            AssertRect(0, 64, 184, 30, ModManagerLayoutRules.ProfileItem(2, 184, 0));
            AssertRect(0, 54, 184, 30, ModManagerLayoutRules.ProfileItem(2, 184, 10));
        }

        // ---------------------------------------------------------------- ProfileIndexAt

        [Theory]
        [InlineData(0.0, 0.0, 0)]
        [InlineData(29.9, 0.0, 0)]
        [InlineData(30.0, 0.0, -1)]   // gap
        [InlineData(31.9, 0.0, -1)]   // gap
        [InlineData(32.0, 0.0, 1)]
        [InlineData(93.0, 0.0, 2)]
        [InlineData(95.0, 0.0, -1)]   // gap after the last item
        [InlineData(96.0, 0.0, -1)]   // past the end
        [InlineData(-1.0, 0.0, -1)]
        [InlineData(0.0, 32.0, 1)]    // scrolled
        [InlineData(10.0, 64.0, 2)]
        [InlineData(0.0, -50.0, 0)]   // negative scroll counts as 0
        public void ProfileIndexAt_Cases(double y, double scroll, int expected)
        {
            Assert.Equal(expected, ModManagerLayoutRules.ProfileIndexAt(y, scroll, 3));
        }

        [Fact]
        public void ProfileIndexAt_EmptyOrNaN_IsMinusOne()
        {
            Assert.Equal(-1, ModManagerLayoutRules.ProfileIndexAt(5, 0, 0));
            Assert.Equal(-1, ModManagerLayoutRules.ProfileIndexAt(double.NaN, 0, 3));
        }

        // ---------------------------------------------------------------- scrolling

        [Fact]
        public void MaxProfileScroll_Cases()
        {
            Assert.Equal(58, ModManagerLayoutRules.MaxProfileScroll(5, 100));
            Assert.Equal(0, ModManagerLayoutRules.MaxProfileScroll(2, 100));
            Assert.Equal(0, ModManagerLayoutRules.MaxProfileScroll(0, 100));
            Assert.Equal(158, ModManagerLayoutRules.MaxProfileScroll(5, double.NaN));
        }

        [Fact]
        public void ScrollToShow_Cases()
        {
            // item 4: 128..158 in a 100 view -> scroll to 58
            Assert.Equal(58, ModManagerLayoutRules.ScrollToShow(4, 5, 100, 0));
            // item 0 from the bottom -> 0
            Assert.Equal(0, ModManagerLayoutRules.ScrollToShow(0, 5, 100, 58));
            // already visible -> unchanged
            Assert.Equal(0, ModManagerLayoutRules.ScrollToShow(2, 5, 100, 0));
            Assert.Equal(40, ModManagerLayoutRules.ScrollToShow(2, 5, 100, 40));
            // item 1 (32..62) above a scroll of 50 -> 32
            Assert.Equal(32, ModManagerLayoutRules.ScrollToShow(1, 5, 100, 50));
        }

        [Fact]
        public void ScrollToShow_OutOfRangeIndex_KeepsClampedOffset()
        {
            Assert.Equal(58, ModManagerLayoutRules.ScrollToShow(-1, 5, 100, 999));
            Assert.Equal(20, ModManagerLayoutRules.ScrollToShow(5, 5, 100, 20));
            Assert.Equal(0, ModManagerLayoutRules.ScrollToShow(7, 5, 100, double.NaN));
        }

        // ---------------------------------------------------------------- Toolbar

        private static void AssertNoOverlap(ModToolbarLayout t)
        {
            const double eps = 1e-9;
            Assert.True(t.Filter.Right + 8 <= t.Sort.X + eps, "filter/sort");
            Assert.True(t.Sort.Right + 8 <= t.Count.X + eps, "sort/count");
            Assert.True(t.Count.Right + 8 <= t.Bulk.X + eps, "count/bulk");
        }

        [Fact]
        public void Toolbar_Wide_PreferredWidths()
        {
            ModToolbarLayout t = ModManagerLayoutRules.Toolbar(new ModRect(196, 36, 604, 28), 100);

            AssertRect(775, 37.5, 25, 25, t.Bulk);
            AssertRect(196, 36, 240, 28, t.Filter);
            AssertRect(444, 36, 100, 28, t.Sort);
            AssertRect(627, 36, 140, 28, t.Count);
            AssertNoOverlap(t);
        }

        [Fact]
        public void Toolbar_Medium_FilterMinCountShrinks()
        {
            // shared = 400 - 25 - 100 - 24 = 251; 251 - 133.3 < 120 -> filter 120, count 131
            ModToolbarLayout t = ModManagerLayoutRules.Toolbar(new ModRect(0, 0, 400, 28), 100);

            Assert.Equal(120, t.Filter.Width);
            Assert.Equal(131, t.Count.Width);
            Assert.Equal(t.Sort.Right + 8, t.Count.X);
            AssertNoOverlap(t);
        }

        [Fact]
        public void Toolbar_Narrow_CountZeroFilterTakesRest()
        {
            // shared = 250 - 25 - 100 - 24 = 101 < 120
            ModToolbarLayout t = ModManagerLayoutRules.Toolbar(new ModRect(0, 0, 250, 28), 100);

            Assert.Equal(0, t.Count.Width);
            Assert.Equal(101, t.Filter.Width);
            Assert.Equal(100, t.Sort.Width);
            AssertNoOverlap(t);
        }

        [Fact]
        public void Toolbar_NeverOverlaps_AcrossWidths()
        {
            // from the narrowest that holds bulk + sort + gaps (149) upwards
            for (double w = 149; w <= 1400; w += 0.5)
            {
                ModToolbarLayout t = ModManagerLayoutRules.Toolbar(new ModRect(50, 0, w, 28), 100);
                AssertNoOverlap(t);
                Assert.True(t.Filter.Width <= 240);
                Assert.True(t.Count.Width <= 140);
                Assert.Equal(50 + w, t.Bulk.Right);
            }
        }

        // ---------------------------------------------------------------- packing

        [Fact]
        public void PackRight_FirstIsRightmost_InInputOrder()
        {
            IReadOnlyList<ModRect> r = ModManagerLayoutRules.PackRight(new ModRect(0, 0, 300, 28), new[] { 50.0, 80.0 }, 6, 20);

            Assert.Equal(2, r.Count);
            AssertRect(250, 4, 50, 20, r[0]);
            AssertRect(164, 4, 80, 20, r[1]);
        }

        [Fact]
        public void PackLeft_FirstIsLeftmost_InInputOrder()
        {
            IReadOnlyList<ModRect> r = ModManagerLayoutRules.PackLeft(new ModRect(10, 0, 300, 28), new[] { 50.0, 80.0 }, 6, 20);

            Assert.Equal(2, r.Count);
            AssertRect(10, 4, 50, 20, r[0]);
            AssertRect(66, 4, 80, 20, r[1]);
        }

        [Fact]
        public void Pack_NullWidths_Empty()
        {
            Assert.Empty(ModManagerLayoutRules.PackRight(new ModRect(0, 0, 100, 28), null, 6, 20));
            Assert.Empty(ModManagerLayoutRules.PackLeft(new ModRect(0, 0, 100, 28), null, 6, 20));
        }

        [Fact]
        public void ChipsThatFit_WholeChipsOnly()
        {
            double[] widths = { 50, 60, 70 };
            Assert.Equal(2, ModManagerLayoutRules.ChipsThatFit(widths, 118)); // 50 + 8 + 60 exactly
            Assert.Equal(1, ModManagerLayoutRules.ChipsThatFit(widths, 117));
            Assert.Equal(3, ModManagerLayoutRules.ChipsThatFit(widths, 500));
            Assert.Equal(0, ModManagerLayoutRules.ChipsThatFit(new[] { 200.0 }, 100));
            Assert.Equal(0, ModManagerLayoutRules.ChipsThatFit(new double[0], 100));
            Assert.Equal(0, ModManagerLayoutRules.ChipsThatFit(null, 100));
        }

        [Fact]
        public void Widths_PadAndRoundUp()
        {
            Assert.Equal(64, ModManagerLayoutRules.ButtonWidth(40));
            Assert.Equal(65, ModManagerLayoutRules.ButtonWidth(40.2));
            Assert.Equal(24, ModManagerLayoutRules.ButtonWidth(-5));
            Assert.Equal(51, ModManagerLayoutRules.ChipWidth(30.5));
            Assert.Equal(20, ModManagerLayoutRules.ChipWidth(double.NaN));
            Assert.Equal(33, ModManagerLayoutRules.BadgeWidth(20.2));
            Assert.Equal(12, ModManagerLayoutRules.BadgeWidth(0));
        }

        // ---------------------------------------------------------------- compact row

        [Fact]
        public void RowParts_Outer600_Height52_Pad7()
        {
            Assert.Equal(546, ModManagerLayoutRules.ClickSplit(600, 7));

            ModRowParts p = ModManagerLayoutRules.RowParts(600, 52, 7);

            AssertRect(546, 0, 40, 52, p.Switch);
            AssertRect(472, 15, 64, 22, p.Version);
            AssertRect(434, 12, 28, 28, p.Menu);
            AssertRect(6, 6, 40, 40, p.Icon);
            AssertRect(56, 0, 368, 52, p.Text);
            Assert.Equal(17, p.TitleCentreY);
            Assert.Equal(35, p.SubCentreY);
        }

        // ---------------------------------------------------------------- row icon buttons

        [Fact]
        public void RowIconButton_Index0_ImmediatelyLeftOfMenu_SameSizeAndY()
        {
            ModRowParts p = ModManagerLayoutRules.RowParts(600, 52, 7); // Menu (434, 12, 28 x 28)

            ModRect b = ModManagerLayoutRules.RowIconButton(p, 0);

            AssertRect(400, 12, 28, 28, b);
            Assert.Equal(ModManagerLayoutRules.RowIconButtonGap, p.Menu.X - b.Right);
            Assert.Equal(p.Menu.Width, b.Width);
            Assert.Equal(p.Menu.Height, b.Height);
            Assert.Equal(p.Menu.Y, b.Y);
        }

        [Fact]
        public void RowIconButton_Index1_OneSquarePlusGapFurtherLeft()
        {
            ModRowParts p = ModManagerLayoutRules.RowParts(600, 52, 7);

            ModRect b0 = ModManagerLayoutRules.RowIconButton(p, 0);
            ModRect b1 = ModManagerLayoutRules.RowIconButton(p, 1);

            AssertRect(366, 12, 28, 28, b1);
            Assert.Equal(ModManagerLayoutRules.RowMenuSize + ModManagerLayoutRules.RowIconButtonGap, b0.X - b1.X);
            Assert.Equal(ModManagerLayoutRules.RowIconButtonGap, b0.X - b1.Right);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(-5)]
        [InlineData(int.MinValue)]
        public void RowIconButton_NegativeIndex_TreatedAsZero(int index)
        {
            ModRowParts p = ModManagerLayoutRules.RowParts(600, 52, 7);

            Assert.Equal(ModManagerLayoutRules.RowIconButton(p, 0), ModManagerLayoutRules.RowIconButton(p, index));
        }

        [Fact]
        public void RowIconButton_NullParts_DefaultRect()
        {
            Assert.Equal(default(ModRect), ModManagerLayoutRules.RowIconButton(null, 0));
            Assert.Equal(default(ModRect), ModManagerLayoutRules.RowIconButton(null, 3));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(int.MinValue)]
        public void WithIconButtons_NoneOrNegative_ReturnsInputUnchanged(int count)
        {
            ModRowParts p = ModManagerLayoutRules.RowParts(600, 52, 7);

            Assert.Same(p, ModManagerLayoutRules.WithIconButtons(p, count));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void WithIconButtons_NullParts_ReturnsNull(int count)
        {
            Assert.Null(ModManagerLayoutRules.WithIconButtons(null, count));
        }

        [Theory]
        [InlineData(1, 334)] // leftmost icon at 400: 400 - 10 - 56
        [InlineData(2, 300)] // leftmost icon at 366: 366 - 10 - 56
        public void WithIconButtons_TextColumnEndsColumnGapLeftOfLeftmostIcon(int count, double expectedWidth)
        {
            ModRowParts p = ModManagerLayoutRules.RowParts(600, 52, 7);

            ModRowParts q = ModManagerLayoutRules.WithIconButtons(p, count);

            ModRect leftmost = ModManagerLayoutRules.RowIconButton(p, count - 1);
            AssertRect(p.Text.X, p.Text.Y, expectedWidth, p.Text.Height, q.Text);
            Assert.Equal(ModManagerLayoutRules.RowColumnGap, leftmost.X - q.Text.Right);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void WithIconButtons_CopiesEveryOtherFieldUnchanged(int count)
        {
            ModRowParts p = ModManagerLayoutRules.RowParts(600, 52, 7);

            ModRowParts q = ModManagerLayoutRules.WithIconButtons(p, count);

            Assert.NotSame(p, q);
            Assert.Equal(p.Icon, q.Icon);
            Assert.Equal(p.Menu, q.Menu);
            Assert.Equal(p.Version, q.Version);
            Assert.Equal(p.Switch, q.Switch);
            Assert.Equal(p.TitleCentreY, q.TitleCentreY);
            Assert.Equal(p.SubCentreY, q.SubCentreY);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void WithIconButtons_VeryNarrowRow_TextWidthNeverNegative(int count)
        {
            // Outer 230, pad 0: Menu.X = 78, so the bare text column is 12 wide and an icon button pushes it below 0.
            ModRowParts p = ModManagerLayoutRules.RowParts(230, 52, 0);
            Assert.Equal(12, p.Text.Width);

            ModRowParts q = ModManagerLayoutRules.WithIconButtons(p, count);

            Assert.Equal(0, q.Text.Width);
            Assert.Equal(p.Text.X, q.Text.X);
        }

        [Fact]
        public void CellFixedHeight_Cases()
        {
            Assert.Equal(44, ModManagerLayoutRules.CellFixedHeight(4));
            Assert.Equal(52, ModManagerLayoutRules.CellFixedHeight(0));
            Assert.Equal(1, ModManagerLayoutRules.CellFixedHeight(30));
        }

        [Fact]
        public void VersionTrigger_RightAligned_ClampedToColumn()
        {
            ModRect column = new ModRect(472, 15, 64, 22);

            AssertRect(480, 15, 56, 22, ModManagerLayoutRules.VersionTrigger(column, 30, true));  // 30 + 12 + 14
            AssertRect(494, 15, 42, 22, ModManagerLayoutRules.VersionTrigger(column, 30, false)); // 30 + 12
            AssertRect(472, 15, 64, 22, ModManagerLayoutRules.VersionTrigger(column, 200, true)); // clamped
        }

        [Fact]
        public void VersionTextRoom_Cases()
        {
            Assert.Equal(38, ModManagerLayoutRules.VersionTextRoom(true));
            Assert.Equal(52, ModManagerLayoutRules.VersionTextRoom(false));
        }

        [Fact]
        public void BadgesThatFit_PrefixOnly()
        {
            double[] badges = { 40, 50 };
            Assert.Equal(1, ModManagerLayoutRules.BadgesThatFit(100, badges, 200)); // 146 fits, 202 does not
            Assert.Equal(2, ModManagerLayoutRules.BadgesThatFit(100, badges, 202));
            Assert.Equal(0, ModManagerLayoutRules.BadgesThatFit(250, badges, 200));
            Assert.Equal(0, ModManagerLayoutRules.BadgesThatFit(100, null, 200));
        }

        [Fact]
        public void TitleRoom_GivesWayDownToAThird()
        {
            Assert.Equal(300, ModManagerLayoutRules.TitleRoom(300, 0));
            Assert.Equal(250, ModManagerLayoutRules.TitleRoom(300, 50));
            Assert.Equal(100, ModManagerLayoutRules.TitleRoom(300, 250));
        }

        // ---------------------------------------------------------------- texts

        [Theory]
        [InlineData("1.2.3", "v1.2.3")]
        [InlineData("  1.0 ", "v1.0")]
        [InlineData("v1.0", "v1.0")]
        [InlineData("beta", "beta")]
        [InlineData("", "")]
        [InlineData(null, "")]
        public void VersionLabel_VOnlyBeforeLeadingDigit(string version, string expected)
        {
            Assert.Equal(expected, ModManagerLayoutRules.VersionLabel(version));
        }

        [Fact]
        public void FirstLine_SkipsBlanks_HandlesNewlines()
        {
            Assert.Equal("Hello", ModManagerLayoutRules.FirstLine("\r\n   \r\n  Hello \r\nWorld"));
            Assert.Equal("a", ModManagerLayoutRules.FirstLine("a\rb"));
            Assert.Equal("", ModManagerLayoutRules.FirstLine("   \n \n"));
            Assert.Equal("", ModManagerLayoutRules.FirstLine(null));
        }

        [Fact]
        public void SecondLine_AuthorsAndDescription()
        {
            Assert.Equal("A, B - First", ModManagerLayoutRules.SecondLine(new[] { "A", " B ", "", null, "  " }, "\n\n  First\nSecond"));
            Assert.Equal("A", ModManagerLayoutRules.SecondLine(new[] { "A" }, "   "));
            Assert.Equal("First", ModManagerLayoutRules.SecondLine(null, "First"));
            Assert.Equal("First", ModManagerLayoutRules.SecondLine(new[] { " " }, "First"));
            Assert.Equal("", ModManagerLayoutRules.SecondLine(null, null));
        }

        [Fact]
        public void MenuOrder_Order()
        {
            Assert.Equal(0, ModManagerLayoutRules.MenuOrder(ModCardActionKind.Update));
            Assert.Equal(1, ModManagerLayoutRules.MenuOrder(ModCardActionKind.FixDependencies));
            Assert.Equal(2, ModManagerLayoutRules.MenuOrder(ModCardActionKind.Settings));
            Assert.Equal(3, ModManagerLayoutRules.MenuOrder(ModCardActionKind.OpenPage));
            Assert.Equal(4, ModManagerLayoutRules.MenuOrder(ModCardActionKind.AddShortcut));
            Assert.Equal(5, ModManagerLayoutRules.MenuOrder(ModCardActionKind.Other));
            Assert.Equal(6, ModManagerLayoutRules.MenuOrder(ModCardActionKind.PurgeVersions));
        }

        [Fact]
        public void MenuOrder_CopySteamOptions_BetweenAddShortcutAndPurge()
        {
            int steam = ModManagerLayoutRules.MenuOrder(ModCardActionKind.CopySteamOptions);
            Assert.True(steam > ModManagerLayoutRules.MenuOrder(ModCardActionKind.AddShortcut));
            Assert.True(steam < ModManagerLayoutRules.MenuOrder(ModCardActionKind.PurgeVersions));
        }

        /// <summary>BetterMods' own card adds the Steam button before Add Shortcut (it keeps its place longer on a narrow card); the menu shows it after.</summary>
        [Fact]
        public void MenuEntries_OwnCard_SteamAfterAddShortcut()
        {
            // In the order ModCardContent adds them.
            ModCardActionKind[] kinds =
            {
                ModCardActionKind.CopySteamOptions, ModCardActionKind.AddShortcut, ModCardActionKind.Settings,
                ModCardActionKind.OpenPage, ModCardActionKind.PurgeVersions
            };
            bool[] framed = { true, true, true, true, true };

            Assert.Equal(
                new[]
                {
                    ModCardActionKind.Settings, ModCardActionKind.OpenPage, ModCardActionKind.AddShortcut,
                    ModCardActionKind.CopySteamOptions, ModCardActionKind.PurgeVersions
                },
                ModManagerLayoutRules.MenuEntries(kinds, framed).Select(i => kinds[i]).ToArray());
        }

        [Fact]
        public void MenuEntries_StableOrder_ExcludesUnframed()
        {
            ModCardActionKind[] kinds =
            {
                ModCardActionKind.Other, ModCardActionKind.Update, ModCardActionKind.Settings,
                ModCardActionKind.Other, ModCardActionKind.FixDependencies, ModCardActionKind.OpenPage
            };
            bool[] framed = { true, true, false, true, true, true };

            Assert.Equal(new[] { 1, 4, 5, 0, 3 }, ModManagerLayoutRules.MenuEntries(kinds, framed).ToArray());
        }

        /// <summary>
        /// The "..." menu picks a button by the index of the entry shown, so every shown entry must name the
        /// one source button of its own kind - with the menu-only Purge unused versions among them, wherever
        /// the card added it, and an unframed label (a badge) left out without shifting the rest.
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(7)]
        public void MenuEntries_EveryKindDispatchesToItsOwnButton(int purgeAt)
        {
            List<ModCardActionKind> kinds = new List<ModCardActionKind>
            {
                ModCardActionKind.Other, ModCardActionKind.AddShortcut, ModCardActionKind.OpenPage, ModCardActionKind.Other,
                ModCardActionKind.Settings, ModCardActionKind.FixDependencies, ModCardActionKind.Update
            };
            List<bool> framed = new List<bool> { false, true, true, true, true, true, true };
            kinds.Insert(purgeAt, ModCardActionKind.PurgeVersions);
            framed.Insert(purgeAt, true);

            IReadOnlyList<int> menu = ModManagerLayoutRules.MenuEntries(kinds, framed);

            Assert.Equal(
                new[]
                {
                    ModCardActionKind.Update, ModCardActionKind.FixDependencies, ModCardActionKind.Settings, ModCardActionKind.OpenPage,
                    ModCardActionKind.AddShortcut, ModCardActionKind.Other, ModCardActionKind.PurgeVersions
                },
                menu.Select(i => kinds[i]).ToArray());

            // Each framed button exactly once, the unframed label never.
            Assert.Equal(menu.Count, menu.Distinct().Count());
            Assert.Equal(Enumerable.Range(0, kinds.Count).Where(i => framed[i]), menu.OrderBy(i => i));
            Assert.Equal(purgeAt, menu[menu.Count - 1]);
        }

        [Fact]
        public void MenuEntries_MismatchedOrNull()
        {
            ModCardActionKind[] kinds = { ModCardActionKind.Other, ModCardActionKind.Update, ModCardActionKind.Settings };
            Assert.Equal(new[] { 1, 0 }, ModManagerLayoutRules.MenuEntries(kinds, new[] { true, true }).ToArray());
            Assert.Empty(ModManagerLayoutRules.MenuEntries(null, new[] { true }));
            Assert.Empty(ModManagerLayoutRules.MenuEntries(kinds, null));
        }

        [Fact]
        public void StatusText_Variants()
        {
            Assert.Equal("6 of 11 mods on", ModManagerLayoutRules.StatusText(6, 11, 0, null));
            Assert.Equal("6 of 11 mods on · 1 update available", ModManagerLayoutRules.StatusText(6, 11, 1, ""));
            Assert.Equal("6 of 11 mods on · 3 updates available", ModManagerLayoutRules.StatusText(6, 11, 3, "   "));
            Assert.Equal("6 of 11 mods on · 1 update available · Profile 1 applied",
                ModManagerLayoutRules.StatusText(6, 11, 1, " Profile 1 "));
            Assert.Equal("0 of 0 mods on", ModManagerLayoutRules.StatusText(-1, -5, -2, null));
        }

        [Fact]
        public void ViewingHint_Variants()
        {
            Assert.Equal(ModManagerLayoutRules.ViewingAppliedHint, ModManagerLayoutRules.ViewingHint(true, "Pack"));
            Assert.Equal("Viewing Pack: changes apply on Apply Profile.", ModManagerLayoutRules.ViewingHint(false, " Pack "));
            Assert.Equal("Viewing this profile: changes apply on Apply Profile.", ModManagerLayoutRules.ViewingHint(false, "  "));
            Assert.Equal("Viewing this profile: changes apply on Apply Profile.", ModManagerLayoutRules.ViewingHint(false, null));
        }
    }
}
