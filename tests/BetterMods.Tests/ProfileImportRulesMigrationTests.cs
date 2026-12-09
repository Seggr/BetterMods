using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Profiles;
using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// The migration half of <see cref="ProfileImportRules"/>: <see cref="ProfileImportRules.FromStoredProfile"/>
    /// (a stored disabled set to a plan input) and <see cref="ProfileImportRules.OffersTaggedRelease"/>.
    /// </summary>
    public class ProfileImportRulesMigrationTests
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

        private static List<InstalledModVersions> L(params InstalledModVersions[] mods) => mods.ToList();

        private static string Specs(SharedProfile profile) =>
            string.Join(",", profile.Mods.Select(m => m.ModId + "@" + m.Version));

        private static ModRelease Rel(string version, params string[] tags)
        {
            ModRelease release = new ModRelease { Version = version };
            release.Tags.AddRange(tags);
            return release;
        }

        private static List<ModRelease> Releases(params ModRelease[] releases) => releases.ToList();

        private static LatestPick Pick(ModRelease release, bool tagged) => new LatestPick { Release = release, TaggedForRunning = tagged };

        /// <summary>Whether the game would treat <paramref name="key"/> as off under <paramref name="disabled"/>.</summary>
        private static bool IsOff(IEnumerable<string> disabled, string key)
        {
            string modId = key.Substring(0, key.IndexOf('@'));
            return disabled.Any(e => string.Equals(e.Trim(), key, StringComparison.OrdinalIgnoreCase)
                                     || string.Equals(e.Trim(), modId, StringComparison.OrdinalIgnoreCase));
        }

        // ================================================================ FromStoredProfile

        [Fact]
        public void FromStored_CarriesNameAndGameVersion_NoSkipped()
        {
            SharedProfile shared = ProfileImportRules.FromStoredProfile("Survival+", new string[0], L(Installed("carryon", "1.8.0")), "1.22");
            Assert.Equal("Survival+", shared.Name);
            Assert.Equal("1.22", shared.GameVersion);
            Assert.Equal(0, shared.SkippedEntries);
            Assert.Equal("carryon@1.8.0", Specs(shared));
        }

        [Fact]
        public void FromStored_BareId_IsOff()
        {
            SharedProfile shared = ProfileImportRules.FromStoredProfile("p", new[] { "carryon" },
                L(Installed("carryon", "1.8.0", "1.7.0"), Installed("jsonpatch", "2.0.0")), "1.22");
            Assert.Equal("jsonpatch@2.0.0", Specs(shared));
        }

        [Fact]
        public void FromStored_PicksNewestNonDisabledVersion()
        {
            SharedProfile shared = ProfileImportRules.FromStoredProfile("p", new[] { "carryon@1.9.0", "carryon@1.8.0" },
                L(Installed("carryon", "1.9.0", "1.8.0", "1.7.0")), "1.22");
            Assert.Equal("carryon@1.7.0", Specs(shared));
        }

        [Fact]
        public void FromStored_NothingDisabled_PicksNewest()
        {
            SharedProfile shared = ProfileImportRules.FromStoredProfile("p", null,
                L(Installed("carryon", "1.9.0", "1.8.0")), "1.22");
            Assert.Equal("carryon@1.9.0", Specs(shared));
        }

        [Fact]
        public void FromStored_EveryVersionDisabled_IsOff()
        {
            SharedProfile shared = ProfileImportRules.FromStoredProfile("p", new[] { "carryon@1.9.0", "carryon@1.8.0" },
                L(Installed("carryon", "1.9.0", "1.8.0"), Installed("other", "1.0.0")), "1.22");
            Assert.Equal("other@1.0.0", Specs(shared));
        }

        [Fact]
        public void FromStored_SkipsCoreBundledAndBetterMods()
        {
            SharedProfile shared = ProfileImportRules.FromStoredProfile("p", null,
                L(Core("someCore", "1.0.0"),
                  Installed("game", "1.22.7"),
                  Installed("Survival", "1.22.7"),
                  Installed("creative", "1.22.7"),
                  Installed("bettermods", "1.2.0"),
                  Installed("BetterMods", "1.1.0"),
                  Installed("carryon", "1.8.0")),
                "1.22");
            Assert.Equal("carryon@1.8.0", Specs(shared));
        }

        [Fact]
        public void FromStored_DisabledEntries_MatchTrimmedAndCaseInsensitively()
        {
            SharedProfile shared = ProfileImportRules.FromStoredProfile("p",
                new[] { "  CarryOn@1.9.0 ", "JSONPATCH\t", "Other@V1.0.0" },
                L(Installed("carryon", "1.9.0", "1.8.0"), Installed("jsonpatch", "2.0.0"), Installed("other", "v1.0.0")),
                "1.22");
            Assert.Equal("carryon@1.8.0", Specs(shared));
        }

        [Fact]
        public void FromStored_IgnoresEntriesForModsNotInstalled()
        {
            SharedProfile shared = ProfileImportRules.FromStoredProfile("p", new[] { "gone@1.0.0", "alsogone" },
                L(Installed("carryon", "1.8.0")), "1.22");
            Assert.Equal("carryon@1.8.0", Specs(shared));
        }

        [Fact]
        public void FromStored_NullInputs_AreAnEmptyProfile()
        {
            SharedProfile shared = ProfileImportRules.FromStoredProfile(null, null, null, null);
            Assert.NotNull(shared);
            Assert.Equal("", shared.Name);
            Assert.Equal("", shared.GameVersion);
            Assert.Empty(shared.Mods);
        }

        [Fact]
        public void FromStored_NullAndBlankEntries_AreIgnored()
        {
            InstalledModVersions noKeys = new InstalledModVersions { ModId = "nokeys", Keys = null };
            InstalledModVersions blankKeys = new InstalledModVersions { ModId = "blank", Keys = new List<string> { null, "  " } };
            InstalledModVersions noId = new InstalledModVersions { ModId = null, Keys = new List<string> { "x@1.0.0" } };

            SharedProfile shared = ProfileImportRules.FromStoredProfile("p", new[] { null, "", "   " },
                new[] { null, noKeys, blankKeys, noId, Installed("carryon", "1.8.0") }, "1.22");
            Assert.Equal("carryon@1.8.0", Specs(shared));
        }

        [Fact]
        public void FromStored_DuplicateInstalledIds_FirstWins()
        {
            SharedProfile shared = ProfileImportRules.FromStoredProfile("p", null,
                L(Installed("carryon", "1.8.0"), Installed("CarryOn", "1.9.0"), Installed("carryon", "1.7.0")), "1.22");
            Assert.Equal("carryon@1.8.0", Specs(shared));
        }

        [Fact]
        public void FromStored_ThroughPlan_HasNoDownloads_AndKeepsTheDisabledState()
        {
            List<InstalledModVersions> installed = L(
                Installed("carryon", "1.9.0", "1.8.0"),     // newest disabled -> 1.8.0 on
                Installed("jsonpatch", "2.0.0", "1.0.0"),   // bare id -> all off
                Installed("expanded", "3.0.0", "2.0.0"),    // every key disabled -> off
                Installed("simple", "1.0.0"),               // not mentioned -> on
                Installed("solo", "0.5.0"),                 // single key disabled -> off
                Core("coremod", "1.0.0"),
                Installed("game", "1.22.7"),
                Installed("bettermods", "1.2.0"));

            List<string> original = new List<string>
            {
                "carryon@1.9.0",
                "jsonpatch",
                "expanded@3.0.0", "expanded@2.0.0",
                "solo@0.5.0",
                "notinstalled@1.0.0"
            };

            SharedProfile shared = ProfileImportRules.FromStoredProfile("p", original, installed, "1.22");
            ImportPlan plan = ProfileImportRules.Plan(installed, shared);

            Assert.Empty(plan.Downloads);
            Assert.Empty(plan.Unavailable);

            Assert.Equal(new[] { "carryon", "simple" }, plan.Installed.Select(m => m.ModId).OrderBy(x => x, StringComparer.Ordinal));
            Assert.Equal(new[] { "expanded", "jsonpatch", "solo" }, plan.TurnedOff);

            foreach (InstalledModVersions mod in installed.Where(m => !m.Core && !ProfileShareFormat.IsReservedModId(m.ModId)))
            {
                foreach (string key in mod.Keys)
                {
                    Assert.True(IsOff(original, key) == IsOff(plan.Disabled, key),
                        key + ": original off=" + IsOff(original, key) + ", plan off=" + IsOff(plan.Disabled, key));
                }
            }

            // Core and game-provided mods stay on; BetterMods is never mentioned.
            Assert.False(IsOff(plan.Disabled, "coremod@1.0.0"));
            Assert.False(IsOff(plan.Disabled, "game@1.22.7"));
            Assert.DoesNotContain(plan.Disabled, e => e.StartsWith("bettermods", StringComparison.OrdinalIgnoreCase));

            // The stored bare "jsonpatch" is read as off, and written back as each copy's own key.
            Assert.DoesNotContain(plan.Disabled, BareIdRules.IsBareId);
            Assert.Contains("jsonpatch@2.0.0", plan.Disabled);
            Assert.Contains("jsonpatch@1.0.0", plan.Disabled);
        }

        // ================================================================ OffersTaggedRelease

        [Fact]
        public void Offers_PickTaggedDifferentVersion_CurrentNotTagged_IsTrue()
        {
            List<ModRelease> releases = Releases(Rel("2.0.0", "1.23.0"), Rel("1.0.0", "1.22.7"));
            Assert.True(ProfileImportRules.OffersTaggedRelease("1.0.0", releases, Pick(releases[0], true), "1.23.0"));
        }

        [Fact]
        public void Offers_PickNotTagged_IsFalse()
        {
            List<ModRelease> releases = Releases(Rel("2.0.0", "1.22.7"), Rel("1.0.0", "1.22.7"));
            Assert.False(ProfileImportRules.OffersTaggedRelease("1.0.0", releases, Pick(releases[0], false), "1.23.0"));
        }

        [Theory]
        [InlineData("2.0.0", "2.0.0")]
        [InlineData("2.0.0", " 2.0.0 ")]
        [InlineData("2.0.0-rc.1", "2.0.0-RC.1")]
        public void Offers_PickIsTheCurrentVersion_IsFalse(string pickVersion, string current)
        {
            // Current is NOT tagged for the running version, so only the same-version rule can say no.
            ModRelease pick = Rel(pickVersion, "1.23.0");
            List<ModRelease> releases = Releases(pick, Rel("1.0.0", "1.22.7"));
            Assert.False(ProfileImportRules.OffersTaggedRelease(current, releases, Pick(pick, true), "1.23.0"));
        }

        [Fact]
        public void Offers_CurrentAlreadyTagged_IsFalse()
        {
            List<ModRelease> releases = Releases(Rel("2.0.0", "1.23.0"), Rel("1.5.0", "1.22.7", "1.23.0"));
            Assert.False(ProfileImportRules.OffersTaggedRelease("1.5.0", releases, Pick(releases[0], true), "1.23.0"));
        }

        [Fact]
        public void Offers_CurrentAlreadyTagged_MatchesTrimmedAndCaseInsensitively()
        {
            List<ModRelease> releases = Releases(Rel("2.0.0", "1.23.0"), Rel(" 1.5.0-RC.1 ", "1.23.0"));
            Assert.False(ProfileImportRules.OffersTaggedRelease("1.5.0-rc.1", releases, Pick(releases[0], true), "1.23.0"));
        }

        [Fact]
        public void Offers_CurrentMissingFromReleases_IsTrue()
        {
            List<ModRelease> releases = Releases(Rel("2.0.0", "1.23.0"), Rel("1.0.0", "1.22.7"));
            Assert.True(ProfileImportRules.OffersTaggedRelease("1.4.2-dev", releases, Pick(releases[0], true), "1.23.0"));
        }

        [Fact]
        public void Offers_NullInputs_AreFalse()
        {
            List<ModRelease> releases = Releases(Rel("2.0.0", "1.23.0"));
            LatestPick pick = Pick(releases[0], true);

            Assert.False(ProfileImportRules.OffersTaggedRelease(null, releases, pick, "1.23.0"));
            Assert.False(ProfileImportRules.OffersTaggedRelease("  ", releases, pick, "1.23.0"));
            Assert.False(ProfileImportRules.OffersTaggedRelease("1.0.0", null, pick, "1.23.0"));
            Assert.False(ProfileImportRules.OffersTaggedRelease("1.0.0", releases, null, "1.23.0"));
            Assert.False(ProfileImportRules.OffersTaggedRelease("1.0.0", releases, new LatestPick { Release = null, TaggedForRunning = true }, "1.23.0"));
            Assert.False(ProfileImportRules.OffersTaggedRelease("1.0.0", releases, pick, null));
            Assert.False(ProfileImportRules.OffersTaggedRelease("1.0.0", releases, pick, ""));
            Assert.False(ProfileImportRules.OffersTaggedRelease(null, null, null, null));
        }

        [Fact]
        public void Offers_NullEntriesInReleases_AreIgnored()
        {
            List<ModRelease> releases = Releases(null, Rel("2.0.0", "1.23.0"), new ModRelease { Version = null });
            Assert.True(ProfileImportRules.OffersTaggedRelease("1.0.0", releases, Pick(releases[1], true), "1.23.0"));
        }
    }
}
