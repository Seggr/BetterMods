using System;
using BetterMods.Updates;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace BetterMods.Gui
{
    /// <summary>
    /// The look of a BetterMods mod card outside the vanilla cell list: the rounded translucent card,
    /// the sunken logo well, the bold title / muted subline fonts and the letterboxed live logo. Shared
    /// by the mod DB browser's <see cref="GuiElementModRow"/> and the install queue's
    /// <see cref="GuiElementQueueCard"/> so the two read as one family.
    /// <para>
    /// Pure drawing at a caller-given origin: the browser row draws into the composer's static surface
    /// at its <c>drawX/drawY</c>, the queue card into its own texture at 0,0. Callers wrap; nothing here
    /// catches.
    /// </para>
    /// </summary>
    internal static class ModRowChrome
    {
        /// <summary>Space around the logo well and the text, unscaled.</summary>
        public const double Pad = 5.0;

        /// <summary>Gap between the logo well and the text column, unscaled.</summary>
        public const double TextGap = 8.0;

        /// <summary>The bold title font, in the normal dialog text colour.</summary>
        public static CairoFont TitleFont()
        {
            return CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold).WithColor(GuiStyle.DialogDefaultTextColor);
        }

        /// <summary>The muted detail font of the subline (and the browser's download count).</summary>
        public static CairoFont MutedFont()
        {
            return CairoFont.WhiteDetailText().WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, 0.6));
        }

        /// <summary>A subtle card behind the whole row (0.16 black fill, 0.06 white hairline), so rows read as a list of cards.</summary>
        public static void DrawCard(Context ctx, double x, double y, double width, double height)
        {
            GuiElement.RoundRectangle(ctx, x + 0.5, y + 0.5, width - 1.0, height - 1.0, GuiElement.scaled(3.0));
            ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.16);
            ctx.FillPreserve();
            ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.06);
            ctx.LineWidth = 1.0;
            ctx.Stroke();
        }

        /// <summary>
        /// The logo well for a box of <paramref name="side"/> pixels at (<paramref name="boxX"/>,
        /// <paramref name="boxY"/>): a frame one unit larger all round, the box sunk inside it. The live logo
        /// renders over it (<see cref="RenderLogo"/>). <paramref name="element"/> lends the engine's bevel.
        /// </summary>
        public static void DrawLogoWell(GuiElement element, Context ctx, double boxX, double boxY, double side)
        {
            double one = GuiElement.scaled(1.0);

            GuiElement.RoundRectangle(ctx, boxX - one, boxY - one, side + 2.0 * one, side + 2.0 * one, 3.0);
            ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.35);
            ctx.FillPreserve();
            ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.08);
            ctx.LineWidth = 1.0;
            ctx.Stroke();
            GuiElement.RoundRectangle(ctx, boxX, boxY, side, side, 2.0);
            ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.3);
            ctx.Fill();
            element?.EmbossRoundRectangleElement(ctx, boxX, boxY, side, side, true, (int)one, 1);
        }

        /// <summary>
        /// Renders <paramref name="modId"/>'s logo from <see cref="ModLogoCatalog"/> letterboxed into the
        /// square box at (<paramref name="boxX"/>, <paramref name="boxY"/>) (screen pixels), tinted by
        /// <paramref name="color"/> when given. Nothing while it loads, has none, or failed.
        /// <para>
        /// <see cref="ModLogoCatalog.TryGet"/> with a null or disallowed url records a permanent "none" for
        /// the id - for every surface, the browser included. A caller that may not know the url yet must
        /// not call this until it does.
        /// </para>
        /// </summary>
        public static void RenderLogo(ICoreClientAPI api, string modId, string logoUrl, double boxX, double boxY, double box, Vec4f color = null)
        {
            LoadedTexture logo = ModLogoCatalog.TryGet(api, modId, logoUrl);
            if (logo == null || logo.TextureId == 0 || logo.Width <= 0 || logo.Height <= 0) return;

            // Letterbox: fit the native image into the square box, preserving aspect, centred.
            double fit = Math.Min(box / logo.Width, box / logo.Height);
            double fw = logo.Width * fit;
            double fh = logo.Height * fit;
            double ox = boxX + (box - fw) / 2.0;
            double oy = boxY + (box - fh) / 2.0;

            // Straight (non-premultiplied) alpha: the PNG was decoded Unpremul.
            api.Render.Render2DTexture(logo.TextureId, (float)ox, (float)oy, (float)fw, (float)fh, 50f, color);
        }
    }
}
