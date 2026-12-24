using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BetterMods.Gui;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Updates;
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
        /// <summary>The world and the server whose prompts were just answered: their second start is not asked again.</summary>
        private static StartServerArgs allowedWorld;
        private static string allowedServer;

        private enum StartUpCheck
        {
            NotStarted,
            Running,
            Done
        }

        private static StartUpCheck startUp;

        // ---------------------------------------------------------------- switching mods on

        /// <summary>
        /// Before <paramref name="mods"/> are switched on. False: nothing to ask, go ahead. True: the player
        /// is being asked, and <paramref name="then"/> gets the answers - do nothing until then, and look
        /// everything up again, since the screen may have been rebuilt.
        /// </summary>
        public static bool AskFirst(LicensePromptKind kind, IEnumerable<ModContainer> mods, Action<LicenseOutcome> then)
        {
            try
            {
                List<LicenseInfo> pending = new List<LicenseInfo>();
                foreach (ModContainer mod in mods)
                {
                    LicenseInfo info = LicenseStore.Inspect(mod?.SourcePath);
                    if (LicenseStore.MustAsk(info)) pending.Add(info);
                }

                if (pending.Count == 0) return false;

                LicensePrompts.Ask(kind, pending, then);
                return true;
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
                return false;
            }
        }

        /// <summary>
        /// Before a profile is applied: asks for every mod it has switched on. The mods the player declines
        /// are switched off in it before <paramref name="apply"/> runs; when the question is closed it does
        /// not run at all. False: nothing to ask, apply it.
        /// </summary>
        public static bool AskBeforeApply(string profileId, IEnumerable<ModContainer> installed, Action apply)
        {
            try
            {
                List<ModVersionGroup> groups = ModGrouping.Build(installed.Where(m => m?.Info != null).ToList(), profileId);

                return AskFirst(LicensePromptKind.Profile, groups.Where(g => g.Enabled).Select(g => g.Selected), outcome =>
                {
                    if (outcome.Cancelled) return;

                    List<KeyValuePair<List<string>, string>> off = groups
                        .Where(g => IsDeclined(outcome, g.ModId))
                        .Select(g => new KeyValuePair<List<string>, string>(g.Keys, null))
                        .ToList();
                    if (off.Count > 0) ProfileStore.SetVersionSelections(profileId, off);

                    apply();
                });
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
                return false;
            }
        }

        public static bool IsDeclined(LicenseOutcome outcome, string modId)
        {
            return outcome.Declined.Exists(info => string.Equals(info.ModId, modId, StringComparison.OrdinalIgnoreCase));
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

                LicensePrompts.Ask(LicensePromptKind.StartUp, pending, outcome =>
                {
                    if (outcome.NotShown)
                    {
                        AskAtStartUp(pending, waited: true);
                        return;
                    }

                    startUp = StartUpCheck.Done;
                    if (outcome.Declined.Count == 0) return;

                    if (SwitchOff(outcome.Declined, out TrMessage problem)) BetterModsToast.ShowInfo(LicensePromptText.SwitchedOff(LicensePromptText.List(outcome.Declined)));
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
                List<LicenseInfo> pending = Pending(null);
                if (pending.Count == 0) return true;

                LicensePrompts.Ask(LicensePromptKind.WorldStart, pending, outcome =>
                {
                    TrMessage problem = null;
                    bool start = !outcome.Cancelled && (outcome.Declined.Count == 0 || SwitchOff(outcome.Declined, out problem));
                    if (!start)
                    {
                        // Never into a world with a mod whose license was just declined.
                        if (!outcome.Cancelled) TellNotSwitchedOff(outcome.Declined, problem);
                        screenManager.LoadAndCacheScreen(typeof(GuiScreenSingleplayer));
                        return;
                    }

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
                return false;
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
        /// </summary>
        public static bool AllowServerJoin(ScreenManager screenManager, string host, string password)
        {
            try
            {
                // Only the game's question whether to follow a link. Its yes comes back here with the address.
                if (host == null || host.Contains("vintagestoryjoin://")) return true;
                if (allowedServer != null && allowedServer == host) return true;

                List<LicenseInfo> pending = Pending(ServerFolder(host));
                if (pending.Count == 0) return true;

                LicensePrompts.Ask(LicensePromptKind.ServerJoin, pending, outcome =>
                {
                    if (!outcome.AllAllowed) return;

                    allowedServer = host;
                    try
                    {
                        screenManager.ConnectToMultiplayer(host, password);
                    }
                    finally
                    {
                        allowedServer = null;
                    }
                });
                return false;
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
                return true;
            }
        }

        /// <summary>Where the game keeps the mods it downloaded for a server, or null when it has none.</summary>
        private static string ServerFolder(string host)
        {
            // Resolving the address may ask a DNS server, so only when it can matter.
            if (!Directory.Exists(GamePaths.DataPathServerMods) || !Directory.EnumerateDirectories(GamePaths.DataPathServerMods).Any()) return null;

            try
            {
                return ServerFolder(ServerConnectData.FromHost(host));
            }
            catch (Exception)
            {
                // Not an address: the game says so itself when it tries.
                return null;
            }
        }

        private static string ServerFolder(ServerConnectData data)
        {
            if (data?.Host == null) return null;

            // SystemModHandler.OnServerIdentificationReceived (1.22.8).
            string folder = Path.Combine(GamePaths.DataPathServerMods, GamePaths.ReplaceInvalidChars(data.Host + "-" + data.Port));
            return Directory.Exists(folder) ? folder : null;
        }

        // ---------------------------------------------------------------- inside a world

        /// <summary>
        /// Before the game leaves a world to load it again. It would not come back to the menu, so there is
        /// no moment to ask: with a license open, the player stays in the world and is told why.
        /// </summary>
        public static bool AllowReload(GuiScreenRunningGame screen, bool reconnect)
        {
            try
            {
                ClientMain game = RestartGate.GameOf(screen);
                if (game == null) return true;

                List<LicenseInfo> pending = Pending(game.IsSingleplayer ? null : ServerFolder(game.Connectdata));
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
                    List<ModContainer> loaded = api.ModLoader.Mods.OfType<ModContainer>().ToList();
                    AskFirst(LicensePromptKind.Loaded, loaded, _ => { });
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
        /// </summary>
        private static List<LicenseInfo> Pending(string serverFolder)
        {
            try
            {
                if (!ProfileStore.TryGetLiveDisabledMods(out List<string> disabled)) return new List<LicenseInfo>();

                List<LicenseInfo> loading = LicenseRules.WillLoad(LicenseStore.Installed(serverFolder), disabled, m => m.ModId, m => m.Version);
                if (serverFolder != null)
                {
                    loading.AddRange(LicenseRules.WillLoad(LicenseStore.InFolder(serverFolder), new List<string>(), m => m.ModId, m => m.Version));
                }

                return loading.FindAll(LicenseStore.MustAsk);
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
                return new List<LicenseInfo>();
            }
        }

        /// <summary>
        /// Switches every installed copy of <paramref name="mods"/> off, as the mods screen does: in the
        /// profile in use and in the game's settings. False when that did not reach the settings.
        /// </summary>
        private static bool SwitchOff(List<LicenseInfo> mods, out TrMessage problem)
        {
            List<LicenseInfo> onDisk = LicenseStore.Installed();
            List<ModContainer> listed = InstalledModScanner.MenuMods(ClientProgram.screenManager, out bool _);

            List<KeyValuePair<List<string>, string>> off = new List<KeyValuePair<List<string>, string>>();
            foreach (LicenseInfo mod in mods)
            {
                List<string> keys = onDisk.Where(copy => Same(copy.ModId, mod.ModId)).Select(copy => copy.ModId + "@" + copy.Version)
                    .Concat(listed.Where(copy => Same(InstalledModScanner.ModIdOf(copy), mod.ModId)).Select(InstalledModScanner.EntryKey))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                off.Add(new KeyValuePair<List<string>, string>(keys, null));

                // What the mods screen shows until the list is read again.
                foreach (ModContainer copy in listed)
                {
                    if (copy.Status == ModStatus.Enabled && Same(InstalledModScanner.ModIdOf(copy), mod.ModId)) copy.Status = ModStatus.Disabled;
                }
            }

            // The profile whose mods are the live ones, even when it is for another game version.
            ModProfile profile = ProfileStore.HiddenActiveProfile ?? ProfileStore.ActiveProfile;
            bool stored = profile != null && ProfileStore.SetVersionSelections(profile.Id, off).TrueForAll(held => held);
            bool live = ProfileStore.PushGroupsToClientSettings(off);
            problem = ProfileStore.TakeWriteProblem();

            bool done = live && ProfileStore.TryGetLiveDisabledMods(out List<string> disabled) && off.TrueForAll(group => group.Key.TrueForAll(disabled.Contains));
            BetterModsModSystem.Logger?.Notification("[BetterMods] {0} after their licenses were declined: {1} (profile '{2}'{3}).",
                done ? "Switched off" : "Could not switch off", string.Join(", ", mods), profile?.Name, stored ? "" : ", not stored in it");
            return done;
        }

        private static void TellNotSwitchedOff(List<LicenseInfo> mods, TrMessage problem)
        {
            LicensePrompts.Tell(LicensePromptText.NotSwitchedOff(LicensePromptText.List(mods), problem?.Local ?? Tr.T("unexpected error, see the log")));
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // ---------------------------------------------------------------- for the API

        /// <summary>
        /// The copy of a mod that its status is about: the one loaded in this world; else the one the game
        /// would load; else, when it is switched off, the newest installed. False when there is none.
        /// <paramref name="copy"/> is null for a loose .dll or .cs file, which cannot declare a license.
        /// </summary>
        public static bool TryFindCopy(string modId, out LicenseInfo copy)
        {
            copy = null;
            if (string.IsNullOrWhiteSpace(modId)) return false;
            modId = modId.Trim();

            ModContainer loaded = BetterModsModSystem.LoadedMods?.Mods.OfType<ModContainer>().FirstOrDefault(mod => Same(InstalledModScanner.ModIdOf(mod), modId));
            if (loaded != null)
            {
                copy = LicenseStore.Inspect(loaded.SourcePath);
                return true;
            }

            List<LicenseInfo> copies = LicenseStore.Installed().FindAll(info => Same(info.ModId, modId));
            if (!ProfileStore.TryGetLiveDisabledMods(out List<string> disabled)) disabled = new List<string>();

            copy = LicenseRules.WillLoad(copies, disabled, m => m.ModId, m => m.Version).FirstOrDefault()
                   ?? LicenseRules.WillLoad(copies, new List<string>(), m => m.ModId, m => m.Version).FirstOrDefault();
            return copy != null;
        }
    }
}
