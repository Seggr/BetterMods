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
        /// </summary>
        public static List<string> ReplaceBareIds(
            IEnumerable<string> entries, IEnumerable<string> installedKeys, bool ignoreCase, out List<string> replaced)
        {
            replaced = new List<string>();
            List<string> source = new List<string>(entries ?? Enumerable.Empty<string>());
            if (!source.Any(IsBareId)) return source;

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
                if (!IsBareId(entry))
                {
                    result.Add(entry);
                    continue;
                }

                replaced.Add(entry);
                string modId = Normal(entry, ignoreCase);

                foreach (string key in installed)
                {
                    if (!comparer.Equals(ModIdOf(key), modId)) continue;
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
