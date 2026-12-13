using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterMods.Config;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary><see cref="ConfigDiscovery.FindFolderConfigFiles"/>: candidate files one folder down in ModConfig.</summary>
    public class ConfigDiscoveryFolderTests
    {
        /// <summary>"folder/file" per path.</summary>
        private static List<string> Relative(IEnumerable<string> paths)
        {
            return paths.Select(p => Path.GetFileName(Path.GetDirectoryName(p)) + "/" + Path.GetFileName(p)).ToList();
        }

        [Fact]
        public void FindFolderConfigFiles_OneLevelDown_OwnFolderSkipped_SortedByFolderThenFile()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("top.json", "{}");
            temp.Write("zeta\\b.json", "{}");
            temp.Write("zeta\\A.json", "{}");
            temp.Write("Alpha\\z.json", "{}");
            temp.Write("beta\\c.json", "{}");
            temp.Write("beta\\deeper\\d.json", "{}");
            temp.Write("beta\\notes.txt", "x");
            temp.Write("beta\\c.json.bak", "{}");
            temp.Write("beta\\bettermods.json", "{}");
            temp.Write("BetterMods\\hook.json", "{}");
            temp.Write("bettermods\\other.json", "{}");
            Directory.CreateDirectory(temp.File("empty"));

            List<string> warnings = new List<string>();
            List<string> found = ConfigDiscovery.FindFolderConfigFiles(temp.Path, warnings);

            Assert.Empty(warnings);
            Assert.Equal(new[] { "Alpha/z.json", "beta/c.json", "zeta/A.json", "zeta/b.json" }, Relative(found));
            Assert.All(found, p => Assert.True(Path.IsPathRooted(p)));
            Assert.Equal(temp.File("Alpha\\z.json"), found[0]);
        }

        [Fact]
        public void FindFolderConfigFiles_MissingOrEmptyPath_Empty()
        {
            List<string> warnings = new List<string>();
            Assert.Empty(ConfigDiscovery.FindFolderConfigFiles(null, warnings));
            Assert.Empty(ConfigDiscovery.FindFolderConfigFiles("", warnings));
            Assert.Empty(ConfigDiscovery.FindFolderConfigFiles(Path.Combine(Path.GetTempPath(), "BetterMods.Tests", "missing-" + System.Guid.NewGuid().ToString("N")), warnings));
            Assert.Empty(warnings);
        }

        [Fact]
        public void FindFolderConfigFiles_NoSubfolders_Empty()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("top.json", "{}");
            Assert.Empty(ConfigDiscovery.FindFolderConfigFiles(temp.Path, null));
        }
    }
}
