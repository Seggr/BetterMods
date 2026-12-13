using System.Collections.Generic;
using System.Linq;
using BetterMods.Config;
using Xunit;

namespace BetterMods.Tests
{
    public class ModSettingsTabRulesTests
    {
        // ---------------------------------------------------------------- helpers

        private const string Dir = "C:\\Game\\ModConfig\\";

        private static ConfigFileEntry Entry(string name, ConfigFileMatch match, ConfigDeclaration declaration = null, ConfigDeclaration configLib = null)
        {
            return new ConfigFileEntry { FileName = name, FullPath = Dir + name, Match = match, Declaration = declaration, ConfigLibDeclaration = configLib };
        }

        private static ConfigFileGroup Group(string modId, string title, params ConfigFileEntry[] files)
        {
            return new ConfigFileGroup { ModId = modId, Title = title, Files = files.ToList() };
        }

        private static ModConfigSource Mod(string modId, string name = null) => new ModConfigSource { ModId = modId, Name = name };

        private static List<string> Ids(IEnumerable<ModSettingsTab> tabs) => tabs.Select(t => t.ModId).ToList();

        // ---------------------------------------------------------------- Build

        [Fact]
        public void Build_GroupsBecomeTabs_OtherIgnored_SortedByTitleThenId()
        {
            List<ModSettingsTab> tabs = ModSettingsTabRules.Build(
                new[]
                {
                    Group("zeta", "Zeta", Entry("zeta.json", ConfigFileMatch.Name)),
                    Group("b", "alpha", Entry("b.json", ConfigFileMatch.Declared, new ConfigDeclaration { File = "b.json" })),
                    Group("a", "Alpha", Entry("a.json", ConfigFileMatch.Declared, new ConfigDeclaration { File = "a.json" })),
                    Group(null, ConfigFileMatcher.OtherGroupTitle, Entry("loose.json", ConfigFileMatch.None)),
                    null,
                    Group("empty", "Empty")
                },
                new[] { Mod("zeta", "Zeta"), Mod("a", "Alpha"), Mod("b", "alpha"), Mod("empty", "Empty") },
                null);

            Assert.Equal(new[] { "a", "b", "zeta" }, Ids(tabs));
            Assert.Equal("Alpha", tabs[0].Title);
            Assert.Equal(ModSettingsTabRules.TabKey("a"), tabs[0].Key);
        }

        [Fact]
        public void Build_NothingFound_NoTabs()
        {
            Assert.Empty(ModSettingsTabRules.Build(null, new[] { Mod("alpha", "Alpha") }, null));
            Assert.Empty(ModSettingsTabRules.Build(new ConfigFileGroup[0], new[] { Mod("alpha", "Alpha") }, new[] { Dir + "unrelated\\x.json" }));
            Assert.Empty(ModSettingsTabRules.Build(null, null, null));
        }

        [Fact]
        public void Build_GuessedOnlyWhenEveryFileIsMatchedByName()
        {
            List<ModSettingsTab> tabs = ModSettingsTabRules.Build(
                new[]
                {
                    Group("guess", "Guess", Entry("guess.json", ConfigFileMatch.Name), Entry("guess-extra.json", ConfigFileMatch.Name)),
                    Group("mixed", "Mixed", Entry("mixed.json", ConfigFileMatch.Name), Entry("settings.json", ConfigFileMatch.Declared, new ConfigDeclaration { File = "settings.json" })),
                    Group("sure", "Sure", Entry("lib.json", ConfigFileMatch.ConfigLib))
                },
                null,
                null);

            ModSettingsTab guess = tabs.Single(t => t.ModId == "guess");
            ModSettingsTab mixed = tabs.Single(t => t.ModId == "mixed");
            ModSettingsTab sure = tabs.Single(t => t.ModId == "sure");

            Assert.True(guess.Guessed);
            Assert.Equal(new[] { "guess.json", "guess-extra.json" }, guess.GuessedFiles);

            Assert.False(mixed.Guessed);
            Assert.Equal(new[] { "mixed.json" }, mixed.GuessedFiles);

            Assert.False(sure.Guessed);
            Assert.Empty(sure.GuessedFiles);
        }

        [Fact]
        public void Build_ConfigLibFileGetsItsDescriptionAsDeclaration()
        {
            ConfigDeclaration lib = new ConfigDeclaration { File = "lib.json" };
            List<ModSettingsTab> tabs = ModSettingsTabRules.Build(
                new[] { Group("mod", "Mod", Entry("lib.json", ConfigFileMatch.ConfigLib, configLib: lib)) },
                null,
                null);

            ConfigFileEntry file = Assert.Single(Assert.Single(tabs).Files);
            Assert.Same(lib, file.Declaration);
            Assert.Same(lib, file.ConfigLibDeclaration);
            Assert.Equal(ConfigFileMatch.ConfigLib, file.Match);
        }

        [Fact]
        public void Build_FolderFiles_MatchedByFolderName_AreGuessed()
        {
            List<ModSettingsTab> tabs = ModSettingsTabRules.Build(
                null,
                new[] { Mod("farming", "Better Farming"), Mod("other", null) },
                new[] { Dir + "farming\\crops.json", Dir + "Farming\\animals.json", Dir + "unknown\\x.json", Dir + "other\\o.json", "", null });

            Assert.Equal(new[] { "farming", "other" }, Ids(tabs));

            ModSettingsTab farming = tabs[0];
            Assert.Equal("Better Farming", farming.Title);
            Assert.True(farming.Guessed);
            Assert.Equal(new[] { "farming/crops.json", "Farming/animals.json" }, farming.Files.Select(f => f.FileName));
            Assert.Equal(Dir + "farming\\crops.json", farming.Files[0].FullPath);
            Assert.All(farming.Files, f => Assert.Equal(ConfigFileMatch.Name, f.Match));

            // A mod without a name is titled by its id.
            Assert.Equal("other", tabs[1].Title);
        }

        [Fact]
        public void Build_FolderFilesJoinTheModsGroupTab_DuplicatesDropped()
        {
            List<ModSettingsTab> tabs = ModSettingsTabRules.Build(
                new[] { Group("mymod", "My Mod", Entry("mymod.json", ConfigFileMatch.Declared, new ConfigDeclaration { File = "mymod.json" })) },
                new[] { Mod("MyMod", "Renamed") },
                new[] { Dir + "mymod\\extra.json", Dir + "MYMOD\\EXTRA.JSON" });

            ModSettingsTab tab = Assert.Single(tabs);
            Assert.Equal("mymod", tab.ModId);
            Assert.Equal("My Mod", tab.Title);
            Assert.Equal(new[] { "mymod.json", "mymod/extra.json" }, tab.Files.Select(f => f.FileName));
            Assert.False(tab.Guessed);
            Assert.Equal(new[] { "mymod/extra.json" }, tab.GuessedFiles);
        }

        [Fact]
        public void Build_BlankGroupTitle_FallsBackToModId()
        {
            ModSettingsTab tab = Assert.Single(ModSettingsTabRules.Build(new[] { Group("mod", "  ", Entry("mod.json", ConfigFileMatch.Name)) }, null, null));
            Assert.Equal("mod", tab.Title);
        }

        // ---------------------------------------------------------------- TabEntry

        [Fact]
        public void TabEntry_OwnDeclarationWins_AndPlainEntriesPassThrough()
        {
            ConfigDeclaration own = new ConfigDeclaration { File = "a.json" };
            ConfigDeclaration lib = new ConfigDeclaration { File = "a.json" };

            ConfigFileEntry declared = Entry("a.json", ConfigFileMatch.Declared, own, lib);
            Assert.Same(declared, ModSettingsTabRules.TabEntry(declared));

            ConfigFileEntry plain = Entry("b.json", ConfigFileMatch.Name);
            Assert.Same(plain, ModSettingsTabRules.TabEntry(plain));

            Assert.Null(ModSettingsTabRules.TabEntry(null));
        }

        [Fact]
        public void TabEntry_ConfigLibOnly_CopiesWithDeclaration()
        {
            ConfigDeclaration lib = new ConfigDeclaration { File = "a.json" };
            ConfigFileEntry original = Entry("a.json", ConfigFileMatch.ConfigLib, configLib: lib);

            ConfigFileEntry tabEntry = ModSettingsTabRules.TabEntry(original);

            Assert.NotSame(original, tabEntry);
            Assert.Null(original.Declaration);
            Assert.Same(lib, tabEntry.Declaration);
            Assert.Equal(original.FileName, tabEntry.FileName);
            Assert.Equal(original.FullPath, tabEntry.FullPath);
            Assert.Equal(original.Match, tabEntry.Match);
        }

        // ---------------------------------------------------------------- Label

        [Fact]
        public void Label_TitleTrimmed_GuessMarked_IdFallback()
        {
            Assert.Equal("My Mod", ModSettingsTabRules.Label(new ModSettingsTab { ModId = "m", Title = "  My Mod " }));
            Assert.Equal("My Mod" + ModSettingsTabRules.GuessedMark, ModSettingsTabRules.Label(new ModSettingsTab { ModId = "m", Title = "My Mod", Guessed = true }));
            Assert.Equal("m (?)", ModSettingsTabRules.Label(new ModSettingsTab { ModId = "m", Title = " ", Guessed = true }));
            Assert.Equal("", ModSettingsTabRules.Label(new ModSettingsTab()));
            Assert.Equal("", ModSettingsTabRules.Label(null));
        }

        // ---------------------------------------------------------------- GuessNote

        [Fact]
        public void GuessNote_NothingGuessed_Null()
        {
            Assert.Null(ModSettingsTabRules.GuessNote(null));
            Assert.Null(ModSettingsTabRules.GuessNote(new ModSettingsTab { ModId = "m" }));
            Assert.Null(ModSettingsTabRules.GuessNote(new ModSettingsTab { ModId = "m", GuessedFiles = null }));
            Assert.Null(ModSettingsTabRules.GuessNote(new ModSettingsTab { ModId = "m", GuessedFiles = new List<string>() }));
        }

        [Fact]
        public void GuessNote_SomeFilesGuessed_NamesThem()
        {
            ModSettingsTab tab = new ModSettingsTab { ModId = "m", GuessedFiles = new List<string> { "m.json", "m\\extra.json" } };

            Assert.Equal("(?) Guessed from the name: m.json, m\\extra.json.", ModSettingsTabRules.GuessNote(tab));
        }

        [Fact]
        public void GuessNote_WholeTabGuessed_SaysTheModDoesNotClaimThem()
        {
            ModSettingsTab tab = new ModSettingsTab { ModId = "m", Guessed = true, GuessedFiles = new List<string> { "m.json" } };

            Assert.Equal("(?) Guessed from the name: m.json. The mod does not say these are its settings.", ModSettingsTabRules.GuessNote(tab));
        }

        [Fact]
        public void GuessNote_IsTheTabPayloadsGuessNote()
        {
            ModSettingsTab tab = new ModSettingsTab { ModId = "m", Title = " ", Guessed = true, GuessedFiles = new List<string> { "m.json" } };

            Dictionary<string, object> info = SettingsTabsApiRules.TabInfo(tab);
            Assert.Equal(ModSettingsTabRules.GuessNote(tab), info["guessNote"]);
            Assert.Equal("m", info["title"]);
            Assert.Equal(true, info["guessed"]);
            Assert.Null(SettingsTabsApiRules.TabInfo(new ModSettingsTab { ModId = "x" })["guessNote"]);
        }

        // ---------------------------------------------------------------- tab keys

        [Theory]
        [InlineData("mymod")]
        [InlineData("My.Mod-2")]
        [InlineData("with:colon")]
        public void TabKey_RoundTrips(string modId)
        {
            string key = ModSettingsTabRules.TabKey(modId);
            Assert.StartsWith(ModSettingsTabRules.TabKeyPrefix, key);
            Assert.Equal(modId, ModSettingsTabRules.ModIdOfTabKey(key));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("graphics")]
        [InlineData("controls")]
        [InlineData("bettermods-mod:")]
        [InlineData("BETTERMODS-MOD:mymod")]
        [InlineData("xbettermods-mod:mymod")]
        public void ModIdOfTabKey_NotAModTab_IsNull(string key)
        {
            Assert.Null(ModSettingsTabRules.ModIdOfTabKey(key));
        }

        [Fact]
        public void TabKey_NullModId_IsThePrefix()
        {
            Assert.Equal(ModSettingsTabRules.TabKeyPrefix, ModSettingsTabRules.TabKey(null));
            Assert.Null(ModSettingsTabRules.ModIdOfTabKey(ModSettingsTabRules.TabKey(null)));
        }

        // ---------------------------------------------------------------- Signature

        [Fact]
        public void Signature_PathsAndDescribedFlags()
        {
            ModSettingsTab tab = new ModSettingsTab
            {
                ModId = "m",
                Files = new List<ConfigFileEntry>
                {
                    Entry("a.json", ConfigFileMatch.Declared, new ConfigDeclaration()),
                    Entry("b.json", ConfigFileMatch.Name),
                    null
                }
            };

            Assert.Equal(Dir + "a.json#d|" + Dir + "b.json#-|#-", ModSettingsTabRules.Signature(tab));
            Assert.Equal("", ModSettingsTabRules.Signature(null));
            Assert.Equal("", ModSettingsTabRules.Signature(new ModSettingsTab { Files = null }));
        }

        [Fact]
        public void Signature_ChangesWhenADescriptionAppears()
        {
            ModSettingsTab before = new ModSettingsTab { Files = new List<ConfigFileEntry> { Entry("a.json", ConfigFileMatch.ConfigLib) } };
            ModSettingsTab after = new ModSettingsTab { Files = new List<ConfigFileEntry> { Entry("a.json", ConfigFileMatch.ConfigLib, new ConfigDeclaration()) } };
            Assert.NotEqual(ModSettingsTabRules.Signature(before), ModSettingsTabRules.Signature(after));
        }

        // ---------------------------------------------------------------- FolderName

        [Theory]
        [InlineData("C:\\Game\\ModConfig\\mymod\\a.json", "mymod")]
        [InlineData("C:/Game/ModConfig/mymod/a.json", "mymod")]
        [InlineData("mymod\\a.json", "mymod")]
        [InlineData("a.json", null)]
        [InlineData("", null)]
        [InlineData(null, null)]
        public void FolderName(string path, string expected)
        {
            Assert.Equal(expected, ModSettingsTabRules.FolderName(path));
        }

        // ---------------------------------------------------------------- VanillaTabMethod

        [Theory]
        [InlineData("graphics", "OnGraphicsOptions")]
        [InlineData("mouse", "OnMouseOptions")]
        [InlineData("controls", "OnControlOptions")]
        [InlineData("accessibility", "OnAccessibilityOptions")]
        [InlineData("sounds", "OnSoundOptions")]
        [InlineData("interface", "OnInterfaceOptions")]
        [InlineData("developer", "OnDeveloperOptions")]
        [InlineData("bettermods-mod:mymod", "OnGraphicsOptions")]
        [InlineData("Mouse", "OnGraphicsOptions")]
        [InlineData("", "OnGraphicsOptions")]
        [InlineData(null, "OnGraphicsOptions")]
        public void VanillaTabMethod(string key, string expected)
        {
            Assert.Equal(expected, ModSettingsTabRules.VanillaTabMethod(key));
        }
    }
}
