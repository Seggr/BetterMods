using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterMods.Localization;

namespace BetterMods.Config
{
    /// <summary>One mod's tab in the Settings window: the mod, and the config files the tab edits.</summary>
    public sealed class ModSettingsTab
    {
        public string ModId { get; init; }

        /// <summary>The mod's name (its id when it has none). Not shortened; the GUI fits it.</summary>
        public string Title { get; init; }

        /// <summary>
        /// The files, as the tab's editor opens them: a ConfigLib-claimed file carries the ConfigLib
        /// description as its <see cref="ConfigFileEntry.Declaration"/>. Never empty.
        /// </summary>
        public IReadOnlyList<ConfigFileEntry> Files { get; init; } = new List<ConfigFileEntry>();

        /// <summary>True when EVERY file was matched by name only - the whole tab is a guess.</summary>
        public bool Guessed { get; init; }

        /// <summary>The file names (folder included for a sub-folder file) that were matched by name only.</summary>
        public IReadOnlyList<string> GuessedFiles { get; init; } = new List<string>();

        /// <summary>The <c>currentTab</c> key vanilla's settings header is called with for this tab.</summary>
        public string Key => ModSettingsTabRules.TabKey(ModId);
    }

    /// <summary>
    /// Which mods get a tab in the Settings window, and with which files. Pure; never throws.
    /// <para>
    /// A mod gets a tab when the config catalog matched at least one <c>ModConfig</c> file to it -
    /// declared in its <c>bettermods-config.json</c>, named in its ConfigLib <c>configlib-patches.json</c>
    /// (<see cref="ConfigFileMatcher"/>), or guessed by file name - or when a <c>ModConfig</c> sub-folder
    /// is named after it (<see cref="ConfigFileMatcher.MatchByName"/> on the folder name, a guess too;
    /// files directly in that folder only). A mod with nothing found gets no tab. A ConfigLib mod that
    /// keeps its values in <c>ModConfig\&lt;domain&gt;.yaml</c> has no JSON file and so no tab: YAML is not
    /// read or edited.
    /// </para>
    /// <para>Tabs come sorted by title (case-insensitive), then mod id.</para>
    /// </summary>
    public static class ModSettingsTabRules
    {
        /// <summary>Prefix of a mod tab's <c>currentTab</c> key; vanilla's own keys (<c>graphics</c>, ...) never have a colon.</summary>
        public const string TabKeyPrefix = "bettermods-mod:";

        /// <summary>Appended to a guessed tab's label.</summary>
        public const string GuessedMark = " (?)";

        public static string TabKey(string modId) => TabKeyPrefix + (modId ?? "");

        /// <summary>The mod id of a mod tab's key, or null for a vanilla tab (or anything else).</summary>
        public static string ModIdOfTabKey(string tabKey)
        {
            if (string.IsNullOrEmpty(tabKey) || !tabKey.StartsWith(TabKeyPrefix, StringComparison.Ordinal)) return null;
            string modId = tabKey.Substring(TabKeyPrefix.Length);
            return modId.Length == 0 ? null : modId;
        }

        /// <summary>A tab's label before it is fitted: the title, with <see cref="GuessedMark"/> on a guessed tab.</summary>
        public static string Label(ModSettingsTab tab)
        {
            if (tab == null) return "";
            string title = string.IsNullOrWhiteSpace(tab.Title) ? tab.ModId ?? "" : tab.Title.Trim();
            return tab.Guessed ? title + GuessedMark : title;
        }

        /// <summary>
        /// The line under a tab's title naming the files that were only guessed to be this mod's, or null
        /// when none was.
        /// </summary>
        public static string GuessNote(ModSettingsTab tab)
        {
            if (tab?.GuessedFiles == null || tab.GuessedFiles.Count == 0) return null;

            string files = string.Join(", ", tab.GuessedFiles);
            return GuessedMark.Trim() + " " + (tab.Guessed
                ? Tr.T("Guessed from the name: {0}. The mod does not say these are its settings.", files) // tr: {0} is one or more file names
                : Tr.T("Guessed from the name: {0}.", files)); // tr: {0} is one or more file names
        }

        /// <summary>
        /// The tabs: one per mod that owns a file in <paramref name="groups"/> (the catalog's groups;
        /// "Other configs" ignored) or a sub-folder file in <paramref name="folderFiles"/> (full paths of
        /// <c>ModConfig\&lt;folder&gt;\&lt;file&gt;.json</c>). <paramref name="mods"/> are the installed mods
        /// the folders are matched against (ids and names).
        /// </summary>
        public static List<ModSettingsTab> Build(IEnumerable<ConfigFileGroup> groups, IEnumerable<ModConfigSource> mods, IEnumerable<string> folderFiles)
        {
            Dictionary<string, (string Title, List<ConfigFileEntry> Files)> byMod =
                new Dictionary<string, (string, List<ConfigFileEntry>)>(StringComparer.OrdinalIgnoreCase);
            List<string> order = new List<string>();

            foreach (ConfigFileGroup group in groups ?? Enumerable.Empty<ConfigFileGroup>())
            {
                if (group == null || group.IsOther || string.IsNullOrEmpty(group.ModId) || group.Files == null) continue;

                foreach (ConfigFileEntry file in group.Files)
                {
                    if (file == null) continue;
                    Add(byMod, order, group.ModId, group.Title, TabEntry(file));
                }
            }

            List<ModConfigSource> modList = (mods ?? Enumerable.Empty<ModConfigSource>()).Where(m => m != null && !string.IsNullOrEmpty(m.ModId)).ToList();
            List<string> modIds = modList.Select(m => m.ModId).ToList();

            foreach (string path in folderFiles ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrEmpty(path)) continue;

                string folder = FolderName(path);
                if (string.IsNullOrEmpty(folder)) continue;

                string owner = ConfigFileMatcher.MatchByName(folder, modIds);
                if (owner == null) continue;

                ModConfigSource mod = modList.First(m => string.Equals(m.ModId, owner, StringComparison.OrdinalIgnoreCase));
                Add(byMod, order, mod.ModId, string.IsNullOrWhiteSpace(mod.Name) ? mod.ModId : mod.Name, new ConfigFileEntry
                {
                    FileName = folder + "/" + Path.GetFileName(path),
                    FullPath = path,
                    Match = ConfigFileMatch.Name
                });
            }

            List<ModSettingsTab> tabs = new List<ModSettingsTab>();
            foreach (string modId in order)
            {
                var (title, files) = byMod[modId];
                if (files.Count == 0) continue;

                List<string> guessed = files.Where(f => f.Match == ConfigFileMatch.Name).Select(f => f.FileName).ToList();
                tabs.Add(new ModSettingsTab
                {
                    ModId = modId,
                    Title = string.IsNullOrWhiteSpace(title) ? modId : title,
                    Files = files,
                    Guessed = guessed.Count == files.Count,
                    GuessedFiles = guessed
                });
            }

            tabs.Sort((a, b) =>
            {
                int byTitle = string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
                return byTitle != 0 ? byTitle : string.Compare(a.ModId, b.ModId, StringComparison.OrdinalIgnoreCase);
            });

            return tabs;
        }

        /// <summary>
        /// The entry as a tab opens it: a ConfigLib-claimed file with no declaration of its own gets the
        /// ConfigLib description as its declaration. Every other entry is returned as it is.
        /// </summary>
        public static ConfigFileEntry TabEntry(ConfigFileEntry entry)
        {
            if (entry == null || entry.Declaration != null || entry.ConfigLibDeclaration == null) return entry;

            return new ConfigFileEntry
            {
                FileName = entry.FileName,
                FullPath = entry.FullPath,
                Declaration = entry.ConfigLibDeclaration,
                Match = entry.Match,
                ConfigLibDeclaration = entry.ConfigLibDeclaration
            };
        }

        /// <summary>
        /// A short identity of a tab's files (paths, and whether each is described), so a tab whose files
        /// did not change keeps its editor - and its unsaved edits - when the tab list is rebuilt.
        /// </summary>
        public static string Signature(ModSettingsTab tab)
        {
            if (tab?.Files == null) return "";
            return string.Join("|", tab.Files.Select(f => (f?.FullPath ?? "") + "#" + (f?.Declaration != null ? "d" : "-")));
        }

        /// <summary>
        /// The name of the folder a sub-folder config file is in (<c>ModConfig\mymod\a.json</c> gives
        /// <c>mymod</c>), or null.
        /// </summary>
        public static string FolderName(string path)
        {
            try
            {
                string directory = Path.GetDirectoryName(path);
                return string.IsNullOrEmpty(directory) ? null : Path.GetFileName(directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// The vanilla <c>GuiCompositeSettings</c> method that builds the tab with this <c>currentTab</c>
        /// key (1.22.3 decompile, checked LIVE 1.22.7), or <c>OnGraphicsOptions</c> for anything else -
        /// what the window opens on.
        /// </summary>
        public static string VanillaTabMethod(string tabKey)
        {
            switch (tabKey)
            {
                case "mouse": return "OnMouseOptions";
                case "controls": return "OnControlOptions";
                case "accessibility": return "OnAccessibilityOptions";
                case "sounds": return "OnSoundOptions";
                case "interface": return "OnInterfaceOptions";
                case "developer": return "OnDeveloperOptions";
                default: return "OnGraphicsOptions";
            }
        }

        private static void Add(Dictionary<string, (string Title, List<ConfigFileEntry> Files)> byMod, List<string> order, string modId, string title, ConfigFileEntry entry)
        {
            if (!byMod.TryGetValue(modId, out var tab))
            {
                tab = (title, new List<ConfigFileEntry>());
                byMod[modId] = tab;
                order.Add(modId);
            }

            if (tab.Files.Any(f => string.Equals(f.FullPath, entry.FullPath, StringComparison.OrdinalIgnoreCase))) return;
            tab.Files.Add(entry);
        }
    }
}
