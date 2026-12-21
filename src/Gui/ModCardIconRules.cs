using System;

namespace BetterMods.Gui
{
    /// <summary>
    /// Pure, test-linkable geometry and colours of a card's icon buttons (<see cref="ModCardIcon"/>), drawn by
    /// <see cref="ModCardIcons"/>. BCL only: colours are RGBA arrays (0..1) the caller takes from <c>GuiStyle</c>, sizes are
    /// device pixels.
    /// <para>
    /// The look is a "ghost" button: a faint fill and a hairline edge at rest (no emboss), a lighter wash while hovered, and a
    /// Lucide-style stroke glyph - the "activity" pulse on a 24-unit view box, stroke 2 units - at 14/24 of the button's side.
    /// Off is the muted glyph crossed by a slash in a soft danger tone (vanilla's error text colour pulled toward the text
    /// colour), cut out of the glyph by a gap in the button's own background colour.
    /// </para>
    /// </summary>
    public static class ModCardIconRules
    {
        /// <summary>The glyphs' view box: 24 x 24 units, like Lucide.</summary>
        public const double ViewBox = 24.0;

        /// <summary>Stroke width of the pulse and the slash, in view-box units.</summary>
        public const double ViewBoxStroke = 2.0;

        /// <summary>Share of the button's shorter side the glyph takes: a 14 icon in a 24 button.</summary>
        public const double GlyphShare = 14.0 / 24.0;

        /// <summary>Smallest glyph worth drawing, device px; a smaller button draws its frame only.</summary>
        public const double MinGlyphPx = 4.0;

        /// <summary>
        /// The Lucide "activity" pulse as a polyline in view-box units (x right, y down), left to right: flat, up to the peak,
        /// down to the dip, back to the baseline, flat.
        /// </summary>
        public static readonly double[] PulseX = { 2.0, 6.0, 9.0, 15.0, 18.0, 22.0 };

        /// <inheritdoc cref="PulseX"/>
        public static readonly double[] PulseY = { 12.0, 12.0, 3.0, 21.0, 12.0, 12.0 };

        /// <summary>The pulse's flat baseline in view-box units - the line a crisp stroke is aligned on.</summary>
        public const double PulseBaseline = 12.0;

        /// <summary>The "off" slash, top left to bottom right, in view-box units (Lucide's <c>m2 2 20 20</c>).</summary>
        public const double SlashFrom = 2.0;

        /// <inheritdoc cref="SlashFrom"/>
        public const double SlashTo = 22.0;

        /// <summary>White fill of a resting button: barely there, enough to show the hit area.</summary>
        public const double RestFillAlpha = 0.05;

        /// <summary>White hairline round a resting button.</summary>
        public const double RestBorderAlpha = 0.12;

        /// <summary>White wash laid over a hovered button (on top of the resting look).</summary>
        public const double HoverFillAlpha = 0.10;

        /// <summary>Opacity of the glyph while it is off (the text colour's "muted" share, as a card's second line).</summary>
        public const double MutedAlpha = 0.6;

        /// <summary>How far the slash's error colour is pulled toward the text colour: a soft, desaturated danger tone.</summary>
        public const double DangerTowardText = 0.3;

        /// <summary>Corner radius of the frame, unscaled GUI units.</summary>
        public const double UnscaledRadius = 3.0;

        /// <summary>Hairline width of the frame, unscaled GUI units.</summary>
        public const double UnscaledBorder = 1.0;

        /// <summary>
        /// The glyph's side for a <paramref name="width"/> x <paramref name="height"/> button, in whole device px:
        /// <see cref="GlyphShare"/> of the shorter side, rounded. 0 when that is under <see cref="MinGlyphPx"/> or the size is not
        /// usable.
        /// </summary>
        public static double GlyphSide(double width, double height)
        {
            double shorter = Math.Min(width, height);
            if (!IsFinite(shorter) || shorter <= 0.0) return 0.0;

            double side = Math.Round(shorter * GlyphShare, MidpointRounding.AwayFromZero);
            return side >= MinGlyphPx ? side : 0.0;
        }

        /// <summary>
        /// A stroke of <paramref name="viewBoxStroke"/> units on a glyph <paramref name="glyphPx"/> wide, in device px: whole px,
        /// at least 1 (BetterUIX's icon rule, so the line stays crisp at every GUI scale). 0 for no stroke or no glyph.
        /// </summary>
        public static double StrokePx(double viewBoxStroke, double glyphPx)
        {
            if (!(viewBoxStroke > 0.0) || !(glyphPx > 0.0) || !IsFinite(viewBoxStroke) || !IsFinite(glyphPx)) return 0.0;

            double px = Math.Round(viewBoxStroke * glyphPx / ViewBox, MidpointRounding.AwayFromZero);
            return Math.Max(1.0, px);
        }

        /// <summary>A hairline <paramref name="scaledWidth"/> device px wide, as whole px: at least 1.</summary>
        public static double HairlinePx(double scaledWidth)
        {
            if (!IsFinite(scaledWidth) || !(scaledWidth > 0.0)) return 1.0;
            return Math.Max(1.0, Math.Round(scaledWidth, MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// Width of the background-coloured gap stroked under the slash: the slash plus one stroke of clear space on each side,
        /// so the slash cuts the pulse instead of merging into it. 0 for no stroke.
        /// </summary>
        public static double SlashGapPx(double strokePx) => strokePx > 0.0 && IsFinite(strokePx) ? strokePx * 3.0 : 0.0;

        /// <summary>
        /// The glyph box's top left corner, centred in the button and snapped to whole px, with the top nudged (by at most half a
        /// px) so the pulse's flat baseline falls on a pixel centre for an odd stroke and on a pixel edge for an even one - a
        /// crisp horizontal line instead of a blurred two-pixel one.
        /// </summary>
        public static void GlyphOrigin(double x, double y, double width, double height, double side, double strokePx, out double gx, out double gy)
        {
            gx = Math.Round(x + (width - side) / 2.0, MidpointRounding.AwayFromZero);
            gy = Math.Round(y + (height - side) / 2.0, MidpointRounding.AwayFromZero);
            gy += CrispNudge(gy + PulseBaseline * side / ViewBox, strokePx);
        }

        /// <summary>
        /// How far to move a horizontal line at <paramref name="lineY"/> so a stroke <paramref name="strokePx"/> wide covers whole
        /// pixels: to the nearest .5 for an odd width, the nearest whole px for an even one. In (-0.5, 0.5]; 0 for no stroke.
        /// </summary>
        public static double CrispNudge(double lineY, double strokePx)
        {
            if (!(strokePx > 0.0) || !IsFinite(lineY) || !IsFinite(strokePx)) return 0.0;

            bool odd = ((long)Math.Round(strokePx, MidpointRounding.AwayFromZero)) % 2 == 1;
            double target = odd ? Math.Floor(lineY) + 0.5 : Math.Round(lineY, MidpointRounding.AwayFromZero);
            double nudge = target - lineY;
            if (nudge <= -0.5) nudge += 1.0;
            return nudge;
        }

        /// <summary>The glyph colour: the text colour when on, at <see cref="MutedAlpha"/> of its opacity when off.</summary>
        public static double[] GlyphColor(double[] text, bool off)
        {
            double[] color = Rgba(text, Fallback.Text);
            if (off) color[3] *= MutedAlpha;
            return color;
        }

        /// <summary>
        /// The "off" slash colour: <paramref name="error"/> (vanilla's error text colour) pulled <see cref="DangerTowardText"/> of
        /// the way toward <paramref name="text"/>, opaque - danger, but no brighter than the card's own text tones.
        /// </summary>
        public static double[] SlashColor(double[] error, double[] text)
        {
            double[] color = Mix(Rgba(error, Fallback.Error), Rgba(text, Fallback.Text), DangerTowardText);
            color[3] = 1.0;
            return color;
        }

        /// <summary>
        /// The colour of the gap cut round the slash: the card background (<paramref name="background"/>, painted opaque by the
        /// card) under the frame's resting fill - what the button shows where nothing is drawn. Opaque.
        /// </summary>
        public static double[] GapColor(double[] background)
        {
            double[] bg = Rgba(background, Fallback.Background);
            double[] color = Mix(bg, new[] { 1.0, 1.0, 1.0, 1.0 }, RestFillAlpha);
            color[3] = 1.0;
            return color;
        }

        /// <summary>Linear mix of two RGBA colours: <paramref name="t"/> 0 is <paramref name="a"/>, 1 is <paramref name="b"/>.</summary>
        public static double[] Mix(double[] a, double[] b, double t)
        {
            double[] x = Rgba(a, Fallback.Text);
            double[] y = Rgba(b, Fallback.Text);
            double k = Clamp01(t);

            double[] mixed = new double[4];
            for (int i = 0; i < 4; i++) mixed[i] = Clamp01(x[i] + (y[i] - x[i]) * k);
            return mixed;
        }

        /// <summary>A copy of <paramref name="color"/> as four components in 0..1 (alpha 1 when missing); <paramref name="fallback"/> for null or short.</summary>
        private static double[] Rgba(double[] color, double[] fallback)
        {
            double[] source = color != null && color.Length >= 3 ? color : fallback;
            return new[]
            {
                Clamp01(source[0]),
                Clamp01(source[1]),
                Clamp01(source[2]),
                source.Length >= 4 ? Clamp01(source[3]) : 1.0
            };
        }

        private static double Clamp01(double v) => IsFinite(v) ? Math.Max(0.0, Math.Min(1.0, v)) : 0.0;

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>Vanilla's own values (VS 1.22 <c>GuiStyle</c>), used only when a colour is missing.</summary>
        private static class Fallback
        {
            public static readonly double[] Text = { 0xE9 / 255.0, 0xDD / 255.0, 0xCE / 255.0, 1.0 };
            public static readonly double[] Error = { 1.0, 0.5, 0.5, 1.0 };
            public static readonly double[] Background = { 0x40 / 255.0, 0x35 / 255.0, 0x29 / 255.0, 1.0 };
        }
    }
}
