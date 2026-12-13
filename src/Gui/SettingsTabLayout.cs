using System;
using System.Collections.Generic;

namespace BetterMods.Gui
{
    /// <summary>Where the mod tabs of the Settings window go on one row, for one page.</summary>
    public sealed class SettingsTabRow
    {
        /// <summary>Indices (into the full tab list) of the tabs on show, left to right.</summary>
        public IReadOnlyList<int> Visible { get; init; } = new List<int>();

        /// <summary>Left edge of each visible tab, unscaled, same order as <see cref="Visible"/>.</summary>
        public IReadOnlyList<double> X { get; init; } = new List<double>();

        /// <summary>Width of each visible tab, unscaled (cut to the room a page has when it was wider).</summary>
        public IReadOnlyList<double> Widths { get; init; } = new List<double>();

        /// <summary>True when the tabs do not all fit: then only one page shows, with paging arrows.</summary>
        public bool Paged { get; init; }

        public int Page { get; init; }

        public int PageCount { get; init; } = 1;

        /// <summary>Left edge of the "previous page" arrow (only when <see cref="Paged"/>).</summary>
        public double PrevX { get; init; }

        /// <summary>Left edge of the "next page" arrow (only when <see cref="Paged"/>).</summary>
        public double NextX { get; init; }

        public double ArrowWidth { get; init; }

        /// <summary>Right edge of the last thing the row places (a tab or the next arrow), unscaled.</summary>
        public double EndX { get; init; }

        public bool HasPrevious => Paged && Page > 0;

        public bool HasNext => Paged && Page < PageCount - 1;
    }

    /// <summary>
    /// Lays out the mod tabs that follow vanilla's tabs in the Settings window, paging them when they do
    /// not fit. Pure (widths in, positions out), unscaled units; never throws.
    /// <para>
    /// The row starts at <c>startX</c> (after the last vanilla tab and its gap) and may run to
    /// <c>maxEndX</c>. When every tab fits, they all show and there are no arrows. Otherwise the room
    /// between a "previous" arrow at <c>startX</c> and a "next" arrow ending at <c>maxEndX</c> is cut into
    /// pages greedily from the first tab: each page takes as many whole tabs as fit, and always at least
    /// one (a tab wider than a whole page is cut to the page). The arrows step one page.
    /// </para>
    /// </summary>
    public static class SettingsTabLayout
    {
        /// <summary>The least room a page keeps for tabs, even when the row has less (it then overruns <c>maxEndX</c>).</summary>
        public const double MinPageWidth = 60.0;

        /// <summary>Width of the tabs laid end to end with <paramref name="gap"/> between them.</summary>
        public static double TotalWidth(IReadOnlyList<double> widths, double gap)
        {
            if (widths == null || widths.Count == 0) return 0.0;

            double total = 0.0;
            for (int i = 0; i < widths.Count; i++) total += Math.Max(0.0, widths[i]);
            return total + gap * (widths.Count - 1);
        }

        /// <summary>
        /// The index of the first tab of each page, packing greedily into <paramref name="pageWidth"/>
        /// (each page takes at least one tab). Empty for no tabs.
        /// </summary>
        public static List<int> PageStarts(IReadOnlyList<double> widths, double pageWidth, double gap)
        {
            List<int> starts = new List<int>();
            if (widths == null || widths.Count == 0) return starts;

            double room = Math.Max(MinPageWidth, pageWidth);
            double used = 0.0;
            for (int i = 0; i < widths.Count; i++)
            {
                double width = Math.Min(room, Math.Max(0.0, widths[i]));
                if (starts.Count == 0)
                {
                    starts.Add(i);
                    used = width;
                    continue;
                }

                if (used + gap + width <= room + 0.0001)
                {
                    used += gap + width;
                }
                else
                {
                    starts.Add(i);
                    used = width;
                }
            }

            return starts;
        }

        /// <summary>The page holding tab <paramref name="index"/> (0 when there are no pages or it is out of range).</summary>
        public static int PageOf(IReadOnlyList<int> pageStarts, int index)
        {
            if (pageStarts == null || pageStarts.Count == 0 || index < 0) return 0;

            int page = 0;
            for (int i = 0; i < pageStarts.Count; i++)
            {
                if (pageStarts[i] <= index) page = i;
                else break;
            }

            return page;
        }

        /// <summary>The page room between the two arrows for a row from <paramref name="startX"/> to <paramref name="maxEndX"/>.</summary>
        public static double PageWidth(double startX, double maxEndX, double gap, double arrowWidth)
        {
            return Math.Max(MinPageWidth, maxEndX - startX - 2.0 * (arrowWidth + gap));
        }

        /// <summary>
        /// The row for page <paramref name="page"/> (clamped to the pages there are). Null when there are
        /// no tabs.
        /// </summary>
        public static SettingsTabRow Layout(IReadOnlyList<double> widths, double startX, double maxEndX, double gap, double arrowWidth, int page)
        {
            if (widths == null || widths.Count == 0) return null;

            List<int> visible = new List<int>();
            List<double> xs = new List<double>();
            List<double> sizes = new List<double>();

            double total = TotalWidth(widths, gap);
            if (startX + total <= maxEndX + 0.0001)
            {
                double x = startX;
                for (int i = 0; i < widths.Count; i++)
                {
                    double width = Math.Max(0.0, widths[i]);
                    visible.Add(i);
                    xs.Add(x);
                    sizes.Add(width);
                    x += width + gap;
                }

                return new SettingsTabRow { Visible = visible, X = xs, Widths = sizes, Paged = false, Page = 0, PageCount = 1, EndX = startX + total, ArrowWidth = arrowWidth };
            }

            double pageWidth = PageWidth(startX, maxEndX, gap, arrowWidth);
            List<int> starts = PageStarts(widths, pageWidth, gap);
            int current = Math.Clamp(page, 0, starts.Count - 1);
            int first = starts[current];
            int end = current + 1 < starts.Count ? starts[current + 1] : widths.Count;

            double left = startX + arrowWidth + gap;
            double cursor = left;
            for (int i = first; i < end; i++)
            {
                double width = Math.Min(pageWidth, Math.Max(0.0, widths[i]));
                visible.Add(i);
                xs.Add(cursor);
                sizes.Add(width);
                cursor += width + gap;
            }

            double nextX = left + pageWidth + gap;
            return new SettingsTabRow
            {
                Visible = visible,
                X = xs,
                Widths = sizes,
                Paged = true,
                Page = current,
                PageCount = starts.Count,
                PrevX = startX,
                NextX = nextX,
                ArrowWidth = arrowWidth,
                EndX = nextX + arrowWidth
            };
        }

        /// <summary>
        /// How far the in-game window's tab row may reach: never shorter than vanilla's own row
        /// (<paramref name="vanillaRowEnd"/>, Back button included), at most <paramref name="preferredMax"/>
        /// or what the screen has room for, whichever is smaller, and no further than the mod tabs need
        /// (<paramref name="needed"/>).
        /// </summary>
        public static double InGameRowEnd(double vanillaRowEnd, double needed, double preferredMax, double screenRoom)
        {
            double cap = Math.Min(preferredMax, screenRoom);
            return Math.Max(vanillaRowEnd, Math.Min(needed, cap));
        }
    }
}
