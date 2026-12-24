using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterMods.Localization;
using BetterMods.Profiles;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods.Updates
{
    /// <summary>
    /// The session's mod install queue: 1-click installs from the mod DB website
    /// (<c>vintagestorymodinstall://</c>, caught by the <c>ScreenManager.InstallMod</c> prefix) and the
    /// in-game browser's "queue for the main menu" installs. One entry per mod id - a later request for
    /// the same id replaces the earlier one and moves to the end (<see cref="ModInstallQueueRules.Upsert"/>).
    /// <para>
    /// <b>Install selected</b> (main menu only): the entries the player unticked leave the queue, then one
    /// batched <c>install-information</c> lookup (chunks of 50) settles the exact release for every
    /// remaining entry, an entry already installed at that version is
    /// skipped, the rest go through <see cref="ModUpdateService.StartDependencyInstall"/> - the
    /// hardened installer, whose profile transaction switches the VIEWED profile to each new file and
    /// pins every other profile - and then <see cref="DependencyFixService"/> runs for each installed mod
    /// in turn, which downloads what they need. Installed and skipped entries leave the queue (the panel
    /// still shows them, from <see cref="Finished"/>, until the next run or Clear); failed ones stay with
    /// their reason and are retried by the next run. Whether a restart is needed is
    /// left entirely to the installer and <see cref="LoadedModVersions"/>.
    /// </para>
    /// <para>Session-only, not persisted. Main thread only. Never throws.</para>
    /// </summary>
    public static class ModInstallQueue
    {
        public const string SourceLink = ModInstallQueueRules.SourceLink;
        public const string SourceBrowser = ModInstallQueueRules.SourceBrowser;

        private sealed class QueueRun
        {
            public string ProfileId;
            public DependencyFixSurface Surface;
            public List<QueueEntry> Entries;
            public readonly Dictionary<QueueEntry, TrMessage> Errors = new Dictionary<QueueEntry, TrMessage>();
            public readonly List<string> Installed = new List<string>();
            public readonly List<string> Skipped = new List<string>();
            public readonly List<string> Declined = new List<string>();
            public readonly Queue<string> ToFix = new Queue<string>();
            public int DependencyProblems;
        }

        private sealed class Lookup
        {
            public readonly Dictionary<string, ModDbEntry> Answers = new Dictionary<string, ModDbEntry>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, TrMessage> Errors = new Dictionary<string, TrMessage>(StringComparer.OrdinalIgnoreCase);
        }

        private static List<QueueEntry> entries = new List<QueueEntry>();
        private static List<QueueEntry> finished = new List<QueueEntry>();
        private static QueueRun running;

        /// <summary>Changes whenever anything the panel shows changes, so an open view can poll it.</summary>
        public static int Stamp { get; private set; }

        public static int Count => entries.Count;

        /// <summary>The queued entries, oldest first. Do not keep: the list is replaced on every change.</summary>
        public static IReadOnlyList<QueueEntry> Items => entries;

        /// <summary>
        /// What the last run took out of the queue - <see cref="QueueEntryState.Installed"/> and
        /// <see cref="QueueEntryState.Skipped"/> or <see cref="QueueEntryState.Declined"/> entries, in the order they finished - for the panel to
        /// show. Emptied when the next run starts and by <see cref="Clear"/>. Do not keep.
        /// </summary>
        public static IReadOnlyList<QueueEntry> Finished => finished;

        /// <summary>How many queued entries are ticked.</summary>
        public static int SelectedCount => ModInstallQueueRules.SelectedCount(entries);

        /// <summary>An install run is resolving, installing or fixing dependencies.</summary>
        public static bool IsRunning => running != null;

        /// <summary>The last line an install run reported (progress or outcome), or null.</summary>
        public static string StatusLine { get; private set; }

        public static bool StatusIsError { get; private set; }

        /// <summary>Counts the finished "Install selected" runs, so an open panel can tell that one ended.</summary>
        public static int RunsFinished { get; private set; }

        /// <summary>The last finished run left nothing on the panel: it goes back to the mods screen (<see cref="ModInstallQueueRules.ClosePanelAfterRun"/>).</summary>
        public static bool LastRunClosesPanel { get; private set; }

        // ---------------------------------------------------------------- queueing

        /// <summary>
        /// Queues a 1-click request (<c>modid</c> / <c>modid@version</c>, with or without the URI
        /// scheme). False when it is not a request BetterMods understands - the caller leaves that to the
        /// game. Never throws.
        /// </summary>
        public static bool AddRequest(string raw, out QueueEntry added)
        {
            added = null;

            try
            {
                if (!ModInstallQueueRules.TryParseRequest(raw, out string modId, out string version)) return false;
                return Add(modId, version, null, null, SourceLink, out added);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not queue an install request: {0}", e.Message);
                added = null;
                return false;
            }
        }

        /// <summary>
        /// Queues an install, replacing any entry for the same mod id. <paramref name="version"/> null
        /// means "the newest release for this game version"; <paramref name="logoUrl"/> is the mod DB logo
        /// when the requester knows it. The new entry is ticked. False for an id or version the mod DB
        /// cannot be asked about. Never throws.
        /// </summary>
        public static bool Add(string modId, string version, string name, bool? compatible, string source, out QueueEntry added, string logoUrl = null)
        {
            added = null;

            try
            {
                string id = modId?.Trim();
                string ver = string.IsNullOrWhiteSpace(version) ? null : version.Trim();
                if (!ModInstallQueueRules.IsQueueable(id, ver)) return false;

                added = new QueueEntry
                {
                    ModId = id,
                    Version = ver,
                    Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
                    Compatible = compatible,
                    Source = source,
                    LogoUrl = string.IsNullOrWhiteSpace(logoUrl) ? null : logoUrl.Trim()
                };

                entries = ModInstallQueueRules.Upsert(entries, added);
                finished = ModInstallQueueRules.Remove(finished, id);
                Stamp++;

                BetterModsModSystem.Logger?.Notification("[BetterMods] Queued {0}{1} for install ({2}); {3} in the queue.",
                    id, ver != null ? "@" + ver : "", source ?? "unknown source", entries.Count);
                return true;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not queue an install: {0}", e.Message);
                added = null;
                return false;
            }
        }

        /// <summary>Removes <paramref name="modId"/>'s entry. Refused (false) while an install run is going. Never throws.</summary>
        public static bool Remove(string modId)
        {
            try
            {
                if (running != null || string.IsNullOrEmpty(modId)) return false;

                int before = entries.Count;
                entries = ModInstallQueueRules.Remove(entries, modId);
                if (entries.Count == before) return false;

                Stamp++;
                return true;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not remove a queued install: {0}", e.Message);
                return false;
            }
        }

        /// <summary>Empties the queue (and the finished list). Refused (false) while an install run is going. Never throws.</summary>
        public static bool Clear()
        {
            if (running != null) return false;
            if (entries.Count == 0 && finished.Count == 0 && StatusLine == null) return true;

            entries = new List<QueueEntry>();
            finished = new List<QueueEntry>();
            StatusLine = null;
            StatusIsError = false;
            Stamp++;
            return true;
        }

        /// <summary>Records a display name learned later (the panel asks the DB). Main thread.</summary>
        public static void LearnName(QueueEntry entry, string name)
        {
            if (entry == null || string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(entry.Name)) return;
            entry.Name = name.Trim();
            Stamp++;
        }

        /// <summary>Records a logo url learned later (the panel asks the DB). Never overwrites one already known. Main thread.</summary>
        public static void LearnLogo(QueueEntry entry, string logoUrl)
        {
            if (entry == null || string.IsNullOrWhiteSpace(logoUrl) || !string.IsNullOrWhiteSpace(entry.LogoUrl)) return;
            entry.LogoUrl = logoUrl.Trim();
            Stamp++;
        }

        /// <summary>
        /// Ticks or unticks a queued entry (the panel's checkbox). Refused (false) while an install run is
        /// going, and for an entry that is no longer queued. Main thread. Never throws.
        /// </summary>
        public static bool SetSelected(QueueEntry entry, bool selected)
        {
            if (running != null || entry == null || !entries.Contains(entry)) return false;
            if (entry.Selected == selected) return true;

            entry.Selected = selected;
            Stamp++;
            return true;
        }

        // ---------------------------------------------------------------- install selected

        /// <summary>
        /// Installs every ticked entry into <paramref name="profileId"/> and drops the unticked ones from
        /// the queue (see the class summary).
        /// <paramref name="surface"/> is what the mods screen lends the dependency fixer (groups,
        /// <c>ClientSettings</c> mirroring, confirmations, the status line). False when nothing was
        /// started - the reason has been reported. Main thread only. Never throws.
        /// </summary>
        public static bool InstallSelected(string profileId, DependencyFixSurface surface)
        {
            if (surface?.Groups == null || surface.Report == null) return false;

            try
            {
                TrMessage refusal = Refusal();

                if (refusal != null)
                {
                    SetStatus(refusal.Local, true);
                    SafeReport(surface, refusal, true);
                    return false;
                }

                // Unticked entries are the player taking them back: they leave the queue as the run starts.
                List<QueueEntry> selected = ModInstallQueueRules.SelectedOnly(entries);
                int dropped = entries.Count - selected.Count;
                entries = selected;
                finished = new List<QueueEntry>();

                List<QueueEntry> targets = new List<QueueEntry>(entries);
                foreach (QueueEntry entry in targets)
                {
                    entry.State = QueueEntryState.Resolving;
                    entry.Error = null;
                    entry.ResolvedVersion = null;
                }

                QueueRun run = new QueueRun { ProfileId = profileId, Surface = surface, Entries = targets };
                running = run;
                Stamp++;

                // Read on the main thread: ClientSettings is not ours to touch from the pool.
                string modDbUrl = ClientSettings.ModDbUrl;
                string gameVersion = ModUpdateService.GameVersionChecked;
                List<string> specs = ModInstallQueueRules.ResolveSpecs(targets);

                BetterModsModSystem.Logger?.Notification("[BetterMods] Installing the queue into profile {0}: {1}.{2}",
                    profileId, string.Join(", ", specs), dropped > 0 ? " " + dropped + " unticked " + (dropped == 1 ? "entry" : "entries") + " left the queue." : "");
                Report(run, Tr.Both(() => Tr.N(targets.Count, // tr: {0} counts mods
                    "Installing queued mods: looking up {0} on the mod DB...",
                    "Installing queued mods: looking up {0} on the mod DB...")), false);

                Task.Run(() => LookUpAsync(specs, modDbUrl, gameVersion))
                    .ContinueWith(task => Post(run, () => OnLookedUp(run, task, gameVersion)), TaskScheduler.Default);

                return true;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not start installing the queue.");
                BetterModsModSystem.Logger?.Error(e);
                if (running != null) Abort(running, e);
                return false;
            }
        }

        /// <summary>Why "Install selected" cannot run now, or null.</summary>
        private static TrMessage Refusal()
        {
            TrMessage why = Tr.Both(() => running != null ? Tr.T("The queue is already being installed")
                : BetterModsModSystem.ClientApi != null ? Tr.T("Queued mods install from the main menu")
                : ModUpdateService.IsInstalling || DependencyFixService.IsRunning ? Tr.T("Not installing the queue while mods are being installed - try again when it finishes")
                : ProfileStore.PersistenceSuspended ? Tr.T("Not installing the queue - profile config unreadable")
                : entries.Count == 0 ? Tr.T("The install queue is empty")
                : ModInstallQueueRules.SelectedCount(entries) == 0 ? Tr.T("Nothing is ticked - tick the mods to install")
                : null);
            return why.English == null ? null : why;
        }

        private static async Task<Lookup> LookUpAsync(List<string> specs, string modDbUrl, string gameVersion)
        {
            Lookup lookup = new Lookup();

            foreach (List<string> chunk in ModUpdateRules.Chunk(specs, ModUpdateRules.SpecsPerRequest))
            {
                try
                {
                    Dictionary<string, ModDbEntry> answers = await ModDbClient.QueryAsync(modDbUrl, chunk, gameVersion, CancellationToken.None).ConfigureAwait(false);
                    foreach (KeyValuePair<string, ModDbEntry> answer in answers) lookup.Answers[answer.Key] = answer.Value;
                }
                catch (Exception e)
                {
                    TrMessage reason = e is ModDbException known ? known.Text : Tr.Both(() => Tr.T("the mod DB lookup failed ({0})", ModUpdateRules.DisplayLine(e.Message, 80)));
                    foreach (string spec in chunk) lookup.Errors[ModInstallQueueRules.SpecModId(spec)] = reason;
                }
            }

            return lookup;
        }

        private static void OnLookedUp(QueueRun run, Task<Lookup> task, string gameVersion)
        {
            if (run != running) return;

            Lookup lookup = task.IsCompletedSuccessfully ? task.Result : null;
            if (lookup == null)
            {
                foreach (QueueEntry entry in run.Entries) Fail(run, entry, Tr.Both(() => Tr.T("the mod DB lookup failed (see the log)")));
                if (task.Exception != null) BetterModsModSystem.Logger?.Error(task.Exception.GetBaseException());
                Finish(run);
                return;
            }

            Dictionary<string, ModVersionGroup> groups = new Dictionary<string, ModVersionGroup>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (ModVersionGroup group in run.Surface.Groups(run.ProfileId) ?? new List<ModVersionGroup>())
                {
                    if (!string.IsNullOrEmpty(group?.ModId) && !groups.ContainsKey(group.ModId)) groups[group.ModId] = group;
                }
            }
            catch (Exception e)
            {
                // Without the installed list nothing can be skipped or pinned correctly: stop here.
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not read the installed mods for the install queue.");
                BetterModsModSystem.Logger?.Error(e);
                foreach (QueueEntry entry in run.Entries) Fail(run, entry, Tr.Both(() => Tr.T("the installed mods could not be read")));
                Finish(run);
                return;
            }

            List<DependencyRelease> releases = new List<DependencyRelease>();
            foreach (QueueEntry entry in run.Entries)
            {
                // Replaced by a newer request while the lookup ran: the new entry waits for the next run.
                if (!entries.Contains(entry)) continue;

                if (lookup.Errors.TryGetValue(entry.ModId, out TrMessage lookupError))
                {
                    Fail(run, entry, lookupError);
                    continue;
                }

                lookup.Answers.TryGetValue(entry.ModId, out ModDbEntry answer);
                string version = ModInstallQueueRules.ResolveVersion(entry.Version, answer, gameVersion, out _);
                if (version == null)
                {
                    Fail(run, entry, Tr.Both(() =>
                    {
                        ModInstallQueueRules.ResolveVersion(entry.Version, answer, gameVersion, out string error);
                        return error;
                    }));
                    continue;
                }

                entry.ResolvedVersion = version;
                groups.TryGetValue(entry.ModId, out ModVersionGroup installed);

                if (ModInstallQueueRules.IsInstalled(installed?.Keys, entry.ModId, version))
                {
                    run.Skipped.Add(entry.ModId + " " + version);
                    entries = entries.Where(e => !ReferenceEquals(e, entry)).ToList();
                    entry.State = QueueEntryState.Skipped;
                    finished.Add(entry);
                    continue;
                }

                entry.State = QueueEntryState.Installing;
                releases.Add(new DependencyRelease
                {
                    ModId = entry.ModId,
                    Version = version,
                    ExistingKeys = installed?.Keys != null ? new List<string>(installed.Keys) : new List<string>()
                });
            }

            Stamp++;

            if (releases.Count == 0)
            {
                Finish(run);
                return;
            }

            Report(run, Tr.Both(() => Tr.T("Installing queued mods: {0}...", string.Join(", ", releases.Select(r => r.ModId + " " + r.Version)))), false);

            bool started = ModUpdateService.StartDependencyInstall(releases, run.ProfileId,
                results => Post(run, () => OnInstalled(run, results)), Tr.T("Installing queued mods"));

            if (!started)
            {
                foreach (QueueEntry entry in run.Entries.Where(e => e.State == QueueEntryState.Installing))
                {
                    Fail(run, entry, Tr.Both(() => Tr.T("the download could not start (another install is running, or the profile config is unreadable) - try again")));
                }

                Finish(run);
            }
        }

        private static void OnInstalled(QueueRun run, List<DependencyInstallResult> results)
        {
            if (run != running) return;

            foreach (DependencyInstallResult result in results ?? new List<DependencyInstallResult>())
            {
                QueueEntry entry = run.Entries.FirstOrDefault(e => e.State == QueueEntryState.Installing
                                                                   && string.Equals(e.ModId, result?.ModId, StringComparison.OrdinalIgnoreCase));
                if (entry == null) continue;

                if (result.Declined)
                {
                    entries = entries.Where(e => !ReferenceEquals(e, entry)).ToList();
                    entry.State = QueueEntryState.Declined;
                    finished.Add(entry);
                    run.Declined.Add(entry.ModId + " " + result.Version);
                    continue;
                }

                if (result.InstalledKey == null)
                {
                    Fail(run, entry, Tr.Both(() => Tr.T("the download of {0} failed: {1}", result.Version, result.Error?.Current ?? Tr.T("unexpected error"))));
                    continue;
                }

                entries = entries.Where(e => !ReferenceEquals(e, entry)).ToList();
                entry.State = QueueEntryState.Installed;
                if (!string.IsNullOrEmpty(result.Version)) entry.ResolvedVersion = result.Version;
                finished.Add(entry);
                run.Installed.Add(entry.ModId + " " + result.Version);

                // Installed but deliberately not selected (BetterMods keeping the player's own choice):
                // there is nothing newly switched on whose dependencies need fixing. The installer says so itself.
                if (!result.KeptChoice) run.ToFix.Enqueue(entry.ModId);
            }

            // Anything the installer did not report on.
            foreach (QueueEntry entry in run.Entries.Where(e => e.State == QueueEntryState.Installing && entries.Contains(e)).ToList())
            {
                Fail(run, entry, Tr.Both(() => Tr.T("the installer did not report on it")));
            }

            Stamp++;
            NextFix(run);
        }

        /// <summary>
        /// Fixes the dependencies of the next installed mod, one at a time (the fixer runs one at a
        /// time). The fixer reports its outcome once it has stopped running, which is the cue for the
        /// next one; a fix that cannot start counts as a problem and moves on.
        /// </summary>
        private static void NextFix(QueueRun run)
        {
            if (run != running) return;

            if (run.ToFix.Count == 0)
            {
                Finish(run);
                return;
            }

            string modId = run.ToFix.Dequeue();
            bool done = false;

            void Next(bool problem)
            {
                if (done) return;
                done = true;
                if (problem) run.DependencyProblems++;
                Post(run, () => NextFix(run));
            }

            DependencyFixSurface fixSurface = new DependencyFixSurface
            {
                Groups = run.Surface.Groups,
                AfterProfileEdit = run.Surface.AfterProfileEdit,
                CanDownload = true,
                Confirm = run.Surface.Confirm,
                Report = (text, isError) =>
                {
                    Report(run, text, isError);
                    if (!DependencyFixService.IsRunning) Next(isError);
                }
            };

            bool started = DependencyFixService.Start(modId, run.ProfileId, fixSurface);
            if (!started) Next(true);
        }

        private static void Finish(QueueRun run)
        {
            if (run != running) return;
            running = null;

            int failed = run.Entries.Count(e => e.State == QueueEntryState.Failed && entries.Contains(e));
            bool isError = false;
            TrMessage summary = Tr.Both(() => ModInstallQueueRules.RunSummary(run.Installed, run.Skipped, failed, run.DependencyProblems, out isError, run.Declined));

            BetterModsModSystem.Logger?.Notification("[BetterMods] Install queue: {0}", summary.English);
            foreach (QueueEntry entry in run.Entries.Where(e => e.State == QueueEntryState.Failed))
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods]   not installed - {0}: {1}", entry.ModId, ErrorLine(run.Errors[entry].English));
            }

            // Before the report: the panel reads these on its next frame. The summary also goes to the mods
            // screen's status line through the report, which is where it stays once the panel has closed.
            LastRunClosesPanel = ModInstallQueueRules.ClosePanelAfterRun(failed, entries.Count);
            RunsFinished++;

            Report(run, summary, isError);
            Stamp++;

            // The restart popup waits for this run (RestartGate.IsBusy).
            RestartGate.CheckSoon();
        }

        private static void Abort(QueueRun run, Exception e)
        {
            BetterModsModSystem.Logger?.Error("[BetterMods] Installing the queue failed.");
            BetterModsModSystem.Logger?.Error(e);

            foreach (QueueEntry entry in run.Entries.Where(x => x.State == QueueEntryState.Resolving || x.State == QueueEntryState.Installing))
            {
                Fail(run, entry, Tr.Both(() => Tr.T("unexpected error, see the log")));
            }

            Finish(run);
        }

        private static void Fail(QueueRun run, QueueEntry entry, TrMessage error)
        {
            if (string.IsNullOrWhiteSpace(error?.English)) error = Tr.Both(() => Tr.T("unexpected error"));

            run.Errors[entry] = error;
            entry.State = QueueEntryState.Failed;
            entry.Error = ErrorLine(error.Local);
        }

        private static string ErrorLine(string error) => ModUpdateRules.DisplayLine(error, 200);

        private static void SetStatus(string text, bool isError)
        {
            StatusLine = string.IsNullOrWhiteSpace(text) ? null : ModUpdateRules.DisplayLine(text, 300);
            StatusIsError = isError;
            Stamp++;
        }

        private static void Report(QueueRun run, TrMessage text, bool isError)
        {
            SetStatus(text.Local, isError);
            SafeReport(run.Surface, text, isError);
        }

        private static void SafeReport(DependencyFixSurface surface, TrMessage text, bool isError)
        {
            try
            {
                surface?.Report?.Invoke(text, isError);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not report on the install queue: {0}", e.Message);
            }
        }

        /// <summary>Main thread, next frame, wrapped - the queue invokes actions bare. A failure ends the run.</summary>
        private static void Post(QueueRun run, Action action)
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
                        BetterModsModSystem.Logger?.Error("[BetterMods] An install queue task failed on the main thread.");
                        BetterModsModSystem.Logger?.Error(e);
                    }
                }
            });
        }
    }
}
