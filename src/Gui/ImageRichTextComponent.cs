using System;
using System.Collections.Generic;
using BetterMods.Updates;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace BetterMods.Gui
{
    /// <summary>
    /// A rich-text component that draws one inline image from the mod DB, for the browser's description
    /// panel. Reached only through the registered <see cref="BmImgTag"/> VTML tag, whose <c>src</c> is
    /// always an allowed mod DB host (<see cref="ModBrowseRules.HtmlToVtml"/> emits the tag only then,
    /// and a clickable placeholder link for any other host); it re-checks the host anyway and draws
    /// nothing for a disallowed one, so it can never auto-fetch off the mod DB.
    /// <para>
    /// The texture comes from <see cref="ModImageCatalog"/> (null while loading): the component reserves a
    /// box in <see cref="CalcBounds"/> - the real fitted size once the catalog knows the image's
    /// dimensions, a placeholder box of panel width x a default height before then - and draws the texture
    /// letterboxed into that box in <see cref="RenderInteractiveElements"/>, exactly as the list row draws
    /// a logo. It is a block element (<see cref="EnumFloat.None"/>), so it sits on its own line with text
    /// above and below. Clicking it opens the full image through the surface's trusted-open link flow
    /// (<paramref name="didClickLink"/>). Owns no texture - the catalog does - so it disposes nothing.
    /// Never throws out of a render/layout call; degrades to the placeholder box or nothing.
    /// </para>
    /// </summary>
    public class ImageRichTextComponent : RichTextComponentBase
    {
        /// <summary>Reserved box height before the image's real size is known, unscaled.</summary>
        private const double PlaceholderHeightUnscaled = 160.0;

        /// <summary>Hard cap on the drawn image height, unscaled; a taller image is scaled down to fit.</summary>
        private const double MaxDisplayHeightUnscaled = 320.0;

        /// <summary>Faint wash drawn in the reserved box while the image loads (ARGB).</summary>
        private const int PlaceholderColor = 0x18FFFFFF;

        private readonly ICoreClientAPI capi;
        private readonly string url;
        private readonly bool allowed;
        private readonly Action<LinkTextComponent> didClickLink;
        private readonly bool clickable;

        private bool isHover;
        private bool wasMouseDown;

        public ImageRichTextComponent(ICoreClientAPI capi, string url, Action<LinkTextComponent> didClickLink)
            : base(capi)
        {
            this.capi = capi;
            this.url = url;
            this.didClickLink = didClickLink;
            allowed = ModLogoRules.IsAllowedImageHost(url);
            clickable = allowed && didClickLink != null;

            Float = EnumFloat.None;
            VerticalAlign = EnumVerticalAlign.Top;
            MouseOverCursor = clickable ? "linkselect" : null;
            BoundsPerLine = new LineRectangled[1] { new LineRectangled(0.0, 0.0, 0.0, 0.0) };
        }

        public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
        {
            nextOffsetX = 0.0;
            try
            {
                TextFlowPath section = GetCurrentFlowPathSection(flowPath, lineY);
                double avail = section != null ? Math.Max(1.0, section.X2 - section.X1) : 1.0;

                double boxW, boxH;
                if (allowed && ModImageCatalog.TryGetSize(url, out int iw, out int ih) && iw > 0 && ih > 0)
                {
                    double w = Math.Min(avail, iw);
                    double h = w * ih / iw;
                    double maxH = GuiElement.scaled(MaxDisplayHeightUnscaled);
                    if (h > maxH)
                    {
                        h = maxH;
                        w = h * iw / ih;
                        if (w > avail) { w = avail; h = w * ih / iw; }
                    }

                    boxW = w;
                    boxH = h;
                }
                else
                {
                    boxW = avail;
                    boxH = GuiElement.scaled(PlaceholderHeightUnscaled);
                }

                BoundsPerLine[0] = new LineRectangled(0.0, lineY, boxW, boxH);
            }
            catch (Exception)
            {
                BoundsPerLine[0] = new LineRectangled(0.0, lineY, 1.0, GuiElement.scaled(PlaceholderHeightUnscaled));
            }

            return EnumCalcBoundsResult.Continue;
        }

        public override void RenderInteractiveElements(float deltaTime, double renderX, double renderY, double renderZ)
        {
            try
            {
                if (!allowed || BoundsPerLine == null || BoundsPerLine.Length == 0) return;

                LineRectangled box = BoundsPerLine[0];
                if (box.Width <= 0.0 || box.Height <= 0.0) return;

                double x = renderX + box.X;
                double y = renderY + box.Y;

                LoadedTexture tex = ModImageCatalog.TryGet(capi, url);
                if (tex != null && tex.TextureId != 0 && tex.Width > 0 && tex.Height > 0)
                {
                    // Letterbox: fit the native image into the reserved box, preserving aspect, centred.
                    double fit = Math.Min(box.Width / tex.Width, box.Height / tex.Height);
                    if (fit <= 0.0) return;
                    double fw = tex.Width * fit;
                    double fh = tex.Height * fit;
                    double ox = x + (box.Width - fw) / 2.0;
                    double oy = y + (box.Height - fh) / 2.0;

                    // Straight (non-premultiplied) alpha: the image was decoded Unpremul.
                    capi.Render.Render2DTexture(tex.TextureId, (float)ox, (float)oy, (float)fw, (float)fh, (float)renderZ + 50f);

                    isHover = clickable && box.PointInside((double)capi.Input.MouseX - renderX, (double)capi.Input.MouseY - renderY);
                }
                else
                {
                    // Loading (or a just-recorded miss): a faint wash so the gap reads as a pending image.
                    capi.Render.RenderRectangle((float)x, (float)y, (float)renderZ + 50f, (float)box.Width, (float)box.Height, PlaceholderColor);
                    isHover = false;
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not render an inline image: {0}", e.Message);
            }
        }

        public override void OnMouseDown(MouseEvent args)
        {
            wasMouseDown = false;
            if (!clickable || BoundsPerLine == null || BoundsPerLine.Length == 0) return;
            if (BoundsPerLine[0].PointInside(args.X, args.Y)) wasMouseDown = true;
        }

        public override void OnMouseUp(MouseEvent args)
        {
            if (!clickable || !wasMouseDown || BoundsPerLine == null || BoundsPerLine.Length == 0) return;
            wasMouseDown = false;

            if (!BoundsPerLine[0].PointInside(args.X, args.Y)) return;

            args.Handled = true;
            try
            {
                // A dummy link component carrying the image url; the surface's onLink handler reads only
                // its Href and routes it through the same trusted-open flow as a description link.
                didClickLink?.Invoke(new LinkTextComponent(url));
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not open an inline image: {0}", e.Message);
            }
        }

        public override bool UseMouseOverCursor(ElementBounds richtextBounds)
        {
            return isHover;
        }
    }

    /// <summary>
    /// Registration of the inline-image VTML tag (<see cref="ModBrowseRules.BmImgTag"/>) into the game's
    /// process-global <c>VtmlUtil.TagConverters</c>.
    /// <para>
    /// <c>VtmlUtil.TagConverters</c> is a <b>static</b> dictionary that persists for the whole process and
    /// across every world/menu transition (verified public static on the live 1.22.7 VintagestoryAPI).
    /// So the tag is registered exactly once, from <see cref="PatchBootstrap.ApplyPatches"/> (the single
    /// idempotent startup path both the <c>ModSystem</c> and the startup hook take), guarded by
    /// <see cref="registered"/>; it is never unregistered (harmless and idempotent - the same rule as the
    /// Harmony patches). The tag name is namespaced so it can never shadow a vanilla tag or another mod's,
    /// and the converter only ever runs on VTML this mod itself emits.
    /// </para>
    /// </summary>
    public static class BmImgTag
    {
        private static bool registered;

        /// <summary>
        /// Registers the converter once. Called under <see cref="PatchBootstrap"/>'s lock. Never throws -
        /// a failure here must not stop the Harmony patches installing (a missing tag just means inline
        /// images fall back to nothing / the placeholder link already emitted for them).
        /// </summary>
        public static void RegisterOnce()
        {
            try
            {
                if (registered) return;
                VtmlUtil.TagConverters[ModBrowseRules.BmImgTag] = Convert;
                registered = true;
                BetterModsModSystem.Logger?.Notification(
                    "[BetterMods] Registered the '{0}' inline-image VTML tag converter.", ModBrowseRules.BmImgTag);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning(
                    "[BetterMods] Could not register the inline-image VTML tag; descriptions will show images as links only: {0}", e.Message);
            }
        }

        /// <summary>
        /// The <see cref="Tag2RichTextDelegate"/>: reads the <c>src</c> attribute and builds an
        /// <see cref="ImageRichTextComponent"/>. Crash-proof on a malformed token - a missing/blank src or
        /// any trouble yields a benign empty text component (never null, never a throw into the parser).
        /// </summary>
        private static RichTextComponentBase Convert(ICoreClientAPI capi, VtmlTagToken token, Stack<CairoFont> fontStack, Action<LinkTextComponent> didClickLink)
        {
            try
            {
                string src = null;
                token?.Attributes?.TryGetValue("src", out src);
                if (string.IsNullOrWhiteSpace(src)) return Benign(capi, fontStack);

                return new ImageRichTextComponent(capi, src, didClickLink);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not build an inline image component: {0}", e.Message);
                return Benign(capi, fontStack);
            }
        }

        private static RichTextComponentBase Benign(ICoreClientAPI capi, Stack<CairoFont> fontStack)
        {
            try
            {
                CairoFont font = fontStack != null && fontStack.Count > 0 ? fontStack.Peek() : CairoFont.WhiteSmallText();
                return new RichTextComponent(capi, "", font);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
