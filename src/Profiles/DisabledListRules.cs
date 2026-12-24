using System;
using System.Collections.Generic;

namespace BetterMods.Profiles
{
    /// <summary>Writes the choice of a mod's version into a disabled-mods list. Pure.</summary>
    public static class DisabledListRules
    {
        /// <summary>
        /// Every key off except <paramref name="enabledKey"/> (all of them when the mod is off). Never writes
        /// a bare id, and clears one an older BetterMods left.
        /// <para>
        /// <paramref name="keyMatch"/> decides which keys are the same. The game's own match is exact: of two
        /// installed copies whose ids differ only in case, each needs its own entry to be off. Ignoring case
        /// keeps one entry, the last.
        /// </para>
        /// </summary>
        public static void ApplyGroup(List<string> disabled, IEnumerable<string> allVersionKeys, string enabledKey, StringComparison keyMatch)
        {
            string enabled = string.IsNullOrWhiteSpace(enabledKey) ? null : enabledKey.Trim();
            string modId = null;

            foreach (string key in allVersionKeys)
            {
                if (string.IsNullOrWhiteSpace(key) || BareIdRules.IsBareId(key)) continue;

                string entry = key.Trim();
                int at = entry.IndexOf('@');
                modId ??= at > 0 ? entry.Substring(0, at) : entry;

                disabled.RemoveAll(e => string.Equals(e, entry, keyMatch));
                if (!string.Equals(entry, enabled, keyMatch)) disabled.Add(entry);
            }

            if (!string.IsNullOrEmpty(modId))
            {
                disabled.RemoveAll(e => string.Equals(e?.Trim(), modId, StringComparison.OrdinalIgnoreCase));
            }
        }

        /// <summary>Whether the game keeps every key off except <paramref name="enabledKey"/>: exact, as it matches.</summary>
        public static bool IsApplied(List<string> disabled, List<string> allVersionKeys, string enabledKey)
        {
            return allVersionKeys.TrueForAll(key => key == enabledKey || disabled.Contains(key));
        }
    }
}
