using System;
using System.Collections.Generic;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace BetterMods.Gui
{
    /// <summary>
    /// The profile tabs as a vertical list - the native layout's sidebar (<see cref="ModManagerLayoutRules.Sidebar"/>). One item per
    /// profile, 30 tall with 2 between: the viewed profile highlighted with an accent bar, the applied one marked with a dot, the
    /// name elided to fit. Wheel-scrollable when it overflows. No trailing "+" item: the sidebar has its own New profile button.
    /// <para>
    /// A <see cref="GuiElementProfileTabs"/> on purpose: it is composed under the same key, raises the same
    /// <c>(index, button)</c> handler, and answers <see cref="TryGetTabRect"/> with the item rectangle, so the rename / delete panel
    /// and everything else that addresses "the tab strip" work unchanged. Only the visible window is ever rasterised (like the
    /// strip), so the texture size is bounded by the element, not by the number of profiles.
    /// </para>
    /// </summary>
    public class GuiElementProfileList : GuiElementProfileTabs
    {
        /// <summary>Where each surface's list was last scrolled to (the element is rebuilt on every click).</summary>
        private static readonly Dictionary<string, double> ListScrollOffsets = new Dictionary<string, double>(StringComparer.Ordinal);

        private readonly string[] names;
        private readonly int appliedIndex;
        private readonly Action<int, EnumMouseButton> onAction;
        private readonly string listScrollKey;

        private LoadedTexture listTexture;
        private LoadedTexture hoverTexture;

        /// <summary>Scroll offset, in scaled pixels.</summary>
        private double scrollOffset;
        private double composedScrollOffset = double.NaN;

        public GuiElementProfileList(ICoreClientAPI capi, ElementBounds bounds, string[] names, int viewedIndex, int appliedIndex,
            Action<int, EnumMouseButton> onAction, string scrollKey)
            : base(capi, bounds, names, viewedIndex, onAction, scrollKey)
        {
            this.names = names ?? new string[0];
            this.appliedIndex = appliedIndex;
            this.onAction = onAction;
            listScrollKey = "list-" + (scrollKey ?? "default");

            listTexture = new LoadedTexture(capi);
            hoverTexture = new LoadedTexture(capi);

            ListScrollOffsets.TryGetValue(listScrollKey, out scrollOffset);
        }

        private double Pitch => scaled(ModManagerLayoutRules.ProfileItemHeight + ModManagerLayoutRules.ProfileItemGap);

        private double ItemHeight => scaled(ModManagerLayoutRules.ProfileItemHeight);

        private double MaxScroll => scaled(ModManagerLayoutRules.MaxProfileScroll(names.Length, Bounds.InnerHeight / GuiScale()));

        private static double GuiScale()
        {
            double s = Vintagestory.API.Config.RuntimeEnv.GUIScale;
            return s > 0.01 ? s : 1.0;
        }

        private void SetScroll(double value)
        {
            scrollOffset = Math.Clamp(double.IsFinite(value) ? value : 0.0, 0.0, MaxScroll);
            ListScrollOffsets[listScrollKey] = scrollOffset;
        }

        public override void ComposeTextElements(Context ctxStatic, ImageSurface surfaceStatic)
        {
            // The viewed profile into view, by the smallest move (an offset carried over a rebuild is kept when it already shows).
            double s = GuiScale();
            SetScroll(scaled(ModManagerLayoutRules.ScrollToShow(ActiveIndex, names.Length, Bounds.InnerHeight / s, scrollOffset / s)));
            ComposeList();
            ComposeHover();
        }

        /// <summary>Bakes the items currently in view into one texture as large as the element.</summary>
        private void ComposeList()
        {
            composedScrollOffset = scrollOffset;

            try
            {
                int width = Math.Max(1, (int)Bounds.InnerWidth + 1);
                int height = Math.Max(1, (int)Bounds.InnerHeight + 1);

                ImageSurface surface = new ImageSurface(Format.Argb32, width, height);
                Context ctx = genContext(surface);

                try
                {
                    double pitch = Pitch;
                    double itemHeight = ItemHeight;
                    double pad = scaled(10.0);
                    double dotRadius = scaled(3.5);

                    CairoFont normal = CairoFont.WhiteSmallText().WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, 0.8));
                    CairoFont viewed = CairoFont.WhiteSmallText().WithWeight(FontWeight.Bold);

                    int first = Math.Max(0, (int)Math.Floor(scrollOffset / pitch));
                    for (int i = first; i < names.Length; i++)
                    {
                        double y = i * pitch - scrollOffset;
                        if (y > height) break;

                        bool isViewed = i == ActiveIndex;
                        bool isApplied = i == appliedIndex;

                        GuiElement.RoundRectangle(ctx, 0.0, y, width - 1, itemHeight, scaled(3.0));
                        if (isViewed)
                        {
                            double[] bg = GuiStyle.DialogStrongBgColor;
                            ctx.SetSourceRGBA(bg[0], bg[1], bg[2], bg[3]);
                            ctx.FillPreserve();

                            double[] hl = (double[])GuiStyle.DialogHighlightColor.Clone();
                            ctx.SetSourceRGBA(hl[0], hl[1], hl[2], 0.9);
                            ctx.LineWidth = 1.5;
                            ctx.Stroke();

                            // The accent bar: what marks "this is the one you are editing" at a glance.
                            ctx.SetSourceRGBA(hl[0], hl[1], hl[2], 1.0);
                            GuiElement.RoundRectangle(ctx, scaled(3.0), y + scaled(6.0), scaled(3.0), itemHeight - scaled(12.0), scaled(1.5));
                            ctx.Fill();
                        }
                        else
                        {
                            double[] bg = GuiStyle.DialogDefaultBgColor;
                            ctx.SetSourceRGBA(bg[0], bg[1], bg[2], bg[3] * 0.6);
                            ctx.Fill();
                        }

                        double textRight = width - pad - (isApplied ? 2.0 * dotRadius + scaled(6.0) : 0.0);
                        CairoFont font = isViewed ? viewed : normal;
                        string text = ModCellLayout.Elide(names[i] ?? "", font, textRight - pad - scaled(4.0));
                        ModCellLayout.DrawLineCentred(ctx, font, text, pad + scaled(4.0), y + itemHeight / 2.0);

                        if (isApplied)
                        {
                            double[] dot = GuiStyle.SuccessTextColor ?? new[] { 0.5, 1.0, 0.5, 1.0 };
                            ctx.NewPath();
                            ctx.Arc(width - pad - dotRadius, y + itemHeight / 2.0, dotRadius, 0.0, 2.0 * Math.PI);
                            ctx.SetSourceRGBA(dot[0], dot[1], dot[2], 1.0);
                            ctx.Fill();
                        }
                    }

                    FreshTexture.Upload(api, surface, ref listTexture);
                }
                finally
                {
                    ctx.Dispose();
                    surface.Dispose();
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not compose the profile list: {0}", e.Message);
            }
        }

        /// <summary>One item-sized wash, stamped over whichever item is hovered.</summary>
        private void ComposeHover()
        {
            try
            {
                int width = Math.Max(1, (int)Bounds.InnerWidth);
                int height = Math.Max(1, (int)ItemHeight);

                ImageSurface surface = new ImageSurface(Format.Argb32, width, height);
                Context ctx = genContext(surface);
                try
                {
                    GuiElement.RoundRectangle(ctx, 0.0, 0.0, width - 1, height, scaled(3.0));
                    ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.08);
                    ctx.Fill();
                    FreshTexture.Upload(api, surface, ref hoverTexture);
                }
                finally
                {
                    ctx.Dispose();
                    surface.Dispose();
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not compose the profile list hover: {0}", e.Message);
            }
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (scrollOffset != composedScrollOffset) ComposeList();

            api.Render.PushScissor(Bounds, stacking: true);
            try
            {
                api.Render.Render2DTexturePremultipliedAlpha(listTexture.TextureId, (int)Bounds.renderX, (int)Bounds.renderY,
                    (int)Bounds.InnerWidth + 1, (int)Bounds.InnerHeight + 1);

                int hovered = ItemAt(api.Input.MouseX, api.Input.MouseY);
                if (hovered >= 0 && hovered != ActiveIndex && hoverTexture.TextureId != 0)
                {
                    api.Render.Render2DTexturePremultipliedAlpha(hoverTexture.TextureId, (int)Bounds.renderX,
                        (int)(Bounds.renderY + hovered * Pitch - scrollOffset), (int)Bounds.InnerWidth, (int)ItemHeight);
                }
            }
            finally
            {
                api.Render.PopScissor();
            }
        }

        /// <summary>The item under the given absolute screen position, or -1.</summary>
        private int ItemAt(int x, int y)
        {
            if (!Bounds.PointInside(x, y)) return -1;

            double s = GuiScale();
            return ModManagerLayoutRules.ProfileIndexAt((y - Bounds.absY) / s, scrollOffset / s, names.Length);
        }

        public override bool TryGetTabRect(int index, out double x, out double y, out double width, out double height)
        {
            x = 0.0;
            y = 0.0;
            width = 0.0;
            height = 0.0;

            try
            {
                if (index < 0 || index >= names.Length || Bounds?.ParentBounds == null) return false;

                x = Bounds.absX;
                y = Bounds.absY + index * Pitch - scrollOffset;
                width = Bounds.InnerWidth;
                height = ItemHeight;
                return width > 1.0 && height > 1.0;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not locate profile {0} in the list: {1}", index, e.Message);
                return false;
            }
        }

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            int index = ItemAt(args.X, args.Y);
            if (index < 0) return;

            // Handled and the button read before invoking: the handler rebuilds the screen, which disposes this element.
            args.Handled = true;
            EnumMouseButton button = args.Button;

            api.Gui.PlaySound("menubutton_wood");
            onAction?.Invoke(index, button);
        }

        public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs args)
        {
            if (MaxScroll <= 0.0) return;
            if (!Bounds.PointInside(api.Input.MouseX, api.Input.MouseY)) return;

            args.SetHandled();

            // DeltaY is the continuous wheel delta - on 1.23 the obsolete deltaPrecise is assigned the very same value
            // (ClientPlatformWindows.Mouse_WheelChanged) - and is what vanilla's own continuous scrollers (GuiElementScrollbar,
            // GuiElementHorizontalTabs) read. Positive is wheel up.
            SetScroll(scrollOffset - (double)args.DeltaY * scaled(20.0));
        }

        public override void Dispose()
        {
            base.Dispose();

            listTexture?.Dispose();
            hoverTexture?.Dispose();
        }
    }
}
