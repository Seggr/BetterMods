using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BetterMods.Config;
using BetterMods.Licensing;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Startup;
using BetterMods.Updates;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace BetterMods.Gui
{
    /// <summary>
    /// The in-game profile manager: profile tabs on top, the installed mod list with an on/off
    /// switch per mod below, Apply Profile and Close at the bottom.
    /// <para>
    /// This exists because the main-menu patch only takes effect once mod code has run, i.e. after
    /// the player has loaded a world at least once in this session - on a cold launch the menu is
    /// plain vanilla. The dialog is always available in-game and offers the same functionality.
    /// </para>
    /// <para>
    /// Viewing and applying are separate, exactly like the menu version: toggling a mod only edits
    /// the VIEWED profile's file entry, and only Apply Profile writes <c>ClientSettings</c>. In-game
    /// that write cannot affect the running world - it decides what loads next time.
    /// </para>
    /// </summary>
    public partial class GuiDialogModProfiles : GuiDialog
    {
        public const string HotkeyCode = "bettermodsprofiles";

        private const string ComposerName = "bettermods-profiles";
        private const string ListKey = "bettermods-modlist";
        private const string ScrollbarKey = "bettermods-scrollbar";
        private const string NoticeKey = "bettermods-notice";
        private const string SelfNoticeKey = "bettermods-selfnotice";

        // The tab strip, the version picker and the rename panel are the same three elements the
        // main-menu screen composes, so both surfaces address them by the one set of keys - and the
        // tab row is the same height on both. ModsScreenProfileUi owns them.
        private const string TabsKey = ModsScreenProfileUi.TabsElementKey;
        private const string VersionMenuKey = ModsScreenProfileUi.VersionMenuKey;
        private const string RenamePanelKey = ModsScreenProfileUi.RenamePanelKey;

        private const double TabRowHeight = ModsScreenProfileUi.TabRowHeight;

        /// <summary>Width the dialog wants for its mod list, unscaled, before the window is consulted.</summary>
        private const double PreferredListWidth = 700.0;

        /// <summary>Narrowest the mod list may be squeezed to, unscaled.</summary>
        private const double MinListWidth = 320.0;

        /// <summary>Which strip the tab element remembers its scroll position under.</summary>
        private const string TabScrollKey = "ingame";

        private static string DefaultNotice => Tr.T("Toggles edit this profile; BetterMods is shared by all. Apply Profile affects the next world."); // tr: one line, a second one overlaps the buttons; Apply Profile is the button's name; max 100

        private readonly List<ModContainer> installedMods = new List<ModContainer>();

        /// <summary>The groups behind the currently composed rows, one per row, keyed by mod id.</summary>
        private readonly Dictionary<string, ModVersionGroup> groupsByModId =
            new Dictionary<string, ModVersionGroup>(StringComparer.OrdinalIgnoreCase);

        private ElementBounds listBounds;
        private ElementBounds clipBounds;

        private IAsset warningIcon;
        private bool warningIconResolved;

        private string viewedProfileId;

        /// <summary>What the last "Fix dependencies" did, for the notice line; null when there is nothing to say.</summary>
        private string fixSummary;
        private bool fixSummaryIsError;

        /// <summary><see cref="fixSummary"/> is showing a write problem, so the next change that works clears it.</summary>
        private bool showingWriteProblem;

        /// <summary>The player pressed Add Shortcut since this dialog opened: its outcome owns the notice line.</summary>
        private bool showShortcutResult;

        // The toolbar's view state (filter text, sort). This dialog's own, NOT shared with the main
        // menu screen: the two surfaces are never on screen together, each starts clean when it opens
        // (the screen in ResetListView, this dialog in OnGuiOpened), and sharing would tie the
        // in-game path to the screen's statics for nothing. Kept across recomposes while open.
        private string filterText = "";
        private ModListSort sortMode = ModListSort.Name;

        /// <summary>The toolbar made it onto the current composer; without it nothing may be filtered.</summary>
        private bool toolbarShown;

        private bool suppressFilterEvents;
        private bool filterReloadQueued;

        /// <summary>
        /// <c>GuiElementCellList.UnscaledCellHorPadding</c>'s default, which this dialog's list keeps.
        /// The master checkbox is placed before the list exists, so it cannot be read off it.
        /// </summary>
        private const double CellHorPadding = 7.0;

        public override string ToggleKeyCombinationCode => HotkeyCode;

        public override bool PrefersUngrabbedMouse => true;

        /// <summary>
        /// Above every ordinary dialog, below the escape menu.
        /// <para>
        /// <c>GuiManager</c> keeps the opened dialogs sorted by <c>DrawOrder</c> and renders them low
        /// to high; focusing a dialog only moves it to the front of ITS OWN draw-order group
        /// (<c>GuiManager.RequestFocus</c>). At the default 0.1 this dialog therefore always rendered
        /// behind the inventories, the handbook, barrels, firepits, waypoint editors and every other
        /// 0.2 dialog, focused or not. Verified on 1.23 (API + live VSSurvivalMod/VSEssentials IL):
        /// the highest ordinary value is 0.2, the world map is 0.11, the escape menu is 0.89, the
        /// held-item cursor (<c>HudMouseTools</c>) 0.9, the auction dialogs 1.0, and
        /// <c>GuiDialogConfirm</c> 2.0 - so the core-mod confirmation this dialog opens still lands on
        /// top of it. <c>RegisterDialog</c> also sorts by draw order within an input-order group, so
        /// this dialog is offered the mouse before the 0.2 dialogs it now draws over.
        /// </para>
        /// </summary>
        public override double DrawOrder => 0.25;

        /// <summary>
        /// Depth budget for this dialog, up from the default 150.
        /// <para>
        /// <c>GuiManager.OnRenderFrameGUI</c> translates z by each dialog's <c>ZSize</c> after drawing
        /// it, so the next dialog up starts that far in front. The version picker draws at z 310/315
        /// inside this dialog; with 150, a dialog stacked above this one (its background at
        /// 150 + 50) would sit BEHIND the open picker and the picker would show through it. 400
        /// clears 315 with room for a stacked dialog's own low-z draws.
        /// </para>
        /// </summary>
        public override float ZSize => 400f;

        public GuiDialogModProfiles(ICoreClientAPI capi)
            : base(capi)
        {
        }

        /// <summary>
        /// Id of the profile currently being viewed/edited. Self-heals to the active profile when it
        /// is unset or names a profile that no longer exists.
        /// </summary>
        private string ViewedProfileId
        {
            get
            {
                // A profile for another game version is never shown here (ProfileStore.Profiles).
                if (viewedProfileId != null && ProfileStore.IsVisibleProfile(viewedProfileId)) return viewedProfileId;

                viewedProfileId = ProfileStore.ActiveProfile?.Id;
                return viewedProfileId;
            }
        }

        public override void OnGuiOpened()
        {
            // A mod installed or enabled from in-game writes ClientSettings directly
            // (ModDbUtil.MaybeEnableMod), and the four points that fold such a change into the active
            // profile all sit on the menu / world-start path - none of them covers a dialog opened
            // afterwards. Without this the rows would render from the profile and show it as off.
            try
            {
                ProfileStore.ReconcileActiveFromClientSettings();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not reconcile the active profile on opening the dialog.");
                BetterModsModSystem.Logger?.Error(e);
            }

            // A genuine open is never mid-click, so it is the safe place to clear a gate whose
            // mouse-up went somewhere else entirely. See PopupClickGate.
            PopupClickGate.Release();

            // Markers only: installing happens on the main-menu screen. The check itself is the
            // session's one check - already answered if the menu screen was opened before this world,
            // started here otherwise (a cold launch without the startup hook has a vanilla menu).
            try
            {
                ModUpdateService.Changed -= OnUpdatesChanged;
                ModUpdateService.Changed += OnUpdatesChanged;
                ModUpdateService.EnsureChecked();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not start the mod update check: {0}", e.Message);
            }

            // Opening always lands on the active profile, matching the main-menu screen.
            viewedProfileId = ProfileStore.ActiveProfile?.Id;
            fixSummary = null;
            showingWriteProblem = false;
            showShortcutResult = false;

            // Every open starts with the whole list, in name order.
            filterText = "";
            sortMode = ModListSort.Name;
            chipFilter = ModListChip.All;

            RefreshInstalledMods();

            // Every open starts centred. The title bar's "Movable" mode stores a position under the
            // composer name and re-applies it on every compose (GuiElementDialogTitleBar
            // .SetUpMovableState), which would otherwise pin the dialog wherever it was last dragged -
            // part off-screen after a resize or a GUI-scale change. Cleared on OPEN only: a recompose
            // while open (tab switch, version pick) keeps a position dragged this session.
            try
            {
                capi.Gui.SetDialogPosition(ComposerName, null);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not reset the profiles dialog position: {0}", e.Message);
            }

            // A fresh open, so no scroll to carry over - the dialog is not disposed when it closes,
            // and its old composer would otherwise still be holding the last session's position.
            Compose(preserveScroll: false);

            base.OnGuiOpened();
        }

        public override void OnGuiClosed()
        {
            ModUpdateService.Changed -= OnUpdatesChanged;
            base.OnGuiClosed();
        }

        /// <summary>
        /// The update check answered. Rows bake their markers into the cell textures, so the dialog is
        /// recomposed - unless a popup is open, which a recompose would close; the markers then show on
        /// the next recompose instead. Raised on the main thread, never from inside a mouse handler.
        /// </summary>
        private void OnUpdatesChanged()
        {
            if (!IsOpened()) return;

            if (PopupOpen()) return;

            RecomposeDeferred();
        }

        // ---------------------------------------------------------------- composition

        private void RefreshInstalledMods()
        {
            installedMods.Clear();

            try
            {
                installedMods.AddRange(InstalledModScanner.Scan(capi));
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not build the installed mod list.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>
        /// (Re)builds the whole dialog. Every refresh trigger - tab switch, new profile, rename,
        /// version pick - goes through here, because the version label and the on/off state are
        /// baked into each cell's texture. <paramref name="preserveScroll"/> is what keeps the row
        /// the player just clicked where it was instead of snapping the list back to the top.
        /// </summary>
        private void Compose(bool preserveScroll = true)
        {
            try
            {
                // Read before the old composer is disposed further down. A recompose that lands while
                // the player is typing in the filter (an update check answering) hands the keyboard
                // back to the new box.
                float scroll = preserveScroll ? ModListScroll.Capture(SingleComposer, ScrollbarKey) : 0f;
                bool focusFilter = ModListToolbar.FilterHasFocus(SingleComposer);

                // Raised again below once the new composer actually carries the row.
                toolbarShown = false;

                // The native mod manager layout when the screen is large enough for it; the classic one below otherwise.
                if (TryComposeNative(scroll, focusFilter)) return;
                LeaveNativeLayout();

                List<ModProfile> profiles = ProfileStore.Profiles;
                string viewedId = ViewedProfileId;

                string[] names = new string[profiles.Count + 1];
                int activeIndex = -1;
                for (int i = 0; i < profiles.Count; i++)
                {
                    names[i] = profiles[i].Name;
                    if (profiles[i].Id == viewedId) activeIndex = i;
                }
                names[profiles.Count] = "+";

                // RuntimeEnv.GUIScale is what GuiElement.scaled multiplies by (on 1.22 it equals
                // ClientSettings.GUIScale; 1.23 folds the display's DPI scale into it).
                double guiScale = RuntimeEnv.GUIScale;
                if (!(guiScale > 0.01)) guiScale = 1.0;

                // The height was already clamped against the window; the width was not, so at GUI
                // scale 2 a fixed 700 unscaled is 1400 real pixels and hangs off both sides of a
                // 1280-wide window, taking Apply Profile and Close off the edges with it.
                double listWidth = Math.Clamp(
                    (double)capi.Render.FrameWidth / guiScale - 2.0 * GuiStyle.ElementToDialogPadding - 40.0,
                    MinListWidth,
                    PreferredListWidth);

                // The toolbar row sits between the tabs and the list. Decided before anything is laid
                // out: only the horizontal geometry matters, and a row that cannot be shown costs no
                // height. Without it, no filter or sort may hide or move a row.
                double toolbarBoxX = ToolbarBoxX(listWidth);
                bool toolbarFits = toolbarBoxX > 0.0 && ModListToolbar.FitsWidth(0.0, toolbarBoxX, guiScale);
                if (!toolbarFits) ResetListView();
                double toolbarShift = toolbarFits ? ModListToolbar.RowShift : 0.0;

                // Built before the layout and the composer chain rather than inline in AddCellList,
                // because both notices below are derived from the groups this call publishes.
                List<ModCellEntry> cells = BuildCells();

                // BetterMods' own restart notice has a line of its own, so no other message - and no
                // SetNewText from Apply Profile - can replace it.
                string selfText = SelfUpdate.Notice(inWorld: true)?.Full;
                double selfHeight = selfText != null ? ModUpdateUi.SelfNoticeHeight(selfText, listWidth) : 0.0;
                double extraRows = toolbarShift + (selfText != null ? selfHeight + 4.0 : 0.0);

                // The list gives these rows their height, so the dialog as a whole stays the size it was.
                double listHeight = Math.Clamp(
                    (double)capi.Render.FrameHeight / guiScale - 260.0 - extraRows,
                    200.0 - extraRows,
                    520.0 - extraRows);

                ElementBounds tabBounds = ElementBounds.Fixed(0.0, 30.0, listWidth, TabRowHeight);
                double toolbarY = tabBounds.fixedY + tabBounds.fixedHeight + 4.0 + ModListToolbar.RowGap;
                ElementBounds insetBounds = CreateListBounds(listWidth, listHeight, out clipBounds, out listBounds)
                    .FixedUnder(tabBounds, 4.0 + toolbarShift);

                ElementBounds selfBounds = ElementBounds.Fixed(0.0, 0.0, listWidth, selfHeight).FixedUnder(insetBounds, 8.0);
                ElementBounds noticeBounds = ElementBounds.Fixed(0.0, 0.0, listWidth, 22.0);
                noticeBounds = selfText != null ? noticeBounds.FixedUnder(selfBounds, 4.0) : noticeBounds.FixedUnder(insetBounds, 8.0);
                ElementBounds buttonBounds = ElementBounds.FixedSize(60.0, 30.0).WithFixedPadding(10.0, 2.0).FixedUnder(noticeBounds, 6.0);

                ElementBounds bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
                bgBounds.BothSizing = ElementSizing.FitToChildren;

                GuiElementProfileTabs tabs = new GuiElementProfileTabs(capi, tabBounds, names, activeIndex, OnTabAction, TabScrollKey);
                GuiElementVersionMenu versionMenu = new GuiElementVersionMenu(capi, CairoFont.WhiteSmallText());

                // Built here rather than inline so nothing is constructed when the card is off.
                GuiElementModCardTooltip tooltip = ModCellLayout.CardLayoutAvailable ? CreateTooltip() : null;

                string notice = NoticeText(out CairoFont noticeFont);

                // Export sits right of Apply Profile, only where it clears the centred Browse button.
                // Import is main-menu only: it downloads, and the menu's mod list is what it reloads.
                string exportLabel = ExportLabelFor(listWidth, guiScale);
                double exportOffset = ProfileShareUi.ButtonWidth(ApplyLabel, guiScale) + ButtonGap;

                // The config files no installed mod claims, left of Close - only when there are some
                // and the label clears the centred Browse button (BuildCells, above, refreshed the list).
                string otherConfigsLabel = ConfigCatalogCache.OtherGroup != null ? OtherConfigsLabelFor(listWidth, guiScale) : null;
                double otherConfigsOffset = -(ProfileShareUi.ButtonWidth(CloseLabel, guiScale) + ButtonGap);

                SingleComposer?.Dispose();
                GuiComposer composer = capi.Gui.CreateCompo(ComposerName, ElementStdBounds.AutosizedMainDialog)
                    .AddShadedDialogBG(bgBounds)
                    .AddDialogTitleBar(Tr.T("Mod Profiles"), OnTitleBarClose)
                    .BeginChildElements(bgBounds)
                        .AddInteractiveElement(tabs, TabsKey);

                // Before the two popups, which must stay the last elements offered a mouse event: the
                // rename panel drops out of the tab strip straight over this row, and the row's
                // elements stand aside while a popup is open (see ModListToolbar).
                toolbarShown = toolbarFits && AddToolbar(composer, toolbarY, toolbarBoxX);
                if (!toolbarShown && ResetListView())
                {
                    // Built above for a toolbar that did not make it; no hidden rows without one.
                    cells = BuildCells();
                }

                composer
                        .AddInset(insetBounds)
                        .AddVerticalScrollbar(OnNewScrollbarValue, ElementStdBounds.VerticalScrollbar(insetBounds), ScrollbarKey)
                        .BeginClip(clipBounds)
                        .AddCellList(listBounds, CreateModCell, cells, ListKey)
                        .EndClip()
                        .AddIf(tooltip != null)
                            // The cards' hover tooltip; clipped by its own test against clipBounds,
                            // like vanilla's singleplayer tooltips. See GuiElementModCardTooltip.
                            .AddInteractiveElement(tooltip, GuiElementModCardTooltip.ElementKey)
                        .EndIf()
                        .AddIf(selfText != null)
                            .AddStaticText(selfText ?? "", ModUpdateUi.SelfNoticeFont(), selfBounds, SelfNoticeKey)
                        .EndIf()
                        .AddDynamicText(notice, noticeFont, noticeBounds, NoticeKey)
                        .AddSmallButton(ApplyLabel, OnApplyProfile, buttonBounds.FlatCopy().WithAlignment(EnumDialogArea.LeftFixed))
                        .AddIf(exportLabel != null)
                            .AddSmallButton(exportLabel ?? "", OnExportProfile,
                                buttonBounds.FlatCopy().WithAlignment(EnumDialogArea.LeftFixed).WithFixedAlignmentOffset(exportOffset, 0.0))
                        .EndIf()
                        .AddSmallButton(BrowseLabel, OnBrowseOnline, buttonBounds.FlatCopy().WithAlignment(EnumDialogArea.CenterFixed))
                        .AddIf(otherConfigsLabel != null)
                            .AddSmallButton(otherConfigsLabel ?? "", OnOtherConfigs,
                                buttonBounds.FlatCopy().WithAlignment(EnumDialogArea.RightFixed).WithFixedAlignmentOffset(otherConfigsOffset, 0.0))
                        .EndIf()
                        .AddSmallButton(CloseLabel, OnCloseButton, buttonBounds.FlatCopy().WithAlignment(EnumDialogArea.RightFixed))
                        // Added last and after EndClip: the picker draws over the rows, must not be
                        // scissored by the list, and must be the last element offered a mouse event.
                        .AddInteractiveElement(versionMenu, VersionMenuKey)
                    .EndChildElements();

                // Before Compose, so the FitToChildren dialog background never sizes itself around
                // a popup that positions itself in raw screen pixels.
                versionMenu.DetachBounds();

                // After everything else and after EndClip, same reasoning as the version picker: it
                // draws over the rows and takes the last look at every mouse event. AddTo detaches
                // its own bounds and those of the text field it hosts.
                GuiElementRenamePanel.AddTo(composer, RenamePanelKey);

                // No first-element focus: with the toolbar, the first focusable element is the filter
                // box, and an unasked-for focused text field would swallow every key the player
                // presses while the dialog is open. The box gets the keyboard back only when it had it.
                SingleComposer = composer.Compose(focusFirstElement: false);

                // Same tail as the vanilla mods screen: the cell list decides its own height, so the
                // scrollbar can only be sized once the bounds have been calculated.
                listBounds.CalcWorldBounds();
                clipBounds.CalcWorldBounds();
                SingleComposer.GetScrollbar(ScrollbarKey).SetHeights((float)clipBounds.fixedHeight, (float)listBounds.fixedHeight);

                // After SetHeights, never before: the restore is clamped against the heights it
                // just published, and the list may well be shorter than the one we measured.
                ModListScroll.Restore(SingleComposer, ScrollbarKey, clipBounds, listBounds, scroll);

                if (toolbarShown)
                {
                    ModListToolbar.AfterCompose(SingleComposer, filterText, focusFilter, setting => suppressFilterEvents = setting);
                    RefreshToolbar();
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not compose the mod profiles dialog.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>
        /// What the dialog's one notice line says, and in which colour. Reads the groups <see cref="BuildCells"/> published, so call
        /// it after that.
        /// </summary>
        private string NoticeText(out CairoFont noticeFont)
        {
            // Seven things the one notice line can say, most severe first. Read-only means
            // nothing the player does reaches the disk at all; the outcome of a "Fix dependencies"
            // the player just pressed is the direct answer to a click (it carries the restart
            // sentence when the fix left a resident mod at another version - the same
            // LoadedModVersions test, not a second one); a restart notice means the profile is fine
            // but the game cannot act on part of it until it is restarted; the update hint points
            // at the main-menu screen, the only place updates are installed from. Add Shortcut's
            // outcome is a direct answer to a click, like the fix summary; the startup hint is the
            // least important thing there is to say, so it only ever replaces the default line
            // (BuildCells, above, refreshed the shortcut state it reads).
            bool readOnly = ProfileStore.PersistenceSuspended;
            string shortcut = !showShortcutResult ? null
                : StartupOffer.LastError != null ? Tr.T("Add Shortcut failed: {0}", StartupOffer.LastError) // tr: Add Shortcut is the button's name
                : StartupOffer.LastSucceeded ? Tr.T("Created \"{0}\" on your desktop. Start the game from it to have profiles on the main menu.", DesktopShortcut.ShortcutName) // tr: one line, a second one overlaps the buttons; {0} is the shortcut's name; max 90
                : null;
            string restart = readOnly ? null : RestartNotice();
            string fix = readOnly || fixSummary == null
                ? null
                : fixSummary + (restart != null ? RestartSuffix() : "");
            string updates = readOnly || restart != null || fix != null ? null : ModUpdateUi.InGameHint(groupsByModId.Values);

            // Only where the card - and so the button and its tooltip the hint points at - is drawn.
            string hint = ModCellLayout.CardLayoutAvailable && StartupOffer.ShowHint ? StartupOffer.Hint : null;

            string notice = readOnly ? ModsScreenProfileUi.ReadOnlyNotice : shortcut ?? fix ?? restart ?? updates ?? hint ?? DefaultNotice;
            noticeFont =
                readOnly ? CairoFont.WhiteDetailText().WithColor(GuiStyle.ErrorTextColor)
                : shortcut != null ? CairoFont.WhiteDetailText().WithColor(StartupOffer.LastError != null ? GuiStyle.ErrorTextColor : GuiStyle.SuccessTextColor)
                : fix != null ? CairoFont.WhiteDetailText().WithColor(fixSummaryIsError || restart != null ? GuiStyle.WarningTextColor : GuiStyle.SuccessTextColor)
                : restart != null ? CairoFont.WhiteDetailText().WithColor(GuiStyle.WarningTextColor)
                : updates != null ? CairoFont.WhiteDetailText().WithColor(GuiStyle.SuccessTextColor)
                : CairoFont.WhiteDetailText();

            return notice;
        }

        /// <summary>
        /// One cell per installed MOD ID - every installed version of the same mod shares a row -
        /// switched on when the VIEWED profile does not disable all of them.
        /// Mirrors <c>GuiScreenMods.LoadModCells</c> minus the blocklist round trip: in-game the
        /// blocklist may not have been fetched, and <c>ModContainer.Error</c> already carries the
        /// verdict for everything the game itself loaded.
        /// </summary>
        private List<ModCellEntry> BuildCells()
        {
            groupsByModId.Clear();
            List<ModCellEntry> cells = new List<ModCellEntry>();

            // Every group is published before any card is dressed: a card's dependency state reads
            // the whole set.
            List<ModVersionGroup> groups = new List<ModVersionGroup>();
            foreach (ModVersionGroup group in ModGrouping.Build(installedMods, ViewedProfileId))
            {
                if (group.Selected?.Info == null) continue;

                groupsByModId[group.ModId] = group;
                groups.Add(group);
            }

            // The config list the cards' "Settings" buttons and "Other configs" read. Cheap unless the
            // installed mods or the ModConfig files changed since the last look; never throws.
            ConfigCatalogCache.Refresh(installedMods);

            ModCardActions actions = new ModCardActions
            {
                OpenPage = OpenModPage,
                FixDependencies = FixDependencies,
                AddShortcut = AddShortcut,
                CopySteamOptions = CopySteamOptions,
                OpenConfig = configs => GuiDialogConfigEditor.Open(capi, configs),
                CanDownload = false,
                Dependencies = DependencyFixService.BuildView(groups)
            };

            // groupsByModId keeps EVERY group - the restart line, the update hint and Apply Profile
            // read the whole profile - while cells are only made for the rows the filter and sort
            // show. A click carries an index into the cells that exist, so a filtered list routes
            // correctly (NOTES, "Cell index -> mod").
            foreach (ModVersionGroup group in ShownGroups(groups))
            {
                ModContainer mod = group.Selected;
                ModInfo info = mod.Info;

                CairoFont detailFont = CairoFont.WhiteDetailText().WithFontSize((float)GuiStyle.SmallFontSize);

                // Several installed versions, or a mod DB mod with releases to offer.
                bool hasMenu = VersionMenuSession.HasMenu(group);

                ModCellEntry entry = new ModCellEntry
                {
                    Title = info.Name + " (" + info.Type + ")",
                    // Elided, because the trigger box is sized around this string and an opaque box
                    // as wide as an exotic version string is a slab over the whole row.
                    RightTopText = hasMenu
                        ? ModCellLayout.ElideVersionLabel(group.VersionLabel, detailFont)
                        : group.VersionLabel,
                    RightTopOffY = 3f,
                    // The card shows only a load error on its face; everything else is in the
                    // tooltip ModCardContent builds. A vanilla row (no card on this build) keeps it all.
                    DetailText = ModCellLayout.CardLayoutAvailable ? LoadErrorLine(mod) : DetailTextFor(mod, info),
                    Enabled = group.Enabled,
                    Mod = mod,
                    DetailTextFont = detailFont
                };

                // Earns the row a drawn dropdown trigger around its version; a row with nothing to
                // pick keeps the plain label vanilla would have drawn.
                if (hasMenu) ModCellLayout.MarkVersionPicker(entry);

                // A compact row in the native layout, the classic card otherwise.
                ModCellLayout.SetCompactRow(entry, nativeLayout);

                // Same card as the menu screen, minus the Update buttons: nothing is installed in game,
                // and "Fix dependencies" only switches on what is already installed.
                ModCardContent.Apply(entry, group, actions);

                cells.Add(entry);
            }

            return cells;
        }

        /// <summary>
        /// <paramref name="groups"/> through the toolbar's filter and sort. Never throws: on any
        /// failure every group is shown, in its incoming order.
        /// </summary>
        private List<ModVersionGroup> ShownGroups(List<ModVersionGroup> groups)
        {
            try
            {
                List<ModListRow<ModVersionGroup>> rows = GroupRows(groups, sortMode == ModListSort.UpdatesFirst);
                List<ModVersionGroup> shown = ModListView.Apply(rows, filterText, sortMode).Select(row => row.Item).ToList();

                // The chips narrow what the filter and the sort returned (native layout only).
                return nativeLayout && chipFilter != ModListChip.All ? ModListChips.Apply(shown, ChipFacts, chipFilter) : shown;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not filter the mod list; showing every mod.");
                BetterModsModSystem.Logger?.Error(e);
                return new List<ModVersionGroup>(groups);
            }
        }

        /// <summary>The toolbar's view of <paramref name="groups"/>, as each row's own switch shows it.</summary>
        private static List<ModListRow<ModVersionGroup>> GroupRows(IEnumerable<ModVersionGroup> groups, bool withUpdates)
        {
            List<ModListRow<ModVersionGroup>> rows = new List<ModListRow<ModVersionGroup>>();
            if (groups == null) return rows;

            foreach (ModVersionGroup group in groups)
            {
                if (group != null) rows.Add(ModListToolbar.RowFor(group, group.Selected, group, group.Enabled, null, withUpdates));
            }

            return rows;
        }

        private static string DetailTextFor(ModContainer mod, ModInfo info)
        {
            StringBuilder text = new StringBuilder();

            if (info.Authors.Count > 0) text.AppendLine(string.Join(", ", info.Authors));
            if (!string.IsNullOrEmpty(info.Description)) text.AppendLine(info.Description);

            string error = LoadErrorLine(mod);
            if (error.Length > 0) text.AppendLine(error);

            return text.ToString().Trim();
        }

        private static string LoadErrorLine(ModContainer mod)
        {
            return mod?.Error.HasValue == true ? Tr.T("This mod could not be loaded ({0}).", mod.Error.Value) : "";
        }

        /// <summary>
        /// The cards' hover tooltip. Hidden while either popup is open, and while any ordinary dialog
        /// drawn above this one (a confirmation, the escape menu) is open: the tooltip draws at a z
        /// well past this dialog's depth budget, so it would otherwise show through them.
        /// </summary>
        private GuiElementModCardTooltip CreateTooltip()
        {
            return new GuiElementModCardTooltip(
                capi, ElementBounds.Fixed(0.0, 0.0, 1.0, 1.0), clipBounds,
                () => SingleComposer?.GetCellList<ModCellEntry>(ListKey),
                TooltipSuppressed);
        }

        private bool TooltipSuppressed()
        {
            if (!IsOpened()) return true;
            if (PopupOpen()) return true;

            List<GuiDialog> opened = capi.Gui.OpenedGuis;
            if (opened == null) return false;

            foreach (GuiDialog dialog in opened)
            {
                if (dialog == null || dialog == this || dialog.DialogType != EnumDialogType.Dialog) continue;
                if (dialog.DrawOrder > DrawOrder) return true;
            }

            return false;
        }

        /// <summary>
        /// A card's "Open mod page" button: the address is resolved (<see cref="ModPageLinks"/>), then,
        /// by <see cref="ModPageLinks.Classify"/>: a trusted host opens in the browser straight away; an
        /// untrusted one gets <see cref="GuiDialogOpenModPage"/> (Cancel / Always trust &lt;host&gt; /
        /// Open); anything else goes through the game's own <c>Gui.OpenLink</c> - vanilla's
        /// <c>GuiDialogConfirm</c>, as before. The callback is posted, so nothing here runs inside a
        /// mouse handler. Dropped if the dialog was closed by the time the address arrives.
        /// </summary>
        private void OpenModPage(string modId)
        {
            ModPageLinks.Open(modId, url =>
            {
                if (!IsOpened()) return;

                switch (ModPageLinks.Classify(url, out string host))
                {
                    case ModPageTrust.Trusted:
                        if (!ModPageLinks.OpenTrusted(url)) BetterModsModSystem.Logger?.Warning("[BetterMods] The mod page was not opened: {0}", url);
                        return;

                    case ModPageTrust.Untrusted:
                        new GuiDialogOpenModPage(capi, url, host).TryOpen();
                        return;

                    default:
                        capi.Gui.OpenLink(url);
                        return;
                }
            });
        }

        /// <summary>
        /// A card's "Fix dependencies", in game: switches on the newest installed versions that
        /// satisfy the mod's dependencies, transitively, in the VIEWED profile - the profile file only,
        /// like every toggle here. Anything that would need a download is reported as such (the main
        /// menu is the only place mods are installed from). Runs inline from the row's mouse-up; the
        /// recompose that shows the result is deferred.
        /// </summary>
        private void FixDependencies(ModVersionGroup group)
        {
            if (group == null) return;

            DependencyFixService.Start(group.ModId, ViewedProfileId, new DependencyFixSurface
            {
                Groups = profileId => ModGrouping.Build(InstalledModScanner.Scan(capi), profileId),
                CanDownload = false,
                Report = (text, isError) =>
                {
                    fixSummary = ModUpdateRules.DisplayLine(text.Local, 300);
                    fixSummaryIsError = isError;
                    showingWriteProblem = false;
                    RecomposeDeferred();
                }
            });

            capi.Gui.PlaySound("menubutton");
        }

        /// <summary>The group behind a composed row, or null if the row is not one of ours.</summary>
        private ModVersionGroup GroupFor(ModContainer mod)
        {
            string modId = InstalledModScanner.ModIdOf(mod);
            if (string.IsNullOrEmpty(modId)) return null;

            return groupsByModId.TryGetValue(modId, out ModVersionGroup group) ? group : null;
        }

        private IGuiElementCell CreateModCell(ModCellEntry cell, ElementBounds bounds)
        {
            GuiElementModCell element = new GuiElementModCell(capi, cell, bounds, WarningIcon())
            {
                On = cell.Enabled
            };

            // Vanilla leaves blocked mods unswitchable; a profile must not be able to re-enable one.
            if (cell.Mod?.Error != ModError.Blocked)
            {
                element.OnMouseDownOnCellRight = OnToggleCell;
            }

            // The left half is inert in vanilla (an empty stub on 1.22, not wired at all on 1.23), so it is
            // free real estate - toggling from anywhere on the row is friendlier with a mouse-look
            // cursor. It is also where the version area lives, which a blocked mod still needs, so
            // this half is wired up unconditionally and the handler re-checks the block.
            element.OnMouseDownOnCellLeft = OnToggleCell;

            return element;
        }

        /// <summary>The vanilla version-mismatch icon. Resolved once; null is tolerated by the cell.</summary>
        private IAsset WarningIcon()
        {
            if (warningIconResolved) return warningIcon;
            warningIconResolved = true;

            try
            {
                warningIcon = capi.Assets.Get(new AssetLocation("textures/icons/warning.svg"));
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not load the warning icon: {0}", e.Message);
                warningIcon = null;
            }

            return warningIcon;
        }

        // ---------------------------------------------------------------- list toolbar (filter, sort, bulk)

        /// <summary>The inset, clip and list bounds, as this dialog has always nested them.</summary>
        private static ElementBounds CreateListBounds(double width, double height, out ElementBounds clip, out ElementBounds list)
        {
            ElementBounds inset = ElementBounds.Fixed(0.0, 0.0, width, height);
            clip = inset.ForkContainingChild(3.0, 3.0, 3.0, 3.0);
            list = clip.ForkContainingChild(0.0, 0.0, 0.0, -3.0).WithFixedPadding(5.0);
            return inset;
        }

        /// <summary>
        /// Where the master checkbox goes, unscaled, in the dialog's content coordinates: over the
        /// cards' on/off column. Measured on a throwaway copy of the list's bounds - only their
        /// horizontal geometry counts, and the real ones are not sized until the toolbar is decided.
        /// Negative on failure, which leaves the dialog without a toolbar.
        /// </summary>
        private static double ToolbarBoxX(double listWidth)
        {
            try
            {
                ElementBounds inset = CreateListBounds(listWidth, 100.0, out ElementBounds clip, out ElementBounds list);
                return ModListToolbar.CardBoxX(inset, clip, list, CellHorPadding);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not place the mod list toolbar: {0}", e.Message);
                return -1.0;
            }
        }

        /// <summary>Adds the toolbar row to the open composer. False when it was not added. Never throws.</summary>
        private bool AddToolbar(GuiComposer composer, double y, double boxX)
        {
            try
            {
                List<ElementBounds> added = ModListToolbar.Add(
                    composer, 0.0, y, boxX, RuntimeEnv.GUIScale,
                    ModListView.SortLabel(sortMode),
                    OnFilterChanged,
                    OnSortClicked,
                    OnBulkToggle,
                    ToolbarBlocked);

                if (added == null) BetterModsModSystem.Logger?.Notification("[BetterMods] The mod profiles dialog is too narrow for its toolbar; it is left out.");
                return added != null;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not add the mod list toolbar to the profiles dialog; the list stays unfiltered.");
                BetterModsModSystem.Logger?.Error(e);
                return false;
            }
        }

        /// <summary>The toolbar stands aside while the dialog is closed or one of its popups is open.</summary>
        private bool ToolbarBlocked()
        {
            if (!IsOpened()) return true;
            return PopupOpen();
        }

        /// <summary>Clears the filter and the sort; true if either was in force.</summary>
        private bool ResetListView()
        {
            bool active = ModListView.IsFiltering(filterText) || sortMode != ModListSort.Name;
            filterText = "";
            sortMode = ModListSort.Name;
            return active;
        }

        /// <summary>The rows the cell list is showing right now, in list order, one per card.</summary>
        private List<ModListRow<GuiElementModCell>> VisibleRows()
        {
            List<ModListRow<GuiElementModCell>> rows = new List<ModListRow<GuiElementModCell>>();

            GuiElementCellList<ModCellEntry> list = SingleComposer?.GetCellList<ModCellEntry>(ListKey);
            if (list?.elementCells == null) return rows;

            foreach (IGuiElementCell element in list.elementCells)
            {
                if (!(element is GuiElementModCell cell) || cell.cell == null) continue;

                ModContainer mod = cell.cell.Mod;
                rows.Add(ModListToolbar.RowFor(cell, mod, GroupFor(mod), cell.cell.Enabled, cell.cell.Title, withUpdates: false));
            }

            return rows;
        }

        /// <summary>
        /// Puts the count line and the master checkbox in step with the rows: after a compose, a filter
        /// change, and a row's own switch. The count covers the whole viewed profile. No-op without a
        /// toolbar. Never throws.
        /// </summary>
        private void RefreshToolbar()
        {
            // The status bar and the chip counts (native layout), which follow every toggle too.
            RefreshNative();

            try
            {
                if (!toolbarShown) return;

                GuiComposer composer = SingleComposer;
                if (composer == null) return;

                List<ModListRow<ModVersionGroup>> all = GroupRows(groupsByModId.Values, withUpdates: false);
                List<ModListRow<GuiElementModCell>> visible = VisibleRows();

                string count = ModListView.CountText(all, visible.Count, ModListView.IsFiltering(filterText));
                ModListToolbar.Refresh(composer, count, ModListView.MasterState(visible), ModListView.CanToggle(visible));
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not refresh the profiles dialog toolbar: {0}", e.Message);
            }
        }

        /// <summary>
        /// The filter text moved. The cells are reloaded in place on the next frame - NOT a recompose,
        /// which would take the keyboard away from the box being typed in - and coalesced, so a burst of
        /// keys costs one reload.
        /// </summary>
        private void OnFilterChanged(string text)
        {
            if (suppressFilterEvents) return;

            string value = text ?? "";
            if (value == filterText) return;
            filterText = value;

            if (filterReloadQueued) return;
            filterReloadQueued = true;

            capi.Event.EnqueueMainThreadTask(() =>
            {
                filterReloadQueued = false;
                ReloadShownCells();
            }, "bettermods-dialog-modfilter");
        }

        /// <summary>
        /// Rebuilds the cells for the current filter and sort without touching the composer - the same
        /// <c>ReloadCells</c> + <c>SetHeights</c> tail the main menu screen runs - and goes back to the
        /// top of the list. Never throws.
        /// </summary>
        private void ReloadShownCells()
        {
            try
            {
                if (!IsOpened() || !toolbarShown) return;

                GuiComposer composer = SingleComposer;
                GuiElementCellList<ModCellEntry> list = composer?.GetCellList<ModCellEntry>(ListKey);
                GuiElementScrollbar scrollbar = composer?.GetScrollbar(ScrollbarKey);
                if (list == null || scrollbar == null || listBounds == null || clipBounds == null) return;

                // The picker (and the row menu) is anchored to a cell that is about to be disposed.
                (composer.GetElement(VersionMenuKey) as GuiElementVersionMenu)?.CloseMenu();
                (composer.GetElement(RowMenuKey) as GuiElementVersionMenu)?.CloseMenu();

                // Rebuilt from the profile rather than re-filtering the last build: a row switched
                // since then is drawn from what the profile now says.
                list.ReloadCells(BuildCells());

                listBounds.CalcWorldBounds();
                clipBounds.CalcWorldBounds();
                scrollbar.SetHeights((float)clipBounds.fixedHeight, (float)listBounds.fixedHeight);
                scrollbar.CurrentYPosition = 0f;
                scrollbar.TriggerChanged();

                RefreshToolbar();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not apply the mod list filter in the profiles dialog.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>
        /// The sort button: next mode, then a deferred recompose (the label is baked into the button)
        /// that lands back at the top of the list. A button handler, so nothing recomposes inline.
        /// </summary>
        private bool OnSortClicked()
        {
            try
            {
                sortMode = ModListView.NextSort(sortMode);
                capi.Event.EnqueueMainThreadTask(() => Compose(preserveScroll: false), "bettermods-recompose");
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] The mod list sort button failed.");
                BetterModsModSystem.Logger?.Error(e);
            }

            return true;
        }

        /// <summary>
        /// The master checkbox: every visible, unlocked row on - or off when they all already are - in
        /// the VIEWED profile, with one profile save and no confirmation. Locked rows (BetterMods, core
        /// mods, blocked mods) are never touched, so the core-mod confirmation a row click asks for has
        /// nothing to ask about. Like the row switch (<see cref="OnToggleCell"/>) it writes the profile
        /// file only: <c>ClientSettings</c> and the live mod status stay as they are until Apply
        /// Profile. Enabling picks each mod's <see cref="ModVersionGroup.SelectedKey"/>, the version its
        /// own switch would enable, so no version is swapped. Runs from the checkbox's mouse-up inside
        /// the composer's walk: the switches flip in place, and the recompose that redraws the rest
        /// (dependency marks) is deferred.
        /// </summary>
        private void OnBulkToggle()
        {
            try
            {
                string profileId = ViewedProfileId;
                if (profileId == null) return;

                List<ModListRow<GuiElementModCell>> visible = VisibleRows();
                bool enable = ModListView.ClickEnables(ModListView.MasterState(visible));

                List<ModListRow<GuiElementModCell>> changed = new List<ModListRow<GuiElementModCell>>();
                List<KeyValuePair<List<string>, string>> selections = ModListView.BulkSelections(visible, enable, changed);
                if (selections.Count == 0) return;

                // Unlocked rows always have a group (ModListToolbar.IsLockedForBulk), so this lines up with selections.
                List<ModVersionGroup> groups = changed.Select(row => GroupFor(row.Item.cell.Mod)).Where(group => group != null).ToList();
                if (groups.Count != changed.Count) return;

                if (enable && AskLicenses(LicensePromptKind.Enable, groups.Select(group => group.Selected).ToList())) return;

                bool applied = ModGrouping.SetEnabledMany(profileId, groups, enable, selections);
                ShowWriteProblem();
                if (!applied) return;

                foreach (ModListRow<GuiElementModCell> row in changed)
                {
                    // One choice can fail while the rest are saved; only rows whose choice holds move.
                    if (GroupFor(row.Item.cell.Mod)?.Enabled != enable) continue;

                    row.Item.On = enable;
                    row.Item.cell.Enabled = enable;
                }

                RefreshToolbar();
                RecomposeDeferred();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Switching every shown mod in the profiles dialog failed.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        // ---------------------------------------------------------------- handlers

        private void OnNewScrollbarValue(float value)
        {
            ElementBounds bounds = SingleComposer.GetCellList<ModCellEntry>(ListKey).Bounds;
            bounds.fixedY = 0f - value;
            bounds.CalcWorldBounds();
        }

        private void OnToggleCell(int cellIndex)
        {
            try
            {
                // The click that a popup swallowed landed on this row by accident.
                if (PopupClickGate.ClickConsumed) return;

                GuiElementCellList<ModCellEntry> list = SingleComposer.GetCellList<ModCellEntry>(ListKey);
                if (cellIndex < 0 || cellIndex >= list.elementCells.Count) return;

                GuiElementModCell cell = list.elementCells[cellIndex] as GuiElementModCell;
                ModVersionGroup group = GroupFor(cell?.cell?.Mod);
                if (group == null) return;

                // The card's button row comes first, and consumes the click whether or not the
                // button did anything (an "x available" label is information, not a control) - the
                // whole left half toggles here, so a click aimed at a button must not also switch
                // the mod.
                // A compact row's "..." button: the card's buttons, as a menu (native layout).
                if (ModCellLayout.IsInMenuZone(cell, capi.Input.MouseX, capi.Input.MouseY))
                {
                    ModsScreenProfileUi.OpenRowMenu(SingleComposer, SingleComposer?.GetElement(RowMenuKey) as GuiElementVersionMenu, cell);
                    return;
                }

                if (ModCard.TryClick(cell, capi.Input.MouseX, capi.Input.MouseY)) return;

                // Only consulted for rows that got the trigger (ModCellLayout.HasVersionPicker - what
                // HasMenu marked at build time), so a normal row still toggles from anywhere.
                if (ModCellLayout.HasVersionPicker(cell.cell) && ModCellLayout.IsInVersionZone(cell, capi.Input.MouseX, capi.Input.MouseY))
                {
                    OpenVersionMenu(cell, group);
                    return;
                }

                if (cell.cell.Mod?.Error == ModError.Blocked) return;

                // Vanilla puts switching a core mod off behind a confirmation on the menu screen
                // (GuiScreenMods.OnClickCellRight, GuiScreenMods.cs:196-208); this dialog had no
                // guard at all, so 'game' or 'survival' went off silently and instantly.
                //
                // The guard is stated against the PROFILE, not against the live mod status: the row
                // is drawn from the viewed profile, so the question is "is this profile about to
                // disable a core mod". Switching one back on is never a warning.
                ModInfo info = cell.cell.Mod?.Info;
                if (cell.On && info != null && info.CoreMod)
                {
                    ConfirmCoreModOff(group, info);
                    return;
                }

                // Only the profile file changes. ClientSettings and the live ModContainer.Status are
                // deliberately untouched - nothing is being enabled or disabled right now. BetterMods
                // itself is shared by every profile, and ProfileStore writes ClientSettings for it now.
                // The row only moves once the change holds.
                if (!cell.On && AskLicenses(LicensePromptKind.Enable, new[] { group.Selected })) return;

                bool applied = ModGrouping.SetEnabled(ViewedProfileId, group, !cell.On);
                ShowWriteProblem();
                if (!applied) return;

                cell.On = !cell.On;
                cell.cell.Enabled = cell.On;

                // Nothing is rebuilt for a single switch, so the count and the master box follow here -
                // except for BetterMods, whose switch decides whether its restart notice is up.
                RefreshToolbar();
                if (SharedModRule.IsShared(group.ModId)) RecomposeDeferred();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Toggling a mod failed.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>
        /// Puts what went wrong with the change just made on the notice line, or takes the last such
        /// line down again. Called after every change made here. The recompose is deferred.
        /// </summary>
        private void ShowWriteProblem()
        {
            TrMessage problem = ProfileStore.TakeWriteProblem();
            if (problem == null && !showingWriteProblem) return;

            fixSummary = problem?.Local;
            fixSummaryIsError = problem != null;
            showingWriteProblem = problem != null;
            RecomposeDeferred();
        }

        /// <summary>
        /// Asks before a profile switches a core mod off, which is the in-game counterpart of
        /// vanilla's <c>GuiScreenMods.ShowConfirmationDialog</c>.
        /// <para>
        /// <c>GuiScreenConfirmAction</c> is internal and menu-only; <c>GuiDialogConfirm</c> is the
        /// public in-game equivalent, and it is opened off the main-thread queue exactly as
        /// <c>GuiAPI.OpenLink</c> does - a dialog must not be brought up from inside a mouse handler.
        /// The vanilla lang key is reused so the wording is the one the player already knows and is
        /// translated.
        /// </para>
        /// <para>
        /// The confirmation writes the PROFILE and recomposes, rather than reaching back for the cell
        /// it came from: by the time the player answers, the dialog may have been rebuilt and that
        /// element disposed. The group's keys are still the right thing to write either way.
        /// </para>
        /// </summary>
        private void ConfirmCoreModOff(ModVersionGroup group, ModInfo info)
        {
            string profileId = ViewedProfileId;

            capi.Event.EnqueueMainThreadTask(() =>
            {
                try
                {
                    new GuiDialogConfirm(capi, Lang.Get("coremod-warning", info.Name), confirmed =>
                    {
                        if (!confirmed) return;

                        ModGrouping.SetEnabled(profileId, group, false);
                        ShowWriteProblem();
                        RecomposeDeferred();
                    }).TryOpen();
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not open the core-mod confirmation; the mod was left switched on.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            }, "bettermods-coremod-confirm");
        }

        /// <summary>
        /// The "you have to restart" line for the rows currently composed, or null. Derived from the
        /// groups <see cref="BuildCells"/> published, so it is recomputed on every rebuild - which is
        /// what puts it on screen the instant a version is picked, since picking one recomposes.
        /// Never for BetterMods: only its own notice line speaks for it, and it says nothing while the
        /// live state is unknown.
        /// </summary>
        private string RestartNotice()
        {
            List<string> modIds = LoadedModVersions.ModIdsNeedingRestart(groupsByModId.Values);
            modIds.RemoveAll(SharedModRule.IsShared);

            return LoadedModVersions.Describe(groupsByModId.Values, modIds);
        }

        /// <summary>The "restart" suffix for a confirmation, worded for what actually needs the restart.</summary>
        private string RestartSuffix()
        {
            List<string> modIds = LoadedModVersions.ModIdsNeedingRestart(groupsByModId.Values);
            return LoadedModVersions.AppliedSuffixFor(groupsByModId.Values, modIds);
        }

        /// <summary>
        /// Drops the version picker out of a row's version text. Picking an entry points the viewed
        /// profile at that version; the version is baked into the cell texture, so the dialog has to
        /// be recomposed to show it.
        /// </summary>
        private void OpenVersionMenu(GuiElementModCell cell, ModVersionGroup group)
        {
            GuiComposer composer = SingleComposer;
            GuiElementVersionMenu menu = composer?.GetElement(VersionMenuKey) as GuiElementVersionMenu;
            if (menu == null) return;

            string profileId = ViewedProfileId;

            // Mod DB releases are listed here too, greyed out with the download symbol - but installing
            // is a main-menu job (the menu's mod list cannot be refreshed in a world), so clicking one
            // only says so, and the popup stays open.
            VersionMenuSession session = new VersionMenuSession(group, canInstall: false);
            session.Begin();

            bool opened = menu.OpenFor(cell, session.Build, index =>
            {
                VersionRow row = session.RowAt(index);
                switch (row?.Kind)
                {
                    case VersionRowKind.Installed:
                        // Of a mod that is off, the license is asked about when it is switched on.
                        if (group.Enabled && AskLicenses(LicensePromptKind.SelectVersion, new[] { group.Versions[row.InstalledIndex] })) return VersionMenuPick.Close;

                        ModGrouping.SelectVersion(profileId, group, row.InstalledIndex);
                        ShowWriteProblem();
                        RecomposeDeferred();
                        return VersionMenuPick.Close;

                    case VersionRowKind.ShowAll:
                        session.ExpandAll();
                        return VersionMenuPick.KeepOpen;

                    case VersionRowKind.Available:
                        session.NoteMainMenuOnly(row.Version);
                        return VersionMenuPick.KeepOpen;

                    default:
                        return VersionMenuPick.KeepOpen;
                }
            }, VersionMenuSession.Stamp);
            if (!opened) return;

            // Focus is what makes the composer close the popup again when the next click lands
            // somewhere that handled it, and it is what routes key events at it.
            composer.FocusElement(menu.TabIndex);
            capi.Gui.PlaySound("menubutton");
        }

        private void OnTabAction(int index, EnumMouseButton button)
        {
            try
            {
                List<ModProfile> profiles = ProfileStore.Profiles;

                if (index >= profiles.Count)
                {
                    // The trailing "+" tab: clone whatever is being viewed and switch to it.
                    if (button != EnumMouseButton.Left) return;

                    ModProfile created = ProfileStore.CreateProfile(null, ViewedProfileId);
                    if (created != null) viewedProfileId = created.Id;
                    ShowWriteProblem();
                    RecomposeDeferred();
                    return;
                }

                ModProfile profile = profiles[index];

                // Right-click opens rename/delete; middle and the rest are deliberately inert.
                if (button == EnumMouseButton.Right)
                {
                    OpenRenamePanel(index, profile);
                    return;
                }

                if (button != EnumMouseButton.Left) return;

                viewedProfileId = profile.Id;
                fixSummary = null;
                showingWriteProblem = false;
                RecomposeDeferred();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Profile tab click failed.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>
        /// Drops the rename/delete panel out of the tab that was right-clicked. Opening it changes
        /// nothing, so the dialog is only recomposed once the panel reports an actual edit.
        /// </summary>
        private void OpenRenamePanel(int index, ModProfile profile)
        {
            GuiComposer composer = SingleComposer;
            if (composer == null || profile == null) return;

            GuiElementProfileTabs tabs = composer.GetElement(TabsKey) as GuiElementProfileTabs;
            GuiElementRenamePanel panel = composer.GetElement(RenamePanelKey) as GuiElementRenamePanel;
            if (tabs == null || panel == null) return;

            // The tab strip is added before the version picker, so the picker never saw the click
            // that opened this panel and would otherwise stay hanging over the list.
            (composer.GetElement(VersionMenuKey) as GuiElementVersionMenu)?.CloseMenu();
            (composer.GetElement(RowMenuKey) as GuiElementVersionMenu)?.CloseMenu();

            panel.OpenFor(tabs, index, profile.Id, profile.Name, () =>
            {
                ShowWriteProblem();
                RecomposeDeferred();
            });
        }

        private bool OnApplyProfile()
        {
            string profileId = ViewedProfileId;
            bool asked = LicenseGate.AskBeforeApply(profileId, InstalledModScanner.Scan(capi), () =>
            {
                // A declined mod's row shows it switched off now; the notice goes on the rebuilt window.
                if (IsOpened()) Compose();
                ApplyProfile(profileId);
            });

            if (!asked) ApplyProfile(profileId);
            return true;
        }

        /// <summary>
        /// Before <paramref name="mods"/> are switched on in the viewed profile: the in-game counterpart of
        /// <c>ModsScreenProfileUi.AskLicenses</c>. False: nothing to ask, go ahead.
        /// </summary>
        private bool AskLicenses(LicensePromptKind kind, IReadOnlyList<ModContainer> mods)
        {
            string profileId = ViewedProfileId;
            return LicenseGate.AskBeforeEnable(kind, profileId, InstalledModScanner.Scan(capi), mods, outcome =>
            {
                if (outcome.Cancelled) return;

                List<string> keys = mods.Where(mod => !outcome.IsOff(InstalledModScanner.ModIdOf(mod)))
                    .Select(InstalledModScanner.EntryKey).Where(key => key != null).ToList();
                if (keys.Count == 0) return;

                ProfileStore.SetVersionSelections(profileId, ModGrouping.Build(InstalledModScanner.Scan(capi), profileId)
                    .Where(group => group.Keys.Exists(keys.Contains))
                    .Select(group => new KeyValuePair<List<string>, string>(group.Keys, group.Keys.Find(keys.Contains))));
                ShowWriteProblem();
                RecomposeDeferred();
            });
        }

        private void ApplyProfile(string profileId)
        {
            try
            {
                ModProfile profile = ProfileStore.FindProfile(profileId);
                bool applied = ProfileStore.ApplyProfile(profileId);
                string problem = ProfileStore.TakeWriteProblem()?.Local;

                // Nothing was applied, or not all of it reached the disk. That outranks the rest.
                if (!applied || problem != null)
                {
                    SingleComposer?.GetDynamicText(NoticeKey)?.SetNewText(
                        (applied ? Tr.T("Applied.") + " " : "") + // tr: the mod profile was; what went wrong follows
                        (problem ?? Tr.T("The profile could not be applied (see the log)")));
                    return;
                }

                // A suspended store still applies - ClientSettings is a different file - but the
                // profile the player is editing is not being kept, and that is the more useful thing
                // to have on screen than a confirmation. A restart requirement survives applying, so
                // the confirmation carries it rather than replacing it.
                List<string> restartIds = LoadedModVersions.ModIdsNeedingRestart(groupsByModId.Values);
                bool needsRestart = restartIds.Count > 0;

                SingleComposer?.GetDynamicText(NoticeKey)?.SetNewText(
                    ProfileStore.PersistenceSuspended
                        ? ModsScreenProfileUi.ReadOnlyNotice
                        : Tr.T("Applied \"{0}\".", profile?.Name ?? "") + // tr: {0} is a profile's name
                          (needsRestart
                              ? LoadedModVersions.AppliedSuffixFor(groupsByModId.Values, restartIds)
                              : " " + Tr.T("It takes effect the next time you load a world."))); // tr: after "Applied ...": the profile
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Applying profile '{0}' failed.", profileId);
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>
        /// BetterMods' own card's Add Shortcut. Runs from the row's click delegate, inside the
        /// composer's walk, so the recompose that turns the button disabled (and puts the outcome on
        /// the notice line) is deferred.
        /// </summary>
        private void AddShortcut()
        {
            StartupOffer.AddShortcut();
            showShortcutResult = true;
            capi.Gui.PlaySound("menubutton");
            RecomposeDeferred();
        }

        /// <summary>
        /// BetterMods' own card's "Copy Steam launch options". Nothing on the card changes, so the outcome
        /// only takes over the notice line until the next recompose, like an export's. The line has no room
        /// for the reason of a failure, which goes to the chat.
        /// </summary>
        private void CopySteamOptions()
        {
            bool copied = StartupOffer.CopySteamOptions(capi, out string headline, out string reason);

            GuiElementDynamicText notice = SingleComposer?.GetDynamicText(NoticeKey);
            if (notice != null)
            {
                // The text is drawn at once, with the font of that moment. The line's own font goes back
                // afterwards, so what an export writes there later keeps its colour.
                CairoFont own = notice.Font;
                notice.Font = own.Clone().WithColor(copied ? GuiStyle.SuccessTextColor : GuiStyle.ErrorTextColor);
                notice.SetNewText(headline);
                notice.Font = own;
            }

            if (!copied) capi.ShowChatMessage("[BetterMods] " + StartupOffer.SteamFailureText(reason).Replace("<", "&lt;").Replace(">", "&gt;"));
            capi.Gui.PlaySound("menubutton");
        }

        private static string ApplyLabel => ModsScreenProfileUi.ApplyButtonLabel;
        private static string BrowseLabel => Tr.T("Browse mods online");
        private static string CloseLabel => Tr.T("Close");
        private const double ButtonGap = 10.0;

        /// <summary>
        /// "Other configs", or "Configs" when only that fits between the centred Browse button and
        /// Close, or null when neither does (the button is then left out).
        /// </summary>
        private static string OtherConfigsLabelFor(double listWidth, double guiScale)
        {
            double room = listWidth / 2.0 - ProfileShareUi.ButtonWidth(BrowseLabel, guiScale) / 2.0
                          - ProfileShareUi.ButtonWidth(CloseLabel, guiScale) - 2.0 * ButtonGap;

            string label = Tr.T("Other configs");
            if (ProfileShareUi.ButtonWidth(label, guiScale) <= room) return label;

            label = Tr.T("Configs"); // tr: button, short for "Other configs"; left out when it does not fit; max 10
            return ProfileShareUi.ButtonWidth(label, guiScale) <= room ? label : null;
        }

        /// <summary>Opens the config editor on the files no installed mod claims (deferred by the editor itself).</summary>
        private bool OnOtherConfigs()
        {
            GuiDialogConfigEditor.Open(capi, ConfigCatalogCache.OtherGroup);
            return true;
        }

        /// <summary>
        /// "Export profile", or "Export" when only that fits between Apply Profile and the centred
        /// Browse button, or null when neither does (the button is then left out).
        /// </summary>
        private static string ExportLabelFor(double listWidth, double guiScale)
        {
            double room = listWidth / 2.0 - ProfileShareUi.ButtonWidth(BrowseLabel, guiScale) / 2.0
                          - ProfileShareUi.ButtonWidth(ApplyLabel, guiScale) - 2.0 * ButtonGap;

            string label = ModManagerLayoutRules.ExportProfileLabel;
            if (ProfileShareUi.ButtonWidth(label, guiScale) <= room) return label;

            label = Tr.T("Export");
            return ProfileShareUi.ButtonWidth(label, guiScale) <= room ? label : null;
        }

        /// <summary>
        /// Exports the viewed profile to <c>&lt;data&gt;\ProfileExports</c> and the clipboard. The notice
        /// line says what happened; the full path goes to chat, where it can be read in full. Deferred,
        /// like every other button here.
        /// </summary>
        private bool OnExportProfile()
        {
            capi.Event.EnqueueMainThreadTask(() =>
            {
                try
                {
                    string status = ProfileShareUi.Export(ViewedProfileId, installedMods, capi, out string path, out bool copied, out bool isError);
                    SingleComposer?.GetDynamicText(NoticeKey)?.SetNewText(status);

                    if (path != null)
                    {
                        capi.ShowChatMessage("[BetterMods] " + (copied
                            ? Tr.T("Profile exported to {0} - also copied to the clipboard.", path)
                            : Tr.T("Profile exported to {0} - the clipboard could not be set.", path)));
                    }

                    if (!isError) capi.Gui.PlaySound("menubutton");
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Exporting the profile from the in-game dialog failed.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            }, "bettermods-export-profile");

            return true;
        }

        /// <summary>
        /// Opens the in-game mod DB browser (<see cref="GuiDialogModDbBrowser"/>) over this dialog. A
        /// button handler, so the dialog is opened off the composer walk, like the mod-page question.
        /// This dialog stays open underneath (the browser draws above it); browsing in a world is
        /// read-plus-queue, with installs picked up at the main menu.
        /// </summary>
        private bool OnBrowseOnline()
        {
            capi.Event.EnqueueMainThreadTask(() =>
            {
                try
                {
                    new GuiDialogModDbBrowser(capi).TryOpen();
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not open the in-game mod DB browser.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            }, "bettermods-open-moddbbrowser");

            return true;
        }

        private bool OnCloseButton()
        {
            TryClose();
            return true;
        }

        private void OnTitleBarClose()
        {
            TryClose();
        }

        /// <summary>
        /// Recomposes on the next frame rather than inline. Both callers run from inside
        /// <c>GuiComposer.OnMouseDown</c>, which keeps iterating its element dictionary after the
        /// handler returns - disposing and rebuilding the composer underneath that loop would
        /// invalidate the enumerator.
        /// </summary>
        private void RecomposeDeferred()
        {
            capi.Event.EnqueueMainThreadTask(() => Compose(), "bettermods-recompose");
        }
    }
}
