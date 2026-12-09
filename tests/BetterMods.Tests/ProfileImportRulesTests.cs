using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Profiles;
using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    public class ProfileImportRulesTests
    {
        // ---------------------------------------------------------------- helpers

        /// <summary>An installed mod; <paramref name="versions"/> newest first.</summary>
        private static InstalledModVersions Installed(string modId, params string[] versions)
        {
            return new InstalledModVersions { ModId = modId, Keys = versions.Select(v => modId + "@" + v).ToList() };
        }

        private static InstalledModVersions Core(string modId, params string[] versions)
        {
            InstalledModVersions mod = Installed(modId, versions);
            mod.Core = true;
            return mod;
        }

        private static SharedProfile Shared(params string[] specs)
        {
            SharedProfile profile = new SharedProfile { Name = "Shared" };
            foreach (string spec in specs)
            {
                int at = spec.IndexOf('@');
                profile.Mods.Add(new SharedProfileMod { ModId = spec.Substring(0, at), Version = spec.Substring(at + 1), Name = "" });
            }

            return profile;
        }

        private static List<InstalledModVersions> L(params InstalledModVersions[] mods) => mods.ToList();

        /// <summary>Same entries, any order, no extras.</summary>
        private static void AssertEntries(IEnumerable<string> actual, params string[] expected)
        {
            Assert.Equal(expected.OrderBy(e => e, StringComparer.Ordinal), actual.OrderBy(e => e, StringComparer.Ordinal));
        }

        private static string Specs(IEnumerable<ImportMod> mods) => string.Join(",", mods.Select(m => m.ModId + "@" + m.Version));

        private static ModRelease Rel(string version, params string[] tags)
        {
            ModRelease release = new ModRelease { Version = version };
            release.Tags.AddRange(tags);
            return release;
        }

        private static List<ModRelease> Releases(params ModRelease[] releases) => releases.ToList();

        // ---------------------------------------------------------------- Plan: null and empty

        [Fact]
        public void Plan_NullInputs_AreAnEmptyPlan()
        {
            ImportPlan plan = ProfileImportRules.Plan(null, null);
            Assert.Empty(plan.Disabled);
            Assert.Empty(plan.Installed);
            Assert.Empty(plan.Downloads);
            Assert.Empty(plan.Unavailable);
            Assert.Empty(plan.TurnedOff);
        }

        [Fact]
        public void Plan_NullEntriesAndBlankIds_AreIgnored()
        {
            SharedProfile profile = Shared("carryon@1.8.0");
            profile.Mods.Add(null);
            profile.Mods.Add(new SharedProfileMod { ModId = "", Version = "1.0.0" });
            profile.Mods.Add(new SharedProfileMod { ModId = "x", Version = null });

            InstalledModVersions blank = new InstalledModVersions { ModId = null, Keys = new List<string> { "y@1.0.0" } };
            ImportPlan plan = ProfileImportRules.Plan(new[] { null, blank, Installed("carryon", "1.8.0") }, profile);

            Assert.Empty(plan.Disabled);
            Assert.Equal("carryon@1.8.0", Specs(plan.Installed));
            Assert.Empty(plan.Downloads);
            Assert.Empty(plan.Unavailable);
            Assert.Empty(plan.TurnedOff);
        }

        [Fact]
        public void Plan_EmptyProfile_TurnsEveryNonCoreModOff()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Core("game", "1.22.7"), Installed("carryon", "1.8.0"), Installed("abc", "2.0.0", "1.0.0")), new SharedProfile());

            AssertEntries(plan.Disabled, "carryon@1.8.0", "abc@2.0.0", "abc@1.0.0");
            Assert.Equal(new[] { "abc", "carryon" }, plan.TurnedOff);
            Assert.Empty(plan.Installed);
        }

        // ---------------------------------------------------------------- Plan: core mods

        [Fact]
        public void Plan_CoreMod_NotListed_StaysOnAtTheNewest()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Core("game", "1.22.7"), Core("somecore", "2.0.0", "1.0.0")), Shared());

            AssertEntries(plan.Disabled, "somecore@1.0.0");
            Assert.Empty(plan.TurnedOff);
            Assert.Empty(plan.Installed);
        }

        [Fact]
        public void Plan_CoreMod_ListedAtAnInstalledVersion_IsThatVersion()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Core("somecore", "2.0.0", "1.0.0")), Shared("somecore@1.0.0"));

            AssertEntries(plan.Disabled, "somecore@2.0.0");
            Assert.Equal("somecore@1.0.0", Specs(plan.Installed));
            Assert.Empty(plan.Downloads);
        }

        [Fact]
        public void Plan_CoreMod_ListedAtAMissingVersion_StaysOnAndIsNeverDownloaded()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Core("somecore", "2.0.0", "1.0.0")), Shared("somecore@3.0.0"));

            AssertEntries(plan.Disabled, "somecore@1.0.0");
            Assert.Empty(plan.Installed);
            Assert.Empty(plan.Downloads);
            Assert.Empty(plan.Unavailable);
            Assert.Empty(plan.TurnedOff);
        }

        [Theory]
        [InlineData("game")]
        [InlineData("survival")]
        [InlineData("Creative")]
        public void Plan_BundledId_IsCoreEvenWithoutTheFlag(string modId)
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Installed(modId, "1.22.7")), Shared());

            Assert.Empty(plan.Disabled);
            Assert.Empty(plan.TurnedOff);
        }

        [Fact]
        public void Plan_BundledId_ListedButNotInstalled_IsNeverDownloaded()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(), Shared("game@1.22.7", "survival@1.22.7"));

            Assert.Empty(plan.Downloads);
            Assert.Empty(plan.Unavailable);
        }

        // ---------------------------------------------------------------- Plan: BetterMods

        [Theory]
        [InlineData("bettermods")]
        [InlineData("BetterMods")]
        public void Plan_BetterMods_IsNeverTouched(string modId)
        {
            ImportPlan unlisted = ProfileImportRules.Plan(L(Installed(modId, "1.2.0", "1.1.0")), Shared());
            ImportPlan listedOther = ProfileImportRules.Plan(L(Installed(modId, "1.2.0", "1.1.0")), Shared("bettermods@1.1.0"));
            ImportPlan listedMissing = ProfileImportRules.Plan(L(), Shared("bettermods@9.9.9"));

            foreach (ImportPlan plan in new[] { unlisted, listedOther, listedMissing })
            {
                Assert.Empty(plan.Disabled);
                Assert.Empty(plan.Installed);
                Assert.Empty(plan.Downloads);
                Assert.Empty(plan.Unavailable);
                Assert.Empty(plan.TurnedOff);
            }
        }

        [Fact]
        public void Plan_DisabledSet_NeverMentionsBetterMods()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Installed("bettermods", "1.2.0"), Installed("carryon", "1.8.0")), Shared());
            Assert.DoesNotContain(plan.Disabled, e => e.StartsWith("bettermods", StringComparison.OrdinalIgnoreCase));
        }

        // ---------------------------------------------------------------- Plan: listed and installed

        [Fact]
        public void Plan_ListedAtTheOnlyInstalledVersion_IsOn_NothingDisabled()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Installed("carryon", "1.8.0")), Shared("carryon@1.8.0"));

            Assert.Empty(plan.Disabled);
            Assert.Equal("carryon@1.8.0", Specs(plan.Installed));
            Assert.Equal(new[] { "carryon@1.8.0" }, plan.Installed[0].ExistingKeys);
            Assert.Empty(plan.Downloads);
            Assert.Empty(plan.TurnedOff);
        }

        [Fact]
        public void Plan_ListedAtAnOlderInstalledVersion_SelectsIt_SiblingsOff_NoBareId()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Installed("carryon", "1.9.0", "1.8.0", "1.7.0")), Shared("carryon@1.8.0"));

            AssertEntries(plan.Disabled, "carryon@1.9.0", "carryon@1.7.0");
            Assert.Equal("carryon@1.8.0", Specs(plan.Installed));
            Assert.Equal(new[] { "carryon@1.9.0", "carryon@1.8.0", "carryon@1.7.0" }, plan.Installed[0].ExistingKeys);
        }

        [Fact]
        public void Plan_ListedVersion_MatchesCaseInsensitively()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Installed("carryon", "1.8.0-RC.1", "1.7.0")), Shared("carryon@1.8.0-rc.1"));

            AssertEntries(plan.Disabled, "carryon@1.7.0");
            Assert.Single(plan.Installed);
            Assert.Empty(plan.Downloads);
        }

        [Fact]
        public void Plan_ListedMod_CarriesTheFileName()
        {
            SharedProfile profile = Shared("carryon@1.8.0", "other@1.0.0");
            profile.Mods[0].Name = "Carry On";
            profile.Mods[1].Name = null;

            ImportPlan plan = ProfileImportRules.Plan(L(Installed("carryon", "1.8.0")), profile);

            Assert.Equal("Carry On", plan.Installed[0].Name);
            Assert.Equal("Carry On", plan.Installed[0].Label);
            Assert.Equal("", plan.Downloads[0].Name);
            Assert.Equal("other", plan.Downloads[0].Label);
        }

        // ---------------------------------------------------------------- Plan: listed at a missing version

        [Fact]
        public void Plan_ListedAtAMissingDbVersion_AllCopiesOff_GoesToDownloads()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Installed("carryon", "1.9.0", "1.7.0")), Shared("carryon@1.8.0"));

            AssertEntries(plan.Disabled, "carryon@1.9.0", "carryon@1.7.0");
            Assert.Equal("carryon@1.8.0", Specs(plan.Downloads));
            Assert.Equal(new[] { "carryon@1.9.0", "carryon@1.7.0" }, plan.Downloads[0].ExistingKeys);
            Assert.Empty(plan.Installed);
            Assert.Empty(plan.Unavailable);
            Assert.Empty(plan.TurnedOff);
        }

        [Theory]
        [InlineData("1.8")]
        [InlineData("1.8.0.1")]
        [InlineData("1.8.0+local")]
        [InlineData("v1.8.0")]
        public void Plan_ListedAtAMissingNonDbVersion_AllCopiesOff_GoesToUnavailable(string version)
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Installed("carryon", "1.9.0")), Shared("carryon@" + version));

            AssertEntries(plan.Disabled, "carryon@1.9.0");
            Assert.Equal("carryon@" + version, Specs(plan.Unavailable));
            Assert.Equal(new[] { "carryon@1.9.0" }, plan.Unavailable[0].ExistingKeys);
            Assert.Empty(plan.Downloads);
            Assert.Empty(plan.TurnedOff);
        }

        [Fact]
        public void Plan_ListedButNotInstalled_DbVersion_IsADownloadWithNoExistingKeys()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(), Shared("carryon@1.8.0", "prim@3.7.6-rc.2"));

            Assert.Equal("carryon@1.8.0,prim@3.7.6-rc.2", Specs(plan.Downloads));
            Assert.All(plan.Downloads, m => Assert.Empty(m.ExistingKeys));
            Assert.Empty(plan.Disabled);
        }

        [Fact]
        public void Plan_ListedButNotInstalled_NonDbVersion_IsUnavailable()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(), Shared("carryon@1.8"));

            Assert.Equal("carryon@1.8", Specs(plan.Unavailable));
            Assert.Empty(plan.Unavailable[0].ExistingKeys);
            Assert.Empty(plan.Downloads);
        }

        [Fact]
        public void Plan_ListedButNotInstalled_KeepsTheFileSpelling()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(), Shared("CarryOn@1.8.0"));
            Assert.Equal("CarryOn", plan.Downloads.Single().ModId);
        }

        [Fact]
        public void Plan_ListedButInstalledWithNoKeys_StillGoesToDownloads()
        {
            InstalledModVersions keyless = new InstalledModVersions { ModId = "carryon", Keys = new List<string>() };
            ImportPlan plan = ProfileImportRules.Plan(L(keyless), Shared("carryon@1.8.0"));

            Assert.Equal("carryon@1.8.0", Specs(plan.Downloads));
            Assert.Empty(plan.Downloads[0].ExistingKeys);
            Assert.Empty(plan.Installed);
            Assert.Empty(plan.Unavailable);
            Assert.Empty(plan.Disabled);
            Assert.Empty(plan.TurnedOff);
        }

        [Fact]
        public void Plan_ListedButInstalledWithNullKeys_StillGoesToDownloads()
        {
            InstalledModVersions keyless = new InstalledModVersions { ModId = "carryon", Keys = null };
            ImportPlan plan = ProfileImportRules.Plan(L(keyless), Shared("carryon@1.8.0"));

            Assert.Equal("carryon@1.8.0", Specs(plan.Downloads));
            Assert.Empty(plan.Disabled);
        }

        [Fact]
        public void Plan_ListedButInstalledWithOnlyBlankKeys_StillGoesToDownloads()
        {
            InstalledModVersions keyless = new InstalledModVersions { ModId = "carryon", Keys = new List<string> { "", null, "   " } };
            ImportPlan plan = ProfileImportRules.Plan(L(keyless), Shared("carryon@1.8.0"));

            Assert.Equal("carryon@1.8.0", Specs(plan.Downloads));
            Assert.Empty(plan.Downloads[0].ExistingKeys);
            Assert.Empty(plan.Disabled);
        }

        [Fact]
        public void Plan_ListedButInstalledWithNoKeys_NonDbVersion_IsUnavailable()
        {
            InstalledModVersions keyless = new InstalledModVersions { ModId = "carryon", Keys = new List<string>() };
            ImportPlan plan = ProfileImportRules.Plan(L(keyless), Shared("carryon@1.8"));

            Assert.Equal("carryon@1.8", Specs(plan.Unavailable));
            Assert.Empty(plan.Downloads);
            Assert.Empty(plan.Disabled);
        }

        [Fact]
        public void Plan_InstalledWithNoKeys_NotListed_IsNotTurnedOff()
        {
            InstalledModVersions keyless = new InstalledModVersions { ModId = "carryon", Keys = new List<string>() };
            ImportPlan plan = ProfileImportRules.Plan(L(keyless), Shared("other@1.0.0"));

            Assert.Empty(plan.Disabled);
            Assert.Empty(plan.TurnedOff);
            Assert.Equal("other@1.0.0", Specs(plan.Downloads));
        }

        [Fact]
        public void Plan_KeylessEntry_DoesNotHideALaterRealEntryForTheSameId()
        {
            InstalledModVersions keyless = new InstalledModVersions { ModId = "CarryOn", Keys = new List<string>() };
            ImportPlan plan = ProfileImportRules.Plan(L(keyless, Installed("carryon", "1.9.0", "1.8.0")), Shared("carryon@1.8.0"));

            Assert.Equal("carryon@1.8.0", Specs(plan.Installed));
            AssertEntries(plan.Disabled, "carryon@1.9.0");
            Assert.Empty(plan.Downloads);
        }

        [Fact]
        public void Plan_KeylessCoreMod_IsIgnored()
        {
            InstalledModVersions keyless = new InstalledModVersions { ModId = "game", Keys = new List<string>(), Core = true };
            ImportPlan plan = ProfileImportRules.Plan(L(keyless), Shared("game@1.22.7"));

            Assert.Empty(plan.Disabled);
            Assert.Empty(plan.Installed);
            Assert.Empty(plan.Downloads);
            Assert.Empty(plan.Unavailable);
        }

        // ---------------------------------------------------------------- Plan: not listed

        [Fact]
        public void Plan_UnlistedMod_EveryVersionOff_NoBareId()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Installed("carryon", "1.9.0", "1.8.0")), Shared("other@1.0.0"));

            AssertEntries(plan.Disabled, "carryon@1.9.0", "carryon@1.8.0");
            Assert.Equal(new[] { "carryon" }, plan.TurnedOff);
        }

        [Fact]
        public void Plan_TurnedOff_IsSortedCaseInsensitively()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Installed("zeta", "1.0.0"), Installed("Beta", "1.0.0"), Installed("alpha", "1.0.0")), Shared());
            Assert.Equal(new[] { "alpha", "Beta", "zeta" }, plan.TurnedOff);
        }

        // ---------------------------------------------------------------- Plan: case and duplicates

        [Fact]
        public void Plan_MixedCaseIds_MatchTheInstalledMod_AndKeepItsSpelling()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Installed("CarryOn", "1.9.0", "1.8.0")), Shared("carryon@1.8.0"));

            AssertEntries(plan.Disabled, "CarryOn@1.9.0");
            Assert.Equal("CarryOn", plan.Installed.Single().ModId);
            Assert.Empty(plan.Downloads);
            Assert.Empty(plan.TurnedOff);
        }

        [Fact]
        public void Plan_MixedCaseIds_MissingVersion_IsOneDownload_NotTwo()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Installed("CarryOn", "1.9.0")), Shared("CARRYON@1.8.0"));

            Assert.Single(plan.Downloads);
            Assert.Equal("CarryOn", plan.Downloads[0].ModId);
            AssertEntries(plan.Disabled, "CarryOn@1.9.0");
        }

        [Fact]
        public void Plan_DuplicateKeys_AreCollapsedAndTrimmed()
        {
            InstalledModVersions mod = new InstalledModVersions
            {
                ModId = "carryon",
                Keys = new List<string> { "carryon@1.9.0", "CARRYON@1.9.0", " carryon@1.9.0 ", "", null, "  ", "carryon@1.8.0" }
            };

            ImportPlan off = ProfileImportRules.Plan(L(mod), Shared());
            AssertEntries(off.Disabled, "carryon@1.9.0", "carryon@1.8.0");

            ImportPlan on = ProfileImportRules.Plan(L(mod), Shared("carryon@1.8.0"));
            AssertEntries(on.Disabled, "carryon@1.9.0");
            Assert.Equal(new[] { "carryon@1.9.0", "carryon@1.8.0" }, on.Installed[0].ExistingKeys);
        }

        [Fact]
        public void Plan_NullKeysList_IsSkipped()
        {
            InstalledModVersions mod = new InstalledModVersions { ModId = "carryon", Keys = null };
            ImportPlan plan = ProfileImportRules.Plan(L(mod), Shared());
            Assert.Empty(plan.Disabled);
            Assert.Empty(plan.TurnedOff);
        }

        [Fact]
        public void Plan_DuplicateInstalledIds_FirstEntryWins()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Installed("carryon", "1.9.0"), Installed("CarryOn", "1.8.0")), Shared());

            AssertEntries(plan.Disabled, "carryon@1.9.0");
            Assert.Equal(new[] { "carryon" }, plan.TurnedOff);
        }

        [Fact]
        public void Plan_DuplicateListedIds_FirstWins()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(Installed("carryon", "1.9.0", "1.8.0")), Shared("carryon@1.8.0", "CarryOn@1.9.0"));

            AssertEntries(plan.Disabled, "carryon@1.9.0");
            Assert.Equal("carryon@1.8.0", Specs(plan.Installed));
            Assert.Empty(plan.Downloads);
        }

        [Fact]
        public void Plan_DuplicateListedIds_NotInstalled_OneDownload()
        {
            ImportPlan plan = ProfileImportRules.Plan(L(), Shared("carryon@1.8.0", "CARRYON@1.9.0"));
            Assert.Equal("carryon@1.8.0", Specs(plan.Downloads));
        }

        // ---------------------------------------------------------------- Plan: everything at once

        [Fact]
        public void Plan_MixedProfile_SortsEveryModIntoItsBucket()
        {
            List<InstalledModVersions> installed = L(
                Core("game", "1.22.7"),
                Installed("bettermods", "1.2.0"),
                Installed("keep", "2.0.0", "1.0.0"),
                Installed("swap", "2.0.0"),
                Installed("local", "1.0"),
                Installed("drop", "1.0.0"));

            SharedProfile profile = Shared("keep@1.0.0", "swap@1.5.0", "local@0.9", "fresh@3.0.0", "homebrew@1.0", "game@1.22.7", "bettermods@1.0.0");

            ImportPlan plan = ProfileImportRules.Plan(installed, profile);

            AssertEntries(plan.Disabled, "keep@2.0.0", "swap@2.0.0", "local@1.0", "drop@1.0.0");
            Assert.Equal("game@1.22.7,keep@1.0.0", Specs(plan.Installed));
            AssertEntries(plan.Downloads.Select(m => m.ModId + "@" + m.Version), "swap@1.5.0", "fresh@3.0.0");
            AssertEntries(plan.Unavailable.Select(m => m.ModId + "@" + m.Version), "local@0.9", "homebrew@1.0");
            Assert.Equal(new[] { "drop" }, plan.TurnedOff);
        }

        [Fact]
        public void Plan_NeverEmitsABareId_ForAnyBucket()
        {
            List<InstalledModVersions> installed = L(
                Core("game", "1.22.7"),
                Installed("bettermods", "1.2.0"),
                Installed("keep", "2.0.0", "1.0.0"),
                Installed("swap", "2.0.0"),
                Installed("local", "1.0"),
                Installed("drop", "1.0.0", "0.9.0"),
                Installed("CaseMod", "1.0.0"),
                new InstalledModVersions { ModId = "odd", Keys = new List<string> { " odd@1.0.0 ", "ODD@1.0.0", "", null } });

            SharedProfile[] profiles =
            {
                new SharedProfile(),
                Shared(),
                Shared("keep@1.0.0"),
                Shared("keep@3.0.0", "swap@1.5.0", "local@0.9", "casemod@2.0.0", "odd@2.0"),
                Shared("keep@2.0.0", "swap@2.0.0", "local@1.0", "drop@1.0.0", "CASEMOD@1.0.0", "odd@1.0.0"),
                Shared("fresh@3.0.0", "homebrew@1.0", "game@1.22.7", "bettermods@1.0.0")
            };

            foreach (SharedProfile profile in profiles)
            {
                ImportPlan plan = ProfileImportRules.Plan(installed, profile);
                Assert.DoesNotContain(plan.Disabled, BareIdRules.IsBareId);
                Assert.All(plan.Disabled, e => Assert.Contains('@', e));
            }
        }

        [Fact]
        public void Plan_FromAParsedFile_MatchesTheSameAsAHandBuiltProfile()
        {
            string json = ProfileShareFormat.Serialize(Shared("carryon@1.8.0", "other@2.0.0"));
            SharedProfile parsed = ProfileShareFormat.Parse(json, out _);

            ImportPlan plan = ProfileImportRules.Plan(L(Installed("carryon", "1.9.0", "1.8.0")), parsed);

            AssertEntries(plan.Disabled, "carryon@1.9.0");
            Assert.Equal("carryon@1.8.0", Specs(plan.Installed));
            Assert.Equal("other@2.0.0", Specs(plan.Downloads));
        }

        // ---------------------------------------------------------------- PickLatest

        [Fact]
        public void PickLatest_NullOrEmpty_IsNull()
        {
            Assert.Null(ProfileImportRules.PickLatest("carryon", null, "1.22.7", null));
            Assert.Null(ProfileImportRules.PickLatest("carryon", Releases(), "1.22.7", null));
        }

        [Fact]
        public void PickLatest_OnlyNonDbVersions_IsNull()
        {
            Assert.Null(ProfileImportRules.PickLatest("carryon", Releases(Rel("1.8"), Rel("v2.0.0"), Rel("1.0.0.1"), Rel("")), "1.22.7", null));
        }

        [Fact]
        public void PickLatest_NonDbVersions_AreSkipped()
        {
            LatestPick pick = ProfileImportRules.PickLatest("carryon", Releases(Rel("2.0", "1.22.7"), Rel("1.8.0", "1.21.0")), "1.22.7", null);
            Assert.Equal("1.8.0", pick.Release.Version);
            Assert.False(pick.TaggedForRunning);
        }

        [Fact]
        public void PickLatest_InvalidModId_IsNull()
        {
            Assert.Null(ProfileImportRules.PickLatest("carry on", Releases(Rel("1.8.0", "1.22.7")), "1.22.7", null));
        }

        [Fact]
        public void PickLatest_BlockedVersions_AreSkipped_AndTheCallbackGetsIdAndVersion()
        {
            List<string> asked = new List<string>();
            LatestPick pick = ProfileImportRules.PickLatest(
                "carryon",
                Releases(Rel("1.9.0", "1.22.7"), Rel("1.8.0", "1.22.7")),
                "1.22.7",
                (id, v) => { asked.Add(id + "@" + v); return v == "1.9.0"; });

            Assert.Equal("1.8.0", pick.Release.Version);
            Assert.True(pick.TaggedForRunning);
            Assert.Contains("carryon@1.9.0", asked);
        }

        [Fact]
        public void PickLatest_EverythingBlocked_IsNull()
        {
            Assert.Null(ProfileImportRules.PickLatest("carryon", Releases(Rel("1.9.0"), Rel("1.8.0")), "1.22.7", (id, v) => true));
        }

        [Fact]
        public void PickLatest_ThrowingBlockCallback_IsNull()
        {
            Assert.Null(ProfileImportRules.PickLatest("carryon", Releases(Rel("1.9.0")), "1.22.7", (id, v) => throw new InvalidOperationException()));
        }

        [Fact]
        public void PickLatest_PrefersTheNewestTaggedForRunning()
        {
            LatestPick pick = ProfileImportRules.PickLatest(
                "carryon",
                Releases(Rel("1.7.0", "1.22.7"), Rel("2.0.0", "1.23.0"), Rel("1.8.0", "1.22.7", "1.22.6")),
                "1.22.7",
                null);

            Assert.Equal("1.8.0", pick.Release.Version);
            Assert.True(pick.TaggedForRunning);
        }

        [Fact]
        public void PickLatest_NoExactTag_TakesTheClosestGameVersion()
        {
            LatestPick pick = ProfileImportRules.PickLatest(
                "carryon",
                Releases(Rel("3.0.0", "1.24.0"), Rel("2.0.0", "1.22.3"), Rel("1.0.0", "1.18.0")),
                "1.22.7",
                null);

            Assert.Equal("2.0.0", pick.Release.Version);
            Assert.False(pick.TaggedForRunning);
        }

        [Fact]
        public void PickLatest_NoTagsAtAll_TakesTheNewest()
        {
            LatestPick pick = ProfileImportRules.PickLatest("carryon", Releases(Rel("1.0.0"), Rel("1.10.0"), Rel("1.9.0")), "1.22.7", null);

            Assert.Equal("1.10.0", pick.Release.Version);
            Assert.False(pick.TaggedForRunning);
        }

        [Fact]
        public void PickLatest_StableBeatsANewerPrerelease_EvenOneTaggedForRunning()
        {
            LatestPick pick = ProfileImportRules.PickLatest(
                "carryon",
                Releases(Rel("2.0.0-rc.1", "1.22.7"), Rel("1.9.0", "1.21.0")),
                "1.22.7",
                null);

            Assert.Equal("1.9.0", pick.Release.Version);
            Assert.False(pick.TaggedForRunning);
        }

        [Fact]
        public void PickLatest_OnlyPrereleases_PicksAmongThem()
        {
            LatestPick pick = ProfileImportRules.PickLatest(
                "carryon",
                Releases(Rel("2.0.0-pre.1", "1.21.0"), Rel("2.0.0-rc.2", "1.22.7"), Rel("2.0.0-dev.3", "1.22.7")),
                "1.22.7",
                null);

            Assert.Equal("2.0.0-rc.2", pick.Release.Version);
            Assert.True(pick.TaggedForRunning);
        }

        [Fact]
        public void PickLatest_BlockedStable_FallsBackToPrereleases()
        {
            LatestPick pick = ProfileImportRules.PickLatest(
                "carryon",
                Releases(Rel("1.9.0", "1.22.7"), Rel("2.0.0-rc.1", "1.22.7")),
                "1.22.7",
                (id, v) => v == "1.9.0");

            Assert.Equal("2.0.0-rc.1", pick.Release.Version);
        }

        [Fact]
        public void PickLatest_NullReleaseEntries_AreIgnored()
        {
            LatestPick pick = ProfileImportRules.PickLatest("carryon", Releases(null, Rel("1.8.0", "1.22.7"), null), "1.22.7", null);
            Assert.Equal("1.8.0", pick.Release.Version);
        }

        [Fact]
        public void PickLatest_UnreadableRunningVersion_TakesTheNewestStable()
        {
            LatestPick pick = ProfileImportRules.PickLatest("carryon", Releases(Rel("1.8.0", "1.22.7"), Rel("1.9.0", "1.21.0")), null, null);
            Assert.Equal("1.9.0", pick.Release.Version);
            Assert.False(pick.TaggedForRunning);
        }

        // ---------------------------------------------------------------- VersionOf

        [Theory]
        [InlineData("carryon@1.8.0", "1.8.0")]
        [InlineData("carryon@", "")]
        [InlineData("carryon", "")]
        [InlineData("", "")]
        [InlineData(null, "")]
        [InlineData("@1.0.0", "1.0.0")]
        [InlineData("a@b@c", "b@c")]
        public void VersionOf_IsTheTextAfterTheFirstAt(string key, string expected)
        {
            Assert.Equal(expected, ProfileImportRules.VersionOf(key));
        }
    }
}
