using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterMods.Profiles
{
    /// <summary>
    /// Bare mod ids (<c>"modid"</c>, no <c>@version</c>) in a disabled-mods list. Pure - plain strings
    /// in, new lists out, never changes its input.
    /// <para>
    /// <c>ModLoader.DisableMods</c> honours a bare id as "every installed copy is off" (1.22.7
    /// ModLoader.cs:325), but the game's own Mods screen only ever reads and writes
    /// <c>"modid@version"</c> (<c>GuiScreenMods.SwitchModStatus</c>), so a bare id can be neither seen
    /// nor cleared there - for BetterMods itself that is a lockout, because BetterMods is not running
    /// to clear it. Older BetterMods wrote one next to the per-version keys whenever a mod was switched
    /// off; this one never writes one, still READS one wherever it decides what the game loads, and
    /// replaces the ones it finds (<see cref="ReplaceBareIds"/>) by the keys of the copies installed.
    /// </para>
    /// </summary>
    public static class BareIdRules
    {
        /// <summary>A non-blank entry with no <c>@</c>: the game reads it as "every copy of this mod is off".</summary>
        public static bool IsBareId(string entry)
        {
            return !string.IsNullOrWhiteSpace(entry) && entry.IndexOf('@') < 0;
        }

        /// <summary>
        /// <paramref name="entries"/> with every bare id replaced by the <c>"modid@version"</c> key of
        /// each copy of that mod in <paramref name="installedKeys"/>: the same copies stay off, now in
        /// the form the game's Mods screen can show and switch. A bare id with no installed copy is
        /// dropped - it keeps nothing off. A key already in the list is not added twice. Every other
        /// entry keeps its text and its place; the keys take the bare id's place.
        /// <para>
        /// <paramref name="ignoreCase"/> false is the game's own match (exact and ordinal, nothing
        /// trimmed): for the live setting and the baseline, where a bare id in another case keeps
        /// nothing off and is dropped. True is <c>ProfileStore</c>'s profile match (trimmed,
        /// case-insensitive), for stored profiles.
        /// </para>
        /// <para>
        /// <paramref name="replaced"/> lists the bare ids replaced or dropped, as found; empty when
        /// there were none (the result then equals the input). Blank installed keys, and installed
        /// "keys" without an <c>@</c>, are ignored. Never throws for null input.
        /// </para>
        /// <para>
        /// <paramref name="onlyModId"/>, when given, limits the work to the bare ids of that one mod
        /// (matched trimmed and case-insensitively, so a mis-cased one is handled too; the replacement
        /// itself still follows <paramref name="ignoreCase"/>); every other bare id keeps its text and
        /// place and is not listed in <paramref name="replaced"/>. "Purge unused versions" uses it.
        /// </para>
        /// <para>
        /// <paramref name="keepUnmatched"/> true keeps a bare id with no copy in
        /// <paramref name="installedKeys"/> as it is (not listed in <paramref name="replaced"/>) instead
        /// of dropping it - for a list whose installed copies this client cannot see completely (a
        /// profile for another game version: that install may load the mod from a folder of its own),
        /// where dropping it could switch a copy on.
        /// </para>
        /// </summary>
        public static List<string> ReplaceBareIds(
            IEnumerable<string> entries, IEnumerable<string> installedKeys, bool ignoreCase, out List<string> replaced,
            string onlyModId = null, bool keepUnmatched = false)
        {
            replaced = new List<string>();
            List<string> source = new List<string>(entries ?? Enumerable.Empty<string>());
            if (!source.Any(IsBareId)) return source;

            string only = string.IsNullOrWhiteSpace(onlyModId) ? null : onlyModId.Trim();
            StringComparer comparer = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            List<string> installed = (installedKeys ?? Enumerable.Empty<string>())
                .Where(key => !string.IsNullOrWhiteSpace(key) && key.IndexOf('@') > 0)
                .Select(key => ignoreCase ? key.Trim() : key)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            HashSet<string> present = new HashSet<string>(source.Where(e => e != null).Select(e => Normal(e, ignoreCase)), comparer);
            List<string> result = new List<string>();

            foreach (string entry in source)
            {
                if (!IsBareId(entry) || (only != null && !string.Equals(entry.Trim(), only, StringComparison.OrdinalIgnoreCase)))
                {
                    result.Add(entry);
                    continue;
                }

                string modId = Normal(entry, ignoreCase);
                List<string> copies = installed.Where(key => comparer.Equals(ModIdOf(key), modId)).ToList();

                if (copies.Count == 0 && keepUnmatched)
                {
                    result.Add(entry);
                    continue;
                }

                replaced.Add(entry);
                foreach (string key in copies)
                {
                    if (present.Add(key)) result.Add(key);
                }
            }

            return result;
        }

        /// <summary>
        /// <paramref name="live"/> without the bare ids that somebody else's change made stale. A key
        /// <c>"modid@version"</c> that is in <paramref name="baseline"/> (what BetterMods last wrote) and
        /// no longer in <paramref name="live"/> means something else switched that copy on - the game's
        /// Mods screen, or the mod DB installing it - and a bare <c>modid</c> beside it would keep every
        /// copy off while each screen shows it on. Keys compare trimmed and case-insensitively, as
        /// <c>ProfileStore</c>'s reconciliation does; a bare id is matched exactly, as the game does
        /// (one in another case keeps nothing off and is left for <see cref="ReplaceBareIds"/>).
        /// <para>
        /// <paramref name="dropped"/> lists the bare ids removed, as found. A null
        /// <paramref name="baseline"/> (none recorded yet) changes nothing. Never throws for null input.
        /// </para>
        /// </summary>
        public static List<string> DropStaleBareIds(IEnumerable<string> live, IEnumerable<string> baseline, out List<string> dropped)
        {
            dropped = new List<string>();
            List<string> result = new List<string>(live ?? Enumerable.Empty<string>());
            if (baseline == null || !result.Any(IsBareId)) return result;

            HashSet<string> now = new HashSet<string>(
                result.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Trim()), StringComparer.OrdinalIgnoreCase);

            HashSet<string> switchedOn = new HashSet<string>(StringComparer.Ordinal);
            foreach (string entry in baseline)
            {
                if (string.IsNullOrWhiteSpace(entry) || IsBareId(entry)) continue;

                string key = entry.Trim();
                if (now.Contains(key)) continue;

                string modId = ModIdOf(key);
                if (!string.IsNullOrEmpty(modId)) switchedOn.Add(modId);
            }

            if (switchedOn.Count == 0) return result;

            List<string> kept = new List<string>();
            foreach (string entry in result)
            {
                if (IsBareId(entry) && switchedOn.Contains(entry)) dropped.Add(entry);
                else kept.Add(entry);
            }

            return kept;
        }

        // ---------------------------------------------------------------- reading a disabled list

        // Which version a disabled list gives a mod. ModGrouping.Resolve (the rows) and
        // VersionPurgeRules (which versions "Purge unused versions" must keep) both decide it with these
        // three, so the two cannot drift apart. They live here, with the bare-id rule they start from,
        // because this file is linked into the tests and ModGrouping (game types) is not.

        /// <summary>
        /// True when <paramref name="disabled"/> holds the bare <paramref name="modId"/>: the game then
        /// keeps every installed copy off. Membership is <paramref name="disabled"/>'s own comparer
        /// (both callers use a case-insensitive set). False for a blank id or a null set.
        /// </summary>
        public static bool MeansAllOff(ISet<string> disabled, string modId)
        {
            return !string.IsNullOrEmpty(modId) && disabled != null && disabled.Contains(modId);
        }

        /// <summary>
        /// The indexes into <paramref name="keysNewestFirst"/> of the versions a disabled list leaves
        /// switched on, newest first: not disabled (<paramref name="isDisabled"/>) and not blocked
        /// (<paramref name="blocked"/>, alongside the keys; null or short means not blocked - the game
        /// refuses to switch a blocked release on). Empty when <paramref name="allOff"/>
        /// (<see cref="MeansAllOff"/>) or there are no keys. The first entry is the version the mod
        /// uses; more than one is a list that needs normalising to the newest.
        /// </summary>
        public static List<int> EnabledVersions(
            IReadOnlyList<string> keysNewestFirst, IReadOnlyList<bool> blocked, bool allOff, Func<string, bool> isDisabled)
        {
            List<int> enabled = new List<int>();
            if (allOff || keysNewestFirst == null) return enabled;

            for (int i = 0; i < keysNewestFirst.Count; i++)
            {
                if (isDisabled != null && isDisabled(keysNewestFirst[i] ?? "")) continue;
                if (IsBlockedAt(blocked, i)) continue;

                enabled.Add(i);
            }

            return enabled;
        }

        /// <summary>
        /// The version a switched-off mod shows, and so the one switching it on would use: the
        /// <paramref name="remembered"/> key when it is among <paramref name="keysNewestFirst"/>
        /// (case-insensitive; even a blocked one), else the newest not blocked, else the newest.
        /// An index into <paramref name="keysNewestFirst"/>; 0 when there are no keys.
        /// </summary>
        public static int SwitchedOffVersion(IReadOnlyList<string> keysNewestFirst, IReadOnlyList<bool> blocked, string remembered)
        {
            if (keysNewestFirst == null) return 0;

            if (remembered != null)
            {
                for (int i = 0; i < keysNewestFirst.Count; i++)
                {
                    if (string.Equals(keysNewestFirst[i], remembered, StringComparison.OrdinalIgnoreCase)) return i;
                }
            }

            for (int i = 0; i < keysNewestFirst.Count; i++)
            {
                if (!IsBlockedAt(blocked, i)) return i;
            }

            return 0;
        }

        private static bool IsBlockedAt(IReadOnlyList<bool> blocked, int index)
        {
            return blocked != null && index < blocked.Count && blocked[index];
        }

        /// <summary>The mod id half of <c>"modid@version"</c>; the whole text when there is no <c>@</c>.</summary>
        private static string ModIdOf(string key)
        {
            int at = key.IndexOf('@');
            return at < 0 ? key : key.Substring(0, at);
        }

        private static string Normal(string entry, bool ignoreCase)
        {
            return ignoreCase ? entry.Trim() : entry;
        }
    }
}
