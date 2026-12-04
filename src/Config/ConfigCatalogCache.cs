using System;
using System.Collections.Generic;
using Vintagestory.Common;

namespace BetterMods.Config
{
    /// <summary>
    /// The session's <see cref="ConfigCatalog"/>, rebuilt only when what it was built from changed.
    /// <para>
    /// Building a catalog opens every installed zip to look for a config declaration, so it must not
    /// run on every rebuild of a mod list (a tab switch, a toggle, a filter keystroke). Both surfaces
    /// call <see cref="Refresh"/> once per list rebuild instead; it compares two cheap things against
    /// the last build: the mod containers by reference (<c>ScreenManager.loadMods()</c> - "Reload
    /// Mods", an install - makes new ones) and the file listing of <c>ModConfig</c> (a mod writes its
    /// config the first time a world loads it). Either differing means a new catalog.
    /// </para>
    /// <para>Main thread only. Never throws.</para>
    /// </summary>
    public static class ConfigCatalogCache
    {
        private static ConfigCatalog catalog;
        private static List<ModContainer> builtFromMods = new List<ModContainer>();
        private static List<string> builtFromFiles = new List<string>();

        /// <summary>The last catalog built, or null before the first <see cref="Refresh"/>.</summary>
        public static ConfigCatalog Current => catalog;

        /// <summary>
        /// The catalog for <paramref name="installedMods"/>, rebuilt when the mods or the config files
        /// changed since the last call. Never null, never throws.
        /// </summary>
        public static ConfigCatalog Refresh(IEnumerable<ModContainer> installedMods)
        {
            try
            {
                List<ModContainer> mods = installedMods != null ? new List<ModContainer>(installedMods) : new List<ModContainer>();
                List<string> files = ConfigDiscovery.FindConfigFiles(ConfigCatalog.FindModConfigDirectory(), null);

                if (catalog != null && SameMods(mods, builtFromMods) && SameFiles(files, builtFromFiles)) return catalog;

                catalog = ConfigCatalog.Build(mods);
                builtFromMods = mods;
                builtFromFiles = files;
                return catalog;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Config editor: could not refresh the config list: " + Escape(e.Message));
                return catalog ?? ConfigCatalog.Build(null);
            }
        }

        /// <summary>Forgets the catalog, so the next <see cref="Refresh"/> builds a new one.</summary>
        public static void Invalidate()
        {
            catalog = null;
            builtFromMods = new List<ModContainer>();
            builtFromFiles = new List<string>();
        }

        /// <summary>The config files of <paramref name="modId"/> in the current catalog, or null when it has none.</summary>
        public static ConfigFileGroup GroupFor(string modId)
        {
            if (string.IsNullOrEmpty(modId) || catalog?.Groups == null) return null;

            foreach (ConfigFileGroup group in catalog.Groups)
            {
                if (group != null && !group.IsOther && group.Files.Count > 0 && string.Equals(group.ModId, modId, StringComparison.OrdinalIgnoreCase)) return group;
            }

            return null;
        }

        /// <summary>The "Other configs" group of the current catalog (files no mod claims), or null when there are none.</summary>
        public static ConfigFileGroup OtherGroup
        {
            get
            {
                if (catalog?.Groups == null) return null;

                foreach (ConfigFileGroup group in catalog.Groups)
                {
                    if (group != null && group.IsOther && group.Files.Count > 0) return group;
                }

                return null;
            }
        }

        private static bool SameMods(List<ModContainer> a, List<ModContainer> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (!ReferenceEquals(a[i], b[i])) return false;
            }

            return true;
        }

        private static bool SameFiles(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.OrdinalIgnoreCase)) return false;
            }

            return true;
        }

        private static string Escape(string text) => (text ?? "").Replace("{", "{{").Replace("}", "}}");
    }
}
