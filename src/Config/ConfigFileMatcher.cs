using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BetterMods.Localization;

namespace BetterMods.Config
{
    /// <summary>One installed mod as the config editor needs it: id, display name and its declaration (if any).</summary>
    public sealed class ModConfigSource
    {
        public string ModId { get; init; }

        public string Name { get; init; }

        /// <summary>Null when the mod ships no (readable) declaration.</summary>
        public ConfigDeclarationFile Declaration { get; init; }

        /// <summary>
        /// <c>ModConfig</c> file names the mod owns without describing them - today the
        /// <c>"file"</c> of its ConfigLib <c>configlib-patches.json</c>. Owned like a declared file,
        /// but edited as undeclared (no <see cref="ConfigDeclaration"/>). Null or empty for none.
        /// </summary>
        public IReadOnlyList<string> ClaimedFiles { get; init; }

        /// <summary>
        /// What the mod's ConfigLib <c>configlib-patches.json</c> says about its
        /// <see cref="ClaimedFiles"/> file (titles, ranges, defaults - <c>ConfigLibSchema</c>), or
        /// null. Only the Settings window's mod tabs use it; the card's editor still edits a claimed file
        /// as undeclared.
        /// </summary>
        public ConfigDeclaration ConfigLibDeclaration { get; init; }
    }

    /// <summary>How a config file came to belong to a mod.</summary>
    public enum ConfigFileMatch
    {
        /// <summary>The "Other configs" group: no mod.</summary>
        None,

        /// <summary>The mod's <c>bettermods-config.json</c> names it.</summary>
        Declared,

        /// <summary>The mod's ConfigLib <c>configlib-patches.json</c> names it in <c>"file"</c>.</summary>
        ConfigLib,

        /// <summary>Guessed from the file (or folder) name - it may belong to another mod.</summary>
        Name
    }

    /// <summary>One config file in <c>ModConfig</c>, with the declaration that describes it (if any).</summary>
    public sealed class ConfigFileEntry
    {
        public string FileName { get; init; }

        public string FullPath { get; init; }

        /// <summary>Null when no mod declared this file.</summary>
        public ConfigDeclaration Declaration { get; init; }

        /// <summary>How the file was matched to its mod (<see cref="ConfigFileMatch.None"/> in "Other configs").</summary>
        public ConfigFileMatch Match { get; init; }

        /// <summary>
        /// For a <see cref="ConfigFileMatch.ConfigLib"/> file: the description built from the mod's
        /// ConfigLib settings, or null. Not <see cref="Declaration"/>, so the card's editor is unchanged;
        /// the Settings window's mod tabs use it when there is no declaration.
        /// </summary>
        public ConfigDeclaration ConfigLibDeclaration { get; init; }
    }

    /// <summary>The config files of one mod, or the <see cref="ConfigFileMatcher.OtherGroupTitle"/> group of unmatched files.</summary>
    public sealed class ConfigFileGroup
    {
        /// <summary>Null for the "Other configs" group.</summary>
        public string ModId { get; init; }

        /// <summary>The mod's name; the "Other configs" title is looked up on every read, as the catalog outlives a language change.</summary>
        public string Title
        {
            get => IsOther ? ConfigFileMatcher.OtherGroupTitle : title;
            init => title = value;
        }

        private readonly string title;

        public bool IsOther => ModId == null;

        public IReadOnlyList<ConfigFileEntry> Files { get; init; } = new List<ConfigFileEntry>();

        /// <summary>
        /// Set only for BetterMods' own settings (<see cref="OwnSettings"/>): the one entry of <see cref="Files"/> is
        /// then no file, and the editor reads and saves through this. Null = files in <c>ModConfig</c>.
        /// </summary>
        public ConfigValueStore Store { get; init; }
    }

    /// <summary>
    /// Decides which mod each config file belongs to. Pure.
    /// <para>
    /// A declaration's <c>"file"</c> is authoritative: the declaring mod owns that file, whatever it
    /// is called (if two mods declare the same file, the first in the given mod order keeps it, with
    /// a warning). A <see cref="ModConfigSource.ClaimedFiles"/> name (ConfigLib's <c>"file"</c>) is
    /// owned the same way, below every declaration, and edited as undeclared. Every other file goes
    /// through a name heuristic: its name without <c>.json</c>,
    /// compared case-insensitively with each mod id, and failing that compared again with
    /// separators (<c>- _ . space</c>) removed from both, and failing that by prefix: the name
    /// starts with a mod id followed by <c>-</c> or <c>_</c> and more text
    /// (<c>betteruix-vanilla.json</c>), the longest such id winning, and failing that by suffix
    /// (<see cref="MatchBySuffix"/>): the mod id followed by digits or by <c>config</c>,
    /// <c>settings</c> or <c>cfg</c> (<c>VSRoofingConfig.json</c>, <c>primitivesurvival5.json</c>).
    /// More than one mod matching at the same stage (for the prefix and suffix stages: more than one
    /// of the longest length) is ambiguous and matches none, without falling through to a later
    /// stage. Unmatched files go to "Other configs".
    /// </para>
    /// <para>
    /// Groups come sorted by title, "Other configs" last; files within a group by name. A declared
    /// file that does not exist yet (the mod has never run) produces nothing - there is nothing to
    /// edit.
    /// </para>
    /// </summary>
    public static class ConfigFileMatcher
    {
        public static string OtherGroupTitle => Tr.T("Other configs");

        public static List<ConfigFileGroup> Group(IEnumerable<string> configFilePaths, IEnumerable<ModConfigSource> mods, ICollection<string> warnings)
        {
            List<ModConfigSource> modList = (mods ?? Enumerable.Empty<ModConfigSource>())
                .Where(m => m != null && !string.IsNullOrEmpty(m.ModId))
                .ToList();

            // file name -> (owning mod, its declaration of that file)
            Dictionary<string, (ModConfigSource Mod, ConfigDeclaration Declaration)> declared =
                new Dictionary<string, (ModConfigSource, ConfigDeclaration)>(StringComparer.OrdinalIgnoreCase);

            foreach (ModConfigSource mod in modList)
            {
                if (mod.Declaration?.Configs == null) continue;

                foreach (ConfigDeclaration declaration in mod.Declaration.Configs)
                {
                    if (string.IsNullOrEmpty(declaration?.File)) continue;

                    if (declared.TryGetValue(declaration.File, out var owner))
                    {
                        if (!string.Equals(owner.Mod.ModId, mod.ModId, StringComparison.OrdinalIgnoreCase))
                        {
                            warnings?.Add(mod.ModId + " declares " + declaration.File + ", which " + owner.Mod.ModId + " already declares; ignored");
                        }

                        continue;
                    }

                    declared[declaration.File] = (mod, declaration);
                }
            }

            // Claimed files (ConfigLib's "file") rank below every bettermods-config.json declaration:
            // they are added only after all declarations, so a declaration always keeps its file.
            HashSet<string> claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModConfigSource mod in modList)
            {
                if (mod.ClaimedFiles == null) continue;

                foreach (string file in mod.ClaimedFiles)
                {
                    if (string.IsNullOrEmpty(file)) continue;

                    if (declared.TryGetValue(file, out var owner))
                    {
                        if (!string.Equals(owner.Mod.ModId, mod.ModId, StringComparison.OrdinalIgnoreCase))
                        {
                            warnings?.Add(mod.ModId + " names " + file + " in its ConfigLib patches, which " + owner.Mod.ModId + " already claims; ignored");
                        }

                        continue;
                    }

                    declared[file] = (mod, null);
                    claimed.Add(file);
                }
            }

            List<string> modIds = modList.Select(m => m.ModId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Dictionary<string, ModConfigSource> byId = new Dictionary<string, ModConfigSource>(StringComparer.OrdinalIgnoreCase);
            foreach (ModConfigSource mod in modList)
            {
                if (!byId.ContainsKey(mod.ModId)) byId[mod.ModId] = mod;
            }

            Dictionary<string, List<ConfigFileEntry>> filesByMod = new Dictionary<string, List<ConfigFileEntry>>(StringComparer.OrdinalIgnoreCase);
            List<ConfigFileEntry> other = new List<ConfigFileEntry>();

            foreach (string path in configFilePaths ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrEmpty(path)) continue;
                string fileName = Path.GetFileName(path);

                if (declared.TryGetValue(fileName, out var owner))
                {
                    bool byConfigLib = owner.Declaration == null && claimed.Contains(fileName);
                    Add(filesByMod, owner.Mod.ModId, new ConfigFileEntry
                    {
                        FileName = fileName,
                        FullPath = path,
                        Declaration = owner.Declaration,
                        Match = byConfigLib ? ConfigFileMatch.ConfigLib : ConfigFileMatch.Declared,
                        ConfigLibDeclaration = byConfigLib ? owner.Mod.ConfigLibDeclaration : null
                    });
                    continue;
                }

                string modId = MatchByName(fileName, modIds);
                ConfigFileEntry entry = new ConfigFileEntry
                {
                    FileName = fileName,
                    FullPath = path,
                    Match = modId != null ? ConfigFileMatch.Name : ConfigFileMatch.None
                };
                if (modId != null) Add(filesByMod, modId, entry);
                else other.Add(entry);
            }

            List<ConfigFileGroup> groups = new List<ConfigFileGroup>();
            foreach (KeyValuePair<string, List<ConfigFileEntry>> pair in filesByMod)
            {
                ModConfigSource mod = byId[pair.Key];
                pair.Value.Sort(ByFileName);
                groups.Add(new ConfigFileGroup
                {
                    ModId = mod.ModId,
                    Title = string.IsNullOrWhiteSpace(mod.Name) ? mod.ModId : mod.Name,
                    Files = pair.Value
                });
            }

            groups.Sort((a, b) =>
            {
                int byTitle = string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
                return byTitle != 0 ? byTitle : string.Compare(a.ModId, b.ModId, StringComparison.OrdinalIgnoreCase);
            });

            if (other.Count > 0)
            {
                other.Sort(ByFileName);
                groups.Add(new ConfigFileGroup { ModId = null, Files = other });
            }

            return groups;
        }

        /// <summary>
        /// The mod id a config file name points at by the heuristic, or null for no match or an
        /// ambiguous one. Exact (case-insensitive) beats separator-free, which beats
        /// <see cref="MatchByPrefix"/>, which beats <see cref="MatchBySuffix"/>. A later stage is
        /// tried only when the earlier ones match nothing at all: an ambiguous stage stops the search
        /// with null.
        /// </summary>
        public static string MatchByName(string fileName, IEnumerable<string> modIds)
        {
            if (modIds == null) return null;

            string stem = Stem(fileName);
            if (stem.Length == 0) return null;

            List<string> ids = DistinctIds(modIds);

            List<string> exact = ids.Where(id => string.Equals(id, stem, StringComparison.OrdinalIgnoreCase)).ToList();
            if (exact.Count == 1) return exact[0];
            if (exact.Count > 1) return null;

            string squashedStem = StripSeparators(stem);
            if (squashedStem.Length == 0) return null;

            List<string> loose = ids.Where(id => string.Equals(StripSeparators(id), squashedStem, StringComparison.OrdinalIgnoreCase)).ToList();
            if (loose.Count == 1) return loose[0];
            if (loose.Count > 1) return null;

            string prefix = PrefixMatch(stem, ids, out bool prefixTied);
            if (prefixTied) return null;
            if (prefix != null) return prefix;

            return MatchBySuffix(fileName, ids);
        }

        /// <summary>
        /// The mod id a config file name starts with, or null. The name without <c>.json</c> must
        /// start (case-insensitively) with the mod id followed by <c>-</c> or <c>_</c>, and something
        /// must follow that separator: <c>betteruix-vanilla.json</c> belongs to <c>betteruix</c>.
        /// When several ids fit, the longest wins (<c>betteruix</c> over <c>better</c>); a tie in
        /// length is ambiguous and matches none. This stage alone - <see cref="MatchByName"/> tries
        /// it last.
        /// </summary>
        public static string MatchByPrefix(string fileName, IEnumerable<string> modIds)
        {
            if (modIds == null) return null;

            string stem = Stem(fileName);
            if (stem.Length == 0) return null;

            string best = PrefixMatch(stem, DistinctIds(modIds), out bool tied);
            return tied ? null : best;
        }

        /// <summary>
        /// The last, weakest stage: the mod id a config file name is that id plus a config-ish
        /// suffix, or null. The name without <c>.json</c> must be (case-insensitively) the mod id,
        /// optionally one <c>-</c> or <c>_</c>, then either one or more digits or one of
        /// <c>config</c>, <c>settings</c>, <c>cfg</c> - and nothing after it
        /// (<see cref="IsIdWithConfigSuffix"/>). Like the earlier stages the id is also tried
        /// separator-free against the separator-free name (<c>primitive_survival</c> fits
        /// <c>primitivesurvival5.json</c>). When several ids fit, the longest separator-free id wins;
        /// a tie in that length is ambiguous and matches none. This stage alone -
        /// <see cref="MatchByName"/> tries it last.
        /// </summary>
        public static string MatchBySuffix(string fileName, IEnumerable<string> modIds)
        {
            if (modIds == null) return null;

            string stem = Stem(fileName);
            if (stem.Length == 0) return null;

            string squashedStem = StripSeparators(stem);

            string best = null;
            int bestLength = 0;
            bool tied = false;
            foreach (string id in DistinctIds(modIds))
            {
                string squashedId = StripSeparators(id);
                if (squashedId.Length == 0) continue;
                if (!IsIdWithConfigSuffix(stem, id) && !IsIdWithConfigSuffix(squashedStem, squashedId)) continue;

                if (best == null || squashedId.Length > bestLength)
                {
                    best = id;
                    bestLength = squashedId.Length;
                    tied = false;
                }
                else if (squashedId.Length == bestLength)
                {
                    tied = true;
                }
            }

            return tied ? null : best;
        }

        /// <summary>
        /// True when <paramref name="text"/> is <paramref name="id"/> (case-insensitive), then
        /// optionally one <c>-</c> or <c>_</c>, then a non-empty run of ASCII digits or exactly
        /// <c>config</c>, <c>settings</c> or <c>cfg</c> (case-insensitive), and nothing else.
        /// </summary>
        public static bool IsIdWithConfigSuffix(string text, string id)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(id)) return false;
            if (!text.StartsWith(id, StringComparison.OrdinalIgnoreCase)) return false;

            string rest = text.Substring(id.Length);
            if (rest.Length > 0 && (rest[0] == '-' || rest[0] == '_')) rest = rest.Substring(1);
            if (rest.Length == 0) return false;

            if (rest.All(c => c >= '0' && c <= '9')) return true;

            foreach (string word in ConfigSuffixWords)
            {
                if (string.Equals(rest, word, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        /// <summary>The words <see cref="MatchBySuffix"/> accepts after a mod id.</summary>
        public static readonly IReadOnlyList<string> ConfigSuffixWords = new[] { "config", "settings", "cfg" };

        /// <summary>
        /// One line naming the files in the "Other configs" group(s) - the ones no mod owns - for a
        /// debug log, or null when every file matched a mod.
        /// </summary>
        public static string DescribeUnmatched(IEnumerable<ConfigFileGroup> groups)
        {
            if (groups == null) return null;

            List<string> names = groups
                .Where(g => g != null && g.IsOther && g.Files != null)
                .SelectMany(g => g.Files)
                .Select(f => f?.FileName)
                .Where(n => !string.IsNullOrEmpty(n))
                .ToList();

            if (names.Count == 0) return null;

            return names.Count + (names.Count == 1 ? " config file" : " config files") + " matched no mod: " + string.Join(", ", names);
        }

        /// <summary>
        /// The prefix stage over a stem: the longest id followed by <c>-</c> or <c>_</c> and more
        /// text, with <paramref name="tied"/> set when another id of that length fits too.
        /// </summary>
        private static string PrefixMatch(string stem, IEnumerable<string> ids, out bool tied)
        {
            string best = null;
            tied = false;
            foreach (string id in ids)
            {
                // id, separator, then at least one more character
                if (stem.Length < id.Length + 2) continue;
                if (!stem.StartsWith(id, StringComparison.OrdinalIgnoreCase)) continue;
                char separator = stem[id.Length];
                if (separator != '-' && separator != '_') continue;

                if (best == null || id.Length > best.Length)
                {
                    best = id;
                    tied = false;
                }
                else if (id.Length == best.Length)
                {
                    tied = true;
                }
            }

            return best;
        }

        /// <summary>The text without <c>-</c>, <c>_</c>, <c>.</c> and spaces.</summary>
        public static string StripSeparators(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";

            StringBuilder sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (c == '-' || c == '_' || c == '.' || c == ' ') continue;
                sb.Append(c);
            }

            return sb.ToString();
        }

        /// <summary>The file name without a trailing <c>.json</c> (any case); "" for null or empty.</summary>
        private static string Stem(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return "";

            return fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? fileName.Substring(0, fileName.Length - ".json".Length)
                : fileName;
        }

        private static List<string> DistinctIds(IEnumerable<string> modIds)
        {
            return modIds.Where(id => !string.IsNullOrEmpty(id)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static void Add(Dictionary<string, List<ConfigFileEntry>> filesByMod, string modId, ConfigFileEntry entry)
        {
            if (!filesByMod.TryGetValue(modId, out List<ConfigFileEntry> list))
            {
                list = new List<ConfigFileEntry>();
                filesByMod[modId] = list;
            }

            list.Add(entry);
        }

        private static int ByFileName(ConfigFileEntry a, ConfigFileEntry b)
        {
            return string.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase);
        }
    }
}
