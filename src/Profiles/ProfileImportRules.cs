using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Updates;

namespace BetterMods.Profiles
{
    /// <summary>Every installed copy of one mod id, as the import planner sees it.</summary>
    public sealed class InstalledModVersions
    {
        public string ModId;

        /// <summary><c>"modid@version"</c> of each installed copy, NEWEST FIRST, no duplicates.</summary>
        public List<string> Keys = new List<string>();

        /// <summary>Game-provided (<c>ModInfo.CoreMod</c> on any copy, or a bundled id). Never switched off by an import.</summary>
        public bool Core;
    }

    /// <summary>One mod of an import plan.</summary>
    public sealed class ImportMod
    {
        /// <summary>The id as installed when it is installed, else as the file spells it.</summary>
        public string ModId;

        /// <summary>The version the file asks for.</summary>
        public string Version;

        public string Name = "";

        /// <summary>Every installed key of this mod id (possibly none) - what the installer pins in the other profiles.</summary>
        public List<string> ExistingKeys = new List<string>();

        /// <summary><see cref="Name"/>, or the id when there is none.</summary>
        public string Label => string.IsNullOrEmpty(Name) ? ModId : Name;
    }

    /// <summary>What importing a <see cref="SharedProfile"/> would do, before anything is written.</summary>
    public sealed class ImportPlan
    {
        /// <summary>
        /// The new profile's disabled set (<c>"modid@version"</c> plus a bare <c>modid</c> for every
        /// mod switched off as a whole), obeying "one version on, siblings off". Never mentions
        /// BetterMods (shared, <see cref="SharedModRule"/>) and never switches a core mod off.
        /// </summary>
        public readonly List<string> Disabled = new List<string>();

        /// <summary>Listed in the file and installed at exactly that version: selected, nothing to download.</summary>
        public readonly List<ImportMod> Installed = new List<ImportMod>();

        /// <summary>Listed in the file at a version that is not installed but can be requested from the mod DB.</summary>
        public readonly List<ImportMod> Downloads = new List<ImportMod>();

        /// <summary>
        /// Listed in the file at a version that is not installed and cannot be requested from the mod
        /// DB as such (not in the DB's version shape). Off in the new profile; a candidate for
        /// "Install latest".
        /// </summary>
        public readonly List<ImportMod> Unavailable = new List<ImportMod>();

        /// <summary>Mod ids installed here but not listed in the file - off in the new profile. Sorted.</summary>
        public readonly List<string> TurnedOff = new List<string>();
    }

    /// <summary>The release "Install latest" picked for a mod, or why there is none.</summary>
    public sealed class LatestPick
    {
        public ModRelease Release;

        /// <summary>The release is tagged for exactly the running game version.</summary>
        public bool TaggedForRunning;
    }

    /// <summary>
    /// The pure half of profile import: turning a parsed <see cref="SharedProfile"/> and the installed
    /// mods into an <see cref="ImportPlan"/>, and picking a fallback release for "Install latest". No
    /// game types, no I/O - linked into the test project.
    /// </summary>
    public static class ProfileImportRules
    {
        /// <summary>
        /// Plans an import. Per installed mod id (BetterMods skipped entirely):
        /// <list type="bullet">
        /// <item>core mod: ON - at the file's version when that one is installed, else the newest copy;</item>
        /// <item>listed at an installed version: that version ON, its siblings off;</item>
        /// <item>listed at a version that is not installed: every installed copy off (the installer
        /// switches the downloaded one on in the new profile), and the mod goes to
        /// <see cref="ImportPlan.Downloads"/> or, when the DB cannot be asked for that version,
        /// <see cref="ImportPlan.Unavailable"/>;</item>
        /// <item>not listed: every copy off, plus the bare id; counted in <see cref="ImportPlan.TurnedOff"/>.</item>
        /// </list>
        /// Listed mods that are not installed at all go to Downloads / Unavailable with no existing keys.
        /// Mod ids match case-insensitively. Never throws for null input (an empty plan).
        /// </summary>
        public static ImportPlan Plan(IEnumerable<InstalledModVersions> installed, SharedProfile profile)
        {
            ImportPlan plan = new ImportPlan();

            Dictionary<string, SharedProfileMod> wanted = new Dictionary<string, SharedProfileMod>(StringComparer.OrdinalIgnoreCase);
            foreach (SharedProfileMod mod in profile?.Mods ?? new List<SharedProfileMod>())
            {
                if (mod == null || string.IsNullOrEmpty(mod.ModId) || string.IsNullOrEmpty(mod.Version)) continue;
                if (!wanted.ContainsKey(mod.ModId)) wanted[mod.ModId] = mod;
            }

            HashSet<string> seenInstalled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (InstalledModVersions mod in installed ?? Enumerable.Empty<InstalledModVersions>())
            {
                if (mod == null || string.IsNullOrEmpty(mod.ModId) || seenInstalled.Contains(mod.ModId)) continue;
                if (SharedModRule.IsShared(mod.ModId)) continue;

                List<string> keys = (mod.Keys ?? new List<string>())
                    .Where(k => !string.IsNullOrWhiteSpace(k))
                    .Select(k => k.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                // An entry with no keys is not an installed copy: the id stays "not installed", so a
                // listed one still goes to Downloads / Unavailable below.
                if (keys.Count == 0) continue;
                seenInstalled.Add(mod.ModId);

                wanted.TryGetValue(mod.ModId, out SharedProfileMod listed);
                string match = listed != null ? keys.FirstOrDefault(k => string.Equals(VersionOf(k), listed.Version, StringComparison.OrdinalIgnoreCase)) : null;

                if (mod.Core || ModUpdateRules.IsBundledModId(mod.ModId))
                {
                    string on = match ?? keys[0];
                    AddSelection(plan.Disabled, keys, on);
                    if (listed != null && match != null) plan.Installed.Add(ToImport(mod.ModId, listed, keys));
                    continue;
                }

                if (listed == null)
                {
                    AddSelection(plan.Disabled, keys, null);
                    plan.TurnedOff.Add(mod.ModId);
                    continue;
                }

                if (match != null)
                {
                    AddSelection(plan.Disabled, keys, match);
                    plan.Installed.Add(ToImport(mod.ModId, listed, keys));
                    continue;
                }

                AddSelection(plan.Disabled, keys, null);
                ImportMod missing = ToImport(mod.ModId, listed, keys);
                if (ProfileShareFormat.IsDownloadable(listed)) plan.Downloads.Add(missing);
                else plan.Unavailable.Add(missing);
            }

            foreach (SharedProfileMod listed in wanted.Values)
            {
                if (seenInstalled.Contains(listed.ModId) || SharedModRule.IsShared(listed.ModId) || ModUpdateRules.IsBundledModId(listed.ModId)) continue;

                ImportMod missing = ToImport(listed.ModId, listed, new List<string>());
                if (ProfileShareFormat.IsDownloadable(listed)) plan.Downloads.Add(missing);
                else plan.Unavailable.Add(missing);
            }

            plan.TurnedOff.Sort(StringComparer.OrdinalIgnoreCase);
            return plan;
        }

        /// <summary>
        /// The release "Install latest" installs for a mod: among <paramref name="releases"/> whose
        /// version the DB can be asked for and that <paramref name="isBlocked"/> (modid, version) does
        /// not refuse - stable ones only when there is at least one - the newest tagged for exactly
        /// <paramref name="running"/>, else the one whose closest tag is nearest it
        /// (<see cref="ModReleaseRules.PickDefaultReleaseIndex"/>), else the newest. Null when nothing
        /// qualifies. Never throws.
        /// </summary>
        public static LatestPick PickLatest(string modId, IReadOnlyList<ModRelease> releases, string running, Func<string, string, bool> isBlocked)
        {
            try
            {
                List<ModRelease> candidates = ModReleaseRules.SortReleasesNewestFirst(releases)
                    .Where(r => ModUpdateRules.ReleaseSpec(modId, r.Version) != null)
                    .Where(r => isBlocked == null || !isBlocked(modId, r.Version))
                    .ToList();

                if (candidates.Count == 0) return null;

                List<ModRelease> stable = candidates.Where(r => ModUpdateRules.IsStable(r.Version)).ToList();
                if (stable.Count > 0) candidates = stable;

                ModRelease pick = candidates[ModReleaseRules.PickDefaultReleaseIndex(candidates, running)];
                return new LatestPick { Release = pick, TaggedForRunning = ModReleaseRules.IsTaggedFor(pick, running) };
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// After a MIGRATION: whether a mod switched on at <paramref name="currentVersion"/> should be
        /// offered <paramref name="pick"/> (from <see cref="PickLatest"/>) instead. True only when the
        /// pick is tagged for <paramref name="running"/>, is a different version, and the current
        /// version is not itself tagged for it - looked up in <paramref name="releases"/>; a current
        /// version the DB does not list (retracted, a dev build) counts as not tagged. Versions compare
        /// case-insensitively after trimming. False for any missing input. Never throws.
        /// </summary>
        public static bool OffersTaggedRelease(string currentVersion, IReadOnlyList<ModRelease> releases, LatestPick pick, string running)
        {
            try
            {
                if (pick?.Release == null || !pick.TaggedForRunning || releases == null) return false;
                if (string.IsNullOrWhiteSpace(currentVersion) || string.IsNullOrWhiteSpace(running)) return false;

                string current = currentVersion.Trim();
                if (string.Equals(pick.Release.Version?.Trim(), current, StringComparison.OrdinalIgnoreCase)) return false;

                bool currentTagged = releases.Any(r => r != null &&
                    string.Equals(r.Version?.Trim(), current, StringComparison.OrdinalIgnoreCase) &&
                    ModReleaseRules.IsTaggedFor(r, running));

                return !currentTagged;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Turns a STORED profile (a disabled set) into the plan's input (an enabled list), so that
        /// migrating a profile made for another game version runs through exactly the same
        /// <see cref="Plan"/> as a shared file.
        /// <para>
        /// A stored profile says only what is OFF, as <c>"modid@version"</c> plus a bare <c>"modid"</c>
        /// for "every copy off"; anything it does not mention is ON, the way the game reads
        /// <c>DisabledMods</c>. So the enabled list can only be worked out against what is installed
        /// HERE. Per installed mod id (BetterMods, game-provided ids and core mods skipped - the plan
        /// keeps those as they are anyway):
        /// </para>
        /// <list type="bullet">
        /// <item>bare id in the disabled set: off, not listed;</item>
        /// <item>otherwise the NEWEST installed key (<see cref="InstalledModVersions.Keys"/> is newest
        /// first) that is not disabled is listed at its version - the copy the game would load;</item>
        /// <item>every installed key disabled: off, not listed.</item>
        /// </list>
        /// <para>
        /// Disabled entries match trimmed and case-insensitively, like <c>ProfileStore</c>'s own edits;
        /// entries for mods that are not installed say nothing about this install and are ignored. A
        /// mod installed here that the profile never saw is ON - what applying the original would do.
        /// Every listed version is an installed one, so the plan of the result has no downloads:
        /// everything listed is "Installed", everything else "Turned off". The result carries
        /// <paramref name="name"/> and <paramref name="gameVersion"/> (the profile's own tag) and no
        /// skipped entries. Never throws for null input.
        /// </para>
        /// </summary>
        public static SharedProfile FromStoredProfile(
            string name, IEnumerable<string> disabledMods, IEnumerable<InstalledModVersions> installed, string gameVersion)
        {
            SharedProfile shared = new SharedProfile
            {
                Name = name ?? "",
                GameVersion = gameVersion ?? ""
            };

            HashSet<string> disabled = new HashSet<string>(
                (disabledMods ?? Enumerable.Empty<string>()).Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Trim()),
                StringComparer.OrdinalIgnoreCase);

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (InstalledModVersions mod in installed ?? Enumerable.Empty<InstalledModVersions>())
            {
                if (mod == null || string.IsNullOrEmpty(mod.ModId) || !seen.Add(mod.ModId)) continue;
                if (mod.Core || ProfileShareFormat.IsReservedModId(mod.ModId)) continue;
                if (disabled.Contains(mod.ModId)) continue;

                string on = (mod.Keys ?? new List<string>())
                    .Where(k => !string.IsNullOrWhiteSpace(k))
                    .Select(k => k.Trim())
                    .FirstOrDefault(k => !disabled.Contains(k));

                if (on == null) continue;

                shared.Mods.Add(new SharedProfileMod { ModId = mod.ModId, Version = VersionOf(on) });
            }

            return shared;
        }

        /// <summary>The version half of <c>"modid@version"</c>, or "" when there is none.</summary>
        public static string VersionOf(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            int at = key.IndexOf('@');
            return at < 0 ? "" : key.Substring(at + 1);
        }

        private static ImportMod ToImport(string modId, SharedProfileMod listed, List<string> keys)
        {
            return new ImportMod
            {
                ModId = modId,
                Version = listed.Version,
                Name = listed.Name ?? "",
                ExistingKeys = new List<string>(keys)
            };
        }

        /// <summary>Every key but <paramref name="enabledKey"/> disabled; the bare id too when the whole mod is off.</summary>
        private static void AddSelection(List<string> disabled, List<string> keys, string enabledKey)
        {
            string modId = null;
            foreach (string key in keys)
            {
                if (modId == null)
                {
                    int at = key.IndexOf('@');
                    modId = at < 0 ? key : key.Substring(0, at);
                }

                if (!string.Equals(key, enabledKey, StringComparison.OrdinalIgnoreCase)) disabled.Add(key);
            }

            if (enabledKey == null && !string.IsNullOrEmpty(modId)) disabled.Add(modId);
        }
    }
}
