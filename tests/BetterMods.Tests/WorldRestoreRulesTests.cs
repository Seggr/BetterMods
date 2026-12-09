using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Profiles;
using Xunit;

namespace BetterMods.Tests
{
    public class WorldRestoreRulesTests
    {
        // ---------------------------------------------------------------- helpers

        private static RestoreMod Mod(string modId, string version, string name = null) =>
            new RestoreMod { ModId = modId, Version = version, Name = name };

        private static List<RestoreMod> Mods(int count) =>
            Enumerable.Range(1, count).Select(i => Mod("mod" + i.ToString("00"), "1.0." + i)).ToList();

        private static string[] Keys(IEnumerable<RestoreMod> mods) => mods.Select(m => m.Key).ToArray();

        private static void AssertAscii(string text)
        {
            Assert.All(text, c => Assert.True(c == '\n' || (c >= 0x20 && c < 0x7f), "non-ASCII " + (int)c));
        }

        // ---------------------------------------------------------------- TryParseEntry

        [Fact]
        public void TryParseEntry_TrimsBothHalves()
        {
            Assert.True(WorldRestoreRules.TryParseEntry(" teepee@1.0.10 ", out string modId, out string version));
            Assert.Equal("teepee", modId);
            Assert.Equal("1.0.10", version);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("teepee")]
        [InlineData("@1.0")]
        [InlineData("@1.0.0")]
        [InlineData("teepee@")]
        [InlineData("teepee@1.0")]
        [InlineData("teepee@1.2.3.4")]
        [InlineData("tee,pee@1.0.0")]
        [InlineData("tee pee@1.0.0")]
        public void TryParseEntry_Unparsable_IsFalse(string entry)
        {
            Assert.False(WorldRestoreRules.TryParseEntry(entry, out string modId, out string version));
            Assert.Null(modId);
            Assert.Null(version);
        }

        [Fact]
        public void TryParseEntry_PreReleaseTag_IsTrue()
        {
            Assert.True(WorldRestoreRules.TryParseEntry("x@1.0.0-rc.2", out string modId, out string version));
            Assert.Equal("x", modId);
            Assert.Equal("1.0.0-rc.2", version);
        }

        // ---------------------------------------------------------------- IsExcluded

        [Theory]
        [InlineData("game")]
        [InlineData("Survival")]
        [InlineData("creative")]
        [InlineData("bettermods")]
        [InlineData("BetterMods")]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void IsExcluded_BundledSelfAndBlank(string modId)
        {
            Assert.True(WorldRestoreRules.IsExcluded(modId));
        }

        [Fact]
        public void IsExcluded_ExtraList_CaseInsensitive()
        {
            Assert.True(WorldRestoreRules.IsExcluded("CoreMod", new[] { " coremod " }));
            Assert.True(WorldRestoreRules.IsExcluded(" coremod ", new[] { null, "COREMOD" }));
        }

        [Fact]
        public void IsExcluded_Ordinary_IsFalse()
        {
            Assert.False(WorldRestoreRules.IsExcluded("teepee"));
            Assert.False(WorldRestoreRules.IsExcluded("teepee", new[] { "coremod" }));
            Assert.False(WorldRestoreRules.IsExcluded("teepee", Array.Empty<string>()));
        }

        // ---------------------------------------------------------------- SameVersion / Supersedes

        [Theory]
        [InlineData("1.0.10", "1.0.10")]
        [InlineData("1.0.10 ", "1.0.10")]
        [InlineData("1.0", "1.0.0")]
        public void SameVersion_True(string installed, string recorded)
        {
            Assert.True(WorldRestoreRules.SameVersion(installed, recorded));
        }

        [Theory]
        [InlineData("1.0.9", "1.0.10")]
        [InlineData(null, "1.0.10")]
        [InlineData("1.0.10", null)]
        public void SameVersion_False(string installed, string recorded)
        {
            Assert.False(WorldRestoreRules.SameVersion(installed, recorded));
        }

        [Theory]
        [InlineData("1.0.11", "1.0.10", true)]
        [InlineData("1.1.0", "1.0.10", true)]
        [InlineData("1.0.9", "1.0.10", false)]
        [InlineData("1.0.10", "1.0.10", false)]
        [InlineData("1.0.10", "1.0.10-rc.1", true)]
        [InlineData("banana", "1.0.10", false)]
        [InlineData("1.0.10", "banana", false)]
        [InlineData(null, "1.0.10", false)]
        public void Supersedes_Cases(string installed, string recorded, bool expected)
        {
            Assert.Equal(expected, WorldRestoreRules.Supersedes(installed, recorded));
        }

        // ---------------------------------------------------------------- MissingMods

        [Fact]
        public void MissingMods_NotInstalled_IsReturned()
        {
            List<RestoreMod> missing = WorldRestoreRules.MissingMods(new[] { "teepee@1.0.10" }, new[] { "othermod@1.0.0" });

            RestoreMod mod = Assert.Single(missing);
            Assert.Equal("teepee", mod.ModId);
            Assert.Equal("1.0.10", mod.Version);
            Assert.Null(mod.Name);
            Assert.Equal("teepee@1.0.10", mod.Key);
        }

        [Fact]
        public void MissingMods_ExactlyInstalled_IsNotReturned()
        {
            Assert.Empty(WorldRestoreRules.MissingMods(new[] { "teepee@1.0.10" }, new[] { "teepee@1.0.10" }));
        }

        [Fact]
        public void MissingMods_HigherInstalled_Supersedes()
        {
            Assert.Empty(WorldRestoreRules.MissingMods(new[] { "teepee@1.0.10" }, new[] { "teepee@1.0.11" }));
        }

        [Fact]
        public void MissingMods_LowerInstalled_DoesNotSupersede()
        {
            Assert.Equal(new[] { "teepee@1.0.10" }, Keys(WorldRestoreRules.MissingMods(new[] { "teepee@1.0.10" }, new[] { "teepee@1.0.9" })));
        }

        [Fact]
        public void MissingMods_IdMatchesCaseInsensitively()
        {
            Assert.Empty(WorldRestoreRules.MissingMods(new[] { "teepee@1.0.10" }, new[] { "TEEPEE@1.0.11" }));
        }

        [Fact]
        public void MissingMods_BundledSelfAndExtraExcluded_AreSkipped()
        {
            List<RestoreMod> missing = WorldRestoreRules.MissingMods(
                new[] { "game@1.22.0", "survival@1.22.0", "creative@1.22.0", "bettermods@1.2.0", "coremod@1.0.0", "teepee@1.0.10" },
                Array.Empty<string>(),
                new[] { "CoreMod" });

            Assert.Equal(new[] { "teepee@1.0.10" }, Keys(missing));
        }

        [Fact]
        public void MissingMods_BareAndUnparsable_AreSkipped()
        {
            List<RestoreMod> missing = WorldRestoreRules.MissingMods(
                new[] { "teepee", "carryon@1.0", "bad id@1.0.0", null, "  ", "x@1.2.3.4", "ok@2.0.0" },
                null);

            Assert.Equal(new[] { "ok@2.0.0" }, Keys(missing));
        }

        [Fact]
        public void MissingMods_DuplicateId_OneEntry_TheFirst()
        {
            List<RestoreMod> missing = WorldRestoreRules.MissingMods(
                new[] { "teepee@1.0.10", "TEEPEE@1.0.9", "teepee@2.0.0" }, Array.Empty<string>());

            Assert.Equal(new[] { "teepee@1.0.10" }, Keys(missing));
        }

        [Fact]
        public void MissingMods_SortedById()
        {
            List<RestoreMod> missing = WorldRestoreRules.MissingMods(
                new[] { "zebra@1.0.0", "Apple@1.0.0", "mango@1.0.0" }, Array.Empty<string>());

            Assert.Equal(new[] { "Apple", "mango", "zebra" }, missing.Select(m => m.ModId).ToArray());
        }

        [Fact]
        public void MissingMods_NullWorldList_IsEmpty()
        {
            List<RestoreMod> missing = WorldRestoreRules.MissingMods(null, new[] { "teepee@1.0.10" });
            Assert.NotNull(missing);
            Assert.Empty(missing);
        }

        [Fact]
        public void MissingMods_MalformedInstalledKeys_AreIgnored()
        {
            List<RestoreMod> missing = WorldRestoreRules.MissingMods(
                new[] { "teepee@1.0.10" },
                new[] { null, "", "   ", "teepee", "@1.0.10", "@9.9.9" });

            Assert.Equal(new[] { "teepee@1.0.10" }, Keys(missing));
        }

        // ---------------------------------------------------------------- Keys / RemoveKeys

        [Fact]
        public void Keys_KeepsOrder_SkipsNulls()
        {
            Assert.Equal(
                new[] { "zebra@1.0.0", "apple@2.0.0" },
                WorldRestoreRules.Keys(new[] { Mod("zebra", "1.0.0"), null, Mod("apple", "2.0.0") }));
            Assert.Empty(WorldRestoreRules.Keys(null));
        }

        [Fact]
        public void RemoveKeys_TrimmedCaseInsensitive_ReturnsTheCount()
        {
            List<string> missing = new List<string> { "teepee@1.0.10", " Carryon@1.0.0 ", "othermod@2.0.0", null };

            int removed = WorldRestoreRules.RemoveKeys(missing, new[] { " TEEPEE@1.0.10 ", "carryon@1.0.0", "absent@1.0.0", null, " " });

            Assert.Equal(2, removed);
            Assert.Equal(new[] { "othermod@2.0.0", null }, missing);
        }

        [Fact]
        public void RemoveKeys_NullOrEmptyPlayWithout_NoChange()
        {
            List<string> missing = new List<string> { "teepee@1.0.10", "othermod@2.0.0" };

            Assert.Equal(0, WorldRestoreRules.RemoveKeys(missing, null));
            Assert.Equal(0, WorldRestoreRules.RemoveKeys(missing, Array.Empty<string>()));
            Assert.Equal(0, WorldRestoreRules.RemoveKeys(missing, new[] { "  ", null }));
            Assert.Equal(new[] { "teepee@1.0.10", "othermod@2.0.0" }, missing);
            Assert.Equal(0, WorldRestoreRules.RemoveKeys(null, new[] { "teepee@1.0.10" }));
        }

        // ---------------------------------------------------------------- Display

        [Fact]
        public void Display_Name_ShowsTheIdToo()
        {
            Assert.Equal("Teepee Tent (teepee) 1.0.10", WorldRestoreRules.Display(Mod("teepee", "1.0.10", "Teepee Tent")));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("teepee")]
        [InlineData(" teepee ")]
        public void Display_BlankOrSameAsId_ShowsTheIdOnly(string name)
        {
            Assert.Equal("teepee 1.0.10", WorldRestoreRules.Display(Mod("teepee", "1.0.10", name)));
        }

        [Fact]
        public void Display_NameDiffersFromIdOnlyInCase_ShowsTheNameWithoutTheId()
        {
            Assert.Equal("TeePee 1.0.10", WorldRestoreRules.Display(Mod("teepee", "1.0.10", "TeePee")));
        }

        [Fact]
        public void Display_Null_IsEmpty()
        {
            Assert.Equal("", WorldRestoreRules.Display(null));
        }

        // ---------------------------------------------------------------- texts: prompt

        [Fact]
        public void PromptTitle_SingularAndPlural()
        {
            Assert.Equal("1 mod this world uses is not installed", WorldRestoreRules.PromptTitle(1));
            Assert.Equal("3 mods this world uses are not installed", WorldRestoreRules.PromptTitle(3));
        }

        [Fact]
        public void PromptBody_Singular()
        {
            string body = WorldRestoreRules.PromptBody("Home", new[] { Mod("teepee", "1.0.10", "Teepee Tent") }, "Main", null);

            Assert.StartsWith("The world <strong>Home</strong> last loaded with this mod, which is not installed any more:\n", body);
            Assert.Contains("  - Teepee Tent (teepee) 1.0.10\n", body);
            Assert.Contains("fetches exactly this version from the mod DB, switches it on in the profile <strong>Main</strong>", body);
            Assert.EndsWith("<strong>Play anyway</strong> starts the world without it.", body);
        }

        [Fact]
        public void PromptBody_Plural()
        {
            string body = WorldRestoreRules.PromptBody("Home", Mods(2), "Main", null);

            Assert.Contains("last loaded with these mods, which are not installed any more:\n", body);
            Assert.Contains("fetches exactly these versions from the mod DB, switches them on", body);
            Assert.EndsWith("starts the world without them.", body);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void PromptBody_BlankWorldName_IsThisWorld(string world)
        {
            string body = WorldRestoreRules.PromptBody(world, Mods(1), "Main", null);
            Assert.StartsWith("This world last loaded with", body);
            Assert.DoesNotContain("The world", body);
        }

        [Fact]
        public void PromptBody_EscapesAngleBrackets_LeavesAmpersand()
        {
            string body = WorldRestoreRules.PromptBody("<b>Home</b> & co", new[] { Mod("teepee", "1.0.10", "Tee<pee>") }, "A&B <x>", null);

            Assert.Contains("<strong>&lt;b&gt;Home&lt;/b&gt; & co</strong>", body);
            Assert.Contains("Tee&lt;pee&gt; (teepee) 1.0.10", body);
            Assert.Contains("<strong>A&B &lt;x&gt;</strong>", body);
            Assert.DoesNotContain("&amp;", body);
            Assert.DoesNotContain("<b>", body);
        }

        [Fact]
        public void PromptBody_RestartSentence_OnlyWhenGiven()
        {
            const string sentence = " This session already loaded another version, so until then the world loads without it.";

            foreach (string none in new[] { null, "", "   " })
            {
                Assert.DoesNotContain("already loaded", WorldRestoreRules.PromptBody("Home", Mods(1), "Main", none));
            }

            string body = WorldRestoreRules.PromptBody("Home", Mods(1), "Main", "Restart to use teepee 1.0.10.");
            Assert.EndsWith("\n\nRestart to use teepee 1.0.10." + sentence, body);
        }

        [Fact]
        public void PromptBody_CappedAtListLimit()
        {
            Assert.Equal(12, WorldRestoreRules.ListLimit);

            List<RestoreMod> mods = Mods(WorldRestoreRules.ListLimit + 3);
            string body = WorldRestoreRules.PromptBody("Home", mods, "Main", null);

            for (int i = 0; i < WorldRestoreRules.ListLimit; i++) Assert.Contains("  - " + WorldRestoreRules.Display(mods[i]) + "\n", body);
            for (int i = WorldRestoreRules.ListLimit; i < mods.Count; i++) Assert.DoesNotContain(mods[i].ModId, body);
            Assert.Contains("  ... and 3 more\n", body);
        }

        [Fact]
        public void PromptBody_ExactlyListLimit_NoMoreLine()
        {
            string body = WorldRestoreRules.PromptBody("Home", Mods(WorldRestoreRules.ListLimit), "Main", null);
            Assert.DoesNotContain("more\n", body);
        }

        // ---------------------------------------------------------------- texts: failure

        private static readonly KeyValuePair<string, string>[] OneFailure =
        {
            new KeyValuePair<string, string>("teepee 1.0.10", "not on the mod DB")
        };

        private const string NotStarted =
            "The world has not been started. <strong>Play anyway</strong> starts it without what is missing; "
            + "the details are in the BetterMods log (click the red notice).";

        [Fact]
        public void FailureBody_AllSections()
        {
            string body = WorldRestoreRules.FailureBody(
                OneFailure, new[] { "carryon 1.0.0" }, "Main", new[] { "libmod: not found" });

            Assert.Equal(
                "Not restored:\n  - teepee 1.0.10: not on the mod DB\n"
                + "\nDependencies not fixed:\n  - libmod: not found\n"
                + "\nRestored and switched on in <strong>Main</strong>:\n  - carryon 1.0.0\n"
                + "\n" + NotStarted,
                body);
        }

        [Fact]
        public void FailureBody_EmptySectionsAreLeftOut()
        {
            string onlyFailed = WorldRestoreRules.FailureBody(OneFailure, Array.Empty<string>(), "Main", null);
            Assert.Contains("Not restored:", onlyFailed);
            Assert.DoesNotContain("Dependencies not fixed", onlyFailed);
            Assert.DoesNotContain("Restored and switched on", onlyFailed);
            Assert.EndsWith(NotStarted, onlyFailed);

            string onlyRestored = WorldRestoreRules.FailureBody(null, new[] { "carryon 1.0.0" }, "Main", Array.Empty<string>());
            Assert.StartsWith("Restored and switched on in <strong>Main</strong>:", onlyRestored);
            Assert.DoesNotContain("Not restored", onlyRestored);
            Assert.EndsWith(NotStarted, onlyRestored);

            Assert.Equal(NotStarted, WorldRestoreRules.FailureBody(null, null, null, null));
        }

        [Fact]
        public void FailureBody_BlankReason_IsUnexpectedError()
        {
            string body = WorldRestoreRules.FailureBody(
                new[] { new KeyValuePair<string, string>("teepee 1.0.10", "  ") }, null, "Main", null);
            Assert.Contains("  - teepee 1.0.10: unexpected error\n", body);
        }

        [Theory]
        [InlineData(1, 1, "Restoring mods: 1 of 1 could not be restored")]
        [InlineData(2, 3, "Restoring mods: 2 of 3 could not be restored")]
        [InlineData(5, 3, "Restoring mods: 3 of 3 could not be restored")]
        [InlineData(-1, 3, "Restoring mods: 0 of 3 could not be restored")]
        [InlineData(2, 0, "Restoring mods for this world failed")]
        [InlineData(0, -1, "Restoring mods for this world failed")]
        public void FailureToastText_Cases(int notRestored, int total, string expected)
        {
            Assert.Equal(expected, WorldRestoreRules.FailureToastText(notRestored, total));
        }

        [Fact]
        public void SuccessToastText_SingularAndPlural()
        {
            Assert.Equal("Restored 1 mod for this world", WorldRestoreRules.SuccessToastText(1));
            Assert.Equal("Restored 2 mods for this world", WorldRestoreRules.SuccessToastText(2));
        }

        [Fact]
        public void RestartBody_ListsRestored_AndTheNotice()
        {
            string body = WorldRestoreRules.RestartBody(new[] { "teepee 1.0.10", "carryon 1.0.0" }, "Restart to use teepee 1.0.10.");

            Assert.Equal(
                "Restored and switched on:\n  - teepee 1.0.10\n  - carryon 1.0.0\n"
                + "\nRestart to use teepee 1.0.10. This session already loaded another version, so the world would load without it now.\n"
                + "<strong>Play anyway</strong> starts it regardless.",
                body);
        }

        // ---------------------------------------------------------------- texts: progress

        [Fact]
        public void DownloadingText_FirstOfThree()
        {
            List<RestoreMod> mods = new List<RestoreMod> { Mod("teepee", "1.0.10"), Mod("carryon", "1.0.0"), Mod("other", "2.0.0") };

            Assert.Equal(
                "Downloading 1 of 3 from the mod DB: teepee 1.0.10, carryon 1.0.0, other 2.0.0",
                WorldRestoreRules.DownloadingText(0, 3, mods));
        }

        [Fact]
        public void DownloadingText_CappedAtTheTotal()
        {
            Assert.StartsWith("Downloading 3 of 3 ", WorldRestoreRules.DownloadingText(3, 3, Mods(3)));
            Assert.StartsWith("Downloading 3 of 3 ", WorldRestoreRules.DownloadingText(10, 3, Mods(3)));
            Assert.StartsWith("Downloading 1 of 3 ", WorldRestoreRules.DownloadingText(-5, 3, Mods(3)));
        }

        [Fact]
        public void DownloadingText_PastFourMods_Ellipsis()
        {
            string four = WorldRestoreRules.DownloadingText(0, 4, Mods(4));
            string five = WorldRestoreRules.DownloadingText(0, 5, Mods(5));

            Assert.EndsWith("mod04 1.0.4", four);
            Assert.EndsWith("mod04 1.0.4, ...", five);
            Assert.DoesNotContain("mod05", five);
        }

        [Fact]
        public void DownloadingText_ZeroTotal_IsLookingUp()
        {
            Assert.Equal("Looking up on the mod DB: teepee 1.0.10", WorldRestoreRules.DownloadingText(0, 0, new[] { Mod("teepee", "1.0.10") }));
        }

        // ---------------------------------------------------------------- Vtml / ASCII

        [Fact]
        public void Vtml_IsAscii_AndEscapesAngleBrackets()
        {
            string text = WorldRestoreRules.Vtml("Café ☃ <x> & y\nz", 80);

            Assert.Equal("Caf? ? &lt;x&gt; & y z", text);
            AssertAscii(text);
        }

        [Fact]
        public void Vtml_NullOrBlank_IsEmpty()
        {
            Assert.Equal("", WorldRestoreRules.Vtml(null, 80));
            Assert.Equal("", WorldRestoreRules.Vtml("   ", 80));
        }

        [Fact]
        public void Texts_NonAsciiInput_AreAscii()
        {
            RestoreMod mod = Mod("teepee", "1.0.10", "Téépee ☃");

            AssertAscii(WorldRestoreRules.PromptBody("Wörld", new[] { mod }, "Pröfile", "Restärt"));
            AssertAscii(WorldRestoreRules.FailureBody(
                new[] { new KeyValuePair<string, string>("Téépee", "☃ gone") }, new[] { "é" }, "é", new[] { "é" }));
            AssertAscii(WorldRestoreRules.RestartBody(new[] { "é" }, "☃"));
        }
    }
}
