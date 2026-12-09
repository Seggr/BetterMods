using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace BetterMods.Hook.Tests
{
    /// <summary>
    /// "One-click install over an older version, restart, and it works without loading a world", with
    /// the CURRENT hook. Every scenario runs in a child process; see <see cref="Sandbox"/>.
    /// <para>
    /// Tests named <c>..._FallsBackToOld</c>, <c>..._KeepsOld</c> or <c>..._LoadsNothing</c> record
    /// cases where the new version does NOT run after the restart. They assert what happens today,
    /// not what the requirement asks for.
    /// </para>
    /// </summary>
    public sealed class OneClickInstallTests : IDisposable
    {
        private const string Old = "1.2.2";
        private const string New = "1.2.3";

        private readonly Sandbox box;

        public OneClickInstallTests(ITestOutputHelper output)
        {
            box = new Sandbox(output);
        }

        public void Dispose()
        {
            box.Dispose();
        }

        private void AssertRuns(string zip, string version, bool withApi = false)
        {
            string expected = box.CachedDll(zip);
            Assert.Equal(expected, box.Locate(withApi).Located);
            Assert.True(File.Exists(expected));

            ProbeResult launch = box.Launch(withApi, worldZip: zip);
            Assert.Equal(expected, launch.LoadedMod);
            Assert.Equal(new[] { version }, launch.Applied);
            Assert.Equal("same instance", launch.WorldLoad);
        }

        private ProbeResult AssertLoadsNothing(string logFragment, bool withApi = false)
        {
            ProbeResult located = box.Locate(withApi);
            Assert.Null(located.Located);
            Assert.Contains(logFragment, located.Log);

            ProbeResult launch = box.Launch(withApi);
            Assert.Null(launch.LoadedMod);
            Assert.Empty(launch.Applied);
            return launch;
        }

        // ---------------------------------------------------------------- the requirement

        [Fact]
        public void OldExtracted_NewNeverExtracted_FirstRestartRunsNew()
        {
            string old = box.ExtractAsGame(box.Install(Old));
            string zip = box.Install(New);
            Assert.False(Directory.Exists(box.CacheFolder(zip)));

            // Straight to a real hooked launch: no Locate call first, so this launch does the unpacking.
            ProbeResult launch = box.Launch(worldZip: zip);

            Assert.Equal(box.CachedDll(zip), launch.LoadedMod);
            Assert.Equal(new[] { New }, launch.Applied);
            Assert.Equal("same instance", launch.WorldLoad);
            Assert.Contains("Unpacked '" + zip + "'", launch.Log);
            Assert.True(File.Exists(old));
            Assert.True(File.Exists(box.CachedDll(old)));
            Assert.Equal(2, Directory.GetDirectories(box.Unpack).Length);

            ProbeResult again = box.Launch();
            Assert.Equal(new[] { New }, again.Applied);
            Assert.DoesNotContain("npacked '", again.Log);
        }

        [GameApiFact]
        public void RealGameDependency_OldExtracted_NewNeverExtracted_FirstRestartRunsNew()
        {
            box.ExtractAsGame(box.Install(Old, "1.22.0"));
            string zip = box.Install(New, "1.22.0");

            ProbeResult launch = box.Launch(withApi: true, worldZip: zip);

            Assert.Equal(box.CachedDll(zip), launch.LoadedMod);
            Assert.Equal(new[] { New }, launch.Applied);
            Assert.Equal("same instance", launch.WorldLoad);
        }

        [Fact]
        public void BothUnextracted_RunsNew()
        {
            string old = box.Install(Old);
            AssertRuns(box.Install(New), New);
            Assert.False(Directory.Exists(box.CacheFolder(old)));
        }

        [Theory]
        [InlineData("a.zip", "z.zip")]
        [InlineData("z.zip", "a.zip")]
        public void FileNameOrderDoesNotMatter(string oldName, string newName)
        {
            box.ExtractAsGame(box.InstallFile(oldName, Sandbox.ModZip(Old)));
            AssertRuns(box.InstallFile(newName, Sandbox.ModZip(New)), New);
        }

        [Fact]
        public void NumericOrdering_1_2_10_Over_1_2_9()
        {
            box.ExtractAsGame(box.Install("1.2.9"));
            AssertRuns(box.Install("1.2.10"), "1.2.10");
        }

        [Theory]
        [InlineData("1.2.3-rc.1", "1.2.3")]
        [InlineData("1.2.3-pre.1", "1.2.3-rc.1")]
        [InlineData("1.2.2", "1.2.3-rc.1")]
        public void PrereleaseOrdering(string older, string newer)
        {
            box.ExtractAsGame(box.Install(older));
            AssertRuns(box.Install(newer), newer);
        }

        [Fact]
        public void OldInstalledAsFolder_RunsNewZip()
        {
            string folder = Directory.CreateDirectory(Path.Combine(box.Mods, "bettermods")).FullName;
            File.WriteAllText(Path.Combine(folder, "modinfo.json"), Sandbox.ModInfo(Old));
            File.WriteAllBytes(Path.Combine(folder, "BetterMods.dll"), SyntheticAssemblies.Mod(Old));

            AssertRuns(box.Install(New), New);
        }

        [Fact]
        public void EqualVersionsUnderTwoNames_LoadsNothing()
        {
            box.ExtractAsGame(box.Install(Old));
            box.InstallFile("bettermods.zip", Sandbox.ModZip(Old));

            AssertLoadsNothing("none is newer than the others");
        }

        // ---------------------------------------------------------------- same file name

        [Fact]
        public void SameFileName_NewContents_IgnoresTheStaleFolderAndRunsNew()
        {
            string zip = box.ExtractAsGame(box.InstallFile("bettermods.zip", Sandbox.ModZip(Old)));
            string stale = box.CacheFolder(zip);

            box.InstallFile("bettermods.zip", Sandbox.ModZip(New));

            Assert.NotEqual(stale, box.CacheFolder(zip));
            AssertRuns(zip, New);
        }

        [Fact]
        public void SameFileName_TruncatedDownload_LoadsNothing()
        {
            box.ExtractAsGame(box.InstallFile("bettermods.zip", Sandbox.ModZip(Old)));
            byte[] full = Sandbox.ModZip(New);

            box.InstallFile("bettermods.zip", full.Take(full.Length / 2).ToArray());

            // The old zip was overwritten, so its extraction no longer belongs to any installed file.
            AssertLoadsNothing("no BetterMods (a folder or .zip");
        }

        // ---------------------------------------------------------------- cache folder for the new zip

        [Theory]
        [InlineData("empty")]
        [InlineData("no dll")]
        [InlineData("short dll")]
        public void IncompleteCacheFolder_IsReplacedAndRunsNew(string damage)
        {
            box.ExtractAsGame(box.Install(Old));
            string zip = box.Install(New);

            if (damage == "empty") Directory.CreateDirectory(box.CacheFolder(zip));
            else box.ExtractAsGame(zip);

            if (damage == "no dll") File.Delete(box.CachedDll(zip));
            if (damage == "short dll") File.WriteAllBytes(box.CachedDll(zip), new byte[10]);

            AssertRuns(zip, New);
            Assert.Equal(SyntheticAssemblies.Mod(New).Length, new FileInfo(box.CachedDll(zip)).Length);
            Assert.DoesNotContain(Directory.GetDirectories(box.Unpack), d => d.Contains(".bettermods-"));
        }

        [Fact]
        public void RightSizedButWrongCachedDll_IsTrusted_LoadsNothing()
        {
            box.ExtractAsGame(box.Install(Old));
            string zip = box.ExtractAsGame(box.Install(New));
            File.WriteAllBytes(box.CachedDll(zip), new byte[new FileInfo(box.CachedDll(zip)).Length]);

            // Only sizes are compared, so the bad file is chosen; loading it fails, with no fallback.
            Assert.Equal(box.CachedDll(zip), box.Locate().Located);
            ProbeResult launch = box.Launch();
            Assert.Null(launch.LoadedMod);
            Assert.Empty(launch.Applied);
            Assert.Contains("BadImageFormatException", launch.Log);
        }

        // ---------------------------------------------------------------- corrupt new zip

        [Theory]
        [InlineData("truncated")]
        [InlineData("empty")]
        [InlineData("not a zip")]
        public void UnreadableNewZip_FallsBackToOld(string damage)
        {
            string old = box.ExtractAsGame(box.Install(Old));
            byte[] zip = Sandbox.ModZip(New);

            if (damage == "truncated") zip = zip.Take(zip.Length / 2).ToArray();
            else if (damage == "empty") zip = Array.Empty<byte>();
            else zip = "<html>error</html>"u8.ToArray();

            box.InstallFile("bettermods_" + New + ".zip", zip);

            AssertRuns(old, Old);
        }

        [Fact]
        public void NewZipWithReadableModInfoButBrokenDllData_LoadsNothing()
        {
            box.ExtractAsGame(box.Install(Old));
            byte[] zip = Sandbox.ModZip(New);
            Damage(zip, 0xFF);
            string path = box.InstallFile("bettermods_" + New + ".zip", zip);

            // modinfo.json still says 1.2.3, so the old version is never considered.
            AssertLoadsNothing("Could not unpack '" + path + "'");
            Assert.False(Directory.Exists(box.CacheFolder(path)));
            Assert.Single(Directory.GetDirectories(box.Unpack));
        }

        /// <summary>Overwrites the start of BetterMods.dll's compressed data, leaving every header intact.</summary>
        private static void Damage(byte[] zip, byte value)
        {
            byte[] name = "BetterMods.dll"u8.ToArray();
            int data = zip.AsSpan().IndexOf(name) + name.Length;
            for (int i = 0; i < 32; i++) zip[data + i] = value;
        }

        [Fact]
        public void NewZipWithoutTheDll_LoadsNothing()
        {
            box.ExtractAsGame(box.Install(Old));

            using MemoryStream stream = new MemoryStream();
            using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            using (StreamWriter writer = new StreamWriter(zip.CreateEntry("modinfo.json").Open()))
            {
                writer.Write(Sandbox.ModInfo(New));
            }

            box.InstallFile("bettermods_" + New + ".zip", stream.ToArray());

            AssertLoadsNothing("it has no BetterMods.dll at its root");
        }

        // ---------------------------------------------------------------- clientsettings.json

        [Fact]
        public void OldVersionDisabled_RunsNew()
        {
            box.ExtractAsGame(box.Install(Old));
            string zip = box.Install(New);
            box.WriteSettings(disabled: new[] { "bettermods@" + Old });

            AssertRuns(zip, New);
        }

        [Fact]
        public void NewVersionDisabled_KeepsOld()
        {
            string old = box.ExtractAsGame(box.Install(Old));
            string zip = box.Install(New);
            box.WriteSettings(disabled: new[] { "bettermods@" + New });

            AssertRuns(old, Old);
            Assert.False(Directory.Exists(box.CacheFolder(zip)));
        }

        [Theory]
        [InlineData("bettermods")]
        [InlineData("bettermods@1.2.2", "bettermods@1.2.3")]
        public void BareIdOrEveryVersionDisabled_LoadsNothing(params string[] disabled)
        {
            box.ExtractAsGame(box.Install(Old));
            box.Install(New);
            box.WriteSettings(disabled: disabled);

            AssertLoadsNothing("BetterMods is switched off in the mod manager");
        }

        [Fact]
        public void BareId_GameSettingsOutOfReach_LoadsNothing_AndLogsTheManualFix()
        {
            // The sandbox has no ClientSettings to remove the bare id from: it stays, and the log
            // says which line to delete from which file.
            box.ExtractAsGame(box.Install(Old));
            box.Install(New);
            box.WriteSettings(disabled: new[] { "bettermods", "bettermods@" + Old });

            AssertLoadsNothing("BetterMods is switched off in the mod manager");
            string log = box.Locate().Log;
            Assert.Contains("the bare entry \"bettermods\"", log);
            Assert.Contains("this hook could not remove it", log);
            Assert.Contains("delete that one line", log);
            Assert.DoesNotContain("Removed the bare", log);
        }

        [Fact]
        public void EveryVersionDisabled_LogsTheEntries_AndPointsToTheModsScreen()
        {
            box.ExtractAsGame(box.Install(Old));
            box.Install(New);
            box.WriteSettings(disabled: new[] { "bettermods@" + Old, "bettermods@" + New });

            AssertLoadsNothing("BetterMods is switched off in the mod manager");
            string log = box.Locate().Log;
            Assert.Contains("\"bettermods@" + Old + "\"", log);
            Assert.Contains("\"bettermods@" + New + "\"", log);
            Assert.Contains("switch it on in the game's Mods screen", log);
            Assert.DoesNotContain("bare entry", log);
        }

        [Fact]
        public void ModPathsOmitsTheDownloadFolder_KeepsOld()
        {
            string custom = Path.Combine(box.Root, "custom-mods");
            string old = box.ExtractAsGame(box.InstallFile("bettermods_" + Old + ".zip", Sandbox.ModZip(Old), custom));
            string zip = box.Install(New);
            box.WriteSettings(modPaths: new[] { custom });

            AssertRuns(old, Old);
            Assert.False(Directory.Exists(box.CacheFolder(zip)));
        }

        [Fact]
        public void ModPathsIncludesTheDownloadFolder_OldElsewhere_RunsNew()
        {
            string custom = Path.Combine(box.Root, "custom-mods");
            box.ExtractAsGame(box.InstallFile("bettermods_" + Old + ".zip", Sandbox.ModZip(Old), custom));
            string zip = box.Install(New);
            box.WriteSettings(modPaths: new[] { custom, box.Mods });

            AssertRuns(zip, New);
        }

        // ---------------------------------------------------------------- game dependency

        [GameApiFact]
        public void ReleaseFor1_23_On1_22_7_BlocksTheCompatibleVersion_LoadsNothing()
        {
            box.ExtractAsGame(box.Install(Old, "1.22.0"));
            string zip = box.Install("1.3.2", "1.23.0-pre.1");

            // The newest version is chosen before its dependency is checked, as in the game.
            AssertLoadsNothing("needs game 1.23.0-pre.1, and this is " + TestEnvironment.ExpectedGameVersion, withApi: true);
            Assert.False(Directory.Exists(box.CacheFolder(zip)));
        }

        [GameApiFact]
        public void NewCompatibleVersion_BesideAnInstalled1_23Release_LoadsNothing()
        {
            box.ExtractAsGame(box.Install(Old, "1.22.0"));
            box.Install("1.3.2", "1.23.0-pre.1");
            box.Install(New, "1.22.0");

            AssertLoadsNothing("needs game 1.23.0-pre.1", withApi: true);
        }

        [GameApiFact]
        public void Disabled1_23Release_DoesNotBlockTheNewCompatibleVersion()
        {
            box.Install("1.3.2", "1.23.0-pre.1");
            box.ExtractAsGame(box.Install(Old, "1.22.0"));
            string zip = box.Install(New, "1.22.0");
            box.WriteSettings(disabled: new[] { "bettermods@1.3.2" });

            AssertRuns(zip, New, withApi: true);
        }

        [Fact]
        public void GameVersionUnknown_NeverExtractedZipIsNotUnpacked_LoadsNothing()
        {
            // No API dll in this child, so the hook cannot check a versioned dependency.
            box.ExtractAsGame(box.Install(Old, "1.22.0"));
            string zip = box.Install(New, "1.22.0");

            AssertLoadsNothing("has not been unpacked yet, and was not unpacked now");
            Assert.False(Directory.Exists(box.CacheFolder(zip)));
        }

        // ---------------------------------------------------------------- comparison and contract

        private static readonly string[] Versions =
        {
            "1.2", "1.2.0", "1.2.2", "1.2.2.1", "1.2.3", "1.2.9", "1.2.10", "1.3.2", "1.10.0",
            "1.2.3-dev.1", "1.2.3-pre.1", "1.2.3-rc.1", "1.2.3-rc.2"
        };

        [GameApiFact]
        public void VersionComparison_MatchesTheGameForEveryPair()
        {
            string[] pairs = Versions.SelectMany(a => Versions.Select(b => a + ">" + b)).ToArray();

            Dictionary<string, bool> game = box.Locate(withApi: true, compare: string.Join(";", pairs)).Compare;

            Assert.Equal(pairs.Length, game.Count);
            foreach (string pair in pairs)
            {
                string[] sides = pair.Split('>');
                Assert.True(game[pair] == HookModLocator.IsNewerVersionThan(sides[0], sides[1]), pair + ": the game says " + game[pair]);
            }
        }

        [Fact]
        public void CurrentHook_CallsTheCurrentEntryPoint()
        {
            EntryPointContract.AssertMatchesCurrentSource(TestEnvironment.CurrentHook);
        }
    }
}
