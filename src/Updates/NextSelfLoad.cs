using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using BetterMods.Profiles;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods.Updates
{
    /// <summary>
    /// Which BetterMods copy the next world load would pick, read from disk, because the menu's mod
    /// list misses a file added since it was built. It only says which copy; whether that needs a
    /// restart is for <see cref="LoadedModVersions.NeedsRestart(string, bool, string)"/>.
    /// <para>
    /// The game's rules, read from the 1.23.0 decompile (<c>SystemModHandler.cs:158-207</c> and
    /// <c>ModLoader</c>): every <c>.zip</c>, and every folder with a file named exactly
    /// <c>modinfo.json</c>, directly in a mod path, except names starting with a dot, by file name
    /// (<c>CollectMods</c>, <c>ModLoader.cs:305-328</c>; <c>ModContainer.GetSourceType</c>,
    /// <c>:79-90</c>); <c>DisableMods</c>' exact match; of what is left, the newest
    /// (<c>CheckDuplicateModIDMods</c>, by <c>ModInfo</c>'s own order). Only then is that one copy
    /// tested for its <c>game</c> dependency, the blocklist and its side (<c>ModLoader.cs:148-207</c>),
    /// and if it fails, no copy loads.
    /// </para>
    /// <para>
    /// Not covered: loose <c>.dll</c> and <c>.cs</c> files, dependencies other than <c>game</c>, and a
    /// server's own mod folder and mod rules.
    /// </para>
    /// <para>
    /// <b>For a server the order is different</b> (1.23 <c>SystemModHandler.cs:58-59,150</c>): the
    /// duplicates are sorted out BEFORE <c>ClientSettings.DisabledMods</c> is applied, and only the
    /// newest copy of all goes on to <c>LoadMods</c>. So if that copy is disabled, as after a
    /// rollback, no copy loads. A server only reports mods with a server side
    /// (1.23 <c>ServerMain.cs:4916</c>), so it never changes this for BetterMods.
    /// </para>
    /// <para>Main thread only. Files that have not changed are not opened again.</para>
    /// </summary>
    internal static class NextSelfLoad
    {
        private const string ModInfoFile = "modinfo.json";
        private const long MaxModInfoBytes = 1024 * 1024;

        /// <summary>What one file or folder held, and the stamp it had then.</summary>
        private sealed class Entry
        {
            public long Length;
            public DateTime Written;
            public DateTime Created;

            /// <summary>Null when it is not a BetterMods copy.</summary>
            public ModInfo Info;

            public bool IsCurrent(FileInfo source)
            {
                return Length == source.Length && Written == source.LastWriteTimeUtc && Created == source.CreationTimeUtc;
            }
        }

        private static Dictionary<string, Entry> cache = new Dictionary<string, Entry>(StringComparer.Ordinal);

        /// <summary>
        /// True when the answer is known: <paramref name="version"/>, or null when no copy would load.
        /// False, with <paramref name="problem"/>, when it could not be worked out. Never throws.
        /// <para>
        /// Every copy found is passed to <see cref="ProfileStore.NoteInstalledShared"/>, so a choice
        /// made while the mod list is out of date covers it too. That only updates a list in memory.
        /// </para>
        /// </summary>
        public static bool TryRead(out string version, out string problem, bool forServer = false)
        {
            return TryReadCopy(out version, out string _, out problem, forServer);
        }

        /// <summary>
        /// <see cref="TryRead"/>, plus <paramref name="path"/>: the file or folder (its full path, as listed
        /// by <c>DirectoryInfo.GetFileSystemInfos</c>) the next start loads, or null when no copy would load.
        /// Of two copies of the newest version, the first by file name - the order the game sorts them in,
        /// kept by the stable sort below (the startup hook stands down on such a tie; the game keeps that one).
        /// Purging BetterMods itself keeps this copy (<see cref="SelfPurgeRules"/>). Never throws.
        /// </summary>
        public static bool TryReadCopy(out string version, out string path, out string problem, bool forServer = false)
        {
            version = null;
            path = null;
            problem = null;

            try
            {
                if (!ProfileStore.TryGetLiveDisabledMods(out List<string> live))
                {
                    problem = "the disabled-mods setting cannot be read";
                    return false;
                }

                List<KeyValuePair<string, ModInfo>> copies = FindCopies();
                foreach (KeyValuePair<string, ModInfo> copy in copies) ProfileStore.NoteInstalledShared(KeyOf(copy.Value), copy.Key);

                // The same copies are compared as in the game. ModInfo's order throws on a version it
                // cannot split; that is unknown, not a guess.
                KeyValuePair<string, ModInfo> next = copies
                    .Where(copy => forServer || !SharedModRule.IsDisabled(live, KeyOf(copy.Value)))
                    .OrderBy(copy => copy.Value)
                    .FirstOrDefault();

                if (next.Value != null && !SharedModRule.IsDisabled(live, KeyOf(next.Value)) && WouldLoad(next.Value))
                {
                    version = next.Value.Version;
                    path = next.Key;
                }

                return true;
            }
            catch (Exception e)
            {
                version = null;
                path = null;
                problem = "the installed copies cannot be read (" + e.Message + ")";
                return false;
            }
        }

        private static string KeyOf(ModInfo info) => info.ModID + "@" + info.Version;

        private static bool WouldLoad(ModInfo info)
        {
            if (ModUpdateService.IsReleaseBlocked(info.ModID, info.Version)) return false;
            // Always true on 1.22 (no side filter at load); a game version that turns off a copy
            // whose side excludes the client makes this a real test.
            if (!InstalledModScanner.LoadsClientSide(info)) return false;

            // BetterMods declares only a "game" dependency. If that ever changes, this has to check the
            // new ones too: the game would not load a copy whose other dependencies are not met.
            IEnumerable<KeyValuePair<string, string>> dependencies = (info.Dependencies ?? new List<ModDependency>())
                .Where(d => d != null)
                .Select(d => new KeyValuePair<string, string>(d.ModID, d.Version));

            return SelfUpdateRules.GameRequirementProblem(dependencies, ModUpdateService.GameVersionChecked, DependencyRules.Satisfies) == null;
        }

        /// <summary>Path to <c>ModInfo</c> of every BetterMods copy, in the game's order.</summary>
        private static List<KeyValuePair<string, ModInfo>> FindCopies()
        {
            Dictionary<string, Entry> seen = new Dictionary<string, Entry>(StringComparer.Ordinal);
            List<KeyValuePair<string, ModInfo>> copies = new List<KeyValuePair<string, ModInfo>>();

            foreach (FileSystemInfo item in ModEntries())
            {
                bool folder = item is DirectoryInfo;
                FileInfo source = folder ? ModInfoIn((DirectoryInfo)item) : (FileInfo)item;
                if (source == null || !source.Exists) continue;

                cache.TryGetValue(item.FullName, out Entry entry);
                if (entry == null || !entry.IsCurrent(source))
                {
                    // Not knowing matters only for what looks like, or was, a BetterMods copy.
                    bool matters = entry?.Info != null || item.Name.Contains(SharedModRule.ModId, StringComparison.OrdinalIgnoreCase);
                    entry = Read(source, folder, matters);
                }

                if (entry == null) continue;

                seen[item.FullName] = entry;
                if (entry.Info != null) copies.Add(new KeyValuePair<string, ModInfo>(item.FullName, entry.Info));
            }

            cache = seen;
            return copies;
        }

        /// <summary>
        /// Null when the folder is not a mod. The name has to match exactly, as in the game, even where
        /// the file system ignores case.
        /// </summary>
        private static FileInfo ModInfoIn(DirectoryInfo folder)
        {
            return folder.EnumerateFiles(ModInfoFile).FirstOrDefault(file => string.Equals(file.Name, ModInfoFile, StringComparison.Ordinal));
        }

        /// <summary><c>ModLoader</c>'s constructor and <c>CollectMods</c>. A folder that cannot be listed is the caller's problem.</summary>
        private static IEnumerable<FileSystemInfo> ModEntries()
        {
            List<string> paths = new List<string>(ClientSettings.ModPaths);
            paths.AddRange(ScreenManager.ParsedArgs.AddModPath ?? Enumerable.Empty<string>());

            return paths
                .Select(path => new DirectoryInfo(Path.IsPathRooted(path) ? path : Path.Combine(GamePaths.Binaries, path)))
                .GroupBy(dir => dir.FullName.ToLowerInvariant())
                .Select(group => group.First())
                .Where(dir => dir.Exists)
                .SelectMany(dir => dir.GetFileSystemInfos())
                .Where(item => !item.Name.StartsWith('.'))
                .Where(item => item is DirectoryInfo || string.Equals(Path.GetExtension(item.Name), ".zip", StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Null when the file is in use or not accessible just now, so it is tried again next time -
        /// or the exception itself when <paramref name="matters"/>. Anything the game could not use
        /// either (no or broken <c>modinfo.json</c>, not a zip) is simply not a copy.
        /// </summary>
        private static Entry Read(FileInfo source, bool folder, bool matters)
        {
            // Stamped before reading: a change in between is read again next time.
            Entry entry = new Entry { Length = source.Length, Written = source.LastWriteTimeUtc, Created = source.CreationTimeUtc };

            try
            {
                string json = ReadModInfo(source.FullName, folder);
                ModInfo info = json == null ? null : JsonConvert.DeserializeObject<ModInfo>(json);

                // Exact, like the game: another case is another mod.
                if (string.Equals(info?.ModID, SharedModRule.ModId, StringComparison.Ordinal)) entry.Info = info;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                if (matters) throw;
                return null;
            }
            catch (Exception)
            {
                // Not a copy; see above.
            }

            return entry;
        }

        private static string ReadModInfo(string path, bool folder)
        {
            using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (folder) return file.Length > MaxModInfoBytes ? null : ReadText(file);

            using ZipArchive zip = new ZipArchive(file, ZipArchiveMode.Read);
            ZipArchiveEntry entry = zip.GetEntry(ModInfoFile);
            if (entry == null || entry.Length > MaxModInfoBytes) return null;

            using Stream stream = entry.Open();
            return ReadText(stream);
        }

        private static string ReadText(Stream stream)
        {
            using StreamReader reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
