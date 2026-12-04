using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Config;
using BetterMods.Licensing;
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
    /// Grafts the profile controls onto the vanilla mods screen and owns the "which profile am I
    /// looking at" state.
    /// <para>
    /// Viewing and applying are deliberately separate: selecting a tab only changes which profile
    /// the cell toggles edit. Only <see cref="OnApplyProfile"/> writes <c>ClientSettings</c>.
    /// </para>
    /// <para>
    /// The screen is decorated by a postfix on the (private) <c>InitGui</c> rather than by replacing
    /// it: we shift the vanilla inset down to free a row, add our two elements, and re-compose. That
    /// keeps vanilla's layout authoritative and leaves room for other mods to patch the same method.
    /// </para>
    /// </summary>
    public static partial class ModsScreenProfileUi
    {
        /// <summary>Height of the tab row, unscaled.</summary>
        public const double TabRowHeight = 30.0;

        /// <summary>Shortest the tab row may be squeezed to on a short list, unscaled.</summary>
        public const double MinTabRowHeight = 20.0;

        /// <summary>Gap between the tab row and the mod list inset, unscaled.</summary>
        public const double TabRowGap = 4.0;

        /// <summary>How far the mod list moves down to make room for a full-height tab row.</summary>
        public const double RowShift = TabRowHeight + TabRowGap;

        /// <summary>
        /// What the player is told when the profile config cannot be written.
        /// </summary>
        public static string ReadOnlyNotice => Tr.T("Not saving - config unreadable"); // tr: notice in a narrow slot: the profiles' file cannot be read, so changes are not saved; max 32

        /// <summary>The tab-row line after a failed Add Shortcut. Short: the slot is 220 wide; the reason is in the card's tooltip.</summary>
        private static string ShortcutFailedNotice => Tr.T("Add Shortcut failed"); // tr: notice in a narrow slot; Add Shortcut is the button's name; max 32

        /// <summary>Clear space above and below the BetterMods restart notice's own row, unscaled.</summary>
        private const double SelfNoticeGap = 3.0;

        /// <summary>Room reserved for the tab-row notice, unscaled.</summary>
        private const double NoticeWidth = 220.0;

        // The first three name the same three elements on BOTH surfaces: GuiDialogModProfiles
        // composes its own copies and looks them up by these very keys, so they live here rather
        // than being spelled out twice. The notice key differs - each surface has its own line.
        public const string TabsElementKey = "bettermods-profiletabs";
        public const string VersionMenuKey = "bettermods-versionmenu";
        public const string RenamePanelKey = "bettermods-renamepanel";

        public const string ApplyButtonKey = "bettermods-applyprofile";
        public static string ApplyButtonLabel => Tr.T("Apply Profile"); // tr: button in a narrow column; max 20
        public const string NoticeKey = "bettermods-readonlynotice";
        public const string SelfNoticeKey = "bettermods-selfnotice";
        public const string UpdateButtonKey = "bettermods-updatebutton";

        /// <summary>
        /// Whether the button under <see cref="UpdateButtonKey"/> is "Update all" on the mods screen as last built
        /// (else it checks again). For other mods: the button's text is translated. BetterMods itself never reads it.
        /// </summary>
        public static bool UpdateButtonInstalls { get; private set; }

        public const string UpdateStatusKey = "bettermods-updatestatus";
        public const string BrowseButtonKey = "bettermods-browseonline";
        public const string QueuedInstallButtonKey = "bettermods-queuedinstalls";
        public const string OtherConfigsButtonKey = "bettermods-otherconfigs";
        private static string OtherConfigsLabel => Tr.T("Other configs"); // tr: button: settings files that belong to no installed mod; left out when there is no room; max 20

        /// <summary>Clear space between the heading, the update status and the update button, unscaled.</summary>
        private const double HeaderGap = 10.0;

        /// <summary>Narrowest the update status line is worth drawing at, unscaled; below this only the button stays.</summary>
        private const double MinStatusWidth = 60.0;

        /// <summary>
        /// The mods screen the update listener refreshes. The screen is cached by the game
        /// (<c>LoadAndCacheScreen</c>), so this is normally the one instance for the whole session;
        /// <c>IsOpened</c> is checked before it is touched.
        /// </summary>
        private static GuiScreenMods currentScreen;

        private static bool updateListenerInstalled;
        private static bool updateRefreshQueued;

        /// <summary>Which strip the tab element remembers its scroll position under.</summary>
        private const string TabScrollKey = "mainmenu";

        private const string ScrollbarKey = "scrollbar";

        /// <summary>Vanilla's key for the mod cell list (<c>GuiScreenMods.InitGui</c>).</summary>
        private const string CellListKey = "modstable";

        /// <summary>
        /// Narrowest the mod list is taken in to when fitting the dialog beside the sidebar, unscaled.
        /// A row needs the 88 icon + 15 gap on the left and the version slot + on/off column on the
        /// right; below about this the title has no width left to wrap in.
        /// </summary>
        private const double MinInsetWidth = 300.0;

        // Resolved defensively: a renamed field in a future game build must degrade to the vanilla
        // screen, not blow up the main menu.
        private const string BoundsMissing = "the mods screen stays vanilla";

        private static readonly AccessTools.FieldRef<GuiScreenMods, ElementBounds> ClippingBoundsRef =
            GameFields.Ref<GuiScreenMods, ElementBounds>("clippingBounds", BoundsMissing);

        private static readonly AccessTools.FieldRef<GuiScreenMods, ElementBounds> ListBoundsRef =
            GameFields.Ref<GuiScreenMods, ElementBounds>("listBounds", BoundsMissing);

        private static string viewedProfileId;
        private static bool suppressViewResetOnce;

        private static float pendingScroll;
        private static bool hasPendingScroll;

        /// <summary>
        /// The groups behind the rows the mods screen is currently showing, keyed by mod id, as
        /// published by the <c>LoadModCells</c> postfix. Rows and groups are looked up by mod id
        /// rather than by index so a reordered or re-filtered list can never mismatch them.
        /// </summary>
        private static readonly Dictionary<string, ModVersionGroup> GroupsByModId =
            new Dictionary<string, ModVersionGroup>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Id of the profile currently being viewed/edited. Self-heals to the active profile when
        /// it is unset or names a profile that no longer exists - or one for another game version,
        /// which is never shown here.
        /// </summary>
        public static string ViewedProfileId
        {
            get
            {
                if (viewedProfileId != null && ProfileStore.IsVisibleProfile(viewedProfileId)) return viewedProfileId;

                viewedProfileId = ProfileStore.ActiveProfile?.Id;
                return viewedProfileId;
            }
        }

        public static void SetViewedProfile(string id)
        {
            viewedProfileId = id;
        }

        /// <summary>Puts the view back on the active profile, for when the screen is (re)opened.</summary>
        public static void ResetViewToActive()
        {
            viewedProfileId = ProfileStore.ActiveProfile?.Id;
        }

        /// <summary>
        /// Marks the next <c>OnScreenLoaded</c> as a return trip rather than a fresh open, so it
        /// keeps the current tab AND the current scroll position. Used when we bounce through
        /// another screen (the vanilla core-mod confirmation) or reload the list in place. A genuine
        /// (re)open of the screen deliberately starts at the active profile, at the top of the list.
        /// </summary>
        public static void SuppressNextViewReset()
        {
            suppressViewResetOnce = true;
        }

        public static bool ConsumeViewResetSuppression()
        {
            bool suppressed = suppressViewResetOnce;
            suppressViewResetOnce = false;
            return suppressed;
        }

        // ---------------------------------------------------------------- scroll position

        /// <summary>
        /// Remembers where the mod list is scrolled to, before <c>InitGui</c> throws the composer
        /// away. Every in-place rebuild - tab switch, new profile, version pick, mod toggle that
        /// went through the core-mod confirmation, Reload Mods, Apply Profile, coming back from the
        /// rename screen - funnels through <c>OnScreenLoaded</c>, so capturing there covers them all.
        /// </summary>
        public static void CaptureScroll(GuiScreenMods screen)
        {
            // The filter box is rebuilt with everything else; a rebuild that lands while the player is
            // typing (an update check answering) must hand the keyboard back to the new one.
            focusFilterOnce = ModListToolbar.FilterHasFocus(screen?.ElementComposer);

            if (scrollToTopOnce)
            {
                // A re-sort: the rows the player was looking at are somewhere else now.
                scrollToTopOnce = false;
                DiscardCapturedScroll();
                return;
            }

            pendingScroll = ModListScroll.Capture(screen?.ElementComposer, ScrollbarKey);
            hasPendingScroll = true;
        }

        /// <summary>Forgets the captured position, for a rebuild that SHOULD land back at the top.</summary>
        public static void DiscardCapturedScroll()
        {
            pendingScroll = 0f;
            hasPendingScroll = false;
        }

        /// <summary>
        /// Puts the rebuilt list back where it was. Runs after vanilla's own <c>SetHeights</c> tail
        /// in <c>OnScreenLoaded</c>, which is the only point at which the new heights are known.
        /// </summary>
        public static void RestoreScroll(GuiScreenMods screen)
        {
            try
            {
                if (!hasPendingScroll) return;

                float value = pendingScroll;
                DiscardCapturedScroll();

                if (screen == null || ClippingBoundsRef == null || ListBoundsRef == null) return;

                ModListScroll.Restore(screen.ElementComposer, ScrollbarKey, ClippingBoundsRef(screen), ListBoundsRef(screen), value);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not restore the mod list scroll position: {0}", e.Message);
            }
        }

        // ---------------------------------------------------------------- version groups

        /// <summary>The unmet dependencies of the rows being built, from the groups <see cref="SetGroups"/> last published.</summary>
        private static DependencyView dependencyView;

        /// <summary>Replaces the group map after the cell list has been rebuilt.</summary>
        public static void SetGroups(IEnumerable<ModVersionGroup> groups)
        {
            GroupsByModId.Clear();
            dependencyView = null;
            if (groups == null) return;

            foreach (ModVersionGroup group in groups)
            {
                if (string.IsNullOrEmpty(group?.ModId)) continue;
                GroupsByModId[group.ModId] = group;
            }

            // Once per rebuild, before any card is dressed: every row reads the same snapshot.
            dependencyView = DependencyFixService.BuildView(GroupsByModId.Values);

            // Same moment for the config list the cards' "Settings" buttons and the header's "Other
            // configs" read. Cheap unless the installed mods or the ModConfig files changed (then it
            // reads every zip once); never throws.
            ConfigCatalogCache.Refresh(InstalledModScanner.MenuMods(ClientProgram.screenManager, out bool _));
        }

        /// <summary>The group a row belongs to, or null when the mod could not be grouped.</summary>
        public static ModVersionGroup GroupFor(ModContainer mod)
        {
            string modId = InstalledModScanner.ModIdOf(mod);
            if (string.IsNullOrEmpty(modId)) return null;

            return GroupsByModId.TryGetValue(modId, out ModVersionGroup group) ? group : null;
        }

        /// <summary>
        /// Drops the version picker out of a row's version text. Picking an installed entry points
        /// the viewed profile at that version and rebuilds the screen — the version is drawn into the
        /// cell texture, so nothing short of a rebuild shows the change. Picking a greyed-out mod DB
        /// release installs it with the update installer and switches the viewed profile to it
        /// (<see cref="InstallPickedVersion"/>).
        /// </summary>
        public static void OpenVersionMenu(GuiScreenMods screen, GuiElementModCell cell, ModVersionGroup group)
        {
            GuiComposer composer = screen?.ElementComposer;
            GuiElementVersionMenu menu = composer?.GetElement(VersionMenuKey) as GuiElementVersionMenu;
            if (menu == null || cell == null || group == null) return;

            string profileId = ViewedProfileId;
            VersionMenuSession session = new VersionMenuSession(group, canInstall: true);
            session.Begin();

            bool opened = menu.OpenFor(cell, session.Build, index =>
            {
                VersionRow row = session.RowAt(index);
                switch (row?.Kind)
                {
                    case VersionRowKind.Installed:
                        // Of a mod that is off, the license is asked about when it is switched on.
                        if (group.Enabled && AskLicenses(screen, LicensePromptKind.SelectVersion, profileId, new[] { group.Versions[row.InstalledIndex] }))
                        {
                            return VersionMenuPick.Close;
                        }

                        if (ModGrouping.SelectVersion(profileId, group, row.InstalledIndex)) MirrorToClientSettingsIfActive(group);
                        ReportWriteProblem();
                        RebuildDeferred(screen);
                        return VersionMenuPick.Close;

                    case VersionRowKind.ShowAll:
                        session.ExpandAll();
                        return VersionMenuPick.KeepOpen;

                    case VersionRowKind.Available:
                        InstallPickedVersion(screen, group, row, profileId);
                        return VersionMenuPick.Close;

                    default:
                        return VersionMenuPick.KeepOpen;
                }
            }, VersionMenuSession.Stamp);
            if (!opened) return;

            // Focus is what makes the composer close the popup again when the next click lands
            // somewhere that handled it, and it is what routes key events at it.
            composer.FocusElement(menu.TabIndex);
            composer.Api?.Gui.PlaySound("menubutton");
        }

        /// <summary>
        /// Before <paramref name="mods"/> are switched on in a profile: asks for their licenses where that is
        /// due. False: nothing to ask, go ahead. True: leave everything as it is; the mods whose license is
        /// accepted are switched on, at exactly these versions, once the player has answered - without those that
        /// need a declined one. Closing the question changes nothing.
        /// </summary>
        public static bool AskLicenses(GuiScreenMods screen, LicensePromptKind kind, string profileId, IReadOnlyList<ModContainer> mods)
        {
            return LicenseGate.AskBeforeEnable(kind, profileId, InstalledModScanner.MenuMods(ClientProgram.screenManager, out bool _), mods, outcome =>
            {
                if (outcome.Cancelled) return;

                List<string> keys = mods.Where(mod => !outcome.IsOff(InstalledModScanner.ModIdOf(mod)))
                    .Select(InstalledModScanner.EntryKey).Where(key => key != null).ToList();
                if (keys.Count == 0) return;

                // The screen was rebuilt when the question closed, and its groups with it.
                List<ModVersionGroup> Chosen() => ModGrouping.Build(
                        InstalledModScanner.MenuMods(ClientProgram.screenManager, out bool _).Where(mod => mod?.Info != null).ToList(), profileId)
                    .Where(group => group.Keys.Exists(keys.Contains)).ToList();

                ProfileStore.SetVersionSelections(profileId, Chosen()
                    .Select(group => new KeyValuePair<List<string>, string>(group.Keys, group.Keys.Find(keys.Contains))));
                MirrorToClientSettingsIfActive(profileId, Chosen());
                ReportWriteProblem();
                RebuildDeferred(screen);
            });
        }

        /// <summary>
        /// Pushes a group's state into <c>ClientSettings</c> and the live <c>ModContainer.Status</c>
        /// when the profile on screen is the ACTIVE one, which is what vanilla's own toggle handler
        /// does (GuiScreenMods.cs:210-228). Editing any other profile only writes the profile file:
        /// nothing is being enabled or disabled right now. BetterMods itself is the exception:
        /// <c>ProfileStore</c> has already written its shared state, so only the live status is left.
        /// </summary>
        public static void MirrorToClientSettingsIfActive(ModVersionGroup group)
        {
            MirrorToClientSettingsIfActive(ViewedProfileId, group);
        }

        /// <summary>
        /// <see cref="MirrorToClientSettingsIfActive(ModVersionGroup)"/> for an edit made to
        /// <paramref name="profileId"/> - which, for work that finishes later (a dependency fix waiting
        /// on downloads), need not be the profile on screen any more.
        /// </summary>
        public static void MirrorToClientSettingsIfActive(string profileId, ModVersionGroup group)
        {
            if (group == null) return;

            if (SharedModRule.IsShared(group.ModId))
            {
                MirrorLiveStatus(group);
                return;
            }

            // Only the profile whose set is live - not a stand-in for one made for another game version.
            if (!ProfileStore.IsLiveProfile(profileId)) return;

            if (ProfileStore.PushGroupToClientSettings(group.Keys, group.Enabled ? group.SelectedKey : null)) MirrorLiveStatus(group);
        }

        /// <summary>
        /// <see cref="MirrorToClientSettingsIfActive(string, ModVersionGroup)"/> for several groups, with
        /// ONE <c>ClientSettings</c> write - the toolbar's enable/disable-all. Each group is pushed
        /// exactly as the single-group overload pushes it.
        /// </summary>
        public static void MirrorToClientSettingsIfActive(string profileId, IReadOnlyList<ModVersionGroup> groups)
        {
            if (groups == null || groups.Count == 0) return;
            if (!ProfileStore.IsLiveProfile(profileId)) return;

            List<KeyValuePair<List<string>, string>> pushes = new List<KeyValuePair<List<string>, string>>();
            foreach (ModVersionGroup group in groups)
            {
                if (group != null) pushes.Add(new KeyValuePair<List<string>, string>(group.Keys, group.Enabled ? group.SelectedKey : null));
            }

            if (!ProfileStore.PushGroupsToClientSettings(pushes)) return;

            foreach (ModVersionGroup group in groups)
            {
                if (group != null) MirrorLiveStatus(group);
            }
        }

        /// <summary>
        /// The very status line a write problem was put up as (<see cref="ModUpdateService.InstallSummary"/>), so the next change
        /// that works clears it - only while it is still up. Compared by reference: which line it is, not what it says.
        /// </summary>
        private static string shownWriteProblem;

        /// <summary>
        /// Puts what went wrong with the change just made on the update status line, or takes the last
        /// such line down again. Called after every change made here; the service raises its refresh on
        /// the next frame, so it is safe from a click handler.
        /// </summary>
        public static void ReportWriteProblem()
        {
            TrMessage problem = ProfileStore.TakeWriteProblem();
            if (problem != null) ModUpdateService.ReportSummary(problem.Local, isError: true);
            else if (shownWriteProblem != null && ReferenceEquals(ModUpdateService.InstallSummary, shownWriteProblem)) ModUpdateService.ReportSummary(null, isError: false);

            shownWriteProblem = problem != null ? ModUpdateService.InstallSummary : null;
        }

        /// <summary>
        /// After a row's own switch, which rebuilds nothing: BetterMods' decides whether its restart
        /// notice is up, so that one row rebuilds the screen - deferred, this is a click handler.
        /// </summary>
        public static void AfterToggle(GuiScreenMods screen, ModVersionGroup group)
        {
            if (SharedModRule.IsShared(group?.ModId)) RebuildDeferred(screen);
        }

        /// <summary>The live <c>ModContainer.Status</c> half of the mirror, as vanilla's own toggle sets it.</summary>
        private static void MirrorLiveStatus(ModVersionGroup group)
        {
            ModContainer selected = group.Selected;
            foreach (ModContainer version in group.Versions)
            {
                // Vanilla only ever moves a mod between these two; anything else is an error state.
                if (version.Status != ModStatus.Enabled && version.Status != ModStatus.Disabled) continue;

                version.Status = group.Enabled && version == selected ? ModStatus.Enabled : ModStatus.Disabled;
            }
        }

        // ---------------------------------------------------------------- list view (filter, sort, bulk)

        // Session view state. Static, like the viewed profile, so it survives every in-place rebuild
        // (SuppressNextViewReset re-entries, tab switches, update refreshes, resizes); a genuine
        // (re)open of the screen clears it (ResetListView, from the OnScreenLoaded prefix). Display
        // only - nothing here is ever saved.
        private static string filterText = "";
        private static ModListSort sortMode = ModListSort.Name;

        private static bool toolbarShown;
        private static bool suppressFilterEvents;
        private static bool filterReloadQueued;
        private static bool focusFilterOnce;
        private static bool scrollToTopOnce;

        /// <summary>
        /// Every row the last <c>LoadModCells</c> produced, after grouping, in vanilla's order - the
        /// list the filter and sort are applied to. The cell list itself only ever holds the rows
        /// that are shown.
        /// </summary>
        private static readonly List<ModCellEntry> AllEntries = new List<ModCellEntry>();

        /// <summary>
        /// True for a mod vanilla treats as part of the game - the predicate behind the core-mod
        /// confirmation on a row click (<c>GuiScreenMods.OnClickCellRight</c>: <c>mod.Info != null &amp;&amp;
        /// mod.Info.CoreMod</c>). Shared by that confirmation and the toolbar's lock.
        /// </summary>
        public static bool IsCoreMod(ModContainer mod)
        {
            return mod?.Info != null && mod.Info.CoreMod;
        }

        /// <summary>Clears the filter and the sort, for a genuine (re)open of the screen.</summary>
        public static void ResetListView()
        {
            filterText = "";
            sortMode = ModListSort.Name;
            chipFilter = ModListChip.All;
            focusFilterOnce = false;
            scrollToTopOnce = false;
        }

        /// <summary><see cref="ResetListView"/> when a filter or a non-default sort is in force; true if it was.</summary>
        private static bool ResetListViewIfActive()
        {
            bool active = ModListView.IsFiltering(filterText) || sortMode != ModListSort.Name;
            if (active) ResetListView();
            return active;
        }

        /// <summary>
        /// Takes the grouped rows the <c>LoadModCells</c> postfix produced and returns the ones to
        /// SHOW, filtered and sorted. Cells are only ever created for what this returns, so the cell
        /// list's <c>elementCells</c> - which vanilla's click routing indexes - is exactly the visible
        /// list (see NOTES, "cell index"). Never throws: on any failure every row is shown, in order.
        /// </summary>
        public static List<ModCellEntry> ApplyListView(List<ModCellEntry> entries)
        {
            AllEntries.Clear();
            if (entries == null) return new List<ModCellEntry>();

            foreach (ModCellEntry entry in entries)
            {
                if (entry != null) AllEntries.Add(entry);
            }

            // Compact rows while the screen shows the native layout; Decorate re-marks them for the build it decides.
            ModCellLayout.SetCompactRows(AllEntries, nativeLayout);

            return ShownEntries();
        }

        /// <summary><see cref="AllEntries"/> through the current filter and sort. Never throws.</summary>
        private static List<ModCellEntry> ShownEntries()
        {
            try
            {
                List<ModListRow<ModCellEntry>> rows = BuildRows(AllEntries, sortMode == ModListSort.UpdatesFirst);
                List<ModCellEntry> shown = ModListView.Apply(rows, filterText, sortMode).Select(row => row.Item).ToList();

                // The chips narrow what the filter and the sort returned (native layout only - nowhere else are they shown).
                return nativeLayout && chipFilter != ModListChip.All ? ModListChips.Apply(shown, ChipFacts, chipFilter) : shown;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not filter the mod list; showing every mod.");
                BetterModsModSystem.Logger?.Error(e);
                return new List<ModCellEntry>(AllEntries);
            }
        }

        /// <summary>
        /// The toolbar's view of <paramref name="entries"/>. <paramref name="withUpdates"/> asks the
        /// update service per row, which only the Updates first sort needs.
        /// </summary>
        private static List<ModListRow<ModCellEntry>> BuildRows(IEnumerable<ModCellEntry> entries, bool withUpdates)
        {
            List<ModListRow<ModCellEntry>> rows = new List<ModListRow<ModCellEntry>>();
            if (entries == null) return rows;

            foreach (ModCellEntry entry in entries)
            {
                if (entry == null) continue;

                ModContainer mod = entry.Mod;
                rows.Add(ModListToolbar.RowFor(entry, mod, GroupFor(mod), entry.Enabled, entry.Title, withUpdates));
            }

            return rows;
        }

        /// <summary>The rows the cell list is showing right now, in list order.</summary>
        private static List<ModCellEntry> VisibleEntries(GuiScreenMods screen)
        {
            List<ModCellEntry> visible = new List<ModCellEntry>();

            GuiElementCellList<ModCellEntry> list = screen?.ElementComposer?.GetCellList<ModCellEntry>(CellListKey);
            if (list?.elementCells == null) return visible;

            foreach (IGuiElementCell cell in list.elementCells)
            {
                if (cell is GuiElementModCell modCell && modCell.cell != null) visible.Add(modCell.cell);
            }

            return visible;
        }

        /// <summary>
        /// Puts the count line and the master checkbox in step with the rows - after a rebuild, a
        /// filter change, and a single row's own toggle (which rebuilds nothing). No-op without a
        /// toolbar. Never throws.
        /// </summary>
        public static void RefreshToolbar(GuiScreenMods screen)
        {
            // The status bar and the chip counts, which follow every toggle too.
            RefreshNative(screen);

            try
            {
                if (!toolbarShown) return;

                GuiComposer composer = screen?.ElementComposer;
                if (composer == null) return;

                List<ModListRow<ModCellEntry>> all = BuildRows(AllEntries, withUpdates: false);
                List<ModListRow<ModCellEntry>> visible = BuildRows(VisibleEntries(screen), withUpdates: false);

                string count = ModListView.CountText(all, visible.Count, ModListView.IsFiltering(filterText));
                ModListToolbar.Refresh(composer, count, ModListView.MasterState(visible), ModListView.CanToggle(visible));
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not refresh the mod list toolbar: {0}", e.Message);
            }
        }

        /// <summary>
        /// Where the master checkbox goes, unscaled, in content-box coordinates: over the cards' on/off
        /// column. Read after <see cref="FitBesideSidebar"/>, which narrows the list.
        /// </summary>
        private static double ToolbarBoxX(GuiComposer composer, ElementBounds insetBounds, ElementBounds clippingBounds, ElementBounds listBounds)
        {
            try
            {
                GuiElementCellList<ModCellEntry> cellList = composer.GetCellList<ModCellEntry>(CellListKey);
                double cellPadding = cellList?.UnscaledCellHorPadding ?? 7;
                return ModListToolbar.CardBoxX(insetBounds, clippingBounds, listBounds, cellPadding);
            }
            catch (Exception e)
            {
                // Negative: FitsWidth then says no, and the screen goes without a toolbar.
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not place the mod list toolbar: {0}", e.Message);
                return -1.0;
            }
        }

        /// <summary>
        /// Adds the toolbar row at <paramref name="x"/>, <paramref name="y"/> (unscaled, content-box
        /// coordinates) with the master checkbox at <paramref name="boxX"/>. Returns the added bounds,
        /// or null when the row was not added - the caller then leaves the list unfiltered. Never throws.
        /// </summary>
        private static List<ElementBounds> AddToolbar(GuiScreenMods screen, GuiComposer composer, double x, double y, double boxX)
        {
            try
            {
                List<ElementBounds> added = ModListToolbar.Add(
                    composer, x, y, boxX, RuntimeEnv.GUIScale,
                    ModListView.SortLabel(sortMode),
                    text => OnFilterChanged(screen, text),
                    () => OnSortClicked(screen),
                    () => OnBulkToggle(screen),
                    () => !screen.IsOpened || PopupOpen(screen));

                if (added == null) BetterModsModSystem.Logger?.Notification("[BetterMods] The mod list is too narrow for its toolbar; it is left out.");
                return added;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not add the mod list toolbar; the list stays unfiltered.");
                BetterModsModSystem.Logger?.Error(e);
                return null;
            }
        }

        /// <summary>
        /// The filter text moved. The cells are reloaded in place on the next frame - NOT a screen
        /// rebuild, which would take the keyboard away from the box being typed in - and coalesced, so
        /// a burst of keys costs one reload.
        /// </summary>
        private static void OnFilterChanged(GuiScreenMods screen, string text)
        {
            if (suppressFilterEvents) return;

            string value = text ?? "";
            if (value == filterText) return;
            filterText = value;

            if (filterReloadQueued) return;
            filterReloadQueued = true;

            ICoreClientAPI api = screen?.ElementComposer?.Api;
            if (api == null)
            {
                filterReloadQueued = false;
                ReloadShownCells(screen);
                return;
            }

            api.Event.EnqueueMainThreadTask(() =>
            {
                filterReloadQueued = false;
                ReloadShownCells(screen);
            }, "bettermods-modfilter");
        }

        /// <summary>
        /// Rebuilds the cells for the current filter and sort without touching the composer - the
        /// same <c>ReloadCells</c> + <c>SetHeights</c> tail vanilla's <c>OnScreenLoaded</c> runs - and
        /// goes back to the top of the list. Never throws.
        /// </summary>
        private static void ReloadShownCells(GuiScreenMods screen)
        {
            try
            {
                if (screen == null || !screen.IsOpened) return;
                if (ClippingBoundsRef == null || ListBoundsRef == null) return;

                GuiComposer composer = screen.ElementComposer;
                GuiElementCellList<ModCellEntry> list = composer?.GetCellList<ModCellEntry>(CellListKey);
                GuiElementScrollbar scrollbar = composer?.GetScrollbar(ScrollbarKey);
                ElementBounds clippingBounds = ClippingBoundsRef(screen);
                ElementBounds listBounds = ListBoundsRef(screen);
                if (list == null || scrollbar == null || clippingBounds == null || listBounds == null) return;

                // The picker (and the row menu) is anchored to a cell that is about to be disposed.
                (composer.GetElement(VersionMenuKey) as GuiElementVersionMenu)?.CloseMenu();
                (composer.GetElement(RowMenuKey) as GuiElementVersionMenu)?.CloseMenu();

                list.ReloadCells(ShownEntries());

                listBounds.CalcWorldBounds();
                clippingBounds.CalcWorldBounds();
                scrollbar.SetHeights((float)clippingBounds.fixedHeight, (float)listBounds.fixedHeight);
                scrollbar.CurrentYPosition = 0f;
                scrollbar.TriggerChanged();

                RefreshToolbar(screen);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not apply the mod list filter.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>
        /// The sort button: next mode, then a deferred rebuild (the label is baked into the button)
        /// that lands back at the top of the list. A button handler, so nothing rebuilds inline.
        /// </summary>
        private static bool OnSortClicked(GuiScreenMods screen)
        {
            try
            {
                sortMode = ModListView.NextSort(sortMode);
                scrollToTopOnce = true;
                RebuildDeferred(screen);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] The mod list sort button failed.");
                BetterModsModSystem.Logger?.Error(e);
            }

            return true;
        }

        /// <summary>
        /// The master checkbox: switch every visible, unlocked row on - or off when they all already
        /// are - in the viewed profile, with ONE profile save, the ClientSettings mirror once when that
        /// profile is the active one, and no confirmation. Enabling picks each mod's
        /// <see cref="ModVersionGroup.SelectedKey"/>, the version its own checkbox would enable, so it
        /// swaps no version and raises no restart notice. Runs from the checkbox's mouse-up, inside the
        /// composer's walk: the cells' switches are updated in place and the rebuild that refreshes the
        /// rest (dependency marks, the count) is deferred.
        /// </summary>
        private static void OnBulkToggle(GuiScreenMods screen)
        {
            try
            {
                string profileId = ViewedProfileId;
                if (profileId == null) return;

                List<ModListRow<ModCellEntry>> visible = BuildRows(VisibleEntries(screen), withUpdates: false);
                bool enable = ModListView.ClickEnables(ModListView.MasterState(visible));

                List<ModListRow<ModCellEntry>> changed = new List<ModListRow<ModCellEntry>>();
                List<KeyValuePair<List<string>, string>> selections = ModListView.BulkSelections(visible, enable, changed);
                if (selections.Count == 0) return;

                // Unlocked rows always have a group (ModListToolbar.IsLockedForBulk), so this lines up with selections.
                List<ModVersionGroup> groups = changed.Select(row => GroupFor(row.Item.Mod)).Where(group => group != null).ToList();
                if (groups.Count != changed.Count) return;

                if (enable && AskLicenses(screen, LicensePromptKind.Enable, profileId, groups.Select(group => group.Selected).ToList())) return;

                if (!ModGrouping.SetEnabledMany(profileId, groups, enable, selections))
                {
                    ReportWriteProblem();
                    return;
                }

                HashSet<ModCellEntry> touched = new HashSet<ModCellEntry>();
                foreach (ModListRow<ModCellEntry> row in changed)
                {
                    // One choice can fail while the rest are saved; only rows whose choice holds move.
                    if (GroupFor(row.Item.Mod)?.Enabled != enable) continue;

                    row.Item.Enabled = enable;
                    touched.Add(row.Item);
                }

                GuiElementCellList<ModCellEntry> list = screen.ElementComposer?.GetCellList<ModCellEntry>(CellListKey);
                if (list?.elementCells != null)
                {
                    foreach (IGuiElementCell cell in list.elementCells)
                    {
                        if (cell is GuiElementModCell modCell && modCell.cell != null && touched.Contains(modCell.cell)) modCell.On = enable;
                    }
                }

                MirrorToClientSettingsIfActive(profileId, groups);
                ReportWriteProblem();

                RefreshToolbar(screen);
                RebuildDeferred(screen);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Switching every shown mod failed.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        // ---------------------------------------------------------------- screen decoration

        /// <summary>
        /// Adds the tab row and the Apply Profile button to a freshly composed mods screen.
        /// Never throws: on any failure the player is left with the untouched vanilla screen.
        /// </summary>
        public static void Decorate(GuiScreenMods screen)
        {
            // Raised again below once the toolbar is actually on screen; every way out before that
            // (including the catch) leaves the list unfiltered.
            toolbarShown = false;

            try
            {
                GuiComposer composer = screen?.ElementComposer;
                if (composer == null) return;
                if (ClippingBoundsRef == null || ListBoundsRef == null) return;

                // Remove vanilla's bottom-left "Browse Online Mods" button (it opened the mod DB website
                // in an external browser). BetterMods now has its own in-menu browser, reached from the
                // "Browse mods online" button on the Installed-mods heading line, so the external one is
                // redundant. Hidden rather than deleted - the element self-renders and self-handles mouse,
                // so Visible=false fully removes it with no static-texture rebake. Reload Mods / Open Mods
                // Folder keep their positions; the bottom-left slot now holds Export / Import profile.
                bool browseHidden = HideVanillaBrowseButton(composer);

                ElementBounds clippingBounds = ClippingBoundsRef(screen);
                ElementBounds listBounds = ListBoundsRef(screen);
                GuiElementScrollbar scrollbar = composer.GetScrollbar(ScrollbarKey);
                if (clippingBounds == null || listBounds == null || scrollbar == null)
                {
                    BetterModsModSystem.Logger?.Warning("[BetterMods] Mods screen layout not recognised, leaving it as vanilla.");
                    UnfilterAfterFailure(screen);
                    return;
                }

                // clippingBounds is forked from the inset bounds, which is itself a child of the
                // content bounds that dialogBase() opened - that is where our elements belong.
                ElementBounds insetBounds = clippingBounds.ParentBounds;
                ElementBounds contentBounds = insetBounds?.ParentBounds;
                if (insetBounds == null || contentBounds == null)
                {
                    UnfilterAfterFailure(screen);
                    return;
                }

                // Before anything is laid out against the inset's width: the tab strip and the
                // notice below are sized from it.
                FitBesideSidebar(screen, composer, contentBounds, insetBounds, clippingBounds, listBounds, scrollbar);

                // The session's one update check starts with the first look at this screen; a no-op
                // on every rebuild after that. Its answer arrives through OnUpdatesChanged.
                currentScreen = screen;
                InstallUpdateListener();
                ModUpdateService.EnsureChecked();

                // The native mod manager layout when the window is large enough for it (and vanilla's own Browse button is out of
                // the way); otherwise the classic arrangement below. Decided on every build, so a resize can switch either way.
                if (browseHidden && TryDecorateNative(screen, composer, contentBounds, insetBounds, clippingBounds, listBounds, scrollbar)) return;
                bool wasNative = LeaveNativeLayout(composer);

                // Free a row above the list. The inset keeps its bottom edge, so the vanilla button
                // row - which was positioned relative to it at compose time - does not move.
                // The toolbar row goes under the tabs, and only when the list keeps a usable height
                // after both - a tab row the player can read outranks a toolbar.
                double shift = RowShiftFor(insetBounds.fixedHeight);
                double tabRowY = insetBounds.fixedY + TabRowGap;

                // BetterMods' own restart notice gets a full-width row under the tabs whenever there is
                // one. The tab row's slot is too narrow for it and is shared, so a read-only or shortcut
                // message would hide it. It comes before the toolbar, and on a list too short for the
                // full text it falls back to one short line.
                SelfUpdateNotice selfNotice = SelfUpdate.Notice(inWorld: false);
                string selfText = null;
                double selfHeight = 0.0;
                if (selfNotice != null)
                {
                    selfText = selfNotice.Full;
                    selfHeight = ModUpdateUi.SelfNoticeHeight(selfText, insetBounds.fixedWidth);
                    if (insetBounds.fixedHeight - shift - selfHeight - 2.0 * SelfNoticeGap < MinListHeight())
                    {
                        selfText = selfNotice.Short;
                        selfHeight = ModUpdateUi.SelfNoticeHeight(selfText, insetBounds.fixedWidth);
                    }
                }

                double selfNoticeY = insetBounds.fixedY + shift + SelfNoticeGap;
                double selfShift = selfText != null ? selfHeight + 2.0 * SelfNoticeGap : 0.0;

                double toolbarY = insetBounds.fixedY + shift + selfShift + ModListToolbar.RowGap;
                double toolbarBoxX = ToolbarBoxX(composer, insetBounds, clippingBounds, listBounds);
                bool toolbarFits = insetBounds.fixedHeight - shift - selfShift - ModListToolbar.RowShift >= MinListHeight()
                                   && ModListToolbar.FitsWidth(insetBounds.fixedX, toolbarBoxX, RuntimeEnv.GUIScale);
                double totalShift = shift + selfShift + (toolbarFits ? ModListToolbar.RowShift : 0.0);

                insetBounds.fixedY += totalShift;
                insetBounds.fixedHeight -= totalShift;
                clippingBounds.fixedHeight -= totalShift;
                scrollbar.Bounds.fixedOffsetY += totalShift;
                scrollbar.Bounds.fixedHeight -= totalShift;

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

                // One notice slot, two things worth saying. Read-only wins: nothing the player does
                // here reaches the disk at all, which outranks one mod needing a restart. The slot
                // takes its room out of the tab row, which scrolls, rather than out of the button
                // band under the list - the Apply Profile button is centred there and vanilla's own
                // three buttons fill the rest.
                // A failed Add Shortcut (BetterMods' own card) sits between the two: it answers a
                // click, and the card's tooltip carries the reason. A success needs no line - the
                // button turning disabled says it.
                bool readOnly = ProfileStore.PersistenceSuspended;
                string shortcutFailed = Startup.StartupOffer.LastError != null ? ShortcutFailedNotice : null;
                string notice = readOnly ? ReadOnlyNotice : shortcutFailed ?? RestartNotice() ?? OtherVersionAppliedNotice();
                double[] noticeColor = readOnly || shortcutFailed != null ? GuiStyle.ErrorTextColor : GuiStyle.WarningTextColor;

                double tabRowHeight = shift - TabRowGap;
                double noticeWidth = notice != null ? Math.Min(NoticeWidth, insetBounds.fixedWidth * 0.5) : 0.0;
                double stripWidth = insetBounds.fixedWidth - (notice != null ? noticeWidth + 8.0 : 0.0);

                ElementBounds tabBounds = ElementBounds.Fixed(EnumDialogArea.LeftTop, insetBounds.fixedX, tabRowY, stripWidth, tabRowHeight);
                ElementBounds applyBounds = ElementBounds.FixedSize(60.0, 30.0)
                    .WithFixedPadding(10.0, 2.0)
                    .WithAlignment(EnumDialogArea.CenterFixed)
                    .FixedUnder(insetBounds, 10.0);

                GuiElementProfileTabs tabs = new GuiElementProfileTabs(
                    composer.Api, tabBounds, names, activeIndex,
                    (index, button) => OnTabAction(screen, index, button), TabScrollKey);

                // Add* is a no-op on an already composed composer, so reopen it first.
                composer.Composed = false;
                composer.AddInteractiveElement(tabs, TabsElementKey);
                composer.AddSmallButton(ApplyButtonLabel, () => OnApplyProfile(screen), applyBounds, EnumButtonStyle.Normal, ApplyButtonKey);

                // Vanilla's bottom-left slot, only once its own button is really gone.
                List<ElementBounds> shareBounds = browseHidden
                    ? ProfileShareUi.AddMenuButtons(screen, composer, insetBounds, ApplyButtonLabel)
                    : null;

                ElementBounds noticeBounds = null;
                if (notice != null)
                {
                    noticeBounds = ElementBounds.Fixed(
                        EnumDialogArea.LeftTop,
                        insetBounds.fixedX + stripWidth + 8.0,
                        tabRowY + Math.Max(0.0, (tabRowHeight - 18.0) / 2.0),
                        noticeWidth,
                        18.0);

                    CairoFont noticeFont = CairoFont.WhiteDetailText().WithColor(noticeColor);
                    composer.AddStaticText(
                        ModCellLayout.Elide(notice, noticeFont, GuiElement.scaled(noticeWidth)),
                        noticeFont,
                        noticeBounds,
                        NoticeKey);
                }

                ElementBounds selfBounds = null;
                if (selfText != null)
                {
                    selfBounds = ElementBounds.Fixed(EnumDialogArea.LeftTop, insetBounds.fixedX, selfNoticeY, insetBounds.fixedWidth, selfHeight);
                    composer.AddStaticText(selfText, ModUpdateUi.SelfNoticeFont(), selfBounds, SelfNoticeKey);
                }

                // Before the popups: the rename panel drops over this row, and its elements stand
                // aside while a popup is open (see ModListToolbar).
                List<ElementBounds> toolbarBounds = toolbarFits
                    ? AddToolbar(screen, composer, insetBounds.fixedX, toolbarY, toolbarBoxX)
                    : null;
                toolbarShown = toolbarBounds != null;

                // Before the two popups, which must stay the last elements offered a mouse event.
                List<ElementBounds> headerBounds = AddUpdateHeader(screen, composer, contentBounds, selfNotice);

                // The cards' hover tooltip. Outside the list's clip (it is clipped by its own test
                // instead, like vanilla's singleplayer tooltips) and before the popups, which it never
                // competes with: it takes no mouse events and stays hidden while either is open.
                ElementBounds tooltipBounds = AddCardTooltip(screen, composer, clippingBounds);

                // Last, and outside the list's clip: both popups have to draw over the rows and must
                // be the last elements offered a mouse event. Their bounds detach themselves from the
                // layout tree, so the two ReParent calls below do not apply to them.
                // Read when each popup opens, not now, so it follows the GUI scale it is opened at.
                Func<double> clearOfSidebar = () => MenuLayout.ClearLeftPx(screen);
                GuiElementVersionMenu.AddTo(composer, VersionMenuKey).LeftLimit = clearOfSidebar;
                GuiElementRenamePanel.AddTo(composer, RenamePanelKey).LeftLimit = clearOfSidebar;

                // After dialogBase's own handler, so ours has the last word on every recompose -
                // including the ones the engine does by itself after a resize or GUI-scale change.
                // A fresh composer each InitGui, so this never stacks up.
                composer.OnComposed += () => MenuLayout.Centre(screen, composer);

                // InitGui() already closed the content bounds, so the composer parented our bounds
                // to the dialog root. Re-home them: the dialog root sizes itself from its direct
                // children with alignment disabled, which would drop our alignment and offsets.
                ReParent(composer, tabBounds, contentBounds);
                ReParent(composer, applyBounds, contentBounds);
                if (shareBounds != null)
                {
                    foreach (ElementBounds bounds in shareBounds) ReParent(composer, bounds, contentBounds);
                }
                if (noticeBounds != null) ReParent(composer, noticeBounds, contentBounds);
                if (selfBounds != null) ReParent(composer, selfBounds, contentBounds);
                if (tooltipBounds != null) ReParent(composer, tooltipBounds, contentBounds);
                foreach (ElementBounds bounds in headerBounds) ReParent(composer, bounds, contentBounds);
                if (toolbarBounds != null)
                {
                    foreach (ElementBounds bounds in toolbarBounds) ReParent(composer, bounds, contentBounds);
                }

                // Same sequence the engine uses when a window resize invalidates a dialog
                // (GuiComposer.PostRender): dirty the whole tree, recalculate it, then recompose.
                // Without the dirty pass Compose() would keep the already-initialised bounds and
                // the list would stay where it was.
                composer.Bounds.MarkDirtyRecursive();
                composer.Bounds.CalcWorldBounds();
                composer.Compose(focusFirstElement: false);
                if (shareBounds != null && shareBounds.Count > 0) ProfileShareUi.AfterCompose(composer);

                if (toolbarShown)
                {
                    bool focus = focusFilterOnce;
                    focusFilterOnce = false;
                    ModListToolbar.AfterCompose(composer, filterText, focus, setting => suppressFilterEvents = setting);
                    RefreshToolbar(screen);
                }
                else if (ResetListViewIfActive())
                {
                    // No toolbar to show it on, so no filter or sort may hide or move rows. The cells
                    // were built (LoadModCells) before this decided the toolbar would not fit.
                    composer.GetCellList<ModCellEntry>(CellListKey)?.ReloadCells(ShownEntries());
                }

                // The cells were built as compact rows, perhaps through a chip (a resize from the native layout): build them again.
                if (wasNative) composer.GetCellList<ModCellEntry>(CellListKey)?.ReloadCells(ShownEntries());

                // Same tail as vanilla InitGui: the list moved, so the scrollbar needs new heights.
                listBounds.CalcWorldBounds();
                clippingBounds.CalcWorldBounds();
                scrollbar.SetHeights((float)clippingBounds.fixedHeight, (float)listBounds.fixedHeight);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not decorate the mods screen; falling back to vanilla.");
                BetterModsModSystem.Logger?.Error(e);
                toolbarShown = false;
                AbandonNativeLayout(screen?.ElementComposer);

                // We may have died between reopening the composer and re-composing it. Leaving it
                // half open would leave the screen unrendered, so put it back together.
                try
                {
                    GuiComposer composer = screen?.ElementComposer;
                    if (composer != null && !composer.Composed) composer.Compose(focusFirstElement: false);
                }
                catch (Exception recomposeError)
                {
                    BetterModsModSystem.Logger?.Error(recomposeError);
                }

                UnfilterAfterFailure(screen);
            }
        }

        /// <summary>
        /// The decoration did not happen, so there is no toolbar: drop any filter or sort and put every
        /// row back, so nothing is hidden by a control the player cannot see. Never throws.
        /// </summary>
        private static void UnfilterAfterFailure(GuiScreenMods screen)
        {
            try
            {
                toolbarShown = false;
                AbandonNativeLayout(screen?.ElementComposer);
                if (!ResetListViewIfActive()) return;

                GuiComposer composer = screen?.ElementComposer;
                if (composer == null || !composer.Composed) return;

                composer.GetCellList<ModCellEntry>(CellListKey)?.ReloadCells(ShownEntries());
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not clear the mod list filter.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>Shortest the mod list inset may be left, unscaled: one minimum-height row and its padding.</summary>
        private static double MinListHeight()
        {
            return ModCellLayout.MinUnscaledRowHeight() + 2.0 * ModCellLayout.UnscaledCellPadding;
        }

        /// <summary>
        /// <see cref="LoadedModVersions.ShortNotice"/> when the viewed profile points a mod at a
        /// version other than the one whose assembly this process is already holding, else null.
        /// <para>
        /// Read off the groups the <c>LoadModCells</c> postfix just published, so it is recomputed on
        /// every rebuild - which is also what puts it on screen the moment a version is picked, since
        /// picking one rebuilds the screen. It is a STATE, not an event: it stays up for as long as
        /// the profile is in that shape, and a cold launch that has never loaded a world never shows
        /// it, because nothing is resident to conflict with.
        /// </para>
        /// <para>
        /// Never for BetterMods: only its own notice row speaks for it, and it says nothing while the
        /// live state is unknown.
        /// </para>
        /// </summary>
        private static string OtherVersionAppliedNotice()
        {
            ModProfile hidden = ProfileStore.HiddenActiveProfile;
            if (hidden == null) return null;

            // One line in the 220-wide slot. The tab highlighted as active is a stand-in that
            // was never applied; Apply Profile is what puts a profile for this version in place.
            return Tr.T("Mods set by a {0} profile", ModUpdateRules.DisplayLine(ProfileGameVersionRules.Tag(hidden.GameVersion), 10)); // tr: notice in a narrow slot; {0} is a game version such as 1.21; max 32
        }

        private static string RestartNotice()
        {
            List<string> modIds = LoadedModVersions.ModIdsNeedingRestart(GroupsByModId.Values);
            modIds.RemoveAll(SharedModRule.IsShared);

            return LoadedModVersions.ShortNoticeFor(GroupsByModId.Values, modIds);
        }

        /// <summary>
        /// How much height the tab row may take out of the mod list.
        /// <para>
        /// A flat <see cref="RowShift"/> assumes the inset is tall, and vanilla's is
        /// <c>Max(300, windowHeight) / GUIScale - 190</c> unscaled - 110 at the engine's floor, which
        /// a fixed 34 would cut to 76, shorter than the ~94 minimum row
        /// (<see cref="ModCellLayout.MinUnscaledRowHeight"/>) the icon change raised it to. So the
        /// strip gives way first, down to <see cref="MinTabRowHeight"/>; below that there is no
        /// arrangement that leaves both usable and the strip is what stops shrinking, because a list
        /// the player can still scroll beats a tab row they cannot read.
        /// </para>
        /// </summary>
        private static double RowShiftFor(double insetHeight)
        {
            double minList = ModCellLayout.MinUnscaledRowHeight() + 2.0 * ModCellLayout.UnscaledCellPadding;

            return Math.Clamp(insetHeight - minList, MinTabRowHeight + TabRowGap, RowShift);
        }

        /// <summary>
        /// Narrows the vanilla dialog until it fits in the space right of the sidebar.
        /// <para>
        /// Vanilla sizes the list to <c>Max(400, W * 0.5)</c> screen pixels and the dialog 80 unscaled
        /// wider than that, then centres it in the space beside the 303-unscaled sidebar. Half the
        /// window plus 80 * scale does not fit beside 303 * scale once the window is narrower than
        /// roughly 766 * scale - a small window, a high GUI scale, and since 1.23 a HiDPI display,
        /// whose DPI scale is folded into <c>RuntimeEnv.GUIScale</c>. The overhang is then centred
        /// UNDER the sidebar, which is drawn over it and takes its clicks first.
        /// </para>
        /// <para>
        /// So every width that hangs off the content box is taken in by the same amount: the dialog
        /// background, the content box, the inset, the clip, the cell list, every cell already
        /// created, and the scrollbar's offset (<c>ElementStdBounds.VerticalScrollbar</c> baked the
        /// inset's right edge into it). The bottom buttons are aligned against the content box and
        /// follow it. It never widens anything, and the list never goes below
        /// <see cref="MinInsetWidth"/>: at that point the dialog stays that wide and
        /// <see cref="MenuLayout.CentredLeftPx"/> sits it flush against the sidebar, overhanging the
        /// right edge of the window rather than the sidebar.
        /// </para>
        /// <para>Never throws; on failure the vanilla width is left alone.</para>
        /// </summary>
        private static void FitBesideSidebar(
            GuiScreenMods screen, GuiComposer composer,
            ElementBounds contentBounds, ElementBounds insetBounds,
            ElementBounds clippingBounds, ElementBounds listBounds,
            GuiElementScrollbar scrollbar)
        {
            try
            {
                double guiScale = RuntimeEnv.GUIScale;
                if (!(guiScale > 0.01)) return;

                // dialogBase forks the content box's bounding parent as the dialog background; that
                // parent, not the content box, is what the root sizes itself around.
                ElementBounds backgroundBounds = contentBounds.ParentBounds;
                if (backgroundBounds == null || backgroundBounds == composer.Bounds) return;
                if (backgroundBounds.horizontalSizing != ElementSizing.Fixed || contentBounds.horizontalSizing != ElementSizing.Fixed) return;

                double windowWidth = screen.ScreenManager.GamePlatform.FramebufferSize.Width;
                double available = MenuLayout.AvailableWidthPx(screen, windowWidth);

                double excess = (composer.Bounds.OuterWidth - available) / guiScale;
                if (!(excess > 0.0)) return;

                double shrink = Math.Min(excess, insetBounds.fixedWidth - MinInsetWidth);
                if (!(shrink > 0.0)) return;

                // Fetched before anything is mutated, so a surprise here leaves the widths whole.
                GuiElementCellList<ModCellEntry> cellList = composer.GetCellList<ModCellEntry>(CellListKey);

                backgroundBounds.fixedWidth -= shrink;
                contentBounds.fixedWidth -= shrink;
                insetBounds.fixedWidth -= shrink;
                clippingBounds.fixedWidth -= shrink;
                listBounds.fixedWidth -= shrink;
                scrollbar.Bounds.fixedOffsetX -= shrink;

                // The cells were created by vanilla's own Compose, each with a fixed width copied
                // from the list at that moment (GuiElementCellList.AddCell). None has been drawn yet,
                // so their textures are baked at the new width; and a later ReloadCells (what
                // OnScreenLoaded does next) reads the list's width again by itself.
                if (cellList != null)
                {
                    foreach (IGuiElementCell cell in cellList.elementCells)
                    {
                        if (cell?.Bounds != null) cell.Bounds.fixedWidth -= shrink;
                    }
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not fit the mods screen beside the sidebar: {0}", e.Message);
            }
        }

        private static void ReParent(GuiComposer composer, ElementBounds bounds, ElementBounds newParent)
        {
            composer.Bounds.ChildBounds.Remove(bounds);
            bounds.ParentBounds = null;
            newParent.WithChild(bounds);
        }

        /// <summary>
        /// Hides vanilla's bottom-left "Browse Online Mods" button (<c>GuiScreenMods.InitGui</c> adds it
        /// with no key, so it is found by its localized label in the composer's interactive-element map).
        /// The button is a <c>GuiElementTextButton</c>, which renders itself and handles its own mouse in
        /// <c>RenderInteractiveElements</c>/<c>OnMouseDown*</c>, all guarded by <c>Visible</c> - so
        /// <c>Visible=false</c> removes it visually and as a click target with no composer rebake needed.
        /// Never throws; on any failure the vanilla button simply stays. True when it is hidden now - the
        /// slot is then free for Export / Import profile.
        /// </summary>
        private static bool HideVanillaBrowseButton(GuiComposer composer)
        {
            try
            {
                System.Reflection.FieldInfo field = AccessTools.Field(typeof(GuiComposer), "interactiveElements");
                if (!(field?.GetValue(composer) is System.Collections.IDictionary dict)) return false;

                string label = Lang.Get("Browse Online Mods");
                foreach (object value in dict.Values)
                {
                    if (value is GuiElementTextButton button && string.Equals(button.Text, label, StringComparison.Ordinal))
                    {
                        button.Visible = false;
                        return true;
                    }
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not hide the vanilla Browse Online Mods button: {0}", e.Message);
            }

            return false;
        }

        // ---------------------------------------------------------------- mod updates

        /// <summary>
        /// The update status line and its one button, on the "Installed mods" heading line.
        /// <para>
        /// That line is the only free space on the screen: the bottom row is vanilla's three buttons
        /// plus the centred Apply Profile, already crowded at narrow widths, and the tab row's right end
        /// is the read-only/restart notice slot. Vanilla draws nothing right of the heading, so the
        /// button is right-aligned to the content box (it follows <see cref="FitBesideSidebar"/>
        /// exactly as the bottom buttons do) and the status fills the gap between it and the heading,
        /// right-aligned and elided - dropped altogether when the gap is too small to read.
        /// </para>
        /// <para>Returns the bounds it added, for the caller to re-parent. Never throws.</para>
        /// </summary>
        private static List<ElementBounds> AddUpdateHeader(GuiScreenMods screen, GuiComposer composer, ElementBounds contentBounds, SelfUpdateNotice selfNotice)
        {
            List<ElementBounds> added = new List<ElementBounds>();

            try
            {
                double guiScale = RuntimeEnv.GUIScale;
                if (!(guiScale > 0.01)) guiScale = 1.0;

                string status = ModUpdateUi.HeaderStatus(GroupsByModId.Values, selfNotice, out double[] color, out string buttonLabel, out bool installs);
                UpdateButtonInstalls = installs;

                double headingRight = CairoFont.WhiteSmallishText().GetTextExtents(Lang.Get("Installed mods")).XAdvance / guiScale + HeaderGap;
                double statusRight = contentBounds.fixedWidth;

                // BetterMods' own entry to the online browser. Always on this row, rightmost, so the
                // update button (when there is one) and the status line sit to its left.
                string browseLabel = Tr.T("Browse mods online"); // tr: button in a crowded row; max 24
                double browseWidth = CairoFont.SmallButtonText().GetTextExtents(browseLabel).Width / guiScale + 1.0 + 2.0 * 8.0;
                ElementBounds browseBounds = ElementBounds.FixedSize(0.0, 26.0)
                    .WithFixedPadding(8.0, 2.0)
                    .WithAlignment(EnumDialogArea.RightFixed);
                browseBounds.fixedY = 0.0;

                GuiScreenMods browseTarget = screen;
                composer.AddSmallButton(browseLabel, () => OnBrowseOnline(browseTarget), browseBounds, EnumButtonStyle.Normal, BrowseButtonKey);
                added.Add(browseBounds);

                statusRight -= browseWidth + HeaderGap;
                // Running offset from the right edge, so each right-aligned button stacks to the left of
                // the one before it.
                double rightOffset = browseWidth + HeaderGap;

                // The install queue: 1-click installs from the mod DB website and the in-game browser's
                // queued installs (install needs the main menu). The button opens the queue panel, which
                // downloads nothing until its "Install all".
                int queuedCount = ModInstallQueue.Count;
                if (queuedCount > 0)
                {
                    string queuedLabel = Tr.N(queuedCount, "Install {0} queued", "Install {0} queued"); // tr: button in a crowded row: installs the mods waiting in the list; max 24
                    double queuedWidth = CairoFont.SmallButtonText().GetTextExtents(queuedLabel).Width / guiScale + 1.0 + 2.0 * 8.0;

                    ElementBounds queuedBounds = ElementBounds.FixedSize(0.0, 26.0)
                        .WithFixedPadding(8.0, 2.0)
                        .WithAlignment(EnumDialogArea.RightFixed)
                        .WithFixedAlignmentOffset(-rightOffset, 0.0);
                    queuedBounds.fixedY = 0.0;

                    GuiScreenMods queuedTarget = screen;
                    composer.AddSmallButton(queuedLabel, () => OnInstallQueued(queuedTarget), queuedBounds, EnumButtonStyle.Normal, QueuedInstallButtonKey);
                    added.Add(queuedBounds);

                    statusRight -= queuedWidth + HeaderGap;
                    rightOffset += queuedWidth + HeaderGap;
                }

                // The config files no installed mod claims. Only when there are some, and only where it
                // still clears the heading on the left; a card's "Settings" covers every other file.
                ConfigFileGroup otherConfigs = ConfigCatalogCache.OtherGroup;
                if (otherConfigs != null)
                {
                    double otherWidth = CairoFont.SmallButtonText().GetTextExtents(OtherConfigsLabel).Width / guiScale + 1.0 + 2.0 * 8.0;
                    if (statusRight - otherWidth - HeaderGap >= headingRight)
                    {
                        ElementBounds otherBounds = ElementBounds.FixedSize(0.0, 26.0)
                            .WithFixedPadding(8.0, 2.0)
                            .WithAlignment(EnumDialogArea.RightFixed)
                            .WithFixedAlignmentOffset(-rightOffset, 0.0);
                        otherBounds.fixedY = 0.0;

                        GuiScreenMods otherTarget = screen;
                        composer.AddSmallButton(OtherConfigsLabel, () =>
                        {
                            OpenConfigEditor(otherTarget, otherConfigs);
                            return true;
                        }, otherBounds, EnumButtonStyle.Normal, OtherConfigsButtonKey);
                        added.Add(otherBounds);

                        statusRight -= otherWidth + HeaderGap;
                        rightOffset += otherWidth + HeaderGap;
                    }
                }

                if (buttonLabel != null)
                {
                    // AutoBoxSize grows a button to its text's width / scale + 1; padding on top.
                    double buttonWidth = CairoFont.SmallButtonText().GetTextExtents(buttonLabel).Width / guiScale + 1.0 + 2.0 * 8.0;

                    ElementBounds buttonBounds = ElementBounds.FixedSize(0.0, 26.0)
                        .WithFixedPadding(8.0, 2.0)
                        .WithAlignment(EnumDialogArea.RightFixed)
                        .WithFixedAlignmentOffset(-rightOffset, 0.0);
                    buttonBounds.fixedY = 0.0;

                    GuiScreenMods target = screen;
                    composer.AddSmallButton(buttonLabel, () => OnUpdateButton(target, installs), buttonBounds, EnumButtonStyle.Normal, UpdateButtonKey);
                    added.Add(buttonBounds);

                    statusRight -= buttonWidth + HeaderGap;
                    rightOffset += buttonWidth + HeaderGap;
                }

                // Diagnostics, leftmost and last: only while it clears the heading AND leaves the update status
                // (when there is one) its minimum width - it never pushes anything else off the row.
                double diagnosticsWidth = CairoFont.SmallButtonText().GetTextExtents(Diagnostics.DiagnosticsEntryRules.ButtonLabel).Width / guiScale + 1.0 + 2.0 * 8.0;
                double keepForStatus = string.IsNullOrEmpty(status) ? 0.0 : MinStatusWidth;
                if (statusRight - diagnosticsWidth - HeaderGap >= headingRight + keepForStatus)
                {
                    ElementBounds DiagnosticsBounds() => ElementBounds.FixedSize(diagnosticsWidth - 2.0 * 8.0, 26.0)
                        .WithFixedPadding(8.0, 2.0)
                        .WithAlignment(EnumDialogArea.RightFixed)
                        .WithFixedAlignmentOffset(-rightOffset, 0.0);

                    ElementBounds diagnosticsBounds = DiagnosticsBounds();
                    diagnosticsBounds.fixedY = 0.0;
                    ElementBounds diagnosticsHover = DiagnosticsBounds();
                    diagnosticsHover.fixedY = 0.0;

                    AddDiagnosticsButton(screen, composer, diagnosticsBounds, diagnosticsHover);
                    added.Add(diagnosticsBounds);
                    added.Add(diagnosticsHover);

                    statusRight -= diagnosticsWidth + HeaderGap;
                    rightOffset += diagnosticsWidth + HeaderGap;
                }

                double statusWidth = statusRight - headingRight;
                if (!string.IsNullOrEmpty(status) && statusWidth >= MinStatusWidth)
                {
                    CairoFont font = CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Right);
                    if (color != null) font.WithColor(color);

                    string line = ModCellLayout.Elide(ModUpdateRules.DisplayLine(status, 200), font, GuiElement.scaled(statusWidth));

                    ElementBounds statusBounds = ElementBounds.Fixed(EnumDialogArea.LeftTop, headingRight, 7.0, statusWidth, 18.0);
                    composer.AddStaticText(line, font, statusBounds, UpdateStatusKey);
                    added.Add(statusBounds);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not show the mod update status: {0}", e.Message);
            }

            return added;
        }

        /// <summary>
        /// The header button: install every offered update for the profile on screen, or check again.
        /// A button handler, so the rebuild that shows the new state is deferred like every other one
        /// (the service raises its change on the next frame).
        /// </summary>
        private static bool OnUpdateButton(GuiScreenMods screen, bool install)
        {
            try
            {
                if (install) StartUpdates(screen, new List<ModVersionGroup>(GroupsByModId.Values));
                else ModUpdateService.Recheck();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] The mod update button failed.");
                BetterModsModSystem.Logger?.Error(e);
            }

            return true;
        }

        /// <summary>
        /// The header's "Browse mods online" button: opens the main-menu mod DB browser
        /// (<see cref="GuiScreenModDbBrowser"/>) on the next frame. A button handler, so the screen is
        /// loaded off the composer walk. The browser returns here with <c>LoadScreen</c> and sets the
        /// re-entry guard itself, so the tab and scroll survive the round trip.
        /// </summary>
        private static bool OnBrowseOnline(GuiScreenMods screen)
        {
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    if (screen == null || !screen.IsOpened) return;

                    ScreenManager manager = screen.ScreenManager;
                    manager.LoadScreen(new GuiScreenModDbBrowser(manager, screen));
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not open the online mod browser.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });

            return true;
        }

        /// <summary>
        /// The "Install N queued" header button: opens the install queue panel
        /// (<see cref="GuiScreenModInstallQueue"/>) over this screen - 1-click installs from the mod DB
        /// website and the installs the in-game browser queued while a world was open. Nothing is
        /// downloaded until the panel's "Install all". A button handler, so the panel is pushed on the
        /// next frame.
        /// </summary>
        private static bool OnInstallQueued(GuiScreenMods screen)
        {
            OpenInstallQueue(screen);
            return true;
        }

        // ---------------------------------------------------------------- mod cards

        /// <summary>
        /// Dresses one row for this screen: tooltip, update marker, "Open mod page" and - this is the
        /// one surface that installs - the "Update to x" button. Called from the <c>LoadModCells</c>
        /// postfix, before the cell exists. Never throws.
        /// </summary>
        public static void DressCard(GuiScreenMods screen, ModCellEntry cell, ModVersionGroup group)
        {
            ModCardContent.Apply(cell, group, new ModCardActions
            {
                Install = target => StartRowUpdate(screen, target),
                InstallOlderRelease = target => ConfirmOlderRelease(screen, target),
                OpenPage = modId => OpenModPage(screen, modId),
                FixDependencies = target => FixDependencies(screen, target),
                AddShortcut = () => AddShortcut(screen),
                CopySteamOptions = () => CopySteamOptions(screen),
                OpenConfig = configs => OpenConfigEditor(screen, configs),
                PurgeVersions = PurgeExclusion(group, out _) == null ? target => PurgeUnusedVersions(screen, target) : null,
                ToggleDiagnostics = () => ToggleDiagnostics(screen),
                CanDownload = true,
                Dependencies = dependencyView
            });
        }

        /// <summary>
        /// Opens the config editor (<see cref="GuiScreenConfigEditor"/>) for one mod's files, or the
        /// "Other configs" group, on the next frame: callers are a card button (the row's mouse-up)
        /// and a header button, both inside the composer's walk. Leaving the editor comes back here
        /// as a re-entry, so the tab and scroll survive. Never throws.
        /// </summary>
        internal static void OpenConfigEditor(GuiScreenMods screen, ConfigFileGroup configs)
        {
            if (configs == null || configs.Files.Count == 0) return;

            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    if (screen == null || !screen.IsOpened) return;

                    ScreenManager manager = screen.ScreenManager;
                    manager.LoadScreen(new GuiScreenConfigEditor(manager, screen, configs, () =>
                    {
                        try
                        {
                            SuppressNextViewReset();
                            manager.LoadScreen(screen);
                        }
                        catch (Exception e)
                        {
                            BetterModsModSystem.Logger?.Error("[BetterMods] Could not return to the mods screen.");
                            BetterModsModSystem.Logger?.Error(e);
                        }
                    }));
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not open the config editor.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }

        /// <summary>
        /// A card's warning-coloured "Update to x (1.22)": a release tagged only for an older game
        /// version. Never installed without asking - the question is a screen of its own, pushed on the
        /// next frame (this runs from the row's mouse-up, inside the composer's walk). The profile is
        /// captured now, at the click, like every other install.
        /// </summary>
        private static void ConfirmOlderRelease(GuiScreenMods screen, ModVersionGroup group)
        {
            UpdateOffer offer = ModUpdateService.OfferFor(group);
            if (offer == null || !offer.IsOlderGameVersionOffer || offer.Installing) return;

            string modId = group.ModId;
            string profileId = ViewedProfileId;

            string body = OtherGameVersionBody(group, offer.TargetVersion, offer.OlderGameVersion, offer, out string title);

            ShowConfirm(screen, title, body, Tr.T("Install"), confirmed =>
            {
                if (!confirmed) return;

                // Re-read after the return trip: OnScreenLoaded republished the groups.
                if (!GroupsByModId.TryGetValue(modId, out ModVersionGroup fresh)) fresh = group;
                if (ModUpdateService.StartInstall(new List<ModVersionGroup> { fresh }, profileId, includeOlderGameVersion: true) > 0)
                {
                    screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
                }
            }, PopupKinds.InstallOtherGameVersion);
        }

        /// <summary>
        /// The question asked before installing a release that is not tagged for the running game
        /// version - the card's tier-2 "Update to x (1.22)" and the version picker's warning-hinted
        /// rows alike. <paramref name="taggedFor"/> null means the release carries no game-version tag.
        /// <paramref name="offer"/> (may be null) adds the installed release's retraction, as before.
        /// </summary>
        private static string OtherGameVersionBody(ModVersionGroup group, string targetVersion, string taggedFor, UpdateOffer offer, out string title)
        {
            string target = ModUpdateRules.DisplayLine(targetVersion, 40);
            string running = ModUpdateRules.DisplayLine(ModUpdateService.GameVersionChecked, 30);
            string name = ModUpdateRules.DisplayLine(group.Selected?.Info?.Name ?? group.ModId, 60);
            string tagged = string.IsNullOrWhiteSpace(taggedFor) ? null : ModUpdateRules.DisplayLine(taggedFor, 30);

            title = tagged != null ? Tr.T("Install a release made for {0}?", tagged) : Tr.T("Install an untagged release?"); // tr: dialog title; {0} is a game version

            string release = Vtml(name) + " " + Vtml(target);
            string tested = tagged != null
                // tr: {0} is a mod and its version, {1} and {2} are game versions
                ? Tr.T("<strong>{0}</strong> is tagged for game version <strong>{1}</strong>, not for {2}. It has not been marked as tested on this version and may not work.", release, Vtml(tagged), Vtml(running))
                // tr: {0} is a mod and its version, {1} a game version
                : Tr.T("<strong>{0}</strong> is not tagged for any game version, so it has not been marked as tested on {1} and may not work.", release, Vtml(running));

            string retracted = "";
            if (offer?.Retracted == true)
            {
                retracted = (string.IsNullOrEmpty(offer.RetractionReason)
                    ? Tr.T("The installed release was retracted on the mod DB.")
                    : Tr.T("The installed release was retracted on the mod DB: {0}", Vtml(offer.RetractionReason))) + "\n\n";
            }

            return tested + "\n\n" + retracted +
                (SharedModRule.IsShared(group.ModId)
                    ? Tr.T("Every profile shares one BetterMods version. If BetterMods is on, they all switch to this one; restart the game before loading a world.")
                    : Tr.T("Only the profile you are viewing switches to it; every other profile keeps the version it has.")) +
                " " + Tr.T("The installed version stays on disk.") + "\n\n" + Tr.T("Install it anyway?");
        }

        /// <summary>
        /// The version picker's greyed-out mod DB release: download and install exactly that version
        /// with the update installer, then switch the viewed profile - and only it - to it, as Update
        /// does. A release not tagged for the running game version asks first, with the tier-2
        /// question. Runs from the picker's mouse-down, inside the composer's walk: the install raises
        /// its change on the next frame and the question is a screen pushed on the next frame.
        /// </summary>
        private static void InstallPickedVersion(GuiScreenMods screen, ModVersionGroup group, VersionRow row, string profileId)
        {
            if (group == null || row?.Version == null) return;

            string modId = group.ModId;
            string version = row.Version;

            if (row.Compatible)
            {
                if (ModUpdateService.StartVersionInstall(group, version, profileId)) screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
                return;
            }

            string body = OtherGameVersionBody(group, version, row.TaggedFor, null, out string title);

            ShowConfirm(screen, title, body, Tr.T("Install"), confirmed =>
            {
                if (!confirmed) return;

                // Re-read after the return trip: OnScreenLoaded republished the groups.
                if (!GroupsByModId.TryGetValue(modId, out ModVersionGroup fresh)) fresh = group;
                if (ModUpdateService.StartVersionInstall(fresh, version, profileId))
                {
                    screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
                }
            }, PopupKinds.InstallOtherGameVersion);
        }

        /// <summary>
        /// BetterMods' own card's "Add Shortcut". Runs from the row's click delegate, inside the
        /// composer's walk, so the rebuild that turns the button disabled (or puts a failure in the
        /// tab-row notice slot) is deferred.
        /// </summary>
        private static void AddShortcut(GuiScreenMods screen)
        {
            Startup.StartupOffer.AddShortcut();
            screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
            RebuildDeferred(screen);
        }

        /// <summary>
        /// BetterMods' own card's "Copy Steam launch options". The outcome goes on the header's status line
        /// (which rebuilds the screen on the next frame) and in a toast, since the native header may not show
        /// the status line at all.
        /// </summary>
        private static void CopySteamOptions(GuiScreenMods screen)
        {
            bool copied = Startup.StartupOffer.CopySteamOptions(null, out string headline, out string reason);
            ModUpdateService.ReportSummary(copied ? headline : Startup.StartupOffer.SteamFailureText(reason), isError: !copied);

            if (copied) BetterModsToast.ShowInfo(headline);
            else BetterModsToast.ShowError(headline, reason, null);

            screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
        }

        /// <summary>
        /// A card's "Fix dependencies": the installed part runs now (profile writes, mirrored into
        /// <c>ClientSettings</c> when the viewed profile is the active one - what this screen's own
        /// toggle does), downloads follow in the background. The rebuild that shows the result is
        /// deferred like every other one (the outcome is reported through the update status line,
        /// which raises its change on the next frame).
        /// </summary>
        private static void FixDependencies(GuiScreenMods screen, ModVersionGroup group)
        {
            if (group == null) return;

            string profileId = ViewedProfileId;
            bool started = DependencyFixService.Start(group.ModId, profileId, new DependencyFixSurface
            {
                Groups = MenuGroupsFor,
                AfterProfileEdit = MirrorToClientSettingsIfActive,
                CanDownload = true,
                Confirm = (title, body, label, answer) => ShowConfirm(currentScreen, title, body, label, answer, PopupKinds.InstallOtherGameVersion),
                Report = (text, isError) => ModUpdateService.ReportSummary(text.Local, isError)
            });

            if (started) screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
        }

        /// <summary>Every installed mod, grouped for <paramref name="profileId"/> - what this screen's rows are built from.</summary>
        private static List<ModVersionGroup> MenuGroupsFor(string profileId)
        {
            List<ModContainer> mods = new List<ModContainer>();
            foreach (ModContainer mod in InstalledModScanner.MenuMods(ClientProgram.screenManager, out bool _))
            {
                if (mod?.Info != null) mods.Add(mod);
            }

            return ModGrouping.Build(mods, profileId);
        }

        /// <summary>
        /// Asks a yes/no question over the mods screen, on the next frame, and comes back to it with
        /// tab and scroll kept (a re-entry, like the external-link confirmation). The answer runs after
        /// the mods screen is back. Answers false - without asking - when the mods screen is not the
        /// one open any more. Never throws.
        /// </summary>
        private static void ShowConfirm(GuiScreenMods screen, string title, string body, string confirmLabel, Action<bool> answer, string popupKind = PopupKinds.Other)
        {
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    if (screen == null || !screen.IsOpened)
                    {
                        answer?.Invoke(false);
                        return;
                    }

                    ScreenManager manager = screen.ScreenManager;
                    manager.LoadScreen(new GuiScreenBetterModsConfirm(title, body, confirmLabel, confirmed =>
                    {
                        try
                        {
                            SuppressNextViewReset();
                            manager.LoadScreen(screen);
                        }
                        catch (Exception e)
                        {
                            BetterModsModSystem.Logger?.Error("[BetterMods] Could not return to the mods screen.");
                            BetterModsModSystem.Logger?.Error(e);
                        }

                        answer?.Invoke(confirmed);
                    }, manager, screen, popupKind));
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not show a confirmation.");
                    BetterModsModSystem.Logger?.Error(e);

                    try
                    {
                        answer?.Invoke(false);
                    }
                    catch (Exception inner)
                    {
                        BetterModsModSystem.Logger?.Error(inner);
                    }
                }
            });
        }

        private static string Vtml(string text)
        {
            return string.IsNullOrEmpty(text) ? "" : text.Replace("<", "&lt;").Replace(">", "&gt;");
        }

        /// <summary>
        /// A card's "Update to x" button. Runs from the row's left-click delegate, i.e. inside the
        /// composer's element walk - nothing here rebuilds inline (the service raises its change on
        /// the next frame).
        /// </summary>
        private static void StartRowUpdate(GuiScreenMods screen, ModVersionGroup group)
        {
            if (group == null) return;
            StartUpdates(screen, new List<ModVersionGroup> { group });
        }

        /// <summary>
        /// A card's "Open mod page" button. The page address is resolved on the next frame or two
        /// (<see cref="ModPageLinks"/>), then, by <see cref="ModPageLinks.Classify"/>:
        /// <list type="bullet">
        /// <item><b>Trusted</b> host - opens in the browser straight away; the screen stays put.</item>
        /// <item><b>Untrusted</b> - BetterMods' own question (Cancel / Always trust &lt;host&gt; / Open),
        /// then back to this screen.</item>
        /// <item><b>Untrustable</b> - the game's own <c>Gui.OpenLink</c>, i.e. vanilla's confirmation
        /// screen, exactly as before.</item>
        /// </list>
        /// Both questions return with <c>LoadScreen(this)</c> - a re-entry, so it must keep the tab and
        /// the scroll position like every other bounce through another screen. Dropped if the player
        /// has left this screen by the time the address arrives.
        /// <para>
        /// <paramref name="then"/> (optional) runs once the mods screen is back on top after a trusted
        /// open or BetterMods' own question - the profile import's summary uses it to come back. It does
        /// not run after vanilla's confirmation, whose return BetterMods does not see.
        /// </para>
        /// </summary>
        internal static void OpenModPage(GuiScreenMods screen, string modId, Action then = null)
        {
            ModPageLinks.Open(modId, url =>
            {
                if (screen == null || !screen.IsOpened) return;

                switch (ModPageLinks.Classify(url, out string host))
                {
                    case ModPageTrust.Trusted:
                        if (!ModPageLinks.OpenTrusted(url)) BetterModsModSystem.Logger?.Warning("[BetterMods] The mod page was not opened: {0}", url);
                        then?.Invoke();
                        return;

                    case ModPageTrust.Untrusted:
                        AskToOpenModPage(screen, url, host, then);
                        return;

                    default:
                        SuppressNextViewReset();
                        screen.ScreenManager.api.Gui.OpenLink(url);
                        return;
                }
            });
        }

        /// <summary>
        /// The first-click question for a mod page on a host the player has not trusted yet. Already
        /// on the main thread, outside any mouse handler (<see cref="ModPageLinks.Open"/> posts its
        /// callback), so the screen swap is safe here.
        /// </summary>
        private static void AskToOpenModPage(GuiScreenMods screen, string url, string host, Action then = null)
        {
            ScreenManager manager = screen.ScreenManager;
            string body = Tr.T("Open this mod page in your browser?") + "\n\n" + Vtml(url) +
                          "\n\n<font opacity=\"0.6\">" +
                          // tr: {0} is a web site; "Always trust {0}" is the button below the text, "Settings" an entry in a mod's menu
                          Tr.T("Always trust {0} opens mod pages on {0} without asking from now on. To undo it, open Settings on the BetterMods card.", Vtml(host)) +
                          "</font>";

            string trustLabel = Tr.T("Always trust {0}", host); // tr: button; {0} is a web site
            manager.LoadScreen(new GuiScreenBetterModsConfirm(Tr.T("Open mod page"), body, Tr.T("Open"), trustLabel, choice =>
            {
                try
                {
                    SuppressNextViewReset();
                    manager.LoadScreen(screen);
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not return to the mods screen.");
                    BetterModsModSystem.Logger?.Error(e);
                }

                bool opened = choice switch
                {
                    BetterModsConfirmChoice.Confirm => ModPageLinks.OpenOnce(url),
                    BetterModsConfirmChoice.Extra => ModPageLinks.TrustAndOpen(url, host),
                    _ => true
                };

                if (!opened) BetterModsModSystem.Logger?.Warning("[BetterMods] The mod page was not opened: {0}", url);
                then?.Invoke();
            }, manager, screen, popupKind: PopupKinds.OpenModPage));
        }

        /// <summary>
        /// Adds the cards' hover tooltip and returns its bounds for the caller to re-parent, or null
        /// when the card is not drawn on this build (vanilla rows keep their own detail text). Never
        /// throws.
        /// </summary>
        private static ElementBounds AddCardTooltip(GuiScreenMods screen, GuiComposer composer, ElementBounds clippingBounds)
        {
            try
            {
                if (!ModCellLayout.CardLayoutAvailable) return null;

                ElementBounds bounds = ElementBounds.Fixed(0.0, 0.0, 1.0, 1.0);
                GuiElementModCardTooltip tooltip = new GuiElementModCardTooltip(
                    composer.Api, bounds, clippingBounds,
                    () => composer.GetCellList<ModCellEntry>(CellListKey),
                    () => !screen.IsOpened || PopupOpen(screen));

                composer.AddInteractiveElement(tooltip, GuiElementModCardTooltip.ElementKey);
                return bounds;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not add the mod card tooltip: {0}", e.Message);
                return null;
            }
        }

        /// <summary>
        /// Starts installing, for the VIEWED profile: when each file lands, that profile - and no other
        /// - switches to it (BetterMods itself is shared by all of them). Captured now, at the click, so switching tabs during a download cannot
        /// redirect the result to a profile the player was not looking at when they asked.
        /// </summary>
        private static void StartUpdates(GuiScreenMods screen, List<ModVersionGroup> groups)
        {
            if (ModUpdateService.StartInstall(groups, ViewedProfileId) > 0)
            {
                screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
            }
        }

        private static void InstallUpdateListener()
        {
            if (updateListenerInstalled) return;
            updateListenerInstalled = true;
            ModUpdateService.Changed += OnUpdatesChanged;
        }

        /// <summary>
        /// The update state moved - a check answered, an install progressed or finished. The status and
        /// the badges are baked into the composer and the cell textures, so the screen is rebuilt,
        /// keeping tab and scroll position. Coalesced to one rebuild per frame, and held back while a
        /// popup is open: a rebuild would close the version picker, or throw away a half-typed profile
        /// name.
        /// </summary>
        private static void OnUpdatesChanged()
        {
            GuiScreenMods screen = currentScreen;
            if (screen == null || !screen.IsOpened || updateRefreshQueued) return;

            updateRefreshQueued = true;
            ScreenManager.EnqueueMainThreadTask(() => RefreshForUpdates(screen));
        }

        private static void RefreshForUpdates(GuiScreenMods screen)
        {
            try
            {
                updateRefreshQueued = false;
                if (screen == null || !screen.IsOpened) return;

                if (PopupOpen(screen))
                {
                    updateRefreshQueued = true;
                    ScreenManager.EnqueueCallBack(() => RefreshForUpdates(screen), 300, "bettermods-update-refresh");
                    return;
                }

                Rebuild(screen, reloadMods: false);
            }
            catch (Exception e)
            {
                updateRefreshQueued = false;
                BetterModsModSystem.Logger?.Error("[BetterMods] Refreshing the mods screen for mod updates failed.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>Whether the version picker or the rename panel is open on the screen.</summary>
        internal static bool PopupOpen(GuiScreenMods screen)
        {
            GuiComposer composer = screen?.ElementComposer;
            if (composer == null) return false;

            if (composer.GetElement(VersionMenuKey) is GuiElementVersionMenu menu && menu.IsOpened) return true;
            if (composer.GetElement(RowMenuKey) is GuiElementVersionMenu rowMenu && rowMenu.IsOpened) return true;
            return composer.GetElement(RenamePanelKey) is GuiElementRenamePanel panel && panel.IsOpen;
        }

        // ---------------------------------------------------------------- handlers

        /// <summary>
        /// A profile tab was clicked. Every branch that rebuilds does so DEFERRED: this runs from
        /// inside <c>GuiComposer.OnMouseDown</c>, which keeps walking <c>interactiveElements</c>
        /// after a handler returns, so rebuilding inline would hand a mouse-down to every element
        /// after the tab strip - all of them already disposed. The in-game dialog's equivalent has
        /// always deferred; this one used not to.
        /// </summary>
        private static void OnTabAction(GuiScreenMods screen, int index, EnumMouseButton button)
        {
            try
            {
                List<ModProfile> profiles = ProfileStore.Profiles;

                if (index >= profiles.Count)
                {
                    // The trailing "+" tab: clone whatever is being viewed and switch to it.
                    if (button != EnumMouseButton.Left) return;

                    ModProfile created = ProfileStore.CreateProfile(null, ViewedProfileId);
                    if (created != null) SetViewedProfile(created.Id);
                    ReportWriteProblem();
                    RebuildDeferred(screen);
                    return;
                }

                ModProfile profile = profiles[index];

                // Right-click opens rename/delete; middle and the rest are deliberately inert.
                if (button == EnumMouseButton.Right)
                {
                    OpenRenamePanel(screen, index, profile);
                    return;
                }

                if (button != EnumMouseButton.Left) return;

                SetViewedProfile(profile.Id);
                RebuildDeferred(screen);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Profile tab click failed.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>
        /// Drops the rename/delete panel out of the tab that was right-clicked. Nothing is rebuilt
        /// until the panel actually reports a change - opening it is not an edit.
        /// </summary>
        private static void OpenRenamePanel(GuiScreenMods screen, int index, ModProfile profile)
        {
            GuiComposer composer = screen?.ElementComposer;
            if (composer == null || profile == null) return;

            GuiElementProfileTabs tabs = composer.GetElement(TabsElementKey) as GuiElementProfileTabs;
            GuiElementRenamePanel panel = composer.GetElement(RenamePanelKey) as GuiElementRenamePanel;
            if (tabs == null || panel == null) return;

            // The tab strip is added before the version picker, so the picker never saw the click
            // that opened this panel and would otherwise stay hanging over the list.
            (composer.GetElement(VersionMenuKey) as GuiElementVersionMenu)?.CloseMenu();
            (composer.GetElement(RowMenuKey) as GuiElementVersionMenu)?.CloseMenu();

            panel.OpenFor(tabs, index, profile.Id, profile.Name, () =>
            {
                ReportWriteProblem();
                RebuildDeferred(screen);
            });
        }

        private static bool OnApplyProfile(GuiScreenMods screen)
        {
            string profileId = ViewedProfileId;
            List<ModContainer> installed = InstalledModScanner.MenuMods(screen.ScreenManager, out bool _);
            if (!LicenseGate.AskBeforeApply(profileId, installed, () => ApplyProfile(screen, profileId))) ApplyProfile(screen, profileId);
            return true;
        }

        private static void ApplyProfile(GuiScreenMods screen, string profileId)
        {
            try
            {
                ProfileStore.ApplyProfile(profileId);
                ReportWriteProblem();

                // Deferred like every other rebuild, and for the same reason: this is a button
                // handler, so it runs from inside GuiComposer's element-table walk (vanilla buttons
                // fire from OnMouseUpOnElement, which iterates exactly as OnMouseDown does).
                // reloadMods:true is what the vanilla "Reload Mods" button does - the mod list has to
                // be re-verified against the ClientSettings that ApplyProfile just wrote.
                RebuildDeferred(screen, reloadMods: true);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Applying profile '{0}' failed.", profileId);
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>
        /// Rebuilds the screen for the profile now being viewed. OnScreenLoaded re-runs InitGui and
        /// reloads the cells, which is exactly the refresh we need - it just must not be mistaken
        /// for a fresh open, or it would snap the view back to the active profile.
        /// <para>
        /// Private on purpose: every caller is a click handler, and a click handler must go through
        /// <see cref="RebuildDeferred"/>.
        /// </para>
        /// <para>
        /// <paramref name="reloadMods"/> adds the <c>ScreenManager.loadMods()</c> that vanilla's
        /// "Reload Mods" button does. Only Apply Profile needs it: it is the one rebuild that follows
        /// a <c>ClientSettings</c> write, so it is the one where the containers' status and error
        /// state are stale.
        /// </para>
        /// </summary>
        private static void Rebuild(GuiScreenMods screen, bool reloadMods)
        {
            SuppressNextViewReset();
            if (reloadMods) screen.ScreenManager.loadMods();
            screen.OnScreenLoaded();
        }

        /// <summary>
        /// Rebuilds on the next frame rather than inline. Every caller runs from inside the
        /// composer's element-table walk - the version picker reporting a selection, the rename panel
        /// reporting an edit, a tab click, the Apply Profile button - and that loop keeps iterating
        /// after a handler returns; disposing and rebuilding that composer underneath it would hand
        /// mouse events to disposed elements.
        /// </summary>
        private static void RebuildDeferred(GuiScreenMods screen, bool reloadMods = false)
        {
            ICoreClientAPI api = screen?.ElementComposer?.Api;
            if (api == null)
            {
                Rebuild(screen, reloadMods);
                return;
            }

            api.Event.EnqueueMainThreadTask(() =>
            {
                try
                {
                    // The player may have left the screen in the meantime.
                    if (!screen.IsOpened) return;
                    Rebuild(screen, reloadMods);
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Rebuilding the mods screen failed.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            }, "bettermods-rebuild-modsscreen");
        }
    }
}
