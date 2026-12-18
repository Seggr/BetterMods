using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace BetterMods.Hook.Tests
{
    /// <summary>What one child process did.</summary>
    internal sealed class ProbeResult
    {
        public string Located { get; set; }
        public string Locator { get; set; }
        public List<string> Candidates { get; set; }
        public string LoadedMod { get; set; }
        public string WorldLoad { get; set; }
        public string GameVersion { get; set; }
        public string ProbeError { get; set; }
        public string KnownFolderAppData { get; set; }
        public SortedDictionary<string, string> Paths { get; set; }
        public List<string> Escaped { get; set; }
        public Dictionary<string, bool> Compare { get; set; }
        public bool? IsDevEnvironment { get; set; }

        /// <summary>Versions whose ApplyPatches() ran in this process, in order.</summary>
        public string[] Applied = Array.Empty<string>();

        /// <summary>What this run appended to bettermods-hook.log.</summary>
        public string Log = "";
    }

    /// <summary>
    /// One throwaway "install": a fake game folder, a data folder and redirected profile folders, all
    /// under one new temporary root that is deleted afterwards.
    /// <para>
    /// The game folder deliberately has no <c>assets</c>. .NET resolves ApplicationData through the
    /// Windows known-folder API, so redirecting the APPDATA variable may not redirect HookPaths. Were
    /// <c>--dataPath</c> ever missed, the hook's dev-environment rule then falls back to this game
    /// folder rather than to the player's real data folder. The probe also refuses to go on if any
    /// path the hook resolves is outside the root, and that is asserted again here for every run.
    /// </para>
    /// </summary>
    internal sealed class Sandbox : IDisposable
    {
        private static readonly string[] RedirectedVariables =
        {
            "APPDATA", "LOCALAPPDATA", "TEMP", "TMP", "TMPDIR", "HOME", "USERPROFILE",
            "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_CACHE_HOME", "DOTNET_CLI_HOME"
        };

        private readonly ITestOutputHelper output;
        private int runs;

        public readonly string Root;
        public readonly string Game;
        public readonly string Data;
        public readonly string Mods;
        public readonly string Unpack;

        private string LogFile => Path.Combine(Data, "Logs", "bettermods-hook.log");

        public Sandbox(ITestOutputHelper output)
        {
            this.output = output;
            Root = Directory.CreateTempSubdirectory("bmhook-").FullName;
            Game = Directory.CreateDirectory(Path.Combine(Root, "game")).FullName;
            Data = Directory.CreateDirectory(Path.Combine(Root, "data")).FullName;
            Mods = Directory.CreateDirectory(Path.Combine(Data, "Mods")).FullName;
            Unpack = Path.Combine(Data, "Cache", "unpack");

            foreach (string file in Directory.GetFiles(TestEnvironment.ProbeDirectory))
            {
                File.Copy(file, Path.Combine(Game, Path.GetFileName(file)));
            }

            string lib = Directory.CreateDirectory(Path.Combine(Game, "Lib")).FullName;
            File.WriteAllBytes(Path.Combine(lib, "0Harmony.dll"), SyntheticAssemblies.Empty("0Harmony"));

            string fakes = Directory.CreateDirectory(Path.Combine(Root, "fakes")).FullName;
            File.WriteAllBytes(Path.Combine(fakes, "VintagestoryLib.dll"), SyntheticAssemblies.GameLib());
            File.WriteAllBytes(Path.Combine(fakes, "LateGameAssembly.dll"), SyntheticAssemblies.Empty("LateGameAssembly"));
        }

        // ---------------------------------------------------------------- arranging

        public static string ModInfo(string version, string game = "")
        {
            return "{\"type\":\"code\",\"modid\":\"bettermods\",\"name\":\"BetterMods\",\"version\":\"" + version +
                   "\",\"side\":\"client\",\"dependencies\":{\"game\":\"" + game + "\"}}";
        }

        /// <summary>
        /// A release-shaped archive. The default empty <c>game</c> dependency needs no API dll.
        /// </summary>
        public static byte[] ModZip(string version, string game = "", byte[] dll = null,
            CompressionLevel dllCompression = CompressionLevel.Optimal)
        {
            using MemoryStream stream = new MemoryStream();
            using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                Add(zip, "modinfo.json", Encoding.UTF8.GetBytes(ModInfo(version, game)), CompressionLevel.Optimal);
                Add(zip, "BetterMods.dll", dll ?? SyntheticAssemblies.Mod(version), dllCompression);
                Add(zip, "LICENSE", Encoding.UTF8.GetBytes("test"), CompressionLevel.Optimal);
            }

            return stream.ToArray();
        }

        private static void Add(ZipArchive zip, string name, byte[] content, CompressionLevel level)
        {
            using Stream entry = zip.CreateEntry(name, level).Open();
            entry.Write(content, 0, content.Length);
        }

        /// <summary>What vanilla's one-click install does: (over)write the file, touch nothing else.</summary>
        public string InstallFile(string fileName, byte[] zip, string folder = null)
        {
            string path = Path.Combine(Directory.CreateDirectory(folder ?? Mods).FullName, fileName);
            File.WriteAllBytes(path, zip);
            return path;
        }

        /// <summary>Installs a synthetic <c>bettermods_&lt;version&gt;.zip</c>.</summary>
        public string Install(string version, string game = "")
        {
            return InstallFile("bettermods_" + version + ".zip", ModZip(version, game));
        }

        /// <summary>
        /// The folder the game unpacks this zip to. Written independently of the hook's own version
        /// of the rule, from ModContainer.Unpack.
        /// </summary>
        public string CacheFolder(string zip)
        {
            string hash = Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(zip)), 0, 6).ToLowerInvariant();
            return Path.Combine(Unpack, Path.GetFileName(zip) + "_" + hash);
        }

        public string CachedDll(string zip)
        {
            return Path.Combine(CacheFolder(zip), "BetterMods.dll");
        }

        /// <summary>Leaves the cache as it is after a world was loaded with this zip.</summary>
        public string ExtractAsGame(string zip)
        {
            ZipFile.ExtractToDirectory(zip, CacheFolder(zip));
            return zip;
        }

        public void WriteSettings(string[] disabled = null, string[] modPaths = null)
        {
            string json = JsonSerializer.Serialize(new
            {
                stringListSettings = new
                {
                    modPaths = modPaths ?? new[] { "Mods", Mods },
                    disabledMods = disabled ?? Array.Empty<string>()
                }
            });

            // The game writes this file with a UTF-8 BOM.
            File.WriteAllText(Path.Combine(Data, "clientsettings.json"), json, new UTF8Encoding(true));
        }

        // ---------------------------------------------------------------- running

        /// <summary>Calls a hook's locate/unpack logic; loads no mod.</summary>
        public ProbeResult Locate(bool withApi = false, string hook = null, string compare = null)
        {
            return Run("locate", withApi, hook, null, compare);
        }

        /// <summary>One restart with the hook enabled, optionally followed by loading a world.</summary>
        public ProbeResult Launch(bool withApi = false, string hook = null, string worldZip = null)
        {
            return Run("launch", withApi, hook, worldZip, null);
        }

        /// <summary>
        /// HookPaths.DataPath as the game folder's layout alone decides it: the child gets NO
        /// <c>--dataPath</c>. The probe's <c>datapath</c> mode only reads that property and the
        /// dev-environment rule (folder probes, no file read or written), so a non-dev answer may name
        /// the real data folder without anything being done there. The hook runs from the game folder,
        /// not ModConfig, and is not a startup hook.
        /// </summary>
        public ProbeResult ResolveDataPath()
        {
            runs++;
            string resultFile = Path.Combine(Root, "result-" + runs + ".json");
            string hookDll = Path.Combine(Game, "BetterModsHook.dll");
            File.Copy(TestEnvironment.CurrentHook, hookDll, overwrite: true);

            ProcessStartInfo start = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Game
            };
            start.ArgumentList.Add(Path.Combine(Game, "HookProbe.dll"));

            foreach (string name in RedirectedVariables)
            {
                start.Environment[name] = Directory.CreateDirectory(Path.Combine(Root, "env", name)).FullName;
            }

            foreach (string name in start.Environment.Keys.Where(k => k.StartsWith("BM_PROBE_", StringComparison.Ordinal)).ToList())
            {
                start.Environment.Remove(name);
            }

            start.Environment.Remove("DOTNET_STARTUP_HOOKS");
            start.Environment["BM_PROBE_MODE"] = "datapath";
            start.Environment["BM_PROBE_HOOK"] = hookDll;
            start.Environment["BM_PROBE_RESULT"] = resultFile;

            using Process process = Process.Start(start);
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(60000))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The probe did not finish.");
            }

            string console = stdout.Result + stderr.Result;
            Assert.True(File.Exists(resultFile), "The probe wrote no result (exit " + process.ExitCode + "): " + console);

            ProbeResult result = JsonSerializer.Deserialize<ProbeResult>(File.ReadAllText(resultFile));
            output.WriteLine("[datapath] root " + Root);
            foreach (KeyValuePair<string, string> path in result.Paths ?? new SortedDictionary<string, string>())
            {
                output.WriteLine("  path " + path.Key + " = " + path.Value);
            }
            output.WriteLine("  dev environment: " + result.IsDevEnvironment + ", known-folder AppData: " + result.KnownFolderAppData);
            if (result.ProbeError != null) output.WriteLine("  probe error: " + result.ProbeError);

            Assert.Null(result.ProbeError);
            Assert.Equal(0, process.ExitCode);
            return result;
        }

        private ProbeResult Run(string mode, bool withApi, string hook, string worldZip, string compare)
        {
            runs++;
            string resultFile = Path.Combine(Root, "result-" + runs + ".json");
            string marker = Path.Combine(Root, "marker-" + runs + ".txt");

            // Where the real one lives.
            string hookDir = Directory.CreateDirectory(Path.Combine(Data, "ModConfig", "BetterMods")).FullName;
            string hookDll = Path.Combine(hookDir, "BetterModsHook.dll");
            File.Copy(hook ?? TestEnvironment.CurrentHook, hookDll, overwrite: true);

            int logBefore = File.Exists(LogFile) ? File.ReadAllText(LogFile).Length : 0;

            ProcessStartInfo start = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Game
            };
            start.ArgumentList.Add(Path.Combine(Game, "HookProbe.dll"));
            start.ArgumentList.Add("--dataPath");
            start.ArgumentList.Add(Data);

            foreach (string name in RedirectedVariables)
            {
                start.Environment[name] = Directory.CreateDirectory(Path.Combine(Root, "env", name)).FullName;
            }

            foreach (string name in start.Environment.Keys.Where(k => k.StartsWith("BM_PROBE_", StringComparison.Ordinal)).ToList())
            {
                start.Environment.Remove(name);
            }

            start.Environment.Remove("DOTNET_STARTUP_HOOKS");
            if (mode == "launch") start.Environment["DOTNET_STARTUP_HOOKS"] = hookDll;

            start.Environment["BM_PROBE_MODE"] = mode;
            start.Environment["BM_PROBE_ROOT"] = Root;
            start.Environment["BM_PROBE_HOOK"] = hookDll;
            start.Environment["BM_PROBE_RESULT"] = resultFile;
            start.Environment["BM_PROBE_FAKES"] = Path.Combine(Root, "fakes");
            start.Environment["BM_PROBE_UNPACK"] = Unpack;
            start.Environment[SyntheticAssemblies.MarkerVariable] = marker;
            if (withApi) start.Environment["BM_PROBE_API"] = TestEnvironment.GameApi;
            if (worldZip != null) start.Environment["BM_PROBE_WORLD_ZIP"] = worldZip;
            if (compare != null) start.Environment["BM_PROBE_COMPARE"] = compare;

            using Process process = Process.Start(start);
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(60000))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("The probe did not finish.");
            }

            string console = stdout.Result + stderr.Result;
            Assert.True(File.Exists(resultFile), "The probe wrote no result (exit " + process.ExitCode + "): " + console);

            ProbeResult result = JsonSerializer.Deserialize<ProbeResult>(File.ReadAllText(resultFile));
            if (File.Exists(marker)) result.Applied = File.ReadAllText(marker).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (File.Exists(LogFile)) result.Log = File.ReadAllText(LogFile).Substring(logBefore);

            Report(mode, result);

            Assert.NotNull(result.Escaped);
            Assert.Empty(result.Escaped);
            Assert.Equal(Data, result.Paths["DataPath"]);
            Assert.Null(result.ProbeError);
            Assert.Equal(0, process.ExitCode);
            if (withApi) Assert.Equal(TestEnvironment.ExpectedGameVersion, result.GameVersion);
            return result;
        }

        private void Report(string mode, ProbeResult result)
        {
            output.WriteLine("[" + mode + "] root " + Root);
            foreach (KeyValuePair<string, string> path in result.Paths ?? new SortedDictionary<string, string>())
            {
                output.WriteLine("  path " + path.Key + " = " + path.Value);
            }

            string outside = result.Escaped == null ? "NOT CHECKED" : result.Escaped.Count == 0 ? "none" : string.Join("; ", result.Escaped);
            output.WriteLine("  outside the root: " + outside);
            output.WriteLine("  known-folder AppData in the child (not used): " + result.KnownFolderAppData);
            output.WriteLine("  game version " + (result.GameVersion ?? "-") + ", locator " + (result.Locator ?? "-"));
            output.WriteLine("  located " + (result.Located ?? "-"));
            output.WriteLine("  loaded " + (result.LoadedMod ?? "-"));
            output.WriteLine("  ApplyPatches ran for [" + string.Join(", ", result.Applied) + "], world load: " + (result.WorldLoad ?? "-"));
            if (result.Candidates != null) output.WriteLine("  candidates: " + string.Join("; ", result.Candidates));
            if (result.ProbeError != null) output.WriteLine("  probe error: " + result.ProbeError);
            output.WriteLine("  log: " + result.Log.Trim());
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                output.WriteLine("Could not delete " + Root + ": " + e.Message);
            }
        }
    }
}
