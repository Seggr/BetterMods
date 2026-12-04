using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace BetterMods.Config
{
    /// <summary>
    /// Finds and reads a mod's <c>bettermods-config.json</c> from the mod itself, without extracting
    /// anything.
    /// <para>
    /// Two places are looked at, and the first wins: the mod root, next to <c>modinfo.json</c>
    /// (<see cref="RootEntry"/>), then <c>assets/&lt;modid&gt;/config/bettermods-config.json</c>
    /// (<see cref="AssetEntry"/>). A zip is read with <c>System.IO.Compression</c> through a stream
    /// opened with <c>FileShare.ReadWrite | Delete</c>; the game itself only opens a mod zip inside a
    /// <c>using</c> at menu time (<c>ModContainer.LoadModInfo</c>) and at unpack, so nothing should
    /// hold it, and the shared open keeps the read working even if something does. Zip entry names
    /// match case-insensitively with either slash, as the game's own <c>modinfo.json</c> lookup
    /// (SharpZipLib <c>ZipFile.GetEntry</c>) is understood to - not checked against the shipped dll.
    /// </para>
    /// <para>Game-free; never throws. A problem is a warning and a null result.</para>
    /// </summary>
    public static class ModDeclarationReader
    {
        public const string FileName = "bettermods-config.json";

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
        /// <c>mymod.zip!assets/mymod/config/bettermods-config.json</c>.
        /// </summary>
        public static string ReadText(string sourcePath, bool isZip, string modId, out string foundAt, ICollection<string> warnings)
        {
            return isZip
                ? ReadFromZip(sourcePath, modId, out foundAt, warnings)
                : ReadFromFolder(sourcePath, modId, out foundAt, warnings);
        }

        public static string ReadFromZip(string zipPath, string modId, out string foundAt, ICollection<string> warnings)
        {
            foundAt = null;
            if (string.IsNullOrEmpty(zipPath)) return null;

            string zipName = Path.GetFileName(zipPath);

            try
            {
                using (FileStream stream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false))
                {
                    ZipArchiveEntry rootEntry = null;
                    ZipArchiveEntry assetEntry = null;
                    string assetName = AssetEntry(modId);

                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        string name = NormalizeEntryName(entry.FullName);
                        if (rootEntry == null && string.Equals(name, RootEntry, StringComparison.OrdinalIgnoreCase)) rootEntry = entry;
                        else if (assetEntry == null && assetName != null && string.Equals(name, assetName, StringComparison.OrdinalIgnoreCase)) assetEntry = entry;
                    }

                    ZipArchiveEntry chosen = rootEntry ?? assetEntry;
                    if (chosen == null) return null;

                    string at = zipName + "!" + NormalizeEntryName(chosen.FullName);
                    if (chosen.Length > MaxBytes)
                    {
                        warnings?.Add(at + ": ignored, larger than " + MaxBytes / 1024 + " KB");
                        return null;
                    }

                    using (Stream entryStream = chosen.Open())
                    using (StreamReader reader = new StreamReader(entryStream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true))
                    {
                        string text = reader.ReadToEnd();
                        foundAt = at;
                        return text;
                    }
                }
            }
            catch (Exception e)
            {
                warnings?.Add(zipName + ": could not look for " + FileName + " (" + e.Message + ")");
                return null;
            }
        }

        public static string ReadFromFolder(string folderPath, string modId, out string foundAt, ICollection<string> warnings)
        {
            foundAt = null;
            if (string.IsNullOrEmpty(folderPath)) return null;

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
                    FileInfo info = new FileInfo(candidate);
                    if (!info.Exists) continue;

                    string at = folderName + "/" + Path.GetRelativePath(folderPath, candidate).Replace('\\', '/');
                    if (info.Length > MaxBytes)
                    {
                        warnings?.Add(at + ": ignored, larger than " + MaxBytes / 1024 + " KB");
                        return null;
                    }

                    using (FileStream stream = new FileStream(candidate, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (StreamReader reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true))
                    {
                        string text = reader.ReadToEnd();
                        foundAt = at;
                        return text;
                    }
                }

                return null;
            }
            catch (Exception e)
            {
                warnings?.Add(folderName + ": could not look for " + FileName + " (" + e.Message + ")");
                return null;
            }
        }

        /// <summary>Backslashes to slashes, and no leading <c>/</c> or <c>./</c>.</summary>
        public static string NormalizeEntryName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string normalized = name.Replace('\\', '/');
            while (normalized.StartsWith("./", StringComparison.Ordinal)) normalized = normalized.Substring(2);
            return normalized.TrimStart('/');
        }

        /// <summary>A mod id usable as one path segment: non-empty, no slashes, not <c>.</c> or <c>..</c>.</summary>
        private static bool IsSafeSegment(string modId)
        {
            if (string.IsNullOrWhiteSpace(modId) || modId == "." || modId == "..") return false;
            return modId.IndexOf('/') < 0 && modId.IndexOf('\\') < 0 && modId.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }
    }
}
