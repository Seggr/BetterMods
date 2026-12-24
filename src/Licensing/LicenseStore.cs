using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterMods.Hook;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Startup;
using Vintagestory.API.Config;

namespace BetterMods.Licensing
{
    /// <summary>
    /// The game's side of <see cref="LicenseReader"/> and <see cref="LicenseRecords"/>: where the record is,
    /// which mods are installed, what was read already, and the log. Usable from the startup hook on, from
    /// any thread. Never throws: what cannot be checked is not asked about, and the log says so.
    /// </summary>
    internal static class LicenseStore
    {
        private sealed class CachedInfo
        {
            public DateTime Written;
            public long Length;
            public LicenseInfo Info;
        }

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, CachedInfo> Zips = new Dictionary<string, CachedInfo>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Logged = new HashSet<string>(StringComparer.Ordinal);
        private static LicenseRecords records;

        /// <summary><c>ModConfig\BetterMods\license-acceptances.json</c>.</summary>
        public static string RecordPath => Path.GetFullPath(Path.Combine(GamePaths.ModConfig, "BetterMods", "license-acceptances.json"));

        private static LicenseRecords Records
        {
            get
            {
                lock (Sync)
                {
                    return records ??= new LicenseRecords(RecordPath, () => DateTime.UtcNow, problem => StartupLog.Error("[BetterMods] " + problem));
                }
            }
        }

        // ---------------------------------------------------------------- one mod

        /// <summary>
        /// The license of the mod in a zip or folder, or null when there is nothing there to read. A zip is
        /// read once and again only after it changed. A declaration that cannot be used is logged, once.
        /// </summary>
        public static LicenseInfo Inspect(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;

            try
            {
                FileInfo file = new FileInfo(path);
                bool isZip = file.Exists;
                if (!isZip && !Directory.Exists(path)) return null;

                lock (Sync)
                {
                    if (isZip && Zips.TryGetValue(path, out CachedInfo cached) && cached.Written == file.LastWriteTimeUtc && cached.Length == file.Length)
                    {
                        return cached.Info;
                    }
                }

                LicenseInfo info = LicenseReader.Read(path);
                if (info.Problem != null)
                {
                    LogOnce(info.ModId == null && !info.Transient
                        ? "[BetterMods] Could not read the mod '" + path + "', so it is not known whether it has a license to accept, and none was asked for: " + info.Problem + "."
                        : info.Transient
                        ? "[BetterMods] Could not check whether " + info + " ('" + path + "') has a license to accept, so it was not asked for: " + info.Problem + "."
                        : "[BetterMods] The mod " + info + " declares a license that cannot be shown, so it was not asked for and nothing was recorded: " +
                          info.Problem + ". This is a mistake in that mod, for its author to fix ('" + path + "').");
                }

                lock (Sync)
                {
                    if (isZip && !info.Transient) Zips[path] = new CachedInfo { Written = file.LastWriteTimeUtc, Length = file.Length, Info = info };
                }

                return info;
            }
            catch (Exception e)
            {
                LogFailure(e);
                return null;
            }
        }

        /// <summary>
        /// The texts of <paramref name="info"/>, which has a declaration, in the language the game is set to now.
        /// Read from the mod each time: call it once, when a prompt is built, and keep the result. A
        /// translation that cannot be used is logged, once, and the English text is there instead.
        /// </summary>
        public static LicenseTexts TextsOf(LicenseInfo info)
        {
            try
            {
                LicenseTexts texts = LicenseReader.ReadTexts(info, Lang.CurrentLocale);
                foreach (string problem in texts.Problems)
                {
                    LogOnce("[BetterMods] The mod " + info + " has a translated license text that cannot be shown, so the English one is: " + problem +
                            ". This is a mistake in that mod, for its author to fix ('" + info.Path + "').");
                }

                if (texts.Failure != null)
                {
                    StartupLog.Notification("[BetterMods] The license of " + info + " ('" + info.Path + "') was not checked for a translation, so it is shown in English: " +
                                            texts.Failure + ".");
                }

                return texts;
            }
            catch (Exception e)
            {
                StartupLog.Error("[BetterMods] The license of " + info + " could not be checked for a translation, so it is shown in English.");
                StartupLog.Error(e);
                return LicenseTexts.English(info);
            }
        }

        public static LicenseStatus StatusOf(LicenseInfo info)
        {
            try
            {
                if (info?.ModId == null) return info?.Problem != null ? LicenseStatus.Unreadable : LicenseStatus.NotDeclared;

                // BetterMods never asks about itself.
                if (SharedModRule.IsShared(info.ModId)) return LicenseStatus.NotDeclared;
                if (info.Problem != null) return LicenseStatus.Unreadable;

                return info.Declaration == null ? LicenseStatus.NotDeclared : Records.StatusOf(info.ModId, info.Fingerprint);
            }
            catch (Exception e)
            {
                LogFailure(e);
                return LicenseStatus.Unreadable;
            }
        }

        public static bool MustAsk(LicenseInfo info) => LicenseRules.MustAsk(StatusOf(info));

        /// <summary>Records the player's Accept. False, with the reason, when it could not be saved and only holds until the game is closed.</summary>
        /// <param name="info">The license.</param>
        /// <param name="error">The reason.</param>
        /// <param name="shown">The texts the player was shown; null for the English ones.</param>
        public static bool Accept(LicenseInfo info, out TrMessage error, LicenseTexts shown = null)
        {
            try
            {
                if (Records.Accept(info, out error, shown))
                {
                    StartupLog.Notification("[BetterMods] The player accepted the license (" + info.Declaration.Type + ") of " + info + ".");
                    return true;
                }
            }
            catch (Exception e)
            {
                LogFailure(e);
                error = TrMessage.Raw(e.Message);
            }

            StartupLog.Error("[BetterMods] The player accepted the license of " + info + ", but that could not be saved to " + RecordPath + ": " + error.English);
            return false;
        }

        /// <summary>
        /// For the early load, which runs before anything can be asked: whether <paramref name="path"/>'s
        /// license is known to be accepted, or it has none. One that cannot be read counts as none, as
        /// everywhere; a record that cannot be read does not count as accepted, since waiting costs nothing.
        /// </summary>
        public static bool AllowsEarlyLoad(string path)
        {
            LicenseInfo info = Inspect(path);
            if (info == null || info.Problem != null) return true;

            LicenseStatus status = StatusOf(info);
            return status == LicenseStatus.Accepted || status == LicenseStatus.NotDeclared;
        }

        // ---------------------------------------------------------------- all mods

        /// <summary>
        /// Every zip and folder mod in the game's mod paths right now, plus those in
        /// <paramref name="extraFolder"/>. Read from disk, not from the menu's mod list, which does not know
        /// a file copied in since it was built.
        /// </summary>
        public static List<LicenseInfo> Installed(string extraFolder = null)
        {
            List<LicenseInfo> found = new List<LicenseInfo>();
            try
            {
                List<string> roots = HookPaths.ModSearchPaths();
                if (extraFolder != null) roots.Add(extraFolder);
                foreach (string root in roots) found.AddRange(InFolder(root));
            }
            catch (Exception e)
            {
                LogFailure(e);
            }

            return found;
        }

        public static List<LicenseInfo> InFolder(string root)
        {
            List<LicenseInfo> found = new List<LicenseInfo>();
            try
            {
                DirectoryInfo folder = new DirectoryInfo(root);
                if (!folder.Exists) return found;

                foreach (FileSystemInfo entry in folder.GetFileSystemInfos())
                {
                    if (entry is FileInfo && !entry.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsPassedOver(entry)) continue;

                    LicenseInfo info = Inspect(entry.FullName);
                    if (info?.ModId != null) found.Add(info);
                }
            }
            catch (Exception e)
            {
                LogFailure(e);
            }

            return found;
        }

        /// <summary>
        /// New in 1.23 (<c>ModLoader.CollectMods</c>, <c>ModContainer.GetSourceType</c>): a name that starts with a dot
        /// is no mod, nor is a folder without a <c>modinfo.json</c> in exactly that spelling. Taking one for a mod
        /// could hide the copy that does load.
        /// </summary>
        private static bool IsPassedOver(FileSystemInfo entry)
        {
            if (entry.Name.StartsWith('.')) return true;

            try
            {
                return entry is DirectoryInfo folder && !folder.EnumerateFiles("modinfo.json").Any(file => file.Name == "modinfo.json");
            }
            catch (Exception)
            {
                // Inspect says what is wrong with it.
                return false;
            }
        }

        // ---------------------------------------------------------------- the log

        public static void LogOnce(string message)
        {
            lock (Sync)
            {
                if (!Logged.Add(message)) return;
            }

            StartupLog.Error(message);
        }

        public static void LogFailure(Exception e)
        {
            StartupLog.Error("[BetterMods] The mod license check failed, so nothing was asked and nothing is held back because of it.");
            StartupLog.Error(e);
        }
    }
}
