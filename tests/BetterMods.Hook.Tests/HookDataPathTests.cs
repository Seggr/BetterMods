using System;
using System.IO;
using Xunit;
using Xunit.Abstractions;

namespace BetterMods.Hook.Tests
{
    /// <summary>
    /// HookPaths' dev-environment rule and the data path it picks when there is no <c>--dataPath</c>,
    /// with the CURRENT hook run from a fake game folder in a child process (see <see cref="Sandbox"/>).
    /// A folder is a dev environment only when it has neither <c>&lt;bin&gt;/assets</c> nor, since the
    /// 1.23 macOS app bundle layout, <c>&lt;bin&gt;/../Resources/assets</c>.
    /// </summary>
    public sealed class HookDataPathTests : IDisposable
    {
        private readonly Sandbox box;

        public HookDataPathTests(ITestOutputHelper output)
        {
            box = new Sandbox(output);
        }

        public void Dispose()
        {
            box.Dispose();
        }

        private static string Trim(string path)
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static void AssertInstall(ProbeResult result, string game)
        {
            Assert.False(result.IsDevEnvironment);

            string dataPath = Trim(result.Paths["DataPath"]);
            Assert.Equal(Trim(Path.Combine(result.KnownFolderAppData, "VintagestoryData")), dataPath);
            Assert.NotEqual(Trim(game), dataPath);
            Assert.False((dataPath + Path.DirectorySeparatorChar).StartsWith(Trim(game) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase), "The data path is inside the game folder: " + dataPath);
        }

        [Fact]
        public void MacAppBundleAssets_IsNotDev_DataPathIsAppData()
        {
            // <bundle>/Contents/MacOS (binaries) beside <bundle>/Contents/Resources/assets.
            Directory.CreateDirectory(Path.Combine(box.Root, "Resources", "assets"));
            Assert.False(Directory.Exists(Path.Combine(box.Game, "assets")));

            AssertInstall(box.ResolveDataPath(), box.Game);
        }

        [Fact]
        public void AssetsBesideBinaries_IsNotDev_DataPathIsAppData()
        {
            Directory.CreateDirectory(Path.Combine(box.Game, "assets"));

            AssertInstall(box.ResolveDataPath(), box.Game);
        }

        [Fact]
        public void NoAssets_IsDev_DataPathIsGameFolder()
        {
            Assert.False(Directory.Exists(Path.Combine(box.Game, "assets")));
            Assert.False(Directory.Exists(Path.Combine(box.Root, "Resources", "assets")));

            ProbeResult result = box.ResolveDataPath();

            Assert.True(result.IsDevEnvironment);
            Assert.Equal(Trim(box.Game), Trim(result.Paths["DataPath"]));
            Assert.Equal(Trim(box.Game), Trim(result.Paths["GameDirectory"]));
        }

        [Fact]
        public void ResourcesWithoutAssets_IsDev()
        {
            // Only the assets folder counts, not a bare Resources folder.
            Directory.CreateDirectory(Path.Combine(box.Root, "Resources"));

            ProbeResult result = box.ResolveDataPath();

            Assert.True(result.IsDevEnvironment);
            Assert.Equal(Trim(box.Game), Trim(result.Paths["DataPath"]));
        }
    }
}
