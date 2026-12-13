using System;
using System.Collections.Generic;
using BetterMods.Profiles;
using Vintagestory.API.Client;
using Vintagestory.Client;
using Vintagestory.Common;

namespace BetterMods.Config
{
    /// <summary>
    /// A list of the Settings window's mod tabs (<see cref="ModSettingsTabRules"/>), rebuilt only when the
    /// config catalog or the <c>ModConfig</c> sub-folders changed. The game edge: one per Settings window
    /// (<c>Gui\ModSettingsTabs</c>) and one for the public settings API (<c>Api\SettingsTabsApi</c>).
    /// Main thread only.
    /// </summary>
    internal sealed class ModSettingsTabSource
    {
        private ConfigCatalog builtFrom;
        private List<string> builtFromFolders = new List<string>();

        /// <summary>The tabs, sorted (<see cref="ModSettingsTabRules.Build"/>). Empty before the first <see cref="Refresh"/>.</summary>
        public List<ModSettingsTab> Tabs { get; private set; } = new List<ModSettingsTab>();

        /// <summary>The installed mods: in game (<paramref name="ingameApi"/> set) the client API's, in the main menu the menu's list.</summary>
        public static List<ModContainer> InstalledMods(ICoreClientAPI ingameApi)
        {
            return ingameApi != null
                ? InstalledModScanner.Scan(ingameApi)
                : InstalledModScanner.MenuMods(ClientProgram.screenManager, out bool _);
        }

        /// <summary>
        /// Rebuilds <see cref="Tabs"/> when the catalog of <paramref name="mods"/> or the <c>ModConfig</c>
        /// sub-folders changed; true when it did. Discovery warnings go to <paramref name="log"/> on a rebuild.
        /// </summary>
        public bool Refresh(List<ModContainer> mods, Action<string> log)
        {
            ConfigCatalog catalog = ConfigCatalogCache.Refresh(mods);
            List<string> warnings = new List<string>();
            List<string> folders = ConfigDiscovery.FindFolderConfigFiles(catalog.ModConfigDirectory, warnings);

            if (ReferenceEquals(catalog, builtFrom) && SameFiles(folders, builtFromFolders)) return false;

            foreach (string warning in warnings) log?.Invoke(warning);

            Tabs = ModSettingsTabRules.Build(catalog.Groups, catalog.Mods, folders);
            builtFrom = catalog;
            builtFromFolders = folders;
            return true;
        }

        /// <summary>The tab of <paramref name="modId"/> (case-insensitive), or null.</summary>
        public ModSettingsTab Find(string modId)
        {
            if (string.IsNullOrEmpty(modId)) return null;
            foreach (ModSettingsTab tab in Tabs)
            {
                if (string.Equals(tab.ModId, modId, StringComparison.OrdinalIgnoreCase)) return tab;
            }

            return null;
        }

        private static bool SameFiles(List<string> a, List<string> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.OrdinalIgnoreCase)) return false;
            }

            return true;
        }
    }
}
