using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BetterMods.Localization;
using BetterMods.Updates;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace BetterMods.Gui
{
    /// <summary>How a compact row's badge is tinted.</summary>
    public enum ModBadgeTone
    {
        Neutral,
        Info,
        Success,
        Warning
    }

    /// <summary>
    /// The compact row of the native mod manager layout (<see cref="ModManagerLayoutRules.RowParts"/>): a 52-unit row with the
    /// icon in a well, the name with its badges (type, Core, the update) over "authors - description" (or the load error), the
    /// overflow "..." button that lists the card's buttons, and the version column (the picker trigger, or a muted label). The
    /// on/off switch stays exactly vanilla's: same column, same click split, same drawing.
    /// <para>
    /// A row is compact when its <c>ModCellEntry</c> is marked (<see cref="SetCompactRow"/>) - the surface decides per build - and
    /// the card is available at all. Everything here is reached from the same gated IL as the classic card; nothing may throw.
    /// </para>
    /// </summary>
    public static partial class ModCellLayout
    {
        private static readonly ConditionalWeakTable<ModCellEntry, object> CompactRows = new ConditionalWeakTable<ModCellEntry, object>();
        private static readonly object CompactMarker = new object();

        /// <summary>
        /// The cell whose <c>Compose</c> is running (set by the <c>Compose</c> prefix, cleared by its finalizer), for the two IL
        /// hooks that get no cell: the icon size and the icon draw. Thread-static: cells compose on the main thread, but a stray
        /// compose elsewhere must not see this one.
        /// </summary>
        [ThreadStatic]
        private static GuiElementModCell composing;

        /// <summary>Marks a row compact (or classic), before its cell is composed.</summary>
        public static void SetCompactRow(ModCellEntry cell, bool compact)
        {
            if (cell == null) return;

            try
            {
                CompactRows.Remove(cell);
                if (compact) CompactRows.Add(cell, CompactMarker);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not mark a mod row's layout: {0}", e.Message);
            }
        }

        /// <summary><see cref="SetCompactRow"/> for every row of <paramref name="cells"/>.</summary>
        public static void SetCompactRows(IEnumerable<ModCellEntry> cells, bool compact)
        {
            if (cells == null) return;
            foreach (ModCellEntry cell in cells) SetCompactRow(cell, compact);
        }

        /// <summary>True when the row is drawn compact: marked, and the card is available on this game build.</summary>
        public static bool IsCompact(ModCellEntry cell)
        {
            return CardLayoutAvailable && cell != null && CompactRows.TryGetValue(cell, out _);
        }

        /// <summary>Called from the <c>Compose</c> prefix.</summary>
        internal static void BeginCompose(GuiElementModCell element)
        {
            composing = element;
        }

        /// <summary>Called from the <c>Compose</c> finalizer.</summary>
        internal static void EndCompose()
        {
            composing = null;
        }

        /// <summary>The icon box for the row being composed: the compact icon for a compact row, the classic card's otherwise.</summary>
        internal static int IconSizeForComposing(double vanillaSize)
        {
            if (composing != null && IsCompact(composing.cell)) return (int)Math.Max(1.0, GuiElement.scaled(ModManagerLayoutRules.RowIconSize));
            return LockedIconSize(vanillaSize);
        }

        /// <summary>
        /// The icon draw for the row being composed. A compact row draws its icon (fitted) inside a well at its own place, ignoring
        /// the position vanilla computed; anything else gets the classic card's fitted draw.
        /// </summary>
        internal static void DrawIconForComposing(ImageSurface surface, BitmapExternal bmp, int xPos, int yPos, int width, int height)
        {
            GuiElementModCell element = composing;
            if (element == null || !IsCompact(element.cell))
            {
                DrawIconFitted(surface, bmp, xPos, yPos, width, height);
                return;
            }

            try
            {
                ModRowParts parts = CompactParts(element);
                double s = Scale();
                ModRect icon = parts.Icon;

                using (Context ctx = new Context(surface))
                {
                    DrawIconWell(ctx, icon.X * s, icon.Y * s, icon.Width * s, icon.Height * s);
                }

                int side = (int)Math.Round(icon.Width * s);
                DrawIconFitted(surface, bmp, (int)Math.Round(icon.X * s), (int)Math.Round(icon.Y * s), side, side);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw a compact row's icon: {0}", e.Message);
            }
        }

        /// <summary>
        /// The cell's fixed (inner) height: the compact row's for a compact row, the classic card's otherwise. What the
        /// <c>UpdateCellHeight</c> postfix pins every row to.
        /// </summary>
        public static double RowFixedHeight(GuiElementModCell element)
        {
            if (element?.Bounds != null && IsCompact(element.cell)) return ModManagerLayoutRules.CellFixedHeight(element.Bounds.fixedPaddingY);
            return MinUnscaledRowHeight();
        }

        // ---------------------------------------------------------------- geometry

        private static double Scale()
        {
            double s = RuntimeEnv.GUIScale;
            return s > 0.01 ? s : 1.0;
        }

        /// <summary>The GUI scale the compact geometry is multiplied by (unscaled to pixels).</summary>
        internal static double GuiScale() => Scale();

        /// <summary>
        /// The compact parts of a row, unscaled, surface-local (the surface starts at the outer corner). A row with icon buttons
        /// (<see cref="ModCard.CompactIconButtonCount"/>) has its text column end left of them.
        /// </summary>
        internal static ModRowParts CompactParts(GuiElementModCell element)
        {
            double s = Scale();
            ElementBounds b = element.Bounds;
            ModRowParts parts = ModManagerLayoutRules.RowParts(b.OuterWidth / s, b.OuterHeight / s, b.absPaddingX / s);
            return ModManagerLayoutRules.WithIconButtons(parts, ModCard.CompactIconButtonCount(element.cell));
        }

        /// <summary>The version trigger as drawn (unscaled, surface-local), with the text it shows. False for a row without a version.</summary>
        private static bool TryGetCompactVersion(GuiElementModCell element, ModRowParts parts, out ModRect trigger, out string text, out CairoFont font, out bool picker)
        {
            trigger = default;
            text = null;
            font = null;
            picker = false;

            ModCellEntry cell = element.cell;
            string version = cell?.RightTopText;
            if (string.IsNullOrWhiteSpace(version) || version.Trim() == "--") return false;

            double s = Scale();
            picker = HasVersionPicker(cell);
            font = CairoFont.WhiteDetailText();
            if (!picker) font.WithColor(Muted(GuiStyle.DialogDefaultTextColor, 0.6));

            text = Elide(ModManagerLayoutRules.VersionLabel(version), font, ModManagerLayoutRules.VersionTextRoom(picker) * s);
            if (string.IsNullOrEmpty(text)) return false;

            trigger = ModManagerLayoutRules.VersionTrigger(parts.Version, font.GetTextExtents(text).XAdvance / s, picker);
            return trigger.Width > 0.0;
        }

        private static bool TryGetCompactVersionZone(GuiElementModCell element, out double x, out double y, out double width, out double height)
        {
            x = 0.0;
            y = 0.0;
            width = 0.0;
            height = 0.0;

            if (element?.Bounds == null || !HasVersionPicker(element.cell)) return false;

            ModRowParts parts = CompactParts(element);
            if (!TryGetCompactVersion(element, parts, out ModRect trigger, out _, out _, out bool picker) || !picker) return false;

            double s = Scale();
            x = element.Bounds.absX + trigger.X * s;
            y = element.Bounds.absY + trigger.Y * s;
            width = trigger.Width * s;
            height = trigger.Height * s;
            return width > 4.0 && height > 4.0;
        }

        /// <summary>
        /// The "..." button in absolute screen pixels - the rectangle the row paints. False when the row is not compact or has no
        /// overflow menu (no framed card buttons). Cannot throw.
        /// </summary>
        public static bool TryGetMenuZone(GuiElementModCell element, out double x, out double y, out double width, out double height)
        {
            x = 0.0;
            y = 0.0;
            width = 0.0;
            height = 0.0;

            try
            {
                if (element?.Bounds == null || !IsCompact(element.cell) || ModCard.MenuButtons(element.cell).Count == 0) return false;

                ModRect menu = CompactParts(element).Menu;
                double s = Scale();
                x = element.Bounds.absX + menu.X * s;
                y = element.Bounds.absY + menu.Y * s;
                width = menu.Width * s;
                height = menu.Height * s;
                return width > 4.0 && height > 4.0;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not locate a row's menu button: {0}", e.Message);
                return false;
            }
        }

        /// <summary>True if the given screen position is over the row's "..." button. Cannot throw.</summary>
        public static bool IsInMenuZone(GuiElementModCell element, int mouseX, int mouseY)
        {
            if (!TryGetMenuZone(element, out double x, out double y, out double width, out double height)) return false;
            return mouseX >= x && mouseX <= x + width && mouseY >= y && mouseY <= y + height;
        }

        // ---------------------------------------------------------------- drawing

        /// <summary>
        /// The compact title line: the name (bold), then as many badges as fit - the name gives way down to a third of the text
        /// column before a badge is dropped. Returns the line height, which is what vanilla stored.
        /// </summary>
        private static double DrawCompactTitle(GuiElementModCell element, Context ctx, string fallbackTitle)
        {
            CairoFont titleFont = CairoFont.WhiteSmallText().WithWeight(FontWeight.Bold);

            try
            {
                ModRowParts parts = CompactParts(element);
                double s = Scale();
                ModCellEntry cell = element.cell;
                ModInfo info = cell?.Mod?.Info;

                List<(string Text, ModBadgeTone Tone)> badges = Badges(cell);
                CairoFont badgeFont = BadgeFont();
                double gap = ModManagerLayoutRules.BadgeGap * s;
                double[] widths = new double[badges.Count];
                double badgesWidth = 0.0;
                for (int i = 0; i < badges.Count; i++)
                {
                    widths[i] = ModManagerLayoutRules.BadgeWidth(badgeFont.GetTextExtents(badges[i].Text).XAdvance / s);
                    badgesWidth += widths[i] + ModManagerLayoutRules.BadgeGap;
                }

                double textX = parts.Text.X * s;
                double textW = parts.Text.Width * s;
                double centreY = parts.TitleCentreY * s;

                string name = !string.IsNullOrWhiteSpace(info?.Name) ? info.Name : OneLine(fallbackTitle ?? cell?.Title ?? "");
                string shown = Elide(name, titleFont, ModManagerLayoutRules.TitleRoom(parts.Text.Width, badgesWidth) * s);
                double titleWidth = titleFont.GetTextExtents(shown ?? "").XAdvance;

                ctx.Save();
                try
                {
                    DrawLineCentred(ctx, titleFont, shown, textX, centreY);
                }
                finally
                {
                    ctx.Restore();
                }

                int fit = ModManagerLayoutRules.BadgesThatFit(titleWidth / s, widths, parts.Text.Width);
                double bx = textX + titleWidth;
                double bh = ModManagerLayoutRules.BadgeHeight * s;
                for (int i = 0; i < fit; i++)
                {
                    bx += gap;
                    DrawBadge(ctx, badgeFont, badges[i].Text, badges[i].Tone, bx, centreY - bh / 2.0, widths[i] * s, bh);
                    bx += widths[i] * s;
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw a compact row's title: {0}", e.Message);
            }

            return titleFont.GetFontExtents().Height;
        }

        /// <summary>The second line, the overflow button, the version column and (for an icon-less mod) the empty icon well.</summary>
        private static void DrawCompactBody(GuiElementModCell element, Context ctx)
        {
            ModRowParts parts;
            try
            {
                parts = CompactParts(element);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not lay out a compact row: {0}", e.Message);
                return;
            }

            double s = Scale();
            ModCellEntry cell = element.cell;

            try
            {
                if (cell?.Mod?.Icon == null)
                {
                    ModRect icon = parts.Icon;
                    DrawIconWell(ctx, icon.X * s, icon.Y * s, icon.Width * s, icon.Height * s);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw a compact row's icon well: {0}", e.Message);
            }

            try
            {
                ModContainer mod = cell?.Mod;
                bool failed = mod == null || mod.Info == null || mod.Error.HasValue;
                string line = failed
                    ? ModManagerLayoutRules.FirstLine(cell?.DetailText)
                    : ModManagerLayoutRules.SecondLine(mod.Info.Authors, mod.Info.Description);
                line = ModUpdateRules.DisplayLine(line, 300);

                if (!string.IsNullOrEmpty(line))
                {
                    CairoFont font = CairoFont.WhiteDetailText().WithColor(failed ? GuiStyle.ErrorTextColor : Muted(GuiStyle.DialogDefaultTextColor, 0.6));
                    ctx.Save();
                    try
                    {
                        DrawLineCentred(ctx, font, Elide(line, font, parts.Text.Width * s), parts.Text.X * s, parts.SubCentreY * s);
                    }
                    finally
                    {
                        ctx.Restore();
                    }
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw a compact row's second line: {0}", e.Message);
            }

            try
            {
                if (ModCard.MenuButtons(cell).Count > 0) DrawMenuButton(element, ctx, parts.Menu, s);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw a compact row's menu button: {0}", e.Message);
            }

            // Icon buttons (BetterMods' own diagnostics toggle) stay on the row, left of the "..." button. Never throws.
            ModCard.DrawCompactIconButtons(element, ctx, parts, s);

            try
            {
                if (TryGetCompactVersion(element, parts, out ModRect trigger, out string text, out CairoFont font, out bool picker))
                {
                    DrawCompactVersion(element, ctx, trigger, text, font, picker, s);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw a compact row's version: {0}", e.Message);
            }
        }

        /// <summary>The badges after the name: type, Core, the update, any other state label, a retraction.</summary>
        private static List<(string Text, ModBadgeTone Tone)> Badges(ModCellEntry cell)
        {
            List<(string, ModBadgeTone)> badges = new List<(string, ModBadgeTone)>();
            if (cell == null) return badges;

            ModInfo info = cell.Mod?.Info;
            if (info != null)
            {
                badges.Add((ModCardContent.TypeName(info.Type), ModBadgeTone.Neutral));
                if (info.CoreMod) badges.Add((Tr.T("Core"), ModBadgeTone.Info)); // tr: a small label on a mod that belongs to the game itself
            }

            string update = ModCard.UpdateBadge(cell, out bool updateWarning);
            if (update != null) badges.Add((update, updateWarning ? ModBadgeTone.Warning : ModBadgeTone.Success));

            foreach (ModCardButton button in ModCard.Buttons(cell))
            {
                if (button.IsFramed) continue;
                if (update != null && button.Kind == ModCardActionKind.Update) continue;

                badges.Add((ModUpdateRules.DisplayLine(button.Label, 40),
                    button.Style == ModCardButtonStyle.Warning ? ModBadgeTone.Warning : ModBadgeTone.Info));
            }

            string note = ModCard.VersionNote(cell);
            if (!string.IsNullOrEmpty(note)) badges.Add((note.Trim('(', ')', '\uff08', '\uff09', ' '), ModBadgeTone.Warning));

            string mismatch = ModCard.VersionWarning(cell);
            if (!string.IsNullOrEmpty(mismatch)) badges.Add((mismatch, ModBadgeTone.Warning));

            return badges;
        }

        private static CairoFont BadgeFont() => CairoFont.WhiteDetailText().WithFontSize(11f).WithWeight(FontWeight.Bold);

        private static void DrawBadge(Context ctx, CairoFont font, string text, ModBadgeTone tone, double x, double y, double width, double height)
        {
            double[] ink = tone switch
            {
                ModBadgeTone.Success => GuiStyle.SuccessTextColor ?? new[] { 0.5, 1.0, 0.5, 1.0 },
                ModBadgeTone.Warning => GuiStyle.WarningTextColor ?? new[] { 0.95, 0.79, 0.51, 1.0 },
                ModBadgeTone.Info => new[] { 0.62, 0.78, 1.0, 1.0 },
                _ => Muted(GuiStyle.DialogDefaultTextColor, 0.8)
            };

            ctx.Save();
            try
            {
                if (tone == ModBadgeTone.Neutral) ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.1);
                else ctx.SetSourceRGBA(ink[0], ink[1], ink[2], 0.18);

                GuiElement.RoundRectangle(ctx, x, y, width, height, height / 2.0);
                ctx.Fill();

                CairoFont f = font.Clone().WithColor(ink);
                double textWidth = f.GetTextExtents(text).XAdvance;
                DrawLineCentred(ctx, f, text, x + (width - textWidth) / 2.0, y + height / 2.0);
            }
            finally
            {
                ctx.Restore();
            }
        }

        /// <summary>The logo well: a sunken rounded square behind (or in place of) the icon.</summary>
        private static void DrawIconWell(Context ctx, double x, double y, double width, double height)
        {
            ctx.Save();
            try
            {
                ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.25);
                GuiElement.RoundRectangle(ctx, x, y, width, height, GuiElement.scaled(3.0));
                ctx.Fill();
            }
            finally
            {
                ctx.Restore();
            }
        }

        /// <summary>The "..." button: a faint raised square with three dots, drawn as paths (no glyph fallback in Cairo's toy font API).</summary>
        private static void DrawMenuButton(GuiElementModCell element, Context ctx, ModRect menu, double s)
        {
            double x = menu.X * s;
            double y = menu.Y * s;
            double w = menu.Width * s;
            double h = menu.Height * s;

            ctx.Save();
            try
            {
                ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.06);
                GuiElement.RoundRectangle(ctx, x, y, w, h, 3.0);
                ctx.Fill();

                element.EmbossRoundRectangleElement(ctx, x, y, w, h, inverse: false, (int)GuiElement.scaled(2.0), 2);

                double[] dot = Muted(GuiStyle.DialogDefaultTextColor, 0.85);
                ctx.SetSourceRGBA(dot[0], dot[1], dot[2], dot[3]);
                double cx = x + w / 2.0;
                double cy = y + h / 2.0;
                foreach (double dx in new[] { -5.0, 0.0, 5.0 })
                {
                    ctx.NewSubPath();
                    ctx.Arc(cx + dx * s, cy, Math.Max(1.0, 1.6 * s), 0.0, 2.0 * Math.PI);
                }

                ctx.Fill();
            }
            finally
            {
                ctx.Restore();
            }
        }

        /// <summary>The version trigger (picker: the closed-combobox well, label and chevron) or a muted right-aligned label.</summary>
        private static void DrawCompactVersion(GuiElementModCell element, Context ctx, ModRect trigger, string text, CairoFont font, bool picker, double s)
        {
            double x = trigger.X * s;
            double y = trigger.Y * s;
            double w = trigger.Width * s;
            double h = trigger.Height * s;
            double padX = ModManagerLayoutRules.RowVersionPadX * s;

            ctx.Save();
            try
            {
                if (!picker)
                {
                    DrawLineCentred(ctx, font, text, x + w - padX - font.GetTextExtents(text).XAdvance, y + h / 2.0);
                    return;
                }

                // The engine's closed-combobox recipe, as the classic card's trigger (DrawVersionSlot).
                ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.2);
                GuiElement.RoundRectangle(ctx, x, y, w, h, 3.0);
                ctx.Fill();
                element.EmbossRoundRectangleElement(ctx, x, y, w, h, inverse: true, (int)GuiElement.scaled(2.0), 2);

                DrawLineCentred(ctx, font, text, x + padX, y + h / 2.0);

                double arrowWidth = 8.0 * s;
                double arrowHeight = 4.5 * s;
                double column = ModManagerLayoutRules.RowVersionChevronColumn * s;
                double arrowLeft = x + w - padX - column / 2.0 - arrowWidth / 2.0 + 2.0 * s;
                double arrowTop = y + (h - arrowHeight) / 2.0;

                ctx.NewPath();
                ctx.MoveTo(arrowLeft, arrowTop);
                ctx.LineTo(arrowLeft + arrowWidth, arrowTop);
                ctx.LineTo(arrowLeft + arrowWidth / 2.0, arrowTop + arrowHeight);
                ctx.ClosePath();
                ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.6);
                ctx.Fill();
            }
            finally
            {
                ctx.Restore();
            }
        }

        /// <summary>A colour at <paramref name="alpha"/> of its own opacity.</summary>
        internal static double[] Muted(double[] color, double alpha)
        {
            if (color == null || color.Length < 3) return new[] { 1.0, 1.0, 1.0, alpha };

            double baseAlpha = color.Length >= 4 ? color[3] : 1.0;
            return new[] { color[0], color[1], color[2], baseAlpha * alpha };
        }
    }
}
