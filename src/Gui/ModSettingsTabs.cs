using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BetterMods.Config;
using BetterMods.Localization;
using BetterMods.Updates;
using Cairo;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods.Gui
{
    /// <summary>
    /// One tab per mod with settings in the stock Settings window (<c>GuiCompositeSettings</c>), after
    /// vanilla's tabs, in the main menu and in game. The game edge: which tabs exist is
    /// <see cref="ModSettingsTabRules"/>, where they go and how they page is
    /// <see cref="SettingsTabLayout"/>, and the tab body is the shared <see cref="ConfigEditor"/> behind
    /// a third <see cref="ConfigEditorHost"/>.
    /// <para>
    /// Hooked by <c>Patches\GuiCompositeSettingsPatches</c> (NOTES, "Settings window"): after vanilla's
    /// private <c>updateButtonBounds</c> the row is laid out - mod tabs from the last vanilla tab to the
    /// window's edge (main menu, a fixed 950 wide) or to a row end that leaves the in-game Back button
    /// after them (in game the window is as wide as its tab row, so moving Back widens it, up to
    /// <see cref="InGamePreferredRowEnd"/> or the screen); after the private <c>ComposerHeader</c> the
    /// tabs (and the paging arrows) are added to the header composer it built and their toggle state
    /// set from <c>currentTab</c>. A mod tab body calls <c>ComposerHeader</c> itself with
    /// <see cref="ModSettingsTabRules.TabKey"/>, adds the editor, composes, and hands the composer to the
    /// host's <c>LoadComposer</c> - exactly what vanilla's tab methods do. Before the window opens
    /// (<c>OpenSettingsMenu</c>) the tabs' unsaved edits are dropped.
    /// </para>
    /// <para>
    /// Every rebuild of a mod tab (a tab click, an arrow, the editor asking) is deferred to the next
    /// frame with <c>ScreenManager.EnqueueMainThreadTask</c>: they all start inside a composer's element
    /// walk (NOTES, GUI). A rebuild that would land after the player moved to a vanilla tab is dropped.
    /// </para>
    /// <para>
    /// Only vanilla's own window: the handler's runtime type must be exactly <c>GuiScreenSettings</c> or
    /// <c>GuiDialogEscapeMenu</c> and the header composer named as vanilla names it
    /// (<see cref="SettingsHeaderGate"/>); a subclass such as BetterUIX's <c>GuiScreenUixSettings</c> gets
    /// a vanilla header. Every deferred rebuild checks it again against the composer on show.
    /// </para>
    /// <para>
    /// Never throws out. A failure leaves the window vanilla: no mod tabs in the header, or the last
    /// vanilla tab shown instead of a mod tab that could not be built.
    /// </para>
    /// </summary>
    internal static class ModSettingsTabs
    {
        private const string DialogName = "bettermods-modsettings";
        private const string TabElementPrefix = "bettermods-modtab-";
        private const string PrevKey = "bettermods-modtab-prev";
        private const string NextKey = "bettermods-modtab-next";

        /// <summary>Vanilla's gap between two tabs (<c>FixedRightOf(..., 15.0)</c>).</summary>
        private const double TabGap = 15.0;

        /// <summary>Vanilla's gap before the in-game Back button (<c>FixedRightOf(..., 25.0)</c>).</summary>
        private const double BackGap = 25.0;

        /// <summary>Vanilla's tab width is its text plus this.</summary>
        private const double TabTextPadding = 15.0;

        private const double TabHeight = 40.0;
        private const double MinTabWidth = 40.0;
        private const double MaxTabWidth = 190.0;
        private const double ArrowWidth = 34.0;

        /// <summary>The main-menu window's content box (<c>ElementBounds.Fixed(0, 0, 950, 740)</c> in <c>ComposerHeader</c>).</summary>
        private const double MenuWidth = 950.0;

        private const double MenuHeight = 740.0;

        /// <summary>How far the in-game tab row may grow for mod tabs (the menu window's width).</summary>
        private const double InGamePreferredRowEnd = 950.0;

        /// <summary>In game the window is the Back button's right edge plus this (<c>ComposerHeader</c>).</summary>
        private const double InGameRightMargin = 35.0;

        /// <summary>The in-game window sits this far from the top of the screen (<c>WithFixedPosition(0, 75)</c>).</summary>
        private const double InGameTop = 75.0;

        /// <summary>Where vanilla's tab bodies start (82-90 below the tab row's top; in game the row's highlight ends at 80).</summary>
        private const double ContentTop = 85.0;

        private const double TitleHeight = 26.0;
        private const double NoteHeight = 20.0;

        private static readonly AccessTools.FieldRef<GuiCompositeSettings, IGameSettingsHandler> HandlerRef =
            GameFields.Ref<GuiCompositeSettings, IGameSettingsHandler>("handler", "the Settings window gets no mod tabs");

        private static readonly AccessTools.FieldRef<GuiCompositeSettings, bool> OnMainscreenRef =
            GameFields.Ref<GuiCompositeSettings, bool>("onMainscreen", "the Settings window gets no mod tabs");

        private static readonly AccessTools.FieldRef<GuiCompositeSettings, GuiComposer> ComposerRef =
            GameFields.Ref<GuiCompositeSettings, GuiComposer>("composer");

        private static readonly AccessTools.FieldRef<GuiCompositeSettings, ElementBounds> InterfaceButtonRef =
            GameFields.Ref<GuiCompositeSettings, ElementBounds>("iButtonBounds", "the Settings window gets no mod tabs");

        private static readonly AccessTools.FieldRef<GuiCompositeSettings, ElementBounds> DeveloperButtonRef =
            GameFields.Ref<GuiCompositeSettings, ElementBounds>("dButtonBounds", "the Settings window gets no mod tabs");

        private static readonly AccessTools.FieldRef<GuiCompositeSettings, ElementBounds> BackButtonRef =
            GameFields.Ref<GuiCompositeSettings, ElementBounds>("backButtonBounds", "the Settings window gets no mod tabs");

        private static readonly AccessTools.FieldRef<ScreenManager, GuiScreen> CurrentScreenRef =
            GameFields.Ref<ScreenManager, GuiScreen>("CurrentScreen", "the main-menu Settings window's mod tabs do not rebuild");

        private static readonly MethodInfo ComposerHeaderMethod = FindMethod("ComposerHeader", typeof(string), typeof(string));

        private static readonly ConditionalWeakTable<GuiCompositeSettings, State> States = new ConditionalWeakTable<GuiCompositeSettings, State>();

        /// <summary>One Settings window's mod tabs (one per <c>GuiCompositeSettings</c>: the menu screen's, the escape menu's).</summary>
        private sealed class State
        {
            public readonly ModSettingsTabSource Source = new ModSettingsTabSource();

            public List<ModSettingsTab> Tabs => Source.Tabs;

            /// <summary>The fitted label of each tab, same order as <see cref="Tabs"/>.</summary>
            public List<string> Labels = new List<string>();

            /// <summary>The row of the header being built; null = no mod tabs (none, or layout failed).</summary>
            public SettingsTabRow Row;

            public int Page;

            /// <summary>The mod tab on show, or null while a vanilla tab is.</summary>
            public string CurrentModId;

            /// <summary>The <c>dialogName</c> of the last header the mod tabs were added to (a deferred rebuild checks the composer on show against it).</summary>
            public string HeaderDialogName;

            /// <summary>The vanilla tab last shown (what a failed mod tab or an arrow click on a vanilla tab shows).</summary>
            public string LastVanillaTab = "graphics";

            /// <summary>Counts vanilla tab builds: a deferred mod-tab rebuild queued before one is stale.</summary>
            public int VanillaBuilds;

            public readonly Dictionary<string, TabEditor> Editors = new Dictionary<string, TabEditor>(StringComparer.OrdinalIgnoreCase);

            /// <summary>The last mod-tab composer and its mod, for carrying the scroll position into the next build.</summary>
            public GuiComposer Composer;

            public string ComposerModId;

            /// <summary>The main-menu comment question is on screen; loading the settings screen back must keep the edits.</summary>
            public bool Asking;

            /// <summary>A mod-tab build is queued for the next frame (several requests build once).</summary>
            public bool ShowQueued;

            public string PendingModId;

            /// <summary>Every queued request came from the editor (none from a tab click or an arrow).</summary>
            public bool PendingFromEditor;

            /// <summary><see cref="VanillaBuilds"/> when the newest request came; a vanilla build since makes it stale.</summary>
            public int PendingAfterBuilds;
        }

        private sealed class TabEditor
        {
            public ConfigEditor Editor;
            public string Signature;
        }

        // ---------------------------------------------------------------- patch entry points

        /// <summary>The patches' guard: every game member this needs was found.</summary>
        public static bool Available =>
            HandlerRef != null && OnMainscreenRef != null && InterfaceButtonRef != null && DeveloperButtonRef != null
            && BackButtonRef != null && ComposerHeaderMethod != null;

        /// <summary>
        /// After vanilla's <c>updateButtonBounds</c>: works out the tabs and where they go, and in game
        /// moves the Back button after them. Never throws; on failure the header stays vanilla.
        /// </summary>
        public static void AfterUpdateButtonBounds(GuiCompositeSettings settings)
        {
            State state = null;
            try
            {
                if (settings == null || !Available) return;

                state = For(settings);
                state.Row = null;

                IGameSettingsHandler handler = HandlerRef(settings);
                if (handler == null) return;

                // Vanilla's window only: a subclass (BetterUIX) runs this too, then draws its own nav.
                if (!SettingsHeaderGate.IsVanillaHost(handler.GetType().FullName)) return;

                RefreshTabs(state, handler);
                if (state.Tabs.Count == 0) return;

                // GetTextExtents measures at RuntimeEnv.GUIScale, which on 1.23 is ClientSettings.GUIScale
                // times the display's DPI scale, so that is the divisor back to unscaled widths.
                double guiScale = RuntimeEnv.GUIScale;
                if (!(guiScale > 0.01)) guiScale = 1.0;

                CairoFont font = CairoFont.ButtonText();
                List<double> widths = new List<double>(state.Tabs.Count);
                List<string> labels = new List<string>(state.Tabs.Count);
                foreach (ModSettingsTab tab in state.Tabs)
                {
                    string label = ModUpdateRules.DisplayLine(ModSettingsTabRules.Label(tab), 80);
                    double width = Measure(font, label, guiScale) + TabTextPadding;
                    if (width > MaxTabWidth)
                    {
                        label = Elide(label, font, (MaxTabWidth - TabTextPadding) * guiScale);
                        width = MaxTabWidth;
                    }

                    labels.Add(label);
                    widths.Add(Math.Max(MinTabWidth, width));
                }

                ElementBounds lastVanilla = ClientSettings.DeveloperMode ? DeveloperButtonRef(settings) : InterfaceButtonRef(settings);
                ElementBounds back = BackButtonRef(settings);
                if (lastVanilla == null || back == null) return;

                double startX = lastVanilla.fixedX + lastVanilla.fixedWidth + TabGap;
                bool onMainScreen = OnMainscreenRef(settings);

                double maxEndX;
                if (onMainScreen)
                {
                    maxEndX = MenuWidth;
                }
                else
                {
                    double needed = startX + SettingsTabLayout.TotalWidth(widths, TabGap) + BackGap + back.fixedWidth;
                    double vanillaRowEnd = back.fixedX + back.fixedWidth;
                    double screenRoom = ScreenWidthUnscaled(handler) - 2.0 * GuiStyle.ElementToDialogPadding - InGameRightMargin - 20.0;
                    double rowEnd = SettingsTabLayout.InGameRowEnd(vanillaRowEnd, needed, InGamePreferredRowEnd, screenRoom);
                    maxEndX = rowEnd - back.fixedWidth - BackGap;
                }

                SettingsTabRow row = SettingsTabLayout.Layout(widths, startX, maxEndX, TabGap, ArrowWidth, state.Page);
                if (row == null) return;

                state.Labels = labels;
                state.Page = row.Page;
                state.Row = row;

                // In game Back follows the last vanilla tab; it now follows the mod tabs, and the
                // window (Back's right edge + 35) grows with it.
                if (!onMainScreen) back.fixedX = Math.Max(back.fixedX, row.EndX + BackGap);
            }
            catch (Exception e)
            {
                if (state != null) state.Row = null;
                Log("could not lay out the mod tabs: " + e.Message);
            }
        }

        /// <summary>
        /// After vanilla's <c>ComposerHeader</c>: records which tab is being built, then adds the mod tabs
        /// (and arrows) to the header composer. Does nothing outside vanilla's own window
        /// (<see cref="SettingsHeaderGate.MayAddTabs"/>). Never throws.
        /// </summary>
        public static void AfterComposerHeader(GuiCompositeSettings settings, string dialogName, string currentTab, GuiComposer composer)
        {
            try
            {
                if (settings == null || composer == null || !Available) return;

                IGameSettingsHandler handler = HandlerRef(settings);
                if (!SettingsHeaderGate.MayAddTabs(handler?.GetType().FullName, dialogName, composer.DialogName)) return;

                State state = For(settings);
                state.HeaderDialogName = dialogName;
                string modId = ModSettingsTabRules.ModIdOfTabKey(currentTab);
                if (modId == null)
                {
                    state.CurrentModId = null;
                    state.VanillaBuilds++;
                    if (!string.IsNullOrEmpty(currentTab)) state.LastVanillaTab = currentTab;
                }
                else
                {
                    state.CurrentModId = modId;
                }

                SettingsTabRow row = state.Row;
                if (row == null || state.Tabs.Count == 0 || composer.Composed) return;

                CairoFont font = CairoFont.ButtonText();
                for (int n = 0; n < row.Visible.Count; n++)
                {
                    int index = row.Visible[n];
                    if (index < 0 || index >= state.Tabs.Count || index >= state.Labels.Count) continue;

                    ModSettingsTab tab = state.Tabs[index];
                    string target = tab.ModId;
                    string key = TabElementPrefix + index;

                    composer.AddToggleButton(state.Labels[index], font, on => OnTabClicked(settings, target),
                        ElementBounds.Fixed(row.X[n], 0.0, row.Widths[n], TabHeight).WithFixedPadding(0.0, 3.0), key);
                    composer.GetToggleButton(key)?.SetValue(string.Equals(target, modId, StringComparison.OrdinalIgnoreCase));
                }

                if (row.Paged)
                {
                    composer.AddButton("<", () => OnPage(settings, -1), ElementBounds.Fixed(row.PrevX, 0.0, row.ArrowWidth, TabHeight).WithFixedPadding(0.0, 3.0),
                        CairoFont.ButtonText(), EnumButtonStyle.Normal, PrevKey);
                    composer.AddButton(">", () => OnPage(settings, 1), ElementBounds.Fixed(row.NextX, 0.0, row.ArrowWidth, TabHeight).WithFixedPadding(0.0, 3.0),
                        CairoFont.ButtonText(), EnumButtonStyle.Normal, NextKey);

                    GuiElementTextButton previous = composer.GetButton(PrevKey);
                    if (previous != null) previous.Enabled = row.HasPrevious;
                    GuiElementTextButton next = composer.GetButton(NextKey);
                    if (next != null) next.Enabled = row.HasNext;
                }
            }
            catch (Exception e)
            {
                Log("could not add the mod tabs: " + e.Message);
            }
        }

        /// <summary>Before the window opens (<c>OpenSettingsMenu</c>): the mod tabs start clean. Never throws.</summary>
        public static void BeforeOpenSettingsMenu(GuiCompositeSettings settings)
        {
            try
            {
                if (settings == null) return;

                State state = For(settings);
                if (state.Asking) return;

                state.Editors.Clear();
                state.Composer = null;
                state.ComposerModId = null;
                state.CurrentModId = null;
                state.Page = 0;
            }
            catch (Exception e)
            {
                Log("could not reset the mod tabs: " + e.Message);
            }
        }

        // ---------------------------------------------------------------- clicks

        private static void OnTabClicked(GuiCompositeSettings settings, string modId)
        {
            try
            {
                QueueShow(settings, modId);
            }
            catch (Exception e)
            {
                Log("could not open a mod tab: " + e.Message);
            }
        }

        private static bool OnPage(GuiCompositeSettings settings, int delta)
        {
            try
            {
                // The arrow rebuilds whatever tab is on show by then (vanilla or a mod's); the row
                // clamps the page to the pages there are.
                State state = For(settings);
                Defer(() =>
                {
                    if (!StillVanillaWindow(settings, state)) return;

                    state.Page = Math.Max(0, state.Page + delta);
                    if (state.CurrentModId != null) ShowModTab(settings, state.CurrentModId);
                    else ShowVanilla(settings, state.LastVanillaTab);
                });
            }
            catch (Exception e)
            {
                Log("could not page the mod tabs: " + e.Message);
            }

            return true;
        }

        /// <summary>
        /// Builds <paramref name="modId"/>'s tab on the next frame, unless a vanilla tab is built in the
        /// meantime. Several requests in one frame build once.
        /// </summary>
        /// <param name="fromEditor">
        /// The editor asked (a save, a reset, Revert): only rebuild while the tab's own composer is still
        /// the one on show - the player may have left the Settings window (in game: Back to the escape
        /// menu's home) while a question was open.
        /// </param>
        private static void QueueShow(GuiCompositeSettings settings, string modId, bool fromEditor = false)
        {
            State state = For(settings);
            state.PendingFromEditor = state.ShowQueued ? state.PendingFromEditor && fromEditor : fromEditor;
            state.PendingModId = modId;
            state.PendingAfterBuilds = state.VanillaBuilds;
            if (state.ShowQueued) return;

            state.ShowQueued = true;
            Defer(() =>
            {
                state.ShowQueued = false;
                string target = state.PendingModId;
                state.PendingModId = null;
                if (target == null || state.VanillaBuilds != state.PendingAfterBuilds) return;
                if (!StillVanillaWindow(settings, state)) return;
                if (state.PendingFromEditor
                    && (!OurComposerOnShow(settings, state) || !string.Equals(state.ComposerModId, target, StringComparison.OrdinalIgnoreCase))) return;

                ShowModTab(settings, target);
            });
        }

        /// <summary>True when the host still shows the mod-tab composer this built last.</summary>
        private static bool OurComposerOnShow(GuiCompositeSettings settings, State state)
        {
            if (state.Composer == null) return false;

            IGameSettingsHandler handler = HandlerRef?.Invoke(settings);
            if (handler is GuiDialog dialog) return dialog.IsOpened() && ReferenceEquals(dialog.SingleComposer, state.Composer);
            if (handler is GuiScreen screen) return ReferenceEquals(screen.ElementComposer, state.Composer);
            return false;
        }

        /// <summary>
        /// A deferred rebuild may still run: the host is vanilla's own (exact type), it is still on show
        /// (the menu screen is the current screen / the escape menu is open), and the composer it shows is
        /// the header the mod tabs were last added to (<see cref="SettingsHeaderGate.MayRebuild"/>).
        /// False on any doubt.
        /// </summary>
        private static bool StillVanillaWindow(GuiCompositeSettings settings, State state)
        {
            try
            {
                IGameSettingsHandler handler = HandlerRef?.Invoke(settings);
                if (handler == null) return false;

                bool shown;
                GuiComposer onShow;
                if (handler is GuiDialog dialog)
                {
                    shown = dialog.IsOpened();
                    onShow = dialog.SingleComposer;
                }
                else if (handler is GuiScreen screen)
                {
                    ScreenManager manager = ClientProgram.screenManager;
                    shown = manager != null && CurrentScreenRef != null && ReferenceEquals(CurrentScreenRef(manager), screen);
                    onShow = screen.ElementComposer;
                }
                else
                {
                    return false;
                }

                return SettingsHeaderGate.MayRebuild(handler.GetType().FullName, state.HeaderDialogName, onShow?.DialogName, shown);
            }
            catch (Exception e)
            {
                Log("could not tell whether the Settings window is still on show: " + e.Message);
                return false;
            }
        }

        private static void Defer(Action action)
        {
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    // Nothing wraps a queued task: a throw here would take the game down (NOTES).
                    Log("a deferred mod tab update failed: " + e.Message);
                }
            });
        }

        // ---------------------------------------------------------------- the tab body

        /// <summary>
        /// Builds a mod's tab the way vanilla builds one of its own: header (with the tab row), body,
        /// <c>Compose</c>, <c>LoadComposer</c>. On failure shows the last vanilla tab instead.
        /// </summary>
        private static void ShowModTab(GuiCompositeSettings settings, string modId)
        {
            State state = For(settings);
            try
            {
                IGameSettingsHandler handler = HandlerRef?.Invoke(settings);
                if (handler == null || !Available) return;
                if (!SettingsHeaderGate.IsVanillaHost(handler.GetType().FullName)) return;
                if (handler is GuiDialog dialog && !dialog.IsOpened()) return;

                ModSettingsTab tab = Find(state, modId);
                if (tab == null)
                {
                    ShowVanilla(settings, state.LastVanillaTab);
                    return;
                }

                TabEditor entry = EditorFor(settings, state, tab, handler);

                float scroll = 0f;
                if (state.Composer != null && string.Equals(state.ComposerModId, tab.ModId, StringComparison.OrdinalIgnoreCase))
                {
                    scroll = entry.Editor.CaptureScroll(state.Composer);
                }

                state.CurrentModId = tab.ModId;
                GuiComposer composer = ComposerHeaderMethod.Invoke(settings, new object[] { DialogName, tab.Key }) as GuiComposer;
                if (composer == null)
                {
                    ShowVanilla(settings, state.LastVanillaTab);
                    return;
                }

                double width;
                double height;
                if (OnMainscreenRef(settings))
                {
                    width = MenuWidth;
                    height = MenuHeight - ContentTop - 6.0;
                }
                else
                {
                    ElementBounds back = BackButtonRef(settings);
                    double padding = GuiStyle.ElementToDialogPadding;
                    width = Math.Max(400.0, back.fixedX + back.fixedWidth + InGameRightMargin - 2.0 * padding);
                    height = Math.Clamp(ScreenHeightUnscaled(handler) - InGameTop - 2.0 * padding - ContentTop - 30.0, 260.0, 620.0);
                }

                double y = ContentTop;
                composer.AddStaticText(ModUpdateRules.DisplayLine(tab.Title, 80), CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold),
                    ElementBounds.Fixed(0.0, y, width, TitleHeight));
                y += TitleHeight + 2.0;

                string note = ModSettingsTabRules.GuessNote(tab);
                if (note != null)
                {
                    CairoFont noteFont = CairoFont.WhiteDetailText().WithColor(GuiStyle.WarningTextColor);
                    composer.AddStaticText(Elide(note, noteFont, width * RuntimeEnv.GUIScale), noteFont, ElementBounds.Fixed(0.0, y, width, NoteHeight));
                    y += NoteHeight + 2.0;
                }

                entry.Editor.Compose(composer, y, width, Math.Max(200.0, height - (y - ContentTop)));

                composer.EndChildElements().Compose(focusFirstElement: false);
                handler.LoadComposer(composer);
                if (ComposerRef != null) ComposerRef(settings) = composer;

                state.Composer = composer;
                state.ComposerModId = tab.ModId;

                entry.Editor.AfterCompose(composer, scroll);
            }
            catch (Exception e)
            {
                Log("could not show the settings of " + modId + ": " + (e is TargetInvocationException && e.InnerException != null ? e.InnerException.Message : e.Message));
                state.CurrentModId = null;
                ShowVanilla(settings, state.LastVanillaTab);
            }
        }

        /// <summary>Rebuilds a vanilla tab by calling its own method (<see cref="ModSettingsTabRules.VanillaTabMethod"/>). Never throws.</summary>
        private static void ShowVanilla(GuiCompositeSettings settings, string tabKey)
        {
            try
            {
                IGameSettingsHandler handler = HandlerRef?.Invoke(settings);
                if (handler is GuiDialog dialog && !dialog.IsOpened()) return;

                MethodInfo method = FindMethod(ModSettingsTabRules.VanillaTabMethod(tabKey), typeof(bool))
                                    ?? FindMethod("OnGraphicsOptions", typeof(bool));
                method?.Invoke(settings, new object[] { true });
            }
            catch (Exception e)
            {
                Log("could not show the " + (tabKey ?? "graphics") + " tab: " + (e is TargetInvocationException && e.InnerException != null ? e.InnerException.Message : e.Message));
            }
        }

        /// <summary>
        /// The editor of a mod's tab, kept while the window is open so switching tabs keeps unsaved
        /// edits; a new one when the tab's files changed.
        /// </summary>
        private static TabEditor EditorFor(GuiCompositeSettings settings, State state, ModSettingsTab tab, IGameSettingsHandler handler)
        {
            string signature = ModSettingsTabRules.Signature(tab);
            if (state.Editors.TryGetValue(tab.ModId, out TabEditor existing) && existing.Signature == signature) return existing;

            bool remote = false;
            if (handler.IsIngame)
            {
                try
                {
                    remote = !handler.Api.IsSinglePlayer;
                }
                catch (Exception e)
                {
                    // Unknown: the cautious side (server files read-only), as the in-game editor does.
                    remote = true;
                    Log("could not tell single player from multiplayer: " + e.Message);
                }
            }

            string modId = tab.ModId;
            ConfigFileGroup group = new ConfigFileGroup { ModId = tab.ModId, Title = tab.Title, Files = tab.Files };

            TabEditor created = new TabEditor { Signature = signature };
            created.Editor = new ConfigEditor(group, new ConfigEditorHost
            {
                Recompose = () => QueueShow(settings, modId, fromEditor: true),
                Close = () =>
                {
                    // "Revert": forget the unsaved edits and read the files again.
                    state.Editors.Remove(modId);
                    QueueShow(settings, modId, fromEditor: true);
                },
                Confirm = (title, body, confirmLabel, answer) => Ask(settings, state, handler, modId, title, body, confirmLabel, answer),
                RemoteServer = remote,
                CancelLabel = () => Tr.T("Revert") // tr: button; drops the unsaved changes; max 11
            });

            state.Editors[modId] = created;
            return created;
        }

        /// <summary>
        /// The editor's yes/no question (it has one: the file's comments). In game vanilla's <c>GuiDialogConfirm</c> over the escape menu;
        /// in the main menu a <see cref="GuiScreenBetterModsConfirm"/> over the settings screen, whose
        /// answer loads the settings screen back (which reopens it on Graphics) and then rebuilds the mod
        /// tab. The answer arrives exactly once.
        /// </summary>
        private static void Ask(GuiCompositeSettings settings, State state, IGameSettingsHandler handler, string modId,
            string title, string body, string confirmLabel, Action<bool> answer)
        {
            Defer(() =>
            {
                try
                {
                    if (handler.IsIngame)
                    {
                        GuiDialog dialog = handler as GuiDialog;
                        new GuiDialogConfirm(handler.Api, body, confirmed =>
                        {
                            try
                            {
                                answer?.Invoke(confirmed && (dialog == null || dialog.IsOpened()));
                            }
                            catch (Exception e)
                            {
                                Log("the answer to a question failed: " + e.Message);
                            }
                        }).TryOpen();
                        return;
                    }

                    ScreenManager manager = ClientProgram.screenManager;
                    GuiScreen screen = handler as GuiScreen;
                    if (manager == null || screen == null)
                    {
                        answer?.Invoke(false);
                        return;
                    }

                    state.Asking = true;
                    manager.LoadScreen(new GuiScreenBetterModsConfirm(title, Vtml(body), confirmLabel, confirmed =>
                    {
                        try
                        {
                            // Back WITHOUT OnScreenLoaded: that would reopen the window on Graphics
                            // (GuiScreenSettings.OnScreenLoaded -> OpenSettingsMenu) and drop the edits.
                            manager.LoadScreenNoLoadCall(screen);
                        }
                        catch (Exception e)
                        {
                            Log("could not return to the Settings window: " + e.Message);
                        }
                        finally
                        {
                            state.Asking = false;
                        }

                        state.CurrentModId = modId;
                        answer?.Invoke(confirmed);
                    }, manager, screen, PopupKinds.RemoveComments));
                }
                catch (Exception e)
                {
                    state.Asking = false;
                    Log("could not ask about the config file's comments: " + e.Message);
                    try
                    {
                        answer?.Invoke(false);
                    }
                    catch (Exception inner)
                    {
                        Log("the answer to a question failed: " + inner.Message);
                    }
                }
            });
        }

        // ---------------------------------------------------------------- tabs

        /// <summary>Rebuilds the tab list when the config catalog or the ModConfig sub-folders changed.</summary>
        private static void RefreshTabs(State state, IGameSettingsHandler handler)
        {
            if (!state.Source.Refresh(ModSettingsTabSource.InstalledMods(handler.IsIngame ? handler.Api : null), Log)) return;

            // An editor whose mod lost its tab goes; one whose files changed is replaced on next show.
            List<string> gone = new List<string>();
            foreach (string modId in state.Editors.Keys)
            {
                if (Find(state, modId) == null) gone.Add(modId);
            }

            foreach (string modId in gone) state.Editors.Remove(modId);
        }

        private static ModSettingsTab Find(State state, string modId) => state.Source.Find(modId);

        // ---------------------------------------------------------------- helpers

        private static State For(GuiCompositeSettings settings) => States.GetValue(settings, _ => new State());

        private static MethodInfo FindMethod(string name, params Type[] parameters)
        {
            try
            {
                return AccessTools.Method(typeof(GuiCompositeSettings), name, parameters);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] GuiCompositeSettings." + name + " lookup failed: " + e.Message);
                return null;
            }
        }

        private static double Measure(CairoFont font, string text, double guiScale)
        {
            if (string.IsNullOrEmpty(text)) return 0.0;
            try
            {
                return font.GetTextExtents(text).Width / guiScale;
            }
            catch (Exception)
            {
                return 9.0 * text.Length;
            }
        }

        private static string Elide(string text, CairoFont font, double maxPx)
        {
            try
            {
                return ModCellLayout.Elide(text, font, maxPx);
            }
            catch (Exception)
            {
                return text;
            }
        }

        private static double ScreenWidthUnscaled(IGameSettingsHandler handler)
        {
            double scale = RuntimeEnv.GUIScale > 0.01 ? RuntimeEnv.GUIScale : 1.0;
            try
            {
                return handler.Api.Render.FrameWidth / scale;
            }
            catch (Exception)
            {
                return InGamePreferredRowEnd + 200.0;
            }
        }

        private static double ScreenHeightUnscaled(IGameSettingsHandler handler)
        {
            double scale = RuntimeEnv.GUIScale > 0.01 ? RuntimeEnv.GUIScale : 1.0;
            try
            {
                return handler.Api.Render.FrameHeight / scale;
            }
            catch (Exception)
            {
                return 900.0;
            }
        }

        private static string Vtml(string text)
        {
            return string.IsNullOrEmpty(text) ? "" : text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        /// <summary>Braces doubled: the game's logger formats even one-argument lines (NOTES, "Log lines are format strings").</summary>
        private static void Log(string line)
        {
            BetterModsModSystem.Logger?.Warning(("[BetterMods] Settings mod tabs: " + line).Replace("{", "{{").Replace("}", "}}"));
        }
    }
}
