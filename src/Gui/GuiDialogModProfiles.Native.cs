using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Config;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Updates;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Client.NoObf;

namespace BetterMods.Gui
{
    /// <summary>
    /// The in-game dialog's native mod manager layout - the main-menu screen's (<see cref="ModManagerLayoutRules"/>) under the
    /// dialog's title bar: header row (heading, Find New Mods, Other configs), profile sidebar (list, New profile, hint, Apply
    /// Profile, Export), toolbar, chips, notices (the dialog's notice line and BetterMods' own restart notice), the compact list,
    /// and a status bar with Close. Same keys and handlers as the classic dialog; used whenever the screen is large enough.
    /// </summary>
    public partial class GuiDialogModProfiles
    {
        private const string RowMenuKey = ModsScreenProfileUi.RowMenuKey;
        private const string NewProfileKey = ModsScreenProfileUi.NewProfileButtonKey;
        private const string StatusBarKey = ModsScreenProfileUi.StatusBarKey;

        /// <summary>Largest content box the native dialog asks for, unscaled.</summary>
        private const double NativeMaxWidth = 940.0;
        private const double NativeMaxHeight = 640.0;

        /// <summary>Where the content starts under the title bar, unscaled (the classic dialog's tab row sits there too).</summary>
        private const double NativeTop = 30.0;

        /// <summary>This dialog's selected chip; reset on every open.</summary>
        private ModListChip chipFilter = ModListChip.All;

        /// <summary>The current composer uses the native layout (rows are compact, the chip applies).</summary>
        private bool nativeLayout;

        /// <summary>Whether any of the three popups is open.</summary>
        private bool PopupOpen()
        {
            GuiComposer composer = SingleComposer;
            if (composer == null) return false;

            if (composer.GetElement(VersionMenuKey) is GuiElementVersionMenu menu && menu.IsOpened) return true;
            if (composer.GetElement(RowMenuKey) is GuiElementVersionMenu rowMenu && rowMenu.IsOpened) return true;
            return composer.GetElement(RenamePanelKey) is GuiElementRenamePanel panel && panel.IsOpen;
        }

        private void LeaveNativeLayout()
        {
            nativeLayout = false;
            chipFilter = ModListChip.All;
        }

        /// <summary>
        /// Composes the dialog natively, or returns false having composed nothing (the caller then composes the classic one).
        /// </summary>
        private bool TryComposeNative(float scroll, bool focusFilter)
        {
            double guiScale = RuntimeEnv.GUIScale;
            if (!(guiScale > 0.01)) guiScale = 1.0;

            double pad = GuiStyle.ElementToDialogPadding;
            double w = Math.Min(NativeMaxWidth, capi.Render.FrameWidth / guiScale - 2.0 * pad - 40.0);
            double h = Math.Min(NativeMaxHeight, capi.Render.FrameHeight / guiScale - 2.0 * pad - NativeTop - 60.0);
            if (!(w >= ModManagerLayoutRules.MinContentWidth)) return false;

            double mainWidth = w - ModManagerLayoutRules.SidebarWidth - ModManagerLayoutRules.SidebarGap;

            // The notice line is always there (it has a default); BetterMods' own restart notice only when it has something to say.
            string selfText = SelfUpdate.Notice(inWorld: true)?.Full;
            double selfHeight = selfText != null ? ModUpdateUi.SelfNoticeHeight(selfText, mainWidth) : 0.0;
            double noticesHeight = 18.0 + (selfText != null ? ModManagerLayoutRules.NoticeGap + selfHeight : 0.0);
            if (!ModManagerLayoutRules.Fits(w, h, noticesHeight)) return false;

            nativeLayout = true;
            try
            {
                List<ModCellEntry> cells = BuildCells();
                string notice = NoticeText(out CairoFont noticeFont);

                double scrollbarWidth = GuiElementScrollbar.DefaultScrollbarWidth + 2.0 * GuiElementScrollbar.DeafultScrollbarPadding;
                ModManagerFrame frame = ModManagerLayoutRules.Compute(w, h, noticesHeight, scrollbarWidth);

                // Sidebar: list, New profile, hint, Apply Profile, Export (no Import in game).
                List<ModProfile> profiles = ProfileStore.Profiles;
                string viewedId = ViewedProfileId;
                string appliedId = ProfileStore.ActiveProfile?.Id;
                string[] names = profiles.Select(p => p.Name ?? "").ToArray();
                int viewedIndex = profiles.FindIndex(p => p.Id == viewedId);
                int appliedIndex = profiles.FindIndex(p => p.Id == appliedId);

                // In game nothing changes "at once": every change is for the next world, applied or not.
                string hint = viewedId != null && viewedId == appliedId
                    ? Tr.T("Viewing the applied profile: changes take effect in the next world.")
                    : ModManagerLayoutRules.ViewingHint(false, viewedIndex >= 0 ? ModUpdateRules.DisplayLine(names[viewedIndex], 40) : null);
                CairoFont hintFont = CairoFont.WhiteDetailText().WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, 0.7));
                double hintHeight = Math.Ceiling(new TextDrawUtil().GetMultilineTextHeight(hintFont, hint, GuiElement.scaled(ModManagerLayoutRules.SidebarWidth)) / guiScale);
                ModSidebarLayout side = ModManagerLayoutRules.Sidebar(frame.Sidebar, names.Length, hintHeight, 2);

                ModToolbarLayout toolbar = ModManagerLayoutRules.Toolbar(frame.Toolbar, ModListToolbar.SortButtonWidth(guiScale));

                // Chips, sized for the widest count, as many whole ones as fit.
                CairoFont chipFont = GuiElementModChips.Font();
                int widest = ModListChips.WidestCount(groupsByModId.Count);
                List<double> chipWidths = ModListChips.All
                    .Select(c => ModManagerLayoutRules.ChipWidth(chipFont.GetTextExtents(ModListChips.Text(c, widest)).XAdvance / guiScale))
                    .ToList();
                int fit = ModManagerLayoutRules.ChipsThatFit(chipWidths, frame.Chips.Width);
                List<ModListChip> chips = ModListChips.All.Take(fit).ToList();
                chipWidths = chipWidths.Take(fit).ToList();
                if (!chips.Contains(chipFilter))
                {
                    chipFilter = ModListChip.All;
                    cells = BuildCells();
                }

                // Header: Find New Mods rightmost, Other configs left of it when there are any.
                List<(string Label, ActionConsumable OnClick, string Key)> header = new List<(string, ActionConsumable, string)>
                {
                    (ModManagerLayoutRules.FindNewModsLabel, OnBrowseOnline, ModsScreenProfileUi.BrowseButtonKey)
                };
                if (ConfigCatalogCache.OtherGroup != null) header.Add((Tr.T("Other configs"), OnOtherConfigs, ModsScreenProfileUi.OtherConfigsButtonKey));
                IReadOnlyList<ModRect> headerRects = ModManagerLayoutRules.PackRight(frame.Header,
                    header.Select(b => ModManagerLayoutRules.ButtonWidth(LabelWidth(b.Label, guiScale))).ToList(),
                    ModManagerLayoutRules.ButtonGap, ModManagerLayoutRules.ControlHeight);

                // Status bar: the line at the left, Close at the right.
                ModRect barRow = new ModRect(frame.StatusBar.X, frame.StatusBar.Y + 2.0, frame.StatusBar.Width, frame.StatusBar.Height - 2.0);
                ModRect closeRect = ModManagerLayoutRules.PackRight(barRow, new[] { ModManagerLayoutRules.ButtonWidth(LabelWidth(CloseLabel, guiScale)) },
                    ModManagerLayoutRules.StatusButtonGap, ModManagerLayoutRules.StatusButtonHeight)[0];
                ModRect statusLine = new ModRect(frame.StatusBar.X + 4.0, barRow.Y + (barRow.Height - 18.0) / 2.0,
                    closeRect.X - ModManagerLayoutRules.Gap - frame.StatusBar.X - 4.0, 18.0);

                // The list's bounds, at the list region.
                ElementBounds insetBounds = CreateListBounds(frame.List.Width, frame.List.Height, out clipBounds, out listBounds);
                insetBounds.fixedX = frame.List.X;
                insetBounds.fixedY = NativeTop + frame.List.Y;

                ElementBounds bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
                bgBounds.BothSizing = ElementSizing.FitToChildren;

                GuiElementModCardTooltip tooltip = ModCellLayout.CardLayoutAvailable ? CreateTooltip() : null;

                SingleComposer?.Dispose();
                GuiComposer composer = capi.Gui.CreateCompo(ComposerName, ElementStdBounds.AutosizedMainDialog)
                    .AddShadedDialogBG(bgBounds)
                    .AddDialogTitleBar(Tr.T("Mod Profiles"), OnTitleBarClose)
                    .BeginChildElements(bgBounds);

                // Spans the whole content box, which is also what the fit-to-children background sizes itself around.
                composer.AddStaticElement(new GuiElementModManagerChrome(capi, At(new ModRect(0.0, 0.0, w, h)),
                    new[] { frame.Divider, new ModRect(frame.StatusBar.X, frame.StatusBar.Y, frame.StatusBar.Width, 1.0) }), GuiElementModManagerChrome.ElementKey);

                composer.AddStaticText(Tr.T("Installed mods"), CairoFont.WhiteSmallishText(), At(new ModRect(0.0, 0.0, Math.Max(1.0, headerRects.Last().X - ModManagerLayoutRules.Gap), 28.0)));
                for (int i = 0; i < header.Count; i++)
                {
                    composer.AddSmallButton(header[i].Label, header[i].OnClick, ButtonAt(headerRects[i]), EnumButtonStyle.Normal, header[i].Key);
                }

                composer.AddStaticText(ModManagerLayoutRules.ProfilesLabel,
                    CairoFont.WhiteDetailText().WithWeight(Cairo.FontWeight.Bold).WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, 0.75)),
                    At(side.GroupLabel));
                composer.AddInteractiveElement(new GuiElementProfileList(capi, At(side.Profiles), names, viewedIndex, appliedIndex, OnTabAction, TabScrollKey), TabsKey);

                int profileCount = names.Length;
                composer.AddSmallButton(ModManagerLayoutRules.NewProfileLabel, () =>
                {
                    // The "+" tab's action: clone the viewed profile and switch to it (deferred inside).
                    OnTabAction(profileCount, EnumMouseButton.Left);
                    return true;
                }, ButtonAt(side.NewProfile), EnumButtonStyle.Normal, NewProfileKey);

                if (side.Hint.Height > 0.0) composer.AddStaticText(hint, hintFont, At(side.Hint));
                composer.AddSmallButton(ApplyLabel, OnApplyProfile, ButtonAt(side.Apply), EnumButtonStyle.Normal, ModsScreenProfileUi.ApplyButtonKey);
                composer.AddSmallButton(ModManagerLayoutRules.ExportProfileLabel, OnExportProfile, ButtonAt(side.Export), EnumButtonStyle.Normal, ProfileShareUi.ExportButtonKey);

                // Toolbar, chips, notices.
                ModToolbarLayout placed = new ModToolbarLayout
                {
                    Filter = Down(toolbar.Filter),
                    Sort = Down(toolbar.Sort),
                    Count = Down(toolbar.Count),
                    Bulk = Down(toolbar.Bulk)
                };
                toolbarShown = AddNativeToolbar(composer, placed);
                if (!toolbarShown && ResetListView()) cells = BuildCells();

                if (chips.Count > 0)
                {
                    composer.AddInteractiveElement(new GuiElementModChips(capi, At(frame.Chips), chips, chipWidths, chipFilter, OnChipPicked, ToolbarBlocked),
                        GuiElementModChips.ElementKey);
                }

                composer.AddDynamicText(notice, noticeFont, At(new ModRect(frame.Notices.X, frame.Notices.Y, frame.Notices.Width, 18.0)), NoticeKey);
                if (selfText != null)
                {
                    composer.AddStaticText(selfText, ModUpdateUi.SelfNoticeFont(),
                        At(new ModRect(frame.Notices.X, frame.Notices.Y + 18.0 + ModManagerLayoutRules.NoticeGap, frame.Notices.Width, selfHeight)), SelfNoticeKey);
                }

                composer
                    .AddInset(insetBounds)
                    .AddVerticalScrollbar(OnNewScrollbarValue, ElementStdBounds.VerticalScrollbar(insetBounds), ScrollbarKey)
                    .BeginClip(clipBounds)
                    .AddCellList(listBounds, CreateModCell, cells, ListKey)
                    .EndClip();

                GuiElementCellList<ModCellEntry> cellList = composer.GetCellList<ModCellEntry>(ListKey);
                if (cellList != null) cellList.unscaledCellSpacing = (int)ModManagerLayoutRules.RowGap;

                if (tooltip != null) composer.AddInteractiveElement(tooltip, GuiElementModCardTooltip.ElementKey);

                composer.AddDynamicText("", CairoFont.WhiteDetailText().WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, 0.75)), At(statusLine), StatusBarKey);
                composer.AddSmallButton(CloseLabel, OnCloseButton, ButtonAt(closeRect));

                composer.EndChildElements();

                // Last, outside the clip, bounds detached: the three popups draw over the rows and take the last look at every
                // mouse event.
                GuiElementVersionMenu.AddTo(composer, VersionMenuKey);
                GuiElementVersionMenu.AddTo(composer, RowMenuKey);
                GuiElementRenamePanel.AddTo(composer, RenamePanelKey);

                SingleComposer = composer.Compose(focusFirstElement: false);
                NativeModManagerLayout.Mark(SingleComposer, true);

                listBounds.CalcWorldBounds();
                clipBounds.CalcWorldBounds();
                SingleComposer.GetScrollbar(ScrollbarKey).SetHeights((float)clipBounds.fixedHeight, (float)listBounds.fixedHeight);
                ModListScroll.Restore(SingleComposer, ScrollbarKey, clipBounds, listBounds, scroll);

                if (toolbarShown) ModListToolbar.AfterCompose(SingleComposer, filterText, focusFilter, setting => suppressFilterEvents = setting);
                RefreshToolbar();
                return true;
            }
            catch (Exception e)
            {
                // Before or after the old composer went: either way the classic compose that follows builds a fresh one.
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not lay the profiles dialog out as a mod manager; using the classic layout.");
                BetterModsModSystem.Logger?.Error(e);
                LeaveNativeLayout();
                toolbarShown = false;
                return false;
            }
        }

        private bool AddNativeToolbar(GuiComposer composer, ModToolbarLayout layout)
        {
            try
            {
                return ModListToolbar.AddAt(composer, layout, ModListView.SortLabel(sortMode), OnFilterChanged, OnSortClicked, OnBulkToggle, ToolbarBlocked) != null;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not add the mod list toolbar to the profiles dialog; the list stays unfiltered.");
                BetterModsModSystem.Logger?.Error(e);
                return false;
            }
        }

        /// <summary>A chip was picked (inside the composer's walk): the rows are reloaded through it on the next frame.</summary>
        private void OnChipPicked(ModListChip chip)
        {
            chipFilter = chip;
            capi.Event.EnqueueMainThreadTask(ReloadShownCells, "bettermods-dialog-modchip");
        }

        /// <summary>What the chips read for a row.</summary>
        private static ModChipFacts ChipFacts(ModVersionGroup group)
        {
            ModInfo info = group?.Selected?.Info;
            bool hasUpdate = group != null && ModUpdateService.OfferFor(group)?.TargetVersion != null;
            return new ModChipFacts(group != null && group.Enabled, hasUpdate, info?.Type == EnumModType.Code, info?.Type == EnumModType.Content);
        }

        /// <summary>The status bar line and the chip counts, over every row of the viewed profile. Never throws.</summary>
        private void RefreshNative()
        {
            try
            {
                if (!nativeLayout) return;

                GuiComposer composer = SingleComposer;
                if (composer == null) return;

                List<ModChipFacts> facts = groupsByModId.Values.Select(ChipFacts).ToList();
                if (composer.GetElement(GuiElementModChips.ElementKey) is GuiElementModChips chips) chips.SetCounts(ModListChips.Counts(facts));

                if (composer.GetElement(StatusBarKey) is GuiElementDynamicText line)
                {
                    string text = ModManagerLayoutRules.StatusText(facts.Count(f => f.Enabled), facts.Count, facts.Count(f => f.HasUpdate),
                        ModUpdateRules.DisplayLine(ProfileStore.ActiveProfile?.Name, 40));
                    line.SetNewText(ModCellLayout.Elide(text, line.Font, line.Bounds.InnerWidth));
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not refresh the profiles dialog status: {0}", e.Message);
            }
        }

        /// <summary>A content-box rect as bounds under the title bar.</summary>
        private static ElementBounds At(ModRect r) => ElementBounds.Fixed(r.X, NativeTop + r.Y, r.Width, r.Height);

        private static ModRect Down(ModRect r) => new ModRect(r.X, NativeTop + r.Y, r.Width, r.Height);

        private static ElementBounds ButtonAt(ModRect r) => MenuLayout.ButtonBoundsAt(Down(r));

        private static double LabelWidth(string text, double guiScale)
        {
            try
            {
                return CairoFont.SmallButtonText().GetTextExtents(text ?? "").Width / guiScale + 1.0;
            }
            catch (Exception)
            {
                return 10.0 * (text?.Length ?? 0);
            }
        }
    }
}
