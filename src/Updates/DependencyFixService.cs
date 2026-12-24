using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterMods.Licensing;
using BetterMods.Localization;
using BetterMods.Profiles;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;
using Vintagestory.ModDb;

namespace BetterMods.Updates
{
    /// <summary>
    /// The unmet dependencies of every row a surface is about to draw, computed once per rebuild from
    /// that rebuild's groups (the viewed profile's state). Read-only.
    /// </summary>
    public sealed class DependencyView
    {
        private readonly Dictionary<string, DepMod> mods;

        internal DependencyView(Dictionary<string, DepMod> mods)
        {
            this.mods = mods ?? new Dictionary<string, DepMod>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>The unmet direct dependencies of <paramref name="group"/>, empty when it is off or has none. Never throws.</summary>
        public List<DependencyIssue> IssuesFor(ModVersionGroup group)
        {
            if (string.IsNullOrEmpty(group?.ModId) || !mods.TryGetValue(group.ModId, out DepMod mod)) return new List<DependencyIssue>();
            return DependencyRules.Issues(mod, mods, ModUpdateService.GameVersionChecked);
        }
    }

    /// <summary>What a surface lends the dependency fixer for one run.</summary>
    public sealed class DependencyFixSurface
    {
        /// <summary>Fresh groups for a profile - re-read after every download round. Required.</summary>
        public System.Func<string, List<ModVersionGroup>> Groups;

        /// <summary>
        /// Runs after the fixer has switched a group on (or to another version) in the profile - the
        /// main menu mirrors that into <c>ClientSettings</c> when the profile is the active one,
        /// exactly as its own toggle does. Optional.
        /// </summary>
        public Action<string, ModVersionGroup> AfterProfileEdit;

        /// <summary>Downloads are allowed (main menu only).</summary>
        public bool CanDownload;

        /// <summary>
        /// Asks the player (title, VTML body, confirm label, answer). Required for anything that needs a
        /// confirmation; without it such a step is declined.
        /// </summary>
        public Action<string, string, string, Action<bool>> Confirm;

        /// <summary>The one-line outcome (and progress), with whether it is a problem. Required.</summary>
        public Action<TrMessage, bool> Report;
    }

    /// <summary>
    /// "Fix dependencies": makes one mod's declared dependencies load in the VIEWED profile, and only
    /// there.
    /// <para>
    /// <b>Algorithm.</b> Rounds of plan / act / re-read. Each round re-reads the profile's groups,
    /// asks <see cref="DependencyRules.Plan"/> what is missing (transitively, cycle-guarded, depth
    /// capped), switches on the newest satisfying installed versions with the existing selection logic
    /// (<see cref="ModGrouping.SelectVersion"/> + <see cref="ModGrouping.SetEnabled"/>), and - main
    /// menu only - downloads what is not installed with the update installer
    /// (<see cref="ModUpdateService.StartDependencyInstall"/>), whose profile transaction switches the
    /// viewed profile to each new file and pins every other profile. BetterMods is the exception:
    /// switching it on or to another version, installed or downloaded, changes it for every profile
    /// (<see cref="SharedModRule"/>). A downloaded mod's own
    /// dependencies are only known once it is on disk, so the next round picks them up. A mod is
    /// downloaded at most once per run, and at most <see cref="MaxRounds"/> download rounds run.
    /// </para>
    /// <para>
    /// <b>Which release.</b> The same tiers as updates: the newest stable release tagged for the
    /// running game version if it satisfies the requirement; otherwise the newest tagged for the newest
    /// older stable game version, which is only installed after an explicit confirmation. Never a
    /// blocked release.
    /// </para>
    /// <para>
    /// <b>Refusals.</b> Read-only profile config; a mod that is off; another install running;
    /// game-provided requirements (the <c>game</c> mod, core mods - reported, never touched); a cycle
    /// that would need a different version of the mod being fixed; nothing on the DB; nothing
    /// published that is new enough; a blocked release; a declined confirmation; a download that
    /// fails. Everything refused is listed in the outcome - nothing is half-applied silently.
    /// </para>
    /// <para>Main thread only, except the DB lookup, which posts back like the update check.</para>
    /// </summary>
    public static class DependencyFixService
    {
        /// <summary>Most download rounds one run makes before giving up on deeper chains.</summary>
        public const int MaxRounds = 4;

        private sealed class FixRun
        {
            public string RootModId;
            public string ProfileId;
            public DependencyFixSurface Surface;
            public int Rounds;

            /// <summary>The mod DB is being asked for a BetterMods release. It ends when the answer, or its timeout, is in.</summary>
            public bool LookingUpSelf;

            /// <summary>A newer choice about BetterMods was kept over this run's download of it, so the run selects none.</summary>
            public bool KeepSelfChoice;

            public readonly List<string> Enabled = new List<string>();
            public readonly List<string> Installed = new List<string>();
            public readonly Dictionary<string, TrMessage> Failed = new Dictionary<string, TrMessage>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> Attempted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<TrMessage> Notes = new List<TrMessage>();

            /// <summary>Installed dependencies whose license this run has asked about, and those the player did not accept.</summary>
            public readonly HashSet<string> LicenseAsked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> LicenseDeclined = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private sealed class Resolution
        {
            public DependencyDownload Need;
            public string Version;
            public string OlderGameVersion;
            public TrMessage Error;
        }

        private static FixRun running;

        /// <summary>The last outcome per root mod id, for its card's tooltip. Session only.</summary>
        private static readonly Dictionary<string, List<TrMessage>> LastOutcomes = new Dictionary<string, List<TrMessage>>(StringComparer.OrdinalIgnoreCase);

        public static bool IsRunning => running != null;

        /// <summary>
        /// A fix is about to install BetterMods. The install itself is
        /// <see cref="ModUpdateService.IsInstallingSelf"/>. A question in between does not count: it can
        /// stay unanswered, and nothing is installed until it is.
        /// </summary>
        public static bool IsLookingUpSelf => running != null && running.LookingUpSelf;

        /// <summary>The mod whose dependencies are being fixed right now, or null.</summary>
        public static string RunningModId => running?.RootModId;

        /// <summary>What the last fix of <paramref name="modId"/> could not do, as lines to show; empty when it all worked or never ran.</summary>
        public static IReadOnlyList<string> LastProblemsFor(string modId)
        {
            if (string.IsNullOrEmpty(modId) || !LastOutcomes.TryGetValue(modId, out List<TrMessage> lines)) return Array.Empty<string>();
            return lines.ConvertAll(line => line.Local);
        }

        // ---------------------------------------------------------------- view

        /// <summary>The dependency state of <paramref name="groups"/> (one profile's), for the cards. Never throws.</summary>
        public static DependencyView BuildView(IEnumerable<ModVersionGroup> groups)
        {
            try
            {
                return new DependencyView(Snapshot(groups));
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not work out mod dependencies: {0}", e.Message);
                return new DependencyView(null);
            }
        }

        /// <summary>The plain-value model <see cref="DependencyRules"/> works on.</summary>
        private static Dictionary<string, DepMod> Snapshot(IEnumerable<ModVersionGroup> groups)
        {
            Dictionary<string, DepMod> mods = new Dictionary<string, DepMod>(StringComparer.OrdinalIgnoreCase);
            if (groups == null) return mods;

            foreach (ModVersionGroup group in groups)
            {
                if (string.IsNullOrEmpty(group?.ModId) || mods.ContainsKey(group.ModId)) continue;

                List<DepVersion> versions = new List<DepVersion>();
                bool coreMod = false;
                for (int i = 0; i < group.Versions.Count; i++)
                {
                    ModContainer mod = group.Versions[i];
                    ModInfo info = mod?.Info;
                    coreMod |= info?.CoreMod == true;

                    versions.Add(new DepVersion(
                        i < group.Keys.Count ? group.Keys[i] : null,
                        info?.Version,
                        mod?.Error == ModError.Blocked,
                        DependenciesOf(info)));
                }

                mods[group.ModId] = new DepMod(group.ModId, coreMod, group.Enabled, group.SelectedIndex, versions);
            }

            return mods;
        }

        private static List<KeyValuePair<string, string>> DependenciesOf(ModInfo info)
        {
            List<KeyValuePair<string, string>> dependencies = new List<KeyValuePair<string, string>>();
            if (info?.Dependencies == null) return dependencies;

            foreach (ModDependency dependency in info.Dependencies)
            {
                if (dependency == null || string.IsNullOrWhiteSpace(dependency.ModID)) continue;
                dependencies.Add(new KeyValuePair<string, string>(dependency.ModID, dependency.Version ?? ""));
            }

            return dependencies;
        }

        // ---------------------------------------------------------------- run

        /// <summary>
        /// Starts fixing <paramref name="rootModId"/>'s dependencies in <paramref name="profileId"/>.
        /// The first round (everything installed) runs inline - call it from a click handler only if
        /// the surface defers its rebuild, which both do. Returns false when nothing was started (the
        /// reason has been reported). Never throws.
        /// </summary>
        public static bool Start(string rootModId, string profileId, DependencyFixSurface surface)
        {
            if (surface?.Groups == null || surface.Report == null || string.IsNullOrEmpty(rootModId)) return false;

            try
            {
                if (running != null)
                {
                    surface.Report(Tr.Both(() => Tr.T("Already fixing the dependencies of {0} - wait for it to finish", running.RootModId)), true);
                    return false;
                }

                if (ProfileStore.PersistenceSuspended)
                {
                    surface.Report(Tr.Both(() => Tr.T("Not fixing dependencies - profile config unreadable")), true);
                    return false;
                }

                if (surface.CanDownload && ModUpdateService.IsInstalling)
                {
                    surface.Report(Tr.Both(() => Tr.T("Not fixing dependencies while mods are being installed - try again when it finishes")), true);
                    return false;
                }

                running = new FixRun { RootModId = rootModId, ProfileId = profileId, Surface = surface };
                BetterModsModSystem.Logger?.Notification("[BetterMods] Fixing the dependencies of {0} in profile {1}.", rootModId, profileId);

                Round(running);
                return true;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Fixing dependencies failed.");
                BetterModsModSystem.Logger?.Error(e);
                Stop();
                SafeReport(surface, Tr.Both(() => Tr.T("Fixing dependencies failed (see the log)")), true);
                return false;
            }
        }

        /// <summary>One plan / act step. Ends the run, or hands off to the DB lookup.</summary>
        private static void Round(FixRun run)
        {
            List<ModVersionGroup> groups = run.Surface.Groups(run.ProfileId) ?? new List<ModVersionGroup>();
            Dictionary<string, DepMod> mods = Snapshot(groups);

            if (!mods.TryGetValue(run.RootModId, out DepMod root) || !root.Enabled)
            {
                if (run.Enabled.Count == 0 && run.Installed.Count == 0)
                {
                    run.Failed[run.RootModId] = Tr.Both(() => SharedModRule.IsShared(run.RootModId)
                        ? Tr.T("it is switched off")
                        : Tr.T("it is not switched on in this profile"));
                }

                Finish(run);
                return;
            }

            DependencyPlan plan = DependencyRules.Plan(run.RootModId, mods, ModUpdateService.GameVersionChecked);

            foreach (TrMessage note in plan.Notes)
            {
                if (run.Notes.All(n => n.English != note.English)) run.Notes.Add(note);
            }

            foreach (KeyValuePair<string, TrMessage> unfixable in plan.Unfixable)
            {
                run.Failed[unfixable.Key] = unfixable.Value;
            }

            if (AskLicenses(run, groups, plan.Enable)) return;

            foreach (KeyValuePair<string, string> enable in plan.Enable)
            {
                if (run.LicenseDeclined.Contains(enable.Key))
                {
                    run.Failed[enable.Key] = Tr.Both(() => LicensePromptText.DeclinedReason);
                    continue;
                }

                ApplyEnable(run, groups, enable.Key, enable.Value);
            }

            List<DependencyDownload> downloads = new List<DependencyDownload>();
            foreach (DependencyDownload download in plan.Download)
            {
                if (run.Failed.ContainsKey(download.ModId)) continue;

                if (run.Attempted.Contains(download.ModId))
                {
                    // Installed this run and still not enough (or its install failed): never loop.
                    run.Failed[download.ModId] = Tr.Both(() => Tr.T("still not satisfied after installing it (needs {0})", DependencyRules.Display(download.Required)));
                    continue;
                }

                downloads.Add(download);
            }

            if (downloads.Count == 0)
            {
                Finish(run);
                return;
            }

            if (!run.Surface.CanDownload)
            {
                foreach (DependencyDownload download in downloads)
                {
                    run.Failed[download.ModId] = Tr.Both(() => download.ExistingKeys.Count == 0
                        ? Tr.T("not installed - download it with Fix dependencies on the Mods screen in the main menu")
                        : Tr.T("no installed version is new enough (needs {0}) - download it with Fix dependencies on the Mods screen in the main menu", DependencyRules.Display(download.Required)));
                }

                Finish(run);
                return;
            }

            if (run.Rounds >= MaxRounds)
            {
                foreach (DependencyDownload download in downloads)
                {
                    run.Failed[download.ModId] = Tr.Both(() => Tr.T("the dependency chain is too long to fix in one go - press Fix dependencies again"));
                }

                Finish(run);
                return;
            }

            run.Rounds++;
            run.Surface.Report(Tr.Both(() => Tr.T("Fixing dependencies of {0}: looking up {1} on the mod DB...", run.RootModId, string.Join(", ", downloads.Select(d => d.ModId)))), false);

            string modDbUrl = ClientSettings.ModDbUrl;
            string gameVersion = ModUpdateService.GameVersionChecked;
            string older = ModUpdateService.OlderGameVersion;

            run.LookingUpSelf = downloads.Any(d => SharedModRule.IsShared(d.ModId));

            Task.Run(() => ResolveAsync(downloads, modDbUrl, gameVersion, older))
                .ContinueWith(task => Post(() => OnResolved(run, task)), TaskScheduler.Default);
        }

        /// <summary>
        /// Asks for the licenses of installed dependencies that are about to be switched on, each once per
        /// run. True: the round runs again once they are answered.
        /// </summary>
        private static bool AskLicenses(FixRun run, List<ModVersionGroup> groups, IEnumerable<KeyValuePair<string, string>> enables)
        {
            List<ModContainer> mods = new List<ModContainer>();
            foreach (KeyValuePair<string, string> enable in enables)
            {
                if (!run.LicenseAsked.Add(enable.Key)) continue;

                ModVersionGroup group = groups.FirstOrDefault(g => string.Equals(g?.ModId, enable.Key, StringComparison.OrdinalIgnoreCase));
                int index = group == null ? -1 : group.Keys.FindIndex(k => string.Equals(k, enable.Value, StringComparison.OrdinalIgnoreCase));
                if (index >= 0) mods.Add(group.Versions[index]);
            }

            return LicenseGate.AskFirst(LicensePromptKind.Enable, mods, outcome =>
            {
                if (run != running) return;

                try
                {
                    // Closed counts as declined: a dependency cannot be left open.
                    foreach (ModContainer mod in mods)
                    {
                        string modId = InstalledModScanner.ModIdOf(mod);
                        if (LicenseGate.IsDeclined(outcome, modId) || (outcome.Cancelled && LicenseStore.MustAsk(LicenseStore.Inspect(mod.SourcePath))))
                        {
                            run.LicenseDeclined.Add(modId);
                        }
                    }

                    Round(run);
                }
                catch (Exception e)
                {
                    Abort(run, e);
                }
            });
        }

        /// <summary>Switches one dependency on in the profile, at the planned version.</summary>
        private static void ApplyEnable(FixRun run, List<ModVersionGroup> groups, string modId, string key)
        {
            // Already reported as not selected.
            if (run.KeepSelfChoice && SharedModRule.IsShared(modId)) return;

            ModVersionGroup group = groups.FirstOrDefault(g => string.Equals(g?.ModId, modId, StringComparison.OrdinalIgnoreCase));
            int index = group == null ? -1 : group.Keys.FindIndex(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                run.Failed[modId] = Tr.Both(() => Tr.T("its installed version could not be selected"));
                return;
            }

            // A later round follows a download, so a world may have been started since the click. Its
            // mods must not change before the game has read them, or when that cannot be told.
            if (SharedModRule.IsShared(modId) && run.Rounds > 0 && RestartGate.WorldActive() != false)
            {
                run.Failed[modId] = Tr.Both(() => Tr.T("a world may be open - press Fix dependencies again from the main menu"));
                return;
            }

            if (!ModGrouping.SelectVersion(run.ProfileId, group, index) || !ModGrouping.SetEnabled(run.ProfileId, group, true))
            {
                run.Failed[modId] = ProfileStore.TakeWriteProblem() ?? Tr.Both(() => Tr.T("it could not be switched on (see the log)"));
                return;
            }

            try
            {
                run.Surface.AfterProfileEdit?.Invoke(run.ProfileId, group);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not mirror a dependency fix into the client settings: {0}", e.Message);
            }

            // Switched on, but not everything could be saved or mirrored.
            TrMessage problem = ProfileStore.TakeWriteProblem();
            if (problem != null) run.Failed[modId] = problem;

            if (!run.Enabled.Contains(key)) run.Enabled.Add(key);
        }

        // ---------------------------------------------------------------- the mod DB

        /// <summary>
        /// Background: picks a release per needed dependency. Tier 1 is one batched bare-id query at the
        /// running game version; tier 2, for whatever tier 1 could not satisfy, one more at the newest
        /// older stable game version. Never throws for a DB problem - those become per-mod errors.
        /// </summary>
        private static async Task<List<Resolution>> ResolveAsync(List<DependencyDownload> needs, string modDbUrl, string gameVersion, string knownOlder)
        {
            List<Resolution> resolutions = needs.Select(n => new Resolution { Need = n }).ToList();

            Dictionary<string, ModDbEntry> tier1 = await QueryAsync(resolutions, modDbUrl, gameVersion).ConfigureAwait(false);
            Dictionary<string, TrMessage> newestSeen = new Dictionary<string, TrMessage>(StringComparer.OrdinalIgnoreCase);

            foreach (Resolution resolution in resolutions)
            {
                if (resolution.Error != null) continue;
                string version = Candidate(tier1, resolution.Need.ModId);
                if (version == null) continue;

                newestSeen[resolution.Need.ModId] = Tr.Both(() => Tr.T("{0} for {1}", version, gameVersion)); // tr: a release and the game version it is for
                if (DependencyRules.Satisfies(resolution.Need.Required, version)) resolution.Version = version;
            }

            List<Resolution> rest = resolutions.Where(r => r.Error == null && r.Version == null).ToList();
            string older = knownOlder;
            if (rest.Count > 0 && older == null)
            {
                try
                {
                    older = await ModUpdateService.FetchOlderGameVersionAsync(modDbUrl, gameVersion, CancellationToken.None).ConfigureAwait(false);
                }
                catch (ModDbException e)
                {
                    BetterModsModSystem.Logger?.Warning("[BetterMods] Could not read the mod DB's game version list: {0}", e.Message);
                }
            }

            if (rest.Count > 0 && older != null)
            {
                Dictionary<string, ModDbEntry> tier2 = await QueryAsync(rest, modDbUrl, older).ConfigureAwait(false);
                foreach (Resolution resolution in rest)
                {
                    if (resolution.Error != null) continue;
                    string version = Candidate(tier2, resolution.Need.ModId);
                    if (version == null) continue;

                    if (!newestSeen.ContainsKey(resolution.Need.ModId)) newestSeen[resolution.Need.ModId] = Tr.Both(() => Tr.T("{0} for {1}", version, older));
                    if (DependencyRules.Satisfies(resolution.Need.Required, version))
                    {
                        resolution.Version = version;
                        resolution.OlderGameVersion = older;
                    }
                }
            }

            bool blocklistLoaded = ModDbUtil.ModBlockList != null;
            foreach (Resolution resolution in resolutions)
            {
                if (resolution.Error != null) continue;

                if (resolution.Version == null)
                {
                    newestSeen.TryGetValue(resolution.Need.ModId, out TrMessage seen);
                    resolution.Error = Tr.Both(() => seen != null
                        ? Tr.T("needs {0}, but the newest published release is {1}", DependencyRules.Display(resolution.Need.Required), seen)
                        : older != null
                            ? Tr.T("not found on the mod DB for {0} or {1}", gameVersion, older) // tr: game versions
                            : Tr.T("not found on the mod DB for {0}", gameVersion)); // tr: a game version
                    continue;
                }

                if (resolution.Need.ExistingKeys.Any(k => string.Equals(k, resolution.Need.ModId + "@" + resolution.Version, StringComparison.OrdinalIgnoreCase)))
                {
                    string unusable = resolution.Version;
                    resolution.Error = Tr.Both(() => Tr.T("release {0} is installed but cannot be used", unusable));
                    resolution.Version = null;
                    continue;
                }

                try
                {
                    if (blocklistLoaded && ModDbUtil.IsModBlocked(resolution.Need.ModId, resolution.Version, out string reason))
                    {
                        string blocked = resolution.Version;
                        resolution.Error = Tr.Both(() => Tr.T("release {0} is on the mod blocklist ({1})", blocked, ModUpdateRules.DisplayLine(reason, 80)));
                        resolution.Version = null;
                    }
                }
                catch (Exception)
                {
                    // The installer checks the blocklist again, with the list loaded, before writing.
                }
            }

            return resolutions;
        }

        /// <summary>The release a bare-id answer names, or null for "nothing" (not found, retracted, unparseable).</summary>
        private static string Candidate(Dictionary<string, ModDbEntry> answer, string modId)
        {
            if (answer == null || !answer.TryGetValue(modId, out ModDbEntry entry) || entry.ErrorCode != 0) return null;

            string version = entry.RecommendedUpgrade?.Trim();
            return ModUpdateRules.IsDbVersion(version) ? version : null;
        }

        /// <summary>Bare-id queries for <paramref name="resolutions"/>, chunked; a failed chunk marks its mods with the error.</summary>
        private static async Task<Dictionary<string, ModDbEntry>> QueryAsync(List<Resolution> resolutions, string modDbUrl, string gameVersion)
        {
            Dictionary<string, ModDbEntry> merged = new Dictionary<string, ModDbEntry>(StringComparer.OrdinalIgnoreCase);
            List<string> specs = ModUpdateRules.BuildSpecs(resolutions.Select(r => new InstalledModSnapshot(r.Need.ModId, "")), versioned: false);

            foreach (Resolution resolution in resolutions)
            {
                if (!specs.Contains(resolution.Need.ModId, StringComparer.OrdinalIgnoreCase)) resolution.Error ??= Tr.Both(() => Tr.T("its mod id cannot be looked up on the mod DB"));
            }

            foreach (List<string> chunk in ModUpdateRules.Chunk(specs, ModUpdateRules.SpecsPerRequest))
            {
                try
                {
                    Dictionary<string, ModDbEntry> answer = await ModDbClient.QueryAsync(modDbUrl, chunk, gameVersion, CancellationToken.None).ConfigureAwait(false);
                    foreach (KeyValuePair<string, ModDbEntry> entry in answer)
                    {
                        if (merged.TryGetValue(entry.Key, out ModDbEntry existing) && existing.ErrorCode == 0 && entry.Value.ErrorCode != 0) continue;
                        merged[entry.Key] = entry.Value;
                    }
                }
                catch (ModDbException e)
                {
                    foreach (Resolution resolution in resolutions)
                    {
                        if (chunk.Contains(resolution.Need.ModId, StringComparer.OrdinalIgnoreCase)) resolution.Error ??= e.Text;
                    }
                }
            }

            return merged;
        }

        /// <summary>Main thread: the lookup answered. Confirms tier-2 picks, then installs.</summary>
        private static void OnResolved(FixRun run, Task<List<Resolution>> task)
        {
            run.LookingUpSelf = false;
            if (run != running) return;

            if (task.IsFaulted || task.IsCanceled)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Looking up dependencies on the mod DB failed.");
                if (task.Exception != null) BetterModsModSystem.Logger?.Error(task.Exception.GetBaseException());
                run.Failed[ModDbKey] = Tr.Both(() => Tr.T("the lookup failed unexpectedly"));
                Finish(run);
                return;
            }

            List<Resolution> current = new List<Resolution>();
            List<Resolution> older = new List<Resolution>();
            foreach (Resolution resolution in task.Result)
            {
                if (resolution.Error != null) run.Failed[resolution.Need.ModId] = resolution.Error;
                else if (resolution.OlderGameVersion != null) older.Add(resolution);
                else current.Add(resolution);
            }

            if (older.Count == 0)
            {
                Install(run, current);
                return;
            }

            if (run.Surface.Confirm == null)
            {
                foreach (Resolution resolution in older) run.Failed[resolution.Need.ModId] = OlderNotInstalled(resolution, Tr.Both(() => Tr.T("it needs a confirmation on the Mods screen")));
                Install(run, current);
                return;
            }

            string gameVersion = ModUpdateService.GameVersionChecked;
            string olderVersion = older[0].OlderGameVersion;

            System.Text.StringBuilder body = new System.Text.StringBuilder();
            body.Append(older.Count == 1
                    ? Tr.T("<strong>{0}</strong> needs a dependency that has no suitable release for game version {1}.", Vtml(run.RootModId), Vtml(gameVersion))
                    : Tr.N(older.Count,
                        "<strong>{1}</strong> needs {0} dependencies that have no suitable release for game version {2}.",
                        "<strong>{1}</strong> needs {0} dependencies that have no suitable release for game version {2}.",
                        Vtml(run.RootModId), Vtml(gameVersion)))
                .Append(' ').Append(Tr.T("The newest releases for {0} would work:", Vtml(olderVersion))).Append("\n\n"); // tr: {0} is a game version

            foreach (Resolution resolution in older)
            {
                body.Append("  - ").Append(Tr.T("{0} (needs {1})", // tr: mod and version, needed version
                    Vtml(resolution.Need.ModId) + " " + Vtml(resolution.Version), Vtml(DependencyRules.Display(resolution.Need.Required)))).Append('\n');
            }

            if (current.Count > 0)
            {
                body.Append('\n').Append(Tr.T("Also installed either way (made for {0}): {1}", // tr: a game version, a list of mods
                    Vtml(gameVersion), Vtml(string.Join(", ", current.Select(r => r.Need.ModId + " " + r.Version))))).Append('\n');
            }

            body.Append('\n').Append(Tr.T("They are tagged for {0} and untested on {1}. Install them anyway?", Vtml(olderVersion), Vtml(gameVersion))).Append(' ') // tr: game versions
                .Append(older.Concat(current).Any(r => SharedModRule.IsShared(r.Need.ModId))
                    ? Tr.T("Only this profile will use them, except BetterMods, which every profile shares.")
                    : Tr.T("Only this profile will use them."));

            try
            {
                run.Surface.Confirm(
                    Tr.T("Install releases made for {0}?", olderVersion),
                    body.ToString(),
                    Tr.T("Install"), // tr: button
                    confirmed =>
                    {
                        try
                        {
                            if (run != running) return;

                            if (!confirmed)
                            {
                                foreach (Resolution resolution in older) run.Failed[resolution.Need.ModId] = OlderNotInstalled(resolution, Tr.Both(() => Tr.T("declined"))); // tr: the player said no
                            }
                            else
                            {
                                current.AddRange(older);
                            }

                            Install(run, current);
                        }
                        catch (Exception e)
                        {
                            Abort(run, e);
                        }
                    });
            }
            catch (Exception e)
            {
                Abort(run, e);
            }
        }

        private static TrMessage OlderNotInstalled(Resolution resolution, TrMessage why)
        {
            return Tr.Both(() => Tr.T("only release {0} for {1} would work, not installed ({2})", resolution.Version, resolution.OlderGameVersion, why)); // tr: version, game version, reason
        }

        private static void Install(FixRun run, List<Resolution> picks)
        {
            if (picks.Count == 0)
            {
                Finish(run);
                return;
            }

            List<DependencyRelease> releases = picks.Select(r => new DependencyRelease
            {
                ModId = r.Need.ModId,
                Version = r.Version,
                ExistingKeys = new List<string>(r.Need.ExistingKeys)
            }).ToList();

            foreach (DependencyRelease release in releases) run.Attempted.Add(release.ModId);

            run.Surface.Report(Tr.Both(() => Tr.T("Fixing dependencies of {0}: installing {1}...", run.RootModId, string.Join(", ", releases.Select(r => r.ModId + " " + r.Version)))), false);

            bool started = ModUpdateService.StartDependencyInstall(releases, run.ProfileId, results =>
            {
                try
                {
                    if (run != running) return;

                    foreach (DependencyInstallResult result in results)
                    {
                        if (result.KeptChoice)
                        {
                            run.KeepSelfChoice = true;
                            run.Failed[result.ModId] = Tr.Both(() => Tr.T("it was installed but not selected, to keep your current BetterMods choice"));
                        }

                        if (result.InstalledKey != null) run.Installed.Add(result.InstalledKey);
                        else if (result.Declined) run.Failed[result.ModId] = result.Error;
                        else run.Failed[result.ModId] = Tr.Both(() => Tr.T("the download of {0} failed: {1}", result.Version, result.Error));
                    }

                    // Re-read and re-plan: the new files' own dependencies are known now.
                    Round(run);
                }
                catch (Exception e)
                {
                    Abort(run, e);
                }
            });

            if (!started)
            {
                foreach (DependencyRelease release in releases)
                {
                    run.Failed[release.ModId] = Tr.Both(() => Tr.T("it could not be downloaded right now (another install is running, or the profile config is unreadable) - try again"));
                }

                Finish(run);
            }
        }

        // ---------------------------------------------------------------- outcome

        /// <summary>Nothing is being fixed any more, which the restart popup may be waiting for.</summary>
        private static void Stop()
        {
            running = null;
            RestartGate.CheckSoon();
        }

        // Failures that are about no mod, in place of the mod id.
        private const string ModDbKey = "(mod DB)";
        private const string ErrorKey = "(error)";

        private static string KeyLabel(string key)
        {
            return key == ModDbKey ? Tr.T("(mod DB)") : key == ErrorKey ? Tr.T("(error)") : key;
        }

        private static void Finish(FixRun run)
        {
            if (run != running) return;
            Stop();

            List<TrMessage> problems = new List<TrMessage>();
            foreach (KeyValuePair<string, TrMessage> failure in run.Failed)
            {
                problems.Add(new TrMessage(failure.Key + ": " + failure.Value.English, KeyLabel(failure.Key) + ": " + failure.Value.Local));
            }

            foreach (TrMessage note in run.Notes) problems.Add(Tr.Both(() => Tr.T("game-provided, not fixable here: {0}", note)));

            LastOutcomes[run.RootModId] = problems;

            List<TrMessage> done = new List<TrMessage>();
            if (run.Enabled.Count > 0) done.Add(Tr.Both(() => Tr.T("switched on {0}", string.Join(", ", run.Enabled)))); // tr: {0} lists mods
            if (run.Installed.Count > 0) done.Add(Tr.Both(() => Tr.T("installed {0}", string.Join(", ", run.Installed)))); // tr: {0} lists mods
            TrMessage doneText = new TrMessage(string.Join("; ", done.Select(d => d.English)), string.Join("; ", done.Select(d => d.Local)));

            TrMessage summary;
            bool isError = problems.Count > 0;
            if (!isError)
            {
                summary = Tr.Both(() => done.Count == 0
                    ? Tr.T("Dependencies of {0} are already satisfied", run.RootModId)
                    : Tr.T("Fixed dependencies of {0}: {1}", run.RootModId, doneText));
            }
            else
            {
                summary = Tr.Both(() => problems.Count == 1
                    ? Tr.T("Could not fix {0}", problems[0]) // tr: {0} is "mod: reason"
                    : Tr.N(problems.Count, "Could not fix {0} dependencies of {1} ({2}, ...)", "Could not fix {0} dependencies of {1} ({2}, ...)", run.RootModId, problems[0])); // tr: {2} is "mod: reason"
                if (done.Count > 0) summary = new TrMessage(summary.English + "; " + doneText.English, summary.Local + "; " + doneText.Local);
            }

            BetterModsModSystem.Logger?.Notification("[BetterMods] Dependency fix for {0}: {1}.", run.RootModId, done.Count > 0 ? doneText.English : "nothing changed");
            foreach (TrMessage problem in problems)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods]   not fixed - {0}", problem.English);
            }

            SafeReport(run.Surface, summary, isError);
        }

        private static void Abort(FixRun run, Exception e)
        {
            BetterModsModSystem.Logger?.Error("[BetterMods] Fixing dependencies failed.");
            BetterModsModSystem.Logger?.Error(e);
            run.Failed[ErrorKey] = Tr.Both(() => Tr.T("unexpected error, see the log"));
            Finish(run);
        }

        private static void SafeReport(DependencyFixSurface surface, TrMessage text, bool isError)
        {
            try
            {
                surface?.Report?.Invoke(text, isError);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not report a dependency fix: {0}", e.Message);
            }
        }

        private static string Vtml(string text)
        {
            return ModUpdateRules.DisplayLine(text, 120).Replace("<", "&lt;").Replace(">", "&gt;");
        }

        /// <summary>Main thread, next frame, wrapped - the queue invokes actions bare.</summary>
        private static void Post(Action action)
        {
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] A dependency fix task failed on the main thread.");
                    BetterModsModSystem.Logger?.Error(e);
                    Stop();
                }
            });
        }
    }
}
