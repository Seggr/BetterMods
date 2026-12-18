using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace BetterMods.HookProbe
{
    /// <summary>
    /// Stand-in for the game process. Its command line is the game's (<c>--dataPath ...</c>), because
    /// the hook reads that; everything that steers the probe comes from BM_PROBE_* variables.
    /// <list type="bullet">
    /// <item><c>locate</c>: loads a hook dll and calls its own locate logic, loading no mod.</item>
    /// <item><c>launch</c>: the hook is a REAL startup hook (DOTNET_STARTUP_HOOKS); the probe replays
    /// the startup events it waits for, then optionally the game's world-load unpack and load.</item>
    /// <item><c>datapath</c>: started without <c>--dataPath</c>; reports only HookPaths.DataPath and the
    /// dev-environment rule, touching no file.</item>
    /// </list>
    /// In both modes nothing of the hook that touches a mod runs until every path it resolves has been
    /// checked to be inside BM_PROBE_ROOT.
    /// </summary>
    internal static class Program
    {
        private const int ExitEscaped = 97;

        private static readonly Dictionary<string, object> Result = new Dictionary<string, object>();

        private static int Main()
        {
            int exit = 1;
            try
            {
                string mode = Env("BM_PROBE_MODE");
                exit = mode == "launch" ? Launch() : mode == "datapath" ? DataPath() : Locate();
            }
            catch (Exception e)
            {
                Result["ProbeError"] = e.ToString();
            }

            File.WriteAllText(Env("BM_PROBE_RESULT"), JsonSerializer.Serialize(Result));
            return exit;
        }

        private static int Locate()
        {
            Assembly hook = Assembly.LoadFrom(Env("BM_PROBE_HOOK"));
            if (!PathsStayInside(hook)) return ExitEscaped;

            LoadGameApi();

            Type locator = hook.GetType("BetterMods.Hook.HookModLocator", throwOnError: false);
            if (locator != null)
            {
                Result["Locator"] = "HookModLocator.Locate";
                Result["Located"] = Invoke(locator, "Locate");
                return 0;
            }

            // Hooks before the self-unpack. HookBootstrap.Run only goes on with exactly one candidate.
            Type paths = hook.GetType("BetterMods.Hook.HookPaths", throwOnError: true);
            if (paths.GetMethod("FindModAssembly") != null)
            {
                // 1.2.0: Mods\bettermods\BetterMods.dll only; zips are not looked at.
                object[] count = { null };
                Result["Located"] = Invoke(paths, "FindModAssembly", count);
                Result["Locator"] = "HookPaths.FindModAssembly (candidates: " + count[0] + ")";
                return 0;
            }

            List<string> candidates = (List<string>)Invoke(paths, "FindModAssemblies", new object[] { null });
            Result["Locator"] = "HookPaths.FindModAssemblies (needs exactly one candidate)";
            Result["Candidates"] = candidates;
            Result["Located"] = candidates.Count == 1 ? candidates[0] : null;
            return 0;
        }

        /// <summary>
        /// Only HookPaths.DataPath and the dev-environment rule behind it, run WITHOUT --dataPath so the
        /// rule decides. Reading DataPath only probes for folders: it reads no file and writes nothing, so
        /// it is safe even when the answer is the player's real data folder. Nothing else of the hook
        /// (mod search paths, clientsettings.json, the log) is touched in this mode.
        /// </summary>
        private static int DataPath()
        {
            Assembly hook = Assembly.LoadFrom(Env("BM_PROBE_HOOK"));
            Type type = hook.GetType("BetterMods.Hook.HookPaths", throwOnError: true);

            Result["Paths"] = new SortedDictionary<string, string>
            {
                ["GameDirectory"] = (string)type.GetProperty("GameDirectory").GetValue(null),
                ["DataPath"] = (string)type.GetProperty("DataPath").GetValue(null)
            };
            Result["IsDevEnvironment"] = (bool)Invoke(type, "IsDevEnvironment");
            Result["KnownFolderAppData"] = Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);
            return 0;
        }

        private static int Launch()
        {
            Assembly hook = FindLoaded("BetterModsHook");
            if (hook == null)
            {
                Result["ProbeError"] = "The startup hook was not loaded.";
                return 1;
            }

            if (!PathsStayInside(hook)) return ExitEscaped;

            string fakes = Env("BM_PROBE_FAKES");
            LoadGameApi();
            Assembly lib = Assembly.LoadFrom(Path.Combine(fakes, "VintagestoryLib.dll"));
            lib.GetType("Vintagestory.Client.ClientProgram", true).GetField("screenManager").SetValue(null, new object());

            // Any later assembly load is what wakes the hook's second stage, as in the real startup.
            Assembly.LoadFrom(Path.Combine(fakes, "LateGameAssembly.dll"));

            Assembly loaded = FindLoaded("BetterMods");
            Result["LoadedMod"] = loaded?.Location;

            string worldZip = Env("BM_PROBE_WORLD_ZIP");
            if (!string.IsNullOrEmpty(worldZip)) LoadWorld(worldZip, loaded);
            return 0;
        }

        /// <summary>
        /// What the game does for the zip it chose at world load: <c>ModContainer.Unpack</c>'s folder
        /// name and early return, then <c>ModAssemblyLoader.LoadFrom</c> (UnsafeLoadFrom).
        /// </summary>
        private static void LoadWorld(string zip, Assembly alreadyLoaded)
        {
            string hash = Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(zip)), 0, 6).ToLowerInvariant();
            string folder = Path.Combine(Env("BM_PROBE_UNPACK"), Path.GetFileName(zip) + "_" + hash);
            if (!Directory.Exists(folder)) ZipFile.ExtractToDirectory(zip, folder);

            try
            {
                Assembly world = Assembly.UnsafeLoadFrom(Path.Combine(folder, "BetterMods.dll"));
                Result["WorldLoad"] = ReferenceEquals(world, alreadyLoaded) ? "same instance" : "loaded";
            }
            catch (Exception e)
            {
                Result["WorldLoad"] = e.GetType().Name + ": " + e.Message;
            }
        }

        /// <summary>The API dll is app-local in the real game; here it is loaded, read-only, from an install.</summary>
        private static void LoadGameApi()
        {
            string dll = Env("BM_PROBE_API");
            if (string.IsNullOrEmpty(dll)) return;

            Assembly api = Assembly.LoadFrom(dll);
            Type version = api.GetType("Vintagestory.API.Config.GameVersion", throwOnError: true);
            Result["GameVersion"] = version.GetField("ShortGameVersion").GetRawConstantValue();

            string pairs = Env("BM_PROBE_COMPARE");
            if (string.IsNullOrEmpty(pairs)) return;

            MethodInfo newer = version.GetMethod("IsNewerVersionThan", new[] { typeof(string), typeof(string) });
            Result["Compare"] = pairs.Split(';').ToDictionary(
                pair => pair,
                pair => (bool)newer.Invoke(null, new object[] { pair.Split('>')[0], pair.Split('>')[1] }));
        }

        /// <summary>
        /// Every string property of HookPaths plus the mod search paths, whichever release the hook is
        /// from. False if any of them is outside the temporary root.
        /// </summary>
        private static bool PathsStayInside(Assembly hook)
        {
            Type type = hook.GetType("BetterMods.Hook.HookPaths", throwOnError: true);
            SortedDictionary<string, string> paths = new SortedDictionary<string, string>();

            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (property.PropertyType == typeof(string)) paths[property.Name] = (string)property.GetValue(null);
            }

            int index = 0;
            foreach (object path in (IEnumerable)Invoke(type, "ModSearchPaths")) paths["ModSearchPaths[" + index++ + "]"] = (string)path;

            string root = Path.GetFullPath(Env("BM_PROBE_ROOT")).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            List<string> escaped = paths
                .Where(p => p.Value == null || !Path.IsPathFullyQualified(p.Value) ||
                            !(Path.GetFullPath(p.Value) + Path.DirectorySeparatorChar).StartsWith(root, StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Key + "=" + p.Value).ToList();

            Result["Paths"] = paths;
            Result["Escaped"] = escaped;
            Result["KnownFolderAppData"] = Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);
            return escaped.Count == 0;
        }

        private static Assembly FindLoaded(string name)
        {
            return AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name);
        }

        private static object Invoke(Type type, string method, object[] args = null)
        {
            MethodInfo info = type.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (info == null) throw new MissingMethodException(type.FullName, method);
            return info.Invoke(null, args);
        }

        private static string Env(string name)
        {
            return Environment.GetEnvironmentVariable(name);
        }
    }
}
