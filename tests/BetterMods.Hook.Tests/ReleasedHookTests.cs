using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace BetterMods.Hook.Tests
{
    /// <summary>
    /// After a one-click install the hook already on disk is the OLD release's, and nothing in the new
    /// release can change it. These run each of those exact hooks. Opt-in, because the hooks are not
    /// committed: see <see cref="TestEnvironment.ReleasedHooks"/>.
    /// <para>
    /// <see cref="Locate_PicksAndUnpacksNew"/> and the two <c>Launch_...</c> tests assert the
    /// requirement itself, so they FAIL for hooks that predate the self-unpack. That is a real
    /// limitation of those releases; do not relax the assertions.
    /// </para>
    /// </summary>
    public sealed class ReleasedHookTests : IDisposable
    {
        private const string Game = "1.22.0";

        private readonly Sandbox box;

        public ReleasedHookTests(ITestOutputHelper output)
        {
            box = new Sandbox(output);
        }

        public void Dispose()
        {
            box.Dispose();
        }

        /// <summary>e.g. <c>released_1.2.2</c> (bytes out of that zip) or <c>tag_1.3.0</c> (built from source).</summary>
        public static IEnumerable<object[]> Hooks()
        {
            return TestEnvironment.ReleasedHooks == null
                ? Enumerable.Empty<object[]>()
                : Directory.GetDirectories(TestEnvironment.ReleasedHooks)
                    .Where(d => File.Exists(Path.Combine(d, "BetterModsHook.dll")))
                    .Select(d => new object[] { Path.GetFileName(d) }).OrderBy(d => (string)d[0], StringComparer.Ordinal);
        }

        private static string Hook(string label)
        {
            return Path.Combine(TestEnvironment.ReleasedHooks, label, "BetterModsHook.dll");
        }

        private static string OldVersion(string label)
        {
            return label.Substring(label.IndexOf('_') + 1);
        }

        private static string NewVersion(string label)
        {
            return OldVersion(label).Substring(0, OldVersion(label).LastIndexOf('.')) + ".99";
        }

        /// <summary>
        /// The old version: the release's own zip if there is one, else a synthetic one. Only for
        /// Locate, which never loads a mod; a launch always uses synthetic mods.
        /// </summary>
        private string InstallOldForLocate(string label)
        {
            string release = Path.Combine(TestEnvironment.ReleasedHooks, label, "release.zip");
            return File.Exists(release)
                ? box.InstallFile("bettermods_" + OldVersion(label) + ".zip", File.ReadAllBytes(release))
                : box.Install(OldVersion(label), Game);
        }

        [ReleasedHookTheory]
        [MemberData(nameof(Hooks))]
        public void Locate_PicksAndUnpacksNew(string label)
        {
            box.ExtractAsGame(InstallOldForLocate(label));
            string zip = box.Install(NewVersion(label), Game);

            string located = box.Locate(withApi: true, hook: Hook(label)).Located;

            Assert.Equal(box.CachedDll(zip), located);
            Assert.True(File.Exists(located));
        }

        [ReleasedHookTheory]
        [MemberData(nameof(Hooks))]
        public void Launch_ReachesTheNewEntryPoint(string label)
        {
            box.ExtractAsGame(box.Install(OldVersion(label), Game));
            string zip = box.Install(NewVersion(label), Game);

            ProbeResult launch = box.Launch(withApi: true, hook: Hook(label), worldZip: zip);

            Assert.Equal(box.CachedDll(zip), launch.LoadedMod);
            Assert.Equal(new[] { NewVersion(label) }, launch.Applied);
            Assert.Equal("same instance", launch.WorldLoad);
        }

        /// <summary>The old version as a <c>Mods\bettermods</c> folder, the only layout 1.2.0's hook supports.</summary>
        [ReleasedHookTheory]
        [MemberData(nameof(Hooks))]
        public void Launch_OldInstalledAsFolder_ReachesTheNewEntryPoint(string label)
        {
            string folder = Directory.CreateDirectory(Path.Combine(box.Mods, "bettermods")).FullName;
            File.WriteAllText(Path.Combine(folder, "modinfo.json"), Sandbox.ModInfo(OldVersion(label), Game));
            File.WriteAllBytes(Path.Combine(folder, "BetterMods.dll"), SyntheticAssemblies.Mod(OldVersion(label)));
            string zip = box.Install(NewVersion(label), Game);

            ProbeResult launch = box.Launch(withApi: true, hook: Hook(label), worldZip: zip);

            Assert.Equal(new[] { NewVersion(label) }, launch.Applied);
            Assert.Equal("same instance", launch.WorldLoad);
        }

        /// <summary>
        /// The state after one world load without the hook (new zip extracted, old folder swept), if
        /// the old hook were still in place. Fails for 1.2.0, whose hook never looks at zips.
        /// </summary>
        [ReleasedHookTheory]
        [MemberData(nameof(Hooks))]
        public void Recovery_AfterOneWorldLoad_OldHookStillInPlace_RunsNew(string label)
        {
            box.Install(OldVersion(label), Game);
            string zip = box.ExtractAsGame(box.Install(NewVersion(label), Game));

            ProbeResult launch = box.Launch(withApi: true, hook: Hook(label), worldZip: zip);

            Assert.Equal(new[] { NewVersion(label) }, launch.Applied);
            Assert.Equal("same instance", launch.WorldLoad);
        }

        /// <summary>
        /// The same state with the hook file already replaced by the current one, which is what the
        /// new BetterMods does when it runs (StartupHookInstaller; not itself exercised here).
        /// </summary>
        [ReleasedHookTheory]
        [MemberData(nameof(Hooks))]
        public void Recovery_AfterOneWorldLoad_HookReplaced_RunsNew(string label)
        {
            box.Install(OldVersion(label), Game);
            string zip = box.ExtractAsGame(box.Install(NewVersion(label), Game));

            ProbeResult launch = box.Launch(withApi: true, worldZip: zip);

            Assert.Equal(new[] { NewVersion(label) }, launch.Applied);
            Assert.Equal("same instance", launch.WorldLoad);
        }

        /// <summary>Observation only: what each hook does when both versions are extracted.</summary>
        [ReleasedHookTheory]
        [MemberData(nameof(Hooks))]
        public void BothExtracted_NeverRunsOld(string label)
        {
            box.ExtractAsGame(box.Install(OldVersion(label), Game));
            box.ExtractAsGame(box.Install(NewVersion(label), Game));

            Assert.DoesNotContain(OldVersion(label), box.Launch(withApi: true, hook: Hook(label)).Applied);
        }

        /// <summary>Observation only: does deleting the old zip before the restart avoid the old version?</summary>
        [ReleasedHookTheory]
        [MemberData(nameof(Hooks))]
        public void OldZipDeleted_NeverRunsOld(string label)
        {
            string old = box.ExtractAsGame(box.Install(OldVersion(label), Game));
            string zip = box.Install(NewVersion(label), Game);
            File.Delete(old);

            ProbeResult launch = box.Launch(withApi: true, hook: Hook(label), worldZip: zip);

            Assert.DoesNotContain(OldVersion(label), launch.Applied);
            Assert.Contains(launch.WorldLoad, new[] { "same instance", "loaded" });
        }

        [ReleasedHookTheory]
        [MemberData(nameof(Hooks))]
        public void CallsTheCurrentEntryPoint(string label)
        {
            EntryPointContract.AssertMatchesCurrentSource(Hook(label));
        }
    }
}
