using System;
using BetterMods.Updates;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace BetterMods.Gui
{
    /// <summary>
    /// One install queue entry on <see cref="GuiScreenModInstallQueue"/>: the mod DB browser's card
    /// (<see cref="ModRowChrome"/> - rounded card, logo well, bold title over a muted subline) with a
    /// third, state line and, at the right where the mods screen has its switch, a checkbox.
    /// <para>
    /// The queue lists mods that are not installed, so vanilla's <c>GuiElementModCell</c> (which reads
    /// its <c>ModContainer</c>) cannot draw them. And because the list scrolls, nothing may go into the
    /// composer's static texture: an interactive element's <c>ComposeElements</c> paints into that one
    /// texture, which is neither clipped nor moved by a scrollbar. So the card bakes itself - card,
    /// texts, checkbox - into its own texture and renders it at its live bounds, under the clip's
    /// scissor; the logo renders live from <see cref="ModLogoCatalog"/>, and only once the entry knows
    /// its url (a TryGet with no url would mark the id "no logo" for the session, browser included).
    /// </para>
    /// <para>
    /// The checkbox is the card's on/off box (<see cref="GuiElementBulkToggle"/>'s look: side 25, inset
    /// 4, sunken bevel, water fill), two-state, firing on mouse-UP and standing aside while
    /// <see cref="PopupClickGate"/> holds a click. An unticked card is baked dimmed, its box at full
    /// strength. Never throws out; every path is wrapped and degrades.
    /// </para>
    /// </summary>
    public sealed class GuiElementQueueCard : GuiElementControl, IClipAwareElement
    {
        /// <summary>Total card height, unscaled: title, subline and state line beside a 58 logo well.</summary>
        public const double UnscaledHeight = 68.0;

        private const double Pad = ModRowChrome.Pad;
        private const double LogoBox = UnscaledHeight - 2.0 * Pad;   // 58
        private const double TextGap = ModRowChrome.TextGap;
        private const double TitleTop = 5.0;
        private const double SublineTop = 27.0;
        private const double StatusTop = 45.0;

        private const double BoxSize = GuiElementBulkToggle.UnscaledSize;
        private const double BoxPadding = 4.0;
        private const double BoxRightPad = 12.0;
        private const double BoxGap = 10.0;

        /// <summary>How strongly an unticked card shows.</summary>
        private const double DimAlpha = 0.45;

        private readonly string modId;
        private readonly string logoUrl;
        private readonly string title;
        private readonly string subline;
        private readonly string status;
        private readonly bool statusIsError;
        private readonly bool hasCheckbox;
        private readonly bool isChecked;
        private readonly bool dimmed;
        private readonly Func<bool> canToggle;
        private readonly Action onToggle;

        private readonly TextDrawUtil textUtil = new TextDrawUtil();
        private LoadedTexture cardTexture;
        private bool mouseDownInside;

        /// <param name="hasCheckbox">False for a finished (installed / skipped) entry: no box, the text takes the width.</param>
        /// <param name="canToggle">Asked on every press; false (or a throw) makes the box inert, e.g. while the queue installs.</param>
        public GuiElementQueueCard(ICoreClientAPI capi, ElementBounds bounds, string modId, string logoUrl, string title, string subline,
            string status, bool statusIsError, bool hasCheckbox, bool isChecked, bool dimmed, Func<bool> canToggle, Action onToggle)
            : base(capi, bounds)
        {
            this.modId = modId;
            this.logoUrl = string.IsNullOrWhiteSpace(logoUrl) ? null : logoUrl;
            this.title = title ?? "";
            this.subline = subline ?? "";
            this.status = status ?? "";
            this.statusIsError = statusIsError;
            this.hasCheckbox = hasCheckbox;
            this.isChecked = isChecked;
            this.dimmed = dimmed;
            this.canToggle = canToggle;
            this.onToggle = onToggle;
            cardTexture = new LoadedTexture(capi);
        }

        // ---------------------------------------------------------------- drawing

        public override void ComposeElements(Context ctxStatic, ImageSurface surfaceStatic)
        {
            // Deliberately draws nothing into the composer's static surface (see the class summary).
            try
            {
                Bounds.CalcWorldBounds();

                int width = Math.Max(1, (int)Math.Ceiling(Bounds.OuterWidth));
                int height = Math.Max(1, (int)Math.Ceiling(Bounds.OuterHeight));

                using (ImageSurface surface = new ImageSurface(Format.Argb32, width, height))
                using (Context ctx = genContext(surface))
                {
                    if (dimmed)
                    {
                        ctx.PushGroup();
                        DrawBody(ctx, width, height);
                        ctx.PopGroupToSource();
                        ctx.PaintWithAlpha(DimAlpha);
                    }
                    else
                    {
                        DrawBody(ctx, width, height);
                    }

                    if (hasCheckbox) DrawCheckbox(ctx, width, height);

                    FreshTexture.Upload(api, surface, ref cardTexture);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw an install queue card: {0}", e.Message);
            }
        }

        private void DrawBody(Context ctx, double width, double height)
        {
            double pad = scaled(Pad);
            double logoSide = scaled(LogoBox);

            ModRowChrome.DrawCard(ctx, 0.0, 0.0, width, height);
            ModRowChrome.DrawLogoWell(this, ctx, pad, pad, logoSide);

            double textLeft = pad + logoSide + scaled(TextGap);
            double textRight = hasCheckbox ? BoxLeft(width) - scaled(BoxGap) : width - pad;
            double textWidth = Math.Max(scaled(20.0), textRight - textLeft);

            CairoFont titleFont = ModRowChrome.TitleFont();
            CairoFont mutedFont = ModRowChrome.MutedFont();
            CairoFont statusFont = statusIsError
                ? CairoFont.WhiteDetailText().WithColor(GuiStyle.ErrorTextColor)
                : CairoFont.WhiteDetailText().WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, 0.8));

            DrawLine(ctx, titleFont, title, textLeft, scaled(TitleTop), textWidth);
            DrawLine(ctx, mutedFont, subline, textLeft, scaled(SublineTop), textWidth);
            DrawLine(ctx, statusFont, status, textLeft, scaled(StatusTop), textWidth);
        }

        private void DrawLine(Context ctx, CairoFont font, string text, double x, double y, double width)
        {
            if (string.IsNullOrEmpty(text)) return;

            string line = ModCellLayout.Elide(text, font, width);
            font.SetupContext(ctx);
            textUtil.DrawTextLine(ctx, font, line, x, y);
        }

        /// <summary>The card's on/off box: sunken square, water-filled when ticked. Same numbers as <see cref="GuiElementBulkToggle"/>.</summary>
        private void DrawCheckbox(Context ctx, double width, double height)
        {
            double size = scaled(BoxSize);
            double x = BoxLeft(width);
            double y = BoxTop(height);

            ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.2);
            RoundRectangle(ctx, x, y, size, size, 3.0);
            ctx.Fill();
            EmbossRoundRectangleElement(ctx, x, y, size, size, true, (int)scaled(2.0), 2);

            if (!isChecked) return;

            double inset = scaled(BoxPadding);
            double side = Math.Max(1.0, size - 2.0 * inset);
            RoundRectangle(ctx, x + inset, y + inset, side, side, 2.0);
            fillWithPattern(api, ctx, waterTextureName);
        }

        private double BoxLeft(double width)
        {
            return width - scaled(BoxRightPad) - scaled(BoxSize);
        }

        private double BoxTop(double height)
        {
            return (height - scaled(BoxSize)) / 2.0;
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            // Scrolled out of view: nothing to draw (ClippedList's rule for every element in a clip).
            if (!ClipGuard.Overlaps(this)) return;

            try
            {
                if (cardTexture != null && cardTexture.TextureId != 0)
                {
                    api.Render.Render2DTexturePremultipliedAlpha(cardTexture.TextureId, (int)Bounds.renderX, (int)Bounds.renderY,
                        cardTexture.Width, cardTexture.Height);
                }

                // No url yet: draw nothing over the empty well rather than let TryGet record "no logo" for good.
                if (logoUrl == null || string.IsNullOrEmpty(modId)) return;

                double pad = scaled(Pad);
                ModRowChrome.RenderLogo(api, modId, logoUrl, (int)Bounds.renderX + pad, (int)Bounds.renderY + pad, scaled(LogoBox),
                    dimmed ? new Vec4f(1f, 1f, 1f, (float)DimAlpha) : null);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not render an install queue card: {0}", e.Message);
            }
        }

        // ---------------------------------------------------------------- input

        /// <summary>True when (<paramref name="posX"/>, <paramref name="posY"/>) is on the checkbox, inside the list's clip.</summary>
        private bool IsInsideBox(int posX, int posY)
        {
            if (!hasCheckbox || !IsPositionInside(posX, posY)) return false;

            double size = scaled(BoxSize);
            double left = Bounds.absX + BoxLeft(Bounds.OuterWidth);
            double top = Bounds.absY + BoxTop(Bounds.OuterHeight);
            return posX >= left && posX <= left + size && posY >= top && posY <= top + size;
        }

        private bool CanToggle()
        {
            try
            {
                return enabled && (canToggle == null || canToggle());
            }
            catch (Exception)
            {
                return false;
            }
        }

        public override void OnMouseDown(ICoreClientAPI capi, MouseEvent args)
        {
            mouseDownInside = false;
            if (args.Button != EnumMouseButton.Left || !IsInsideBox(args.X, args.Y) || !CanToggle()) return;

            mouseDownInside = true;
            args.Handled = true;
        }

        public override void OnMouseUp(ICoreClientAPI capi, MouseEvent args)
        {
            bool pressed = mouseDownInside;
            mouseDownInside = false;

            if (!pressed || PopupClickGate.ClickConsumed) return;
            if (args.Button != EnumMouseButton.Left || !IsInsideBox(args.X, args.Y) || !CanToggle()) return;

            args.Handled = true;

            try
            {
                capi.Gui.PlaySound("toggleswitch");
                onToggle?.Invoke();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Ticking an install queue card failed.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        public override void Dispose()
        {
            base.Dispose();
            cardTexture?.Dispose();
        }
    }
}
