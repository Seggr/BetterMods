using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BetterMods.Gui;
using BetterMods.Hook;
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

namespace BetterMods.Licensing
{
    /// <summary>
    /// Where the license prompts are asked from: the moments a mod with a license that was not accepted
    /// would be switched on, or loaded. Installs ask in <c>ModUpdateService</c>, the early load in
    /// <c>EarlyLoader</c>. Whatever goes wrong in here is logged and holds nothing back.
    /// </summary>
    internal static class LicenseGate
    {
        /// <summary>The world and the join whose prompts were just answered: the start that follows is not held up again.</summary>
        private static StartServerArgs allowedWorld;
        private static Task<ServerConnectData> allowedJoin;

        /// <summary>Internal in the game since 1.23. Never null where it is used: its patch leads there.</summary>
        private static readonly MethodInfo ConnectToMultiplayer = AccessTools.Method(typeof(ScreenManager), "ConnectToMultiplayer",
            new[] { typeof(Task<ServerConnectData>), typeof(string) });

        /// <summary>Of several joins and world starts, only the latest goes on.</summary>
        private static readonly JoinTurns Turns = new JoinTurns();

        private enum StartUpCheck
        {
            NotStarted,
            Running,
            Done
        }

        private static StartUpCheck startUp;

        /// <summary>The licenses of the open world's mods, or null in the main menu. Replaced as a whole: read on any thread.</summary>
        private static volatile LoadedLicenses loadedLicenses;

        // ---------------------------------------------------------------- switching mods on

        /// <summary>
        /// Before <paramref name="mods"/> are switched on. False: nothing to ask, go ahead. True: the player
        /// is being asked, and <paramref name="then"/> gets the answers - do nothing until then, and look
        /// everything up again, since the screen may have been rebuilt.
        /// </summary>
        public static bool AskFirst(LicensePromptKind kind, IEnumerable<ModContainer> mods, Action<LicenseOutcome> then)
        {
            return AskFirst(kind, mods, null, then);
        }

        /// <summary>
        /// <see cref="AskFirst(LicensePromptKind, IEnumerable{ModContainer}, Action{LicenseOutcome})"/> for mods
        /// that are switched on together in a profile: those that need a declined one stay off as well
        /// (<see cref="LicenseOutcome.IsOff"/>).
        /// </summary>
        public static bool AskBeforeEnable(LicensePromptKind kind, string profileId, IEnumerable<ModContainer> installed,
            IReadOnlyList<ModContainer> mods, Action<LicenseOutcome> then)
        {
            if (kind != LicensePromptKind.Enable || mods.Count < 2) return AskFirst(kind, mods, then);

            return AskFirst(kind, mods, () =>
            {
                HashSet<string> keys = new HashSet<string>(mods.Select(InstalledModScanner.EntryKey).Where(key => key != null), StringComparer.OrdinalIgnoreCase);
                HashSet<string> ids = new HashSet<string>(mods.Select(InstalledModScanner.ModIdOf).Where(id => id != null), StringComparer.OrdinalIgnoreCase);

                // As the profile will be. Mods that are on already do not get worse by this.
                List<LicensedCopy> copies = CopiesOf(ModGrouping.Build(installed.Where(m => m?.Info != null).ToList(), profileId),
                    (group, i) => ids.Contains(group.ModId) ? keys.Contains(group.Keys[i]) : group.Enabled && i == group.SelectedIndex);
                return PlannerFor(copies, ids.Contains);
            }, then);
        }

        private static bool AskFirst(LicensePromptKind kind, IEnumerable<ModContainer> mods, Func<LicenseDeclinePlanner> planner, Action<LicenseOutcome> then)
        {
            try
            {
                return AskFor(kind, mods.Select(mod => LicenseStore.Inspect(mod?.SourcePath)), planner, then);
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
                return false;
            }
        }

        private static bool AskFor(LicensePromptKind kind, IEnumerable<LicenseInfo> licenses, Func<LicenseDeclinePlanner> planner, Action<LicenseOutcome> then)
        {
            List<LicenseInfo> pending = licenses.Where(LicenseStore.MustAsk).ToList();
            if (pending.Count == 0) return false;

            LicensePrompts.Ask(kind, pending, then, planner?.Invoke());
            return true;
        }

        /// <summary>
        /// Before a profile is applied: asks for every mod it has switched on. The mods the player declines, and
        /// those that need them, are switched off in it before <paramref name="apply"/> runs. When the question
        /// is closed, or that cannot be stored, it does not run at all. False: nothing to ask, apply it.
        /// </summary>
        public static bool AskBeforeApply(string profileId, IEnumerable<ModContainer> installed, Action apply)
        {
            try
            {
                List<ModVersionGroup> groups = ModGrouping.Build(installed.Where(m => m?.Info != null).ToList(), profileId);
                LicenseDeclinePlanner planner = PlannerFor(CopiesOf(groups, (group, i) => group.Enabled && i == group.SelectedIndex), _ => true);

                return AskFirst(LicensePromptKind.Profile, groups.Where(g => g.Enabled).Select(g => g.Selected), () => planner, outcome =>
                    LicenseRounds.Apply(outcome, planner, off => ProfileStore.SetVersionSelections(profileId, off), apply, () =>
                    {
                        string reason = ProfileStore.TakeWriteProblem()?.Local ?? Tr.T("unexpected error, see the log");
                        BetterModsModSystem.Logger?.Error("[BetterMods] Profile '{0}' was not applied: {1} could not be switched off in it after their licenses were declined.",
                            profileId, string.Join(", ", outcome.Declined));
                        LicensePrompts.Tell(LicensePromptText.NotApplied(LicensePromptText.List(outcome.Declined), reason));
                    }));
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
                return false;
            }
        }

        // ---------------------------------------------------------------- the start of the game

        /// <summary>
        /// The main menu opened: the first time, every mod that is on is checked, in the background, and the
        /// prompts come up as soon as the menu is idle - after the restart question, if there is one.
        /// </summary>
        public static void OnMainMenu()
        {
            if (startUp != StartUpCheck.NotStarted) return;
            startUp = StartUpCheck.Running;

            Task.Run(() =>
            {
                List<LicenseInfo> pending = Pending(null);
                ScreenManager.EnqueueMainThreadTask(() => AskAtStartUp(pending, waited: false));
            });
        }

        private static void AskAtStartUp(List<LicenseInfo> pending, bool waited)
        {
            try
            {
                if (pending.Count == 0)
                {
                    startUp = StartUpCheck.Done;
                    return;
                }

                if (!RestartGate.IsMenuIdle)
                {
                    ScreenManager.EnqueueCallBack(() => AskAtStartUp(pending, waited: true), 1000, "bettermods-license-startup");
                    return;
                }

                if (waited)
                {
                    // The player may have switched mods meanwhile, or started a world, which asks for itself.
                    startUp = StartUpCheck.NotStarted;
                    OnMainMenu();
                    return;
                }

                Ask(LicensePromptKind.StartUp, pending, outcome =>
                {
                    if (outcome.NotShown)
                    {
                        AskAtStartUp(pending, waited: true);
                        return;
                    }

                    startUp = StartUpCheck.Done;
                    if (outcome.Declined.Count == 0) return;

                    if (SwitchOff(outcome.Declined, out List<LicensedCopy> dependents, out TrMessage problem)) TellSwitchedOff(outcome.Declined, dependents);
                    else TellNotSwitchedOff(outcome.Declined, problem);
                });
            }
            catch (Exception e)
            {
                startUp = StartUpCheck.Done;
                LicenseStore.LogFailure(e);
            }
        }

        // ---------------------------------------------------------------- starting a world

        /// <summary>The player started a world, whatever is still asked about it: a join that is not through yet is over.</summary>
        public static void OnWorldStart() => Turns.Begin();

        /// <summary>
        /// The last check before a world starts, once the restore offer and the profile question have
        /// settled which mods it gets - read from disk, so a file copied in while the game runs counts.
        /// False: the player is being asked, and the world starts again from the answer. The mods they
        /// decline are switched off first; Cancel leads back to the world list.
        /// </summary>
        public static bool AllowWorldStart(ScreenManager screenManager, StartServerArgs args)
        {
            try
            {
                int turn = Turns.Begin();
                return LicenseRounds.Settle(() => Pending(null), (pending, answered) => Ask(LicensePromptKind.WorldStart, pending, answered), outcome =>
                {
                    // Something newer has the screen, and must keep it.
                    if (!Turns.IsCurrent(turn)) return false;

                    if (!outcome.Cancelled)
                    {
                        if (outcome.Declined.Count == 0) return true;
                        if (SwitchOff(outcome.Declined, out List<LicensedCopy> dependents, out TrMessage problem))
                        {
                            if (!outcome.Named(dependents)) TellSwitchedOff(outcome.Declined, dependents);
                            return true;
                        }

                        // Never into a world with a mod whose license was just declined.
                        TellNotSwitchedOff(outcome.Declined, problem);
                    }

                    screenManager.LoadAndCacheScreen(typeof(GuiScreenSingleplayer));
                    return false;
                }, () =>
                {
                    SavegameProfileGate.SyncServerArgs(args);
                    allowedWorld = args;
                    try
                    {
                        screenManager.ConnectToSingleplayer(args);
                    }
                    finally
                    {
                        allowedWorld = null;
                    }
                });
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
                return true;
            }
        }

        /// <summary>This start comes from the answered prompts, with everything before them already settled.</summary>
        public static bool IsAnswered(StartServerArgs args) => args != null && ReferenceEquals(allowedWorld, args);

        // ---------------------------------------------------------------- joining a server

        /// <summary>
        /// Before a server is joined: the player's own mods, and those the game downloaded for this server
        /// into its own folder. The first join, before that download, has no such folder and asks only for
        /// the player's own. False: the player is being asked, and accepting everything joins.
        /// <para>
        /// Links and redirects are only asked about here, after the player's yes to the game's own question
        /// (<c>AskForConnectToMultiplayer</c>): it comes to the same method as every other join.
        /// </para>
        /// </summary>
        /// <param name="screenManager">The game's.</param>
        /// <param name="connection">The address lookup the game started for this join, and for no other. The join goes on with the same one.</param>
        /// <param name="password">The server's, or null.</param>
        public static bool AllowServerJoin(ScreenManager screenManager, Task<ServerConnectData> connection, string password)
        {
            try
            {
                if (connection == null || ReferenceEquals(allowedJoin, connection)) return true;

                int turn = Turns.Begin();
                if (connection.IsCompleted || !HasServerFolders()) return SettleJoin(screenManager, connection, password, turn);

                LookUpAndJoin(screenManager, connection, password, turn);
                return false;
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
                return true;
            }
        }

        private static bool SettleJoin(ScreenManager screenManager, Task<ServerConnectData> connection, string password, int turn)
        {
            // No such server: the game says so, and loads nothing.
            if (connection.IsFaulted || connection.IsCanceled) return true;

            string folder = connection.IsCompleted ? ServerFolder(connection.Result) : null;
            return LicenseRounds.Settle(() => Pending(folder, onServer: true), (pending, answered) => LicensePrompts.Ask(LicensePromptKind.ServerJoin, pending, answered),
                outcome => outcome.AllAllowed && Turns.IsCurrent(turn), () => Join(screenManager, connection, password));
        }

        private static void Join(ScreenManager screenManager, Task<ServerConnectData> connection, string password)
        {
            allowedJoin = connection;
            try
            {
                ConnectToMultiplayer.Invoke(screenManager, new object[] { connection, password });
            }
            finally
            {
                allowedJoin = null;
            }
        }

        /// <summary>
        /// Whether the game has downloaded mods for any server. Only then does the address matter here; without,
        /// a lookup that still runs is left to the game, which waits for it.
        /// </summary>
        private static bool HasServerFolders()
        {
            return Directory.Exists(GamePaths.DataPathServerMods) && Directory.EnumerateDirectories(GamePaths.DataPathServerMods).Any();
        }

        /// <summary>
        /// Waits for the game's lookup of the server's address, behind a window with Cancel, and then goes on as
        /// without the wait. It can take many seconds: a name without a port, or a rented server.
        /// </summary>
        private static void LookUpAndJoin(ScreenManager screenManager, Task<ServerConnectData> connection, string password, int turn)
        {
            GuiScreen from = RestartGate.Behind(RestartGate.CurrentScreen);
            GuiScreenBetterModsProgress window = null;
            window = new GuiScreenBetterModsProgress(Tr.T("Joining the server"), // tr: window title
                () => Tr.T("Looking up the server's address..."), screenManager, from, () =>
                {
                    Turns.End(turn);
                    ScreenManager.EnqueueMainThreadTask(() =>
                    {
                        if (ReferenceEquals(RestartGate.CurrentScreen, window)) RestartGate.GoBack(screenManager, from);
                    });
                });
            screenManager.LoadScreen(window);

            connection.ContinueWith(_ => ScreenManager.EnqueueMainThreadTask(() => AfterLookup(screenManager, connection, password, turn, window, from)),
                TaskScheduler.Default);
        }

        /// <summary>
        /// Goes on with the join only from its own window. A question over it, such as whether to follow a join
        /// link, is answered first: Cancel there leads back to this window, and accepting it starts a newer join.
        /// </summary>
        private static void AfterLookup(ScreenManager screenManager, Task<ServerConnectData> connection, string password, int turn,
            GuiScreen window, GuiScreen from)
        {
            try
            {
                switch (Turns.AfterLookup(turn, ReferenceEquals(RestartGate.CurrentScreen, window), IsOpen(window)))
                {
                    case JoinStep.Wait:
                        ScreenManager.EnqueueCallBack(() => AfterLookup(screenManager, connection, password, turn, window, from), 200, "bettermods-license-lookup");
                        return;

                    case JoinStep.Drop:
                        Turns.End(turn);
                        BetterModsModSystem.Logger?.Notification("[BetterMods] Not joining {0}: it was cancelled, or something else was started while its address was looked up.",
                            connection.IsCompletedSuccessfully ? connection.Result.Host : "the server");
                        return;
                }

                RestartGate.GoBack(screenManager, from);
                if (!SettleJoin(screenManager, connection, password, turn)) return;
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
                if (!Turns.IsCurrent(turn)) return;
            }

            Join(screenManager, connection, password);
        }

        /// <summary>On screen, or under one that leads back to it.</summary>
        private static bool IsOpen(GuiScreen screen)
        {
            for (GuiScreen open = RestartGate.CurrentScreen; open != null; open = open.ParentScreen)
            {
                if (ReferenceEquals(open, screen)) return true;
            }

            return false;
        }

        /// <summary>Where the game keeps the mods it downloaded for a server, or null when it has none.</summary>
        private static string ServerFolder(ServerConnectData data)
        {
            if (data?.Host == null) return null;

            // SystemModHandler.OnServerIdentificationReceived (1.23.0-pre.4).
            string folder = Path.Combine(GamePaths.DataPathServerMods, GamePaths.ReplaceInvalidChars(data.Host + "-" + data.Port));
            return Directory.Exists(folder) ? folder : null;
        }

        // ---------------------------------------------------------------- inside a world

        /// <summary>
        /// Before the game leaves a world to load it again. It would not come back to the menu, so there is
        /// no moment to ask: with a license open, the player stays in the world and is told why.
        /// <para>
        /// Since 1.23 a redirect comes this way too. It is let through: the client has already left that server,
        /// and <see cref="AllowServerJoin"/> asks before the new one is joined.
        /// </para>
        /// </summary>
        public static bool AllowReload(GuiScreenRunningGame screen, bool reconnect)
        {
            try
            {
                ClientMain game = RestartGate.GameOf(screen);
                if (game == null || (reconnect && game.GetRedirect() != null)) return true;

                List<LicenseInfo> pending = game.IsSingleplayer ? Pending(null) : Pending(ServerFolder(game.Connectdata), onServer: true);
                if (pending.Count == 0) return true;

                // Until this is cleared the game asks again every frame and draws nothing.
                if (reconnect) game.doReconnect = false;

                string mods = LicensePromptText.List(pending);
                BetterModsModSystem.Logger?.Notification("[BetterMods] Not reloading this world, as these licenses were not accepted: {0}.", mods);
                LicensePrompts.Tell(LicensePromptText.NotReloaded(mods));
                return false;
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
                return true;
            }
        }

        /// <summary>
        /// Notes the licenses of the mods a world was loaded with, while their files are still the ones that were
        /// loaded.
        /// </summary>
        public static void CaptureLoaded(IModLoader modLoader)
        {
            try
            {
                loadedLicenses = new LoadedLicenses(modLoader.Mods.OfType<ModContainer>().Select(mod => new LoadedMod
                {
                    ModId = InstalledModScanner.ModIdOf(mod),
                    Version = mod.Info?.Version ?? "",
                    Path = mod.SourcePath,
                    CannotDeclare = mod.SourceType == EnumModSourceType.CS || mod.SourceType == EnumModSourceType.DLL
                                    || mod.Info?.CoreMod == true || DependencyRules.IsGameProvided(InstalledModScanner.ModIdOf(mod), null)
                }), path =>
                {
                    LicenseInfo info = LicenseStore.Inspect(path);
                    if (info == null) LicenseStore.LogOnce("[BetterMods] A loaded mod is no longer at '" + path + "', so it is not known whether it has a license to accept.");
                    return info;
                });
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
            }
        }

        public static void ForgetLoaded() => loadedLicenses = null;

        /// <summary>
        /// A world is up. Asks for loaded mods with an open license - the ones that got past the checks
        /// before: a server switches on its own mods even where the player has them off, which is not known
        /// before the join.
        /// </summary>
        public static void OnWorldStarted(ICoreClientAPI api)
        {
            api.Event.LevelFinalize += () =>
            {
                try
                {
                    LoadedLicenses loaded = loadedLicenses;
                    if (loaded != null) AskFor(LicensePromptKind.Loaded, loaded.All, null, _ => { });
                }
                catch (Exception e)
                {
                    LicenseStore.LogFailure(e);
                }
            };
        }

        // ---------------------------------------------------------------- shared

        /// <summary>
        /// The copies the game would load now whose license is open. Of a server's folder that is also the
        /// newest copy of each mod, switched off or not: the server decides about those.
        /// <paramref name="onServer"/>: for someone else's server, where server-side mods are not loaded.
        /// </summary>
        private static List<LicenseInfo> Pending(string serverFolder, bool onServer = false)
        {
            try
            {
                if (!ProfileStore.TryGetLiveDisabledMods(out List<string> disabled)) return new List<LicenseInfo>();

                List<LicenseInfo> loading = LicenseRules.WillLoad(LicenseStore.Installed(serverFolder), disabled, onServer);
                if (serverFolder != null)
                {
                    loading.AddRange(LicenseRules.WillLoad(LicenseStore.InFolder(serverFolder), new List<string>(), onServer));
                }

                return loading.FindAll(LicenseStore.MustAsk);
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
                return new List<LicenseInfo>();
            }
        }

        /// <summary>Asks about mods that are switched off when they are declined, in the profile in use and the game's settings.</summary>
        private static void Ask(LicensePromptKind kind, List<LicenseInfo> pending, Action<LicenseOutcome> done)
        {
            LicensePrompts.Ask(kind, pending, done, PlannerFor(LiveCopies(), _ => true));
        }

        private static LicenseDeclinePlanner PlannerFor(IReadOnlyList<LicensedCopy> copies, System.Func<string, bool> mayGoOff)
        {
            return new LicenseDeclinePlanner(copies, copy => LicenseStore.MustAsk(LicenseStore.Inspect(copy.Path)), DependencyRules.Satisfies,
                modId => !SharedModRule.IsShared(modId) && !DependencyRules.IsGameProvided(modId, null) && mayGoOff(modId));
        }

        /// <summary>Every installed copy as the game has it switched now: from disk, and the loose files from the menu's list.</summary>
        private static List<LicensedCopy> LiveCopies()
        {
            if (!ProfileStore.TryGetLiveDisabledMods(out List<string> disabled)) disabled = new List<string>();

            List<LicensedCopy> copies = LicenseStore.Installed().ConvertAll(info => new LicensedCopy
            {
                ModId = info.ModId,
                Version = info.Version,
                Name = LicensePromptText.NameOf(info),
                Path = info.Path,
                Dependencies = info.Dependencies
            });

            int onDisk = copies.Count;
            foreach (ModContainer mod in InstalledModScanner.MenuMods(ClientProgram.screenManager, out bool _))
            {
                if (InstalledModScanner.ModIdOf(mod) == null) continue;

                int same = copies.FindIndex(0, onDisk, copy => Same(copy.Path, mod.SourcePath));
                if (same < 0)
                {
                    if (File.Exists(mod.SourcePath)) copies.Add(CopyOf(mod));
                    continue;
                }

                string key = InstalledModScanner.EntryKey(mod);
                if (key != copies[same].Key) copies[same].MenuKey = key;
            }

            foreach (LicensedCopy copy in copies) copy.Enabled = !HookModLocator.IsDisabled(disabled, copy.ModId, copy.Version);
            return copies;
        }

        private static List<LicensedCopy> CopiesOf(IEnumerable<ModVersionGroup> groups, System.Func<ModVersionGroup, int, bool> isOn)
        {
            List<LicensedCopy> copies = new List<LicensedCopy>();
            foreach (ModVersionGroup group in groups)
            {
                for (int i = 0; i < group.Versions.Count; i++)
                {
                    LicensedCopy copy = CopyOf(group.Versions[i]);
                    copy.Enabled = isOn(group, i);
                    copies.Add(copy);
                }
            }

            return copies;
        }

        private static LicensedCopy CopyOf(ModContainer mod)
        {
            return new LicensedCopy
            {
                ModId = InstalledModScanner.ModIdOf(mod),
                Version = mod.Info.Version,
                Name = InstalledModScanner.DisplayName(mod) + (string.IsNullOrEmpty(mod.Info.Version) ? "" : " " + mod.Info.Version),
                Path = mod.SourcePath,
                Dependencies = DependencyFixService.DependenciesOf(mod.Info)
            };
        }

        /// <summary>
        /// Switches <paramref name="mods"/> and those that need them (<paramref name="dependents"/>) off,
        /// as the mods screen does: in the profile in use and in the game's settings. False when that did not
        /// reach the settings.
        /// </summary>
        private static bool SwitchOff(List<LicenseInfo> mods, out List<LicensedCopy> dependents, out TrMessage problem)
        {
            LicenseDeclinePlan plan = PlannerFor(LiveCopies(), _ => true).Plan(mods);
            List<KeyValuePair<List<string>, string>> off = plan.Selections;
            dependents = plan.Dependents;

            // What the mods screen shows until the list is read again.
            foreach (ModContainer copy in InstalledModScanner.MenuMods(ClientProgram.screenManager, out bool _))
            {
                string key = InstalledModScanner.EntryKey(copy);
                if (key != null && copy.Status == ModStatus.Enabled && off.Exists(mod => mod.Value != key && mod.Key.Contains(key))) copy.Status = ModStatus.Disabled;
            }

            // The profile whose mods are the live ones, even when it is for another game version.
            ModProfile profile = ProfileStore.HiddenActiveProfile ?? ProfileStore.ActiveProfile;
            bool stored = profile != null && ProfileStore.SetVersionSelections(profile.Id, off).TrueForAll(held => held);
            bool live = ProfileStore.PushGroupsToClientSettings(off, exactCase: true);
            problem = ProfileStore.TakeWriteProblem();

            bool done = live && ProfileStore.TryGetLiveDisabledMods(out List<string> disabled)
                             && off.TrueForAll(mod => DisabledListRules.IsApplied(disabled, mod.Key, mod.Value));
            BetterModsModSystem.Logger?.Notification("[BetterMods] {0} after their licenses were declined: {1}{2} (profile '{3}'{4}).",
                done ? "Switched off" : "Could not switch off", string.Join(", ", mods),
                dependents.Count > 0 ? "; and because they need those: " + string.Join(", ", dependents.Select(copy => copy.Name)) : "", profile?.Name, stored ? "" : ", not stored in it");
            return done;
        }

        private static void TellSwitchedOff(List<LicenseInfo> mods, List<LicensedCopy> dependents)
        {
            string done = LicensePromptText.SwitchedOff(LicensePromptText.List(mods));
            if (dependents.Count > 0) done += "\n" + LicensePromptText.AlsoSwitchedOff(LicensePromptText.Names(dependents.ConvertAll(copy => copy.Name), 10));
            BetterModsToast.ShowInfo(done);
        }

        private static void TellNotSwitchedOff(List<LicenseInfo> mods, TrMessage problem)
        {
            LicensePrompts.Tell(LicensePromptText.NotSwitchedOff(LicensePromptText.List(mods), problem?.Local ?? Tr.T("unexpected error, see the log")));
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // ---------------------------------------------------------------- for the API

        /// <summary>
        /// The copy of a mod that its status is about: the one loaded in this world, as it was then; else the one
        /// the game would load; else, when it is switched off, the newest installed. False when there is none.
        /// </summary>
        public static bool TryFindCopy(string modId, out LicenseInfo copy)
        {
            copy = null;
            if (string.IsNullOrWhiteSpace(modId)) return false;
            modId = modId.Trim();

            if (loadedLicenses is { } loaded && loaded.TryGet(modId, out copy)) return true;

            List<LicenseInfo> copies = LicenseStore.Installed().FindAll(info => Same(info.ModId, modId));
            if (!ProfileStore.TryGetLiveDisabledMods(out List<string> disabled)) disabled = new List<string>();

            copy = LicenseRules.WillLoad(copies, disabled, m => m.ModId, m => m.Version).FirstOrDefault()
                   ?? LicenseRules.WillLoad(copies, new List<string>(), m => m.ModId, m => m.Version).FirstOrDefault();
            return copy != null;
        }
    }
}
