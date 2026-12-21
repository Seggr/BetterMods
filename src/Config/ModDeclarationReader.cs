using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using BetterMods.Localization;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>
    /// What <see cref="ModDeclarationReader.ReadAll"/> found in one mod: the text of its
    /// <c>bettermods-config.json</c> and of its ConfigLib <c>configlib-patches.json</c>, each null when
    /// the mod ships none (or it could not be read), with where each came from.
    /// </summary>
    public sealed class ModDeclarationTexts
    {
        public string DeclarationText { get; set; }

        /// <summary>E.g. <c>mymod.zip!assets/mymod/config/bettermods-config.json</c>.</summary>
        public string DeclarationFoundAt { get; set; }

        public string ConfigLibText { get; set; }

        /// <summary>E.g. <c>mymod.zip!assets/mymod/config/configlib-patches.json</c>.</summary>
        public string ConfigLibFoundAt { get; set; }
    }

    /// <summary>
    /// Finds and reads a mod's <c>bettermods-config.json</c> from the mod itself, without extracting
    /// anything - and, through <see cref="ReadAll"/>, in the same pass its ConfigLib
    /// <c>configlib-patches.json</c>, whose top-level <c>"file"</c> names the mod's config file.
    /// <para>
    /// Two places are looked at for the declaration, and the first wins: the mod root, next to
    /// <c>modinfo.json</c> (<see cref="RootEntry"/>), then <c>assets/&lt;modid&gt;/config/bettermods-config.json</c>
    /// (<see cref="AssetEntry"/>). The ConfigLib file is <c>assets/&lt;domain&gt;/config/configlib-patches.json</c>
    /// for any asset domain, <c>assets/&lt;modid&gt;/</c> preferred (<see cref="ChooseConfigLibEntry"/>).
    /// A zip is read with <c>System.IO.Compression</c> through a stream opened with
    /// <c>FileShare.ReadWrite | Delete</c>; the game itself only opens a mod zip inside a <c>using</c>
    /// at menu time (<c>ModContainer.LoadModInfo</c>) and at unpack, so nothing should hold it, and
    /// the shared open keeps the read working even if something does. Zip entry names match
    /// case-insensitively with either slash, as the game's own <c>modinfo.json</c> lookup
    /// (SharpZipLib <c>ZipFile.GetEntry</c>) is understood to - not checked against the shipped dll.
    /// </para>
    /// <para>Game-free; never throws. A problem is a warning and a null result.</para>
    /// </summary>
    public static class ModDeclarationReader
    {
        public const string FileName = "bettermods-config.json";

        /// <summary>ConfigLib's per-domain patch file: <c>assets/&lt;domain&gt;/config/configlib-patches.json</c>.</summary>
        public const string ConfigLibFileName = "configlib-patches.json";

        /// <summary>A declaration larger than this is refused (and warned about) rather than read.</summary>
        public const long MaxBytes = 1024 * 1024;

        public const string RootEntry = FileName;

        /// <summary><c>assets/&lt;modid&gt;/config/bettermods-config.json</c>, or null for a mod id that cannot be a folder name.</summary>
        public static string AssetEntry(string modId)
        {
            if (!IsSafeSegment(modId)) return null;
            return "assets/" + modId + "/config/" + FileName;
        }

        /// <summary>
        /// The declaration text of a zip or folder mod, or null when it ships none (or it cannot be
        /// read - then with a warning). <paramref name="foundAt"/> names where it came from, e.g.
        /// <c>mymod.zip!assets/mymod/config/bettermods-config.json</c>. Does not look at
        /// <c>configlib-patches.json</c>; <see cref="ReadAll"/> does both.
        /// </summary>
        public static string ReadText(string sourcePath, bool isZip, string modId, out string foundAt, ICollection<string> warnings)
        {
            return isZip
                ? ReadFromZip(sourcePath, modId, out foundAt, warnings)
                : ReadFromFolder(sourcePath, modId, out foundAt, warnings);
        }

        /// <summary>
        /// The declaration and the ConfigLib patch file of a zip or folder mod, read in one pass.
        /// Never null; a part the mod does not ship (or that cannot be read - then with a warning) is null.
        /// </summary>
        public static ModDeclarationTexts ReadAll(string sourcePath, bool isZip, string modId, ICollection<string> warnings)
        {
            return isZip
                ? ReadZip(sourcePath, modId, includeConfigLib: true, warnings)
                : ReadFolder(sourcePath, modId, includeConfigLib: true, warnings);
        }

        public static string ReadFromZip(string zipPath, string modId, out string foundAt, ICollection<string> warnings)
        {
            ModDeclarationTexts texts = ReadZip(zipPath, modId, includeConfigLib: false, warnings);
            foundAt = texts.DeclarationFoundAt;
            return texts.DeclarationText;
        }

        public static string ReadFromFolder(string folderPath, string modId, out string foundAt, ICollection<string> warnings)
        {
            ModDeclarationTexts texts = ReadFolder(folderPath, modId, includeConfigLib: false, warnings);
            foundAt = texts.DeclarationFoundAt;
            return texts.DeclarationText;
        }

        /// <summary>
        /// The asset domain of a <c>assets/&lt;domain&gt;/config/configlib-patches.json</c> entry
        /// (case-insensitive, either slash), or null for any other name or a domain that cannot be a
        /// folder name.
        /// </summary>
        public static string ConfigLibDomain(string entryName)
        {
            string[] parts = NormalizeEntryName(entryName).Split('/');
            if (parts.Length != 4) return null;
            if (!string.Equals(parts[0], "assets", StringComparison.OrdinalIgnoreCase)) return null;
            if (!string.Equals(parts[2], "config", StringComparison.OrdinalIgnoreCase)) return null;
            if (!string.Equals(parts[3], ConfigLibFileName, StringComparison.OrdinalIgnoreCase)) return null;
            return IsSafeSegment(parts[1]) ? parts[1] : null;
        }

        /// <summary>
        /// Which of <paramref name="entryNames"/> is the mod's ConfigLib patch file, normalized
        /// (<see cref="NormalizeEntryName"/>), or null when none is one. The one under
        /// <c>assets/&lt;modid&gt;/</c> (case-insensitive) wins; failing that, the first by name
        /// (ordinal, case-insensitive), so the choice does not depend on the order of the zip.
        /// </summary>
        public static string ChooseConfigLibEntry(IEnumerable<string> entryNames, string modId)
        {
            if (entryNames == null) return null;

            string fallback = null;
            foreach (string entryName in entryNames)
            {
                string domain = ConfigLibDomain(entryName);
                if (domain == null) continue;

                string normalized = NormalizeEntryName(entryName);
                if (!string.IsNullOrEmpty(modId) && string.Equals(domain, modId, StringComparison.OrdinalIgnoreCase)) return normalized;
                if (fallback == null || string.Compare(normalized, fallback, StringComparison.OrdinalIgnoreCase) < 0) fallback = normalized;
            }

            return fallback;
        }

        /// <summary>
        /// The <c>ModConfig</c> file a <c>configlib-patches.json</c> names in its top-level
        /// <c>"file"</c> (key matched case-insensitively), or null. Null without a word when there is no
        /// <c>"file"</c> (ConfigLib then uses <c>&lt;domain&gt;.yaml</c>, which the JSON-only config
        /// discovery never lists); null with a warning for text that is not a JSON object, a
        /// non-text <c>"file"</c>, or one that is not a <see cref="IsPlainJsonFileName">plain .json file name</see>.
        /// Only <c>"file"</c> is read; ConfigLib's <c>settings</c> are not imported. Never throws.
        /// </summary>
        public static string ParseConfigLibFileName(string json, string source, ICollection<string> warnings)
        {
            string where = string.IsNullOrEmpty(source) ? ConfigLibFileName : source;

            try
            {
                JObject root = null;
                string error = Tr.English(() => // for the log
                {
                    root = ConfigJson.TryReadObject(json, keepComments: false, out _, out _, out string reason);
                    return reason;
                });
                if (root == null)
                {
                    warnings?.Add(where + ": ignored, not valid JSON (" + error + ")");
                    return null;
                }

                JToken file = root.GetValue("file", StringComparison.OrdinalIgnoreCase);
                if (file == null || file.Type == JTokenType.Null) return null;

                if (file.Type != JTokenType.String)
                {
                    warnings?.Add(where + ": \"file\" ignored, it is " + Tr.English(() => ConfigJson.Describe(file.Type)) + ", not a file name");
                    return null;
                }

                string name = file.Value<string>();
                if (!IsPlainJsonFileName(name))
                {
                    warnings?.Add(where + ": \"file\" ignored, \"" + name + "\" is not a plain .json file name in ModConfig");
                    return null;
                }

                return name;
            }
            catch (Exception e)
            {
                warnings?.Add(where + ": ignored (" + e.Message + ")");
                return null;
            }
        }

        /// <summary>
        /// A bare file name directly in <c>ModConfig</c> ending in <c>.json</c> (any case) with
        /// something before it: no slashes, no <c>..</c>, no characters invalid in a file name (or
        /// <c>:</c>), no leading or trailing white space.
        /// </summary>
        public static bool IsPlainJsonFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (!string.Equals(name, name.Trim(), StringComparison.Ordinal)) return false;
            if (name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0 || name.IndexOf(':') >= 0) return false;
            if (name.Contains("..", StringComparison.Ordinal)) return false;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
            return name.Length > ".json".Length && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Backslashes to slashes, and no leading <c>/</c> or <c>./</c>.</summary>
        public static string NormalizeEntryName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string normalized = name.Replace('\\', '/');
            while (normalized.StartsWith("./", StringComparison.Ordinal)) normalized = normalized.Substring(2);
            return normalized.TrimStart('/');
        }

        private static ModDeclarationTexts ReadZip(string zipPath, string modId, bool includeConfigLib, ICollection<string> warnings)
        {
            ModDeclarationTexts result = new ModDeclarationTexts();
            if (string.IsNullOrEmpty(zipPath)) return result;

            string zipName = Path.GetFileName(zipPath);

            try
            {
                using (FileStream stream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false))
                {
                    ZipArchiveEntry rootEntry = null;
                    ZipArchiveEntry assetEntry = null;
                    string assetName = AssetEntry(modId);
                    Dictionary<string, ZipArchiveEntry> configLibEntries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);

                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string name = NormalizeEntryName(entry.FullName);
                        if (rootEntry == null && string.Equals(name, RootEntry, StringComparison.OrdinalIgnoreCase)) rootEntry = entry;
                        else if (assetEntry == null && assetName != null && string.Equals(name, assetName, StringComparison.OrdinalIgnoreCase)) assetEntry = entry;
                        else if (includeConfigLib && ConfigLibDomain(name) != null && !configLibEntries.ContainsKey(name)) configLibEntries[name] = entry;
                    }

                    ZipArchiveEntry chosen = rootEntry ?? assetEntry;
                    if (chosen != null)
                    {
                        string at = zipName + "!" + NormalizeEntryName(chosen.FullName);
                        result.DeclarationText = ReadZipEntry(chosen, at, warnings);
                        if (result.DeclarationText != null) result.DeclarationFoundAt = at;
                    }

                    string configLibName = includeConfigLib ? ChooseConfigLibEntry(configLibEntries.Keys, modId) : null;
                    if (configLibName != null)
                    {
                        string at = zipName + "!" + configLibName;
                        try
                        {
                            result.ConfigLibText = ReadZipEntry(configLibEntries[configLibName], at, warnings);
                            if (result.ConfigLibText != null) result.ConfigLibFoundAt = at;
                        }
                        catch (Exception e)
                        {
                            warnings?.Add(at + ": could not be read (" + e.Message + ")");
                        }
                    }

                    return result;
                }
            }
            catch (Exception e)
            {
                warnings?.Add(zipName + ": could not look for " + FileName + " (" + e.Message + ")");
                return new ModDeclarationTexts();
            }
        }

        /// <summary>The entry's text, or null with a warning when it is over <see cref="MaxBytes"/>.</summary>
        private static string ReadZipEntry(ZipArchiveEntry entry, string at, ICollection<string> warnings)
        {
            if (entry.Length > MaxBytes)
            {
                warnings?.Add(at + ": ignored, larger than " + MaxBytes / 1024 + " KB");
                return null;
            }

            using (Stream entryStream = entry.Open())
            using (StreamReader reader = new StreamReader(entryStream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true))
            {
                return reader.ReadToEnd();
            }
        }

        private static ModDeclarationTexts ReadFolder(string folderPath, string modId, bool includeConfigLib, ICollection<string> warnings)
        {
            ModDeclarationTexts result = new ModDeclarationTexts();
            if (string.IsNullOrEmpty(folderPath)) return result;

            string folderName = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

            try
            {
                List<string> candidates = new List<string> { Path.Combine(folderPath, FileName) };
                if (IsSafeSegment(modId))
                {
                    candidates.Add(Path.Combine(folderPath, "assets", modId, "config", FileName));
                    string lower = modId.ToLowerInvariant();
                    if (!string.Equals(lower, modId, StringComparison.Ordinal))
                    {
                        candidates.Add(Path.Combine(folderPath, "assets", lower, "config", FileName));
                    }
                }

                foreach (string candidate in candidates)
                {
                    if (!File.Exists(candidate)) continue;

                    string at = folderName + "/" + Path.GetRelativePath(folderPath, candidate).Replace('\\', '/');
                    result.DeclarationText = ReadFolderFile(candidate, at, warnings);
                    if (result.DeclarationText != null) result.DeclarationFoundAt = at;
                    break;
                }
            }
            catch (Exception e)
            {
                warnings?.Add(folderName + ": could not look for " + FileName + " (" + e.Message + ")");
                result.DeclarationText = null;
                result.DeclarationFoundAt = null;
            }

            if (!includeConfigLib) return result;

            try
            {
                string assets = Path.Combine(folderPath, "assets");
                if (!Directory.Exists(assets)) return result;

                Dictionary<string, string> configLibFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string domainDir in Directory.EnumerateDirectories(assets))
                {
                    string file = Path.Combine(domainDir, "config", ConfigLibFileName);
                    if (!File.Exists(file)) continue;

                    string name = "assets/" + Path.GetFileName(domainDir) + "/config/" + ConfigLibFileName;
                    if (ConfigLibDomain(name) != null && !configLibFiles.ContainsKey(name)) configLibFiles[name] = file;
                }

                string chosen = ChooseConfigLibEntry(configLibFiles.Keys, modId);
                if (chosen != null)
                {
                    string at = folderName + "/" + chosen;
                    result.ConfigLibText = ReadFolderFile(configLibFiles[chosen], at, warnings);
                    if (result.ConfigLibText != null) result.ConfigLibFoundAt = at;
                }
            }
            catch (Exception e)
            {
                warnings?.Add(folderName + ": could not look for " + ConfigLibFileName + " (" + e.Message + ")");
                result.ConfigLibText = null;
                result.ConfigLibFoundAt = null;
            }

            return result;
        }

        /// <summary>The file's text, or null with a warning when it is over <see cref="MaxBytes"/>.</summary>
        private static string ReadFolderFile(string path, string at, ICollection<string> warnings)
        {
            FileInfo info = new FileInfo(path);
            if (info.Length > MaxBytes)
            {
                warnings?.Add(at + ": ignored, larger than " + MaxBytes / 1024 + " KB");
                return null;
            }

            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true))
            {
                return reader.ReadToEnd();
            }
        }

        /// <summary>A mod id usable as one path segment: non-empty, no slashes, not <c>.</c> or <c>..</c>.</summary>
        private static bool IsSafeSegment(string modId)
        {
            if (string.IsNullOrWhiteSpace(modId) || modId == "." || modId == "..") return false;
            return modId.IndexOf('/') < 0 && modId.IndexOf('\\') < 0 && modId.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }
    }
}
