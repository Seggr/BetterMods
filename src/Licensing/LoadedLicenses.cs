using System;
using System.Collections.Generic;

namespace BetterMods.Licensing
{
    /// <summary>A mod this world runs, as far as its license is concerned.</summary>
    internal sealed class LoadedMod
    {
        public string ModId;
        public string Version = "";
        public string Path;

        /// <summary>It has no <c>modinfo.json</c> of its own, so it cannot declare a license: a loose file, or part of the game.</summary>
        public bool CannotDeclare;
    }

    /// <summary>
    /// The licenses of the mods a world was loaded with, read once when it starts. The files may be updated,
    /// switched or deleted while the world runs, and what runs is still what was loaded. Only the license is
    /// kept: whether it was accepted is looked up each time. Pure, and does not change once made.
    /// </summary>
    internal sealed class LoadedLicenses
    {
        private readonly Dictionary<string, LicenseInfo> byModId = new Dictionary<string, LicenseInfo>(StringComparer.OrdinalIgnoreCase);

        /// <param name="mods">The loaded mods.</param>
        /// <param name="inspect">Reads the license of a zip or folder; null when there is nothing at that path.</param>
        public LoadedLicenses(IEnumerable<LoadedMod> mods, Func<string, LicenseInfo> inspect)
        {
            foreach (LoadedMod mod in mods)
            {
                if (!string.IsNullOrEmpty(mod.ModId)) byModId.TryAdd(mod.ModId, Read(mod, inspect));
            }
        }

        public IEnumerable<LicenseInfo> All => byModId.Values;

        public bool TryGet(string modId, out LicenseInfo info)
        {
            info = null;
            return modId != null && byModId.TryGetValue(modId, out info);
        }

        private static LicenseInfo Read(LoadedMod mod, Func<string, LicenseInfo> inspect)
        {
            LicenseInfo info = mod.CannotDeclare ? null : inspect(mod.Path);
            if (info != null && string.Equals(info.ModId, mod.ModId, StringComparison.OrdinalIgnoreCase)) return info;

            // The mod runs, so not finding it says nothing about its license.
            return new LicenseInfo
            {
                Path = mod.Path,
                ModId = mod.ModId,
                Version = mod.Version,
                Name = mod.ModId,
                Problem = mod.CannotDeclare ? null : info?.Problem ?? "its file is no longer there"
            };
        }
    }
}
