using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Profiles;
using Xunit;

namespace BetterMods.Tests
{
    public class UnlistedCopiesTests
    {
        private const string V1 = "bettermods@1.0.0";
        private const string V2 = "bettermods@2.0.0";
        private const string V3 = "bettermods@3.0.0";

        private const string P1 = @"C:\Mods\bettermods_1.zip";
        private const string P2 = @"C:\Mods\bettermods_2.zip";
        private const string P3 = @"C:\Mods\bettermods_3.zip";

        // ---------------------------------------------------------------- helpers

        /// <summary>Fails on a blank path: there is nothing to look for.</summary>
        private static bool AllExist(string path)
        {
            Assert.False(string.IsNullOrWhiteSpace(path));
            return true;
        }

        private static KeyValuePair<string, string> At(string path, string key) => new KeyValuePair<string, string>(path, key);

        private static UnlistedCopies Unlisted(params KeyValuePair<string, string>[] copies)
        {
            UnlistedCopies result = new UnlistedCopies();
            foreach (KeyValuePair<string, string> copy in copies) result.Add(copy.Value, copy.Key);
            return result;
        }

        private static List<string> Keys(UnlistedCopies copies, params KeyValuePair<string, string>[] listed)
        {
            return copies.InstalledKeys(listed, AllExist);
        }

        /// <summary>What is still tracked: what is reported when nothing at all is listed.</summary>
        private static void AssertTracked(UnlistedCopies copies, params string[] expected) => AssertKeys(Keys(copies), expected);

        private static void AssertKeys(IEnumerable<string> actual, params string[] expected)
        {
            Assert.Equal(expected.OrderBy(k => k, StringComparer.Ordinal), actual.OrderBy(k => k, StringComparer.Ordinal));
        }

        // ---------------------------------------------------------------- tracking

        [Fact]
        public void TwoUnlistedCopies_AreBothInstalled_HoweverOftenAsked()
        {
            UnlistedCopies copies = Unlisted(At(P2, V2), At(P3, V3));

            for (int i = 0; i < 3; i++) AssertKeys(Keys(copies, At(P1, V1)), V1, V2, V3);
            AssertTracked(copies, V2, V3);
        }

        [Fact]
        public void OwnPathListedUnderOwnKey_IsDropped_AndOnlyThatOne()
        {
            UnlistedCopies copies = Unlisted(At(P2, V2), At(P3, V3));

            AssertKeys(Keys(copies, At(P1, V1), At(P2, V2)), V1, V2, V3);
            AssertTracked(copies, V3);
        }

        [Fact]
        public void SameKeyListedAtAnotherPath_IsKept_AndReportedOnce()
        {
            UnlistedCopies copies = Unlisted(At(P2, V2));

            AssertKeys(Keys(copies, At(P3, V2)), V2);
            AssertTracked(copies, V2);
        }

        [Fact]
        public void OwnPathListedUnderAnotherKey_IsKept_AndReplacesTheOutdatedOne()
        {
            UnlistedCopies copies = Unlisted(At(P2, V2));

            AssertKeys(Keys(copies, At(P2, V1)), V2);
            AssertTracked(copies, V2);
        }

        [Fact]
        public void OwnPathListedUnderOwnKeyInAnotherCase_IsKept()
        {
            // Keys match exactly, as in the game.
            UnlistedCopies copies = Unlisted(At(P2, V2));

            Keys(copies, At(P2, "BetterMods@2.0.0"));
            AssertTracked(copies, V2);
        }

        [Fact]
        public void FileGone_IsDroppedForGood_AndTheOtherIsKept()
        {
            UnlistedCopies copies = Unlisted(At(P2, V2), At(P3, V3));

            AssertKeys(copies.InstalledKeys(null, path => path != P2), V3);
            AssertTracked(copies, V3);
        }

        [Fact]
        public void ListedCopyWhoseFileIsGone_IsNotInstalled()
        {
            AssertKeys(Unlisted(At(P2, V2)).InstalledKeys(new[] { At(P1, V1) }, path => path != P1), V2);
        }

        [Fact]
        public void NullOrEmptyList_KeepsEveryCopy()
        {
            UnlistedCopies copies = Unlisted(At(P2, V2), At(P3, V3));

            AssertKeys(copies.InstalledKeys(null, AllExist), V2, V3);
            AssertKeys(copies.InstalledKeys(new KeyValuePair<string, string>[0], AllExist), V2, V3);
            AssertTracked(copies, V2, V3);

            Assert.Empty(Keys(new UnlistedCopies()));
        }

        // ---------------------------------------------------------------- exceptPath

        [Fact]
        public void ExceptPath_IsLeftOutButStillTracked()
        {
            UnlistedCopies copies = Unlisted(At(P2, V2), At(P3, V3));

            AssertKeys(copies.InstalledKeys(new[] { At(P1, V1) }, AllExist, P3), V1, V2);
            AssertTracked(copies, V2, V3);
        }

        [Fact]
        public void ExceptPath_LeavesOutTheFile_NotTheVersion()
        {
            // The same version was already installed as another file.
            AssertKeys(Unlisted(At(P3, V1)).InstalledKeys(new[] { At(P1, V1) }, AllExist, P3), V1);
            AssertKeys(Unlisted(At(P2, V2), At(P3, V2)).InstalledKeys(null, AllExist, P3), V2);
        }

        [Fact]
        public void ExceptPath_AppliesToAListedFile_InAnyCase()
        {
            AssertKeys(Unlisted(At(P2, V2)).InstalledKeys(new[] { At(P1, V1) }, AllExist, P1.ToUpperInvariant()), V2);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void ExceptPath_Blank_LeavesNothingOut(string blank)
        {
            AssertKeys(Unlisted(At(P2, V2)).InstalledKeys(new[] { At(P1, V1) }, AllExist, blank), V1, V2);
        }

        // ---------------------------------------------------------------- paths and blanks

        [Fact]
        public void PathCase_IsTheSameFile()
        {
            UnlistedCopies copies = Unlisted(At(P2, V2));
            AssertKeys(Keys(copies, At(P2.ToUpperInvariant(), V2)), V2);
            AssertTracked(copies);

            AssertTracked(Unlisted(At(P2, V2), At(P2.ToUpperInvariant(), V3)), V3);
        }

        [Fact]
        public void ReplacedPath_HoldsOnlyTheNewCopy()
        {
            UnlistedCopies copies = Unlisted(At(P2, V2), At(P2, V3));

            AssertTracked(copies, V3);

            // The list still names what the path held before.
            AssertKeys(Keys(copies, At(P1, V1), At(P2, V2)), V1, V3);
            AssertTracked(copies, V3);

            AssertKeys(Keys(copies, At(P1, V1), At(P2, V3)), V1, V3);
            AssertTracked(copies);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void BlankValues_AreIgnored(string blank)
        {
            UnlistedCopies copies = Unlisted(At(P2, V2), At(blank, V3), At(P3, blank), At(P2, blank));

            AssertTracked(copies, V2);
            AssertKeys(Keys(copies, At(blank, V1), At(P1, blank), At(P2, blank), At(blank, V2)), V2);
            AssertTracked(copies, V2);
        }
    }

    /// <summary>
    /// UnlistedCopies and SharedModRule together, called in the order ProfileStore's
    /// AdoptInstalledVersions and SetSharedSelection call them. A model: ProfileStore itself needs
    /// game types and is not run.
    /// </summary>
    public class SharedInstallSequenceTests
    {
        private const string Bare = "bettermods";
        private const string V1 = "bettermods@1.0.0";
        private const string V2 = "bettermods@2.0.0";
        private const string V3 = "bettermods@3.0.0";
        private const string Old = "bettermods@0.9.0";

        private sealed class Disk
        {
            private readonly Dictionary<string, string> files = new Dictionary<string, string>();
            private readonly UnlistedCopies unlisted = new UnlistedCopies();
            private List<KeyValuePair<string, string>> listed;

            public List<string> Live;

            public Disk(string[] live, params string[] listedKeys)
            {
                Live = new List<string>(live);
                foreach (string key in listedKeys) files[key + ".zip"] = key;
                Reload();
            }

            /// <summary>The game rebuilds its mod list; <paramref name="missed"/> stays out of it.</summary>
            public void Reload(string missed = null) => listed = files.Where(f => f.Value != missed).ToList();

            public bool Install(string key, string suffix = "", bool enable = false)
            {
                string path = key + suffix + ".zip";
                Assert.DoesNotContain(path, files.Keys); // the installer never overwrites
                files[path] = key;
                unlisted.Add(key, path);

                List<string> before = unlisted.InstalledKeys(listed, files.ContainsKey, path);
                Live = SharedModRule.Install(Live, before, key, enable, out bool on);
                return on;
            }

            public void Pick(string key)
            {
                Live = SharedModRule.Select(Live, unlisted.InstalledKeys(listed, files.ContainsKey), key);
            }

            /// <summary>By the game's own matching, over every file on disk. Null when off.</summary>
            public string Loads()
            {
                return SharedModRuleTests.GameLoads(Live, files.Values.Distinct().OrderByDescending(k => k, StringComparer.Ordinal));
            }
        }

        private static string[] Entries(params string[] entries) => entries;

        [Theory]
        [InlineData(V2, V3)]
        [InlineData(V3, V2)]
        public void TwoInstalls_NeitherListed_TheLaterOneIsSelected_AndEveryChoiceWorks(string first, string second)
        {
            Disk disk = new Disk(Entries(), V1);

            Assert.True(disk.Install(first));
            Assert.Equal(first, disk.Loads());
            Assert.True(disk.Install(second));
            Assert.Equal(second, disk.Loads());

            foreach (string pick in new[] { V1, V2, V3, null, V2, V1 })
            {
                disk.Pick(pick);
                Assert.Equal(pick, disk.Loads());
            }

            disk.Reload();
            Assert.Equal(V1, disk.Loads());
        }

        [Fact]
        public void AReloadThatMissesACopy_StillLeavesItCovered()
        {
            Disk disk = new Disk(Entries(), V1);
            disk.Install(V2);
            disk.Install(V3);
            disk.Reload(missed: V3);

            disk.Pick(V1);
            Assert.Equal(V1, disk.Loads());
            disk.Pick(null);
            Assert.Contains(V3, disk.Live);
            Assert.Null(disk.Loads());
        }

        [Fact]
        public void ReinstallingTheSelectedVersion_KeepsItSelected_ListedOrNot()
        {
            Disk disk = new Disk(Entries(V2), V1, V2);
            Assert.True(disk.Install(V1, " (1)"));
            Assert.Equal(new[] { V2 }, disk.Live);
            Assert.Equal(V1, disk.Loads());

            disk = new Disk(Entries(), V1);
            disk.Install(V2);
            Assert.True(disk.Install(V2, " (1)"));
            Assert.Equal(new[] { V1 }, disk.Live);
            Assert.Equal(V2, disk.Loads());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void InstallsWhileOff_StayOff_UntilAVersionIsPicked(bool bareId)
        {
            Disk disk = new Disk(bareId ? Entries(Bare, V1) : Entries(V1), V1);

            Assert.False(disk.Install(V2));
            Assert.Null(disk.Loads());
            Assert.False(disk.Install(V3));
            Assert.Null(disk.Loads());

            disk.Pick(V2);
            Assert.Equal(V2, disk.Loads());
            Assert.DoesNotContain(Bare, disk.Live);

            // Off again: every copy by its own key, no bare id written.
            disk.Pick(null);
            Assert.Null(disk.Loads());
            Assert.DoesNotContain(disk.Live, BareIdRules.IsBareId);
        }

        [Fact]
        public void NoneInstalled_NoLiveEntry_IsOn_AndTheNextInstallIsSelectedToo()
        {
            Disk disk = new Disk(Entries("othermod@1.0.0"));

            Assert.True(disk.Install(V3));
            Assert.Equal(V3, disk.Loads());
            Assert.True(disk.Install(V2));
            Assert.Equal(V2, disk.Loads());
        }

        [Theory]
        [InlineData(Bare)]
        [InlineData(Old)]
        [InlineData("BetterMods@0.9.0")]
        public void NoneInstalled_AnyLiveEntry_StaysOff_AlsoForTheNextInstall(string entry)
        {
            Disk disk = new Disk(Entries(entry));

            Assert.False(disk.Install(V2));
            Assert.Null(disk.Loads());
            Assert.False(disk.Install(V3));
            Assert.Null(disk.Loads());
        }
    }
}
