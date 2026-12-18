using System;
using BetterMods.Profiles;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace BetterMods.Gui
{
    /// <summary>
    /// The mod list toolbar's master checkbox: a copy of the mod card's on/off box with a third,
    /// "mixed" glyph.
    /// <para>
    /// Drawn the way <c>GuiElementModCell</c> draws its own box (side 25, inner fill 25 - 2 * 4, the
    /// sunken bevel, the water pattern for "on") so the two read as one column. The state is pushed
    /// in by the surface (<see cref="State"/>), never computed here.
    /// </para>
    /// <para>
    /// Fires on mouse-UP, like the rows, and stands aside entirely while <c>blocked</c> says a popup
    /// is open: the rename panel drops out of the tab strip straight over the toolbar, and this element
    /// is offered the mouse before the popups are. Taking the mouse-down there would steal the
    /// panel's click; firing on it would switch every mod at once.
    /// </para>
    /// </summary>
    public sealed class GuiElementBulkToggle : GuiElementControl
    {
        /// <summary>Side of the box, unscaled - the card's <c>unscaledSwitchSize</c>.</summary>
        public const double UnscaledSize = 25.0;

        /// <summary>Inset of the fill, unscaled - the card's <c>unscaledSwitchPadding</c>.</summary>
        private const double UnscaledPadding = 4.0;

        private readonly Action onToggle;
        private readonly Func<bool> blocked;

        private LoadedTexture onTexture;
        private LoadedTexture mixedTexture;
        private bool mouseDownInside;

        /// <summary>What the box shows. Set by the surface whenever the rows it acts on change.</summary>
        public MasterToggleState State;

        public GuiElementBulkToggle(ICoreClientAPI capi, ElementBounds bounds, Action onToggle, Func<bool> blocked)
            : base(capi, bounds)
        {
            this.onToggle = onToggle;
            this.blocked = blocked;
            onTexture = new LoadedTexture(capi);
            mixedTexture = new LoadedTexture(capi);

            bounds.fixedWidth = UnscaledSize;
            bounds.fixedHeight = UnscaledSize;
        }

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            try
            {
                Bounds.CalcWorldBounds();

                double size = scaled(UnscaledSize);
                ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.2);
                RoundRectangle(ctx, Bounds.drawX, Bounds.drawY, size, size, 3.0);
                ctx.Fill();
                EmbossRoundRectangleElement(ctx, Bounds.drawX, Bounds.drawY, size, size, true, (int)scaled(2.0), 2);

                ComposeFills();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw the enable-all checkbox: {0}", e.Message);
            }
        }

        /// <summary>The "on" square (the card's own) and the "mixed" bar, both water-patterned.</summary>
        private void ComposeFills()
        {
            int side = Math.Max(1, (int)scaled(UnscaledSize - 2.0 * UnscaledPadding));

            using (ImageSurface surface = new ImageSurface(Format.Argb32, side, side))
            using (Context ctx = genContext(surface))
            {
                RoundRectangle(ctx, 0.0, 0.0, side, side, 2.0);
                fillWithPattern(api, ctx, waterTextureName);
                FreshTexture.Upload(api, surface, ref onTexture);
            }

            using (ImageSurface surface = new ImageSurface(Format.Argb32, side, side))
            using (Context ctx = genContext(surface))
            {
                double barHeight = Math.Max(2.0, Math.Round(side * 0.3));
                RoundRectangle(ctx, 0.0, (side - barHeight) / 2.0, side, barHeight, 1.0);
                fillWithPattern(api, ctx, waterTextureName);
                FreshTexture.Upload(api, surface, ref mixedTexture);
            }
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            LoadedTexture fill = State == MasterToggleState.All ? onTexture
                : State == MasterToggleState.Some ? mixedTexture
                : null;
            if (fill == null || fill.TextureId == 0) return;

            double padding = scaled(UnscaledPadding);
            api.Render.Render2DLoadedTexture(fill, (float)(Bounds.renderX + padding), (float)(Bounds.renderY + padding));
        }

        public override void OnMouseDown(ICoreClientAPI capi, MouseEvent args)
        {
            mouseDownInside = false;
            if (!enabled || IsBlocked()) return;
            if (args.Button != EnumMouseButton.Left || !IsPositionInside(args.X, args.Y)) return;

            mouseDownInside = true;
            args.Handled = true;
        }

        public override void OnMouseUp(ICoreClientAPI capi, MouseEvent args)
        {
            bool pressed = mouseDownInside;
            mouseDownInside = false;

            if (!pressed || !enabled || IsBlocked() || PopupClickGate.ClickConsumed) return;
            if (args.Button != EnumMouseButton.Left || !IsPositionInside(args.X, args.Y)) return;

            args.Handled = true;

            try
            {
                capi.Gui.PlaySound("toggleswitch");
                onToggle?.Invoke();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] The enable-all checkbox failed.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        private bool IsBlocked()
        {
            try
            {
                return blocked != null && blocked();
            }
            catch (Exception)
            {
                return true;
            }
        }

        public override void Dispose()
        {
            base.Dispose();
            onTexture?.Dispose();
            mixedTexture?.Dispose();
        }
    }
}
