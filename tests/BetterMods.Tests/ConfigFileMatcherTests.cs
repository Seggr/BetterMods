using System.Collections.Generic;
using System.Linq;
using BetterMods.Config;
using Xunit;

namespace BetterMods.Tests
{
    public class ConfigFileMatcherTests
    {
        // ---------------------------------------------------------------- helpers

        private const string Dir = "C:\\Game\\ModConfig\\";

        private static string[] Files(params string[] names) => names.Select(n => Dir + n).ToArray();

        private static ModConfigSource Mod(string modId, string name = null, params string[] declaredFiles)
        {
            ConfigDeclarationFile declaration = declaredFiles.Length == 0
                ? null
                : new ConfigDeclarationFile
                {
                    Source = modId + ".zip!bettermods-config.json",
                    Configs = declaredFiles.Select(f => new ConfigDeclaration { File = f }).ToList()
                };
            return new ModConfigSource { ModId = modId, Name = name, Declaration = declaration };
        }

        /// <summary>"Title[modid]: file, file*" per group, a "*" marking a file with a declaration.</summary>
        private static List<string> Shape(IEnumerable<ConfigFileGroup> groups)
        {
            return groups.Select(g => g.Title + "[" + (g.ModId ?? "-") + "]: "
                                      + string.Join(", ", g.Files.Select(f => f.FileName + (f.Declaration != null ? "*" : ""))))
                         .ToList();
        }

        // ---------------------------------------------------------------- declarations

        [Fact]
        public void Group_DeclaredFileIsAuthoritative_EvenWithAnUnrelatedName()
        {
            List<string> warnings = new List<string>();
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("weird-name.json", "alpha.json", "beta.json"),
                new[] { Mod("alpha", "Alpha", "weird-name.json", "beta.json"), Mod("beta", "Beta") },
                warnings);

            Assert.Empty(warnings);
            // beta.json would match the beta mod by name, but alpha declares it.
            Assert.Equal(new[] { "Alpha[alpha]: alpha.json, beta.json*, weird-name.json*" }, Shape(groups));

            ConfigFileEntry weird = groups[0].Files.Single(f => f.FileName == "weird-name.json");
            Assert.Equal(Dir + "weird-name.json", weird.FullPath);
            Assert.Equal("weird-name.json", weird.Declaration.File);
        }

        [Fact]
        public void Group_DeclaredFileMatchesCaseInsensitively()
        {
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(Files("Settings.JSON"), new[] { Mod("alpha", "Alpha", "settings.json") }, null);
            Assert.Equal(new[] { "Alpha[alpha]: Settings.JSON*" }, Shape(groups));
        }

        [Fact]
        public void Group_TwoModsDeclareTheSameFile_FirstWinsWithAWarning()
        {
            List<string> warnings = new List<string>();
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("shared.json"),
                new[] { Mod("first", "First", "shared.json"), Mod("second", "Second", "Shared.json") },
                warnings);

            Assert.Equal(new[] { "First[first]: shared.json*" }, Shape(groups));
            Assert.Single(warnings);
            Assert.Contains("second", warnings[0]);
            Assert.Contains("first", warnings[0]);
            Assert.Contains("ignored", warnings[0]);
        }

        [Fact]
        public void Group_SameModDeclaringAFileTwice_DoesNotWarn()
        {
            List<string> warnings = new List<string>();
            ModConfigSource twice = new ModConfigSource
            {
                ModId = "m",
                Name = "M",
                Declaration = new ConfigDeclarationFile
                {
                    Configs = new List<ConfigDeclaration> { new ConfigDeclaration { File = "x.json" }, new ConfigDeclaration { File = "X.json" } }
                }
            };

            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(Files("x.json"), new[] { twice }, warnings);
            Assert.Empty(warnings);
            Assert.Single(groups);
            Assert.Same(twice.Declaration.Configs[0], groups[0].Files[0].Declaration);
        }

        [Fact]
        public void Group_DeclaredButMissingFile_ProducesNothing()
        {
            List<string> warnings = new List<string>();
            Assert.Empty(ConfigFileMatcher.Group(Files(), new[] { Mod("ghostmod", "Ghost", "ghost.json") }, warnings));
            Assert.Empty(warnings);

            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(Files("unrelated.json"), new[] { Mod("ghostmod", "Ghost", "ghost.json") }, null);
            Assert.Equal(new[] { "Other configs[-]: unrelated.json" }, Shape(groups));
        }

        // ---------------------------------------------------------------- MatchByName

        [Fact]
        public void MatchByName_ExactBeatsSeparatorFree()
        {
            Assert.Equal("mymod", ConfigFileMatcher.MatchByName("mymod.json", new[] { "my-mod", "mymod" }));
            Assert.Equal("my-mod", ConfigFileMatcher.MatchByName("My-Mod.json", new[] { "my-mod", "mymod" }));
        }

        [Theory]
        [InlineData("My_Mod.json", "my-mod")]
        [InlineData("my mod.json", "my-mod")]
        [InlineData("my.mod.json", "my-mod")]
        [InlineData("MYMOD.json", "my-mod")]
        public void MatchByName_SeparatorFree(string file, string expected)
        {
            Assert.Equal(expected, ConfigFileMatcher.MatchByName(file, new[] { "my-mod", "other" }));
        }

        [Fact]
        public void MatchByName_Ambiguous_IsNull()
        {
            Assert.Null(ConfigFileMatcher.MatchByName("my_mod.json", new[] { "my-mod", "mymod" }));
            Assert.Null(ConfigFileMatcher.MatchByName("a.b.json", new[] { "a-b", "a_b" }));
        }

        [Fact]
        public void MatchByName_DuplicateIdsAreNotAmbiguous()
        {
            Assert.Equal("MyMod", ConfigFileMatcher.MatchByName("mymod.json", new[] { "MyMod", "mymod" }));
        }

        [Theory]
        [InlineData("abc.JSON", "abc")]
        [InlineData("abc.json", "abc")]
        [InlineData("abc", "abc")]
        public void MatchByName_StripsJson(string file, string expected)
        {
            Assert.Equal(expected, ConfigFileMatcher.MatchByName(file, new[] { "abc", "abcjson" }));
        }

        [Theory]
        [InlineData(".json")]
        [InlineData("-_.json")]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("unknown.json")]
        public void MatchByName_NoMatch(string file)
        {
            Assert.Null(ConfigFileMatcher.MatchByName(file, new[] { "abc", "", null }));
        }

        [Fact]
        public void MatchByName_NullIds_IsNull()
        {
            Assert.Null(ConfigFileMatcher.MatchByName("abc.json", null));
        }

        [Theory]
        [InlineData("a-b_c.d e", "abcde")]
        [InlineData("", "")]
        [InlineData(null, "")]
        public void StripSeparators(string input, string expected)
        {
            Assert.Equal(expected, ConfigFileMatcher.StripSeparators(input));
        }

        // ---------------------------------------------------------------- MatchByPrefix

        [Theory]
        [InlineData("betteruix-vanilla.json")]
        [InlineData("betteruix_vanilla.json")]
        public void MatchByPrefix_IdThenSeparatorThenText(string file)
        {
            Assert.Equal("betteruix", ConfigFileMatcher.MatchByPrefix(file, new[] { "betteruix" }));
        }

        [Fact]
        public void MatchByPrefix_IsCaseInsensitive_AndKeepsTheIdsCasing()
        {
            Assert.Equal("betteruix", ConfigFileMatcher.MatchByPrefix("BetterUIX-Vanilla.JSON", new[] { "betteruix" }));
            Assert.Equal("BetterUIX", ConfigFileMatcher.MatchByPrefix("betteruix-vanilla.json", new[] { "BetterUIX" }));
        }

        [Fact]
        public void MatchByPrefix_LongestIdWins_InEitherOrder()
        {
            Assert.Equal("betteruix", ConfigFileMatcher.MatchByPrefix("betteruix-vanilla.json", new[] { "better", "betteruix" }));
            Assert.Equal("betteruix", ConfigFileMatcher.MatchByPrefix("betteruix-vanilla.json", new[] { "betteruix", "better" }));
        }

        [Theory]
        [InlineData("betteruix-.json")]          // nothing after the separator
        [InlineData("betteruix_.json")]
        [InlineData("betteruix.vanilla.json")]   // separator other than - or _
        [InlineData("betteruix vanilla.json")]
        [InlineData("betteruixvanilla.json")]    // no separator
        [InlineData("my-betteruix-x.json")]      // id not at the start
        [InlineData("betteruix.json")]           // the id alone is not a prefix match
        public void MatchByPrefix_NoMatch(string file)
        {
            Assert.Null(ConfigFileMatcher.MatchByPrefix(file, new[] { "betteruix" }));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void MatchByPrefix_NullOrEmptyFileName_IsNull(string file)
        {
            Assert.Null(ConfigFileMatcher.MatchByPrefix(file, new[] { "betteruix" }));
        }

        [Fact]
        public void MatchByPrefix_NullIds_IsNull()
        {
            Assert.Null(ConfigFileMatcher.MatchByPrefix("betteruix-vanilla.json", null));
        }

        [Fact]
        public void MatchByPrefix_NullAndEmptyIdsInTheList_AreSkipped()
        {
            Assert.Null(ConfigFileMatcher.MatchByPrefix("betteruix-vanilla.json", new[] { null, "" }));
            Assert.Null(ConfigFileMatcher.MatchByPrefix("-vanilla.json", new[] { null, "" }));
            Assert.Equal("betteruix", ConfigFileMatcher.MatchByPrefix("betteruix-vanilla.json", new[] { null, "", "betteruix" }));
        }

        [Fact]
        public void MatchByPrefix_DuplicateIdsAreNotAmbiguous()
        {
            Assert.Equal("MyMod", ConfigFileMatcher.MatchByPrefix("mymod-extra.json", new[] { "MyMod", "mymod" }));
        }

        [Fact]
        public void MatchByPrefix_IdsContainingSeparators_LongestWins()
        {
            Assert.Equal("my-mod", ConfigFileMatcher.MatchByPrefix("my-mod-settings.json", new[] { "my", "my-mod" }));
            Assert.Equal("my-mod", ConfigFileMatcher.MatchByPrefix("my-mod-settings.json", new[] { "my-mod", "my" }));
        }

        // ---------------------------------------------------------------- MatchByName tier order

        [Fact]
        public void MatchByName_ExactBeatsPrefix()
        {
            Assert.Equal("my-mod", ConfigFileMatcher.MatchByName("my-mod.json", new[] { "my", "my-mod" }));
        }

        [Fact]
        public void MatchByName_SeparatorFreeBeatsPrefix()
        {
            Assert.Equal("my-mod", ConfigFileMatcher.MatchByName("my_mod.json", new[] { "my", "my-mod" }));
        }

        [Fact]
        public void MatchByName_PrefixIsTheLastTier()
        {
            Assert.Equal("betteruix", ConfigFileMatcher.MatchByName("betteruix-vanilla.json", new[] { "betteruix", "other" }));
        }

        [Fact]
        public void MatchByName_AmbiguousEarlierTier_DoesNotFallThroughToPrefix()
        {
            Assert.Null(ConfigFileMatcher.MatchByName("my_mod.json", new[] { "my-mod", "mymod", "my" }));
        }

        [Fact]
        public void MatchByName_IdsContainingSeparators_LongestPrefixWins()
        {
            Assert.Equal("my-mod", ConfigFileMatcher.MatchByName("my-mod-settings.json", new[] { "my", "my-mod" }));
        }

        [Fact]
        public void Group_PrefixMatchedFiles_JoinTheModsGroup()
        {
            List<string> warnings = new List<string>();
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("betteruix-vanilla.json", "betteruix-theme.json"), new[] { Mod("betteruix", "BetterUIX") }, warnings);

            Assert.Empty(warnings);
            Assert.Equal(new[] { "BetterUIX[betteruix]: betteruix-theme.json, betteruix-vanilla.json" }, Shape(groups));
            Assert.DoesNotContain(groups, g => g.IsOther);
        }

        [Fact]
        public void Group_DeclarationBeatsPrefix()
        {
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("betteruix-vanilla.json", "betteruix-theme.json"),
                new[] { Mod("alpha", "Alpha", "betteruix-vanilla.json"), Mod("betteruix", "BetterUIX") },
                null);

            Assert.Equal(new[]
            {
                "Alpha[alpha]: betteruix-vanilla.json*",
                "BetterUIX[betteruix]: betteruix-theme.json"
            }, Shape(groups));
        }

        // ---------------------------------------------------------------- grouping and sorting

        [Fact]
        public void Group_SortsGroupsByTitleWithOtherLast_AndFilesByName()
        {
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("zzz-unknown.json", "zeta.json", "b-file.json", "alpha2.json", "A-file.json", "aaa-unknown.json"),
                new[] { Mod("zeta", "Zeta", "b-file.json", "A-file.json"), Mod("alpha2", "alpha") },
                null);

            Assert.Equal(new[]
            {
                "alpha[alpha2]: alpha2.json",
                "Zeta[zeta]: A-file.json*, b-file.json*, zeta.json",
                "Other configs[-]: aaa-unknown.json, zzz-unknown.json"
            }, Shape(groups));

            ConfigFileGroup other = groups.Last();
            Assert.True(other.IsOther);
            Assert.Null(other.ModId);
            Assert.Equal(ConfigFileMatcher.OtherGroupTitle, other.Title);
            Assert.False(groups[0].IsOther);
        }

        [Fact]
        public void Group_OtherIsLastEvenWhenItsTitleSortsFirst()
        {
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("x.json", "zebra.json"), new[] { Mod("zebra", "Zebra") }, null);
            Assert.Equal(new[] { "Zebra[zebra]: zebra.json", "Other configs[-]: x.json" }, Shape(groups));
        }

        [Fact]
        public void Group_TitleFallsBackToTheModId()
        {
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("a.json", "b.json"), new[] { Mod("a", null), Mod("b", "   ") }, null);
            Assert.Equal(new[] { "a[a]: a.json", "b[b]: b.json" }, Shape(groups));
        }

        [Fact]
        public void Group_SameTitle_TieBrokenByModId()
        {
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("zz.json", "aa.json"), new[] { Mod("zz", "Same"), Mod("aa", "Same") }, null);
            Assert.Equal(new[] { "Same[aa]: aa.json", "Same[zz]: zz.json" }, Shape(groups));
        }

        [Fact]
        public void Group_NullsAndBlankIdsAreTolerated()
        {
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                new[] { null, "", Dir + "x.json" },
                new[] { null, new ModConfigSource { ModId = "" }, new ModConfigSource { ModId = null } },
                null);
            Assert.Equal(new[] { "Other configs[-]: x.json" }, Shape(groups));

            Assert.Empty(ConfigFileMatcher.Group(null, null, null));
        }

        [Fact]
        public void Group_NoOtherGroupWhenEverythingMatched()
        {
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(Files("a.json"), new[] { Mod("a", "A") }, null);
            Assert.DoesNotContain(groups, g => g.IsOther);
        }
    }
}
