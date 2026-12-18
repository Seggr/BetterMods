using System;
using System.Collections.Generic;
using BetterMods.Profiles;
using Cairo;
using Vintagestory.API.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// The native layout's filter chips (All / Enabled / Disabled / Updates / Code / Content, each with its count): one element that
    /// draws and hit-tests the whole row, single-select. Only whole chips are shown - a prefix of them, as many as fit
    /// (<see cref="ModManagerLayoutRules.ChipsThatFit"/>), each sized once for the widest count the list can produce so a changing
    /// count never moves a chip. The counts change without a rebuild (<see cref="SetCounts"/>); a pick is reported to the surface,
    /// which reloads its cells deferred.
    /// <para>
    /// Stands aside while <c>blocked</c> says a popup is open, like the toolbar (it is offered the mouse before the popups).
    /// </para>
    /// </summary>
    public sealed class GuiElementModChips : GuiElement
    {
        public const string ElementKey = "bettermods-modchips";

        private readonly ModListChip[] chips;
        private readonly double[] unscaledWidths;
        private readonly Action<ModListChip> onPick;
        private readonly Func<bool> blocked;

        private ModListChip selected;
        private int[] counts = new int[ModListChips.All.Count];

        private LoadedTexture texture;
        private LoadedTexture hoverTexture;
        private int hoverComposedFor = -1;
        private bool dirty = true;

        /// <param name="chips">The chips to show, in order (a prefix of <see cref="ModListChips.All"/>).</param>
        /// <param name="unscaledWidths">Each chip's width, unscaled, same order.</param>
        public GuiElementModChips(ICoreClientAPI capi, ElementBounds bounds, IReadOnlyList<ModListChip> chips, IReadOnlyList<double> unscaledWidths,
            ModListChip selected, Action<ModListChip> onPick, Func<bool> blocked)
            : base(capi, bounds)
        {
            int n = Math.Min(chips?.Count ?? 0, unscaledWidths?.Count ?? 0);
            this.chips = new ModListChip[n];
            this.unscaledWidths = new double[n];
            for (int i = 0; i < n; i++)
            {
                this.chips[i] = chips[i];
                this.unscaledWidths[i] = unscaledWidths[i];
            }

            this.selected = selected;
            this.onPick = onPick;
            this.blocked = blocked;

            texture = new LoadedTexture(capi);
            hoverTexture = new LoadedTexture(capi);
        }

        /// <summary>The font every chip label is drawn and measured with.</summary>
        public static CairoFont Font() => CairoFont.WhiteDetailText();

        /// <summary>New counts (indexed by <see cref="ModListChip"/>); redrawn on the next frame only when they changed.</summary>
        public void SetCounts(int[] newCounts)
        {
            if (newCounts == null) return;

            bool same = newCounts.Length == counts.Length;
            for (int i = 0; same && i < counts.Length; i++) same = counts[i] == newCounts[i];
            if (same) return;

            counts = (int[])newCounts.Clone();
            dirty = true;
        }

        public override void ComposeElements(Context ctxStatic, ImageSurface surfaceStatic)
        {
            Bounds.CalcWorldBounds();
            dirty = true;
            hoverComposedFor = -1;
        }

        private double ChipX(int index)
        {
            double x = 0.0;
            for (int i = 0; i < index; i++) x += unscaledWidths[i] + ModManagerLayoutRules.ChipGap;
            return scaled(x);
        }

        private void ComposeRow()
        {
            dirty = false;

            try
            {
                int width = Math.Max(1, (int)Bounds.InnerWidth + 1);
                int height = Math.Max(1, (int)Bounds.InnerHeight + 1);

                ImageSurface surface = new ImageSurface(Format.Argb32, width, height);
                Context ctx = genContext(surface);
                try
                {
                    for (int i = 0; i < chips.Length; i++)
                    {
                        DrawChip(ctx, i, Bounds.InnerHeight);
                    }

                    FreshTexture.Upload(api, surface, ref texture);
                }
                finally
                {
                    ctx.Dispose();
                    surface.Dispose();
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not compose the filter chips: {0}", e.Message);
            }
        }

        private void DrawChip(Context ctx, int i, double height)
        {
            double x = ChipX(i);
            double w = scaled(unscaledWidths[i]);
            bool on = chips[i] == selected;
            double radius = height / 2.0;

            GuiElement.RoundRectangle(ctx, x + 0.5, 0.5, w - 1.0, height - 1.0, radius);
            if (on)
            {
                double[] hl = (double[])GuiStyle.DialogHighlightColor.Clone();
                ctx.SetSourceRGBA(hl[0], hl[1], hl[2], 0.85);
                ctx.Fill();
            }
            else
            {
                ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.25);
                ctx.FillPreserve();
                ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.15);
                ctx.LineWidth = 1.0;
                ctx.Stroke();
            }

            int count = (int)chips[i] < counts.Length ? counts[(int)chips[i]] : 0;
            string text = ModListChips.Text(chips[i], count);
            CairoFont font = Font();
            if (on) font.WithColor(GuiStyle.DarkBrownColor);
            else font.WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, 0.85));

            double textWidth = font.GetTextExtents(text).XAdvance;
            ModCellLayout.DrawLineCentred(ctx, font, text, x + (w - textWidth) / 2.0, height / 2.0);
        }

        private void ComposeHover(int index)
        {
            hoverComposedFor = index;
            if (index < 0) return;

            try
            {
                int width = Math.Max(1, (int)scaled(unscaledWidths[index]));
                int height = Math.Max(1, (int)Bounds.InnerHeight);
                ImageSurface surface = new ImageSurface(Format.Argb32, width, height);
                Context ctx = genContext(surface);
                try
                {
                    GuiElement.RoundRectangle(ctx, 0.5, 0.5, width - 1.0, height - 1.0, height / 2.0);
                    ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.1);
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
                hoverComposedFor = -1;
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not compose a filter chip hover: {0}", e.Message);
            }
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (dirty) ComposeRow();

            api.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, (int)Bounds.renderX, (int)Bounds.renderY,
                (int)Bounds.InnerWidth + 1, (int)Bounds.InnerHeight + 1);

            int hovered = IsBlocked() ? -1 : ChipAt(api.Input.MouseX, api.Input.MouseY);
            if (hovered >= 0 && chips[hovered] != selected)
            {
                if (hovered != hoverComposedFor) ComposeHover(hovered);
                if (hoverTexture.TextureId != 0)
                {
                    api.Render.Render2DTexturePremultipliedAlpha(hoverTexture.TextureId, (int)(Bounds.renderX + ChipX(hovered)), (int)Bounds.renderY,
                        (int)scaled(unscaledWidths[hovered]), (int)Bounds.InnerHeight);
                }
            }
        }

        /// <summary>The chip under the given absolute screen position, or -1 (gaps included).</summary>
        private int ChipAt(int x, int y)
        {
            if (!Bounds.PointInside(x, y)) return -1;

            double local = x - Bounds.absX;
            for (int i = 0; i < chips.Length; i++)
            {
                double left = ChipX(i);
                if (local >= left && local < left + scaled(unscaledWidths[i])) return i;
            }

            return -1;
        }

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            if (IsBlocked()) return;

            int index = ChipAt(args.X, args.Y);
            if (index < 0) return;

            args.Handled = true;

            ModListChip picked = ModListChips.Select(selected, chips[index]);
            if (picked == selected) return;

            selected = picked;
            dirty = true;
            api.Gui.PlaySound("menubutton_wood");

            // Runs inside the composer's walk: the surface defers its reload.
            onPick?.Invoke(picked);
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
            texture?.Dispose();
            hoverTexture?.Dispose();
        }
    }
}
