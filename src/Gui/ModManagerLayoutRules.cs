using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Localization;

namespace BetterMods.Gui
{
    /// <summary>An axis-aligned rectangle in unscaled GUI units. Width and height are never negative.</summary>
    public readonly struct ModRect : IEquatable<ModRect>
    {
        public ModRect(double x, double y, double width, double height)
        {
            X = Finite(x);
            Y = Finite(y);
            Width = Math.Max(0.0, Finite(width));
            Height = Math.Max(0.0, Finite(height));
        }

        public double X { get; }
        public double Y { get; }
        public double Width { get; }
        public double Height { get; }
        public double Right => X + Width;
        public double Bottom => Y + Height;
        public double CentreX => X + Width / 2.0;
        public double CentreY => Y + Height / 2.0;

        /// <summary>True when (<paramref name="x"/>, <paramref name="y"/>) is inside, edges included on the top/left only.</summary>
        public bool Contains(double x, double y) => Width > 0.0 && Height > 0.0 && x >= X && x < Right && y >= Y && y < Bottom;

        public bool Equals(ModRect other) => X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;

        public override bool Equals(object obj) => obj is ModRect other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(X, Y, Width, Height);

        public override string ToString() => "(" + X + ", " + Y + ", " + Width + " x " + Height + ")";

        private static double Finite(double v) => double.IsFinite(v) ? v : 0.0;
    }

    /// <summary>The regions of the native mod manager layout, in content-box coordinates (unscaled).</summary>
    public sealed class ModManagerFrame
    {
        public ModRect Header { get; init; }
        public ModRect Sidebar { get; init; }
        public ModRect Divider { get; init; }
        public ModRect Toolbar { get; init; }
        public ModRect Chips { get; init; }
        public ModRect Notices { get; init; }
        public ModRect List { get; init; }
        public ModRect Scrollbar { get; init; }
        public ModRect StatusBar { get; init; }
    }

    /// <summary>The sidebar's parts, in content-box coordinates (unscaled).</summary>
    public sealed class ModSidebarLayout
    {
        public ModRect GroupLabel { get; init; }
        public ModRect Profiles { get; init; }
        public ModRect NewProfile { get; init; }
        public ModRect Hint { get; init; }
        public ModRect Apply { get; init; }
        public ModRect Export { get; init; }
        public ModRect Import { get; init; }
    }

    /// <summary>The toolbar's parts, in content-box coordinates (unscaled).</summary>
    public sealed class ModToolbarLayout
    {
        public ModRect Filter { get; init; }
        public ModRect Sort { get; init; }
        public ModRect Count { get; init; }
        public ModRect Bulk { get; init; }
    }

    /// <summary>
    /// One compact mod row's parts, cell-local and measured from the cell's OUTER top left (unscaled), plus the centre lines of its
    /// two text lines.
    /// </summary>
    public sealed class ModRowParts
    {
        public ModRect Icon { get; init; }
        public ModRect Text { get; init; }
        public ModRect Menu { get; init; }
        public ModRect Version { get; init; }
        public ModRect Switch { get; init; }
        public double TitleCentreY { get; init; }
        public double SubCentreY { get; init; }
    }

    /// <summary>What a mod card button does - decides where it goes in a compact row's overflow menu.</summary>
    public enum ModCardActionKind
    {
        Other,
        Update,
        FixDependencies,
        Settings,
        OpenPage,
        AddShortcut,

        /// <summary>"Purge unused versions" (menu only): last, after everything else.</summary>
        PurgeVersions,

        /// <summary>"Copy Steam launch options" (BetterMods' own card): one of "the rest", so right after <see cref="AddShortcut"/>.</summary>
        CopySteamOptions
    }

    /// <summary>
    /// Geometry and texts of BetterMods' native mod manager layout of the main-menu Mods screen (and of the in-game profiles dialog,
    /// which mirrors it): a header row (heading, update status, the header buttons), a profile sidebar on the left (profiles as a
    /// vertical list, New profile, the viewed-profile hint, Apply Profile, Export, Import), the main area (toolbar, filter chips,
    /// notices, the mod list and its scrollbar) and a status bar along the bottom; plus the compact 52-unit mod row.
    /// <para>
    /// Pure: no game types, so every number here can be unit tested. All lengths are unscaled; rects are in the coordinates of the
    /// dialog's content box (origin at the content's top left). NaN and infinities count as 0.
    /// </para>
    /// </summary>
    public static class ModManagerLayoutRules
    {
        // ---------------------------------------------------------------- frame constants

        /// <summary>Header row height (heading, update status, header buttons).</summary>
        public const double HeaderHeight = 28.0;

        /// <summary>Gap between the blocks (header, body, status bar; toolbar, chips, notices, list).</summary>
        public const double Gap = 8.0;

        public const double SidebarWidth = 184.0;

        /// <summary>Gap between the sidebar and the main area; the divider sits in its middle.</summary>
        public const double SidebarGap = 12.0;

        /// <summary>Height of the small controls (buttons, filter, toolbar).</summary>
        public const double ControlHeight = 28.0;

        public const double ChipRowHeight = 26.0;

        /// <summary>Gap between two chips.</summary>
        public const double ChipGap = 8.0;

        /// <summary>Horizontal padding inside a chip (label to edge).</summary>
        public const double ChipPadX = 10.0;

        public const double StatusBarHeight = 30.0;

        /// <summary>Height of the status bar's buttons.</summary>
        public const double StatusButtonHeight = 26.0;

        /// <summary>Gap between the status bar's buttons.</summary>
        public const double StatusButtonGap = 3.0;

        /// <summary>Preferred filter width; see <see cref="Toolbar"/>.</summary>
        public const double FilterWidth = 240.0;

        /// <summary>Narrowest filter the toolbar keeps while the count label can still give way.</summary>
        public const double MinFilterWidth = 120.0;

        /// <summary>Gap between the list and its scrollbar (vanilla <c>ElementStdBounds.VerticalScrollbar</c>).</summary>
        public const double ScrollbarGap = 3.0;

        /// <summary>One profile in the sidebar list.</summary>
        public const double ProfileItemHeight = 30.0;

        public const double ProfileItemGap = 2.0;

        /// <summary>The sidebar's group label ("Profiles").</summary>
        public const double GroupLabelHeight = 18.0;

        /// <summary>Gap between the sidebar's rows.</summary>
        public const double SidebarRowGap = 6.0;

        /// <summary>Gap between two buttons of a packed row (header).</summary>
        public const double ButtonGap = 6.0;

        /// <summary>Horizontal padding of a text button (label to frame).</summary>
        public const double ButtonPadX = 12.0;

        /// <summary>Preferred width of the toolbar's count label.</summary>
        public const double CountWidth = 140.0;

        /// <summary>The bulk on/off checkbox (<c>GuiElementBulkToggle.UnscaledSize</c>).</summary>
        public const double BulkToggleSize = 25.0;

        /// <summary>The list must keep at least this height, or the screen keeps the classic layout.</summary>
        public const double MinListHeight = 120.0;

        /// <summary>The main area (toolbar, chips, list) must keep at least this width.</summary>
        public const double MinMainWidth = 380.0;

        /// <summary>Narrowest content box the layout is used for (576).</summary>
        public const double MinContentWidth = SidebarWidth + SidebarGap + MinMainWidth;

        /// <summary>The hint height <see cref="Fits"/> reserves (two detail lines).</summary>
        public const double FitHintHeight = 32.0;

        /// <summary>Gap between two stacked notices in the notices band.</summary>
        public const double NoticeGap = 4.0;

        // ---------------------------------------------------------------- row constants

        /// <summary>Outer height of a compact row.</summary>
        public const double RowHeight = 52.0;

        /// <summary>Vertical gap between two compact rows (the cell list's spacing).</summary>
        public const double RowGap = 4.0;

        public const double RowIconSize = 40.0;

        /// <summary>Left padding before the icon, from the cell's outer edge.</summary>
        public const double RowPadLeft = 6.0;

        /// <summary>Gap between the row's columns.</summary>
        public const double RowColumnGap = 10.0;

        /// <summary>The overflow ("...") button, square.</summary>
        public const double RowMenuSize = 28.0;

        /// <summary>The version column (picker trigger or label, right-aligned in it).</summary>
        public const double RowVersionWidth = 64.0;

        /// <summary>Height of the version trigger.</summary>
        public const double RowVersionHeight = 22.0;

        /// <summary>Horizontal padding inside the version trigger.</summary>
        public const double RowVersionPadX = 6.0;

        /// <summary>The chevron column of a picker trigger.</summary>
        public const double RowVersionChevronColumn = 14.0;

        /// <summary>The switch column: vanilla's on/off click zone (<c>GuiElementMainMenuCell.unscaledRightBoxWidth</c>).</summary>
        public const double RowSwitchColumn = 40.0;

        /// <summary>Distance of the two text lines' centres from the row's middle.</summary>
        public const double RowLineOffset = 9.0;

        /// <summary>Badge height, horizontal padding and the gap before each badge.</summary>
        public const double BadgeHeight = 16.0;

        public const double BadgePadX = 6.0;
        public const double BadgeGap = 6.0;

        // ---------------------------------------------------------------- texts

        public static string FindNewModsLabel => Tr.T("Find New Mods"); // tr: button, opens the online mod browser; max 24
        public static string ProfilesLabel => Tr.T("Profiles"); // tr: heading over the list of mod profiles; max 22
        public static string NewProfileLabel => Tr.T("+ New profile"); // tr: button in a narrow column; max 20
        public static string ExportProfileLabel => Tr.T("Export profile"); // tr: button in a narrow column; max 20
        public static string ImportProfileLabel => Tr.T("Import profile"); // tr: button in a narrow column, also a dialog title; max 20
        public static string ViewingAppliedHint => Tr.T("Viewing the applied profile: changes apply at once.");
        public const string Separator = " · ";

        // ---------------------------------------------------------------- frame

        /// <summary>
        /// The layout's regions for a content box <paramref name="contentWidth"/> x <paramref name="contentHeight"/>, with
        /// <paramref name="noticesHeight"/> of notices between the chips and the list (0 = none) and a list scrollbar
        /// <paramref name="scrollbarWidth"/> wide (its padding included).
        /// </summary>
        public static ModManagerFrame Compute(double contentWidth, double contentHeight, double noticesHeight, double scrollbarWidth)
        {
            double w = NonNegative(contentWidth);
            double h = NonNegative(contentHeight);
            double notices = NonNegative(noticesHeight);
            double sb = NonNegative(scrollbarWidth);

            ModRect header = new ModRect(0.0, 0.0, w, HeaderHeight);
            double bodyTop = header.Bottom + Gap;
            ModRect statusBar = new ModRect(0.0, Math.Max(bodyTop, h - StatusBarHeight), w, StatusBarHeight);
            double bodyBottom = Math.Max(bodyTop, statusBar.Y - Gap);
            ModRect sidebar = new ModRect(0.0, bodyTop, SidebarWidth, bodyBottom - bodyTop);

            double mainX = SidebarWidth + SidebarGap;
            double mainW = Math.Max(0.0, w - mainX);
            ModRect toolbar = new ModRect(mainX, bodyTop, mainW, ControlHeight);
            ModRect chips = new ModRect(mainX, toolbar.Bottom + Gap, mainW, ChipRowHeight);
            ModRect noticeRect = new ModRect(mainX, chips.Bottom + Gap, mainW, notices);
            double listTop = notices > 0.0 ? noticeRect.Bottom + Gap : chips.Bottom + Gap;
            double listH = Math.Max(0.0, bodyBottom - listTop);
            double listW = Math.Max(0.0, mainW - sb - ScrollbarGap);
            ModRect list = new ModRect(mainX, listTop, listW, listH);

            return new ModManagerFrame
            {
                Header = header,
                Sidebar = sidebar,
                Divider = new ModRect(SidebarWidth + SidebarGap / 2.0, bodyTop, 1.0, bodyBottom - bodyTop),
                Toolbar = toolbar,
                Chips = chips,
                Notices = noticeRect,
                List = list,
                Scrollbar = new ModRect(list.Right + ScrollbarGap, listTop, sb, listH),
                StatusBar = statusBar
            };
        }

        /// <summary>
        /// True when the layout is used for this content box: at least <see cref="MinContentWidth"/> wide, the list keeps
        /// <see cref="MinListHeight"/>, and the sidebar still shows at least one profile item next to its buttons and a two-line hint.
        /// Otherwise the surface keeps its classic layout.
        /// </summary>
        public static bool Fits(double contentWidth, double contentHeight, double noticesHeight)
        {
            if (!double.IsFinite(contentWidth) || !double.IsFinite(contentHeight) || contentWidth < MinContentWidth) return false;

            ModManagerFrame f = Compute(contentWidth, contentHeight, noticesHeight, 0.0);
            ModSidebarLayout side = Sidebar(f.Sidebar, 2, FitHintHeight);
            return f.List.Height >= MinListHeight && side.Profiles.Height >= ProfileItemHeight;
        }

        // ---------------------------------------------------------------- sidebar

        /// <summary>
        /// The sidebar's parts for <paramref name="profileCount"/> profiles and a hint <paramref name="hintHeight"/> tall: the group label
        /// at the top, the profile list under it (as tall as its items, at most down to New profile), New profile right under the list,
        /// and the hint, Apply Profile, Export and Import stacked from the bottom up.
        /// </summary>
        public static ModSidebarLayout Sidebar(ModRect sidebar, int profileCount, double hintHeight)
        {
            return Sidebar(sidebar, profileCount, hintHeight, 3);
        }

        /// <summary>
        /// <see cref="Sidebar(ModRect, int, double)"/> with <paramref name="bottomButtons"/> buttons stacked at the bottom (1 to 3,
        /// clamped): 3 is Apply, Export, Import; 2 drops Import (the in-game dialog, which cannot import) - Export is then the lowest
        /// and <see cref="ModSidebarLayout.Import"/> is a zero-height rect at the sidebar's bottom; 1 keeps only Apply.
        /// </summary>
        public static ModSidebarLayout Sidebar(ModRect sidebar, int profileCount, double hintHeight, int bottomButtons)
        {
            double x = sidebar.X;
            double w = sidebar.Width;
            double hint = NonNegative(hintHeight);
            int n = Math.Clamp(bottomButtons, 1, 3);

            double bottom = sidebar.Bottom;
            ModRect import = n >= 3 ? new ModRect(x, bottom - ControlHeight, w, ControlHeight) : new ModRect(x, bottom, w, 0.0);
            double exportBottom = n >= 3 ? import.Y - SidebarRowGap : bottom;
            ModRect export = n >= 2 ? new ModRect(x, exportBottom - ControlHeight, w, ControlHeight) : new ModRect(x, bottom, w, 0.0);
            double applyBottom = n >= 2 ? export.Y - SidebarRowGap : bottom;
            ModRect apply = new ModRect(x, applyBottom - ControlHeight, w, ControlHeight);
            ModRect hintRect = new ModRect(x, apply.Y - (hint > 0.0 ? SidebarRowGap + hint : 0.0), w, hint);

            ModRect label = new ModRect(x, sidebar.Y, w, GroupLabelHeight);
            double listTop = label.Bottom + SidebarRowGap;
            double listMax = Math.Max(0.0, hintRect.Y - SidebarRowGap - ControlHeight - SidebarRowGap - listTop);
            double listH = Math.Min(ProfileListHeight(profileCount), listMax);
            ModRect profiles = new ModRect(x, listTop, w, listH);

            return new ModSidebarLayout
            {
                GroupLabel = label,
                Profiles = profiles,
                NewProfile = new ModRect(x, profiles.Bottom + SidebarRowGap, w, ControlHeight),
                Hint = hintRect,
                Apply = apply,
                Export = export,
                Import = import
            };
        }

        /// <summary>Height of <paramref name="count"/> profile items with their gaps (no trailing gap).</summary>
        public static double ProfileListHeight(int count)
        {
            return count <= 0 ? 0.0 : count * ProfileItemHeight + (count - 1) * ProfileItemGap;
        }

        /// <summary>The <paramref name="index"/>th profile item, list-local, scrolled up by <paramref name="scroll"/>.</summary>
        public static ModRect ProfileItem(int index, double width, double scroll)
        {
            return new ModRect(0.0, index * (ProfileItemHeight + ProfileItemGap) - Finite(scroll), width, ProfileItemHeight);
        }

        /// <summary>The profile under list-local <paramref name="y"/> (scrolled by <paramref name="scroll"/>), or -1 (gaps and past the end).</summary>
        public static int ProfileIndexAt(double y, double scroll, int count)
        {
            if (!double.IsFinite(y) || count <= 0) return -1;

            double at = y + NonNegative(scroll);
            if (at < 0.0) return -1;

            double pitch = ProfileItemHeight + ProfileItemGap;
            int index = (int)Math.Floor(at / pitch);
            if (index >= count || at - index * pitch >= ProfileItemHeight) return -1;

            return index;
        }

        /// <summary>Largest scroll offset of a profile list <paramref name="viewHeight"/> tall over <paramref name="count"/> items.</summary>
        public static double MaxProfileScroll(int count, double viewHeight)
        {
            return Math.Max(0.0, ProfileListHeight(count) - NonNegative(viewHeight));
        }

        /// <summary>
        /// The smallest scroll offset change that brings item <paramref name="index"/> fully into a view <paramref name="viewHeight"/>
        /// tall, starting from <paramref name="scroll"/>; clamped to the list. An index outside the list keeps the (clamped) offset.
        /// </summary>
        public static double ScrollToShow(int index, int count, double viewHeight, double scroll)
        {
            double max = MaxProfileScroll(count, viewHeight);
            double s = Math.Clamp(Finite(scroll), 0.0, max);
            if (index < 0 || index >= count) return s;

            double top = index * (ProfileItemHeight + ProfileItemGap);
            double bottom = top + ProfileItemHeight;
            double view = NonNegative(viewHeight);

            if (top < s) s = top;
            else if (bottom > s + view) s = bottom - view;

            return Math.Clamp(s, 0.0, max);
        }

        // ---------------------------------------------------------------- toolbar

        /// <summary>
        /// The toolbar's parts: the filter at the left, the sort button after it (<paramref name="sortWidth"/>, never shrunk), the bulk
        /// checkbox at the right end and the count label right-aligned before it, <see cref="Gap"/> between neighbours. The width left
        /// for filter + count is shared in this order:
        /// <list type="number">
        /// <item>The count takes its preferred width (<see cref="CountWidth"/>, at most a third of the toolbar); the filter the rest,
        /// capped at <see cref="FilterWidth"/>, while that rest is at least <see cref="MinFilterWidth"/>.</item>
        /// <item>Otherwise the filter stays at <see cref="MinFilterWidth"/> and the count shrinks to what is left (down to 0).</item>
        /// <item>Last resort: the count is 0 wide and the filter takes what is left (down to 0).</item>
        /// </list>
        /// Nothing overlaps while the toolbar holds the bulk box, the sort button and the gaps.
        /// </summary>
        public static ModToolbarLayout Toolbar(ModRect toolbar, double sortWidth)
        {
            double sort = NonNegative(sortWidth);
            ModRect bulk = new ModRect(toolbar.Right - BulkToggleSize, toolbar.Y + (toolbar.Height - BulkToggleSize) / 2.0, BulkToggleSize, BulkToggleSize);
            double shared = toolbar.Width - BulkToggleSize - sort - 3.0 * Gap;
            double preferredCount = Math.Min(CountWidth, Math.Max(0.0, toolbar.Width / 3.0));

            double filterW;
            double countW;
            if (shared - preferredCount >= MinFilterWidth)
            {
                countW = preferredCount;
                filterW = Math.Min(FilterWidth, shared - preferredCount);
            }
            else if (shared >= MinFilterWidth)
            {
                filterW = MinFilterWidth;
                countW = shared - MinFilterWidth;
            }
            else
            {
                countW = 0.0;
                filterW = Math.Max(0.0, shared);
            }

            ModRect filter = new ModRect(toolbar.X, toolbar.Y, filterW, toolbar.Height);
            return new ModToolbarLayout
            {
                Filter = filter,
                Sort = new ModRect(filter.Right + Gap, toolbar.Y, sort, toolbar.Height),
                Count = new ModRect(bulk.X - Gap - countW, toolbar.Y, countW, toolbar.Height),
                Bulk = bulk
            };
        }

        // ---------------------------------------------------------------- packing

        /// <summary>
        /// Packs items of <paramref name="widths"/> from the right end of <paramref name="row"/> leftwards (the first width is the
        /// rightmost), <paramref name="gap"/> apart, each <paramref name="height"/> tall and vertically centred. Returns the rects in the
        /// order of <paramref name="widths"/>.
        /// </summary>
        public static IReadOnlyList<ModRect> PackRight(ModRect row, IReadOnlyList<double> widths, double gap, double height)
        {
            if (widths == null) return Array.Empty<ModRect>();

            ModRect[] rects = new ModRect[widths.Count];
            double right = row.Right;
            double h = NonNegative(height);
            double y = row.Y + (row.Height - h) / 2.0;
            for (int i = 0; i < widths.Count; i++)
            {
                double w = NonNegative(widths[i]);
                rects[i] = new ModRect(right - w, y, w, h);
                right -= w + NonNegative(gap);
            }

            return rects;
        }

        /// <summary>Packs items of <paramref name="widths"/> from the left of <paramref name="row"/> rightwards (see <see cref="PackRight"/>).</summary>
        public static IReadOnlyList<ModRect> PackLeft(ModRect row, IReadOnlyList<double> widths, double gap, double height)
        {
            if (widths == null) return Array.Empty<ModRect>();

            ModRect[] rects = new ModRect[widths.Count];
            double x = row.X;
            double h = NonNegative(height);
            double y = row.Y + (row.Height - h) / 2.0;
            for (int i = 0; i < widths.Count; i++)
            {
                double w = NonNegative(widths[i]);
                rects[i] = new ModRect(x, y, w, h);
                x += w + NonNegative(gap);
            }

            return rects;
        }

        /// <summary>How many of the chips (widths in order) fit into <paramref name="rowWidth"/>: a prefix of the chips, never a partial chip.</summary>
        public static int ChipsThatFit(IReadOnlyList<double> widths, double rowWidth)
        {
            if (widths == null) return 0;

            double x = 0.0;
            for (int i = 0; i < widths.Count; i++)
            {
                double w = NonNegative(widths[i]);
                if (x + w > rowWidth + 1e-6) return i;
                x += w + ChipGap;
            }

            return widths.Count;
        }

        /// <summary>A text button's width: the label's width plus <see cref="ButtonPadX"/> on both sides, rounded up.</summary>
        public static double ButtonWidth(double labelWidth) => Math.Ceiling(NonNegative(labelWidth) + 2.0 * ButtonPadX);

        /// <summary>A chip's width: the label's width plus <see cref="ChipPadX"/> on both sides, rounded up.</summary>
        public static double ChipWidth(double labelWidth) => Math.Ceiling(NonNegative(labelWidth) + 2.0 * ChipPadX);

        // ---------------------------------------------------------------- compact row

        /// <summary>The cell's fixed (inner) height for a compact row: <see cref="RowHeight"/> less the cell's vertical padding on both sides.</summary>
        public static double CellFixedHeight(double cellPaddingY) => Math.Max(1.0, RowHeight - 2.0 * NonNegative(cellPaddingY));

        /// <summary>Where vanilla splits a row click (outer-local x): right of it toggles the mod.</summary>
        public static double ClickSplit(double outerWidth, double padX) => Math.Max(0.0, Finite(outerWidth) - 2.0 * NonNegative(padX)) - RowSwitchColumn;

        /// <summary>
        /// The compact row's parts for a cell <paramref name="outerWidth"/> x <paramref name="outerHeight"/> with horizontal padding
        /// <paramref name="padX"/>: icon, text column, overflow button, version column and switch column, cell-local from the OUTER top
        /// left. The switch column is exactly vanilla's on/off click zone. Note: <see cref="ClickSplit"/> is measured from the inner
        /// edge in vanilla (<c>InnerWidth - 40</c>, surface-local) - both are surface-local because the cell surface starts at the
        /// outer corner, and that is what this uses.
        /// </summary>
        public static ModRowParts RowParts(double outerWidth, double outerHeight, double padX)
        {
            double h = NonNegative(outerHeight);
            double split = ClickSplit(outerWidth, padX);

            ModRect sw = new ModRect(split, 0.0, RowSwitchColumn, h);
            ModRect version = new ModRect(split - RowColumnGap - RowVersionWidth, (h - RowVersionHeight) / 2.0, RowVersionWidth, RowVersionHeight);
            ModRect menu = new ModRect(version.X - RowColumnGap - RowMenuSize, (h - RowMenuSize) / 2.0, RowMenuSize, RowMenuSize);
            ModRect icon = new ModRect(RowPadLeft, (h - RowIconSize) / 2.0, RowIconSize, RowIconSize);
            double textX = icon.Right + RowColumnGap;

            return new ModRowParts
            {
                Icon = icon,
                Text = new ModRect(textX, 0.0, Math.Max(0.0, menu.X - RowColumnGap - textX), h),
                Menu = menu,
                Version = version,
                Switch = sw,
                TitleCentreY = h / 2.0 - RowLineOffset,
                SubCentreY = h / 2.0 + RowLineOffset
            };
        }

        /// <summary>Clear space between a compact row's icon buttons, and between the last one and the "..." button.</summary>
        public const double RowIconButtonGap = 6.0;

        /// <summary>
        /// A compact row's <paramref name="index"/>-th icon button (0 = nearest the "..." button): the same square as that button,
        /// packed to its left. Its place is fixed whether or not the row shows a "..." button.
        /// </summary>
        public static ModRect RowIconButton(ModRowParts parts, int index)
        {
            if (parts == null) return default;

            int i = Math.Max(0, index);
            ModRect menu = parts.Menu;
            double x = menu.X - (i + 1) * (RowMenuSize + RowIconButtonGap);
            return new ModRect(x, menu.Y, RowMenuSize, RowMenuSize);
        }

        /// <summary>
        /// <paramref name="parts"/> with the text column ending <see cref="RowColumnGap"/> left of the leftmost of
        /// <paramref name="count"/> icon buttons (<see cref="RowIconButton"/>); unchanged for none.
        /// </summary>
        public static ModRowParts WithIconButtons(ModRowParts parts, int count)
        {
            if (parts == null || count <= 0) return parts;

            ModRect leftmost = RowIconButton(parts, count - 1);
            return new ModRowParts
            {
                Icon = parts.Icon,
                Text = new ModRect(parts.Text.X, parts.Text.Y, Math.Max(0.0, leftmost.X - RowColumnGap - parts.Text.X), parts.Text.Height),
                Menu = parts.Menu,
                Version = parts.Version,
                Switch = parts.Switch,
                TitleCentreY = parts.TitleCentreY,
                SubCentreY = parts.SubCentreY
            };
        }

        /// <summary>
        /// The version trigger inside its column, right-aligned: label <paramref name="textWidth"/> plus padding (and the chevron column
        /// for a picker), never wider than the column.
        /// </summary>
        public static ModRect VersionTrigger(ModRect column, double textWidth, bool picker)
        {
            double w = Math.Min(column.Width, Math.Ceiling(NonNegative(textWidth) + 2.0 * RowVersionPadX + (picker ? RowVersionChevronColumn : 0.0)));
            return new ModRect(column.Right - w, column.Y, w, column.Height);
        }

        /// <summary>Room for the version label inside the column (the column less padding and, for a picker, the chevron).</summary>
        public static double VersionTextRoom(bool picker) => RowVersionWidth - 2.0 * RowVersionPadX - (picker ? RowVersionChevronColumn : 0.0);

        /// <summary>A badge's width for a label <paramref name="textWidth"/> wide.</summary>
        public static double BadgeWidth(double textWidth) => Math.Ceiling(NonNegative(textWidth) + 2.0 * BadgePadX);

        /// <summary>
        /// How many badges (widths in order, each preceded by <see cref="BadgeGap"/>) fit after a title <paramref name="titleWidth"/>
        /// wide in a text column <paramref name="columnWidth"/> wide - a prefix, never a partial badge.
        /// </summary>
        public static int BadgesThatFit(double titleWidth, IReadOnlyList<double> badgeWidths, double columnWidth)
        {
            if (badgeWidths == null) return 0;

            double x = NonNegative(titleWidth);
            for (int i = 0; i < badgeWidths.Count; i++)
            {
                x += BadgeGap + NonNegative(badgeWidths[i]);
                if (x > columnWidth + 1e-6) return i;
            }

            return badgeWidths.Count;
        }

        /// <summary>
        /// The width the title may take in a text column <paramref name="columnWidth"/> wide when badges totalling
        /// <paramref name="badgesWidth"/> (gaps included) want to follow it: the title gives way down to a third of the column.
        /// </summary>
        public static double TitleRoom(double columnWidth, double badgesWidth)
        {
            double w = NonNegative(columnWidth);
            return Math.Max(w / 3.0, w - NonNegative(badgesWidth));
        }

        /// <summary>The version label as a row shows it: "v" before a label that starts with a digit.</summary>
        public static string VersionLabel(string version)
        {
            string v = version?.Trim() ?? "";
            return v.Length > 0 && char.IsDigit(v[0]) ? "v" + v : v;
        }

        /// <summary>The second line of a healthy row: "authors - first description line", either part optional.</summary>
        public static string SecondLine(IEnumerable<string> authors, string description)
        {
            string who = authors == null ? "" : string.Join(", ", authors.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()));
            string what = FirstLine(description);

            if (who.Length > 0 && what.Length > 0) return who + " - " + what;
            return who.Length > 0 ? who : what;
        }

        /// <summary>The first non-blank line of <paramref name="text"/>, trimmed; "" for none.</summary>
        public static string FirstLine(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";

            foreach (string line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                if (!string.IsNullOrWhiteSpace(line)) return line.Trim();
            }

            return "";
        }

        // ---------------------------------------------------------------- overflow menu

        /// <summary>Overflow menu order: update, fix dependencies, Settings, Open mod page, Add Shortcut, the rest, then Purge unused versions.</summary>
        public static int MenuOrder(ModCardActionKind kind)
        {
            switch (kind)
            {
                case ModCardActionKind.Update: return 0;
                case ModCardActionKind.FixDependencies: return 1;
                case ModCardActionKind.Settings: return 2;
                case ModCardActionKind.OpenPage: return 3;
                case ModCardActionKind.AddShortcut: return 4;
                case ModCardActionKind.PurgeVersions: return 6;
                default: return 5;
            }
        }

        /// <summary>
        /// The overflow menu of a card: the indices of its framed buttons (<paramref name="framed"/>), stably sorted by
        /// <see cref="MenuOrder"/>. Unframed labels are left out - a compact row shows them as badges.
        /// </summary>
        public static IReadOnlyList<int> MenuEntries(IReadOnlyList<ModCardActionKind> kinds, IReadOnlyList<bool> framed)
        {
            if (kinds == null || framed == null) return Array.Empty<int>();

            int n = Math.Min(kinds.Count, framed.Count);
            return Enumerable.Range(0, n).Where(i => framed[i]).OrderBy(i => MenuOrder(kinds[i])).ThenBy(i => i).ToList();
        }

        // ---------------------------------------------------------------- texts

        /// <summary>
        /// The status bar line: "6 of 11 mods on · 1 update available · Profile 1 applied" (the update part only with updates, the
        /// profile part only with a name).
        /// </summary>
        public static string StatusText(int on, int total, int updates, string appliedProfile)
        {
            // tr: {0} is the number of all mods, {1} how many of them are switched on
            string mods = Tr.N(Math.Max(0, total), "{1} of {0} mods on", "{1} of {0} mods on", Math.Max(0, on));
            List<string> parts = new List<string> { mods };
            if (updates > 0) parts.Add(Tr.N(updates, "{0} update available", "{0} updates available"));
            if (!string.IsNullOrWhiteSpace(appliedProfile)) parts.Add(Tr.T("{0} applied", appliedProfile.Trim())); // tr: {0} is the name of the applied profile

            return string.Join(Separator, parts);
        }

        /// <summary>The sidebar hint for the viewed profile: the applied one changes at once, any other on Apply Profile.</summary>
        public static string ViewingHint(bool viewingApplied, string viewedName)
        {
            if (viewingApplied) return ViewingAppliedHint;

            return string.IsNullOrWhiteSpace(viewedName)
                ? Tr.T("Viewing this profile: changes apply on Apply Profile.") // tr: Apply Profile is the button's name
                : Tr.T("Viewing {0}: changes apply on Apply Profile.", viewedName.Trim()); // tr: {0} is a profile's name; Apply Profile is the button's name
        }

        // ---------------------------------------------------------------- helpers

        private static double Finite(double v) => double.IsFinite(v) ? v : 0.0;

        private static double NonNegative(double v) => Math.Max(0.0, Finite(v));
    }
}
