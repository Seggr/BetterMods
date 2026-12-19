using System;
using Cairo;
using Vintagestory.API.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// The glyphs of a card's icon buttons (<see cref="ModCardIcon"/>), drawn as Cairo paths - no font glyphs (Cairo's toy font
    /// API does no fallback) and no textures (the cell is baked into one texture anyway). Each glyph is centred in the button
    /// rectangle it is given, in the card's text colour.
    /// </summary>
    internal static class ModCardIcons
    {
        /// <summary>Share of the button's shorter side the glyph box takes.</summary>
        private const double GlyphShare = 0.64;

        /// <summary>
        /// The diagnostics pulse as points in a unit box (x right, y down): a flat line, a sharp peak, a deeper dip, a small
        /// bump, flat again - a heartbeat trace.
        /// </summary>
        private static readonly double[] PulseX = { 0.00, 0.26, 0.38, 0.54, 0.66, 0.76, 1.00 };
        private static readonly double[] PulseY = { 0.55, 0.55, 0.10, 0.92, 0.40, 0.55, 0.55 };

        /// <summary>Draws <paramref name="icon"/> centred in the rectangle. Nothing for <see cref="ModCardIcon.None"/>. Never throws.</summary>
        public static void Draw(Context ctx, ModCardIcon icon, double x, double y, double width, double height)
        {
            if (ctx == null || icon == ModCardIcon.None) return;

            try
            {
                double side = Math.Min(width, height) * GlyphShare;
                if (!(side > 2.0)) return;

                double gx = x + (width - side) / 2.0;
                double gy = y + (height - side) / 2.0;
                bool slashed = icon == ModCardIcon.DiagnosticsOff;

                ctx.Save();
                try
                {
                    DrawPulse(ctx, gx, gy, side, slashed);
                    if (slashed) DrawSlash(ctx, gx, gy, side);
                }
                finally
                {
                    ctx.Restore();
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw a mod card icon: {0}", e.Message);
            }
        }

        /// <summary>The heartbeat trace in the card's text colour; muted under a slash, so the slash reads first.</summary>
        private static void DrawPulse(Context ctx, double gx, double gy, double side, bool muted)
        {
            double[] color = ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, muted ? 0.55 : 1.0);

            ctx.NewPath();
            ctx.MoveTo(gx + PulseX[0] * side, gy + PulseY[0] * side);
            for (int i = 1; i < PulseX.Length; i++) ctx.LineTo(gx + PulseX[i] * side, gy + PulseY[i] * side);

            ctx.LineWidth = Math.Max(1.2, GuiElement.scaled(1.6));
            ctx.LineJoin = LineJoin.Round;
            ctx.LineCap = LineCap.Round;
            ctx.SetSourceRGBA(color[0], color[1], color[2], color[3]);
            ctx.Stroke();
        }

        /// <summary>
        /// A red diagonal from top left to bottom right over the glyph box, on a dark outline so it stays visible over both
        /// the trace and the button's background.
        /// </summary>
        private static void DrawSlash(Context ctx, double gx, double gy, double side)
        {
            double inset = side * 0.02;
            double width = Math.Max(1.5, GuiElement.scaled(2.0));

            ctx.NewPath();
            ctx.MoveTo(gx + inset, gy + inset);
            ctx.LineTo(gx + side - inset, gy + side - inset);
            ctx.LineCap = LineCap.Round;

            ctx.LineWidth = width + Math.Max(1.0, GuiElement.scaled(1.5));
            ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.55);
            ctx.StrokePreserve();

            ctx.LineWidth = width;
            ctx.SetSourceRGBA(0.90, 0.22, 0.20, 1.0);
            ctx.Stroke();
        }
    }
}
