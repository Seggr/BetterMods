using System.Collections.Generic;
using System.Linq;
using BetterMods.Config;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary><see cref="ConfigFileMatcher.Group"/>: how each file was matched, and the ConfigLib description it carries.</summary>
    public class ConfigFileMatcherMatchKindTests
    {
        private const string Dir = "C:\\Game\\ModConfig\\";

        private static string[] Files(params string[] names) => names.Select(n => Dir + n).ToArray();

        private static ConfigDeclarationFile Declares(string modId, params string[] files)
        {
            return new ConfigDeclarationFile
            {
                Source = modId + ".zip!bettermods-config.json",
                Configs = files.Select(f => new ConfigDeclaration { File = f }).ToList()
            };
        }

        private static ConfigFileEntry Find(IEnumerable<ConfigFileGroup> groups, string fileName)
        {
            return groups.SelectMany(g => g.Files).Single(f => f.FileName == fileName);
        }

        [Fact]
        public void Group_RecordsEachMatchKind()
        {
            ConfigDeclaration lib = new ConfigDeclaration { File = "libsettings.json" };
            ModConfigSource[] mods =
            {
                new ModConfigSource { ModId = "declarer", Name = "Declarer", Declaration = Declares("declarer", "custom.json") },
                new ModConfigSource { ModId = "libmod", Name = "Lib Mod", ClaimedFiles = new[] { "libsettings.json" }, ConfigLibDeclaration = lib },
                new ModConfigSource { ModId = "guessme", Name = "Guess Me" }
            };

            List<string> warnings = new List<string>();
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(Files("custom.json", "libsettings.json", "guessme.json", "nobody.json"), mods, warnings);

            Assert.Empty(warnings);

            ConfigFileEntry custom = Find(groups, "custom.json");
            Assert.Equal(ConfigFileMatch.Declared, custom.Match);
            Assert.NotNull(custom.Declaration);
            Assert.Null(custom.ConfigLibDeclaration);

            ConfigFileEntry libFile = Find(groups, "libsettings.json");
            Assert.Equal(ConfigFileMatch.ConfigLib, libFile.Match);
            Assert.Null(libFile.Declaration);
            Assert.Same(lib, libFile.ConfigLibDeclaration);
            Assert.Equal("libmod", groups.Single(g => g.Files.Contains(libFile)).ModId);

            ConfigFileEntry guessed = Find(groups, "guessme.json");
            Assert.Equal(ConfigFileMatch.Name, guessed.Match);
            Assert.Null(guessed.ConfigLibDeclaration);

            ConfigFileEntry nobody = Find(groups, "nobody.json");
            Assert.Equal(ConfigFileMatch.None, nobody.Match);
            Assert.True(groups.Single(g => g.Files.Contains(nobody)).IsOther);
        }

        [Fact]
        public void Group_ClaimedWithoutDescription_IsConfigLibWithNullDeclaration()
        {
            ModConfigSource mod = new ModConfigSource { ModId = "libmod", Name = "Lib Mod", ClaimedFiles = new[] { "LibSettings.json" } };
            ConfigFileEntry entry = Find(ConfigFileMatcher.Group(Files("libsettings.JSON"), new[] { mod }, null), "libsettings.JSON");

            Assert.Equal(ConfigFileMatch.ConfigLib, entry.Match);
            Assert.Null(entry.ConfigLibDeclaration);
        }

        [Fact]
        public void Group_DeclarationOutranksAnotherModsConfigLibClaim()
        {
            ConfigDeclaration lib = new ConfigDeclaration { File = "shared.json" };
            ModConfigSource[] mods =
            {
                new ModConfigSource { ModId = "libmod", Name = "Lib Mod", ClaimedFiles = new[] { "shared.json" }, ConfigLibDeclaration = lib },
                new ModConfigSource { ModId = "declarer", Name = "Declarer", Declaration = Declares("declarer", "shared.json") }
            };

            List<string> warnings = new List<string>();
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(Files("shared.json"), mods, warnings);

            ConfigFileEntry entry = Find(groups, "shared.json");
            Assert.Equal(ConfigFileMatch.Declared, entry.Match);
            Assert.Null(entry.ConfigLibDeclaration);
            Assert.Equal("declarer", Assert.Single(groups).ModId);
            Assert.Contains("libmod", Assert.Single(warnings));
        }

        [Fact]
        public void Group_SameModDeclaresAndClaims_IsDeclared_NoWarning()
        {
            ModConfigSource mod = new ModConfigSource
            {
                ModId = "both",
                Name = "Both",
                Declaration = Declares("both", "both-settings.json"),
                ClaimedFiles = new[] { "both-settings.json" },
                ConfigLibDeclaration = new ConfigDeclaration { File = "both-settings.json" }
            };

            List<string> warnings = new List<string>();
            ConfigFileEntry entry = Find(ConfigFileMatcher.Group(Files("both-settings.json"), new[] { mod }, warnings), "both-settings.json");

            Assert.Empty(warnings);
            Assert.Equal(ConfigFileMatch.Declared, entry.Match);
            Assert.NotNull(entry.Declaration);
            Assert.Null(entry.ConfigLibDeclaration);
        }

        [Fact]
        public void Group_SecondConfigLibClaim_FirstKeepsItsDescription()
        {
            ConfigDeclaration first = new ConfigDeclaration { File = "shared.json" };
            ConfigDeclaration second = new ConfigDeclaration { File = "shared.json" };
            ModConfigSource[] mods =
            {
                new ModConfigSource { ModId = "first", Name = "First", ClaimedFiles = new[] { "shared.json" }, ConfigLibDeclaration = first },
                new ModConfigSource { ModId = "second", Name = "Second", ClaimedFiles = new[] { "shared.json" }, ConfigLibDeclaration = second }
            };

            List<string> warnings = new List<string>();
            ConfigFileEntry entry = Find(ConfigFileMatcher.Group(Files("shared.json"), mods, warnings), "shared.json");

            Assert.Same(first, entry.ConfigLibDeclaration);
            Assert.Single(warnings);
        }
    }
}
