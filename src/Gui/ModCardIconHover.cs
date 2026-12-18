using System;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods.Gui
{
    /// <summary>
    /// The hover wash of a card's icon buttons. The button itself is baked into the cell texture, so its hover state is drawn at
    /// render time over it: one small texture painted by <see cref="ModCardIcons.DrawHover"/>, re-baked only when the button's
    /// size changes (GUI scale, layout switch), drawn like vanilla's own row highlight - <c>Render2DTexturePremultipliedAlpha</c>
    /// at the default depth, inside the list's scissor - so a popup over the list still covers it.
    /// <para>
    /// Called from <c>GuiElementModCell.OnRenderInteractiveElements</c>'s postfix for every row every frame: a row without icon
    /// buttons returns before any layout work. A failure is logged once and turns the wash off for the session; the button still
    /// works.
    /// </para>
    /// </summary>
    internal static class ModCardIconHover
    {
        private static LoadedTexture texture;
        private static int bakedWidth;
        private static int bakedHeight;
        private static bool failed;

        /// <summary>Draws the wash over the hovered icon button of <paramref name="element"/>, if any. Never throws.</summary>
        public static void Render(GuiElementModCell element, ICoreClientAPI api)
        {
            if (failed || api == null || element?.Bounds == null) return;

            try
            {
                int mouseX = api.Input.MouseX;
                int mouseY = api.Input.MouseY;
                if (!ModCard.TryGetHoveredIconButton(element, mouseX, mouseY, out double x, out double y, out double width, out double height)) return;

                int left = (int)Math.Round(x, MidpointRounding.AwayFromZero);
                int top = (int)Math.Round(y, MidpointRounding.AwayFromZero);
                int w = (int)Math.Round(x + width, MidpointRounding.AwayFromZero) - left;
                int h = (int)Math.Round(y + height, MidpointRounding.AwayFromZero) - top;
                if (w <= 0 || h <= 0) return;

                if (texture == null || texture.TextureId == 0 || w != bakedWidth || h != bakedHeight) Bake(api, w, h);
                if (texture == null || texture.TextureId == 0) return;

                api.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, (int)element.Bounds.absX + left, (int)element.Bounds.absY + top, w, h);
            }
            catch (Exception e)
            {
                failed = true;
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw a mod card icon button's hover; it stays off this session: {0}", e.Message);
            }
        }

        private static void Bake(ICoreClientAPI api, int width, int height)
        {
            bakedWidth = width;
            bakedHeight = height;

            ImageSurface surface = new ImageSurface(Format.Argb32, width, height);
            try
            {
                using (Context ctx = new Context(surface))
                {
                    ModCardIcons.DrawHover(ctx, 0.0, 0.0, width, height);
                }

                FreshTexture.Upload(api, surface, ref texture);
            }
            finally
            {
                surface.Dispose();
            }
        }
    }
}
