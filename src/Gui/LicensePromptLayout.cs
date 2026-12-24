using System;

namespace BetterMods.Gui
{
    /// <summary>
    /// The heights of a license prompt, unscaled: whatever its header says, Decline and Accept stay inside the
    /// game window. Where the header leaves too little room for the text, only the mod's name keeps its place
    /// and the rest of the header gets a page of its own before it. Pure.
    /// </summary>
    internal sealed class LicensePromptLayout
    {
        public const double HeadingHeight = 24.0;
        public const double RowHeight = 34.0;
        public const double Gap = 10.0;

        /// <summary>Between the inset around the text and what is below it.</summary>
        public const double InsetPadding = 6.0;

        private const double PreferredBodyHeight = 460.0;

        /// <summary>Less than this, and the header makes room.</summary>
        private const double MinBodyHeight = 80.0;

        /// <summary>For a window so low that nothing else can give way.</summary>
        private const double SmallestBodyHeight = 40.0;

        /// <summary>The window's margins and padding, its title and, in a world, the title bar.</summary>
        private const double Outside = 130.0;

        private LicensePromptLayout(bool headerScrolls, double headerHeight, double bodyHeight, double height)
        {
            HeaderScrolls = headerScrolls;
            HeaderHeight = headerHeight;
            BodyHeight = bodyHeight;
            Height = height;
        }

        /// <summary>Only the mod's name is above the text; the rest of the header has its own page.</summary>
        public bool HeaderScrolls { get; }

        public double HeaderHeight { get; }

        public double BodyHeight { get; }

        /// <summary>Everything below the title.</summary>
        public double Height { get; }

        /// <summary>The most <see cref="Height"/> can be in a game window of this unscaled height.</summary>
        public static double MaxHeight(double windowHeight) => windowHeight - Outside;

        /// <param name="windowHeight">The game window's height, unscaled.</param>
        /// <param name="headerHeight">The whole header.</param>
        /// <param name="nameHeight">The header with nothing but the mod's name.</param>
        /// <param name="openHeight">The buttons that open the texts, or 0.</param>
        /// <param name="blockedHeight">The line that says why Accept is inactive, or 0.</param>
        public static LicensePromptLayout Fit(double windowHeight, double headerHeight, double nameHeight, double openHeight, double blockedHeight)
        {
            double around = Gap + openHeight + HeadingHeight + Gap + InsetPadding + Gap + RowHeight + blockedHeight + RowHeight;
            double room = MaxHeight(windowHeight) - around;

            bool scrolls = room - headerHeight < MinBodyHeight;
            double header = scrolls ? nameHeight : headerHeight;
            double body = Math.Max(SmallestBodyHeight, Math.Min(PreferredBodyHeight, room - header));
            return new LicensePromptLayout(scrolls, header, body, around + header + body);
        }
    }
}
