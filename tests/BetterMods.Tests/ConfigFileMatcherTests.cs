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

        // ---------------------------------------------------------------- claimed files (ConfigLib's "file")

        private static ModConfigSource Claim(string modId, string name, params string[] claimedFiles)
        {
            return new ModConfigSource { ModId = modId, Name = name, ClaimedFiles = claimedFiles };
        }

        [Fact]
        public void Group_ClaimedFile_GoesToItsMod_Undeclared()
        {
            List<string> warnings = new List<string>();
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("ps-v2-settings.json", "unrelated.json"),
                new[] { Claim("primitivesurvival", "Primitive Survival", "PS-v2-Settings.json") },
                warnings);

            Assert.Empty(warnings);
            Assert.Equal(new[]
            {
                "Primitive Survival[primitivesurvival]: ps-v2-settings.json",
                "Other configs[-]: unrelated.json"
            }, Shape(groups));

            ConfigFileEntry claimed = groups[0].Files.Single();
            Assert.Null(claimed.Declaration);
            Assert.Equal(Dir + "ps-v2-settings.json", claimed.FullPath);
        }

        [Fact]
        public void Group_ClaimedFile_BeatsTheNameHeuristic()
        {
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("beta.json"), new[] { Mod("beta", "Beta"), Claim("alpha", "Alpha", "beta.json") }, null);
            Assert.Equal(new[] { "Alpha[alpha]: beta.json" }, Shape(groups));
        }

        [Fact]
        public void Group_AnotherModsDeclaration_BeatsAClaim_WithAWarning()
        {
            // The claimer comes first in mod order and still loses: claims rank below every declaration.
            List<string> warnings = new List<string>();
            ModConfigSource declarer = Mod("declarer", "Declarer", "shared.json");
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("shared.json"), new[] { Claim("claimer", "Claimer", "Shared.json"), declarer }, warnings);

            Assert.Equal(new[] { "Declarer[declarer]: shared.json*" }, Shape(groups));
            Assert.Same(declarer.Declaration.Configs[0], groups[0].Files[0].Declaration);
            Assert.Single(warnings);
            Assert.StartsWith("claimer ", warnings[0]);
            Assert.Contains("declarer", warnings[0]);
            Assert.Contains("ConfigLib", warnings[0]);
            Assert.Contains("ignored", warnings[0]);
        }

        [Fact]
        public void Group_SameModDeclaresAndClaims_DeclarationWins_NoWarning()
        {
            List<string> warnings = new List<string>();
            ModConfigSource mod = new ModConfigSource
            {
                ModId = "mymod",
                Name = "My Mod",
                Declaration = new ConfigDeclarationFile { Configs = new List<ConfigDeclaration> { new ConfigDeclaration { File = "cfg.json" } } },
                ClaimedFiles = new[] { "CFG.json" }
            };

            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(Files("cfg.json"), new[] { mod }, warnings);

            Assert.Empty(warnings);
            Assert.Equal(new[] { "My Mod[mymod]: cfg.json*" }, Shape(groups));
            Assert.Same(mod.Declaration.Configs[0], groups[0].Files[0].Declaration);
        }

        [Fact]
        public void Group_TwoModsClaimTheSameFile_FirstWinsWithAWarning()
        {
            List<string> warnings = new List<string>();
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("shared.json"),
                new[] { Claim("first", "First", "shared.json"), Claim("second", "Second", "SHARED.json") },
                warnings);

            Assert.Equal(new[] { "First[first]: shared.json" }, Shape(groups));
            Assert.Null(groups[0].Files[0].Declaration);
            Assert.Single(warnings);
            Assert.StartsWith("second ", warnings[0]);
            Assert.Contains("first", warnings[0]);
            Assert.Contains("ignored", warnings[0]);
        }

        [Fact]
        public void Group_SameModClaimingAFileTwice_DoesNotWarn()
        {
            List<string> warnings = new List<string>();
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("x.json"), new[] { Claim("m", "M", "x.json", "X.json") }, warnings);

            Assert.Empty(warnings);
            Assert.Equal(new[] { "M[m]: x.json" }, Shape(groups));
        }

        [Fact]
        public void Group_ClaimedButMissingFile_ProducesNothing_AndBlankClaimsAreSkipped()
        {
            List<string> warnings = new List<string>();
            Assert.Empty(ConfigFileMatcher.Group(Files(), new[] { Claim("ghostmod", "Ghost", "ghost.json") }, warnings));
            Assert.Empty(ConfigFileMatcher.Group(Files(), new[] { Claim("m", "M", null, "") }, warnings));
            Assert.Empty(ConfigFileMatcher.Group(Files(), new[] { new ModConfigSource { ModId = "m", ClaimedFiles = new string[0] } }, warnings));
            Assert.Empty(warnings);

            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(Files("unrelated.json"), new[] { Claim("m", "M", null, "") }, null);
            Assert.Equal(new[] { "Other configs[-]: unrelated.json" }, Shape(groups));
        }

        // ---------------------------------------------------------------- MatchByName: the suffix stage

        [Fact]
        public void MatchByName_IdPlusConfig()
        {
            Assert.Equal("vsroofing", ConfigFileMatcher.MatchByName("VSRoofingConfig.json", new[] { "vsroofing" }));
            Assert.Equal("vsroofing", ConfigFileMatcher.MatchByName("VSRoofingConfig.json", new[] { "game", "vsroofing", "survival" }));
        }

        [Theory]
        [InlineData("primitivesurvival")]
        [InlineData("primitive_survival")]
        [InlineData("PrimitiveSurvival")]
        public void MatchByName_IdPlusDigits_AlsoSeparatorFree(string modId)
        {
            Assert.Equal(modId, ConfigFileMatcher.MatchByName("primitivesurvival5.json", new[] { "other", modId }));
        }

        [Theory]
        [InlineData("mymod-config.json")]
        [InlineData("mymod_settings.json")]
        [InlineData("mymodcfg.json")]
        [InlineData("mymod12.json")]
        [InlineData("MyModSettings.JSON")]
        [InlineData("mymod-CFG.json")]
        [InlineData("mymod_7.json")]
        public void MatchByName_IdPlusConfigSuffix(string file)
        {
            Assert.Equal("mymod", ConfigFileMatcher.MatchByName(file, new[] { "mymod" }));
        }

        [Theory]
        [InlineData("mymodconfigs.json")]
        [InlineData("mymod5config.json")]
        [InlineData("mymod12a.json")]
        [InlineData("mymodoptions.json")]
        [InlineData("xmymodcfg.json")]
        public void MatchByName_NotAConfigSuffix_NoMatch(string file)
        {
            Assert.Null(ConfigFileMatcher.MatchByName(file, new[] { "mymod" }));
        }

        [Theory]
        [InlineData("mymodconfigs.json")]
        [InlineData("mymod5config.json")]
        [InlineData("mymod-.json")]
        [InlineData("mymod.json")]
        public void MatchBySuffix_NoMatch(string file)
        {
            Assert.Null(ConfigFileMatcher.MatchBySuffix(file, new[] { "mymod" }));
        }

        [Fact]
        public void MatchByName_TrailingSeparatorOnly_IsTheSeparatorFreeStage_NotTheSuffixStage()
        {
            // "mymod-" is no config suffix (MatchBySuffix_NoMatch), but MatchByName's earlier
            // separator-free stage already squashes it to "mymod".
            Assert.Equal("mymod", ConfigFileMatcher.MatchByName("mymod-.json", new[] { "mymod" }));
        }

        [Theory]
        [InlineData("mod", "mod1")]
        [InlineData("mod1", "mod")]
        public void MatchByName_SuffixStage_LongestIdWins(string first, string second)
        {
            Assert.Equal("mod1", ConfigFileMatcher.MatchByName("mod12.json", new[] { first, second }));
            Assert.Equal("mod1", ConfigFileMatcher.MatchBySuffix("mod12.json", new[] { first, second }));
        }

        [Fact]
        public void MatchByName_SuffixStage_TieInSeparatorFreeLength_IsNull()
        {
            Assert.Null(ConfigFileMatcher.MatchByName("abcconfig.json", new[] { "a-bc", "abc" }));
            Assert.Null(ConfigFileMatcher.MatchBySuffix("abcconfig.json", new[] { "a-bc", "abc" }));
            Assert.Null(ConfigFileMatcher.MatchBySuffix("abcconfig.json", new[] { "abc", "a-bc" }));
        }

        [Fact]
        public void MatchBySuffix_DuplicateIdsAreNotAmbiguous_AndKeepTheIdsCasing()
        {
            Assert.Equal("MyMod", ConfigFileMatcher.MatchBySuffix("mymodconfig.json", new[] { "MyMod", "mymod" }));
        }

        [Fact]
        public void MatchBySuffix_NullsAndEmpties()
        {
            Assert.Null(ConfigFileMatcher.MatchBySuffix("mymodcfg.json", null));
            Assert.Null(ConfigFileMatcher.MatchBySuffix(null, new[] { "mymod" }));
            Assert.Null(ConfigFileMatcher.MatchBySuffix("", new[] { "mymod" }));
            Assert.Null(ConfigFileMatcher.MatchBySuffix(".json", new[] { "mymod" }));
            Assert.Null(ConfigFileMatcher.MatchBySuffix("cfg.json", new[] { null, "", "-_" }));
            Assert.Equal("mymod", ConfigFileMatcher.MatchBySuffix("mymodcfg.json", new[] { null, "", "-", "mymod" }));
        }

        [Fact]
        public void MatchByName_EarlierStagesComeFirst()
        {
            // Prefix stage: betteruix. At the suffix stage betteruix and better-uix would tie (both
            // 9 characters separator-free) and match nothing.
            string[] ids = { "better-uix", "betteruix" };
            Assert.Equal("betteruix", ConfigFileMatcher.MatchByName("betteruix-config.json", ids));
            Assert.Null(ConfigFileMatcher.MatchBySuffix("betteruix-config.json", ids));

            // Exact beats suffix: "mymodcfg" is an id of its own.
            Assert.Equal("mymodcfg", ConfigFileMatcher.MatchByName("mymodcfg.json", new[] { "mymod", "mymodcfg" }));

            // Separator-free beats suffix.
            Assert.Equal("my-mod-cfg", ConfigFileMatcher.MatchByName("mymodcfg.json", new[] { "mymod", "my-mod-cfg" }));
        }

        [Fact]
        public void MatchByName_AmbiguousEarlierStage_DoesNotFallThroughToSuffix()
        {
            // "a.b5" ties a-b5 / a_b5 at the separator-free stage; the suffix stage would give "ab".
            Assert.Equal("ab", ConfigFileMatcher.MatchBySuffix("a.b5.json", new[] { "a-b5", "a_b5", "ab" }));
            Assert.Null(ConfigFileMatcher.MatchByName("a.b5.json", new[] { "a-b5", "a_b5", "ab" }));
        }

        [Fact]
        public void Group_SuffixMatchedFiles_JoinTheModsGroup()
        {
            List<string> warnings = new List<string>();
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("VSRoofingConfig.json", "primitivesurvival5.json", "mymodconfigs.json"),
                new[] { Mod("vsroofing", "VS Roofing"), Mod("primitive_survival", "Primitive Survival"), Mod("mymod", "My Mod") },
                warnings);

            Assert.Empty(warnings);
            Assert.Equal(new[]
            {
                "Primitive Survival[primitive_survival]: primitivesurvival5.json",
                "VS Roofing[vsroofing]: VSRoofingConfig.json",
                "Other configs[-]: mymodconfigs.json"
            }, Shape(groups));
        }

        // ---------------------------------------------------------------- IsIdWithConfigSuffix

        [Theory]
        [InlineData("mymod-config", "mymod")]
        [InlineData("MyMod_Settings", "mymod")]
        [InlineData("mymodCFG", "mymod")]
        [InlineData("mymod12", "mymod")]
        [InlineData("mymod-7", "mymod")]
        [InlineData("mymod_0", "mymod")]
        [InlineData("my-modconfig", "my-mod")]
        public void IsIdWithConfigSuffix_True(string text, string id)
        {
            Assert.True(ConfigFileMatcher.IsIdWithConfigSuffix(text, id));
        }

        [Theory]
        [InlineData("mymod", "mymod")]
        [InlineData("mymod-", "mymod")]
        [InlineData("mymod_", "mymod")]
        [InlineData("mymod--config", "mymod")]
        [InlineData("mymod-_cfg", "mymod")]
        [InlineData("mymod.config", "mymod")]
        [InlineData("mymod config", "mymod")]
        [InlineData("mymodconfigs", "mymod")]
        [InlineData("mymod5config", "mymod")]
        [InlineData("mymod12a", "mymod")]
        [InlineData("mymod-1-2", "mymod")]
        [InlineData("mymod٥", "mymod")]   // a non-ASCII digit
        [InlineData("xmymodcfg", "mymod")]
        [InlineData("mymocfg", "mymod")]
        [InlineData(null, "mymod")]
        [InlineData("", "mymod")]
        [InlineData("mymodcfg", null)]
        [InlineData("mymodcfg", "")]
        public void IsIdWithConfigSuffix_False(string text, string id)
        {
            Assert.False(ConfigFileMatcher.IsIdWithConfigSuffix(text, id));
        }

        // ---------------------------------------------------------------- DescribeUnmatched

        [Fact]
        public void DescribeUnmatched_NullOrNoOtherGroup_IsNull()
        {
            Assert.Null(ConfigFileMatcher.DescribeUnmatched(null));
            Assert.Null(ConfigFileMatcher.DescribeUnmatched(new List<ConfigFileGroup>()));
            Assert.Null(ConfigFileMatcher.DescribeUnmatched(ConfigFileMatcher.Group(Files("a.json"), new[] { Mod("a", "A") }, null)));
        }

        [Fact]
        public void DescribeUnmatched_OneFile()
        {
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(Files("a.json", "stray.json"), new[] { Mod("a", "A") }, null);
            Assert.Equal("1 config file matched no mod: stray.json", ConfigFileMatcher.DescribeUnmatched(groups));
        }

        [Fact]
        public void DescribeUnmatched_SeveralFiles_InGroupOrder()
        {
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(
                Files("zz.json", "a.json", "Mid.json", "bb.json"), new[] { Mod("a", "A") }, null);
            Assert.Equal("3 config files matched no mod: bb.json, Mid.json, zz.json", ConfigFileMatcher.DescribeUnmatched(groups));
        }

        [Fact]
        public void DescribeUnmatched_ToleratesNullsAndBlankNames()
        {
            List<ConfigFileGroup> groups = new List<ConfigFileGroup>
            {
                null,
                new ConfigFileGroup { ModId = "a", Title = "A", Files = new List<ConfigFileEntry> { new ConfigFileEntry { FileName = "a.json" } } },
                new ConfigFileGroup { ModId = null, Title = ConfigFileMatcher.OtherGroupTitle, Files = null },
                new ConfigFileGroup
                {
                    ModId = null,
                    Title = ConfigFileMatcher.OtherGroupTitle,
                    Files = new List<ConfigFileEntry> { null, new ConfigFileEntry { FileName = "" }, new ConfigFileEntry { FileName = "x.json" } }
                }
            };

            Assert.Equal("1 config file matched no mod: x.json", ConfigFileMatcher.DescribeUnmatched(groups));
            Assert.Null(ConfigFileMatcher.DescribeUnmatched(groups.Take(3)));
        }
    }
}
