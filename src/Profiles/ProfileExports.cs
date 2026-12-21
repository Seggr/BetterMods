using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BetterMods.Localization;
using BetterMods.Updates;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.Client;
using Vintagestory.Common;

namespace BetterMods.Profiles
{
    /// <summary>One file in the export folder, as the import chooser lists it.</summary>
    public sealed class ProfileExportFile
    {
        public string Path;
        public string FileName;
        public DateTime ModifiedUtc;
    }

    /// <summary>
    /// The game-side half of sharing profiles: building a <see cref="SharedProfile"/> from a profile's
    /// rows, the <c>&lt;data&gt;\ProfileExports</c> folder (atomic writes, never overwriting), reading a
    /// file from it, and the clipboard. The format itself is <see cref="ProfileShareFormat"/>.
    /// <para>Every method is total: failures are logged and come back as a null result plus a reason.</para>
    /// </summary>
    public static class ProfileExports
    {
        public const string FolderName = "ProfileExports";

        /// <summary>How many files the import chooser lists (newest first).</summary>
        public const int MaxListedFiles = 15;

        /// <summary>
        /// <c>&lt;data&gt;\ProfileExports</c>, built by hand like <c>CustomPlaystyles.Folder</c> because the
        /// main menu's <c>MainMenuAPI.GetOrCreateDataPath</c> throws. Follows <c>--dataPath</c>. Null when
        /// the game has not set its data path.
        /// </summary>
        public static string Folder
        {
            get
            {
                string data = GamePaths.DataPath;
                return string.IsNullOrEmpty(data) ? null : System.IO.Path.Join(data, FolderName);
            }
        }

        // ---------------------------------------------------------------- export

        /// <summary>
        /// The shared form of a profile: every group that is ON, at its selected version, minus the
        /// game-provided mods (bundled ids and anything with <c>ModInfo.CoreMod</c>) and BetterMods
        /// itself - the importer has those already and they are never downloaded.
        /// </summary>
        public static SharedProfile Build(string profileName, IEnumerable<ModVersionGroup> groups)
        {
            SharedProfile shared = new SharedProfile
            {
                Name = ModUpdateRules.DisplayLine(profileName, ProfileShareFormat.MaxNameLength),
                GameVersion = ModUpdateService.GameVersionChecked ?? "",
                ExportedBy = "BetterMods " + (PatchBootstrap.RunningVersion() ?? "unknown")
            };

            foreach (ModVersionGroup group in groups ?? Enumerable.Empty<ModVersionGroup>())
            {
                if (group == null || !group.Enabled) continue;
                if (ProfileShareFormat.IsReservedModId(group.ModId) || IsCore(group)) continue;

                ModInfo info = group.Selected?.Info;
                string version = info?.Version;
                if (!ProfileShareFormat.IsValidModId(group.ModId) || !ProfileShareFormat.IsValidVersion(version)) continue;

                shared.Mods.Add(new SharedProfileMod { ModId = group.ModId, Version = version, Name = info?.Name ?? "" });
            }

            return shared;
        }

        public static bool IsCore(ModVersionGroup group)
        {
            if (group == null) return false;
            if (ModUpdateRules.IsBundledModId(group.ModId)) return true;

            foreach (ModContainer mod in group.Versions)
            {
                if (mod?.Info != null && mod.Info.CoreMod) return true;
            }

            return false;
        }

        /// <summary>
        /// Writes <paramref name="json"/> to a new file in <see cref="Folder"/> named after
        /// <paramref name="profileName"/> (<c>slug.json</c>, else <c>slug-2.json</c>, ...): temp file
        /// in the same folder, then moved into place WITHOUT overwriting - a name taken in the meantime
        /// is retried with the next suffix. Returns the full path, or null with <paramref name="error"/>.
        /// </summary>
        public static string Write(string profileName, string json, out string error)
        {
            error = null;
            string temp = null;

            try
            {
                string folder = Folder;
                if (folder == null || json == null)
                {
                    error = Tr.T("the game's data folder is not known");
                    return null;
                }

                Directory.CreateDirectory(folder);
                string slug = ProfileShareFormat.MakeSlug(profileName);

                temp = System.IO.Path.Join(folder, "." + slug + "." + Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllText(temp, json, new UTF8Encoding(false));

                for (int attempt = 0; attempt < 5; attempt++)
                {
                    List<string> taken = Directory.EnumerateFiles(folder).Select(System.IO.Path.GetFileName).ToList();
                    string fileName = ProfileShareFormat.FreeFileName(slug, taken);
                    if (fileName == null) break;

                    string target = System.IO.Path.Join(folder, fileName);
                    try
                    {
                        File.Move(temp, target, overwrite: false);
                        temp = null;
                        BetterModsModSystem.Logger?.Notification("[BetterMods] Exported profile '" + profileName + "' to " + target);
                        return target;
                    }
                    catch (IOException) when (File.Exists(target))
                    {
                        // Taken between the listing and the move; try the next free name.
                    }
                }

                error = Tr.T("no free file name in {0}", FolderName);
                return null;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Exporting a profile failed.");
                BetterModsModSystem.Logger?.Error(e);
                error = Tr.T("the file could not be written ({0})", ModUpdateRules.DisplayLine(e.Message, 120));
                return null;
            }
            finally
            {
                if (temp != null)
                {
                    try
                    {
                        if (File.Exists(temp)) File.Delete(temp);
                    }
                    catch (Exception)
                    {
                        // A stray dot-file is harmless: the chooser lists *.json only.
                    }
                }
            }
        }

        // ---------------------------------------------------------------- import files

        /// <summary>
        /// The <c>*.json</c> files directly in <see cref="Folder"/>, newest first, at most
        /// <see cref="MaxListedFiles"/>. Dot-files, links and files over the size cap are left out.
        /// Empty when the folder does not exist or cannot be read.
        /// </summary>
        public static List<ProfileExportFile> ListFiles()
        {
            List<ProfileExportFile> files = new List<ProfileExportFile>();

            try
            {
                string folder = Folder;
                if (folder == null || !Directory.Exists(folder)) return files;

                foreach (string path in Directory.EnumerateFiles(folder, "*" + ProfileShareFormat.Extension, SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        string name = System.IO.Path.GetFileName(path);
                        if (string.IsNullOrEmpty(name) || name.StartsWith(".", StringComparison.Ordinal)) continue;
                        if (!name.EndsWith(ProfileShareFormat.Extension, StringComparison.OrdinalIgnoreCase)) continue;

                        FileInfo info = new FileInfo(path);
                        if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        if (info.Length > ProfileShareFormat.MaxFileBytes) continue;

                        files.Add(new ProfileExportFile { Path = info.FullName, FileName = name, ModifiedUtc = info.LastWriteTimeUtc });
                    }
                    catch (Exception)
                    {
                        // One unreadable entry does not hide the others.
                    }
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not list " + FolderName + ": " + e.Message);
            }

            return files
                .OrderByDescending(f => f.ModifiedUtc)
                .ThenBy(f => f.FileName, StringComparer.OrdinalIgnoreCase)
                .Take(MaxListedFiles)
                .ToList();
        }

        /// <summary>
        /// Reads and parses one file - only after checking it is a plain file directly inside
        /// <see cref="Folder"/> and within <see cref="ProfileShareFormat.MaxFileBytes"/>; the read itself
        /// stops after <see cref="ProfileShareFormat.MaxChars"/> + 1 characters and refuses a longer
        /// text. Null with <paramref name="error"/> otherwise.
        /// </summary>
        public static SharedProfile Read(string path, out string error)
        {
            error = null;

            try
            {
                string folder = Folder;
                string full = path == null ? null : System.IO.Path.GetFullPath(path);
                if (folder == null || full == null || !PathsEqual(System.IO.Path.GetDirectoryName(full), folder))
                {
                    error = Tr.T("the file is not in the {0} folder", FolderName);
                    return null;
                }

                FileInfo info = new FileInfo(full);
                if (!info.Exists)
                {
                    error = Tr.T("the file is gone");
                    return null;
                }

                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    error = Tr.T("the file is a link");
                    return null;
                }

                // Cheap early refusal; the capped read below is what actually bounds the text.
                if (info.Length > ProfileShareFormat.MaxFileBytes)
                {
                    error = TooLarge;
                    return null;
                }

                string text = ReadCapped(full, ProfileShareFormat.MaxChars);
                if (text == null)
                {
                    error = TooLarge;
                    return null;
                }

                return ProfileShareFormat.Parse(text, out error);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not read the profile file " + path + ": " + e.Message);
                error = Tr.T("it could not be read ({0})", ModUpdateRules.DisplayLine(e.Message, 120));
                return null;
            }
        }

        private static string TooLarge => Tr.T("it is larger than {0} KB", ProfileShareFormat.MaxChars / 1024);

        /// <summary>
        /// The file's text (UTF-8, or whatever its byte-order mark says; the mark itself is not part of
        /// the text), reading at most <paramref name="maxChars"/> + 1 characters - null when there are
        /// more than <paramref name="maxChars"/>. Throws on I/O errors.
        /// </summary>
        private static string ReadCapped(string path, int maxChars)
        {
            using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using StreamReader reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);

            char[] buffer = new char[maxChars + 1];
            int total = 0;
            while (total < buffer.Length)
            {
                int read = reader.Read(buffer, total, buffer.Length - total);
                if (read <= 0) break;
                total += read;
            }

            return total > maxChars ? null : new string(buffer, 0, total);
        }

        /// <summary>
        /// Opens <see cref="Folder"/> (created first) in the system file browser through the game's own
        /// <c>NetUtil.OpenUrlInBrowser</c> (explorer on Windows, xdg-open / open elsewhere). False on
        /// failure. Never throws.
        /// </summary>
        public static bool OpenFolder()
        {
            try
            {
                string folder = Folder;
                if (folder == null) return false;

                Directory.CreateDirectory(folder);
                NetUtil.OpenUrlInBrowser(folder);
                return true;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not open " + FolderName + ": " + e.Message);
                return false;
            }
        }

        // ---------------------------------------------------------------- clipboard

        /// <summary>
        /// Puts <paramref name="text"/> on the clipboard: <c>capi.Forms</c> in a world,
        /// <c>ScreenManager.Platform.XPlatInterface</c> in the main menu (both verified in the 1.22.0 and
        /// 1.22.7 dlls, see NOTES). False on failure. Never throws.
        /// </summary>
        public static bool TrySetClipboard(string text, ICoreClientAPI capi = null)
        {
            try
            {
                var platform = capi?.Forms ?? ScreenManager.Platform?.XPlatInterface;
                if (platform == null) return false;

                platform.SetClipboardText(text ?? "");
                return true;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not set the clipboard: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// The clipboard's text, or null when it is empty, not text, or unreadable. Text longer than
        /// <see cref="ProfileShareFormat.MaxChars"/> is dropped at once: null, with
        /// <paramref name="tooLarge"/> set. Never throws.
        /// </summary>
        public static string TryGetClipboard(out bool tooLarge, ICoreClientAPI capi = null)
        {
            tooLarge = false;

            try
            {
                var platform = capi?.Forms ?? ScreenManager.Platform?.XPlatInterface;
                string text = platform?.GetClipboardText();
                if (text != null && text.Length > ProfileShareFormat.MaxChars)
                {
                    tooLarge = true;
                    return null;
                }

                return text;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not read the clipboard: " + e.Message);
                return null;
            }
        }

        private static bool PathsEqual(string a, string b)
        {
            if (a == null || b == null) return false;

            string left = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(a));
            string right = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(b));
            return string.Equals(left, right, OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal);
        }
    }
}
