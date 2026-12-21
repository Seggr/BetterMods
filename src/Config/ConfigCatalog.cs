using System;
using System.Collections.Generic;
using System.IO;
using BetterMods.Localization;
using BetterMods.Profiles;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Common;

namespace BetterMods.Config
{
    /// <summary>
    /// The game edge of the config editor: where <c>ModConfig</c> is, which mods are installed and
    /// what they declare, and the warnings of the pure parts written to the log. Everything below it
    /// (<see cref="ConfigDiscovery"/>, <see cref="ModDeclarationReader"/>,
    /// <see cref="ConfigDeclarationParser"/>, <see cref="ConfigFileMatcher"/>,
    /// <see cref="ConfigFileIo"/>, <see cref="ConfigDisplayBuilder"/>) is game-free.
    /// <para>
    /// Works the same from the main menu and in game. <c>ModConfig</c> is built by hand from
    /// <see cref="GamePaths.DataPath"/> because the menu's <c>MainMenuAPI.GetOrCreateDataPath</c>,
    /// <c>LoadModConfig</c> and <c>StoreModConfig</c> throw (NOTES, "Main-menu API restrictions").
    /// The mod list is whatever the caller passes: <c>InstalledModScanner.MenuMods</c> in the menu,
    /// <c>InstalledModScanner.Scan</c> in game.
    /// </para>
    /// <para>Never throws: a failure is logged and degrades to fewer (or no) entries.</para>
    /// </summary>
    public sealed class ConfigCatalog
    {
        public const string ModConfigFolderName = "ModConfig";

        private ConfigCatalog(string modConfigDirectory, IReadOnlyList<ConfigFileGroup> groups, IReadOnlyList<ModConfigSource> sources)
        {
            ModConfigDirectory = modConfigDirectory;
            Groups = groups;
            Mods = sources ?? new List<ModConfigSource>();
        }

        /// <summary>Null when the game has not set its data path.</summary>
        public string ModConfigDirectory { get; }

        public IReadOnlyList<ConfigFileGroup> Groups { get; }

        /// <summary>
        /// The installed mods the catalog was built from, one per mod id (id, name, what each
        /// declares). The Settings window's mod tabs match ModConfig sub-folders against these ids.
        /// </summary>
        public IReadOnlyList<ModConfigSource> Mods { get; }

        /// <summary><c>&lt;data&gt;\ModConfig</c>, following <c>--dataPath</c>; null when the data path is unset.</summary>
        public static string FindModConfigDirectory()
        {
            try
            {
                string data = GamePaths.DataPath;
                return string.IsNullOrEmpty(data) ? null : Path.Join(data, ModConfigFolderName);
            }
            catch (Exception e)
            {
                Log("Could not work out the ModConfig folder: " + e.Message);
                return null;
            }
        }

        /// <summary>Lists the config files and matches them to <paramref name="installedMods"/>. Never throws.</summary>
        public static ConfigCatalog Build(IEnumerable<ModContainer> installedMods)
        {
            string directory = FindModConfigDirectory();

            try
            {
                List<string> warnings = new List<string>();
                List<string> files = ConfigDiscovery.FindConfigFiles(directory, warnings);
                List<ModConfigSource> sources = Sources(installedMods, warnings);
                List<ConfigFileGroup> groups = ConfigFileMatcher.Group(files, sources, warnings);
                LogAll(warnings);
                LogDebug(ConfigFileMatcher.DescribeUnmatched(groups));
                return new ConfigCatalog(directory, groups, sources);
            }
            catch (Exception e)
            {
                Log("Could not list mod configs: " + e.Message);
                return new ConfigCatalog(directory, new List<ConfigFileGroup>(), null);
            }
        }

        /// <summary>
        /// One <see cref="ModConfigSource"/> per mod id. Of several installed copies of a mod, the
        /// first enabled one is read (that is the one the next world loads), else the first one.
        /// </summary>
        public static List<ModConfigSource> Sources(IEnumerable<ModContainer> installedMods, ICollection<string> warnings)
        {
            Dictionary<string, ModContainer> chosen = new Dictionary<string, ModContainer>(StringComparer.OrdinalIgnoreCase);
            List<string> order = new List<string>();

            if (installedMods != null)
            {
                foreach (ModContainer mod in installedMods)
                {
                    try
                    {
                        string modId = InstalledModScanner.ModIdOf(mod);
                        if (string.IsNullOrEmpty(modId)) continue;

                        if (!chosen.TryGetValue(modId, out ModContainer current))
                        {
                            chosen[modId] = mod;
                            order.Add(modId);
                        }
                        else if (!current.Enabled && mod.Enabled)
                        {
                            chosen[modId] = mod;
                        }
                    }
                    catch (Exception e)
                    {
                        warnings?.Add("Skipped a mod while listing configs: " + e.Message);
                    }
                }
            }

            List<ModConfigSource> result = new List<ModConfigSource>();
            foreach (string modId in order)
            {
                ModContainer mod = chosen[modId];
                ConfigDeclarationFile declaration = ReadDeclaration(mod, modId, warnings, out string configLibFile, out ConfigDeclaration configLibDeclaration);
                result.Add(new ModConfigSource
                {
                    ModId = modId,
                    Name = mod.Info?.Name,
                    Declaration = declaration,
                    ClaimedFiles = configLibFile == null ? null : new[] { configLibFile },
                    ConfigLibDeclaration = configLibDeclaration
                });
            }

            return result;
        }

        /// <summary>
        /// The parsed declaration a zip or folder mod ships, or null (none, unreadable, malformed -
        /// the last two with a warning), and in the same pass the file its ConfigLib
        /// <c>configlib-patches.json</c> names (<paramref name="configLibFile"/>, null for none).
        /// <c>.dll</c> and <c>.cs</c> mods have no mod root to ship either in.
        /// </summary>
        public static ConfigDeclarationFile ReadDeclaration(ModContainer mod, string modId, ICollection<string> warnings, out string configLibFile)
        {
            return ReadDeclaration(mod, modId, warnings, out configLibFile, out _);
        }

        /// <summary>
        /// The overload above, and in the same pass what the ConfigLib settings say about that file
        /// (<see cref="ConfigLibSchema"/>; null when the mod names no file or describes nothing usable).
        /// Setting labels and comments that are lang keys are looked up with <c>Lang.GetIfExists</c>; in
        /// the main menu a mod's own lang files are not loaded, so such a label falls back to the
        /// setting's key.
        /// </summary>
        public static ConfigDeclarationFile ReadDeclaration(ModContainer mod, string modId, ICollection<string> warnings, out string configLibFile, out ConfigDeclaration configLibDeclaration)
        {
            configLibFile = null;
            configLibDeclaration = null;

            try
            {
                if (mod == null || string.IsNullOrEmpty(mod.SourcePath)) return null;

                bool isZip;
                switch (mod.SourceType)
                {
                    case EnumModSourceType.ZIP: isZip = true; break;
                    case EnumModSourceType.Folder: isZip = false; break;
                    default: return null;
                }

                ModDeclarationTexts texts = ModDeclarationReader.ReadAll(mod.SourcePath, isZip, modId, warnings);

                if (texts.ConfigLibText != null)
                {
                    configLibFile = ModDeclarationReader.ParseConfigLibFileName(texts.ConfigLibText, texts.ConfigLibFoundAt, warnings);
                    if (configLibFile != null)
                    {
                        configLibDeclaration = ConfigLibSchema.Parse(texts.ConfigLibText, configLibFile, texts.ConfigLibFoundAt, Translate, warnings);
                    }
                }

                return texts.DeclarationText == null ? null : ConfigDeclarationParser.Parse(texts.DeclarationText, texts.DeclarationFoundAt, warnings);
            }
            catch (Exception e)
            {
                warnings?.Add((mod?.FileName ?? modId) + ": could not read its config declaration (" + e.Message + ")");
                return null;
            }
        }

        /// <summary>
        /// Loads a listed file for editing and builds what the editor shows; warnings go to the log.
        /// False with an error when the file cannot be read or is not a JSON object. Never throws.
        /// </summary>
        public static bool TryOpen(ConfigFileEntry entry, out ConfigDocument document, out ConfigDisplayModel model, out string error)
        {
            document = null;
            model = null;

            try
            {
                if (entry == null || string.IsNullOrEmpty(entry.FullPath))
                {
                    error = Tr.T("no file");
                    return false;
                }

                document = ConfigFileIo.Load(entry.FullPath, out TrMessage problem);
                error = problem?.Local;
                if (document == null)
                {
                    Log(entry.FileName + ": cannot be edited (" + problem?.English + ")");
                    return false;
                }

                List<string> warnings = new List<string>();
                model = ConfigDisplayBuilder.Build(entry.FileName, document.Root, entry.Declaration, warnings);
                LogAll(warnings);
                return true;
            }
            catch (Exception e)
            {
                document = null;
                model = null;
                error = e.Message;
                Log((entry?.FileName ?? "config") + ": cannot be edited (" + e.Message + ")");
                return false;
            }
        }

        /// <summary>Saves an edited document atomically over its file; a failure is logged. Never throws.</summary>
        public static bool Save(ConfigFileEntry entry, ConfigDocument document, out string error)
        {
            try
            {
                if (entry == null || string.IsNullOrEmpty(entry.FullPath))
                {
                    error = Tr.T("no file");
                    return false;
                }

                bool saved = ConfigFileIo.Save(document, entry.FullPath, out TrMessage problem);
                error = problem?.Local;
                if (saved) return true;

                Log("Could not save " + entry.FullPath + ": " + problem?.English);
                return false;
            }
            catch (Exception e)
            {
                error = e.Message;
                Log("Could not save " + (entry?.FullPath ?? "config") + ": " + e.Message);
                return false;
            }
        }

        /// <summary>A lang key's text, or null when there is none (or looking it up failed).</summary>
        private static string Translate(string key)
        {
            try
            {
                return Lang.GetIfExists(key);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void LogAll(IEnumerable<string> warnings)
        {
            foreach (string line in warnings) Log(line);
        }

        /// <summary>
        /// Braces are doubled: even the one-argument <c>ILogger.Warning(string)</c> ends in
        /// <c>string.Format(message, emptyArgs)</c> (<c>Logger.FormatLogEntry</c>), and these lines
        /// quote JSON. An unescaped brace makes the format throw inside the logger's own catch, and the
        /// line silently disappears.
        /// </summary>
        private static void Log(string line)
        {
            if (line == null) return;
            BetterModsModSystem.Logger?.Warning(("[BetterMods] Config editor: " + line).Replace("{", "{{").Replace("}", "}}"));
        }

        /// <summary>Like <see cref="Log"/>, at debug level (diagnostics, not a problem). Null is nothing.</summary>
        private static void LogDebug(string line)
        {
            if (line == null) return;
            BetterModsModSystem.Logger?.Debug(("[BetterMods] Config editor: " + line).Replace("{", "{{").Replace("}", "}}"));
        }
    }
}
