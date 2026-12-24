using System;
using System.Linq;
using System.Reflection;
using BetterMods.Gui;
using BetterMods.Profiles;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods.Updates
{
    /// <summary>
    /// Stops worlds loading while another BetterMods version than the running one would be loaded,
    /// and shows the "Restart the game" popup. The game cannot replace a loaded assembly: the world
    /// load would fail instead (NOTES, "Assembly reload"). Also refuses worlds, with a "Please wait"
    /// popup, while one is being looked up or installed. <see cref="RestartGateRule"/> decides;
    /// this only reads the state, afresh every time, and handles the screens.
    /// <para>
    /// In the 1.23.0 decompile, <c>ScreenManager.StartGame</c> has four callers, and each is stopped
    /// before it changes anything: <c>ConnectToSingleplayer</c>, <c>ConnectToMultiplayer</c>, and a
    /// running world's <c>Reconnect</c> and <c>ReloadWorld</c>, both of which leave the world first.
    /// <c>AskForConnectToMultiplayer</c> (links and redirects) is stopped too, before it asks.
    /// </para>
    /// <para>
    /// <b>A 1.23 redirect never opens the main menu.</b> It ends the world through <c>Reconnect</c>,
    /// clears <c>runningGame</c> and asks about the new server from the ended world's screen
    /// (<c>GuiScreenRunningGame.cs:240-250,290-298</c>). <c>Reconnect</c> must let it through, because
    /// the client has already left that server. And a refusal has to open the menu itself: nothing
    /// else does, and <c>ScreenManager.Render</c> reads the cleared field in the same frame
    /// (<c>ScreenManager.cs:732-737</c>).
    /// </para>
    /// <para>
    /// A state that cannot be read lets the world load. Once a start is refused it stays refused,
    /// even if no popup can be shown. Main thread only.
    /// </para>
    /// </summary>
    public static class RestartGate
    {
        /// <summary>How long to wait when a click or something open on the screen is in the way. Waiting reads no files.</summary>
        private const int RetryMs = 1000;

        private static readonly AccessTools.FieldRef<ScreenManager, GuiScreen> CurrentScreenRef =
            GameFields.Ref<ScreenManager, GuiScreen>("CurrentScreen", "worlds can be loaded while BetterMods needs a restart");

        private static readonly AccessTools.FieldRef<GuiScreenRunningGame, ClientMain> RunningGameRef =
            GameFields.Ref<GuiScreenRunningGame, ClientMain>("runningGame", "reconnecting is not stopped while BetterMods needs a restart");

        /// <summary>Internal in the game. Null when it is missing, and then Back opens the world list instead.</summary>
        private static readonly MethodInfo StartMainMenu = AccessTools.Method(typeof(ScreenManager), "StartMainMenu", Type.EmptyTypes);

        private static readonly RestartGateRule Rule = new RestartGateRule();

        /// <summary>The popup last shown, of either kind, to tell it from any other screen.</summary>
        private static GuiScreen popup;

        /// <summary>A needed restart was not explained when something was refused; show the popup when it can be.</summary>
        private static bool owed;

        /// <summary>The selection the popup could not be opened for. Only a new world start tries that one again.</summary>
        private static string failedFor;

        private static bool checkQueued;
        private static bool quitting;
        private static string loggedProblem;

        /// <summary>What was found at one moment. A null <see cref="NeedsRestart"/> is unknown.</summary>
        private struct State
        {
            public string Running;
            public string Selected;
            public bool? NeedsRestart;

            public bool Blocks => Answer != WorldStartAnswer.Allow;

            public WorldStartAnswer Answer => Rule.Decide(Running, Selected, NeedsRestart);

            public override string ToString() => "BetterMods " + Running + " is running, " + Selected + " would be loaded";
        }

        /// <summary>False when the screens cannot be told apart. Every patch that may block requires it.</summary>
        public static bool CanBlock => CurrentScreenRef != null;

        /// <summary>Whether <see cref="AllowLeaveAndStart"/> can call a reconnect off.</summary>
        public static bool CanStopReconnect => CanBlock && RunningGameRef != null;

        /// <summary>
        /// Whether a redirect can be refused: that needs to know that its world has ended, and a way to
        /// the menu.
        /// </summary>
        public static bool CanStopRedirect => CanStopReconnect && StartMainMenu != null;

        /// <summary>
        /// Whether a world is loaded, being loaded or being left, or the singleplayer server is running,
        /// so something may be in the middle of reading the mods. Null when that cannot be read, which
        /// must never be taken for "no world". It asks the game, whether or not anything here is
        /// patched. Main thread only; never throws.
        /// </summary>
        public static bool? WorldActive()
        {
            try
            {
                ScreenManager screenManager = ClientProgram.screenManager;
                if (screenManager == null) return null;
                if (screenManager.GamePlatform.IsServerRunning) return true;

                GuiScreen behind = Behind(CurrentScreenRef?.Invoke(screenManager));
                return behind == null ? null : IsWorld(behind);
            }
            catch (Exception e)
            {
                LogFailure(e);
                return null;
            }
        }

        /// <summary>
        /// <paramref name="forServer"/> reads what joining a server would load, which can be nothing
        /// where a singleplayer world loads a copy (<see cref="NextSelfLoad"/>). The state at the start
        /// is always the singleplayer one.
        /// </summary>
        private static State Read(bool forServer = false)
        {
            if (forServer && !Rule.StartRecorded) Read();

            State state = new State { Running = LoadedModVersions.ResidentVersion(SharedModRule.ModId) };

            string problem = null;
            if (state.Running == null)
            {
                problem = "the running version is not known";
            }
            else if (NextSelfLoad.TryRead(out state.Selected, out problem, forServer))
            {
                state.NeedsRestart = LoadedModVersions.NeedsRestart(SharedModRule.ModId, state.Selected != null, state.Selected);
            }

            if (!forServer && !Rule.StartRecorded)
            {
                // Something changed from outside before the first known reading cannot be told from a
                // difference at the start, and is taken for one: that text has both ways out.
                if (SelfUpdate.Changed) Rule.LockStart();
                Rule.RecordStart(state.Running, state.Selected, state.NeedsRestart);

                if (state.Answer == WorldStartAnswer.StartedDifferent)
                {
                    BetterModsModSystem.Logger?.Warning("[BetterMods] Already when the game started: {0}.", state);
                }
            }

            if (problem != null && problem != loggedProblem)
            {
                BetterModsModSystem.Logger?.Warning(
                    "[BetterMods] Could not tell whether BetterMods needs a restart, so worlds are not blocked for it: {0}.", problem);
            }

            loggedProblem = problem;
            return state;
        }

        // ---------------------------------------------------------------- start of the process

        /// <summary>
        /// Home is open. In a start with the hook, the first time is before the player could change
        /// anything and before the game acts on its command line, so this reads the state the process
        /// started with. If that is unknown, the first known reading after it counts.
        /// </summary>
        public static void OnMainMenu()
        {
            try
            {
                if (!Rule.StartRecorded) Read();
            }
            catch (Exception e)
            {
                LogFailure(e);
            }

            CheckSoon();
        }

        /// <summary>
        /// A world loaded this copy. Without the hook that is the first time any BetterMods code
        /// runs, and the copy is the one the game chose, so nothing differed at the start. With the
        /// hook, a state already recorded stays.
        /// </summary>
        public static void OnWorldLoaded()
        {
            Rule.LockStart();
        }

        // ---------------------------------------------------------------- blocking

        /// <summary>
        /// Whether a world start may go ahead. Otherwise it has been dealt with: a popup is up, or
        /// follows as soon as it can. <paramref name="link"/> is for a server asked for from outside the
        /// menu: a link, a second game started with -c, or a redirect.
        /// </summary>
        public static bool AllowStart(ScreenManager screenManager, bool server = false, bool link = false)
        {
            State state;
            WorldStartAnswer answer;

            try
            {
                if (screenManager == null || !CanBlock) return true;

                state = Read(forServer: server);
                answer = RestartGateRule.WithInstalls(
                    state.Answer,
                    ModUpdateService.IsInstallingSelf || DependencyFixService.IsLookingUpSelf,
                    ModUpdateService.IsInstalling);
                if (answer == WorldStartAnswer.Allow) return true;

                if (Behind(CurrentScreenRef(screenManager)) is GuiScreenRunningGame running)
                {
                    // A running world and one that a redirect ended need opposite treatment.
                    if (RunningGameRef == null) return true;

                    if (RunningGameRef(running) == null)
                    {
                        GoBack(screenManager, null);
                        link = false;

                        // Still there: only the new server can replace it now.
                        if (Behind(CurrentScreenRef(screenManager)) is GuiScreenRunningGame) return true;
                    }
                }
            }
            catch (Exception e)
            {
                LogFailure(e);
                return true;
            }

            if (state.Blocks) BetterModsModSystem.Logger?.Notification("[BetterMods] Not loading a world before the game is restarted: {0}.", state);
            else BetterModsModSystem.Logger?.Notification("[BetterMods] Not loading a world while BetterMods is working on a mod change.");

            try
            {
                Refuse(screenManager, state, answer, link);
            }
            catch (Exception e)
            {
                LogFailure(e);
            }

            return false;
        }

        private static void Refuse(ScreenManager screenManager, State state, WorldStartAnswer answer, bool link)
        {
            bool wait = answer == WorldStartAnswer.Wait;
            GuiScreen current = CurrentScreenRef(screenManager);
            if (current != null && ReferenceEquals(current, popup)) return;

            // Where Back leads. A question over a running or connecting world has to go back there at
            // once: that world only runs while its own screen is the current one.
            GuiScreen behind = Behind(current);
            if (IsWorld(behind))
            {
                owed |= state.Blocks;
                if (!ReferenceEquals(current, behind)) screenManager.LoadScreen(behind);
                if (behind is GuiScreenRunningGame running) Tell(RunningGameRef?.Invoke(running), state);
                return;
            }

            // A link can arrive while the player is doing something else. Every other start is the
            // player's own click, or the game's, and gets its answer at once. The wait popup stops no
            // install, so an install does not hold it back.
            if (link && (!IsHomeOrMods(current) || IsInUse(current) || (!wait && IsBusy)))
            {
                owed |= state.Blocks;
                CheckSoon();
                return;
            }

            // The popup would replace a question that something may be waiting on, such as a dependency
            // fix: one under vanilla's own question, when a join is confirmed over it. Where Cancel leads
            // may only open on the next frame, so the popup follows after that. Cancel can also start
            // the installs that did not depend on the question, so what to show is decided again.
            if (CancelQuestion(current))
            {
                ScreenManager.EnqueueMainThreadTask(() =>
                {
                    try
                    {
                        Refuse(screenManager, state, RestartGateRule.WithInstalls(answer, false, ModUpdateService.IsInstalling), link);
                    }
                    catch (Exception e)
                    {
                        LogFailure(e);
                    }
                });
                return;
            }

            if (wait) ShowWait(screenManager, behind, state.Blocks);
            else ShowRestart(screenManager, behind, state);
        }

        /// <summary>
        /// Whether a running world may be left and loaded again (<c>Reconnect</c>,
        /// <c>ReloadWorld</c>). Otherwise it keeps running and a chat line says why.
        /// <para>
        /// An install alone does not stop this. BetterMods is only put in place at the menu
        /// (<see cref="WorldActive"/>), which is never reached here: both start the world again in the
        /// same call that leaves it.
        /// </para>
        /// </summary>
        public static bool AllowLeaveAndStart(GuiScreenRunningGame screen, bool reconnect)
        {
            try
            {
                ClientMain game = RunningGameRef?.Invoke(screen);

                // A redirect, not a reconnect. The new server is asked about, and refused, later.
                if (reconnect && game?.GetRedirect() != null) return true;

                State state = Read(forServer: game != null && !game.IsSingleplayer);
                if (!state.Blocks) return true;

                if (reconnect)
                {
                    if (game == null) return true;

                    // Until this is cleared the game asks again every frame and draws nothing.
                    game.doReconnect = false;
                }

                BetterModsModSystem.Logger?.Notification("[BetterMods] Not reloading this world before the game is restarted: {0}.", state);
                owed = true;
                Tell(game, state);
                return false;
            }
            catch (Exception e)
            {
                LogFailure(e);
                return true;
            }
        }

        private static void Tell(ClientMain game, State state)
        {
            try
            {
                game?.ShowChatMessage(state.Blocks
                    ? RestartGateRule.InWorldText(state.Running, state.Selected)
                    : RestartGateRule.InWorldWaitText);
            }
            catch (Exception e)
            {
                LogFailure(e);
            }
        }

        // ---------------------------------------------------------------- telling the player unasked

        /// <summary>
        /// On the next frame, shows the popup if it is due and nothing is in its way. Called whenever
        /// that can have changed: Home or the mods screen opening, an install run or a dependency fix
        /// ending, one of the popups closing and a world ending.
        /// </summary>
        public static void CheckSoon()
        {
            if (checkQueued) return;

            try
            {
                ScreenManager.EnqueueMainThreadTask(Check);
                checkQueued = true;
            }
            catch (Exception e)
            {
                LogFailure(e);
            }
        }

        private static void Check()
        {
            checkQueued = false;

            try
            {
                ScreenManager screenManager = ClientProgram.screenManager;
                if (screenManager == null || !CanBlock || quitting || screenManager.GamePlatform.IsShuttingDown) return;

                // Any other screen may hold a question or something half typed. Home and the mods
                // screen ask again when they open, and so does what is running when it ends.
                GuiScreen current = CurrentScreenRef(screenManager);
                if (!IsHomeOrMods(current) || IsBusy) return;

                // Nothing announces the end of this, so look again. No files are read until then.
                if (IsInUse(current))
                {
                    ScreenManager.EnqueueCallBack(Check, RetryMs, "bettermods-restart-popup");
                    checkQueued = true;
                    return;
                }

                State state = Read();
                bool due = Rule.AnnounceDue(state.Running, state.Selected, state.NeedsRestart);
                if (!state.Blocks)
                {
                    if (state.NeedsRestart != null)
                    {
                        owed = false;
                        failedFor = null;
                    }

                    return;
                }

                if ((due || owed) && !ResidentVersionTable.SameVersion(failedFor, state.Selected)) ShowRestart(screenManager, current, state);
            }
            catch (Exception e)
            {
                LogFailure(e);
            }
        }

        private static bool IsHomeOrMods(GuiScreen screen) => screen is GuiScreenMainRight || screen is GuiScreenMods;

        /// <summary>An install, a dependency fix or an install-queue run is running. Their ends call <see cref="CheckSoon"/>.</summary>
        private static bool IsBusy => ModUpdateService.IsInstalling || DependencyFixService.IsRunning || ModInstallQueue.IsRunning;

        /// <summary>A click is half done, or something is open on the mods screen.</summary>
        internal static bool IsInUse(GuiScreen screen)
        {
            return ScreenManager.MouseButtonState[(int)EnumMouseButton.Left]
                   || (screen is GuiScreenMods mods && ModsScreenProfileUi.PopupOpen(mods));
        }

        // ---------------------------------------------------------------- the popups

        private static void ShowRestart(ScreenManager screenManager, GuiScreen backTo, State state)
        {
            bool opened = Open(screenManager, backTo, () => new GuiScreenBetterModsConfirm(
                RestartGateRule.Title,
                RestartGateRule.PopupText(state.Answer, state.Running, state.Selected, IsListed(screenManager, state.Selected)),
                RestartGateRule.QuitLabel,
                null,
                choice => OnRestartChoice(screenManager, backTo, choice),
                screenManager,
                backTo,
                RestartGateRule.BackLabel,
                popupKind: PopupKinds.Restart));

            if (!opened)
            {
                failedFor = state.Selected;
                return;
            }

            owed = false;
            failedFor = null;
            Rule.Announced(state.Selected);
        }

        /// <summary>It offers no way to quit. If a restart is needed, its popup follows once the install is over.</summary>
        private static void ShowWait(ScreenManager screenManager, GuiScreen backTo, bool restartNeeded)
        {
            owed |= restartNeeded;

            Open(screenManager, backTo, () => new GuiScreenBetterModsConfirm(
                RestartGateRule.WaitTitle,
                RestartGateRule.WaitText(restartNeeded),
                null,
                null,
                _ => GoBack(screenManager, backTo),
                screenManager,
                backTo,
                RestartGateRule.BackLabel,
                onlyCancel: true,
                popupKind: PopupKinds.Wait));
        }

        /// <summary>
        /// False when the popup is not up: it failed, which is logged, or the game put its login screen
        /// up instead (<c>GuiScreen.OnScreenLoaded</c>). After a failure the player is back where the
        /// popup would have led.
        /// </summary>
        private static bool Open(ScreenManager screenManager, GuiScreen backTo, Func<GuiScreen> create)
        {
            try
            {
                popup = create();
                screenManager.LoadScreen(popup);
                return ReferenceEquals(CurrentScreenRef(screenManager), popup);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error(
                    "[BetterMods] Could not open the popup that says why no world can be loaded. The BetterMods version can be changed on the Mods screen.");
                BetterModsModSystem.Logger?.Error(e);

                popup = null;
                if (!ReferenceEquals(CurrentScreenRef(screenManager), backTo)) GoBack(screenManager, backTo);
                return false;
            }
        }

        /// <summary>Whether the mod list shows the copy. A list that cannot be read counts as showing it.</summary>
        private static bool IsListed(ScreenManager screenManager, string version)
        {
            string key = SharedModRule.ModId + "@" + version;
            return InstalledModScanner.MenuMods(screenManager, out bool reliable)
                       .Any(mod => string.Equals(InstalledModScanner.EntryKey(mod), key, StringComparison.Ordinal))
                   || !reliable;
        }

        /// <summary>Called once: the screen reports one answer only.</summary>
        private static void OnRestartChoice(ScreenManager screenManager, GuiScreen backTo, BetterModsConfirmChoice choice)
        {
            bool quit = choice == BetterModsConfirmChoice.Confirm;

            // Asked now, not when the popup opened: an install may have started since.
            bool installing = quit && ModUpdateService.IsInstalling;
            if (quit && !installing && Quit(screenManager)) return;

            GoBack(screenManager, backTo);
            if (!installing) return;

            // Not from inside the click: the two popups share a composer name, so opening one
            // disposes the other.
            owed = true;
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    GuiScreen current = CurrentScreenRef(screenManager);
                    if (!IsWorld(Behind(current)) && !ReferenceEquals(current, popup)) ShowWait(screenManager, Behind(current), true);
                }
                catch (Exception e)
                {
                    LogFailure(e);
                }
            });
        }

        /// <summary>
        /// Opens a menu screen again after a popup, never as it was left:
        /// <list type="bullet">
        /// <item>Home only composes itself in <c>StartMainMenu</c>, which also rebuilds the sidebar.
        /// The mod download screen disposes both (<c>GuiComposers.ClearCache</c>, 1.23
        /// GuiScreenDownloadMods.cs:106), and it always leads back to Home.</item>
        /// <item>The public server view composes itself when created or resized, and since 1.23 the
        /// server list keeps what it composed before (GuiScreenMultiplayer.cs:118-130), so both are
        /// told they were resized.</item>
        /// <item>Every other screen that starts a world, and the mods screen, rebuilds itself in
        /// <c>OnScreenLoaded</c>.</item>
        /// </list>
        /// Screens skipped on the way are not disposed. The game may still hold one (a second join link
        /// returns to the first one's question, and a download goes on using its screen), and their
        /// composers go anyway with the next one of the same name or the next <c>StartMainMenu</c>.
        /// <para>The screen of a world that a redirect ended leads to Home: it cannot be drawn any more.</para>
        /// </summary>
        internal static void GoBack(ScreenManager screenManager, GuiScreen backTo)
        {
            popup = null;
            if (backTo is GuiScreenRunningGame running && RunningGameRef != null && RunningGameRef(running) == null) backTo = null;

            try
            {
                if (backTo != null && !(backTo is GuiScreenMainRight))
                {
                    // Keeps the tab and the scroll position, as after any other question there.
                    if (backTo is GuiScreenMods) ModsScreenProfileUi.SuppressNextViewReset();

                    screenManager.LoadScreen(backTo);

                    if (backTo is GuiScreenPublicServerView || backTo is GuiScreenMultiplayer)
                    {
                        backTo.OnWindowResized(screenManager.GamePlatform.WindowSize.Width, screenManager.GamePlatform.WindowSize.Height);
                    }

                    CheckSoon();
                    return;
                }

                if (StartMainMenu != null)
                {
                    StartMainMenu.Invoke(screenManager, null);
                    CheckSoon();
                    return;
                }
            }
            catch (Exception e)
            {
                LogFailure(e);
            }

            try
            {
                // Any screen with the sidebar will do: Mods is one click away from it.
                screenManager.LoadAndCacheScreen(typeof(GuiScreenSingleplayer));
            }
            catch (Exception e)
            {
                LogFailure(e);
            }
        }

        /// <summary>
        /// What the main menu's Quit and vanilla's own restart question do: save the settings and
        /// close the window. At most once. False when the game is not closing.
        /// </summary>
        private static bool Quit(ScreenManager screenManager)
        {
            if (quitting || screenManager.GamePlatform.IsShuttingDown) return true;
            quitting = true;

            try
            {
                ClientSettings.Inst.Save(force: true);
            }
            catch (Exception e)
            {
                LogFailure(e);
            }

            try
            {
                screenManager.GamePlatform.WindowExit("BetterMods needs a restart", EnumExitMode.SoftExit);
            }
            catch (Exception e)
            {
                LogFailure(e);
                quitting = screenManager.GamePlatform.IsShuttingDown;
            }

            return quitting;
        }

        // ---------------------------------------------------------------- screens

        /// <summary>The open screen, or null when it cannot be read.</summary>
        internal static GuiScreen CurrentScreen => ClientProgram.screenManager == null ? null : CurrentScreenRef?.Invoke(ClientProgram.screenManager);

        /// <summary>The game inside a running-game screen, or null when it cannot be read.</summary>
        internal static ClientMain GameOf(GuiScreenRunningGame screen) => RunningGameRef?.Invoke(screen);

        /// <summary>Home or the mods screen is open, nothing on it is in use, and no install is running.</summary>
        internal static bool IsMenuIdle => CurrentScreen is { } open && IsHomeOrMods(open) && !IsInUse(open) && !IsBusy;

        /// <summary>
        /// <paramref name="screen"/>, or for one that has had its answer and cannot be used again (a
        /// question, the mod download screen, a wait that can be cancelled), the one it was opened from. Null
        /// when there is none.
        /// </summary>
        internal static GuiScreen Behind(GuiScreen screen)
        {
            while (IsPassing(screen)) screen = screen.ParentScreen;

            return screen;
        }

        /// <summary>
        /// Answers Cancel to the first open BetterMods question among the screens that
        /// <see cref="Behind"/> skips. False when there is none.
        /// </summary>
        private static bool CancelQuestion(GuiScreen screen)
        {
            for (; IsPassing(screen); screen = screen.ParentScreen)
            {
                if (screen is GuiScreenBetterModsConfirm question && question.Cancel()) return true;
                if (screen is GuiScreenLicensePrompt license && license.Cancel()) return true;
            }

            return false;
        }

        private static bool IsPassing(GuiScreen screen)
        {
            return screen is GuiScreenBetterModsConfirm || screen is GuiScreenBetterModsTextPrompt || screen is GuiScreenLicensePrompt
                   || screen is GuiScreenProfileMismatch || screen is GuiScreenDownloadMods || screen is GuiScreenBetterModsProgress { CanCancel: true }
                   || IsNamed(screen, "GuiScreenConfirmAction");
        }

        /// <summary>A world is running, being loaded or being left. <c>GuiScreenExitingServer</c> derives from the second type.</summary>
        internal static bool IsWorld(GuiScreen screen) => screen is GuiScreenRunningGame || IsNamed(screen, "GuiScreenConnectingToServer");

        /// <summary>For the game's internal screen types, which cannot be named in code.</summary>
        internal static bool IsNamed(GuiScreen screen, string typeName)
        {
            for (Type type = screen?.GetType(); type != null; type = type.BaseType)
            {
                if (type.Name == typeName) return true;
            }

            return false;
        }

        private static void LogFailure(Exception e)
        {
            BetterModsModSystem.Logger?.Error("[BetterMods] The restart check failed.");
            BetterModsModSystem.Logger?.Error(e);
        }
    }
}
