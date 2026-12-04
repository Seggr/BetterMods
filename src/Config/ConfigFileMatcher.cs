using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace BetterMods.Config
{
    /// <summary>One installed mod as the config editor needs it: id, display name and its declaration (if any).</summary>
    public sealed class ModConfigSource
    {
        public string ModId { get; init; }

        public string Name { get; init; }

        /// <summary>Null when the mod ships no (readable) declaration.</summary>
        public ConfigDeclarationFile Declaration { get; init; }
    }

    /// <summary>One config file in <c>ModConfig</c>, with the declaration that describes it (if any).</summary>
    public sealed class ConfigFileEntry
    {
        public string FileName { get; init; }

        public string FullPath { get; init; }

        /// <summary>Null when no mod declared this file.</summary>
        public ConfigDeclaration Declaration { get; init; }
    }

    /// <summary>The config files of one mod, or the <see cref="ConfigFileMatcher.OtherGroupTitle"/> group of unmatched files.</summary>
    public sealed class ConfigFileGroup
    {
        /// <summary>Null for the "Other configs" group.</summary>
        public string ModId { get; init; }

        public string Title { get; init; }

        public bool IsOther => ModId == null;

        public IReadOnlyList<ConfigFileEntry> Files { get; init; } = new List<ConfigFileEntry>();
    }

    /// <summary>
    /// Decides which mod each config file belongs to. Pure.
    /// <para>
    /// A declaration's <c>"file"</c> is authoritative: the declaring mod owns that file, whatever it
    /// is called (if two mods declare the same file, the first in the given mod order keeps it, with
    /// a warning). Every other file goes through a name heuristic: its name without <c>.json</c>,
    /// compared case-insensitively with each mod id, and failing that compared again with
    /// separators (<c>- _ . space</c>) removed from both, and failing that by prefix: the name
    /// starts with a mod id followed by <c>-</c> or <c>_</c> and more text
    /// (<c>betteruix-vanilla.json</c>), the longest such id winning. More than one mod matching at
    /// the same stage (for the prefix stage: more than one of the longest length) is ambiguous and
    /// matches none, without falling through to a later stage. Unmatched files go to "Other configs".
    /// </para>
    /// <para>
    /// Groups come sorted by title, "Other configs" last; files within a group by name. A declared
    /// file that does not exist yet (the mod has never run) produces nothing - there is nothing to
    /// edit.
    /// </para>
    /// </summary>
    public static class ConfigFileMatcher
    {
        public const string OtherGroupTitle = "Other configs";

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
                    Add(filesByMod, owner.Mod.ModId, new ConfigFileEntry { FileName = fileName, FullPath = path, Declaration = owner.Declaration });
                    continue;
                }

                string modId = MatchByName(fileName, modIds);
                ConfigFileEntry entry = new ConfigFileEntry { FileName = fileName, FullPath = path };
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
                groups.Add(new ConfigFileGroup { ModId = null, Title = OtherGroupTitle, Files = other });
            }

            return groups;
        }

        /// <summary>
        /// The mod id a config file name points at by the heuristic, or null for no match or an
        /// ambiguous one. Exact (case-insensitive) beats separator-free, which beats
        /// <see cref="MatchByPrefix"/>. A later stage is tried only when the earlier ones match
        /// nothing at all: an ambiguous stage stops the search with null.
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

            return MatchByPrefix(fileName, ids);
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

            string best = null;
            bool tied = false;
            foreach (string id in DistinctIds(modIds))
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

            return tied ? null : best;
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
