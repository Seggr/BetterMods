using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace BetterMods.Hook.Tests
{
    /// <summary>The pure half of the locator: no file system, no log, no game.</summary>
    public class HookModLocatorTests
    {
        private static string Pick(params string[] versions)
        {
            List<HookModLocator.ModSource> sources = versions.Select(v => new HookModLocator.ModSource { Path = v, Version = v }).ToList();
            return HookModLocator.PickNewest(sources)?.Version;
        }

        [Theory]
        [InlineData("1.2.10", "1.2.9")]
        [InlineData("1.10.0", "1.9.9")]
        [InlineData("1.2.3", "1.2.3-rc.1")]
        [InlineData("1.2.3-rc.2", "1.2.3-rc.1")]
        [InlineData("1.2.3-rc.1", "1.2.3-pre.2")]
        [InlineData("1.2.3-pre.1", "1.2.2")]
        public void PickNewest_IgnoresOrder(string newer, string older)
        {
            Assert.Equal(newer, Pick(newer, older));
            Assert.Equal(newer, Pick(older, newer));
        }

        [Fact]
        public void PickNewest_OfThree()
        {
            Assert.Equal("1.2.10", Pick("1.2.9", "1.2.10", "1.2.2"));
        }

        [Theory]
        [InlineData("1.2.3", "1.2.3")]
        [InlineData("1.2", "1.2.0")]
        [InlineData("1.2.3", "")]
        public void PickNewest_NullForEqualOrMissingVersions(string a, string b)
        {
            Assert.Null(Pick(a, b));
            Assert.Null(Pick(b, a));
        }

        [Fact]
        public void PickNewest_FourPartHotfixIsOlderThanItsBase()
        {
            // The game's own rule (checked against the API dll in OneClickInstallTests): never ship x.y.z.w.
            Assert.Equal("1.2.2", Pick("1.2.2", "1.2.2.1"));
        }

        [Fact]
        public void TryParseModInfo_ReadsTheReleaseManifest()
        {
            Assert.True(HookModLocator.TryParseModInfo(Sandbox.ModInfo("1.2.3", "1.22.0"),
                out string modId, out string version, out string game));
            Assert.Equal("bettermods", modId);
            Assert.Equal("1.2.3", version);
            Assert.Equal("1.22.0", game);
        }

        // ---------------------------------------------------------------- the bare id (self-heal)

        private static HashSet<string> Set(params string[] entries) => new HashSet<string>(entries, System.StringComparer.Ordinal);

        private const string SettingsPath = @"C:\data\clientsettings.json";

        [Theory]
        // Bare id, and some installed copy has no entry of its own: removing it switches that copy on.
        [InlineData(new[] { "bettermods" }, new[] { "1.2.3" }, true, true)]
        [InlineData(new[] { "bettermods", "bettermods@1.2.2" }, new[] { "1.2.2", "1.2.3" }, true, true)]
        [InlineData(new[] { "bettermods", "bettermods@1.2.3" }, new[] { "1.2.2", "1.2.3" }, true, true)]
        [InlineData(new[] { "bettermods", "BetterMods@1.2.3" }, new[] { "1.2.3" }, true, true)]
        [InlineData(new[] { "bettermods" }, new[] { "" }, true, true)]
        // Bare id, every copy has its own entry: removing it changes nothing loaded.
        [InlineData(new[] { "bettermods", "bettermods@1.2.3" }, new[] { "1.2.3" }, true, false)]
        [InlineData(new[] { "bettermods@1.2.2", "bettermods", "bettermods@1.2.3" }, new[] { "1.2.2", "1.2.3" }, true, false)]
        [InlineData(new[] { "bettermods", "bettermods@" }, new[] { "" }, true, false)]
        // No exact bare id: nothing to remove.
        [InlineData(new[] { "bettermods@1.2.3" }, new[] { "1.2.3" }, false, false)]
        [InlineData(new[] { "BetterMods" }, new[] { "1.2.3" }, false, false)]
        [InlineData(new[] { " bettermods " }, new[] { "1.2.3" }, false, false)]
        [InlineData(new[] { "bettermodsx" }, new[] { "1.2.3" }, false, false)]
        [InlineData(new string[0], new[] { "1.2.3" }, false, false)]
        // Nothing installed (null versions are skipped): left alone.
        [InlineData(new[] { "bettermods" }, new string[0], false, false)]
        [InlineData(new[] { "bettermods" }, new string[] { null }, false, false)]
        [InlineData(new[] { "bettermods" }, new string[] { null, "1.2.3" }, true, true)]
        public void ShouldRemoveBareId_OnlyTheExactBareId_AndOnlyWithACopyInstalled(
            string[] disabled, string[] versions, bool expected, bool expectedSwitchesOn)
        {
            Assert.Equal(expected, HookModLocator.ShouldRemoveBareId(Set(disabled), "bettermods", versions, out bool switchesOn));
            Assert.Equal(expectedSwitchesOn, switchesOn);
        }

        [Fact]
        public void ShouldRemoveBareId_NullInputs_AreFalse()
        {
            Assert.False(HookModLocator.ShouldRemoveBareId(null, "bettermods", new[] { "1.2.3" }, out bool switchesOn));
            Assert.False(switchesOn);
            Assert.False(HookModLocator.ShouldRemoveBareId(Set("bettermods"), "bettermods", null, out switchesOn));
            Assert.False(switchesOn);
            Assert.False(HookModLocator.ShouldRemoveBareId(Set("bettermods", ""), null, new[] { "1.2.3" }, out switchesOn));
            Assert.False(switchesOn);
            Assert.False(HookModLocator.ShouldRemoveBareId(Set("", "@1.2.3"), "", new[] { "1.2.3" }, out switchesOn));
            Assert.False(switchesOn);
        }

        [Fact]
        public void ShouldRemoveBareId_ChangesNoInput()
        {
            HashSet<string> disabled = Set("bettermods", "bettermods@1.2.3");
            List<string> versions = new List<string> { "1.2.3", "1.2.2" };

            HookModLocator.ShouldRemoveBareId(disabled, "bettermods", versions, out _);

            Assert.Equal(Set("bettermods", "bettermods@1.2.3"), disabled);
            Assert.Equal(new[] { "1.2.3", "1.2.2" }, versions);
        }

        [Fact]
        public void DescribeSwitchOff_BareId_NamesTheEntryAndTheFile_AndGivesTheManualFix()
        {
            string text = HookModLocator.DescribeSwitchOff(Set("bettermods", "bettermods@1.2.3"), "bettermods", new[] { "1.2.3" }, SettingsPath, null);

            Assert.Contains("\"bettermods\"", text);
            Assert.Contains("no @version", text);
            Assert.Contains(SettingsPath, text);
            Assert.Contains("delete that one line", text);
            Assert.DoesNotContain("could not remove it", text);
        }

        [Fact]
        public void DescribeSwitchOff_BareId_WithAProblem_SaysWhyTheHookCouldNotRemoveIt()
        {
            string text = HookModLocator.DescribeSwitchOff(
                Set("bettermods"), "bettermods", new[] { "1.2.3" }, SettingsPath, "the game's settings are not loaded");

            Assert.Contains("could not remove it (the game's settings are not loaded)", text);
            Assert.Contains(SettingsPath, text);
            Assert.Contains("delete that one line", text);
        }

        [Fact]
        public void DescribeSwitchOff_VersionEntries_ListsThemQuotedOnce_AndPointsToTheModsScreen()
        {
            string text = HookModLocator.DescribeSwitchOff(
                Set("bettermods@1.2.2", "bettermods@1.2.3", "other@1.0.0"), "bettermods", new[] { "1.2.3", "1.2.2", "1.2.3" }, SettingsPath, null);

            Assert.Contains("\"bettermods@1.2.3\", \"bettermods@1.2.2\"", text);
            Assert.Contains("Mods screen", text);
            Assert.DoesNotContain("other@1.0.0", text);
            Assert.DoesNotContain("delete that one line", text);
            Assert.Equal(2, text.Split("\"bettermods@1.2.3\"").Length);
        }

        [Fact]
        public void DescribeSwitchOff_ListsOnlyTheEntriesPresent()
        {
            string text = HookModLocator.DescribeSwitchOff(Set("bettermods@1.2.2"), "bettermods", new[] { "1.2.3", "1.2.2" }, SettingsPath, null);

            Assert.Contains("\"bettermods@1.2.2\"", text);
            Assert.DoesNotContain("bettermods@1.2.3", text);
        }

        [Fact]
        public void DescribeSwitchOff_NoMatchingEntryOrNullInputs_StillSaysWhatToDo()
        {
            foreach (string text in new[]
                     {
                         HookModLocator.DescribeSwitchOff(Set(), "bettermods", new[] { "1.2.3" }, SettingsPath, null),
                         HookModLocator.DescribeSwitchOff(null, "bettermods", null, SettingsPath, null),
                         HookModLocator.DescribeSwitchOff(Set("bettermods"), null, null, null, null)
                     })
            {
                Assert.Contains("its disabledMods entries", text);
                Assert.Contains("Mods screen", text);
            }
        }

        [Fact]
        public void TryRemoveLiveDisabledEntry_WithoutTheGame_IsFalseWithAReason_AndDoesNotThrow()
        {
            // No VintagestoryLib in this process: the live removal itself needs the game.
            Assert.False(HookModLocator.TryRemoveLiveDisabledEntry("bettermods", out string note));
            Assert.Contains("not found", note);
        }
    }
}
