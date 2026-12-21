using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BetterMods.Config;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Updates;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace BetterMods.Gui
{
    /// <summary>
    /// The native mod manager layout of the main-menu Mods screen (<see cref="ModManagerLayoutRules"/>): header row, profile
    /// sidebar, toolbar + filter chips + notices + list, status bar, compact rows. Used whenever the content box is large enough
    /// (<see cref="ModManagerLayoutRules.Fits"/>); otherwise <see cref="Decorate"/> keeps the classic arrangement.
    /// <para>
    /// Built from the same pieces as the classic layout - the same element keys and handlers (tabs, Apply Profile, Export / Import,
    /// the header buttons, the toolbar, the popups) - only placed differently, plus the chips, the status bar and the rows'
    /// overflow menu. Vanilla's own elements are MOVED, never removed: the inset, clip, list, cells and scrollbar take the list
    /// region; Reload Mods and Open Mods Folder go into the status bar. Everything is measured and laid out before the first
    /// mutation, so a plan that does not work out leaves the screen as vanilla built it and the classic layout takes over.
    /// </para>
    /// </summary>
    public static partial class ModsScreenProfileUi
    {
        /// <summary>The compact rows' overflow menu - a second <see cref="GuiElementVersionMenu"/>, opened from a row's "..." button.</summary>
        public const string RowMenuKey = "bettermods-rowmenu";

        public const string NewProfileButtonKey = "bettermods-newprofile";
        public const string StatusBarKey = "bettermods-statusbar";
        private const string ProfilesLabelKey = "bettermods-profileslabel";
        private const string ViewHintKey = "bettermods-viewhint";

        /// <summary>The selected filter chip. Session view state like the filter and sort; reset on a genuine (re)open.</summary>
        private static ModListChip chipFilter = ModListChip.All;

        /// <summary>The screen's current build uses the native layout (rows are compact, the chip applies).</summary>
        private static bool nativeLayout;

        /// <summary>Read by <c>GuiScreenMods.LoadModCells</c>'s postfix (through <see cref="ApplyListView"/>) to mark new rows.</summary>
        internal static bool NativeLayoutShown => nativeLayout;

        private static readonly AccessTools.FieldRef<GuiElementTextButton, GuiElementStaticText> ButtonLabelRef =
            GameFields.Ref<GuiElementTextButton, GuiElementStaticText>("normalText", "Reload Mods / Open Mods Folder keep vanilla's height");

        private sealed class HeaderButton
        {
            public string Label;
            public string Key;
            public ActionConsumable OnClick;
            public ModRect Rect;
        }

        /// <summary>
        /// Lays the screen out natively, or returns false having changed nothing (the caller then runs the classic layout). Throws
        /// only past the point of no return - <see cref="Decorate"/>'s catch puts the composer back together.
        /// </summary>
        private static bool TryDecorateNative(GuiScreenMods screen, GuiComposer composer, ElementBounds content, ElementBounds inset,
            ElementBounds clip, ElementBounds list, GuiElementScrollbar scrollbar)
        {
            // ---------------------------------------------------------------- plan (nothing is mutated here)

            double guiScale = RuntimeEnv.GUIScale;
            if (!(guiScale > 0.01)) guiScale = 1.0;

            double w = content.fixedWidth;
            double h = content.fixedHeight;
            if (!(w >= ModManagerLayoutRules.MinContentWidth)) return false;

            GuiElementCellList<ModCellEntry> cells;
            GuiElementTextButton reload;
            GuiElementTextButton openFolder;
            ModManagerFrame frame;
            ModSidebarLayout side;
            ModToolbarLayout toolbar;
            List<HeaderButton> header;
            string notice;
            double[] noticeColor;
            string selfText;
            double selfHeight;
            string status;
            double[] statusColor;
            ModRect statusRect;
            string hint;
            CairoFont hintFont;
            string[] names;
            int viewedIndex;
            int appliedIndex;
            List<ModListChip> chips;
            List<double> chipWidths;
            List<ModRect> footerRects;
            ModRect? diagnosticsRect;

            try
            {
                cells = composer.GetCellList<ModCellEntry>(CellListKey);
                reload = FindVanillaButton(composer, Lang.Get("Reload Mods"));
                openFolder = FindVanillaButton(composer, Lang.Get("Open Mods Folder"));
                if (cells == null) return false;

                double mainWidth = w - ModManagerLayoutRules.SidebarWidth - ModManagerLayoutRules.SidebarGap;

                // Notices: the one-line slot (read-only, a failed shortcut, a restart, another version applied), then BetterMods'
                // own restart notice (full, or short when the full one costs the list its minimum height).
                notice = NoticeLine(out noticeColor);
                SelfUpdateNotice selfNotice = SelfUpdate.Notice(inWorld: false);
                selfText = selfNotice?.Full;
                selfHeight = selfText != null ? ModUpdateUi.SelfNoticeHeight(selfText, mainWidth) : 0.0;
                if (!ModManagerLayoutRules.Fits(w, h, NoticesHeight(notice, selfText, selfHeight)) && selfNotice != null)
                {
                    selfText = selfNotice.Short;
                    selfHeight = ModUpdateUi.SelfNoticeHeight(selfText, mainWidth);
                }

                double noticesHeight = NoticesHeight(notice, selfText, selfHeight);
                if (!ModManagerLayoutRules.Fits(w, h, noticesHeight)) return false;

                double scrollbarWidth = scrollbar.Bounds.fixedWidth + 2.0 * scrollbar.Bounds.fixedPaddingX;
                frame = ModManagerLayoutRules.Compute(w, h, noticesHeight, scrollbarWidth);

                // Sidebar.
                List<ModProfile> profiles = ProfileStore.Profiles;
                string viewedId = ViewedProfileId;
                string appliedId = ProfileStore.ActiveProfile?.Id;
                names = profiles.Select(p => p.Name ?? "").ToArray();
                viewedIndex = profiles.FindIndex(p => p.Id == viewedId);
                appliedIndex = profiles.FindIndex(p => p.Id == appliedId);

                hint = ModManagerLayoutRules.ViewingHint(viewedId != null && viewedId == appliedId, viewedIndex >= 0 ? ModUpdateRules.DisplayLine(names[viewedIndex], 40) : null);
                hintFont = CairoFont.WhiteDetailText().WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, 0.7));
                double hintHeight = Math.Ceiling(new TextDrawUtil().GetMultilineTextHeight(hintFont, hint, GuiElement.scaled(ModManagerLayoutRules.SidebarWidth)) / guiScale);
                side = ModManagerLayoutRules.Sidebar(frame.Sidebar, names.Length, hintHeight);
                if (side.Profiles.Height < ModManagerLayoutRules.ProfileItemHeight) return false;

                // Header: Find New Mods rightmost, then the update button, queued installs and Other configs leftwards - each only
                // while it clears the heading. The status line takes what is left between the heading and the buttons.
                status = ModUpdateUi.HeaderStatus(GroupsByModId.Values, selfNotice, out statusColor, out string updateLabel, out bool installs);
                UpdateButtonInstalls = installs;
                header = HeaderButtons(screen, updateLabel, installs);
                IReadOnlyList<ModRect> headerRects = ModManagerLayoutRules.PackRight(frame.Header,
                    header.Select(b => ModManagerLayoutRules.ButtonWidth(LabelWidth(b.Label, guiScale))).ToList(),
                    ModManagerLayoutRules.ButtonGap, ModManagerLayoutRules.ControlHeight);

                double headingRight = CairoFont.WhiteSmallishText().GetTextExtents(Lang.Get("Installed mods")).XAdvance / guiScale + ModManagerLayoutRules.Gap;
                int keep = 0;
                for (int i = 0; i < header.Count; i++)
                {
                    if (i > 0 && headerRects[i].X < headingRight) break;
                    header[i].Rect = headerRects[i];
                    keep = i + 1;
                }

                header.RemoveRange(keep, header.Count - keep);

                double statusLeft = headingRight + ModManagerLayoutRules.Gap;
                double statusRight = (header.Count > 0 ? header[header.Count - 1].Rect.X : frame.Header.Right) - ModManagerLayoutRules.Gap;
                statusRect = new ModRect(statusLeft, frame.Header.Y + (frame.Header.Height - 18.0) / 2.0, statusRight - statusLeft, 18.0);
                if (string.IsNullOrEmpty(status) || statusRect.Width < MinStatusWidth) status = null;

                // Toolbar.
                toolbar = ModManagerLayoutRules.Toolbar(frame.Toolbar, ModListToolbar.SortButtonWidth(guiScale));

                // Chips, each sized for the widest count this list can show, as many whole chips as fit.
                CairoFont chipFont = GuiElementModChips.Font();
                int widest = ModListChips.WidestCount(AllEntries.Count);
                List<double> widths = ModListChips.All
                    .Select(c => ModManagerLayoutRules.ChipWidth(chipFont.GetTextExtents(ModListChips.Text(c, widest)).XAdvance / guiScale))
                    .ToList();
                int fit = ModManagerLayoutRules.ChipsThatFit(widths, frame.Chips.Width);
                chips = ModListChips.All.Take(fit).ToList();
                chipWidths = widths.Take(fit).ToList();

                // Status bar: vanilla's two buttons at the right, under the rule.
                ModRect barRow = new ModRect(frame.StatusBar.X, frame.StatusBar.Y + 2.0, frame.StatusBar.Width, frame.StatusBar.Height - 2.0);
                List<double> footerWidths = new List<double>();
                if (reload != null) footerWidths.Add(ModManagerLayoutRules.ButtonWidth(LabelWidth(reload.Text, guiScale)));
                if (openFolder != null) footerWidths.Add(ModManagerLayoutRules.ButtonWidth(LabelWidth(openFolder.Text, guiScale)));
                footerRects = ModManagerLayoutRules.PackRight(barRow, footerWidths, ModManagerLayoutRules.StatusButtonGap, ModManagerLayoutRules.StatusButtonHeight).ToList();

                // BetterMods' Diagnostics joins them on the left, a utility button like those two - only while the
                // status line keeps its minimum width (at the native layout's minimum width it always does).
                diagnosticsRect = null;
                double diagnosticsWidth = ModManagerLayoutRules.ButtonWidth(LabelWidth(Diagnostics.DiagnosticsEntryRules.ButtonLabel, guiScale));
                double footerLeftNow = footerRects.Count > 0 ? footerRects.Min(r => r.X) : barRow.Right;
                double diagnosticsX = footerLeftNow - (footerRects.Count > 0 ? ModManagerLayoutRules.StatusButtonGap : 0.0) - diagnosticsWidth;
                if (diagnosticsX - ModManagerLayoutRules.Gap - (barRow.X + 4.0) >= MinStatusWidth)
                {
                    diagnosticsRect = new ModRect(diagnosticsX, barRow.Y + (barRow.Height - ModManagerLayoutRules.StatusButtonHeight) / 2.0,
                        diagnosticsWidth, ModManagerLayoutRules.StatusButtonHeight);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not plan the mod manager layout; using the classic one: " + e.Message);
                return false;
            }

            // ---------------------------------------------------------------- execute

            // Cells built for the classic layout (a resize into this one) were constructed for it - re-created below.
            bool wasClassic = !nativeLayout;

            nativeLayout = true;
            NativeModManagerLayout.SetMenuActive(true);
            NativeModManagerLayout.Mark(composer, true);
            ModCellLayout.SetCompactRows(AllEntries, true);

            // The list region: inset, clip, list and every created cell follow by the same deltas (their nested paddings stay),
            // the scrollbar is placed outright (VerticalScrollbar baked the inset's old edge into its offset).
            double dw = frame.List.Width - inset.fixedWidth;
            double dh = frame.List.Height - inset.fixedHeight;
            inset.fixedX = frame.List.X;
            inset.fixedY = frame.List.Y;
            inset.fixedWidth = frame.List.Width;
            inset.fixedHeight = frame.List.Height;
            clip.fixedWidth += dw;
            clip.fixedHeight += dh;
            list.fixedWidth += dw;
            cells.unscaledCellSpacing = (int)ModManagerLayoutRules.RowGap;
            foreach (IGuiElementCell cell in cells.elementCells)
            {
                if (cell?.Bounds != null) cell.Bounds.fixedWidth += dw;
            }

            ElementBounds sb = scrollbar.Bounds;
            sb.fixedOffsetX = frame.Scrollbar.X;
            sb.fixedOffsetY = frame.Scrollbar.Y;
            sb.fixedHeight = frame.Scrollbar.Height;

            List<ElementBounds> added = new List<ElementBounds>();

            // Add* is a no-op on an already composed composer, so reopen it first.
            composer.Composed = false;

            // Static chrome: the sidebar divider and the status bar's rule.
            ElementBounds chromeBounds = ElementBounds.Fixed(0.0, 0.0, w, h);
            composer.AddStaticElement(new GuiElementModManagerChrome(composer.Api, chromeBounds,
                new[] { frame.Divider, new ModRect(frame.StatusBar.X, frame.StatusBar.Y, frame.StatusBar.Width, 1.0) }), GuiElementModManagerChrome.ElementKey);
            added.Add(chromeBounds);

            // Sidebar.
            ElementBounds labelBounds = Fixed(side.GroupLabel);
            composer.AddStaticText(ModManagerLayoutRules.ProfilesLabel,
                CairoFont.WhiteDetailText().WithWeight(Cairo.FontWeight.Bold).WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, 0.75)),
                labelBounds, ProfilesLabelKey);
            added.Add(labelBounds);

            ElementBounds listBoundsSide = Fixed(side.Profiles);
            composer.AddInteractiveElement(new GuiElementProfileList(composer.Api, listBoundsSide, names, viewedIndex, appliedIndex,
                (index, button) => OnTabAction(screen, index, button), TabScrollKey), TabsElementKey);
            added.Add(listBoundsSide);

            int profileCount = names.Length;
            ElementBounds newBounds = MenuLayout.ButtonBoundsAt(side.NewProfile);
            composer.AddSmallButton(ModManagerLayoutRules.NewProfileLabel, () =>
            {
                // The "+" tab's action: clone the viewed profile and switch to it (deferred inside).
                OnTabAction(screen, profileCount, EnumMouseButton.Left);
                return true;
            }, newBounds, EnumButtonStyle.Normal, NewProfileButtonKey);
            added.Add(newBounds);

            if (side.Hint.Height > 0.0)
            {
                ElementBounds hintBounds = Fixed(side.Hint);
                composer.AddStaticText(hint, hintFont, hintBounds, ViewHintKey);
                added.Add(hintBounds);
            }

            ElementBounds applyBounds = MenuLayout.ButtonBoundsAt(side.Apply);
            composer.AddSmallButton(ApplyButtonLabel, () => OnApplyProfile(screen), applyBounds, EnumButtonStyle.Normal, ApplyButtonKey);
            added.Add(applyBounds);

            List<ElementBounds> shareBounds = ProfileShareUi.AddMenuButtonsAt(screen, composer, side.Export, side.Import);
            added.AddRange(shareBounds);

            // Header.
            foreach (HeaderButton button in header)
            {
                ElementBounds bounds = MenuLayout.ButtonBoundsAt(button.Rect);
                composer.AddSmallButton(button.Label, button.OnClick, bounds, EnumButtonStyle.Normal, button.Key);
                added.Add(bounds);
            }

            if (status != null)
            {
                CairoFont font = CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Right);
                if (statusColor != null) font.WithColor(statusColor);

                string line = ModCellLayout.Elide(ModUpdateRules.DisplayLine(status, 200), font, GuiElement.scaled(statusRect.Width));
                ElementBounds statusBounds = Fixed(statusRect);
                composer.AddStaticText(line, font, statusBounds, UpdateStatusKey);
                added.Add(statusBounds);
            }

            // Toolbar, chips, notices.
            List<ElementBounds> toolbarBounds = AddNativeToolbar(screen, composer, toolbar);
            toolbarShown = toolbarBounds != null;
            if (toolbarBounds != null) added.AddRange(toolbarBounds);

            // A chip that did not fit cannot be left filtering: nothing would show it.
            bool chipDropped = !chips.Contains(chipFilter);
            if (chipDropped) chipFilter = ModListChip.All;

            if (chips.Count > 0)
            {
                ElementBounds chipBounds = Fixed(new ModRect(frame.Chips.X, frame.Chips.Y, frame.Chips.Width, frame.Chips.Height));
                composer.AddInteractiveElement(new GuiElementModChips(composer.Api, chipBounds, chips, chipWidths,
                    chipFilter,
                    chip => OnChipPicked(screen, chip),
                    () => !screen.IsOpened || PopupOpen(screen)), GuiElementModChips.ElementKey);
                added.Add(chipBounds);
            }

            double noticeY = frame.Notices.Y;
            if (notice != null)
            {
                ElementBounds noticeBounds = Fixed(new ModRect(frame.Notices.X, noticeY, frame.Notices.Width, 18.0));
                composer.AddStaticText(notice, CairoFont.WhiteDetailText().WithColor(noticeColor), noticeBounds, NoticeKey);
                added.Add(noticeBounds);
                noticeY += 18.0 + ModManagerLayoutRules.NoticeGap;
            }

            if (selfText != null)
            {
                ElementBounds selfBounds = Fixed(new ModRect(frame.Notices.X, noticeY, frame.Notices.Width, selfHeight));
                composer.AddStaticText(selfText, ModUpdateUi.SelfNoticeFont(), selfBounds, SelfNoticeKey);
                added.Add(selfBounds);
            }

            // Status bar: the line at the left, Diagnostics and vanilla's buttons at the right.
            double footerLeft = footerRects.Count > 0 ? footerRects.Min(r => r.X) : frame.StatusBar.Right;
            if (diagnosticsRect.HasValue)
            {
                ElementBounds diagnosticsBounds = MenuLayout.ButtonBoundsAt(diagnosticsRect.Value);
                ElementBounds diagnosticsHover = MenuLayout.ButtonBoundsAt(diagnosticsRect.Value);
                AddDiagnosticsButton(screen, composer, diagnosticsBounds, diagnosticsHover);
                added.Add(diagnosticsBounds);
                added.Add(diagnosticsHover);
                footerLeft = Math.Min(footerLeft, diagnosticsRect.Value.X);
            }

            ModRect statusLine = new ModRect(frame.StatusBar.X + 4.0, frame.StatusBar.Y + 2.0 + (frame.StatusBar.Height - 2.0 - 18.0) / 2.0,
                footerLeft - ModManagerLayoutRules.Gap - frame.StatusBar.X - 4.0, 18.0);
            ElementBounds statusBarBounds = Fixed(statusLine);
            composer.AddInteractiveElement(new GuiElementDynamicText(composer.Api, "",
                CairoFont.WhiteDetailText().WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, 0.75)), statusBarBounds), StatusBarKey);
            added.Add(statusBarBounds);

            int footer = 0;
            if (reload != null) PlaceVanillaButton(reload, footerRects[footer++]);
            if (openFolder != null) PlaceVanillaButton(openFolder, footerRects[footer]);

            // The cards' hover tooltip, then the popups - which must stay the last elements offered a mouse event.
            ElementBounds tooltipBounds = AddCardTooltip(screen, composer, clip);
            if (tooltipBounds != null) added.Add(tooltipBounds);

            Func<double> clearOfSidebar = () => MenuLayout.ClearLeftPx(screen);
            GuiElementVersionMenu.AddTo(composer, VersionMenuKey).LeftLimit = clearOfSidebar;
            GuiElementVersionMenu.AddTo(composer, RowMenuKey).LeftLimit = clearOfSidebar;
            GuiElementRenamePanel.AddTo(composer, RenamePanelKey).LeftLimit = clearOfSidebar;

            composer.OnComposed += () => MenuLayout.Centre(screen, composer);

            foreach (ElementBounds bounds in added) ReParent(composer, bounds, content);

            composer.Bounds.MarkDirtyRecursive();
            composer.Bounds.CalcWorldBounds();
            composer.Compose(focusFirstElement: false);
            if (shareBounds.Count > 0) ProfileShareUi.AfterCompose(composer);

            if (toolbarShown)
            {
                bool focus = focusFilterOnce;
                focusFilterOnce = false;
                ModListToolbar.AfterCompose(composer, filterText, focus, setting => suppressFilterEvents = setting);
            }
            else if (ResetListViewIfActive() || chipDropped || wasClassic)
            {
                composer.GetCellList<ModCellEntry>(CellListKey)?.ReloadCells(ShownEntries());
            }

            if (toolbarShown && (chipDropped || wasClassic)) composer.GetCellList<ModCellEntry>(CellListKey)?.ReloadCells(ShownEntries());

            RefreshToolbar(screen);

            list.CalcWorldBounds();
            clip.CalcWorldBounds();
            scrollbar.SetHeights((float)clip.fixedHeight, (float)list.fixedHeight);
            return true;
        }

        /// <summary>
        /// Called when a build goes classic: no native marks, no compact rows, no chip. True when the previous build was native -
        /// the cells were then built (and constructed) as compact rows, perhaps through a chip, and the caller reloads them.
        /// </summary>
        private static bool LeaveNativeLayout(GuiComposer composer)
        {
            bool wasNative = nativeLayout;

            nativeLayout = false;
            chipFilter = ModListChip.All;
            NativeModManagerLayout.SetMenuActive(false);
            NativeModManagerLayout.Mark(composer, false);
            ModCellLayout.SetCompactRows(AllEntries, false);

            return wasNative;
        }

        /// <summary>The decoration failed: the classic state, and - on a composer that is already up - rows that match it. Never throws.</summary>
        private static void AbandonNativeLayout(GuiComposer composer)
        {
            try
            {
                bool wasNative = nativeLayout;
                LeaveNativeLayout(composer);

                if (wasNative && composer != null && composer.Composed)
                {
                    composer.GetCellList<ModCellEntry>(CellListKey)?.ReloadCells(ShownEntries());
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not leave the mod manager layout cleanly: " + e.Message);
            }
        }

        private static double NoticesHeight(string notice, string selfText, double selfHeight)
        {
            double height = 0.0;
            if (notice != null) height += 18.0;
            if (selfText != null) height += (height > 0.0 ? ModManagerLayoutRules.NoticeGap : 0.0) + selfHeight;
            return height;
        }

        /// <summary>The one-line notice and its colour, most severe first (the classic layout's tab-row slot says the same).</summary>
        private static string NoticeLine(out double[] color)
        {
            bool readOnly = ProfileStore.PersistenceSuspended;
            string shortcutFailed = Startup.StartupOffer.LastError != null ? ShortcutFailedNotice : null;
            string notice = readOnly ? ReadOnlyNotice : shortcutFailed ?? RestartNotice() ?? OtherVersionAppliedNotice();
            color = readOnly || shortcutFailed != null ? GuiStyle.ErrorTextColor : GuiStyle.WarningTextColor;
            return notice;
        }

        private static List<HeaderButton> HeaderButtons(GuiScreenMods screen, string updateLabel, bool installs)
        {
            List<HeaderButton> buttons = new List<HeaderButton>
            {
                new HeaderButton { Label = ModManagerLayoutRules.FindNewModsLabel, Key = BrowseButtonKey, OnClick = () => OnBrowseOnline(screen) }
            };

            if (updateLabel != null)
            {
                buttons.Add(new HeaderButton { Label = updateLabel, Key = UpdateButtonKey, OnClick = () => OnUpdateButton(screen, installs) });
            }

            int queued = ModInstallQueue.Count;
            if (queued > 0)
            {
                buttons.Add(new HeaderButton { Label = Tr.N(queued, "Install {0} queued", "Install {0} queued"), Key = QueuedInstallButtonKey, OnClick = () => OnInstallQueued(screen) });
            }

            ConfigFileGroup otherConfigs = ConfigCatalogCache.OtherGroup;
            if (otherConfigs != null)
            {
                buttons.Add(new HeaderButton
                {
                    Label = OtherConfigsLabel,
                    Key = OtherConfigsButtonKey,
                    OnClick = () =>
                    {
                        OpenConfigEditor(screen, otherConfigs);
                        return true;
                    }
                });
            }

            return buttons;
        }

        private static List<ElementBounds> AddNativeToolbar(GuiScreenMods screen, GuiComposer composer, ModToolbarLayout layout)
        {
            try
            {
                return ModListToolbar.AddAt(
                    composer, layout,
                    ModListView.SortLabel(sortMode),
                    text => OnFilterChanged(screen, text),
                    () => OnSortClicked(screen),
                    () => OnBulkToggle(screen),
                    () => !screen.IsOpened || PopupOpen(screen));
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not add the mod list toolbar; the list stays unfiltered.");
                BetterModsModSystem.Logger?.Error(e);
                return null;
            }
        }

        /// <summary>A chip was picked (inside the composer's walk): the rows are reloaded through it on the next frame.</summary>
        private static void OnChipPicked(GuiScreenMods screen, ModListChip chip)
        {
            chipFilter = chip;

            ICoreClientAPI api = screen?.ElementComposer?.Api;
            if (api == null) return;

            api.Event.EnqueueMainThreadTask(() => ReloadShownCells(screen), "bettermods-modchip");
        }

        /// <summary>What the chips read for a row: its switch in the viewed profile, an update on offer, the mod type.</summary>
        private static ModChipFacts ChipFacts(ModCellEntry entry)
        {
            ModInfo info = entry?.Mod?.Info;
            ModVersionGroup group = GroupFor(entry?.Mod);
            bool hasUpdate = group != null && ModUpdateService.OfferFor(group)?.TargetVersion != null;

            return new ModChipFacts(entry != null && entry.Enabled, hasUpdate, info?.Type == EnumModType.Code, info?.Type == EnumModType.Content);
        }

        /// <summary>The status bar line and the chip counts, from every row (not only the shown ones). Never throws.</summary>
        private static void RefreshNative(GuiScreenMods screen)
        {
            try
            {
                if (!nativeLayout) return;

                GuiComposer composer = screen?.ElementComposer;
                if (composer == null) return;

                List<ModChipFacts> facts = AllEntries.Select(ChipFacts).ToList();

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
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not refresh the mod manager status: " + e.Message);
            }
        }

        /// <summary>
        /// A compact row's "..." button: drops the row menu - the card's framed buttons, essential first - out of it. Picking an
        /// entry runs that button's own action, exactly as a click on the classic card's button would. Runs from the row's
        /// left-click delegate; nothing here rebuilds.
        /// </summary>
        internal static void OpenRowMenu(GuiScreenMods screen, GuiElementModCell cell)
        {
            GuiComposer composer = screen?.ElementComposer;
            if (composer?.GetElement(RowMenuKey) is GuiElementVersionMenu menu) OpenRowMenu(composer, menu, cell);
        }

        /// <summary>The row menu, for either surface (the in-game dialog has its own composer and key).</summary>
        internal static bool OpenRowMenu(GuiComposer composer, GuiElementVersionMenu menu, GuiElementModCell cell)
        {
            if (composer == null || menu == null || cell?.cell == null) return false;

            IReadOnlyList<ModCardButton> buttons = ModCard.MenuButtons(cell.cell);
            if (buttons.Count == 0) return false;

            VersionMenuContent content = new VersionMenuContent
            {
                Entries = buttons.Select(b => new VersionMenuEntry
                {
                    Text = b.Label,
                    Clickable = b.Clickable,
                    Muted = !b.Clickable,
                    Hint = b.Style == ModCardButtonStyle.WarningButton ? "!" : null,
                    HintIsWarning = b.Style == ModCardButtonStyle.WarningButton
                }).ToArray(),
                SelectedIndex = -1
            };

            bool opened = menu.OpenFor(cell, () => content, index =>
            {
                ModCardButton button = index >= 0 && index < buttons.Count ? buttons[index] : null;
                if (button == null || !button.Clickable) return VersionMenuPick.KeepOpen;

                if (button.Kind == ModCardActionKind.PurgeVersions)
                {
                    BetterModsModSystem.Logger?.Notification("[BetterMods] Purge: picked from the row menu (entry " + (index + 1) + " of " + buttons.Count + ").");
                }

                try
                {
                    button.OnClick();
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] A mod card action failed (" + button.Kind + ").");
                    BetterModsModSystem.Logger?.Error(e);
                }

                return VersionMenuPick.Close;
            }, null, ModCellLayout.TryGetMenuZone);
            if (!opened) return false;

            composer.FocusElement(menu.TabIndex);
            composer.Api?.Gui.PlaySound("menubutton");
            return true;
        }

        // ---------------------------------------------------------------- helpers

        private static ElementBounds Fixed(ModRect r) => ElementBounds.Fixed(EnumDialogArea.LeftTop, r.X, r.Y, r.Width, r.Height);

        /// <summary>A small button label's width, unscaled, the way <c>GuiElementTextButton</c> sizes itself (ink width / scale + 1).</summary>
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

        /// <summary>One of vanilla's key-less buttons, found by its label in the composer's element table; null when absent.</summary>
        private static GuiElementTextButton FindVanillaButton(GuiComposer composer, string label)
        {
            try
            {
                FieldInfo field = AccessTools.Field(typeof(GuiComposer), "interactiveElements");
                if (!(field?.GetValue(composer) is IDictionary dict)) return null;

                foreach (object value in dict.Values)
                {
                    if (value is GuiElementTextButton button && button.GetType() == typeof(GuiElementTextButton)
                        && button.Visible && string.Equals(button.Text, label, StringComparison.Ordinal))
                    {
                        return button;
                    }
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not find vanilla's \"" + label + "\" button: " + e.Message);
            }

            return null;
        }

        /// <summary>
        /// Moves one of vanilla's buttons to <paramref name="rect"/> (unscaled, content-box coordinates): left-top aligned with no
        /// leftover alignment offset (a LeftTop alignment also zeroes the margin its RightFixed one left behind). The label box the
        /// button copies its size from in <c>BeforeCalcBounds</c> is resized too when it can be reached; otherwise the button keeps
        /// vanilla's size and is only moved.
        /// </summary>
        private static void PlaceVanillaButton(GuiElementTextButton button, ModRect rect)
        {
            const double padX = 6.0;
            const double padY = 2.0;

            ElementBounds b = button.Bounds;
            b.Alignment = EnumDialogArea.LeftTop;
            b.fixedOffsetX = 0.0;
            b.fixedOffsetY = 0.0;
            b.fixedX = rect.X;

            GuiElementStaticText label = ButtonLabelRef != null ? ButtonLabelRef(button) : null;
            if (label?.Bounds == null)
            {
                // Vanilla's own size (30 + 2 * 2): centred on the rect's middle line instead.
                b.fixedY = rect.CentreY - (b.fixedHeight + 2.0 * b.fixedPaddingY) / 2.0;
                return;
            }

            b.fixedY = rect.Y;
            b.fixedPaddingX = padX;
            b.fixedPaddingY = padY;
            b.fixedWidth = Math.Max(1.0, rect.Width - 2.0 * padX);
            b.fixedHeight = Math.Max(1.0, rect.Height - 2.0 * padY);

            label.Bounds.fixedPaddingX = padX;
            label.Bounds.fixedPaddingY = padY;
            label.Bounds.fixedWidth = b.fixedWidth;
            label.Bounds.fixedHeight = b.fixedHeight;
        }
    }
}
