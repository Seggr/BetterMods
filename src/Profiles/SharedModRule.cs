using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterMods.Profiles
{
    /// <summary>
    /// The one rule for BetterMods' own entries: which version is selected and whether it is on is a
    /// single setting shared by every profile, and the LIVE <c>ClientSettings.DisabledMods</c> holds it.
    /// Pure - plain strings in, new lists out, never changes its input.
    /// <para>
    /// Profiles do not choose anything about BetterMods, but every stored profile still carries a
    /// verbatim copy of the live entries (<see cref="Project"/>). An older BetterMods reads those
    /// entries as that profile's own choice, and with none in it, its Apply Profile would switch
    /// every installed copy on and the newest would win - undoing a rollback.
    /// </para>
    /// <para>
    /// <c>ProfileStore</c> applies this wherever it reads or writes those entries. Nothing else may
    /// decide anything about them.
    /// </para>
    /// </summary>
    public static class SharedModRule
    {
        /// <summary>The mod id from modinfo.json. <c>BetterModsModSystem.ModId</c> is this constant.</summary>
        public const string ModId = "bettermods";

        public static bool IsShared(string modId)
        {
            return string.Equals(modId?.Trim(), ModId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// True for the bare id and for <c>id@version</c>, whatever the version. A bare id is only ever
        /// READ (the game still honours one: every copy off); nothing in BetterMods writes one any more.
        /// </summary>
        public static bool IsSharedEntry(string entry)
        {
            if (string.IsNullOrWhiteSpace(entry)) return false;

            int at = entry.IndexOf('@');
            return IsShared(at < 0 ? entry : entry.Substring(0, at));
        }

        /// <summary>
        /// <paramref name="entries"/> with its shared entries replaced by those in
        /// <paramref name="live"/>. Every other entry keeps its text and its place. The live entries are
        /// copied verbatim (the game matches them exactly), so projecting twice changes nothing.
        /// </summary>
        public static List<string> Project(IEnumerable<string> entries, IEnumerable<string> live)
        {
            List<string> result = new List<string>();
            foreach (string entry in entries ?? Enumerable.Empty<string>())
            {
                if (!IsSharedEntry(entry)) result.Add(entry);
            }

            result.AddRange(SharedEntries(live).Distinct(StringComparer.Ordinal));
            return result;
        }

        /// <summary>Both lists hold the same shared entries, in any order. The rest is not compared.</summary>
        public static bool InStep(IEnumerable<string> a, IEnumerable<string> b)
        {
            return new HashSet<string>(SharedEntries(a), StringComparer.Ordinal).SetEquals(SharedEntries(b));
        }

        /// <summary>
        /// Whether the game leaves <paramref name="key"/> out: <paramref name="live"/> holds exactly that
        /// key, or exactly its bare id. This is <c>ModLoader.DisableMods</c>' own test (1.22.7
        /// ModLoader.cs:324-325, a default <c>HashSet&lt;string&gt;</c>): case counts and nothing is
        /// trimmed. <see cref="IsSharedEntry"/> is wider on purpose - it says whose entry it is, not
        /// whether the game honours it.
        /// </summary>
        public static bool IsDisabled(IEnumerable<string> live, string key)
        {
            if (live == null || key == null) return false;

            int at = key.IndexOf('@');
            string id = at < 0 ? key : key.Substring(0, at);
            return live.Any(entry => string.Equals(entry, key, StringComparison.Ordinal) || string.Equals(entry, id, StringComparison.Ordinal));
        }

        /// <summary>
        /// The key the game would load: the first of <paramref name="keysNewestFirst"/> that is not
        /// disabled (with several enabled it loads the newest), or null when the mod is off. See
        /// <see cref="IsDisabled"/> for the matching.
        /// </summary>
        public static string SelectedKey(IEnumerable<string> live, IEnumerable<string> keysNewestFirst)
        {
            return (keysNewestFirst ?? Enumerable.Empty<string>())
                .FirstOrDefault(key => IsSharedEntry(key) && !IsDisabled(live, key));
        }

        /// <summary>
        /// The live list after the player chose <paramref name="enabledKey"/> (null for off) among
        /// <paramref name="versionKeys"/>. Same on-disk form as any other mod: on leaves that one key
        /// enabled, off disables every key. A bare <c>bettermods</c> is never written - the game's own
        /// Mods screen can neither show nor clear one, so after a restart nothing could switch
        /// BetterMods back on - and any bare id already there is cleared either way: the keys written
        /// say everything. Keys are written exactly as given, replacing any entry that differs from
        /// one only in case or padding. Entries for versions not in <paramref name="versionKeys"/>, and
        /// every other mod's, are left alone.
        /// <para>
        /// Off with no version key to disable returns <paramref name="live"/> unchanged (a copy): there
        /// is nothing to write, and dropping a bare id there would switch BetterMods on. The caller
        /// refuses that case (<c>ProfileStore.SetSharedSelection</c>).
        /// </para>
        /// </summary>
        public static List<string> Select(IEnumerable<string> live, IEnumerable<string> versionKeys, string enabledKey)
        {
            string enabled = string.IsNullOrWhiteSpace(enabledKey) ? null : enabledKey;

            // Exact, like the game: a key in another case is another copy, and has to go off too.
            // A bare id among the keys is not a version and is never written back.
            List<string> off = (versionKeys ?? Enumerable.Empty<string>())
                .Where(key => IsSharedEntry(key) && key.IndexOf('@') >= 0 && !string.Equals(key, enabled, StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (enabled == null && off.Count == 0) return new List<string>(live ?? Enumerable.Empty<string>());

            List<string> result = (live ?? Enumerable.Empty<string>())
                .Where(entry => !IsSharedEntry(entry)
                                || !(Alike(entry, ModId) || Alike(entry, enabled) || off.Any(key => Alike(entry, key))))
                .ToList();

            result.AddRange(off);
            return result;
        }

        /// <summary>
        /// The live list after <paramref name="newKey"/> was installed: selected when the mod was on (or
        /// <paramref name="enable"/> asks for it), otherwise disabled like the rest, so it stays off.
        /// <para>
        /// <paramref name="existingKeys"/> is every copy that was installed BEFORE, which includes
        /// <paramref name="newKey"/> only when that version already was. On or off is decided from them
        /// and the untouched live list. With no copy to judge by, any BetterMods entry at all may be
        /// what an "off" left behind, so it stays off; with none, nothing says off and it is on.
        /// </para>
        /// </summary>
        public static List<string> Install(
            IEnumerable<string> live, IEnumerable<string> existingKeys, string newKey, bool enable, out bool on)
        {
            List<string> before = new List<string>(live ?? Enumerable.Empty<string>());
            List<string> existing = (existingKeys ?? Enumerable.Empty<string>()).Where(IsSharedEntry).ToList();

            on = enable || (existing.Count > 0 ? SelectedKey(before, existing) != null : !before.Any(IsSharedEntry));
            if (string.IsNullOrWhiteSpace(newKey)) return before;

            if (on) return Select(before, existing.Append(newKey), newKey);

            // Exact, like the game: an entry that only looks like this key does not disable it.
            if (!before.Contains(newKey, StringComparer.Ordinal)) before.Add(newKey);
            return before;
        }

        /// <summary>
        /// The live list for installing <paramref name="newKey"/> without changing any choice: that key
        /// is disabled, so it is not selected just for being the newest. When a copy in
        /// <paramref name="existingKeys"/> already has exactly that key, the list already says whether
        /// that version is wanted, and it stays as it is.
        /// </summary>
        public static List<string> InstallOnly(IEnumerable<string> live, IEnumerable<string> existingKeys, string newKey)
        {
            List<string> result = new List<string>(live ?? Enumerable.Empty<string>());
            if (string.IsNullOrWhiteSpace(newKey)) return result;
            if ((existingKeys ?? Enumerable.Empty<string>()).Contains(newKey, StringComparer.Ordinal)) return result;

            if (!result.Contains(newKey, StringComparer.Ordinal)) result.Add(newKey);
            return result;
        }

        private static IEnumerable<string> SharedEntries(IEnumerable<string> entries)
        {
            return (entries ?? Enumerable.Empty<string>()).Where(IsSharedEntry);
        }

        /// <summary>The same but for case and padding: what <see cref="Select"/> tidies up, never what the game matches.</summary>
        private static bool Alike(string a, string b)
        {
            return a != null && b != null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }
}
