using System;
using System.Collections.Generic;
using System.Text;
using BetterMods.Licensing;
using BetterMods.Localization;

namespace BetterMods.Updates
{
    /// <summary>Where one queued install stands.</summary>
    public enum QueueEntryState
    {
        /// <summary>Waiting for "Install selected" (or unticked, see <see cref="QueueEntry.Selected"/>).</summary>
        Pending,

        /// <summary>An install run is asking the mod DB which exact release to fetch.</summary>
        Resolving,

        /// <summary>Handed to the installer; downloading.</summary>
        Installing,

        /// <summary>The last install run could not install it; <see cref="QueueEntry.Error"/> says why. Retried by the next one.</summary>
        Failed,

        /// <summary>Installed by the last run. No longer queued; kept on the panel until the next run or Clear.</summary>
        Installed,

        /// <summary>Already installed at the release the last run settled on. No longer queued; shown like <see cref="Installed"/>.</summary>
        Skipped,

        /// <summary>The player declined its license. No longer queued; shown like <see cref="Installed"/>.</summary>
        Declined
    }

    /// <summary>One mod waiting in the install queue. Main thread only.</summary>
    public sealed class QueueEntry
    {
        /// <summary>The mod id as requested (spec-safe, see <see cref="ModUpdateRules.IsSpecModId"/>).</summary>
        public string ModId;

        /// <summary>The exact release asked for, or null for "the newest release tagged for this game version".</summary>
        public string Version;

        /// <summary>The display name once known (the in-game browser knows it; a 1-click install learns it from the DB), else null.</summary>
        public string Name;

        /// <summary>Whether the release is tagged for the running game version, when the requester knew; null when unknown.</summary>
        public bool? Compatible;

        /// <summary>Where the request came from, for the log and the panel: "mod DB link" or "in-game browser".</summary>
        public string Source;

        public QueueEntryState State = QueueEntryState.Pending;

        /// <summary>The release the last install run settled on, or null.</summary>
        public string ResolvedVersion;

        /// <summary>Why the last attempt failed, or null.</summary>
        public string Error;

        /// <summary>The mod DB logo url, once known (the browser's list item, or a 1-click entry's looked-up detail), else null.</summary>
        public string LogoUrl;

        /// <summary>Ticked on the panel. An unticked entry is skipped by "Install selected" and leaves the queue when a run starts.</summary>
        public bool Selected = true;
    }

    /// <summary>What a 1-click install request should do with the screen the player is on.</summary>
    public enum QueueRequestRoute
    {
        /// <summary>In a world (or joining one): queue, tell the player in chat, never leave the world.</summary>
        NotifyInWorld,

        /// <summary>The queue panel is already on screen; it refreshes itself.</summary>
        RefreshPanel,

        /// <summary>The mods screen is open and idle: open the queue panel over it.</summary>
        OpenPanelOverModsScreen,

        /// <summary>An idle menu screen (home or a sidebar screen): open the mods screen, then the panel.</summary>
        OpenModsScreenThenPanel,

        /// <summary>Something half done is on screen (a question, a form, a popup): only queue; the mods screen shows it later.</summary>
        QueueOnly
    }

    /// <summary>
    /// The pure half of the mod install queue (1-click installs from the mod DB website, and the in-game
    /// browser's queued installs): reading a request, keeping one entry per mod id, which specs to ask
    /// the DB, which release an answer means, and the texts the player sees.
    /// <para>
    /// Nothing here touches the game, the network or the file system. Every method is total - bad input
    /// is an answer ("not a request", an error text), never an exception.
    /// </para>
    /// </summary>
    public static class ModInstallQueueRules
    {
        /// <summary>
        /// The URI scheme the mod DB's 1-click button uses. <c>ClientProgram</c> strips it before the
        /// pipe hand-off, <c>ScreenManager.InstallMod</c> strips it again (and a trailing '/'), so a
        /// request may arrive with or without it.
        /// </summary>
        public const string UriPrefix = "vintagestorymodinstall://";

        /// <summary>A <see cref="QueueEntry.Source"/>: the 1-click button of the mod DB website. An id, not shown.</summary>
        public const string SourceLink = "mod DB link";

        /// <summary>A <see cref="QueueEntry.Source"/>: the mod DB browser in the game. An id, not shown.</summary>
        public const string SourceBrowser = "in-game browser";

        /// <summary>Longest raw request looked at; anything longer is not a mod id.</summary>
        private const int MaxRequestLength = 200;

        // ---------------------------------------------------------------- requests

        /// <summary>
        /// Reads a 1-click request - <c>modid</c> or <c>modid@version</c>, optionally still carrying
        /// <see cref="UriPrefix"/>, trailing slashes or a percent-encoded <c>@</c> - into a mod id and
        /// an optional exact version. False (both outputs null) for anything else: an id the mod DB
        /// could not be asked about, a game-bundled id, more than one <c>@</c>, an empty or
        /// non-DB-shaped version. The caller leaves a false to the game's own handling.
        /// </summary>
        public static bool TryParseRequest(string raw, out string modId, out string version)
        {
            modId = null;
            version = null;

            try
            {
                if (string.IsNullOrWhiteSpace(raw) || raw.Length > MaxRequestLength) return false;

                string text = raw.Trim();
                if (text.StartsWith(UriPrefix, StringComparison.OrdinalIgnoreCase)) text = text.Substring(UriPrefix.Length);
                text = text.Trim().TrimEnd('/').Trim();

                if (text.IndexOf('%') >= 0)
                {
                    text = Uri.UnescapeDataString(text).Trim();
                }

                if (text.Length == 0) return false;

                int at = text.IndexOf('@');
                if (at != text.LastIndexOf('@')) return false;

                string id = at < 0 ? text : text.Substring(0, at);
                string ver = at < 0 ? null : text.Substring(at + 1);

                if (!ModUpdateRules.IsSpecModId(id) || ModUpdateRules.IsBundledModId(id)) return false;
                if (ver != null && !ModUpdateRules.IsDbVersion(ver)) return false;

                modId = id;
                version = ver;
                return true;
            }
            catch (Exception)
            {
                modId = null;
                version = null;
                return false;
            }
        }

        /// <summary>
        /// A new entry is acceptable: a spec-safe, non-bundled id and, when given, a DB-shaped version.
        /// </summary>
        public static bool IsQueueable(string modId, string version)
        {
            if (!ModUpdateRules.IsSpecModId(modId) || ModUpdateRules.IsBundledModId(modId)) return false;
            return version == null || ModUpdateRules.IsDbVersion(version);
        }

        // ---------------------------------------------------------------- the list

        /// <summary>
        /// The queue after <paramref name="incoming"/> arrives: any entry for the same mod id
        /// (case-insensitive) is dropped and the new one goes to the END - the latest click wins and is
        /// the latest in line. A null entry or one without an id leaves the list as it was. Returns a
        /// new list; the input list and its entries are not changed.
        /// <para>
        /// The incoming entry keeps its own selection (a fresh entry is ticked, so re-queueing a mod the
        /// player had unticked ticks it again) but inherits the name and logo url of the entry it replaces
        /// when it carries none itself - a 1-click request knows only the id.
        /// </para>
        /// </summary>
        public static List<QueueEntry> Upsert(IReadOnlyList<QueueEntry> entries, QueueEntry incoming)
        {
            List<QueueEntry> result = new List<QueueEntry>();
            if (entries != null)
            {
                foreach (QueueEntry entry in entries)
                {
                    if (entry == null) continue;
                    if (incoming != null && !string.IsNullOrEmpty(incoming.ModId) && SameId(entry.ModId, incoming.ModId))
                    {
                        if (string.IsNullOrWhiteSpace(incoming.Name)) incoming.Name = entry.Name;
                        if (string.IsNullOrWhiteSpace(incoming.LogoUrl)) incoming.LogoUrl = entry.LogoUrl;
                        continue;
                    }

                    result.Add(entry);
                }
            }

            if (incoming != null && !string.IsNullOrEmpty(incoming.ModId)) result.Add(incoming);
            return result;
        }

        /// <summary>The queue without <paramref name="modId"/>'s entry (case-insensitive). Returns a new list.</summary>
        public static List<QueueEntry> Remove(IReadOnlyList<QueueEntry> entries, string modId)
        {
            List<QueueEntry> result = new List<QueueEntry>();
            if (entries == null) return result;

            foreach (QueueEntry entry in entries)
            {
                if (entry == null || SameId(entry.ModId, modId)) continue;
                result.Add(entry);
            }

            return result;
        }

        /// <summary>The entry for <paramref name="modId"/> (case-insensitive), or null.</summary>
        public static QueueEntry Find(IReadOnlyList<QueueEntry> entries, string modId)
        {
            if (entries == null || string.IsNullOrEmpty(modId)) return null;

            foreach (QueueEntry entry in entries)
            {
                if (entry != null && SameId(entry.ModId, modId)) return entry;
            }

            return null;
        }

        /// <summary>How many entries are ticked (null entries ignored).</summary>
        public static int SelectedCount(IReadOnlyList<QueueEntry> entries)
        {
            int count = 0;
            if (entries == null) return count;

            foreach (QueueEntry entry in entries)
            {
                if (entry != null && entry.Selected) count++;
            }

            return count;
        }

        /// <summary>
        /// The queue as an install run starts: only the ticked entries, in queue order - an unticked one
        /// is the player taking it back, so the run drops it from the queue. Returns a new list.
        /// </summary>
        public static List<QueueEntry> SelectedOnly(IReadOnlyList<QueueEntry> entries)
        {
            List<QueueEntry> result = new List<QueueEntry>();
            if (entries == null) return result;

            foreach (QueueEntry entry in entries)
            {
                if (entry != null && entry.Selected) result.Add(entry);
            }

            return result;
        }

        private static bool SameId(string a, string b)
        {
            return !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        // ---------------------------------------------------------------- resolving

        /// <summary>
        /// What to send <c>install-information</c> for <paramref name="entry"/>: <c>modid@version</c>
        /// for an exact release, the bare id for "newest for this game version", null when either half
        /// cannot go into a spec.
        /// </summary>
        public static string Spec(QueueEntry entry)
        {
            if (entry == null || !ModUpdateRules.IsSpecModId(entry.ModId)) return null;
            if (entry.Version == null) return entry.ModId;
            return ModUpdateRules.ReleaseSpec(entry.ModId, entry.Version);
        }

        /// <summary>
        /// One spec per mod id, in queue order. The DB answers keyed by mod id, so two specs for one id
        /// would overwrite each other (NOTES, "install-information semantics") - the first entry for an
        /// id wins, and entries with no valid spec are left out.
        /// </summary>
        public static List<string> ResolveSpecs(IEnumerable<QueueEntry> entries)
        {
            List<string> specs = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (entries == null) return specs;

            foreach (QueueEntry entry in entries)
            {
                string spec = Spec(entry);
                if (spec == null || !seen.Add(entry.ModId)) continue;
                specs.Add(spec);
            }

            return specs;
        }

        /// <summary>
        /// The exact release to install for a request, from the DB's answer for its id; null with
        /// <paramref name="error"/> when there is none.
        /// <para>
        /// <paramref name="requestedVersion"/> set: that release, as long as the DB knows it and it is
        /// not retracted (the installer asks without <c>ignore-retractions</c>, so a retracted one
        /// could not be fetched anyway). Null: the DB's <c>recommendedUpgrade</c> for a bare id, which
        /// is the newest stable release tagged exactly <paramref name="gameVersion"/>; a 4041 there
        /// cannot tell "nothing tagged" from "not on the DB", so the text says both.
        /// </para>
        /// </summary>
        public static string ResolveVersion(string requestedVersion, ModDbEntry answer, string gameVersion, out string error)
        {
            error = null;
            string gv = string.IsNullOrWhiteSpace(gameVersion) ? Tr.T("this game version") : ModUpdateRules.DisplayLine(gameVersion, 30);

            if (answer == null)
            {
                error = Tr.T("the mod DB did not answer for it");
                return null;
            }

            if (answer.IsRetracted)
            {
                string reason = ModUpdateRules.DisplayLine(ModUpdateRules.StripHtml(answer.RetractionReason ?? ""), 120);
                bool said = !string.IsNullOrWhiteSpace(reason);
                error = requestedVersion != null
                    ? said ? Tr.T("release {0} was retracted on the mod DB ({1})", requestedVersion, reason) : Tr.T("release {0} was retracted on the mod DB", requestedVersion)
                    : said ? Tr.T("it was retracted on the mod DB ({0})", reason) : Tr.T("it was retracted on the mod DB");
                return null;
            }

            if (answer.ErrorCode == ModUpdateRules.ErrorSpecNotFound)
            {
                error = requestedVersion != null
                    ? Tr.T("the mod DB has no release {0} of it", requestedVersion)
                    : Tr.T("nothing on the mod DB is tagged for {0} (or the mod is not on the mod DB) - pick a release on its mod page", gv); // tr: {0} is a game version
                return null;
            }

            if (answer.ErrorCode == ModUpdateRules.ErrorSpecParseFailed)
            {
                error = Tr.T("the mod DB could not read the request");
                return null;
            }

            if (answer.ErrorCode != 0)
            {
                error = Tr.T("the mod DB answered error {0}", answer.ErrorCode);
                return null;
            }

            if (requestedVersion != null) return requestedVersion;

            string recommended = answer.RecommendedUpgrade?.Trim();
            if (ModUpdateRules.IsDbVersion(recommended)) return recommended;

            error = Tr.T("the mod DB named no release tagged for {0}", gv);
            return null;
        }

        /// <summary>The mod id part of a spec built by <see cref="Spec"/>.</summary>
        public static string SpecModId(string spec)
        {
            if (string.IsNullOrEmpty(spec)) return spec;
            int at = spec.IndexOf('@');
            return at < 0 ? spec : spec.Substring(0, at);
        }

        /// <summary>True when <c>modid@version</c> is among <paramref name="installedKeys"/> (case-insensitive).</summary>
        public static bool IsInstalled(IEnumerable<string> installedKeys, string modId, string version)
        {
            if (installedKeys == null || string.IsNullOrEmpty(modId) || string.IsNullOrEmpty(version)) return false;

            string key = modId + "@" + version;
            foreach (string installed in installedKeys)
            {
                if (string.Equals(installed, key, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        // ---------------------------------------------------------------- routing

        /// <summary>
        /// What a 1-click request does with the screen. A world always wins (never leave it - that is
        /// the vanilla behaviour this replaces). Otherwise the panel refreshes itself, opens over an
        /// idle mods screen, or opens the mods screen from an idle menu screen first; anything else on
        /// screen may hold a half-answered question or half-typed form, so the request is only queued.
        /// </summary>
        public static QueueRequestRoute Route(bool inWorld, bool panelOpen, bool modsScreenOpen, bool modsScreenBusy, bool idleMenuScreen)
        {
            if (inWorld) return QueueRequestRoute.NotifyInWorld;
            if (panelOpen) return QueueRequestRoute.RefreshPanel;
            if (modsScreenOpen) return modsScreenBusy ? QueueRequestRoute.QueueOnly : QueueRequestRoute.OpenPanelOverModsScreen;
            return idleMenuScreen ? QueueRequestRoute.OpenModsScreenThenPanel : QueueRequestRoute.QueueOnly;
        }

        // ---------------------------------------------------------------- texts

        /// <summary>The entry's name, else its id.</summary>
        public static string DisplayName(QueueEntry entry)
        {
            if (entry == null) return "";
            string name = ModUpdateRules.DisplayLine(entry.Name, 60);
            return name.Length > 0 ? name : ModUpdateRules.DisplayLine(entry.ModId, 60);
        }

        /// <summary>"1.8.0", or "newest for 1.22.7" when no version was asked for.</summary>
        public static string VersionLabel(QueueEntry entry, string gameVersion)
        {
            if (entry == null) return "";
            if (!string.IsNullOrEmpty(entry.Version)) return ModUpdateRules.DisplayLine(entry.Version, 30);
            if (!string.IsNullOrEmpty(entry.ResolvedVersion)) return ModUpdateRules.DisplayLine(entry.ResolvedVersion, 30);
            return string.IsNullOrWhiteSpace(gameVersion)
                ? Tr.T("newest for this game version")
                : Tr.T("newest for {0}", ModUpdateRules.DisplayLine(gameVersion, 30)); // tr: the newest release for a game version
        }

        /// <summary>
        /// A queue card's muted second line: <see cref="VersionLabel"/>, plus "not tagged for 1.22.7" when
        /// the requester knew the release is not tagged for the running game version.
        /// </summary>
        public static string CardSubline(QueueEntry entry, string gameVersion)
        {
            if (entry == null) return "";

            string line = VersionLabel(entry, gameVersion);
            if (entry.Compatible == false)
            {
                line += " - " + (string.IsNullOrWhiteSpace(gameVersion)
                    ? Tr.T("not tagged for this game version")
                    : Tr.T("not tagged for {0}", ModUpdateRules.DisplayLine(gameVersion, 30))); // tr: {0} is a game version
            }

            return line;
        }

        /// <summary>
        /// A queue card's state line: "Waiting - from the mod DB link", "Not selected - ...", "Looking up
        /// on the mod DB...", "Installing 1.8.0...", "Installed 1.8.0", "Skipped - 1.8.0 is already
        /// installed", or "Failed: reason" (<paramref name="isError"/>).
        /// </summary>
        public static string CardStatus(QueueEntry entry, out bool isError)
        {
            isError = false;
            if (entry == null) return "";

            string resolved = string.IsNullOrEmpty(entry.ResolvedVersion) ? "" : ModUpdateRules.DisplayLine(entry.ResolvedVersion, 30);

            switch (entry.State)
            {
                case QueueEntryState.Resolving:
                    return Tr.T("Looking up on the mod DB...");
                case QueueEntryState.Installing:
                    return resolved.Length > 0 ? Tr.T("Installing {0}...", resolved) : Tr.T("Installing...");
                case QueueEntryState.Installed:
                    return resolved.Length > 0 ? Tr.T("Installed {0}", resolved) : Tr.T("Installed");
                case QueueEntryState.Skipped:
                    return resolved.Length > 0 ? Tr.T("Skipped - {0} is already installed", resolved) : Tr.T("Skipped - it is already installed");
                case QueueEntryState.Declined:
                    return Tr.T("Could not install {0}: {1}", resolved, LicensePromptText.DeclinedReason);
                case QueueEntryState.Failed:
                    isError = true;
                    return Tr.T("Failed: {0}", ModUpdateRules.DisplayLine(string.IsNullOrWhiteSpace(entry.Error) ? Tr.T("unexpected error") : entry.Error, 200));
                default:
                    if (!entry.Selected) return Tr.T("Not selected - leaves the queue when you install");
                    return WaitingText(entry.Source);
            }
        }

        private static string WaitingText(string source)
        {
            switch (source)
            {
                case null:
                case "":
                    return Tr.T("Waiting"); // tr: a queued mod, not installed yet
                case SourceLink:
                    return Tr.T("Waiting - from the mod DB link");
                case SourceBrowser:
                    return Tr.T("Waiting - from the in-game browser"); // tr: the browser for mods inside the game
                default:
                    return Tr.T("Waiting - from the {0}", ModUpdateRules.DisplayLine(source, 40));
            }
        }

        /// <summary>The install button's label: "Install selected (2)".</summary>
        public static string InstallButtonLabel(int selected)
        {
            return Tr.N(Math.Max(0, selected), "Install selected ({0})", "Install selected ({0})"); // tr: button; {0} counts mods
        }

        /// <summary>The in-world notice: "Queued carryon 1.8.0 for install (2 pending) - install it from the mod manager in the main menu."</summary>
        public static string QueuedNotice(string displayName, string version, int pending)
        {
            string what = ModUpdateRules.DisplayLine(string.IsNullOrWhiteSpace(displayName) ? Tr.T("the mod") : displayName, 60)
                          + (string.IsNullOrWhiteSpace(version) ? "" : " " + ModUpdateRules.DisplayLine(version, 30));
            int count = Math.Max(1, pending);
            return Tr.N(count,
                "Queued {1} for install ({0} pending) - install it from the mod manager in the main menu.",
                "Queued {1} for install ({0} pending) - install them from the mod manager in the main menu.",
                what);
        }

        /// <summary>
        /// The one-line outcome of an install run. <paramref name="installed"/> and
        /// <paramref name="skipped"/> are display strings (<c>id version</c>); <paramref name="failed"/>
        /// the entries left in the queue with an error; <paramref name="dependencyProblems"/> how many
        /// of the dependency fixes that followed reported a problem; <paramref name="declined"/> those whose
        /// license the player declined, which is no error.
        /// </summary>
        public static string RunSummary(IReadOnlyList<string> installed, IReadOnlyList<string> skipped, int failed, int dependencyProblems, out bool isError,
            IReadOnlyList<string> declined = null)
        {
            int installedCount = installed?.Count ?? 0;
            int skippedCount = skipped?.Count ?? 0;
            isError = failed > 0 || dependencyProblems > 0;

            List<string> parts = new List<string>();
            if (installedCount > 0) parts.Add(Tr.T("installed {0}", Join(installed)));
            if (skippedCount > 0) parts.Add(Tr.T("skipped {0} (already installed)", Join(skipped))); // tr: {0} lists mods
            if (declined?.Count > 0) parts.Add(Join(declined) + " (" + LicensePromptText.DeclinedReason + ")");
            if (failed > 0) parts.Add(Tr.N(failed, "{0} failed and stay queued", "{0} failed and stay queued")); // tr: {0} counts mods
            if (dependencyProblems > 0) parts.Add(Tr.N(dependencyProblems, "{0} mod has unmet dependencies (see its card)", "{0} mods have unmet dependencies (see their cards)"));

            if (parts.Count == 0) return Tr.T("Queue: nothing was installed"); // tr: the install queue

            return ModUpdateRules.DisplayLine(Tr.T("Queue: {0}", string.Join("; ", parts)), 300); // tr: the install queue; {0} says what happened
        }

        /// <summary>
        /// Whether the queue panel closes by itself once a run has finished (back to the mods screen, which
        /// reloads its list): only when nothing is left to read or do on it - no entry of the run failed
        /// (<paramref name="failed"/>) and the queue is empty (<paramref name="stillQueued"/>; failed entries
        /// stay in it, and so does a request that arrived during the run). Otherwise it stays up with the red
        /// reasons. Dependency problems do not hold it open: the summary line and the cards report them.
        /// </summary>
        public static bool ClosePanelAfterRun(int failed, int stillQueued) => failed <= 0 && stillQueued <= 0;

        private static string Join(IReadOnlyList<string> items)
        {
            if (items == null || items.Count == 0) return "";
            if (items.Count <= 3) return string.Join(", ", items);
            return Tr.N(items.Count - 2, "{1} and {0} more", "{1} and {0} more", items[0] + ", " + items[1]);
        }
    }
}
