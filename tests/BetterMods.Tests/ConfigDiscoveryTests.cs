using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterMods.Config;
using Xunit;

namespace BetterMods.Tests
{
    public class ConfigDiscoveryTests
    {
        private static List<string> Names(IEnumerable<string> paths) => paths.Select(Path.GetFileName).ToList();

        [Fact]
        public void FindConfigFiles_ExcludesOwnFileSubfoldersAndTempFiles()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("mymod.json", "{}");
            temp.Write("bettermods.json", "{}");
            temp.Write("BetterMods\\hook.json", "{}");
            temp.Write("sub\\nested.json", "{}");
            Directory.CreateDirectory(temp.File("folder.json"));
            temp.Write("mymod.json.bak", "{}");
            temp.Write("mymod.json.tmp", "{}");
            temp.Write("mymod.tmp", "{}");
            temp.Write(".mymod.json.0123456789abcdef" + ConfigFileIo.TempSuffix, "{}");
            temp.Write("notes.txt", "x");
            temp.Write(".json", "{}");

            List<string> warnings = new List<string>();
            List<string> found = ConfigDiscovery.FindConfigFiles(temp.Path, warnings);

            Assert.Empty(warnings);
            Assert.Equal(new[] { "mymod.json" }, Names(found));
            Assert.All(found, p => Assert.True(Path.IsPathRooted(p)));
            Assert.Equal(temp.File("mymod.json"), found[0]);
        }

        [Theory]
        [InlineData("bettermods.json")]
        [InlineData("BetterMods.json")]
        [InlineData("BETTERMODS.JSON")]
        public void FindConfigFiles_ExcludesBetterModsJsonInAnyCase(string name)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write(name, "{}");
            temp.Write("other.json", "{}");

            Assert.Equal(new[] { "other.json" }, Names(ConfigDiscovery.FindConfigFiles(temp.Path, null)));
        }

        [Fact]
        public void FindConfigFiles_SortsCaseInsensitively_AndAcceptsAnyJsonCase()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("charlie.json", "{}");
            temp.Write("Beta.JSON", "{}");
            temp.Write("alpha.json", "{}");
            temp.Write("_under.json", "{}");

            List<string> names = Names(ConfigDiscovery.FindConfigFiles(temp.Path, null));
            // OrdinalIgnoreCase compares upper-cased chars: 'A'..'Z' (0x41..) sort before '_' (0x5F).
            // A plain ordinal sort would put "Beta.JSON" first.
            Assert.Equal(new[] { "alpha.json", "Beta.JSON", "charlie.json", "_under.json" }, names);
        }

        [Fact]
        public void FindConfigFiles_MissingOrEmptyFolder_IsEmpty()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            List<string> warnings = new List<string>();

            Assert.Empty(ConfigDiscovery.FindConfigFiles(temp.File("does-not-exist"), warnings));
            Assert.Empty(ConfigDiscovery.FindConfigFiles(temp.Path, warnings));
            Assert.Empty(ConfigDiscovery.FindConfigFiles(null, warnings));
            Assert.Empty(ConfigDiscovery.FindConfigFiles("", warnings));
            Assert.Empty(warnings);
        }

        [Theory]
        [InlineData("mymod.json", true)]
        [InlineData("MyMod.JSON", true)]
        [InlineData("a.b.json", true)]
        [InlineData("bettermods.json", false)]
        [InlineData("BetterMods.Json", false)]
        [InlineData(".json", false)]
        [InlineData("mymod.json.bak", false)]
        [InlineData("mymod.tmp", false)]
        [InlineData(".mymod.json.abc.bettermods-tmp", false)]
        [InlineData("mymod", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsCandidate(string name, bool expected)
        {
            Assert.Equal(expected, ConfigDiscovery.IsCandidate(name));
        }
    }
}
