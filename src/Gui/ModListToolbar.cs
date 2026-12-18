using System;
using System.Collections.Generic;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Startup;
using BetterMods.Updates;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.Common;

namespace BetterMods.Gui
{
    /// <summary>
    /// The toolbar row between the profile tabs and the mod list: filter box, sort button, count line
    /// and the master checkbox. Builds the elements and refreshes the two that change without a
    /// rebuild (the count and the checkbox); what they DO is the surface's business, through the
    /// callbacks it passes in.
    /// <para>
    /// Every element here is offered the mouse before the surface's popups (they are added last), and
    /// the rename panel drops out of the tab strip straight over this row. So each one stands aside
    /// while <c>blocked</c> says a popup is open - vanilla's text input and button would otherwise
    /// claim the mouse-down and the panel under the cursor would never see its own click.
    /// </para>
    /// </summary>
    public static class ModListToolbar
    {
        /// <summary>Height of the row, unscaled.</summary>
        public const double RowHeight = 28.0;

        /// <summary>
        /// Clear space above and below the row, unscaled - between the tab strip and the row, and
        /// between the row and the list inset. Both surfaces place the row with it and take
        /// <see cref="RowShift"/> out of the list, so the two stay alike.
        /// </summary>
        public const double RowGap = 6.0;

        /// <summary>How far the mod list moves down (and shrinks) to make room for the row and its gaps.</summary>
        public const double RowShift = RowHeight + 2.0 * RowGap;

        public const string FilterKey = "bettermods-modfilter";
        public const string SortKey = "bettermods-modsort";
        public const string CountKey = "bettermods-modcount";
        public const string ToggleKey = "bettermods-bulktoggle";

        /// <summary>The filter box's placeholder.</summary>
        public static string FilterPlaceholder => Tr.T("Filter mods"); // tr: placeholder in a narrow search box; max 24

        private const double Gap = 6.0;
        private const double CountGap = 8.0;
        private const double MinFilterWidth = 60.0;
        private const double PreferredFilterWidth = 220.0;
        private const double PreferredCountWidth = 120.0;
        private const double MinCountWidth = 40.0;
        private const double ButtonPaddingX = 6.0;
        private const double ButtonPaddingY = 2.0;
        private const double CountHeight = 18.0;

        /// <summary>
        /// One mod list row as <see cref="ModListView"/> sees it - shared by the main menu screen and
        /// the in-game dialog, so both lock, name and sort a row the same way. <paramref name="enabled"/>
        /// is the state the row shows; <paramref name="fallbackName"/> is used when neither the group
        /// nor the mod has a name. <paramref name="withUpdates"/> asks the update service, which only
        /// the Updates first sort needs.
        /// </summary>
        public static ModListRow<T> RowFor<T>(
            T item, ModContainer mod, ModVersionGroup group, bool enabled, string fallbackName, bool withUpdates)
        {
            string modId = group?.ModId ?? mod?.Info?.ModID ?? "";
            string name = group?.Selected?.Info?.Name ?? mod?.Info?.Name ?? fallbackName ?? "";
            bool hasUpdate = withUpdates && group != null && ModUpdateService.OfferFor(group)?.TargetVersion != null;

            return new ModListRow<T>(
                item, modId, name, enabled, hasUpdate, IsLockedForBulk(mod, group),
                group?.Keys, group?.SelectedKey);
        }

        /// <summary>
        /// A row the master checkbox must never change: no profile can address it (no group), it is
        /// BetterMods itself, a core game mod, or blocked - vanilla does not even wire a click to a
        /// blocked row (<c>GuiScreenMods.createCellElem</c>).
        /// </summary>
        public static bool IsLockedForBulk(ModContainer mod, ModVersionGroup group)
        {
            if (mod == null || group == null) return true;
            if (StartupOffer.IsOwnMod(mod) || ModsScreenProfileUi.IsCoreMod(mod)) return true;

            return mod.Error == ModError.Blocked || group.Selected?.Error == ModError.Blocked;
        }

        /// <summary>
        /// Where the cards' on/off box starts, unscaled, in the coordinates of the bounds that hold
        /// <paramref name="inset"/> - i.e. where the master checkbox goes for the two to line up.
        /// <para>
        /// Walks the same chain <c>ElementBounds.absX</c> does (each level's <c>fixedX</c>,
        /// <c>fixedOffsetX</c> and its parent's padding) from the inset down to a cell, then adds the
        /// card's own box position: <c>absPaddingX + InnerWidth - scaled(25) - scaled(4)</c>
        /// (<c>GuiElementModCell.Compose</c>), the cell being <c>list.fixedWidth - 2 * list padding -
        /// 2 * cellPadding</c> wide (<c>GuiElementCellList.AddCell</c>). The scrollbar sits right of the
        /// inset and takes nothing from the cells.
        /// </para>
        /// </summary>
        public static double CardBoxX(ElementBounds inset, ElementBounds clip, ElementBounds list, double cellPadding)
        {
            double x = inset.fixedX + inset.fixedOffsetX + inset.fixedPaddingX
                     + clip.fixedX + clip.fixedOffsetX + clip.fixedPaddingX
                     + list.fixedX + list.fixedOffsetX + list.fixedPaddingX;

            double cellWidth = list.fixedWidth - 2.0 * list.fixedPaddingX - 2.0 * cellPadding;
            return x + cellPadding + cellWidth - GuiElementBulkToggle.UnscaledSize - 4.0;
        }

        /// <summary>
        /// Adds the row to a reopened (<c>Composed = false</c>) composer at <paramref name="x"/>,
        /// <paramref name="y"/>, unscaled, with the master checkbox at <paramref name="boxX"/>. The
        /// filter box takes up to <see cref="PreferredFilterWidth"/>; on a narrow list the count line
        /// gives way first, then the filter box shrinks. Returns the bounds it added, for the caller to
        /// re-parent, or null when the row does not fit at all (nothing is added then).
        /// </summary>
        public static List<ElementBounds> Add(
            GuiComposer composer, double x, double y, double boxX, double guiScale,
            string sortLabel, Action<string> onFilterChanged, ActionConsumable onSort,
            Action onToggle, Func<bool> blocked)
        {
            if (!TryLayout(x, boxX, guiScale, out double sortWidth, out double filterWidth)) return null;

            double sortOuter = sortWidth + 2.0 * ButtonPaddingX;
            double sortX = x + filterWidth + Gap;
            double countX = sortX + sortOuter + CountGap;
            double countWidth = boxX - CountGap - countX;

            List<ElementBounds> added = new List<ElementBounds>();

            ElementBounds filterBounds = ElementBounds.Fixed(EnumDialogArea.LeftTop, x, y, filterWidth, RowHeight);
            composer.AddInteractiveElement(new GatedTextInput(composer.Api, filterBounds, onFilterChanged, CairoFont.TextInput(), blocked), FilterKey);
            added.Add(filterBounds);

            ElementBounds sortBounds = ElementBounds.Fixed(EnumDialogArea.LeftTop, sortX, y, sortWidth, RowHeight - 2.0 * ButtonPaddingY)
                .WithFixedPadding(ButtonPaddingX, ButtonPaddingY);
            CairoFont sortFont = CairoFont.SmallButtonText();
            CairoFont sortHover = CairoFont.SmallButtonText();
            sortHover.Color = (double[])GuiStyle.ActiveButtonTextColor.Clone();
            GatedTextButton sort = new GatedTextButton(composer.Api, sortLabel, sortFont, sortHover, onSort, sortBounds, blocked);
            sort.SetOrientation(sortFont.Orientation);
            composer.AddInteractiveElement(sort, SortKey);
            added.Add(sortBounds);

            if (countWidth >= MinCountWidth)
            {
                ElementBounds countBounds = ElementBounds.Fixed(
                    EnumDialogArea.LeftTop, countX, y + (RowHeight - CountHeight) / 2.0, countWidth, CountHeight);
                CairoFont countFont = CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Right);
                composer.AddInteractiveElement(new GuiElementDynamicText(composer.Api, "", countFont, countBounds), CountKey);
                added.Add(countBounds);
            }

            ElementBounds toggleBounds = ElementBounds.Fixed(
                EnumDialogArea.LeftTop, boxX, y + (RowHeight - GuiElementBulkToggle.UnscaledSize) / 2.0,
                GuiElementBulkToggle.UnscaledSize, GuiElementBulkToggle.UnscaledSize);
            composer.AddInteractiveElement(new GuiElementBulkToggle(composer.Api, toggleBounds, onToggle, blocked), ToggleKey);
            added.Add(toggleBounds);

            return added;
        }

        /// <summary>
        /// The sort button's outer width, unscaled, sized once for its widest label (so cycling the sort moves nothing) - what the
        /// native layout's toolbar (<see cref="ModManagerLayoutRules.Toolbar"/>) is given. Never throws.
        /// </summary>
        public static double SortButtonWidth(double guiScale)
        {
            try
            {
                if (!(guiScale > 0.01)) guiScale = 1.0;

                double width = 0.0;
                foreach (string label in ModListView.AllSortLabels())
                {
                    width = Math.Max(width, CairoFont.SmallButtonText().GetTextExtents(label).Width / guiScale + 1.0);
                }

                return Math.Ceiling(width + 2.0 * ButtonPaddingX);
            }
            catch (Exception)
            {
                return 160.0;
            }
        }

        /// <summary>
        /// The native layout's toolbar: the same four elements as <see cref="Add"/>, under the same keys and with the same handlers,
        /// at the rectangles <see cref="ModManagerLayoutRules.Toolbar"/> computed (unscaled, content-box coordinates). A count slot
        /// narrower than <see cref="MinCountWidth"/> is left out. Returns the bounds it added, for the caller to re-parent.
        /// </summary>
        public static List<ElementBounds> AddAt(
            GuiComposer composer, ModToolbarLayout layout,
            string sortLabel, Action<string> onFilterChanged, ActionConsumable onSort,
            Action onToggle, Func<bool> blocked)
        {
            List<ElementBounds> added = new List<ElementBounds>();

            ModRect filter = layout.Filter;
            ElementBounds filterBounds = ElementBounds.Fixed(EnumDialogArea.LeftTop, filter.X, filter.Y, filter.Width, filter.Height);
            composer.AddInteractiveElement(new GatedTextInput(composer.Api, filterBounds, onFilterChanged, CairoFont.TextInput(), blocked), FilterKey);
            added.Add(filterBounds);

            ModRect sortRect = layout.Sort;
            ElementBounds sortBounds = ElementBounds.Fixed(EnumDialogArea.LeftTop, sortRect.X, sortRect.Y,
                    Math.Max(1.0, sortRect.Width - 2.0 * ButtonPaddingX), Math.Max(1.0, sortRect.Height - 2.0 * ButtonPaddingY))
                .WithFixedPadding(ButtonPaddingX, ButtonPaddingY);
            CairoFont sortFont = CairoFont.SmallButtonText();
            CairoFont sortHover = CairoFont.SmallButtonText();
            sortHover.Color = (double[])GuiStyle.ActiveButtonTextColor.Clone();
            GatedTextButton sort = new GatedTextButton(composer.Api, sortLabel, sortFont, sortHover, onSort, sortBounds, blocked);
            sort.SetOrientation(sortFont.Orientation);
            composer.AddInteractiveElement(sort, SortKey);
            added.Add(sortBounds);

            ModRect count = layout.Count;
            if (count.Width >= MinCountWidth)
            {
                ElementBounds countBounds = ElementBounds.Fixed(
                    EnumDialogArea.LeftTop, count.X, count.Y + (count.Height - CountHeight) / 2.0, count.Width, CountHeight);
                CairoFont countFont = CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Right);
                composer.AddInteractiveElement(new GuiElementDynamicText(composer.Api, "", countFont, countBounds), CountKey);
                added.Add(countBounds);
            }

            ModRect bulk = layout.Bulk;
            ElementBounds toggleBounds = ElementBounds.Fixed(EnumDialogArea.LeftTop, bulk.X, bulk.Y, bulk.Width, bulk.Height);
            composer.AddInteractiveElement(new GuiElementBulkToggle(composer.Api, toggleBounds, onToggle, blocked), ToggleKey);
            added.Add(toggleBounds);

            return added;
        }

        /// <summary>
        /// True when the filter box and the sort button fit between <paramref name="x"/> and the master
        /// checkbox at <paramref name="boxX"/> (unscaled) - what <see cref="Add"/> needs. Checked BEFORE
        /// the list is moved down for the row, so a row that cannot be shown costs no height. Never throws.
        /// </summary>
        public static bool FitsWidth(double x, double boxX, double guiScale)
        {
            try
            {
                return TryLayout(x, boxX, guiScale, out _, out _);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not measure the mod list toolbar: {0}", e.Message);
                return false;
            }
        }

        /// <summary>
        /// The row's horizontal layout: the sort button sized once for its widest label (so cycling the
        /// sort does not move anything), the filter box up to <see cref="PreferredFilterWidth"/> while
        /// the count keeps <see cref="PreferredCountWidth"/>, then down to twice
        /// <see cref="MinFilterWidth"/> at the count's expense, then down to <see cref="MinFilterWidth"/>.
        /// False when even that does not fit.
        /// </summary>
        private static bool TryLayout(double x, double boxX, double guiScale, out double sortWidth, out double filterWidth)
        {
            if (!(guiScale > 0.01)) guiScale = 1.0;

            sortWidth = 0.0;
            foreach (string label in ModListView.AllSortLabels())
            {
                sortWidth = Math.Max(sortWidth, CairoFont.SmallButtonText().GetTextExtents(label).Width / guiScale + 1.0);
            }

            double sortOuter = sortWidth + 2.0 * ButtonPaddingX;
            double available = boxX - CountGap - x;

            filterWidth = Math.Min(PreferredFilterWidth, available - Gap - sortOuter - CountGap - PreferredCountWidth);
            filterWidth = Math.Max(filterWidth, Math.Min(MinFilterWidth * 2.0, available - Gap - sortOuter));
            return filterWidth >= MinFilterWidth;
        }

        /// <summary>
        /// Called once the composer is composed: the filter's placeholder and text, and focus back on
        /// it when <paramref name="focus"/>. The text is set with <paramref name="setting"/> raised,
        /// for the caller's change handler to ignore. Never throws.
        /// </summary>
        public static void AfterCompose(GuiComposer composer, string filterText, bool focus, Action<bool> setting)
        {
            try
            {
                if (!(composer?.GetElement(FilterKey) is GuiElementTextInput input)) return;

                input.SetPlaceHolderText(FilterPlaceholder);

                if (!string.IsNullOrEmpty(filterText))
                {
                    setting?.Invoke(true);
                    try
                    {
                        input.SetValue(filterText);
                    }
                    finally
                    {
                        setting?.Invoke(false);
                    }
                }

                if (focus) composer.FocusElement(input.TabIndex);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not restore the mod filter: {0}", e.Message);
            }
        }

        /// <summary>True when the filter box exists on <paramref name="composer"/> and has the keyboard.</summary>
        public static bool FilterHasFocus(GuiComposer composer)
        {
            try
            {
                return composer?.GetElement(FilterKey) is GuiElementTextInput input && input.HasFocus;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Puts a new count line and checkbox state on screen. No-op where the row is absent. Never throws.</summary>
        public static void Refresh(GuiComposer composer, string countText, MasterToggleState state, bool canToggle)
        {
            try
            {
                if (composer == null) return;

                if (composer.GetElement(ToggleKey) is GuiElementBulkToggle toggle)
                {
                    toggle.State = state;
                    toggle.Enabled = canToggle;
                }

                if (composer.GetElement(CountKey) is GuiElementDynamicText count)
                {
                    string line = ModCellLayout.Elide(countText ?? "", count.Font, count.Bounds.InnerWidth);
                    count.SetNewText(line);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not refresh the mod list toolbar: {0}", e.Message);
            }
        }

        private static bool IsBlocked(Func<bool> blocked)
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

        /// <summary>Vanilla's text input, standing aside while a popup is open (see the class remarks).</summary>
        private sealed class GatedTextInput : GuiElementTextInput
        {
            private readonly Func<bool> blocked;

            public GatedTextInput(ICoreClientAPI capi, ElementBounds bounds, Action<string> onTextChanged, CairoFont font, Func<bool> blocked)
                : base(capi, bounds, onTextChanged, font)
            {
                this.blocked = blocked;
            }

            public override void OnMouseDown(ICoreClientAPI api, MouseEvent args)
            {
                if (IsBlocked(blocked)) return;
                base.OnMouseDown(api, args);
            }
        }

        /// <summary>Vanilla's small button, standing aside while a popup is open (see the class remarks).</summary>
        private sealed class GatedTextButton : GuiElementTextButton
        {
            private readonly Func<bool> blocked;

            public GatedTextButton(
                ICoreClientAPI capi, string text, CairoFont font, CairoFont hoverFont,
                ActionConsumable onClick, ElementBounds bounds, Func<bool> blocked)
                : base(capi, text, font, hoverFont, onClick, bounds, EnumButtonStyle.Normal)
            {
                this.blocked = blocked;
            }

            public override void OnMouseDown(ICoreClientAPI api, MouseEvent args)
            {
                if (IsBlocked(blocked)) return;
                base.OnMouseDown(api, args);
            }
        }
    }
}
