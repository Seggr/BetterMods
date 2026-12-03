using System;
using System.Collections.Generic;

namespace BetterMods.Profiles
{
    /// <summary>
    /// The decision behind <see cref="LoadedModVersions"/>: which version of each mod this process
    /// holds, and whether a selection conflicts with it. Pure - no game types.
    /// </summary>
    public sealed class ResidentVersionTable
    {
        private readonly Dictionary<string, string> versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Records a resident version. The FIRST one wins, because that is the assembly no later load
        /// can displace. A blank id or version is unknown and is never recorded. True when stored.
        /// </summary>
        public bool Record(string modId, string version)
        {
            if (string.IsNullOrWhiteSpace(modId) || string.IsNullOrWhiteSpace(version)) return false;

            return versions.TryAdd(modId.Trim(), version.Trim());
        }

        /// <summary>The resident version, or null when nothing is known to be resident.</summary>
        public string VersionOf(string modId)
        {
            return !string.IsNullOrWhiteSpace(modId) && versions.TryGetValue(modId.Trim(), out string version) ? version : null;
        }

        /// <summary>
        /// True only when the mod is on, its resident version is known, and a different version is
        /// selected. Off loads nothing, and the resident version loads again without a restart.
        /// </summary>
        public bool NeedsRestart(string modId, bool enabled, string selectedVersion)
        {
            if (!enabled || string.IsNullOrWhiteSpace(selectedVersion)) return false;

            string resident = VersionOf(modId);
            return resident != null && !SameVersion(resident, selectedVersion);
        }

        /// <summary>The one test for "the same version": case and outer spaces do not count. Null is never the same.</summary>
        public static bool SameVersion(string a, string b)
        {
            return a != null && b != null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }
}
