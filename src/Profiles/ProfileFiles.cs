using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Config;

namespace BetterMods.Profiles
{
    /// <summary>One profile file read from the profiles folder.</summary>
    public sealed class LoadedProfileFile
    {
        public string FileName;
        public ModProfile Profile;
    }

    /// <summary>
    /// The disk side of the one-file-per-profile store: <c>&lt;ModConfig&gt;\BetterMods\Profiles\</c>, flat,
    /// next to the startup hook's folder (<c>StartupHookInstaller.HookDirectory</c>). Names and rules are
    /// <see cref="ProfileFileRules"/>; when to write what is <see cref="ProfileStore"/>'s business.
    /// <para>
    /// Never throws. A file that cannot be read or parsed is skipped and logged - and since only files
    /// the store itself loaded are ever written, it is never overwritten or deleted. Every write is
    /// atomic (flushed temp file, then replace). A deleted profile's file is RENAMED to
    /// <c>&lt;file&gt;.deleted</c> in the same folder, never removed.
    /// </para>
    /// </summary>
    public static class ProfileFiles
    {
        /// <summary><c>&lt;ModConfig&gt;\BetterMods\Profiles</c>, absolute. Honours <c>--dataPath</c>.</summary>
        public static string Folder => Path.GetFullPath(Path.Combine(GamePaths.ModConfig, "BetterMods", "Profiles"));

        /// <summary>
        /// Reads every profile file (<see cref="ProfileFileRules.IsProfileFileName"/>), in file-name order
        /// (ordinal, case-insensitive) so Id repair is deterministic. A missing folder is an empty answer.
        /// False only when the folder exists and cannot be LISTED - the caller must then write nothing.
        /// </summary>
        public static bool TryReadAll(out List<LoadedProfileFile> loaded)
        {
            loaded = new List<LoadedProfileFile>();

            List<string> names;
            try
            {
                string folder = Folder;
                if (!Directory.Exists(folder)) return true;

                names = Directory.GetFiles(folder).Select(Path.GetFileName).ToList();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not list the profile folder " + SafeFolder() + ": " + e.Message);
                return false;
            }

            names.Sort(StringComparer.OrdinalIgnoreCase);

            foreach (string name in names)
            {
                if (!ProfileFileRules.IsProfileFileName(name)) continue;

                ModProfile profile = Read(name);
                if (profile != null) loaded.Add(new LoadedProfileFile { FileName = name, Profile = profile });
            }

            return true;
        }

        /// <summary>The name of every entry in the folder, any extension (what a new file name must avoid). Null when it cannot be listed.</summary>
        public static List<string> AllNames()
        {
            try
            {
                string folder = Folder;
                if (!Directory.Exists(folder)) return new List<string>();
                return Directory.GetFileSystemEntries(folder).Select(Path.GetFileName).ToList();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not list the profile folder " + SafeFolder() + ": " + e.Message);
                return null;
            }
        }

        /// <summary>One file as a profile, or null (logged) when it is unreadable or not a profile object.</summary>
        private static ModProfile Read(string fileName)
        {
            string path = Path.Combine(Folder, fileName);

            try
            {
                FileInfo info = new FileInfo(path);
                if (info.Length > ProfileShareFormat.MaxFileBytes)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Skipping profile file " + fileName + ": it is too large to be a profile.");
                    return null;
                }

                string json = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(json))
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Skipping profile file " + fileName + ": it is empty. It is left as it is.");
                    return null;
                }

                // An object, nothing else: a list or a bare value is not a profile.
                JToken token = JToken.Parse(json);
                if (!(token is JObject obj))
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Skipping profile file " + fileName + ": it does not hold a JSON object. It is left as it is.");
                    return null;
                }

                ModProfile profile = obj.ToObject<ModProfile>();
                if (profile == null)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Skipping profile file " + fileName + ": it is not a profile. It is left as it is.");
                    return null;
                }

                return profile;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Skipping profile file " + fileName + " (left as it is): " + e.Message);
                return null;
            }
        }

        /// <summary>Serialises one profile the way its file holds it. Null (logged) on failure.</summary>
        public static string Serialize(ModProfile profile)
        {
            try
            {
                return JsonConvert.SerializeObject(profile, Formatting.Indented);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not serialise profile '" + profile?.Name + "': " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// Writes <paramref name="json"/> as <paramref name="fileName"/>, atomically: a flushed temp file,
        /// then <see cref="File.Replace(string, string, string, bool)"/> (or an overwriting move where that
        /// is refused). Creates the folder. False (logged) on failure; the previous file is then intact.
        /// </summary>
        public static bool Write(string fileName, string json)
        {
            if (string.IsNullOrEmpty(fileName) || json == null) return false;

            string path = null;
            string tmp = null;

            try
            {
                string folder = Folder;
                Directory.CreateDirectory(folder);

                path = Path.Combine(folder, fileName);
                tmp = path + ".tmp";

                using (FileStream stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    byte[] bytes = new UTF8Encoding(false).GetBytes(json);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(flushToDisk: true);
                }

                if (!File.Exists(path))
                {
                    File.Move(tmp, path);
                    return true;
                }

                try
                {
                    File.Replace(tmp, path, null, ignoreMetadataErrors: true);
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Warning("[BetterMods] Atomic replace of " + fileName + " failed (" + e.Message + "); moving over it instead.");
                    File.Move(tmp, path, overwrite: true);
                }

                return true;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not write profile file " + (fileName ?? "?") + ": " + e.Message);

                try
                {
                    if (tmp != null && File.Exists(tmp)) File.Delete(tmp);
                }
                catch (Exception)
                {
                    // A stray .tmp is ignored by the loader.
                }

                return false;
            }
        }

        /// <summary>
        /// Renames <paramref name="from"/> to <paramref name="to"/> in the folder, never over an existing
        /// file. False (logged) when it did not move.
        /// </summary>
        public static bool Move(string from, string to)
        {
            try
            {
                string folder = Folder;
                File.Move(Path.Combine(folder, from), Path.Combine(folder, to), overwrite: false);
                return true;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not rename profile file " + from + " to " + to + ": " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// A deleted profile's file is renamed to <c>&lt;file&gt;.deleted</c> (<see cref="ProfileFileRules.DeletedFileName"/>),
        /// which the loader never reads; nothing is removed. False (logged) when it could not be renamed -
        /// the profile then comes back on the next load, which is the safe direction.
        /// </summary>
        public static bool Retire(string fileName)
        {
            List<string> taken = AllNames();
            if (taken == null) return false;

            string target = ProfileFileRules.DeletedFileName(fileName, taken);
            if (!Move(fileName, target)) return false;

            BetterModsModSystem.Logger?.Notification("[BetterMods] Deleted profile file kept as " + target + " in " + SafeFolder() + ".");
            return true;
        }

        private static string SafeFolder()
        {
            try
            {
                return Folder;
            }
            catch (Exception)
            {
                return "<ModConfig>\\BetterMods\\Profiles";
            }
        }
    }
}
