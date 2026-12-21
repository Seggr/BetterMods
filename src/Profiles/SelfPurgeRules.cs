using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Localization;

namespace BetterMods.Profiles
{
    /// <summary>
    /// What tells BetterMods' own copies apart for "Purge unused versions" of BetterMods itself: the copy
    /// this process is running from and the copy the next start would load. Plain values, gathered by the
    /// mods screen (<c>ModsScreenProfileUi.PurgePlanFor</c>).
    /// </summary>
    public sealed class SelfCopies
    {
        /// <summary>
        /// The version this process runs (<c>LoadedModVersions.ResidentVersion("bettermods")</c>, which
        /// <c>PatchBootstrap.RunningVersion</c> recorded from the <c>modinfo.json</c> beside the dll); null
        /// when unknown.
        /// </summary>
        public string RunningVersion;

        /// <summary>
        /// The folder the running <c>BetterMods.dll</c> was loaded from (the directory of its
        /// <c>Assembly.Location</c>): a folder install itself, or for a zip the game's unpack folder
        /// <c>&lt;unpack&gt;\&lt;zip file name&gt;_&lt;12 hex&gt;</c>. Null when unknown.
        /// </summary>
        public string RunningDirectory;

        /// <summary>The game's zip unpack cache, <c>Path.Combine(GamePaths.Cache, "unpack")</c>; null when unknown.</summary>
        public string UnpackRoot;

        /// <summary>True when the next start's copy could be worked out (<c>NextSelfLoad.TryReadCopy</c> succeeded).</summary>
        public bool NextKnown;

        /// <summary>The version the next start loads; null when no copy would load (it is switched off).</summary>
        public string NextVersion;

        /// <summary>The file or folder the next start loads it from; null when none or unknown.</summary>
        public string NextPath;
    }

    /// <summary>
    /// The pure rules for purging BetterMods' OWN old copies (user decision 2026-12-09). On top of
    /// <see cref="VersionPurgeRules"/>' normal used-version rules, two copies always stay:
    /// <list type="number">
    /// <item>the copy this process is running from - matched by its path (<see cref="IsRunningSource"/>:
    /// the folder itself, or the zip whose game unpack folder the dll was loaded from), and its version
    /// as well, so a copy is kept even when the path cannot be matched;</item>
    /// <item>the copy the next start loads (the game's choice, which the startup hook replays) - by its
    /// path, else by its version.</item>
    /// </list>
    /// And BetterMods never uninstalls itself: a plan that keeps no Mods-folder copy is refused
    /// (<see cref="Refusal"/>). No game types and no I/O.
    /// </summary>
    public static class SelfPurgeRules
    {
        /// <summary>What keeps the running copy, in the confirm text ("1.2.7 - running now, ...").</summary>
        public static string RunningReason => Tr.T("running now"); // tr: why a version is kept, in a list

        /// <summary>What keeps the copy the next start loads.</summary>
        public static string NextStartReason => Tr.T("loads at the next start"); // tr: why a version is kept, in a list

        /// <summary>
        /// Why the copies to keep cannot be told, or null when they can: the running copy needs a path or
        /// a version, and the next start's copy must have been worked out (an unknown "none" is not "none").
        /// Never purge on a guess.
        /// </summary>
        public static string MissingSignal(SelfCopies self)
        {
            if (self == null) return Tr.T("the copy BetterMods is running from is unknown");
            if (string.IsNullOrWhiteSpace(self.RunningDirectory) && string.IsNullOrWhiteSpace(self.RunningVersion))
            {
                return Tr.T("the copy BetterMods is running from could not be identified");
            }

            if (!self.NextKnown) return Tr.T("the copy the next start would load could not be worked out");
            return null;
        }

        /// <summary>
        /// True when <paramref name="copyPath"/> (a <c>ModContainer.SourcePath</c>) is the copy whose dll
        /// was loaded from <paramref name="runningDirectory"/>: the same folder (a folder install), or a zip
        /// whose game unpack folder it is - a folder directly in <paramref name="unpackRoot"/> named
        /// <see cref="IsUnpackFolderOf">the zip's file name + "_" + 12 hex digits</see> (1.22/1.23
        /// <c>ModContainer</c>: <c>FileName + "_" + first 6 bytes of SHA1(zip)</c>). The hash is not checked:
        /// a same-named zip elsewhere matches too, which only keeps more. Paths made absolute and compared
        /// case-insensitively. False for a blank or unreadable input.
        /// </summary>
        public static bool IsRunningSource(string copyPath, string runningDirectory, string unpackRoot)
        {
            string copy = VersionPurgeRules.FullPathOrNull(copyPath);
            string running = VersionPurgeRules.FullPathOrNull(runningDirectory);
            if (copy == null || running == null) return false;

            if (string.Equals(copy, running, StringComparison.OrdinalIgnoreCase)) return true;

            string root = VersionPurgeRules.FullPathOrNull(unpackRoot);
            if (root == null) return false;

            string parent;
            try
            {
                parent = System.IO.Path.GetDirectoryName(running);
            }
            catch (ArgumentException)
            {
                return false;
            }

            if (parent == null || !string.Equals(System.IO.Path.TrimEndingDirectorySeparator(parent), root, StringComparison.OrdinalIgnoreCase)) return false;

            return IsUnpackFolderOf(System.IO.Path.GetFileName(running), System.IO.Path.GetFileName(copy));
        }

        /// <summary>
        /// True when <paramref name="folderName"/> is the game's unpack folder name for a zip named
        /// <paramref name="zipFileName"/>: exactly <c>zipFileName + "_" + 12 hex digits</c>. The name part
        /// case-insensitively (the game keeps the file's own case; a mismatch only keeps more).
        /// </summary>
        public static bool IsUnpackFolderOf(string folderName, string zipFileName)
        {
            if (string.IsNullOrEmpty(folderName) || string.IsNullOrEmpty(zipFileName)) return false;
            if (folderName.Length != zipFileName.Length + 13) return false;
            if (!folderName.StartsWith(zipFileName, StringComparison.OrdinalIgnoreCase)) return false;
            if (folderName[zipFileName.Length] != '_') return false;

            for (int i = zipFileName.Length + 1; i < folderName.Length; i++)
            {
                if (!Uri.IsHexDigit(folderName[i])) return false;
            }

            return true;
        }

        /// <summary>
        /// The plan for BetterMods itself. <paramref name="used"/> is <see cref="VersionPurgeRules.UsedKeys"/>
        /// called WITHOUT a resident version (the running copy is this class' business); <paramref name="reasons"/>
        /// the dictionary it filled (may be null), which gets <see cref="RunningReason"/> and
        /// <see cref="NextStartReason"/> put FIRST for the versions they keep. On top of <paramref name="used"/>:
        /// <list type="bullet">
        /// <item>every copy <see cref="IsRunningSource"/> matches is pinned (kept, and its version's keeper),
        /// and the running version's key is used too - with no path match that key alone keeps its primary;</item>
        /// <item>the copy at <see cref="SelfCopies.NextPath"/> is pinned, and the next version's key is used.</item>
        /// </list>
        /// Then <see cref="VersionPurgeRules.Plan"/>. Never refuses here: ask <see cref="Refusal"/> about the result.
        /// </summary>
        public static PurgePlan Plan(
            string modId, IReadOnlyList<PurgeCopy> copies, ISet<string> used, SelfCopies self,
            IDictionary<string, List<string>> reasons = null)
        {
            List<PurgeCopy> list = (copies ?? new List<PurgeCopy>()).Where(c => c != null).ToList();
            HashSet<string> keys = new HashSet<string>(used ?? new HashSet<string>(), StringComparer.OrdinalIgnoreCase);
            List<string> pins = new List<string>();
            string id = string.IsNullOrWhiteSpace(modId) ? SharedModRule.ModId : modId.Trim();

            // Every key in its listed spelling; its own reasons in the order found.
            Dictionary<string, List<string>> own = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            void Reason(string key, string why)
            {
                if (string.IsNullOrWhiteSpace(key)) return;

                string match = list.Select(c => c.Key).FirstOrDefault(k => string.Equals(k?.Trim(), key.Trim(), StringComparison.OrdinalIgnoreCase));
                if (match == null) return;

                keys.Add(match);
                if (!own.TryGetValue(match, out List<string> whys))
                {
                    whys = new List<string>();
                    own[match] = whys;
                }

                if (!whys.Contains(why)) whys.Add(why);
            }

            if (self != null)
            {
                foreach (PurgeCopy copy in list.Where(c => IsRunningSource(c.Path, self.RunningDirectory, self.UnpackRoot)))
                {
                    pins.Add(copy.Path);
                    Reason(copy.Key, RunningReason);
                }

                if (!string.IsNullOrWhiteSpace(self.RunningVersion)) Reason(id + "@" + self.RunningVersion.Trim(), RunningReason);

                if (self.NextKnown && !string.IsNullOrWhiteSpace(self.NextVersion))
                {
                    string nextFull = VersionPurgeRules.FullPathOrNull(self.NextPath);
                    foreach (PurgeCopy copy in list)
                    {
                        string full = VersionPurgeRules.FullPathOrNull(copy.Path);
                        if (nextFull == null || full == null || !string.Equals(full, nextFull, StringComparison.OrdinalIgnoreCase)) continue;

                        pins.Add(copy.Path);
                        Reason(copy.Key, NextStartReason);
                    }

                    Reason(id + "@" + self.NextVersion.Trim(), NextStartReason);
                }
            }

            // "running now" and "loads at the next start" lead; whatever UsedKeys found follows, each once.
            if (reasons != null)
            {
                foreach (KeyValuePair<string, List<string>> pair in own)
                {
                    string existing = reasons.Keys.FirstOrDefault(k => string.Equals(k, pair.Key, StringComparison.OrdinalIgnoreCase));
                    IEnumerable<string> rest = existing != null ? reasons[existing].Where(w => !pair.Value.Contains(w)) : Enumerable.Empty<string>();
                    reasons[existing ?? pair.Key] = pair.Value.Concat(rest).ToList();
                }
            }

            return VersionPurgeRules.Plan(list, keys, pins);
        }

        /// <summary>
        /// Why <paramref name="plan"/> must not run for BetterMods, or null when it may: it would remove
        /// every Mods-folder copy and keep none - BetterMods never uninstalls itself, whatever else is
        /// installed elsewhere. A plan with no work is not refused (there is nothing to do).
        /// </summary>
        public static string Refusal(PurgePlan plan)
        {
            if (plan == null || !plan.HasWork || plan.Kept.Count > 0) return null;
            return Tr.T("it would remove every copy of BetterMods, and BetterMods never uninstalls itself");
        }
    }
}
