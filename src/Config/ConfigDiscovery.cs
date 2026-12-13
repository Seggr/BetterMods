using System;
using System.Collections.Generic;
using System.IO;

namespace BetterMods.Config
{
    /// <summary>
    /// Finds the config files the editor offers: every <c>*.json</c> directly in <c>ModConfig</c>.
    /// <para>
    /// Excluded: <c>bettermods.json</c> - BetterMods' own app state, which <c>ProfileStore</c> holds
    /// in memory and rewrites on its own schedule, so an edit here would be overwritten or, worse,
    /// race it - and everything under <c>ModConfig\BetterMods\</c> (the startup hook's folder; not
    /// reached anyway, the scan is top-level only). Temp and backup files (<c>.tmp</c>,
    /// <c>.bak</c>, this editor's own <see cref="ConfigFileIo.TempSuffix"/>) do not end in
    /// <c>.json</c> and are never candidates.
    /// </para>
    /// <para>
    /// Game-free: takes the folder as a parameter. The game edge that knows where <c>ModConfig</c>
    /// is lives in <c>ConfigCatalog</c>. Never throws.
    /// </para>
    /// </summary>
    public static class ConfigDiscovery
    {
        /// <summary>Same value as <c>ProfileStore.ConfigFileName</c>; repeated so this file stays game-free.</summary>
        public const string OwnConfigFileName = "bettermods.json";

        /// <summary>The startup hook's folder under <c>ModConfig</c> (<c>StartupHookInstaller.HookDirectory</c>).</summary>
        public const string OwnFolderName = "BetterMods";

        /// <summary>Whether a file name (no folder) is one the editor offers.</summary>
        public static bool IsCandidate(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            if (!fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return false;
            if (fileName.Length == ".json".Length) return false;
            if (string.Equals(fileName, OwnConfigFileName, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        /// <summary>
        /// Full paths of the candidate files directly in <paramref name="modConfigDirectory"/>,
        /// sorted by file name (case-insensitive). Empty when the folder is missing; a listing
        /// failure adds a warning and returns what it has.
        /// </summary>
        public static List<string> FindConfigFiles(string modConfigDirectory, ICollection<string> warnings)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(modConfigDirectory)) return result;

            try
            {
                if (!Directory.Exists(modConfigDirectory)) return result;

                foreach (string path in Directory.EnumerateFiles(modConfigDirectory, "*", SearchOption.TopDirectoryOnly))
                {
                    if (IsCandidate(Path.GetFileName(path))) result.Add(path);
                }
            }
            catch (Exception e)
            {
                warnings?.Add("Could not list " + modConfigDirectory + ": " + e.Message);
            }

            result.Sort((a, b) => string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase));
            return result;
        }

        /// <summary>
        /// Full paths of the candidate files ONE folder down in <paramref name="modConfigDirectory"/>
        /// (<c>ModConfig\&lt;folder&gt;\*.json</c>; nothing deeper), <see cref="OwnFolderName"/> skipped,
        /// sorted by folder then file name. Only the Settings window's mod tabs use these (a folder named
        /// after a mod id belongs to that mod, as a guess); the card's editor and "Other configs" list the
        /// top level only. Empty when the folder is missing; a listing failure adds a warning and returns
        /// what it has.
        /// </summary>
        public static List<string> FindFolderConfigFiles(string modConfigDirectory, ICollection<string> warnings)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(modConfigDirectory)) return result;

            try
            {
                if (!Directory.Exists(modConfigDirectory)) return result;

                foreach (string folder in Directory.EnumerateDirectories(modConfigDirectory, "*", SearchOption.TopDirectoryOnly))
                {
                    if (string.Equals(Path.GetFileName(folder), OwnFolderName, StringComparison.OrdinalIgnoreCase)) continue;

                    try
                    {
                        foreach (string path in Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly))
                        {
                            if (IsCandidate(Path.GetFileName(path))) result.Add(path);
                        }
                    }
                    catch (Exception e)
                    {
                        warnings?.Add("Could not list " + folder + ": " + e.Message);
                    }
                }
            }
            catch (Exception e)
            {
                warnings?.Add("Could not list the folders in " + modConfigDirectory + ": " + e.Message);
            }

            result.Sort((a, b) =>
            {
                int byFolder = string.Compare(Path.GetFileName(Path.GetDirectoryName(a)), Path.GetFileName(Path.GetDirectoryName(b)), StringComparison.OrdinalIgnoreCase);
                return byFolder != 0 ? byFolder : string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase);
            });
            return result;
        }
    }
}
