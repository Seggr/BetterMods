using System;
using BetterMods.Updates;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace BetterMods.Gui
{
    /// <summary>
    /// One mod DB browser list row: a logo thumbnail at the left, a bold left-aligned title with the
    /// download count right-aligned beside it, and an author/summary second line - the whole row a
    /// single click target that opens the mod's detail view.
    /// <para>
    /// A custom element, not a vanilla button: <see cref="GuiElementTextButton"/> is centre-oriented and
    /// self-grows to its own text, which is exactly what made the old button rows centre their titles,
    /// clip at the right edge and overlap their summaries. This draws the static pieces into the
    /// composer background in <see cref="ComposeElements"/> (left-aligned, pixel-elided with
    /// <see cref="ModCellLayout.Elide"/> so a long title is cut to the pixels it has, not a fixed char
    /// count), and renders the live logo and a hover highlight in
    /// <see cref="RenderInteractiveElements"/>. The logo comes from <see cref="ModLogoCatalog"/> (null
    /// while it loads, has none, or failed), drawn letterboxed into its box; a neutral placeholder is
    /// baked behind it. Both browser surfaces build their rows from this through
    /// <see cref="ModDbBrowserLayout"/>. Never throws out; every path is wrapped and degrades.
    /// </para>
    /// </summary>
    public sealed class GuiElementModRow : GuiElementControl
    {
        /// <summary>Total row height, unscaled. Sized so the logo box and two text lines fit with padding.</summary>
        public const double UnscaledHeight = 50.0;

        private const double Pad = 5.0;
        private const double LogoBox = UnscaledHeight - 2.0 * Pad;   // 40
        private const double TextGap = 8.0;
        private const double TitleTop = 4.0;
        private const double SublineTop = 25.0;
        private const double MetaGap = 10.0;

        /// <summary>Subtle translucent-white fill drawn over the row while the mouse is on it. ARGB.</summary>
        private const int HoverColor = 0x22FFFFFF;

        private readonly string modId;
        private readonly string logoUrl;
        private readonly string title;
        private readonly string meta;
        private readonly string subline;
        private readonly Action onOpen;

        /// <summary>
        /// Invoked with the mod's exact author name (unfolded, as the mod DB reports it) when the player
        /// clicks the author span in the subline. Null when the surface wires no author filter. The row
        /// gives this precedence over <see cref="onOpen"/> when the click lands on the author name.
        /// </summary>
        private readonly Action<string> onAuthor;

        /// <summary>The author name passed to <see cref="onAuthor"/> (the raw <c>item.Author</c>), for an exact author-filter match.</summary>
        private readonly string authorName;

        /// <summary>The subline's three draw spans (NOTES: <see cref="ModDbBrowserUi.RowSublineSpans"/>); only present when <see cref="hasAuthorLink"/>.</summary>
        private readonly string authorPrefix;
        private readonly string authorText;
        private readonly string summarySpan;

        /// <summary>True when the subline carries a clickable author span (the item has an author and a filter callback is wired).</summary>
        private readonly bool hasAuthorLink;

        /// <summary>The gold link colour the author span is drawn in, matching the detail view's author link (<c>GuiStyle.ActiveButtonTextColor</c>).</summary>
        private readonly CairoFont authorFont;

        /// <summary>ARGB (0xAARRGGBB) of the author link colour, for the hover underline drawn via <c>RenderRectangle</c>.</summary>
        private readonly int authorLinkArgb;

        // The author hit rect, as offsets from the row's top-left in screen pixels, set each compose. Valid
        // only when the author span was actually drawn (a width it could not fit leaves it invalid).
        private bool authorRectValid;
        private double authorRelX;
        private double authorRelY;
        private double authorRelW;
        private double authorRelH;

        private bool authorHovering;
        private bool authorMouseDown;

        /// <summary>
        /// True while the row must NOT paint its hover highlight - set when a top-bar dropdown/multiselect
        /// popup is open over the list. The highlight is drawn with <c>RenderRectangle</c>, whose z is
        /// applied raw (unlike <c>Render2DTexture</c>'s -20000+151 offset), so a hover at z 50 would land
        /// far in front of the popup and bleed over it. See NOTES "GUI draw depth".
        /// </summary>
        private readonly Func<bool> suppressHover;

        private readonly TextDrawUtil textUtil = new TextDrawUtil();
        private readonly CairoFont titleFont;
        private readonly CairoFont metaFont;
        private readonly CairoFont sublineFont;

        private bool hovering;
        private bool mouseDownInside;

        public GuiElementModRow(ICoreClientAPI capi, ElementBounds bounds, ModListItem item, bool installed, Action onOpen, Func<bool> suppressHover = null, Action<string> onAuthor = null)
            : base(capi, bounds)
        {
            this.onOpen = onOpen;
            this.suppressHover = suppressHover;
            this.onAuthor = onAuthor;
            modId = item?.PrimaryModId;
            logoUrl = item?.Logo;
            title = ModDbBrowserUi.RowName(item, installed);
            meta = ModDbBrowserUi.RowMeta(item);
            subline = ModDbBrowserUi.RowSubline(item);

            // Title in the normal text colour, the meta (downloads) and the subline muted, the author in the link colour.
            titleFont = CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold).WithColor(GuiStyle.DialogDefaultTextColor);
            metaFont = CairoFont.WhiteDetailText().WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, 0.6));
            sublineFont = CairoFont.WhiteDetailText().WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, 0.6));

            // The author name is clickable only when the surface wired a filter callback and the item has
            // an author; otherwise the subline draws as one plain run (its summary, or nothing).
            authorName = item?.Author;
            hasAuthorLink = onAuthor != null
                && ModDbBrowserUi.RowSublineSpans(item, out authorPrefix, out authorText, out summarySpan);

            double[] link = GuiStyle.LinkTextColor ?? GuiStyle.ActiveButtonTextColor;
            authorFont = CairoFont.WhiteDetailText().WithColor(link);
            authorLinkArgb = ToArgb(link, 1.0);
        }

        /// <summary>Packs an RGBA colour (0..1 components) into the 0xAARRGGBB int that <c>RenderRectangle</c> takes.</summary>
        private static int ToArgb(double[] rgba, double alpha)
        {
            if (rgba == null || rgba.Length < 3) return unchecked((int)0xFFFFFFFF);
            int a = (int)(Clamp01(alpha) * 255.0 + 0.5);
            int r = (int)(Clamp01(rgba[0]) * 255.0 + 0.5);
            int g = (int)(Clamp01(rgba[1]) * 255.0 + 0.5);
            int b = (int)(Clamp01(rgba[2]) * 255.0 + 0.5);
            return (a << 24) | (r << 16) | (g << 8) | b;
        }

        private static double Clamp01(double v) => v < 0.0 ? 0.0 : v > 1.0 ? 1.0 : v;

        private static double Advance(CairoFont font, string text)
        {
            if (string.IsNullOrEmpty(text)) return 0.0;
            return font.GetTextExtents(text).XAdvance;
        }

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            try
            {
                Bounds.CalcWorldBounds();

                double x0 = Bounds.drawX;
                double y0 = Bounds.drawY;
                double w = Bounds.OuterWidth;

                double logoSide = scaled(LogoBox);
                double pad = scaled(Pad);

                // A subtle card behind the whole row, so the results read as a list of cards.
                RoundRectangle(ctx, x0 + 0.5, y0 + 0.5, w - 1.0, Bounds.OuterHeight - 1.0, scaled(3.0));
                ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.16);
                ctx.FillPreserve();
                ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.06);
                ctx.LineWidth = 1.0;
                ctx.Stroke();

                // The logo well: a frame one unit larger than the logo box all round (40 + 2), the box sunk inside it; the real
                // logo renders over it.
                RoundRectangle(ctx, x0 + pad - scaled(1.0), y0 + pad - scaled(1.0), logoSide + scaled(2.0), logoSide + scaled(2.0), 3.0);
                ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.35);
                ctx.FillPreserve();
                ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.08);
                ctx.LineWidth = 1.0;
                ctx.Stroke();
                RoundRectangle(ctx, x0 + pad, y0 + pad, logoSide, logoSide, 2.0);
                ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.3);
                ctx.Fill();
                EmbossRoundRectangleElement(ctx, x0 + pad, y0 + pad, logoSide, logoSide, true, (int)scaled(1.0), 1);

                double textLeft = x0 + pad + logoSide + scaled(TextGap);
                double textRight = x0 + w - pad;
                double textWidth = Math.Max(scaled(20.0), textRight - textLeft);

                // The right-aligned download count on the title line, then the title in what is left.
                double metaWidth = 0.0;
                if (!string.IsNullOrEmpty(meta))
                {
                    metaWidth = Math.Min(metaFont.GetTextExtents(meta).Width, textWidth * 0.5);
                    metaFont.SetupContext(ctx);
                    textUtil.DrawTextLine(ctx, metaFont, meta, textRight - metaWidth, y0 + scaled(TitleTop));
                }

                double titleWidth = Math.Max(scaled(20.0), textWidth - (metaWidth > 0.0 ? metaWidth + scaled(MetaGap) : 0.0));
                string titleLine = ModCellLayout.Elide(title, titleFont, titleWidth);
                titleFont.SetupContext(ctx);
                textUtil.DrawTextLine(ctx, titleFont, titleLine, textLeft, y0 + scaled(TitleTop));

                authorRectValid = false;
                if (hasAuthorLink)
                {
                    DrawSublineWithAuthorLink(ctx, textLeft, textWidth, x0, y0);
                }
                else if (!string.IsNullOrEmpty(subline))
                {
                    string sublineLine = ModCellLayout.Elide(subline, sublineFont, textWidth);
                    sublineFont.SetupContext(ctx);
                    textUtil.DrawTextLine(ctx, sublineFont, sublineLine, textLeft, y0 + scaled(SublineTop));
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw a mod DB browser row: " + e.Message);
            }
        }

        /// <summary>
        /// Draws the subline as three runs - the "by " prefix and the " - summary" remainder in the normal
        /// detail colour, the author name in the gold link colour - and records the author name's pixel rect
        /// (as offsets from the row's top-left) so <see cref="OnMouseDown"/>/<see cref="OnMouseUp"/> can
        /// hit-test it. Each run is pixel-elided to the width still left on the line, measured the same way
        /// (XAdvance) <see cref="ModCellLayout.Elide"/> measures, so a narrow row trims the author then the
        /// summary rather than overrunning. Never throws (the whole compose is wrapped by the caller).
        /// </summary>
        private void DrawSublineWithAuthorLink(Context ctx, double textLeft, double textWidth, double x0, double y0)
        {
            double top = y0 + scaled(SublineTop);

            double avail = textWidth;
            string prefix = ModCellLayout.Elide(authorPrefix, sublineFont, avail);
            double prefixW = Advance(sublineFont, prefix);
            avail -= prefixW;

            string author = avail > 0.0 ? ModCellLayout.Elide(authorText, sublineFont, avail) : "";
            double authorW = Advance(sublineFont, author);
            avail -= authorW;

            string summary = avail > 0.0 && summarySpan.Length > 0 ? ModCellLayout.Elide(summarySpan, sublineFont, avail) : "";

            double authorX = textLeft + prefixW;

            // Prefix ("by ") in the normal colour.
            if (prefix.Length > 0)
            {
                sublineFont.SetupContext(ctx);
                textUtil.DrawTextLine(ctx, sublineFont, prefix, textLeft, top);
            }

            // Author name in the gold link colour; record its rect for hit-testing.
            if (author.Length > 0)
            {
                authorFont.SetupContext(ctx);
                textUtil.DrawTextLine(ctx, authorFont, author, authorX, top);

                FontExtents fe = ctx.FontExtents;
                authorRelX = authorX - x0;
                authorRelY = top - y0;
                authorRelW = authorW;
                authorRelH = fe.Ascent + fe.Descent;
                authorRectValid = true;
            }

            // Summary remainder in the normal colour, after the author.
            if (summary.Length > 0)
            {
                sublineFont.SetupContext(ctx);
                textUtil.DrawTextLine(ctx, sublineFont, summary, authorX + authorW, top);
            }
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            try
            {
                bool hoverSuppressed = suppressHover != null && suppressHover();
                if (hovering && enabled && !hoverSuppressed)
                {
                    api.Render.RenderRectangle(
                        (float)Bounds.renderX, (float)Bounds.renderY, 50f,
                        (float)Bounds.OuterWidth, (float)Bounds.OuterHeight, HoverColor);
                }

                // Underline the author name while the pointer is over it, so it reads as a link (the colour
                // alone matches the detail view; the underline is the hover affordance). Drawn with
                // RenderRectangle at z 50, so - like the row hover highlight - it must be suppressed while a
                // top-bar dropdown popup is open over the list, or its raw z would bleed over the popup (see
                // NOTES "GUI draw depth").
                if (authorRectValid && authorHovering && enabled && !hoverSuppressed)
                {
                    float ux = (float)(Bounds.renderX + authorRelX);
                    float uy = (float)(Bounds.renderY + authorRelY + authorRelH);
                    api.Render.RenderRectangle(ux, uy, 50f, (float)authorRelW, Math.Max(1f, (float)scaled(1.0)), authorLinkArgb);
                }

                LoadedTexture logo = ModLogoCatalog.TryGet(api, modId, logoUrl);
                if (logo == null || logo.TextureId == 0 || logo.Width <= 0 || logo.Height <= 0) return;

                double pad = scaled(Pad);
                double box = scaled(LogoBox);
                double boxX = Bounds.renderX + pad;
                double boxY = Bounds.renderY + pad;

                // Letterbox: fit the native image into the square box, preserving aspect, centred.
                double fit = Math.Min(box / logo.Width, box / logo.Height);
                double fw = logo.Width * fit;
                double fh = logo.Height * fit;
                double ox = boxX + (box - fw) / 2.0;
                double oy = boxY + (box - fh) / 2.0;

                // Straight (non-premultiplied) alpha: the PNG was decoded Unpremul.
                api.Render.Render2DTexture(logo.TextureId, (float)ox, (float)oy, (float)fw, (float)fh, 50f);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not render a mod DB browser row: " + e.Message);
            }
        }

        /// <summary>
        /// True when (<paramref name="posX"/>, <paramref name="posY"/>) lands on the drawn author name. Uses
        /// absolute coordinates (as the mouse events carry) against the row's own <c>absX/absY</c> plus the
        /// rect offsets recorded at compose, and defers to <see cref="IsPositionInside"/> first so the row's
        /// clip bounds (the scrolling list) are respected.
        /// </summary>
        private bool IsInsideAuthor(int posX, int posY)
        {
            if (!authorRectValid || !hasAuthorLink || onAuthor == null) return false;
            if (!IsPositionInside(posX, posY)) return false;

            double left = Bounds.absX + authorRelX;
            double top = Bounds.absY + authorRelY;
            return posX >= left && posX <= left + authorRelW && posY >= top && posY <= top + authorRelH;
        }

        public override void OnMouseMove(ICoreClientAPI capi, MouseEvent args)
        {
            hovering = IsPositionInside(args.X, args.Y);
            authorHovering = IsInsideAuthor(args.X, args.Y);
        }

        public override void OnMouseDown(ICoreClientAPI capi, MouseEvent args)
        {
            mouseDownInside = false;
            authorMouseDown = false;
            if (!enabled) return;
            if (args.Button != EnumMouseButton.Left || !IsPositionInside(args.X, args.Y)) return;

            // The author span takes precedence over the whole-row open-detail click.
            if (IsInsideAuthor(args.X, args.Y)) authorMouseDown = true;
            else mouseDownInside = true;

            args.Handled = true;
        }

        public override void OnMouseUp(ICoreClientAPI capi, MouseEvent args)
        {
            bool pressedOpen = mouseDownInside;
            bool pressedAuthor = authorMouseDown;
            mouseDownInside = false;
            authorMouseDown = false;

            if (!enabled) return;
            if (args.Button != EnumMouseButton.Left || !IsPositionInside(args.X, args.Y)) return;

            // A press that began AND released on the author name filters by that author - precedence over
            // the open-detail click, which only fires for a press that began off the author span.
            if (pressedAuthor && IsInsideAuthor(args.X, args.Y))
            {
                args.Handled = true;
                try
                {
                    capi.Gui.PlaySound("menubutton");
                    onAuthor?.Invoke(authorName);
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Filtering a mod DB browser row by author failed.");
                    BetterModsModSystem.Logger?.Error(e);
                }

                return;
            }

            if (!pressedOpen) return;

            args.Handled = true;

            try
            {
                capi.Gui.PlaySound("menubutton");
                onOpen?.Invoke();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Opening a mod DB browser row failed.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }
    }
}
