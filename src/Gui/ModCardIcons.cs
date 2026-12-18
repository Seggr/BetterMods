using System;
using Cairo;
using Vintagestory.API.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// The painting of a card's icon buttons (<see cref="ModCardIcon"/>): the glyphs, drawn as Cairo paths - no font glyphs
    /// (Cairo's toy font API does no fallback) and no textures (the cell is baked into one texture anyway) - and the "ghost"
    /// frame and hover wash behind them. Geometry and colours come from <see cref="ModCardIconRules"/>, colours from vanilla's
    /// <c>GuiStyle</c>.
    /// <para>
    /// <b>Contract</b> - found by reflection by other mods (a skin may Harmony-patch the paint methods below, painting only, and
    /// read the button members); do not rename them or change these signatures. <see cref="Version"/> goes up only if their
    /// meaning changes.
    /// <list type="bullet">
    /// <item><see cref="Version"/> - <c>public const int</c>, the contract version (1).</item>
    /// <item><c>BetterMods.Gui.ModCardIcon</c> - enum; the member NAMES <c>None</c>, <c>Diagnostics</c>, <c>DiagnosticsOff</c>
    /// are stable (match by name, not by value). Members may be added.</item>
    /// <item><c>BetterMods.Gui.ModCardButton</c> - <c>public ModCardIcon Icon { get; init; }</c>, <c>public string Tooltip { get; init; }</c>
    /// (VTML, may be null) and <c>public bool IsIcon { get; }</c>, alongside <c>Label</c>, <c>Style</c>, <c>Clickable</c> and
    /// <c>OnClick</c>.</item>
    /// <item><see cref="Draw"/> - <c>public static void Draw(Cairo.Context ctx, ModCardIcon icon, double x, double y, double width,
    /// double height)</c>: the glyph alone, centred in the button rectangle (device px, in the context's space).</item>
    /// <item><see cref="DrawFrame"/> - <c>public static void DrawFrame(Cairo.Context ctx, double x, double y, double width, double
    /// height)</c>: the resting button behind the glyph, baked into the card with it.</item>
    /// <item><see cref="DrawHover"/> - <c>public static void DrawHover(Cairo.Context ctx, double x, double y, double width, double
    /// height)</c>: the hover wash, baked once per button size into a small texture that is drawn over the hovered button every
    /// frame.</item>
    /// </list>
    /// Each paint method runs on the main thread, saves and restores the context around what it draws, never throws, and draws
    /// nothing outside its rectangle.
    /// </para>
    /// <para>BetterMods never looks for any other mod: this is a one-way contract.</para>
    /// </summary>
    public static class ModCardIcons
    {
        /// <summary>The contract version described on this class.</summary>
        public const int Version = 1;

        /// <summary>Draws <paramref name="icon"/> centred in the rectangle. Nothing for <see cref="ModCardIcon.None"/>. Never throws.</summary>
        public static void Draw(Context ctx, ModCardIcon icon, double x, double y, double width, double height)
        {
            if (ctx == null || icon == ModCardIcon.None) return;

            try
            {
                double side = ModCardIconRules.GlyphSide(width, height);
                if (side <= 0.0) return;

                double stroke = ModCardIconRules.StrokePx(ModCardIconRules.ViewBoxStroke, side);
                ModCardIconRules.GlyphOrigin(x, y, width, height, side, stroke, out double gx, out double gy);
                bool off = icon == ModCardIcon.DiagnosticsOff;

                ctx.Save();
                try
                {
                    DrawPulse(ctx, gx, gy, side, stroke, off);
                    if (off) DrawSlash(ctx, gx, gy, side, stroke);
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

        /// <summary>
        /// The resting "ghost" button: a faint white fill and a hairline edge, no emboss - it marks the hit area without competing
        /// with the glyph. Never throws.
        /// </summary>
        public static void DrawFrame(Context ctx, double x, double y, double width, double height)
        {
            if (ctx == null || !(width > 0.0) || !(height > 0.0)) return;

            try
            {
                ctx.Save();
                try
                {
                    double radius = GuiElement.scaled(ModCardIconRules.UnscaledRadius);
                    ctx.SetSourceRGBA(1.0, 1.0, 1.0, ModCardIconRules.RestFillAlpha);
                    GuiElement.RoundRectangle(ctx, x, y, width, height, radius);
                    ctx.Fill();

                    // A whole-px hairline, its path inset by half its width so it lies inside the rectangle and stays crisp.
                    double line = ModCardIconRules.HairlinePx(GuiElement.scaled(ModCardIconRules.UnscaledBorder));
                    double inset = line / 2.0;
                    ctx.SetSourceRGBA(1.0, 1.0, 1.0, ModCardIconRules.RestBorderAlpha);
                    ctx.LineWidth = line;
                    GuiElement.RoundRectangle(ctx, x + inset, y + inset, width - line, height - line, Math.Max(0.0, radius - inset));
                    ctx.Stroke();
                }
                finally
                {
                    ctx.Restore();
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw a mod card icon button: {0}", e.Message);
            }
        }

        /// <summary>The hover wash: a lighter fill over the whole button, with <see cref="DrawFrame"/>'s corners. Never throws.</summary>
        public static void DrawHover(Context ctx, double x, double y, double width, double height)
        {
            if (ctx == null || !(width > 0.0) || !(height > 0.0)) return;

            try
            {
                ctx.Save();
                try
                {
                    ctx.SetSourceRGBA(1.0, 1.0, 1.0, ModCardIconRules.HoverFillAlpha);
                    GuiElement.RoundRectangle(ctx, x, y, width, height, GuiElement.scaled(ModCardIconRules.UnscaledRadius));
                    ctx.Fill();
                }
                finally
                {
                    ctx.Restore();
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw a mod card icon button's hover: {0}", e.Message);
            }
        }

        /// <summary>The pulse in the card's text colour; muted while off, so the slash reads first.</summary>
        private static void DrawPulse(Context ctx, double gx, double gy, double side, double stroke, bool muted)
        {
            double k = side / ModCardIconRules.ViewBox;
            double[] color = ModCardIconRules.GlyphColor(GuiStyle.DialogDefaultTextColor, muted);

            ctx.NewPath();
            ctx.MoveTo(gx + ModCardIconRules.PulseX[0] * k, gy + ModCardIconRules.PulseY[0] * k);
            for (int i = 1; i < ModCardIconRules.PulseX.Length; i++)
            {
                ctx.LineTo(gx + ModCardIconRules.PulseX[i] * k, gy + ModCardIconRules.PulseY[i] * k);
            }

            ctx.LineWidth = stroke;
            ctx.LineJoin = LineJoin.Round;
            ctx.LineCap = LineCap.Round;
            ctx.SetSourceRGBA(color[0], color[1], color[2], color[3]);
            ctx.Stroke();
        }

        /// <summary>
        /// The "off" slash in a soft danger tone, cut out of the pulse by a gap in the button's own background colour (like
        /// Lucide's "-off" icons), so it reads over the trace without a hard outline.
        /// </summary>
        private static void DrawSlash(Context ctx, double gx, double gy, double side, double stroke)
        {
            double k = side / ModCardIconRules.ViewBox;
            double from = ModCardIconRules.SlashFrom * k;
            double to = ModCardIconRules.SlashTo * k;

            ctx.NewPath();
            ctx.MoveTo(gx + from, gy + from);
            ctx.LineTo(gx + to, gy + to);
            ctx.LineCap = LineCap.Round;

            double[] gap = ModCardIconRules.GapColor(GuiStyle.DialogDefaultBgColor);
            ctx.LineWidth = ModCardIconRules.SlashGapPx(stroke);
            ctx.SetSourceRGBA(gap[0], gap[1], gap[2], gap[3]);
            ctx.StrokePreserve();

            double[] slash = ModCardIconRules.SlashColor(GuiStyle.ErrorTextColor, GuiStyle.DialogDefaultTextColor);
            ctx.LineWidth = stroke;
            ctx.SetSourceRGBA(slash[0], slash[1], slash[2], slash[3]);
            ctx.Stroke();
        }
    }
}
