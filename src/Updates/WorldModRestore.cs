using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Gui;
using BetterMods.Localization;
using BetterMods.Profiles;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.Client;
using Vintagestory.Common;

namespace BetterMods.Updates
{
    /// <summary>
    /// The world-start offer to restore missing mods: when a singleplayer world's recorded mod list
    /// (<see cref="SavegameBinding.ModList"/>, else the in-save mirror) names a <c>modid@version</c> that is
    /// neither installed nor superseded by a newer installed version (<see cref="WorldRestoreRules.MissingMods"/>),
    /// the start is held and the player is asked: <b>Download and play</b>, <b>Play anyway</b>, or Cancel.
    /// <para>
    /// "Download and play" installs exactly those versions with the hardened installer
    /// (<see cref="ModUpdateService.StartDependencyInstall"/>: blocklist, validated file name, allowed
    /// hosts, archive identity, never overwriting), whose profile transaction switches each one ON in the
    /// profile the world uses - the one it is bound to when that is a profile for this game version, else
    /// the active one - and pins every other profile. Then <see cref="DependencyFixService"/> runs for each
    /// restored mod in turn (as the install queue does), and the start resumes through
    /// <c>SavegameProfileGate.ResumeAfterRestore</c>, i.e. the original <c>ConnectToSingleplayer</c>
    /// with the original <c>StartServerArgs</c>: the profile check then runs on the mods as they are now.
    /// </para>
    /// <para>
    /// Anything that did not work - offline, a release that is retracted, blocked or not on the DB, a
    /// failed download, a dependency that could not be fixed - stops before the world: an error toast
    /// that opens this run's <see cref="OperationLog"/>, and a prompt offering Play anyway or Cancel. The
    /// world is never started silently with half the mods. A restored version that cannot load until a
    /// restart (another version of that code mod is resident: <see cref="LoadedModVersions"/>) is said so,
    /// before and after; nothing else warns about a restart.
    /// </para>
    /// <para>Main menu, main thread only. Never throws: a failure degrades to the vanilla start.</para>
    /// </summary>
    public static class WorldModRestore
    {
        /// <summary>A line for a run's log and its window; <paramref name="step"/> builds the text and may run twice.</summary>
        private static TrMessage Line(Func<string> step)
        {
            return Tr.Both(() => "[BetterMods] " + Tr.T("Restore: {0}", step())); // tr: a line of a log about downloading a world's mods; {0} is what happened
        }

        private sealed class RestoreRun
        {
            public ScreenManager Manager;
            public GuiScreen Parent;
            public Action<List<string>> Resume;
            public OperationLog Log;
            public string WorldName;
            public string ProfileId;
            public string ProfileName;
            public List<RestoreMod> Mods;
            public GuiScreenBetterModsProgress Progress;

            /// <summary>Downloads are done; the dependency fixer is running.</summary>
            public bool Fixing;

            public string Status = Tr.T("Looking up the mods on the mod DB...");

            public readonly List<RestoreMod> Installed = new List<RestoreMod>();
            public readonly List<KeyValuePair<string, string>> Failed = new List<KeyValuePair<string, string>>();
            public readonly List<string> FailedKeys = new List<string>();

            /// <summary>How many of <see cref="Failed"/> are licenses the player declined.</summary>
            public int Declined;
            public readonly List<string> DependencyProblems = new List<string>();
            public readonly Queue<string> ToFix = new Queue<string>();
        }

        /// <summary><c>ScreenManager.CurrentScreen</c> (internal): the screen the log window opens over.</summary>
        private static readonly AccessTools.FieldRef<ScreenManager, GuiScreen> CurrentScreenRef =
            GameFields.Ref<ScreenManager, GuiScreen>("CurrentScreen", "the restore log window opens over the world list");

        private static RestoreRun running;

        /// <summary>A restore is downloading or fixing dependencies.</summary>
        public static bool IsRunning => running != null;

        /// <summary>
        /// Puts the restore prompt up for this start when the world misses a mod that can be fetched, and
        /// returns true (the caller swallows the start). <paramref name="resume"/> re-enters the start; its
        /// argument is the keys the player chose to play without (null for none). False - start as before
        /// - when nothing is missing, nothing can be read reliably, there is no profile to switch the mods
        /// on in, the config is unreadable, or anything fails. Never throws.
        /// </summary>
        public static bool TryOffer(
            ScreenManager screenManager, SavegameFileInfo info, string saveFilePath, ModProfile active, GuiScreen parent,
            Action<List<string>> resume)
        {
            try
            {
                if (screenManager == null || info == null || !info.Ok || active == null || resume == null) return false;
                if (BetterModsModSystem.ClientApi != null) return false;

                List<string> worldList = ProfileStore.GetModList(info.SavegameId, saveFilePath) ?? info.MirroredModList;
                if (worldList == null || worldList.Count == 0) return false;

                List<ModContainer> installed = InstalledModScanner.MenuMods(screenManager, out bool reliable);
                if (!reliable)
                {
                    BetterModsModSystem.Logger?.Warning("[BetterMods] Restore: the installed mod list is incomplete, so this world's missing mods are not offered.");
                    return false;
                }

                List<string> keys = new List<string>();
                HashSet<string> core = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (ModContainer mod in installed)
                {
                    string key = InstalledModScanner.EntryKey(mod);
                    string modId = InstalledModScanner.ModIdOf(mod);
                    if (key == null || string.IsNullOrEmpty(modId)) continue;

                    keys.Add(key);
                    if (mod.Info.CoreMod) core.Add(modId);
                    if (!names.ContainsKey(modId) && !string.IsNullOrWhiteSpace(mod.Info.Name)) names[modId] = mod.Info.Name;
                }

                List<RestoreMod> missing = WorldRestoreRules.MissingMods(worldList, keys, core);
                if (missing.Count == 0) return false;

                if (ProfileStore.PersistenceSuspended)
                {
                    BetterModsModSystem.Logger?.Warning("[BetterMods] Restore: the profile config is unreadable, so this world's missing mods ({0}) are not offered.",
                        string.Join(", ", WorldRestoreRules.Keys(missing)));
                    return false;
                }

                foreach (RestoreMod mod in missing)
                {
                    if (names.TryGetValue(mod.ModId, out string name)) mod.Name = name;
                }

                ModProfile target = TargetProfile(info, saveFilePath, active);
                string restartNotice = RestartNotice(missing);

                BetterModsModSystem.Logger?.Notification("[BetterMods] Restore: world '{0}' recorded mods that are not installed: {1}. Asking whether to download them into profile '{2}'.",
                    info.WorldName, string.Join(", ", WorldRestoreRules.Keys(missing)), target.Name);

                screenManager.LoadScreen(new GuiScreenBetterModsConfirm(
                    WorldRestoreRules.PromptTitle(missing.Count),
                    WorldRestoreRules.PromptBody(info.WorldName, missing, target.Name, restartNotice),
                    Tr.T("Download and play"),
                    Tr.T("Play anyway"),
                    choice => OnOfferAnswer(screenManager, parent, info.WorldName, missing, target, resume, choice),
                    screenManager,
                    parent));

                return true;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Restore: could not check this world's mods; starting it as before.");
                BetterModsModSystem.Logger?.Error(e);
                return false;
            }
        }

        /// <summary>
        /// The profile the restored versions are switched on in: the one the world is bound to (the local
        /// binding, else the in-save mirror) when it is a profile for this game version - the binding is the
        /// profile the world last started with, and the profile check that follows offers it - else the
        /// active one, whose set the start uses.
        /// </summary>
        private static ModProfile TargetProfile(SavegameFileInfo info, string saveFilePath, ModProfile active)
        {
            string boundId = ProfileStore.GetBoundProfileId(info.SavegameId, saveFilePath);
            if (boundId == null && !string.IsNullOrWhiteSpace(info.MirroredProfileId)) boundId = info.MirroredProfileId;

            ModProfile bound = boundId != null ? ProfileStore.FindProfile(boundId) : null;
            return bound != null && ProfileStore.IsForThisClient(bound) ? bound : active;
        }

        /// <summary>
        /// The existing restart sentence (<see cref="LoadedModVersions.Describe(List{string})"/>) for the mods
        /// of <paramref name="mods"/> whose other version this process already holds, or null for none.
        /// </summary>
        private static string RestartNotice(IEnumerable<RestoreMod> mods)
        {
            List<string> ids = mods.Where(m => LoadedModVersions.NeedsRestart(m.ModId, true, m.Version)).Select(m => m.ModId).ToList();
            return LoadedModVersions.Describe(ids);
        }

        private static void OnOfferAnswer(
            ScreenManager screenManager, GuiScreen parent, string worldName, List<RestoreMod> missing, ModProfile target,
            Action<List<string>> resume, BetterModsConfirmChoice choice)
        {
            try
            {
                switch (choice)
                {
                    case BetterModsConfirmChoice.Confirm:
                        Start(screenManager, parent, worldName, missing, target, resume);
                        return;

                    case BetterModsConfirmChoice.Extra:
                        BetterModsModSystem.Logger?.Notification("[BetterMods] Restore: the player chose to play without {0}.",
                            string.Join(", ", WorldRestoreRules.Keys(missing)));
                        resume(WorldRestoreRules.Keys(missing));
                        return;

                    default:
                        BackToWorldList(screenManager);
                        return;
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Restore: could not act on the answer; returning to the world list.");
                BetterModsModSystem.Logger?.Error(e);
                BackToWorldList(screenManager);
            }
        }

        // ---------------------------------------------------------------- run

        private static void Start(
            ScreenManager screenManager, GuiScreen parent, string worldName, List<RestoreMod> missing, ModProfile target, Action<List<string>> resume)
        {
            TrMessage title = Tr.Both(() => WorldRestoreRules.OperationTitle + (string.IsNullOrWhiteSpace(worldName) ? "" : " '" + worldName.Trim() + "'"));
            RestoreRun run = new RestoreRun
            {
                Manager = screenManager,
                Parent = parent,
                Resume = resume,
                Log = new OperationLog(title),
                WorldName = worldName,
                ProfileId = target.Id,
                ProfileName = target.Name,
                Mods = missing
            };

            run.Log.Info(Line(() => Tr.T("downloading {0} for world '{1}' into profile '{2}'.", // tr: a list of mods, a world, a profile
                string.Join(", ", WorldRestoreRules.Keys(missing)), worldName, target.Name)));

            TrMessage refusal = running != null ? Tr.Both(() => Tr.T("another restore is running"))
                : ModUpdateService.IsInstalling || DependencyFixService.IsRunning || ModInstallQueue.IsRunning || ModFilePurger.IsRunning
                    ? Tr.Both(() => Tr.T("BetterMods is busy installing or removing mods - try again when it finishes"))
                : ProfileStore.PersistenceSuspended ? Tr.Both(() => Tr.T("the profile config is unreadable"))
                : null;

            if (refusal != null)
            {
                FailAll(run, refusal);
                Fail(run);
                return;
            }

            List<InstalledModVersions> installed = InstalledModScanner.MenuModVersions(screenManager, out bool _);
            List<DependencyRelease> releases = missing.Select(mod => new DependencyRelease
            {
                ModId = mod.ModId,
                Version = mod.Version,
                ExistingKeys = new List<string>(installed.FirstOrDefault(v => string.Equals(v.ModId, mod.ModId, StringComparison.OrdinalIgnoreCase))?.Keys
                                                ?? new List<string>())
            }).ToList();

            running = run;
            run.Progress = new GuiScreenBetterModsProgress(title.Local, () => StatusOf(run), screenManager, parent);
            screenManager.LoadScreen(run.Progress);

            bool started = ModUpdateService.StartDependencyInstall(releases, run.ProfileId,
                results => OnInstalled(run, results), Tr.T("Restoring mods for this world"));

            if (!started)
            {
                FailAll(run, Tr.Both(() => Tr.T("the download could not start (another install is running, or the profile config is unreadable) - try again")));
                Fail(run);
            }
        }

        private static string StatusOf(RestoreRun run)
        {
            if (!run.Fixing && ModUpdateService.IsInstalling)
            {
                return WorldRestoreRules.DownloadingText(ModUpdateService.InstallFinished, ModUpdateService.InstallTotal, run.Mods);
            }

            return run.Status;
        }

        /// <summary>Main thread, once every download has finished and the menu's mod list has been reloaded.</summary>
        private static void OnInstalled(RestoreRun run, List<DependencyInstallResult> results)
        {
            if (run != running) return;

            try
            {
                foreach (RestoreMod mod in run.Mods)
                {
                    DependencyInstallResult result = results?.FirstOrDefault(r => string.Equals(r?.ModId, mod.ModId, StringComparison.OrdinalIgnoreCase));
                    if (result?.InstalledKey != null)
                    {
                        run.Installed.Add(mod);
                        run.ToFix.Enqueue(mod.ModId);
                        run.Log.Info(Line(() => Tr.T("installed {0} and switched it on in profile '{1}'.", result.InstalledKey, run.ProfileName)));
                        continue;
                    }

                    if (result?.Declined == true)
                    {
                        run.Declined++;
                        run.Failed.Add(new KeyValuePair<string, string>(mod.ModId + " " + mod.Version, result.Error.Local));
                        run.FailedKeys.Add(mod.Key);
                        run.Log.Info(Line(() => Tr.T("could not install {0}: {1}", mod.Key, result.Error)));
                        continue;
                    }

                    TrMessage error = result == null ? Tr.Both(() => Tr.T("the installer did not report on it")) : result.Error;
                    AddFailure(run, mod, error);
                }

                run.Fixing = true;
                NextFix(run);
            }
            catch (Exception e)
            {
                Abort(run, e);
            }
        }

        /// <summary>
        /// Fixes the dependencies of the next restored mod, one at a time, exactly as the install queue does
        /// (<c>ModInstallQueue.NextFix</c>): the fixer reports its outcome once it has stopped running, which
        /// is the cue for the next one; a fix that cannot start counts as a problem and moves on.
        /// </summary>
        private static void NextFix(RestoreRun run)
        {
            if (run != running) return;

            if (run.ToFix.Count == 0)
            {
                Finish(run);
                return;
            }

            string modId = run.ToFix.Dequeue();
            bool done = false;

            void Next(bool problem, TrMessage text)
            {
                if (done) return;
                done = true;
                if (problem) run.DependencyProblems.Add(string.IsNullOrWhiteSpace(text?.Local) ? Tr.T("the dependencies of {0} could not be fixed", modId) : text.Local);
                Post(run, () => NextFix(run));
            }

            ScreenManager manager = run.Manager;
            DependencyFixSurface surface = new DependencyFixSurface
            {
                Groups = profileId => ModGrouping.Build(
                    InstalledModScanner.MenuMods(manager, out bool _).Where(m => m?.Info != null).ToList(), profileId),
                AfterProfileEdit = (profileId, group) => ModsScreenProfileUi.MirrorToClientSettingsIfActive(profileId, group),
                CanDownload = true,
                Confirm = (title, body, label, answer) => ConfirmOverProgress(run, title, body, label, answer),
                Report = (text, isError) =>
                {
                    run.Status = ModUpdateRules.DisplayLine(text.Local, 300);
                    TrMessage line = Line(() => text.Current);
                    if (isError) run.Log.Warning(line);
                    else run.Log.Info(line);

                    if (!DependencyFixService.IsRunning) Next(isError, text);
                }
            };

            run.Status = Tr.T("Checking the dependencies of {0}...", modId);
            bool started = DependencyFixService.Start(modId, run.ProfileId, surface);
            if (!started) Next(true, null);
        }

        /// <summary>A question the dependency fixer asks (an older game version's release): over the progress window, and back to it.</summary>
        private static void ConfirmOverProgress(RestoreRun run, string title, string body, string confirmLabel, Action<bool> answer)
        {
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    run.Manager.LoadScreen(new GuiScreenBetterModsConfirm(title, body, confirmLabel, confirmed =>
                    {
                        try
                        {
                            run.Manager.LoadScreen(run.Progress);
                        }
                        catch (Exception e)
                        {
                            run.Log.Error(Line(() => Tr.T("could not return to the progress window.")), e);
                        }

                        answer?.Invoke(confirmed);
                    }, run.Manager, run.Progress, PopupKinds.InstallOtherGameVersion));
                }
                catch (Exception e)
                {
                    run.Log.Error(Line(() => Tr.T("could not ask a dependency question; declining it.")), e);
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

        private static void Finish(RestoreRun run)
        {
            if (run != running) return;
            running = null;

            if (run.Failed.Count > 0 || run.DependencyProblems.Count > 0)
            {
                Fail(run);
                return;
            }

            List<string> restored = run.Installed.Select(WorldRestoreRules.Display).ToList();
            string restartNotice = RestartNotice(run.Installed);
            string restoredKeys = string.Join(", ", WorldRestoreRules.Keys(run.Installed));
            if (restartNotice != null)
            {
                run.Log.Warning(Line(() => Tr.T("restored {0}.", restoredKeys) + " " + RestartNotice(run.Installed))); // tr: {0} lists mods
                ShowRestartNeeded(run, restored, restartNotice);
                return;
            }

            run.Log.Info(Line(() => Tr.T("restored {0}; starting the world.", restoredKeys))); // tr: {0} lists mods
            BetterModsToast.ShowInfo(WorldRestoreRules.SuccessToastText(run.Installed.Count), ModUpdateRules.DisplayLine(run.WorldName, 60));

            // Next frame: the installer's own end of run (its status, the restart check) is over by then.
            Post(run, () => run.Resume(null));
        }

        /// <summary>
        /// Something is missing: the error toast (its click opens this run's log), and a prompt offering
        /// Play anyway (without what is missing) or Cancel. The world has not been started.
        /// </summary>
        private static void Fail(RestoreRun run)
        {
            if (run == running) running = null;

            ScreenManager manager = run.Manager;
            int total = run.Mods.Count;

            // Nothing went wrong when the player only declined licenses: the same question, without the alarm.
            bool onlyDeclined = run.Declined > 0 && run.Failed.Count == run.Declined && run.DependencyProblems.Count == 0;
            TrMessage toast = Tr.Both(() => WorldRestoreRules.FailureToastText(run.Failed.Count > 0 ? run.Failed.Count : run.DependencyProblems.Count,
                run.Failed.Count > 0 ? total : 0));

            run.Log.Info(Line(() => Tr.T("told the player - {0}; the world was not started.", toast)));

            try
            {
                if (!onlyDeclined) BetterModsToast.ShowError(toast.Local, WorldRestoreRules.ToastDetail, () =>
                {
                    GuiScreen current = CurrentScreenRef?.Invoke(manager);
                    GuiScreenBetterModsLog.Open(manager, current, run.Log);
                });
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Restore: could not show the error notice: {0}", e.Message);
            }

            try
            {
                List<string> restored = run.Installed.Select(WorldRestoreRules.Display).ToList();
                List<string> playWithout = new List<string>(run.FailedKeys);

                manager.LoadScreen(new GuiScreenBetterModsConfirm(
                    WorldRestoreRules.FailureTitle,
                    WorldRestoreRules.FailureBody(run.Failed, restored, run.ProfileName, run.DependencyProblems),
                    Tr.T("Play anyway"),
                    null,
                    choice =>
                    {
                        if (choice == BetterModsConfirmChoice.Confirm)
                        {
                            run.Log.Info(Line(() => (playWithout.Count > 0
                                ? Tr.T("the player chose to play without {0}.", string.Join(", ", playWithout)) // tr: {0} lists mods
                                : Tr.T("the player chose to play without the unfixed dependencies."))));
                            run.Resume(playWithout);
                        }
                        else
                        {
                            BackToWorldList(manager);
                        }
                    },
                    manager,
                    run.Parent));
            }
            catch (Exception e)
            {
                run.Log.Error(Line(() => Tr.T("could not show what went wrong; returning to the world list.")), e);
                BackToWorldList(manager);
            }
        }

        /// <summary>
        /// Everything was restored, but at least one version cannot load until the game is restarted (another
        /// version of that code mod is resident). Says so with the existing restart sentence; Back or Play anyway.
        /// </summary>
        private static void ShowRestartNeeded(RestoreRun run, List<string> restored, string restartNotice)
        {
            ScreenManager manager = run.Manager;

            try
            {
                manager.LoadScreen(new GuiScreenBetterModsConfirm(
                    WorldRestoreRules.RestartTitle,
                    WorldRestoreRules.RestartBody(restored, restartNotice),
                    Tr.T("Play anyway"),
                    null,
                    choice =>
                    {
                        if (choice == BetterModsConfirmChoice.Confirm) run.Resume(null);
                        else BackToWorldList(manager);
                    },
                    manager,
                    run.Parent,
                    cancelLabel: Tr.T("Back")));
            }
            catch (Exception e)
            {
                run.Log.Error(Line(() => Tr.T("could not show the restart notice; returning to the world list.")), e);
                BackToWorldList(manager);
            }
        }

        private static void AddFailure(RestoreRun run, RestoreMod mod, TrMessage error)
        {
            if (string.IsNullOrWhiteSpace(error?.English)) error = Tr.Both(() => Tr.T("unexpected error"));
            TrMessage reason = Tr.Both(() => ModUpdateRules.DisplayLine(error.Current, 200));
            run.Failed.Add(new KeyValuePair<string, string>(mod.ModId + " " + mod.Version, reason.Local));
            run.FailedKeys.Add(mod.Key);
            run.Log.Error(Line(() => Tr.T("could not install {0}: {1}", mod.Key, reason)));
        }

        private static void FailAll(RestoreRun run, TrMessage reason)
        {
            foreach (RestoreMod mod in run.Mods) AddFailure(run, mod, reason);
        }

        private static void Abort(RestoreRun run, Exception e)
        {
            run.Log.Error(Line(() => Tr.T("unexpected error.")), e);

            foreach (RestoreMod mod in run.Mods)
            {
                if (!run.Installed.Contains(mod) && !run.FailedKeys.Contains(mod.Key)) AddFailure(run, mod, Tr.Both(() => Tr.T("unexpected error, see the log")));
            }

            if (run.Failed.Count == 0) run.DependencyProblems.Add(Tr.T("unexpected error, see the log"));
            Fail(run);
        }

        private static void BackToWorldList(ScreenManager screenManager)
        {
            try
            {
                // A cached screen: LoadScreen never disposed it, this just re-runs its OnScreenLoaded.
                screenManager?.LoadAndCacheScreen(typeof(GuiScreenSingleplayer));
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Restore: could not return to the world list.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>Main thread, next frame, wrapped. A failure ends the run on the failure prompt.</summary>
        private static void Post(RestoreRun run, Action action)
        {
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    if (run == running) Abort(run, e);
                    else
                    {
                        BetterModsModSystem.Logger?.Error("[BetterMods] Restore: a task failed on the main thread.");
                        BetterModsModSystem.Logger?.Error(e);
                        BackToWorldList(run.Manager);
                    }
                }
            });
        }
    }
}
