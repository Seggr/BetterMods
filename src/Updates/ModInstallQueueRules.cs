using System;
using System.Collections.Generic;
using System.Text;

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
        Skipped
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

        /// <summary>ASCII reason the last attempt failed, or null.</summary>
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
        /// <paramref name="error"/> (ASCII) when there is none.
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
            string gv = string.IsNullOrWhiteSpace(gameVersion) ? "this game version" : ModUpdateRules.AsciiLine(gameVersion, 30);

            if (answer == null)
            {
                error = "the mod DB did not answer for it";
                return null;
            }

            if (answer.IsRetracted)
            {
                string reason = ModUpdateRules.AsciiLine(ModUpdateRules.StripHtml(answer.RetractionReason ?? ""), 120);
                error = (requestedVersion != null ? "release " + requestedVersion + " was" : "it was") + " retracted on the mod DB"
                        + (string.IsNullOrWhiteSpace(reason) ? "" : " (" + reason + ")");
                return null;
            }

            if (answer.ErrorCode == ModUpdateRules.ErrorSpecNotFound)
            {
                error = requestedVersion != null
                    ? "the mod DB has no release " + requestedVersion + " of it"
                    : "nothing on the mod DB is tagged for " + gv + " (or the mod is not on the mod DB) - pick a release on its mod page";
                return null;
            }

            if (answer.ErrorCode == ModUpdateRules.ErrorSpecParseFailed)
            {
                error = "the mod DB could not read the request";
                return null;
            }

            if (answer.ErrorCode != 0)
            {
                error = "the mod DB answered error " + answer.ErrorCode;
                return null;
            }

            if (requestedVersion != null) return requestedVersion;

            string recommended = answer.RecommendedUpgrade?.Trim();
            if (ModUpdateRules.IsDbVersion(recommended)) return recommended;

            error = "the mod DB named no release tagged for " + gv;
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

        /// <summary>The entry's name, else its id. ASCII.</summary>
        public static string DisplayName(QueueEntry entry)
        {
            if (entry == null) return "";
            string name = string.IsNullOrWhiteSpace(entry.Name) ? entry.ModId : entry.Name;
            return ModUpdateRules.AsciiLine(name ?? "", 60);
        }

        /// <summary>"1.8.0", or "newest for 1.22.7" when no version was asked for. ASCII.</summary>
        public static string VersionLabel(QueueEntry entry, string gameVersion)
        {
            if (entry == null) return "";
            if (!string.IsNullOrEmpty(entry.Version)) return ModUpdateRules.AsciiLine(entry.Version, 30);
            if (!string.IsNullOrEmpty(entry.ResolvedVersion)) return ModUpdateRules.AsciiLine(entry.ResolvedVersion, 30);
            return "newest for " + (string.IsNullOrWhiteSpace(gameVersion) ? "this game version" : ModUpdateRules.AsciiLine(gameVersion, 30));
        }

        /// <summary>
        /// A queue card's muted second line: <see cref="VersionLabel"/>, plus "not tagged for 1.22.7" when
        /// the requester knew the release is not tagged for the running game version. ASCII.
        /// </summary>
        public static string CardSubline(QueueEntry entry, string gameVersion)
        {
            if (entry == null) return "";

            string line = VersionLabel(entry, gameVersion);
            if (entry.Compatible == false)
            {
                line += " - not tagged for " + (string.IsNullOrWhiteSpace(gameVersion) ? "this game version" : ModUpdateRules.AsciiLine(gameVersion, 30));
            }

            return line;
        }

        /// <summary>
        /// A queue card's state line: "Waiting - from the mod DB link", "Not selected - ...", "Looking up
        /// on the mod DB...", "Installing 1.8.0...", "Installed 1.8.0", "Skipped - 1.8.0 is already
        /// installed", or "Failed: reason" (<paramref name="isError"/>). ASCII.
        /// </summary>
        public static string CardStatus(QueueEntry entry, out bool isError)
        {
            isError = false;
            if (entry == null) return "";

            string resolved = string.IsNullOrEmpty(entry.ResolvedVersion) ? "" : ModUpdateRules.AsciiLine(entry.ResolvedVersion, 30);

            switch (entry.State)
            {
                case QueueEntryState.Resolving:
                    return "Looking up on the mod DB...";
                case QueueEntryState.Installing:
                    return "Installing" + (resolved.Length > 0 ? " " + resolved : "") + "...";
                case QueueEntryState.Installed:
                    return "Installed" + (resolved.Length > 0 ? " " + resolved : "");
                case QueueEntryState.Skipped:
                    return "Skipped - " + (resolved.Length > 0 ? resolved + " is" : "it is") + " already installed";
                case QueueEntryState.Failed:
                    isError = true;
                    return "Failed: " + ModUpdateRules.AsciiLine(string.IsNullOrWhiteSpace(entry.Error) ? "unexpected error" : entry.Error, 200);
                default:
                    if (!entry.Selected) return "Not selected - leaves the queue when you install";
                    return "Waiting" + (string.IsNullOrEmpty(entry.Source) ? "" : " - from the " + ModUpdateRules.AsciiLine(entry.Source, 40));
            }
        }

        /// <summary>The install button's label: "Install selected (2)". ASCII.</summary>
        public static string InstallButtonLabel(int selected)
        {
            return "Install selected (" + Math.Max(0, selected) + ")";
        }

        /// <summary>The in-world notice: "Queued carryon 1.8.0 for install (2 pending) - install it from the mod manager in the main menu." ASCII.</summary>
        public static string QueuedNotice(string displayName, string version, int pending)
        {
            string what = ModUpdateRules.AsciiLine(string.IsNullOrWhiteSpace(displayName) ? "the mod" : displayName, 60)
                          + (string.IsNullOrWhiteSpace(version) ? "" : " " + ModUpdateRules.AsciiLine(version, 30));
            int count = Math.Max(1, pending);
            return "Queued " + what + " for install (" + count + " pending) - install " + (count == 1 ? "it" : "them") +
                   " from the mod manager in the main menu.";
        }

        /// <summary>
        /// The one-line outcome of an install run. <paramref name="installed"/> and
        /// <paramref name="skipped"/> are display strings (<c>id version</c>); <paramref name="failed"/>
        /// the entries left in the queue with an error; <paramref name="dependencyProblems"/> how many
        /// of the dependency fixes that followed reported a problem. ASCII.
        /// </summary>
        public static string RunSummary(IReadOnlyList<string> installed, IReadOnlyList<string> skipped, int failed, int dependencyProblems, out bool isError)
        {
            int installedCount = installed?.Count ?? 0;
            int skippedCount = skipped?.Count ?? 0;
            isError = failed > 0 || dependencyProblems > 0;

            List<string> parts = new List<string>();
            if (installedCount > 0) parts.Add("installed " + Join(installed));
            if (skippedCount > 0) parts.Add("skipped " + Join(skipped) + " (already installed)");
            if (failed > 0) parts.Add(failed + " failed and stay queued");
            if (dependencyProblems > 0) parts.Add(dependencyProblems == 1 ? "1 mod has unmet dependencies (see its card)" : dependencyProblems + " mods have unmet dependencies (see their cards)");

            if (parts.Count == 0) return "Queue: nothing was installed";

            StringBuilder line = new StringBuilder("Queue: ");
            for (int i = 0; i < parts.Count; i++)
            {
                if (i > 0) line.Append("; ");
                line.Append(parts[i]);
            }

            return ModUpdateRules.AsciiLine(line.ToString(), 300);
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
            return items[0] + ", " + items[1] + " and " + (items.Count - 2) + " more";
        }
    }
}
