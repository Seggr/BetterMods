using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Startup;
using BetterMods.Updates;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace BetterMods.Gui
{
    /// <summary>
    /// "Purge unused versions" - the last entry of a compact mod row's "..." menu on the main-menu mods
    /// screen. Gathers what uses which version of the mod (every profile, the other game versions'
    /// profiles, the live settings, the version this process has loaded, the version the card shows -
    /// not savegames: a world is offered its missing mods back when it starts), lets
    /// <see cref="VersionPurgeRules"/> decide what may go, asks, then hands the copies to
    /// <see cref="ModFilePurger"/> and rescans.
    /// </summary>
    public static partial class ModsScreenProfileUi
    {
        /// <summary>
        /// Why <paramref name="group"/> gets no "Purge unused versions" entry, or null when it does
        /// (<see cref="VersionPurgeRules.Exclusion"/>). Cheap - it runs for every row. <paramref name="failed"/>
        /// tells that it could not be decided from an ordinary exclusion. Never throws.
        /// </summary>
        internal static TrMessage PurgeExclusion(ModVersionGroup group, out bool failed)
        {
            failed = false;
            try
            {
                if (group == null || group.Versions.Count == 0) return Tr.Both(() => Tr.T("no group")); // tr: why a mod's versions cannot be purged: no such mod in the list

                bool core = group.Versions.Concat(group.Duplicates).Any(m => m?.Info?.CoreMod == true);
                bool early = EarlyLoader.WasEarlyLoaded(group.ModId);

                TrMessage exclusion = Tr.Both(() => VersionPurgeRules.Exclusion(group.ModId, core, early));
                return exclusion.English == null ? null : exclusion;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not decide whether a mod's versions can be purged: {0}", e.Message);
                failed = true;
                return Tr.Both(() => Tr.T("error")); // tr: why a mod's versions cannot be purged
            }
        }

        /// <summary>
        /// The menu entry. Runs from the row's left-click delegate, inside the composer's walk: the
        /// question is pushed on the next frame (<see cref="ShowConfirm"/>), the deletes run in the
        /// background, and the rescan is deferred. Never throws.
        /// <para>
        /// Success shows no window: the header's status line says what was purged and the list reloads.
        /// "Nothing to purge", "excluded" and "busy" are not errors, but the status line can be dropped by
        /// the native header (<c>MinStatusWidth</c>), so they also get a brief, click-through info toast
        /// (<see cref="PurgeNote"/>). A problem - a copy that could not be removed, a purger that would not
        /// start, an exception, settings that could not be read - gets an error toast that opens this run's
        /// log (<see cref="PurgeProblem"/>). Every step logs one <c>[BetterMods] Purge:</c> line, to the game
        /// log and to the run's <see cref="OperationLog"/>.
        /// </para>
        /// </summary>
        private static void PurgeUnusedVersions(GuiScreenMods screen, ModVersionGroup cardGroup)
        {
            if (cardGroup == null)
            {
                OperationLog unknown = new OperationLog(Tr.Both(() => VersionPurgeRules.MessageTitle));
                unknown.Error(Tr.Both(() => "[BetterMods] " + Tr.T("Purge: the row has no mod group; nothing to do.")));
                PurgeProblem(screen, unknown, Tr.Both(() => Tr.T("Could not tell which mod this row is. Nothing was purged")),
                    VersionPurgeRules.FailedToastText(null));
                return;
            }

            string modId = cardGroup.ModId;
            string name = PurgeDisplayName(cardGroup);
            OperationLog log = new OperationLog(Tr.Both(() => Tr.T("Purge unused versions of {0}", name))); // tr: title of the window with the log of it; {0} is a mod's name

            try
            {
                // tr: {0} is "2 versions", {1} is "3 duplicates"
                log.Info(PurgeLine(modId, () => Tr.T("{0}, {1} in the mod list.",
                    Tr.N(cardGroup.Versions.Count, "{0} version", "{0} versions"),
                    Tr.N(cardGroup.Duplicates.Count, "{0} duplicate", "{0} duplicates"))));

                if (PurgeBusy())
                {
                    log.Info(PurgeLine(modId, () => Tr.T("not now, {0}.", BusyReason()))); // tr: {0} is what is running instead
                    PurgeNote(log, Tr.Both(() => VersionPurgeRules.BusyText), null);
                    return;
                }

                if (!PurgePlanFor(modId, cardGroup, log, out PurgePlan plan, out int ignored, out TrMessage keptReasons, out TrMessage problem, out bool problemIsError))
                {
                    if (problemIsError)
                    {
                        log.Error(PurgeLine(modId, () => Tr.T("refused: {0}.", problem)));
                        PurgeProblem(screen, log, problem, VersionPurgeRules.FailedToastText(name));
                    }
                    else
                    {
                        log.Info(PurgeLine(modId, () => Tr.T("refused: {0}.", problem)));
                        PurgeNote(log, problem, null);
                    }

                    return;
                }

                log.Info(Tr.Both(() => "[BetterMods] " +
                    // tr: a line of a log; {1} is a mod's id, {2} and {3} count the copies of it
                    Tr.N(ignored, "Purge: '{1}' plan - {2} to remove, {3} kept (Mods-folder copies only; {0} other copy ignored).",
                        "Purge: '{1}' plan - {2} to remove, {3} kept (Mods-folder copies only; {0} other copies ignored).", modId, plan.Purge.Count, plan.Kept.Count) +
                    (string.IsNullOrEmpty(keptReasons.English) ? "" : " " + Tr.T("Kept: {0}.", keptReasons)))); // tr: {0} lists versions and what uses them

                if (!plan.HasWork)
                {
                    PurgeNote(log, Tr.Both(() => VersionPurgeRules.NothingToPurgeText(name)), VersionPurgeRules.NothingToPurgeReason(plan.Kept.Count, keptReasons.Local));
                    return;
                }

                bool recycle = ModFilePurger.UsesRecycleBin;

                // Switched off everywhere: nothing is used and every copy goes - say plainly that this uninstalls it.
                bool uninstall = plan.RemovesEveryCopy;
                string title = uninstall ? VersionPurgeRules.UninstallTitle(name) : VersionPurgeRules.ConfirmTitle(name);
                string body = PurgeVtml(uninstall
                    ? VersionPurgeRules.UninstallBody(name, plan, recycle, ignored)
                    : VersionPurgeRules.ConfirmBody(name, plan, recycle, keptReasons.Local));
                string button = uninstall
                    ? VersionPurgeRules.UninstallButton
                    : recycle
                        ? Tr.T("Purge") // tr: button, moves the unused versions of a mod to the Recycle Bin
                        : Tr.T("Delete");

                log.Info(PurgeLine(modId, () => uninstall
                    ? (recycle ? Tr.T("asking to confirm (Recycle Bin, every copy: uninstall).") : Tr.T("asking to confirm (permanent, every copy: uninstall)."))
                    : (recycle ? Tr.T("asking to confirm (Recycle Bin).") : Tr.T("asking to confirm (permanent)."))));
                screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
                ShowConfirm(screen, title, body, button, confirmed =>
                {
                    log.Info(PurgeLine(modId, () => confirmed ? Tr.T("confirmed.") : Tr.T("cancelled (or the question could not be shown).")));
                    if (!confirmed) return;

                    // Something may have started while the question was up.
                    if (PurgeBusy())
                    {
                        log.Info(PurgeLine(modId, () => Tr.T("not now, {0}.", BusyReason()))); // tr: {0} is what is running instead
                        PurgeNote(log, Tr.Both(() => VersionPurgeRules.BusyText), null);
                        return;
                    }

                    RunPurge(screen, modId, name, plan, plan.Purge, permanent: !recycle, log);
                });
            }
            catch (Exception e)
            {
                log.Error(Tr.Both(() => "[BetterMods] " + Tr.T("Purge: could not purge the unused versions of '{0}'.", modId)), e);
                PurgeProblem(screen, log, Tr.Both(() => Tr.T("Could not purge the unused versions of {0} (see the log)", name)), VersionPurgeRules.FailedToastText(name));
            }
        }

        /// <summary>A step of the purge of <paramref name="modId"/> for the log and its window; <paramref name="step"/> builds the text and may run twice.</summary>
        private static TrMessage PurgeLine(string modId, Func<string> step)
        {
            return Tr.Both(() => "[BetterMods] " + Tr.T("Purge: '{0}' - {1}", modId, step())); // tr: a line of a log; {0} is a mod's id, {1} what happened, such as "confirmed."
        }

        /// <summary>Which of <see cref="PurgeBusy"/>'s conditions holds, for the log.</summary>
        private static string BusyReason()
        {
            if (ModFilePurger.IsRunning) return Tr.T("another purge is running");
            if (ModUpdateService.IsInstalling) return Tr.T("an update install is running");
            if (DependencyFixService.IsRunning) return Tr.T("Fix dependencies is running"); // tr: Fix dependencies is a button's name
            if (ModInstallQueue.IsRunning) return Tr.T("the install queue is running");
            return Tr.T("busy");
        }

        /// <summary>
        /// Something that is not an error ("nothing to purge", "excluded", "busy"): the header's status line
        /// and a brief, click-through info toast, since the native header may not show the status line at
        /// all. No window. Never throws.
        /// </summary>
        private static void PurgeNote(OperationLog log, TrMessage line, string detail)
        {
            try
            {
                ModUpdateService.ReportSummary(line.Local, isError: false);
                BetterModsToast.ShowInfo(line.Local, detail);
                log?.Info(Tr.Both(() => "[BetterMods] " + Tr.T("Purge: told the player - {0}", line)));
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Purge: could not tell the player '{0}': {1}", line?.English, e.Message);
            }
        }

        /// <summary>
        /// A problem: <paramref name="line"/> on the header's status line (in the error colour) and an error
        /// toast reading <paramref name="toastText"/>; clicking it opens <paramref name="log"/> in
        /// <see cref="GuiScreenBetterModsLog"/> over whatever main-menu screen is up then. Never throws.
        /// </summary>
        private static void PurgeProblem(GuiScreenMods screen, OperationLog log, TrMessage line, string toastText)
        {
            try
            {
                ModUpdateService.ReportSummary(line.Local, isError: true);
                log?.Info(Tr.Both(() => "[BetterMods] " + Tr.T("Purge: told the player - {0}", line)));

                ScreenManager manager = screen?.ScreenManager;
                BetterModsToast.ShowError(toastText, VersionPurgeRules.ToastDetail, () =>
                {
                    ScreenManager target = manager ?? screen?.ScreenManager;
                    if (target == null) return;

                    GuiScreen current = PurgeCurrentScreenRef?.Invoke(target) ?? screen;
                    GuiScreenBetterModsLog.Open(target, current, log);
                });
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Purge: could not show the problem '{0}': {1}", line?.English, e.Message);
            }
        }

        /// <summary><c>ScreenManager.CurrentScreen</c> (internal): the screen the log window opens over and returns to.</summary>
        private static readonly AccessTools.FieldRef<ScreenManager, GuiScreen> PurgeCurrentScreenRef =
            GameFields.Ref<ScreenManager, GuiScreen>("CurrentScreen", "the purge log window opens over the mods screen");

        private static bool PurgeBusy()
        {
            return ModUpdateService.IsInstalling || DependencyFixService.IsRunning || ModInstallQueue.IsRunning || ModFilePurger.IsRunning;
        }

        /// <summary>
        /// What purging <paramref name="modId"/> would do, from the group the screen shows now (the
        /// card's own as a fallback). False, with the reason for the status line, when anything it
        /// needs cannot be read - never purge on a guess. <paramref name="problemIsError"/> tells a real
        /// problem (unreadable settings, unlisted copies, a failed exclusion check) from an ordinary refusal
        /// (an excluded mod).
        /// <para>
        /// BetterMods itself (<see cref="SharedModRule.IsShared"/>) also keeps the copy it is running from and
        /// the copy the next start loads, and a plan that would keep none of its copies is refused as an error
        /// (<see cref="SelfPurgeRules"/>, <see cref="SelfCopiesNow"/>).
        /// </para>
        /// </summary>
        private static bool PurgePlanFor(
            string modId, ModVersionGroup cardGroup, OperationLog log,
            out PurgePlan plan, out int ignored, out TrMessage keptReasons, out TrMessage problem, out bool problemIsError)
        {
            plan = null;
            ignored = 0;
            keptReasons = null;
            problem = null;
            problemIsError = false;

            if (!GroupsByModId.TryGetValue(modId ?? "", out ModVersionGroup group)) group = cardGroup;

            string name = PurgeDisplayName(group);
            TrMessage exclusion = PurgeExclusion(group, out bool exclusionFailed);
            if (exclusion != null)
            {
                problem = Tr.Both(() => Tr.T("Cannot purge {0}: {1}", name, exclusion)); // tr: {0} is a mod's name, {1} the reason
                problemIsError = exclusionFailed;
                return false;
            }

            if (!ProfileStore.TryGetLiveDisabledMods(out List<string> live))
            {
                problem = Tr.Both(() => Tr.T("Not purging: the game's own mod settings could not be read"));
                problemIsError = true;
                return false;
            }

            List<PurgeCopy> copies = PurgeCopies(group);
            if (copies.Count == 0)
            {
                problem = Tr.Both(() => Tr.T("Not purging: the installed copies of {0} could not be listed", name));
                problemIsError = true;
                return false;
            }

            bool self = SharedModRule.IsShared(group.ModId);

            SelfCopies selfCopies = null;
            if (self)
            {
                // Never purge BetterMods on a guess: both copies it must keep have to be known first.
                selfCopies = SelfCopiesNow(out string nextProblem);
                log?.Info(Tr.Both(() =>
                {
                    string next = !selfCopies.NextKnown ? Tr.T("(unknown: {0})", nextProblem) // tr: after "the next start loads"; {0} is the reason
                        : selfCopies.NextVersion == null ? Tr.T("nothing (switched off)") // tr: after "the next start loads"
                        : Tr.T("{0} from '{1}'", selfCopies.NextVersion, selfCopies.NextPath); // tr: a version and its folder

                    // tr: a line of a log; {0} is a mod's id, {1} a version, {2} a folder, {3} a version and its folder
                    return "[BetterMods] " + Tr.T("Purge: '{0}' is BetterMods itself - running {1} from '{2}'; the next start loads {3}.", group.ModId,
                        selfCopies.RunningVersion ?? Tr.T("(version unknown)"), selfCopies.RunningDirectory ?? Tr.T("(unknown)"), next);
                }));

                if (SelfPurgeRules.MissingSignal(selfCopies) != null)
                {
                    problem = Tr.Both(() => Tr.T("Not purging {0}: {1}", name, SelfPurgeRules.MissingSignal(selfCopies))); // tr: {0} is a mod's name, {1} the reason
                    problemIsError = true;
                    return false;
                }
            }

            ignored = copies.Count(c => !c.InModsFolder);
            plan = PurgePlanNow(group, copies, live, selfCopies, out _);

            if (self)
            {
                PurgePlan refused = plan;
                if (SelfPurgeRules.Refusal(refused) != null)
                {
                    problem = Tr.Both(() => Tr.T("Not purging {0}: {1}", name, SelfPurgeRules.Refusal(refused))); // tr: {0} is a mod's name, {1} the reason
                    problemIsError = true;
                    plan = null;
                    return false;
                }
            }

            // The reasons are texts, so they are gathered once per language.
            keptReasons = Tr.Both(() =>
            {
                PurgePlan explained = PurgePlanNow(group, copies, live, selfCopies, out Dictionary<string, List<string>> reasons);
                return VersionPurgeRules.KeptReasonsText(explained.Kept, reasons);
            });
            return true;
        }

        /// <summary>
        /// The plan itself, and in <paramref name="reasons"/> what uses each version, in the language asked for.
        /// <paramref name="selfCopies"/> only for BetterMods itself, else null. Reads and changes nothing on disk.
        /// </summary>
        private static PurgePlan PurgePlanNow(ModVersionGroup group, List<PurgeCopy> copies, List<string> live, SelfCopies selfCopies, out Dictionary<string, List<string>> reasons)
        {
            // A reference with the mod off uses nothing (no remembered pick); off in all of them, nothing
            // keeps a copy and purging uninstalls the mod (VersionPurgeRules.UsedKeys).
            List<PurgeReference> references = new List<PurgeReference>();
            foreach (ModProfile profile in ProfileStore.Profiles)
            {
                if (profile == null) continue;
                references.Add(new PurgeReference
                {
                    DisabledMods = ProfileStore.GetDisabledMods(profile.Id),
                    Label = Tr.T("profile '{0}'", profile.Name) // tr: what uses a version of a mod, in a list
                });
            }

            // Profiles of another game version sharing this data folder load from the same Mods folder.
            foreach (ModProfile profile in ProfileStore.OtherVersionProfiles)
            {
                if (profile == null) continue;
                references.Add(new PurgeReference
                {
                    DisabledMods = new List<string>(profile.DisabledMods ?? new List<string>()),
                    Label = Tr.T("profile '{0}' ({1})", profile.Name, ProfileGameVersionRules.Label(profile.GameVersion)) // tr: what uses a version of a mod, in a list; {1} is a game version
                });
            }

            references.Add(new PurgeReference
            {
                DisabledMods = live,
                Label = Tr.T("the game's mod settings") // tr: what uses a version of a mod, in a list
            });

            reasons = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            // BetterMods' running copy is SelfPurgeRules' business ("running now"), not "loaded this session".
            HashSet<string> used = VersionPurgeRules.UsedKeys(
                group.ModId,
                copies,
                references,
                selfCopies != null ? null : LoadedModVersions.ResidentVersion(group.ModId),
                group.SelectedKey,
                reasons,
                shownOn: group.Enabled);

            return selfCopies != null
                ? SelfPurgeRules.Plan(group.ModId, copies, used, selfCopies, reasons)
                : VersionPurgeRules.Plan(copies, used);
        }

        /// <summary>
        /// What tells BetterMods' own copies apart right now: the version this process runs
        /// (<see cref="LoadedModVersions.ResidentVersion"/>, else <see cref="PatchBootstrap.RunningVersion"/>), the
        /// folder its dll was loaded from (<see cref="PatchBootstrap.RunningDirectory"/>), the game's unpack cache,
        /// and the copy the next start loads (<see cref="NextSelfLoad.TryReadCopy"/>, the game's choice the
        /// startup hook replays). <paramref name="nextProblem"/> says why the next start's copy is unknown.
        /// Never throws.
        /// </summary>
        private static SelfCopies SelfCopiesNow(out string nextProblem)
        {
            nextProblem = null;
            SelfCopies self = new SelfCopies();

            try
            {
                self.RunningVersion = LoadedModVersions.ResidentVersion(SharedModRule.ModId) ?? PatchBootstrap.RunningVersion();
                self.RunningDirectory = PatchBootstrap.RunningDirectory();
                self.UnpackRoot = Path.Combine(GamePaths.Cache, "unpack");

                self.NextKnown = NextSelfLoad.TryReadCopy(out string nextVersion, out string nextPath, out nextProblem);
                self.NextVersion = self.NextKnown ? nextVersion : null;
                self.NextPath = self.NextKnown ? nextPath : null;
            }
            catch (Exception e)
            {
                self.NextKnown = false;
                nextProblem ??= e.Message;
                BetterModsModSystem.Logger?.Warning("[BetterMods] Purge: could not tell BetterMods' own copies apart: {0}", e.Message);
            }

            return self;
        }

        /// <summary>
        /// Every copy in the group, newest version first, each version's primary copy before its duplicates.
        /// Only a copy in the data folder's Mods folder that is not read-only is marked
        /// <see cref="PurgeCopy.InModsFolder"/>; <see cref="VersionPurgeRules"/> ignores the rest.
        /// </summary>
        private static List<PurgeCopy> PurgeCopies(ModVersionGroup group)
        {
            List<PurgeCopy> copies = new List<PurgeCopy>();
            string mods = GamePaths.DataPathMods;
            string install = GamePaths.Binaries;

            for (int i = 0; i < group.Versions.Count && i < group.Keys.Count; i++)
            {
                string key = group.Keys[i];
                copies.Add(ToPurgeCopy(group.Versions[i], key, primary: true, mods, install));

                foreach (ModContainer duplicate in group.Duplicates)
                {
                    if (string.Equals(InstalledModScanner.EntryKey(duplicate), key, StringComparison.OrdinalIgnoreCase))
                    {
                        copies.Add(ToPurgeCopy(duplicate, key, primary: false, mods, install));
                    }
                }
            }

            return copies;
        }

        private static PurgeCopy ToPurgeCopy(ModContainer mod, string key, bool primary, string modsFolder, string install)
        {
            string path = mod?.SourcePath;
            return new PurgeCopy
            {
                Key = key,
                Version = mod?.Info?.Version,
                Path = path,
                Primary = primary,
                Blocked = mod?.Error == ModError.Blocked,
                InModsFolder = VersionPurgeRules.IsDeletableLocation(path, modsFolder, install) && !IsReadOnlyFile(path)
            };
        }

        private static bool IsReadOnlyFile(string path)
        {
            try
            {
                return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>
        /// Removes <paramref name="copies"/>, then reports and rescans. A Recycle Bin that turns out not
        /// to work is never a silent permanent delete: those copies get a second question first.
        /// <para>
        /// Success: the status line and a reloaded list, nothing else. Any copy left behind (in use, locked,
        /// access denied, an I/O error, or never reached because the purger threw) - on the first run or on
        /// the permanent-delete fallback - is a problem: an error toast that opens <paramref name="log"/>.
        /// </para>
        /// </summary>
        private static void RunPurge(GuiScreenMods screen, string modId, string name, PurgePlan plan, IReadOnlyList<PurgeCopy> copies, bool permanent, OperationLog log)
        {
            int total = copies?.Count ?? 0;
            log.Info(PurgeLine(modId, () => permanent
                ? Tr.N(total, "removing {0} copy permanently.", "removing {0} copies permanently.")
                : Tr.N(total, "removing {0} copy to the Recycle Bin.", "removing {0} copies to the Recycle Bin.")));

            bool started = ModFilePurger.Start(copies, permanent, results =>
            {
                try
                {
                    ReportPurgeResults(screen, modId, name, plan, total, results ?? new List<PurgeResult>(), log);
                }
                catch (Exception e)
                {
                    log.Error(PurgeLine(modId, () => Tr.T("reporting the result failed.")), e);
                    PurgeProblem(screen, log, Tr.Both(() => Tr.T("Could not report the purge of {0} (see the log)", name)), VersionPurgeRules.FailedToastText(name));
                }
            }, log);

            if (started) return;

            if (PurgeBusy())
            {
                log.Info(PurgeLine(modId, () => Tr.T("the purger did not start ({0}).", BusyReason()))); // tr: {0} is the reason
                PurgeNote(log, Tr.Both(() => VersionPurgeRules.BusyText), null);
                return;
            }

            log.Error(PurgeLine(modId, () => Tr.T("the purger did not start; nothing was removed.")));
            PurgeProblem(screen, log, Tr.Both(() => Tr.T("Could not start purging {0}; nothing was removed", name)), VersionPurgeRules.FailedToastText(name));
        }

        /// <summary>What one <see cref="ModFilePurger"/> run did: status line, reload, the permanent-delete question, and a toast for any problem.</summary>
        private static void ReportPurgeResults(GuiScreenMods screen, string modId, string name, PurgePlan plan, int total, List<PurgeResult> results, OperationLog log)
        {
            HashSet<string> keptKeys = new HashSet<string>(plan.Kept.Select(c => c.Key ?? ""), StringComparer.OrdinalIgnoreCase);
            List<PurgeCopy> gone = results.Where(r => r.Outcome == PurgeOutcome.Removed || r.Outcome == PurgeOutcome.Missing).Select(r => r.Copy).ToList();
            List<PurgeCopy> noBin = results.Where(r => r.Outcome == PurgeOutcome.RecycleUnavailable).Select(r => r.Copy).ToList();
            int inUse = results.Count(r => r.Outcome == PurgeOutcome.InUse);
            int failed = results.Count(r => r.Outcome == PurgeOutcome.Failed);

            // A copy the purger never got to (it threw part-way) has no result at all.
            int unreached = Math.Max(0, total - results.Count);
            if (unreached > 0) log.Error(PurgeLine(modId, () => Tr.N(unreached, "{0} copy was never reached.", "{0} copies were never reached.")));
            failed += unreached;

            int versions = VersionPurgeRules.VersionCount(gone.Where(c => !keptKeys.Contains(c.Key ?? "")));
            int extras = gone.Count(c => keptKeys.Contains(c.Key ?? ""));
            int problems = inUse + failed;

            // tr: a line of a log; {0} is a mod's id, the others count its copies
            TrMessage resultLine = Tr.Both(() => "[BetterMods] " + Tr.T("Purge: '{0}' result - {1} removed, {2} in use, {3} failed, {4} without a Recycle Bin.",
                modId, gone.Count, inUse, failed, noBin.Count));
            if (problems > 0) log.Error(resultLine);
            else log.Info(resultLine);

            // Before the reload: the mod list still holds the removed copies, so it tells which are gone. Also
            // when nothing went: no bare id of the mod may be left behind either way.
            bool cleanupFailed = !CleanDisabledLists(screen, modId, gone, log);

            // Reloaded now; the status line below rebuilds the mods screen from it on the next frame (or the
            // question below does, when it returns to the screen).
            if (gone.Count > 0) ReloadModsAfterPurge(screen);

            TrMessage summary = Tr.Both(() => VersionPurgeRules.SummaryText(name, versions, extras, inUse, failed));

            if (problems > 0) PurgeProblem(screen, log, summary, VersionPurgeRules.ProblemToastText(problems, total));
            else if (cleanupFailed) PurgeProblem(screen, log, summary, VersionPurgeRules.CleanupFailedToastText(name));
            else ModUpdateService.ReportSummary(summary.Local, isError: false);

            if (noBin.Count == 0) return;

            log.Info(PurgeLine(modId, () => Tr.T("asking to delete permanently instead.")));
            ShowConfirm(screen, VersionPurgeRules.ConfirmTitle(name), PurgeVtml(VersionPurgeRules.PermanentFallbackBody(name, noBin)), Tr.T("Delete"), confirmed =>
            {
                log.Info(PurgeLine(modId, () => confirmed ? Tr.T("permanent delete confirmed.") : Tr.T("permanent delete cancelled.")));
                if (!confirmed) return;

                if (PurgeBusy())
                {
                    log.Info(PurgeLine(modId, () => Tr.T("not now, {0}.", BusyReason()))); // tr: {0} is what is running instead
                    PurgeNote(log, Tr.Both(() => VersionPurgeRules.BusyText), null);
                    return;
                }

                RunPurge(screen, modId, name, plan, noBin, permanent: true, log);
            });
        }

        /// <summary>
        /// Cleans every disabled list after a purge (<see cref="ProfileStore.CleanDisabledListsAfterPurge"/>):
        /// the <c>modid@version</c> entries of the versions <paramref name="gone"/> took with it leave, so they
        /// do not pile up, and every bare id of the mod becomes the keys of the copies that remain, so none is
        /// left behind. A version stays listed while ANY copy of it is left in the mod list - a duplicate, a
        /// copy outside the Mods folder that the game still loads - so this reads the list as it was before
        /// the reload, minus the removed paths. Main thread, before <see cref="ReloadModsAfterPurge"/>. False,
        /// after logging the problem, when something could not be read, changed or saved; the purge itself
        /// stands. Never throws.
        /// </summary>
        private static bool CleanDisabledLists(GuiScreenMods screen, string modId, List<PurgeCopy> gone, OperationLog log)
        {
            try
            {
                List<ModContainer> listed = InstalledModScanner.MenuMods(screen?.ScreenManager ?? ClientProgram.screenManager, out bool reliable);
                if (!reliable)
                {
                    log.Error(PurgeLine(modId, () => Tr.T("the mod list could not be read, so the disabled lists were not cleaned.")));
                    return false;
                }

                IEnumerable<string> removedPaths = (gone ?? new List<PurgeCopy>()).Select(c => c.Path);
                List<string> remaining = VersionPurgeRules.RemainingKeys(
                    listed.Select(m => new KeyValuePair<string, string>(InstalledModScanner.EntryKey(m), m?.SourcePath)),
                    removedPaths);

                // What an install of another game version sharing this data folder loads too.
                string modsFolder = GamePaths.DataPathMods;
                string install = GamePaths.Binaries;
                List<string> modsFolderRemaining = VersionPurgeRules.RemainingKeys(
                    listed.Where(m => VersionPurgeRules.IsDeletableLocation(m?.SourcePath, modsFolder, install))
                        .Select(m => new KeyValuePair<string, string>(InstalledModScanner.EntryKey(m), m?.SourcePath)),
                    removedPaths);

                HashSet<string> stale = VersionPurgeRules.StaleDisabledKeys((gone ?? new List<PurgeCopy>()).Select(c => c.Key), remaining);

                PurgeKeyCleanup cleanup = ProfileStore.CleanDisabledListsAfterPurge(modId, stale, remaining, modsFolderRemaining);
                string staleKeys = string.Join(", ", stale.OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
                log.Info(Tr.Both(() => VersionPurgeRules.StaleCleanupLogText(modId, cleanup) + " " + (stale.Count == 0
                    ? Tr.T("Stale keys: none.") // tr: entries removed from the list of switched off mods
                    : Tr.T("Stale keys: {0}.", staleKeys)))); // tr: entries removed from the list of switched off mods

                if (cleanup.Problem == null) return true;

                log.Error(PurgeLine(modId, () => Tr.T("the disabled lists were not all cleaned: {0}.", cleanup.Problem)));
                return false;
            }
            catch (Exception e)
            {
                log.Error(PurgeLine(modId, () => Tr.T("cleaning the disabled lists failed.")), e);
                return false;
            }
        }

        /// <summary>
        /// The removed copies must leave the game's mod list: reloaded on the spot (this runs as a main-thread task, outside any
        /// composer walk). The screen is rebuilt from it by the status line's change notice (<see cref="ModUpdateService.ReportSummary"/>),
        /// or when the permanent-delete question returns to it.
        /// </summary>
        private static void ReloadModsAfterPurge(GuiScreenMods screen)
        {
            try
            {
                screen?.ScreenManager?.loadMods();
            }
            catch (Exception e)
            {
                // Not a failed purge: the files are gone, only the list is stale until the next rescan.
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not reload the mod list after a purge.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>A plain-text body for the VTML question: file names may hold '&amp;' as well as angle brackets.</summary>
        private static string PurgeVtml(string text) => Vtml(text?.Replace("&", "&amp;"));

        private static string PurgeDisplayName(ModVersionGroup group)
        {
            string name = group?.Selected?.Info?.Name;
            if (string.IsNullOrWhiteSpace(name)) name = group?.ModId;
            return ModUpdateRules.DisplayLine(name, 60);
        }
    }
}
