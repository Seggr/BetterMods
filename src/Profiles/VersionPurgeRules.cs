using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Localization;
using BetterMods.Updates;

namespace BetterMods.Profiles
{
    /// <summary>One installed copy of a mod, as "Purge unused versions" sees it.</summary>
    public sealed class PurgeCopy
    {
        /// <summary><c>modid@version</c>.</summary>
        public string Key;

        /// <summary>The version alone, for the texts.</summary>
        public string Version;

        /// <summary>The file or folder on disk (<c>ModContainer.SourcePath</c>).</summary>
        public string Path;

        /// <summary>
        /// The copy the mod list's group holds for its key. False for a further copy of an
        /// <c>id@version</c> already on disk (<c>ModVersionGroup.Duplicates</c>).
        /// </summary>
        public bool Primary = true;

        /// <summary>The game blocks this release: it is never really enabled (<c>ModGrouping.Resolve</c>).</summary>
        public bool Blocked;

        /// <summary>
        /// A properly installed copy: a file or folder inside the data folder's Mods folder (not the
        /// game install), not read-only. Purge ignores every other copy completely (an --addModPath
        /// folder, the game's own folder, a read-only file): it is not counted, kept, listed or removed.
        /// </summary>
        public bool InModsFolder;
    }

    /// <summary>A disabled set that decides which version of a mod something uses: a profile, or the live settings.</summary>
    public sealed class PurgeReference
    {
        /// <summary>
        /// The disabled entries: <c>modid@version</c>, or a bare <c>modid</c> an older BetterMods wrote (every
        /// copy off; still read, never written - <see cref="BareIdRules"/>), as stored.
        /// </summary>
        public IEnumerable<string> DisabledMods;

        /// <summary>What this reference is, for the texts ("profile 'Main'", "the game's mod settings"); null reads "a profile".</summary>
        public string Label;
    }

    /// <summary>
    /// What cleaning the disabled lists after a purge did (<c>ProfileStore.CleanDisabledListsAfterPurge</c>):
    /// the stale entries dropped from the live <c>ClientSettings.DisabledMods</c>, the bare ids of the mod
    /// replaced, the profiles changed, and the problem for the player, or null.
    /// </summary>
    public sealed class PurgeKeyCleanup
    {
        /// <summary>Stale <c>modid@version</c> entries removed from the live setting.</summary>
        public int LiveRemoved;

        /// <summary>
        /// Bare ids of the purged mod replaced (or dropped) in the live setting and the profiles - the
        /// baseline is not counted. See <see cref="VersionPurgeRules.CleanAfterPurge"/>.
        /// </summary>
        public int BareIdsReplaced;

        /// <summary>Profiles changed, of every game version.</summary>
        public int ProfilesChanged;

        /// <summary>How many of <see cref="ProfilesChanged"/> are for another game version.</summary>
        public int OtherVersionProfilesChanged;

        /// <summary>What could not be read, changed or saved; null when everything held.</summary>
        public TrMessage Problem;
    }

    /// <summary>What "Purge unused versions" does to one mod.</summary>
    public sealed class PurgePlan
    {
        /// <summary>Copies that go, newest version first. Includes the extra copies of a version that stays.</summary>
        public readonly List<PurgeCopy> Purge = new List<PurgeCopy>();

        /// <summary>
        /// Copies that stay: one per used version. Empty when nothing is used - every Mods-folder copy
        /// then goes (<see cref="RemovesEveryCopy"/>). Mods-folder copies only.
        /// </summary>
        public readonly List<PurgeCopy> Kept = new List<PurgeCopy>();

        public bool HasWork => Purge.Count > 0;

        /// <summary>
        /// The plan removes every Mods-folder copy and keeps none: the mod is switched off everywhere, so
        /// purging uninstalls it (copies outside the Mods folder, which purge ignores, may still be there).
        /// </summary>
        public bool RemovesEveryCopy => Purge.Count > 0 && Kept.Count == 0;
    }

    /// <summary>
    /// The pure half of "Purge unused versions" (a mod row's "..." menu on the main-menu mods screen):
    /// which installed versions of a mod something still uses, and which copies may therefore go.
    /// No game types and no I/O, so every rule here is unit tested; the mods screen gathers the inputs
    /// and <c>Updates.ModFilePurger</c> does the deleting.
    /// <para>
    /// Only properly installed copies count (<see cref="PurgeCopy.InModsFolder"/>): a copy anywhere
    /// else is not loaded from the data folder's Mods folder, so every rule here ignores it - it is not
    /// a version, not a duplicate, never removed and never listed.
    /// </para>
    /// <para>
    /// The references are the profiles of this client and of another game version sharing the data
    /// folder, and the live <c>ClientSettings.DisabledMods</c>, each resolved by the <see cref="BareIdRules"/>
    /// calls <c>ModGrouping.Resolve</c> makes (the newest version neither disabled nor blocked). A reference
    /// with the mod switched off uses nothing (user ruling 2026-12-09). When EVERY reference has it off, the
    /// mod is <b>unused</b>: no version is used - not the one this process has loaded, not the one its card
    /// shows - and every Mods-folder copy may go, which uninstalls it (a copy the game has open is caught by
    /// <c>ModFilePurger</c>'s in-use check). Otherwise a version is <b>used</b> when a reference with the mod
    /// on resolves to it, when this process has loaded it, or when the card shows it with the mod on in the
    /// viewed profile. There is no "last copy" rule. A savegame's recorded mod list does NOT keep a version:
    /// a world that still names one is offered it back, from the mod DB, when it is next started
    /// (<c>Profiles.WorldRestoreRules</c>).
    /// </para>
    /// </summary>
    public static class VersionPurgeRules
    {
        /// <summary>
        /// The version <paramref name="disabled"/> uses of a mod whose installed keys are
        /// <paramref name="keysNewestFirst"/> (<paramref name="blocked"/> alongside, may be null) - decided
        /// by the same <see cref="BareIdRules"/> calls as <c>ModGrouping.Resolve</c>, so purge keeps exactly
        /// the version the mod list shows: the newest neither disabled nor blocked. With the mod off - a
        /// bare id (still read as every copy off, never written), or every version listed, which is what
        /// a bare id is migrated to - the version switching it on would use: <paramref name="remembered"/>
        /// when installed, else the newest not blocked, else the newest (<see cref="UsedKeys"/> no longer
        /// counts that one: a reference with the mod off uses nothing). Entries match trimmed and
        /// case-insensitively, as a profile is applied. Null when nothing is installed.
        /// </summary>
        public static string ResolveKey(
            string modId, IReadOnlyList<string> keysNewestFirst, IReadOnlyList<bool> blocked,
            IEnumerable<string> disabled, string remembered)
        {
            return ResolveKey(modId, keysNewestFirst, blocked, disabled, remembered, out _);
        }

        /// <summary>
        /// <see cref="ResolveKey(string, IReadOnlyList{string}, IReadOnlyList{bool}, IEnumerable{string}, string)"/>;
        /// <paramref name="switchedOff"/> is true when the mod is off in <paramref name="disabled"/> (the key is then
        /// the version switching it on would use).
        /// </summary>
        public static string ResolveKey(
            string modId, IReadOnlyList<string> keysNewestFirst, IReadOnlyList<bool> blocked,
            IEnumerable<string> disabled, string remembered, out bool switchedOff)
        {
            switchedOff = false;
            if (keysNewestFirst == null || keysNewestFirst.Count == 0) return null;

            HashSet<string> off = new HashSet<string>(
                (disabled ?? Enumerable.Empty<string>()).Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Trim()),
                StringComparer.OrdinalIgnoreCase);

            bool allOff = BareIdRules.MeansAllOff(off, modId?.Trim());
            List<int> enabled = BareIdRules.EnabledVersions(keysNewestFirst, blocked, allOff, off.Contains);

            switchedOff = enabled.Count == 0;
            int index = enabled.Count > 0 ? enabled[0] : BareIdRules.SwitchedOffVersion(keysNewestFirst, blocked, remembered);
            return keysNewestFirst[index];
        }

        /// <summary>
        /// Every installed key of <paramref name="modId"/> something uses (see the class summary).
        /// <paramref name="copies"/> newest version first (as <c>ModVersionGroup.Versions</c>);
        /// <paramref name="references"/> are the profiles and the live settings;
        /// <paramref name="residentVersion"/> the version this process has loaded (null for none);
        /// <paramref name="selectedKey"/> the version the card shows, which counts only when
        /// <paramref name="shownOn"/> (the mod is on in the profile the screen shows). Only keys with a
        /// Mods-folder copy are returned; copies elsewhere are ignored, also when resolving a profile's version.
        /// <para>
        /// A reference with the mod off adds nothing. When no reference has it on (or there are none), the
        /// mod is unused and the set is EMPTY: neither <paramref name="residentVersion"/> nor
        /// <paramref name="selectedKey"/> counts then.
        /// </para>
        /// <para>
        /// <paramref name="reasons"/>, when given, receives for each used key (installed spelling) what
        /// uses it, in the order found, each reason once (<see cref="KeptReasonsText"/> shows them).
        /// </para>
        /// <para>
        /// Savegames are deliberately not an input: a world's recorded mod list keeps no version (see the
        /// class summary).
        /// </para>
        /// </summary>
        public static HashSet<string> UsedKeys(
            string modId,
            IReadOnlyList<PurgeCopy> copies,
            IEnumerable<PurgeReference> references,
            string residentVersion,
            string selectedKey,
            IDictionary<string, List<string>> reasons = null,
            bool shownOn = true)
        {
            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (copies == null || copies.Count == 0) return used;

            List<string> keys = new List<string>();
            List<bool> blocked = new List<bool>();
            foreach (PurgeCopy copy in copies)
            {
                if (copy == null || !copy.InModsFolder || string.IsNullOrWhiteSpace(copy.Key)) continue;
                if (keys.Any(k => string.Equals(k, copy.Key, StringComparison.OrdinalIgnoreCase))) continue;

                keys.Add(copy.Key);
                blocked.Add(copy.Blocked);
            }

            // Every key is added in its installed spelling, whatever case the reference used.
            void Use(string key, string why)
            {
                if (string.IsNullOrWhiteSpace(key)) return;

                string match = keys.FirstOrDefault(k => string.Equals(k, key.Trim(), StringComparison.OrdinalIgnoreCase));
                if (match == null) return;

                used.Add(match);
                if (reasons == null) return;

                if (!reasons.TryGetValue(match, out List<string> list))
                {
                    list = new List<string>();
                    reasons[match] = list;
                }

                if (!list.Contains(why)) list.Add(why);
            }

            // A reference with the mod off uses nothing - not even the version switching it on would pick.
            bool onSomewhere = false;
            foreach (PurgeReference reference in references ?? Enumerable.Empty<PurgeReference>())
            {
                if (reference == null) continue;

                string key = ResolveKey(modId, keys, blocked, reference.DisabledMods, null, out bool off);
                if (off || key == null) continue;

                onSomewhere = true;
                Use(key, string.IsNullOrWhiteSpace(reference.Label) ? Tr.T("a profile") : reference.Label.Trim());
            }

            // Off everywhere: unused. The loaded copy and the card's version do not keep it installed.
            if (!onSomewhere) return used;

            if (!string.IsNullOrWhiteSpace(residentVersion) && !string.IsNullOrEmpty(modId)) Use(modId.Trim() + "@" + residentVersion.Trim(), Tr.T("loaded this session")); // tr: why a version is kept, in a list

            if (shownOn) Use(selectedKey, Tr.T("shown on its card")); // tr: why a version is kept, in a list
            return used;
        }

        /// <summary>
        /// Why a mod gets no "Purge unused versions" at all, or null when it does: core mods, the mods
        /// bundled with the game and a mod whose early load ran in this process. A copy in the game install
        /// does not exclude the mod: it is just not a Mods-folder copy (<see cref="PurgeCopy.InModsFolder"/>),
        /// and the game's own mods (<c>game</c>, <c>survival</c>, <c>creative</c>) are the bundled ids.
        /// <para>
        /// BetterMods itself is NOT excluded (user decision 2026-12-09): its old copies may go, but the copy
        /// it is running from, the copy the next start loads and every used version stay, and it never
        /// uninstalls itself (<see cref="SelfPurgeRules"/>). The early-load exclusion never applies to it -
        /// the startup hook loads BetterMods directly, never through the early load of other mods
        /// (<c>EarlyLoadRules</c> refuses its own id), so <paramref name="earlyLoaded"/> is ignored for it.
        /// </para>
        /// </summary>
        public static string Exclusion(string modId, bool coreMod, bool earlyLoaded)
        {
            if (string.IsNullOrWhiteSpace(modId)) return Tr.T("it has no mod id");
            if (coreMod) return Tr.T("it is a core mod");
            if (ModUpdateRules.IsBundledModId(modId)) return Tr.T("it comes with the game");
            if (earlyLoaded && !SharedModRule.IsShared(modId)) return Tr.T("it was loaded early this session");
            return null;
        }

        /// <summary>
        /// Splits the Mods-folder copies of <paramref name="copies"/> (newest version first, primaries
        /// before their duplicates) into what goes and what stays. Every other copy is ignored.
        /// <list type="bullet">
        /// <item>A used version keeps ONE copy - the primary, else its first Mods-folder copy - and
        /// every further copy of it goes.</item>
        /// <item>An unused version goes entirely.</item>
        /// <item>No "last copy" rule: with nothing used, every Mods-folder copy goes
        /// (<see cref="PurgePlan.RemovesEveryCopy"/>).</item>
        /// <item>A copy whose path is one of <paramref name="keepPaths"/> always stays, used or not, and is
        /// its version's keeper instead of the primary (two such copies of one version both stay). Paths
        /// are compared made absolute, case-insensitively - a pin that matches too much only keeps more.
        /// BetterMods' own running and next-start copies (<see cref="SelfPurgeRules"/>).</item>
        /// </list>
        /// </summary>
        public static PurgePlan Plan(IReadOnlyList<PurgeCopy> copies, ISet<string> used, IEnumerable<string> keepPaths = null)
        {
            PurgePlan plan = new PurgePlan();
            if (copies == null || copies.Count == 0) return plan;

            List<string> order = new List<string>();
            Dictionary<string, List<PurgeCopy>> byKey = new Dictionary<string, List<PurgeCopy>>(StringComparer.OrdinalIgnoreCase);
            foreach (PurgeCopy copy in copies)
            {
                if (copy == null || !copy.InModsFolder || string.IsNullOrWhiteSpace(copy.Key)) continue;

                if (!byKey.TryGetValue(copy.Key, out List<PurgeCopy> list))
                {
                    list = new List<PurgeCopy>();
                    byKey[copy.Key] = list;
                    order.Add(copy.Key);
                }

                list.Add(copy);
            }

            HashSet<string> pinned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in keepPaths ?? Enumerable.Empty<string>())
            {
                string full = FullPathOrNull(path);
                if (full != null) pinned.Add(full);
            }

            bool IsPinned(PurgeCopy copy)
            {
                if (pinned.Count == 0) return false;
                string full = FullPathOrNull(copy.Path);
                return full != null && pinned.Contains(full);
            }

            foreach (string key in order)
            {
                List<PurgeCopy> list = byKey[key];
                List<PurgeCopy> pins = list.Where(IsPinned).ToList();

                if (pins.Count > 0)
                {
                    foreach (PurgeCopy copy in list)
                    {
                        if (pins.Contains(copy)) plan.Kept.Add(copy);
                        else plan.Purge.Add(copy);
                    }

                    continue;
                }

                PurgeCopy keeper = list.FirstOrDefault(c => c.Primary) ?? list[0];

                bool isUsed = used != null && used.Contains(key);
                foreach (PurgeCopy copy in list)
                {
                    if (isUsed && ReferenceEquals(copy, keeper)) plan.Kept.Add(copy);
                    else plan.Purge.Add(copy);
                }
            }

            return plan;
        }

        /// <summary>How many distinct versions <paramref name="copies"/> covers.</summary>
        public static int VersionCount(IEnumerable<PurgeCopy> copies)
        {
            return (copies ?? Enumerable.Empty<PurgeCopy>())
                .Where(c => c != null && !string.IsNullOrWhiteSpace(c.Key))
                .Select(c => c.Key)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
        }

        /// <summary>
        /// True when <paramref name="path"/> is <paramref name="folder"/> or inside it. Both are made
        /// absolute; case-insensitive (the folders BetterMods compares against are the game's own).
        /// False for a blank or unreadable path.
        /// </summary>
        public static bool IsUnder(string path, string folder)
        {
            string full = FullPathOrNull(path);
            string root = FullPathOrNull(folder);
            if (full == null || root == null) return false;

            return string.Equals(full, root, StringComparison.OrdinalIgnoreCase)
                   || full.StartsWith(root + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                   || full.StartsWith(root + System.IO.Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// True when <paramref name="path"/> is a Mods-folder location, the only kind purge counts and
        /// may remove (<see cref="PurgeCopy.InModsFolder"/>): strictly inside <paramref name="modsFolder"/>
        /// (the data folder's Mods folder, never the folder itself) and not inside <paramref name="gameInstall"/>.
        /// </summary>
        public static bool IsDeletableLocation(string path, string modsFolder, string gameInstall)
        {
            string full = FullPathOrNull(path);
            string mods = FullPathOrNull(modsFolder);
            if (full == null || mods == null) return false;
            if (string.Equals(full, mods, StringComparison.OrdinalIgnoreCase)) return false;
            if (!IsUnder(full, mods)) return false;

            return !IsUnder(full, gameInstall);
        }

        /// <summary>The file or folder name of a copy, for the confirm text.</summary>
        public static string FileName(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "?";

            try
            {
                string name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path.Trim()));
                return string.IsNullOrEmpty(name) ? path.Trim() : name;
            }
            catch (ArgumentException)
            {
                return path.Trim();
            }
        }

        // ---------------------------------------------------------------- stale disabled entries

        /// <summary>
        /// The <c>modid@version</c> keys of every listed copy that is still there after a purge:
        /// <paramref name="listed"/> holds each copy in the mod list (key, path) - every copy, the ones
        /// outside the Mods folder too, since the game still loads those - and a copy whose path is one
        /// of <paramref name="removedPaths"/> is gone. Paths are compared made absolute and exactly
        /// (both come from the same <c>ModContainer.SourcePath</c>); a copy with no readable path is
        /// never taken for gone. Keys trimmed, blanks skipped, each key once (case-insensitive).
        /// </summary>
        public static List<string> RemainingKeys(IEnumerable<KeyValuePair<string, string>> listed, IEnumerable<string> removedPaths)
        {
            HashSet<string> removed = new HashSet<string>(StringComparer.Ordinal);
            foreach (string path in removedPaths ?? Enumerable.Empty<string>())
            {
                string full = FullPathOrNull(path);
                if (full != null) removed.Add(full);
            }

            List<string> keys = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> copy in listed ?? Enumerable.Empty<KeyValuePair<string, string>>())
            {
                if (string.IsNullOrWhiteSpace(copy.Key)) continue;

                string full = FullPathOrNull(copy.Value);
                if (full != null && removed.Contains(full)) continue;

                string key = copy.Key.Trim();
                if (seen.Add(key)) keys.Add(key);
            }

            return keys;
        }

        /// <summary>
        /// The disabled-list keys a purge has made stale: each <c>modid@version</c> in
        /// <paramref name="deletedKeys"/> (the copies the purge really removed) of which no copy is left
        /// in <paramref name="remainingKeys"/> (<see cref="RemainingKeys"/>). A version with a copy still
        /// listed - a duplicate kept, a copy outside the Mods folder - keeps its key. Bare ids (no
        /// <c>@</c>) are never returned: <see cref="CleanAfterPurge"/> replaces those. Trimmed, compared
        /// case-insensitively (as a profile is applied); the set uses that comparer, each key spelled as
        /// first deleted. Never null.
        /// </summary>
        public static HashSet<string> StaleDisabledKeys(IEnumerable<string> deletedKeys, IEnumerable<string> remainingKeys)
        {
            HashSet<string> remaining = new HashSet<string>(
                (remainingKeys ?? Enumerable.Empty<string>()).Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()),
                StringComparer.OrdinalIgnoreCase);

            HashSet<string> stale = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in deletedKeys ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(key) || BareIdRules.IsBareId(key)) continue;

                string trimmed = key.Trim();
                if (!remaining.Contains(trimmed)) stale.Add(trimmed);
            }

            return stale;
        }

        /// <summary>
        /// <paramref name="list"/> without every entry that matches one of <paramref name="stale"/>
        /// (trimmed, case-insensitive, as a profile is applied); <paramref name="removed"/> counts the
        /// entries dropped (a key listed twice counts twice). Every other entry keeps its exact text and
        /// its place. A bare id is not touched here, also when <paramref name="stale"/> holds one - removing
        /// it would switch every copy ON; <see cref="CleanAfterPurge"/> replaces it by the keys of the copies
        /// that remain. Nothing is added. Never null; null input gives an empty list.
        /// </summary>
        public static List<string> RemoveKeys(IEnumerable<string> list, IEnumerable<string> stale, out int removed)
        {
            removed = 0;

            HashSet<string> drop = new HashSet<string>(
                (stale ?? Enumerable.Empty<string>()).Where(k => !string.IsNullOrWhiteSpace(k) && !BareIdRules.IsBareId(k)).Select(k => k.Trim()),
                StringComparer.OrdinalIgnoreCase);

            List<string> kept = new List<string>();
            foreach (string entry in list ?? Enumerable.Empty<string>())
            {
                if (drop.Count > 0 && !string.IsNullOrWhiteSpace(entry) && !BareIdRules.IsBareId(entry) && drop.Contains(entry.Trim()))
                {
                    removed++;
                    continue;
                }

                kept.Add(entry);
            }

            return kept;
        }

        /// <summary>
        /// One disabled list after "Purge unused versions" of <paramref name="modId"/>: the
        /// <paramref name="stale"/> keys removed (<see cref="RemoveKeys"/>), then every bare id of that mod
        /// - "every copy off", which the game's Mods screen can neither show nor clear - replaced by the
        /// <c>modid@version</c> key of each copy that is left (<paramref name="remainingKeys"/>, from
        /// <see cref="RemainingKeys"/>), so exactly those copies stay off. With no copy left the bare id is
        /// dropped, as it keeps nothing off - unless <paramref name="keepUnresolved"/> (a profile for another
        /// game version, whose install may load the mod from a folder this client cannot see). This is
        /// <see cref="BareIdRules.ReplaceBareIds"/> limited to the one mod: <paramref name="ignoreCase"/>
        /// false for the live setting and the baseline (the game's exact match), true for a stored profile.
        /// Every other mod's entries, bare or not, keep their text and place.
        /// <para>
        /// <paramref name="removed"/> counts the stale entries dropped; <paramref name="bareReplaced"/> lists
        /// the bare ids replaced or dropped, as found. Never null; null input gives an empty list.
        /// </para>
        /// </summary>
        public static List<string> CleanAfterPurge(
            IEnumerable<string> list, string modId, IEnumerable<string> stale, IEnumerable<string> remainingKeys,
            bool ignoreCase, bool keepUnresolved, out int removed, out List<string> bareReplaced)
        {
            List<string> cleaned = RemoveKeys(list, stale, out removed);

            if (string.IsNullOrWhiteSpace(modId))
            {
                bareReplaced = new List<string>();
                return cleaned;
            }

            return BareIdRules.ReplaceBareIds(cleaned, remainingKeys, ignoreCase, out bareReplaced, onlyModId: modId, keepUnmatched: keepUnresolved);
        }

        /// <summary>The <c>[BetterMods] Purge:</c> log line after the disabled lists were cleaned.</summary>
        public static string StaleCleanupLogText(string modId, PurgeKeyCleanup cleanup)
        {
            int live = cleanup?.LiveRemoved ?? 0;
            int bare = cleanup?.BareIdsReplaced ?? 0;
            int profiles = cleanup?.ProfilesChanged ?? 0;
            int other = cleanup?.OtherVersionProfilesChanged ?? 0;

            string changed = Tr.N(profiles, "{0} profile changed", "{0} profiles changed");
            string text = Tr.N(live, "removed {0} stale disabled entry from the game settings", "removed {0} stale disabled entries from the game settings")
                          + ", " + Tr.N(bare, "replaced {0} bare id by the remaining versions' keys", "replaced {0} bare ids by the remaining versions' keys") // tr: a bare id is a mod id without a version
                          + ", " + (other > 0
                              ? Tr.N(other, "{1} ({0} of them for another game version)", "{1} ({0} of them for another game version)", changed) // tr: {1} is "2 profiles changed"
                              : changed);
            return "[BetterMods] " + Tr.T("Purge: '{0}' - {1}", modId, text + ".");
        }

        /// <summary>
        /// What keeps each of <paramref name="kept"/>, one line: "1.3.7 - profile 'Main', the game's mod
        /// settings; 1.0.10 - loaded this session". <paramref name="reasons"/> as filled by
        /// <see cref="UsedKeys"/> (matched case-insensitively); a copy with no reason shows its version
        /// alone. Each version once. Empty for no copies.
        /// </summary>
        public static string KeptReasonsText(IEnumerable<PurgeCopy> kept, IDictionary<string, List<string>> reasons)
        {
            List<string> parts = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (PurgeCopy copy in kept ?? Enumerable.Empty<PurgeCopy>())
            {
                if (copy == null || !seen.Add(copy.Key ?? "")) continue;

                List<string> why = null;
                if (reasons != null && copy.Key != null)
                {
                    string match = reasons.Keys.FirstOrDefault(k => string.Equals(k, copy.Key, StringComparison.OrdinalIgnoreCase));
                    if (match != null) why = reasons[match];
                }

                parts.Add(why != null && why.Count > 0
                    ? VersionText(copy) + " - " + ModUpdateRules.DisplayLine(string.Join(", ", why), 200)
                    : VersionText(copy));
            }

            return string.Join("; ", parts);
        }

        /// <summary>The error toast when the stale disabled entries could not be removed or saved.</summary>
        public static string CleanupFailedToastText(string name) => Tr.T("Purge of {0}: the mod settings could not be updated", Name(name));

        // ---------------------------------------------------------------- texts

        /// <summary>The status line while something else is installing.</summary>
        public static string BusyText => Tr.T("Not purging while mods are being installed - try again when it finishes");

        /// <summary>The status line when there is nothing to remove.</summary>
        public static string NothingToPurgeText(string name) => Tr.T("No unused versions of {0}", Name(name));

        /// <summary>
        /// The title of every purge message that is not a question: nothing to purge, cannot purge,
        /// busy, the result.
        /// </summary>
        public static string MessageTitle => Tr.T("Purge unused versions");

        /// <summary>
        /// The message when there is nothing to remove: <see cref="NothingToPurgeText"/> and why.
        /// <paramref name="kept"/> is the plan's <see cref="PurgePlan.Kept"/> count: with nothing to
        /// purge, one copy per version installed in the Mods folder (copies elsewhere never count), each
        /// one used - an unused mod always has work (its copies go).
        /// </summary>
        public static string NothingToPurgeBody(string name, int kept)
        {
            return NothingToPurgeText(name) + ".\n\n" + NothingToPurgeReason(kept);
        }

        /// <summary>
        /// Why there is nothing to remove, one sentence (the info toast's second line). <paramref name="kept"/>
        /// as in <see cref="NothingToPurgeBody"/>. <paramref name="keptReasons"/> is
        /// <see cref="KeptReasonsText"/> for the kept copies: it says what uses each kept version, whether one
        /// version is kept or several. Null or blank gives the general sentence.
        /// </summary>
        public static string NothingToPurgeReason(int kept, string keptReasons = null)
        {
            if (kept <= 0) return Tr.T("No version of it is installed in the Mods folder.");

            string why = !string.IsNullOrWhiteSpace(keptReasons)
                ? keptReasons.Trim()
                : Tr.T("by a profile, the game's own mod settings, the copy this session loaded or the version the list shows"); // tr: after "is still used:"

            return kept == 1
                ? Tr.T("Its only installed version is still used: {0}.", why)
                : Tr.N(kept, "Each of its {0} installed versions is still used: {1}.", "Each of its {0} installed versions is still used: {1}.", why);
        }

        /// <summary>The second line of every purge error toast.</summary>
        public static string ToastDetail => Tr.T("Click for details");

        /// <summary>
        /// The error toast after a run that left copies behind: "Purge: 1 of 3 copies could not be removed".
        /// <paramref name="notRemoved"/> is clamped to 0..<paramref name="total"/> when a total is known (a
        /// total below 1 leaves the "of N" out).
        /// </summary>
        public static string ProblemToastText(int notRemoved, int total)
        {
            int left = Math.Max(0, notRemoved);
            if (total >= 1)
            {
                left = Math.Min(left, total);
                return Tr.N(total, "Purge: {1} of {0} copy could not be removed", "Purge: {1} of {0} copies could not be removed", left);
            }

            return Tr.N(left, "Purge: {0} copy could not be removed", "Purge: {0} copies could not be removed");
        }

        /// <summary>The error toast when a purge could not run at all (it threw, would not start, or the settings could not be read).</summary>
        public static string FailedToastText(string name) => Tr.T("Purge of {0} failed", Name(name));

        /// <summary>The confirm question's title.</summary>
        public static string ConfirmTitle(string name) => Tr.T("Purge unused versions of {0}?", Name(name));

        /// <summary>
        /// The confirm question's body, plain text (the caller escapes it for VTML): every copy that
        /// goes, with its file name, where it goes, and what stays - with what keeps it when
        /// <paramref name="keptReasons"/> (<see cref="KeptReasonsText"/>) is given.
        /// </summary>
        public static string ConfirmBody(string name, PurgePlan plan, bool recycle, string keptReasons = null)
        {
            if (plan == null) return "";

            HashSet<string> kept = new HashSet<string>(plan.Kept.Select(c => c.Key ?? ""), StringComparer.OrdinalIgnoreCase);
            List<string> lines = new List<string>
            {
                Tr.T("No profile or running game uses these copies of {0}:", Name(name)),
                ""
            };

            foreach (PurgeCopy copy in plan.Purge)
            {
                string extra = kept.Contains(copy.Key ?? "") ? " " + Tr.T("(extra copy)") : "";
                lines.Add("- " + VersionText(copy) + extra + ": " + ModUpdateRules.DisplayLine(FileName(copy.Path), 80));
            }

            lines.Add("");
            lines.Add(recycle
                ? Tr.T("They go to the Recycle Bin.")
                : Tr.T("They are deleted permanently. This cannot be undone."));

            if (plan.Kept.Count > 0)
            {
                lines.Add("");
                lines.Add(Tr.T("Kept: {0}", string.IsNullOrWhiteSpace(keptReasons) // tr: {0} lists versions
                    ? string.Join(", ", plan.Kept.Select(VersionText))
                    : keptReasons.Trim()));
            }

            lines.Add("");
            lines.Add(Tr.T("A copy that is in use (loaded this session) is left alone; restart the game and purge again."));
            return string.Join("\n", lines);
        }

        /// <summary>The confirm question's title when the plan removes every copy (<see cref="PurgePlan.RemovesEveryCopy"/>).</summary>
        public static string UninstallTitle(string name) => Tr.T("Uninstall {0}?", Name(name));

        /// <summary>The confirm button when the plan removes every copy.</summary>
        public static string UninstallButton => Tr.T("Uninstall"); // tr: button

        /// <summary>
        /// The confirm question's body, plain text (the caller escapes it for VTML), when the plan removes
        /// every Mods-folder copy (<see cref="PurgePlan.RemovesEveryCopy"/>): the mod is switched off
        /// everywhere, every copy that goes with its file name, where they go, that a world listing it offers
        /// it back, and the in-use note. <paramref name="otherCopies"/> counts the copies outside the Mods
        /// folder that purge ignores: with any, the mod is NOT uninstalled and the text says those stay.
        /// Empty for a null plan.
        /// </summary>
        public static string UninstallBody(string name, PurgePlan plan, bool recycle, int otherCopies = 0)
        {
            if (plan == null) return "";

            int n = plan.Purge.Count;
            string removes;
            if (otherCopies > 0)
            {
                string elsewhere = Tr.N(otherCopies, "{0} copy elsewhere stays untouched", "{0} copies elsewhere stay untouched");
                removes = n == 1
                    ? Tr.T("This removes its only copy in the Mods folder; {0}:", elsewhere)
                    : Tr.N(n, "This removes all {0} copies in the Mods folder; {1}:", "This removes all {0} copies in the Mods folder; {1}:", elsewhere);
            }
            else
            {
                removes = n == 1
                    ? Tr.T("This removes its only installed copy - the mod will be uninstalled:")
                    : Tr.N(n, "This removes all {0} installed copies - the mod will be uninstalled:", "This removes all {0} installed copies - the mod will be uninstalled:");
            }

            List<string> lines = new List<string>
            {
                Tr.T("{0} is switched off in every profile and in the game's mod settings.", Name(name)) + " " + removes,
                ""
            };

            foreach (PurgeCopy copy in plan.Purge)
            {
                lines.Add("- " + VersionText(copy) + ": " + ModUpdateRules.DisplayLine(FileName(copy.Path), 80));
            }

            lines.Add("");
            lines.Add(recycle
                ? Tr.T("They go to the Recycle Bin.")
                : Tr.T("They are deleted permanently. This cannot be undone."));
            lines.Add("");
            lines.Add(Tr.T("A world that lists it offers to download it again when it starts."));
            lines.Add("");
            lines.Add(Tr.T("A copy that is in use (loaded this session) is left alone; restart the game and purge again."));
            return string.Join("\n", lines);
        }

        /// <summary>The question asked when the Recycle Bin turned out not to be available.</summary>
        public static string PermanentFallbackBody(string name, IEnumerable<PurgeCopy> copies)
        {
            List<string> lines = new List<string>
            {
                Tr.T("The Recycle Bin could not be used, so nothing of {0} was removed. Delete these copies permanently instead?", Name(name)),
                ""
            };

            foreach (PurgeCopy copy in copies ?? Enumerable.Empty<PurgeCopy>())
            {
                if (copy != null) lines.Add("- " + VersionText(copy) + ": " + ModUpdateRules.DisplayLine(FileName(copy.Path), 80));
            }

            lines.Add("");
            lines.Add(Tr.T("This cannot be undone."));
            return string.Join("\n", lines);
        }

        /// <summary>
        /// The status line after a purge: "Purged 2 versions of X; 1 in use - restart and retry".
        /// <paramref name="removedVersions"/> whole versions gone, <paramref name="extraCopies"/> extra
        /// copies of a version that stays, <paramref name="inUse"/> copies left because a file was open,
        /// <paramref name="failed"/> copies that could not be removed for another reason.
        /// </summary>
        public static string SummaryText(string name, int removedVersions, int extraCopies, int inUse, int failed)
        {
            List<string> parts = new List<string>();

            if (removedVersions > 0 || extraCopies > 0)
            {
                parts.Add(extraCopies <= 0
                    ? Tr.N(removedVersions, "Purged {0} version of {1}", "Purged {0} versions of {1}", Name(name))
                    : removedVersions <= 0
                        ? Tr.N(extraCopies, "Purged {0} extra copy of {1}", "Purged {0} extra copies of {1}", Name(name))
                        : Tr.T("Purged {0} and {1} of {2}", // tr: "2 versions", "1 extra copy", mod name
                            Tr.N(removedVersions, "{0} version", "{0} versions"),
                            Tr.N(extraCopies, "{0} extra copy", "{0} extra copies"),
                            Name(name)));
            }
            else
            {
                parts.Add(Tr.T("Purged nothing of {0}", Name(name)));
            }

            if (inUse > 0) parts.Add(Tr.N(inUse, "{0} in use - restart and retry", "{0} in use - restart and retry")); // tr: {0} counts copies
            if (failed > 0) parts.Add(Tr.N(failed, "{0} copy could not be removed (see the log)", "{0} copies could not be removed (see the log)"));

            return string.Join("; ", parts);
        }

        private static string Name(string name)
        {
            string shown = ModUpdateRules.DisplayLine(name, 60);
            return string.IsNullOrEmpty(shown) ? Tr.T("this mod") : shown;
        }

        private static string VersionText(PurgeCopy copy)
        {
            string version = ModUpdateRules.DisplayLine(copy?.Version, 40);
            return string.IsNullOrEmpty(version) ? "--" : version;
        }

        internal static string FullPathOrNull(string path)
        {
            try
            {
                return string.IsNullOrWhiteSpace(path) ? null : System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path.Trim()));
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
