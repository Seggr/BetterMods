using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Profiles;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// "Purge unused versions" of BetterMods itself (<see cref="SelfPurgeRules"/>): the running copy (by path,
    /// including the game's zip unpack folder, and by version) and the next start's copy always stay, and a
    /// plan that keeps no copy is refused.
    /// </summary>
    public class SelfPurgeRulesTests
    {
        private const string Id = "bettermods";
        private const string B127 = "bettermods@1.2.7";
        private const string B126 = "bettermods@1.2.6";
        private const string B123 = "bettermods@1.2.3";

        private const string UnpackRoot = @"C:\Data\Cache\unpack";
        private const string Zip127 = @"C:\Data\Mods\bettermods_1.2.7.zip";
        private const string Unpack127 = @"C:\Data\Cache\unpack\bettermods_1.2.7.zip_0123456789ab";
        private const string Folder126 = @"C:\Data\Mods\bettermods";
        private const string Zip123 = @"C:\Data\Mods\bettermods_1.2.3.zip";

        // ---------------------------------------------------------------- helpers

        private static PurgeCopy Copy(string key, string path, bool primary = true, bool inModsFolder = true)
        {
            return new PurgeCopy
            {
                Key = key,
                Version = key.Substring(key.IndexOf('@') + 1),
                Path = path,
                Primary = primary,
                InModsFolder = inModsFolder
            };
        }

        private static HashSet<string> Set(params string[] keys) => new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);

        private static string[] Keys(IEnumerable<PurgeCopy> copies) => copies.Select(c => c.Key).ToArray();

        private static string[] Paths(IEnumerable<PurgeCopy> copies) => copies.Select(c => c.Path).ToArray();

        /// <summary>The user's install: the 1.2.7 zip, a 1.2.6 folder named "bettermods", the 1.2.3 zip.</summary>
        private static List<PurgeCopy> UserCopies() => new List<PurgeCopy>
        {
            Copy(B127, Zip127), Copy(B126, Folder126), Copy(B123, Zip123)
        };

        private static SelfCopies Running127FromUnpack(string nextVersion = "1.2.7", string nextPath = Zip127) => new SelfCopies
        {
            RunningVersion = "1.2.7",
            RunningDirectory = Unpack127,
            UnpackRoot = UnpackRoot,
            NextKnown = true,
            NextVersion = nextVersion,
            NextPath = nextPath
        };

        // ---------------------------------------------------------------- IsUnpackFolderOf

        [Fact]
        public void IsUnpackFolderOf_ZipNameUnderscoreTwelveHex_IsTrue()
        {
            Assert.True(SelfPurgeRules.IsUnpackFolderOf("bettermods_1.2.7.zip_0123456789ab", "bettermods_1.2.7.zip"));
        }

        [Theory]
        [InlineData("bettermods_1.2.7.zip_0123456789a")]   // 11 hex digits
        [InlineData("bettermods_1.2.7.zip_0123456789abc")] // 13 hex digits
        [InlineData("bettermods_1.2.7.zip")]               // no suffix at all
        [InlineData("bettermods_1.2.7.zip-0123456789ab")]  // no "_"
        [InlineData("bettermods_1.2.7.zipx0123456789ab")]  // no "_"
        [InlineData("bettermods_1.2.7.zip_0123456789ag")]  // non-hex
        [InlineData("bettermods_1.2.7.zip_01234 6789ab")]  // non-hex
        [InlineData("bettermods_1.2.6.zip_0123456789ab")]  // a different zip
        [InlineData("othermod_1.2.7.zip_0123456789ab")]    // a different zip, different length
        public void IsUnpackFolderOf_WrongShape_IsFalse(string folderName)
        {
            Assert.False(SelfPurgeRules.IsUnpackFolderOf(folderName, "bettermods_1.2.7.zip"));
        }

        [Fact]
        public void IsUnpackFolderOf_NullOrEmpty_IsFalse()
        {
            Assert.False(SelfPurgeRules.IsUnpackFolderOf(null, "bettermods_1.2.7.zip"));
            Assert.False(SelfPurgeRules.IsUnpackFolderOf("", "bettermods_1.2.7.zip"));
            Assert.False(SelfPurgeRules.IsUnpackFolderOf("bettermods_1.2.7.zip_0123456789ab", null));
            Assert.False(SelfPurgeRules.IsUnpackFolderOf("bettermods_1.2.7.zip_0123456789ab", ""));
            Assert.False(SelfPurgeRules.IsUnpackFolderOf(null, null));
        }

        [Fact]
        public void IsUnpackFolderOf_NameCaseDifference_IsStillTrue()
        {
            Assert.True(SelfPurgeRules.IsUnpackFolderOf("BetterMods_1.2.7.ZIP_0123456789ab", "bettermods_1.2.7.zip"));
            Assert.True(SelfPurgeRules.IsUnpackFolderOf("bettermods_1.2.7.zip_0123456789AB", "BetterMods_1.2.7.zip"));
        }

        // ---------------------------------------------------------------- IsRunningSource

        [Fact]
        public void IsRunningSource_FolderEqualToRunningDirectory_IsTrue_WithOrWithoutTrailingSeparator()
        {
            Assert.True(SelfPurgeRules.IsRunningSource(Folder126, Folder126, UnpackRoot));
            Assert.True(SelfPurgeRules.IsRunningSource(Folder126, Folder126 + @"\", UnpackRoot));
            Assert.True(SelfPurgeRules.IsRunningSource(Folder126 + @"\", Folder126, UnpackRoot));
            Assert.True(SelfPurgeRules.IsRunningSource(@"c:\data\MODS\BetterMods", Folder126, UnpackRoot));
        }

        [Fact]
        public void IsRunningSource_ZipWhoseUnpackFolderIsDirectlyUnderTheUnpackRoot_IsTrue()
        {
            Assert.True(SelfPurgeRules.IsRunningSource(Zip127, Unpack127, UnpackRoot));
            Assert.True(SelfPurgeRules.IsRunningSource(Zip127, Unpack127 + @"\", UnpackRoot + @"\"));
            Assert.True(SelfPurgeRules.IsRunningSource(Zip127, Unpack127.ToUpperInvariant(), UnpackRoot.ToLowerInvariant()));
        }

        [Fact]
        public void IsRunningSource_UnpackFolderElsewhere_IsFalse()
        {
            Assert.False(SelfPurgeRules.IsRunningSource(Zip127, @"C:\Data\Cache\other\bettermods_1.2.7.zip_0123456789ab", UnpackRoot));
            Assert.False(SelfPurgeRules.IsRunningSource(Zip127, @"C:\Data\Cache\unpack\nested\bettermods_1.2.7.zip_0123456789ab", UnpackRoot));
        }

        [Fact]
        public void IsRunningSource_DifferentName_IsFalse()
        {
            Assert.False(SelfPurgeRules.IsRunningSource(Zip123, Unpack127, UnpackRoot));
            Assert.False(SelfPurgeRules.IsRunningSource(Folder126, Unpack127, UnpackRoot));
            Assert.False(SelfPurgeRules.IsRunningSource(Folder126, @"C:\Data\Mods\bettermods-old", UnpackRoot));
        }

        [Fact]
        public void IsRunningSource_BlankInput_IsFalse()
        {
            foreach (string blank in new[] { null, "", "   " })
            {
                Assert.False(SelfPurgeRules.IsRunningSource(blank, Unpack127, UnpackRoot));
                Assert.False(SelfPurgeRules.IsRunningSource(Zip127, blank, UnpackRoot));
            }
        }

        [Fact]
        public void IsRunningSource_NullUnpackRoot_StillMatchesTheFolder_ButNoZip()
        {
            Assert.True(SelfPurgeRules.IsRunningSource(Folder126, Folder126, null));
            Assert.True(SelfPurgeRules.IsRunningSource(Folder126, Folder126, "  "));
            Assert.False(SelfPurgeRules.IsRunningSource(Zip127, Unpack127, null));
        }

        // ---------------------------------------------------------------- MissingSignal

        [Fact]
        public void MissingSignal_NullInput_IsNotNull()
        {
            Assert.NotNull(SelfPurgeRules.MissingSignal(null));
        }

        [Fact]
        public void MissingSignal_NoRunningDirectoryAndNoVersion_IsNotNull()
        {
            Assert.NotNull(SelfPurgeRules.MissingSignal(new SelfCopies { NextKnown = true, NextVersion = "1.2.7" }));
            Assert.NotNull(SelfPurgeRules.MissingSignal(new SelfCopies { RunningDirectory = " ", RunningVersion = "", NextKnown = true }));
        }

        [Fact]
        public void MissingSignal_NextNotKnown_IsNotNull()
        {
            Assert.NotNull(SelfPurgeRules.MissingSignal(new SelfCopies { RunningDirectory = Unpack127, RunningVersion = "1.2.7", NextKnown = false }));
            Assert.NotNull(SelfPurgeRules.MissingSignal(new SelfCopies
            {
                RunningDirectory = Unpack127, RunningVersion = "1.2.7", NextKnown = false, NextVersion = "1.2.7", NextPath = Zip127
            }));
        }

        [Fact]
        public void MissingSignal_RunningKnown_NextKnown_IsNull()
        {
            Assert.Null(SelfPurgeRules.MissingSignal(Running127FromUnpack()));
            Assert.Null(SelfPurgeRules.MissingSignal(new SelfCopies { RunningDirectory = Unpack127, NextKnown = true, NextVersion = "1.2.7" }));
            Assert.Null(SelfPurgeRules.MissingSignal(new SelfCopies { RunningVersion = "1.2.7", NextKnown = true, NextVersion = "1.2.7" }));
        }

        [Fact]
        public void MissingSignal_NextKnownButNothingLoads_IsNull()
        {
            // A known "none" (switched off) is not an unknown.
            Assert.Null(SelfPurgeRules.MissingSignal(new SelfCopies { RunningVersion = "1.2.7", NextKnown = true, NextVersion = null }));
            Assert.Null(SelfPurgeRules.MissingSignal(new SelfCopies { RunningDirectory = Unpack127, NextKnown = true, NextVersion = null }));
        }

        // ---------------------------------------------------------------- Plan

        [Fact]
        public void Plan_UserScenario_KeepsTheRunningZip_Purges126Then123()
        {
            PurgePlan plan = SelfPurgeRules.Plan(Id, UserCopies(), Set(B127), Running127FromUnpack());

            Assert.Equal(new[] { Zip127 }, Paths(plan.Kept));
            Assert.Equal(new[] { B126, B123 }, Keys(plan.Purge));
            Assert.Equal(new[] { Folder126, Zip123 }, Paths(plan.Purge));
            Assert.Null(SelfPurgeRules.Refusal(plan));
        }

        [Fact]
        public void Plan_UserScenario_NothingElseUsed_StillKeepsTheRunningZip()
        {
            PurgePlan plan = SelfPurgeRules.Plan(Id, UserCopies(), Set(), Running127FromUnpack(nextVersion: null, nextPath: null));

            Assert.Equal(new[] { Zip127 }, Paths(plan.Kept));
            Assert.Equal(new[] { B126, B123 }, Keys(plan.Purge));
        }

        [Fact]
        public void Plan_RunningPathMatchesADuplicate_ThatDuplicateIsTheKeeper()
        {
            const string dupPath = @"C:\Data\Mods\bettermods_1.2.7 (1).zip";
            PurgeCopy primary = Copy(B127, Zip127);
            PurgeCopy dup = Copy(B127, dupPath, primary: false);
            SelfCopies self = new SelfCopies
            {
                RunningVersion = "1.2.7",
                RunningDirectory = @"C:\Data\Cache\unpack\bettermods_1.2.7 (1).zip_abcdef012345",
                UnpackRoot = UnpackRoot,
                NextKnown = true
            };

            PurgePlan plan = SelfPurgeRules.Plan(Id, new List<PurgeCopy> { primary, dup, Copy(B123, Zip123) }, Set(), self);

            Assert.Equal(new[] { dup }, plan.Kept);
            Assert.Equal(new[] { Zip127, Zip123 }, Paths(plan.Purge));
        }

        [Fact]
        public void Plan_NoPathMatch_RunningVersionKeepsItsPrimary()
        {
            PurgeCopy primary = Copy(B126, Folder126);
            PurgeCopy dup = Copy(B126, @"C:\Data\Mods\bettermods_1.2.6.zip", primary: false);
            SelfCopies self = new SelfCopies
            {
                RunningVersion = "1.2.6",
                RunningDirectory = @"D:\Elsewhere\bettermods",
                UnpackRoot = UnpackRoot,
                NextKnown = true,
                NextVersion = null
            };

            PurgePlan plan = SelfPurgeRules.Plan(Id, new List<PurgeCopy> { Copy(B127, Zip127), primary, dup, Copy(B123, Zip123) }, Set(), self);

            Assert.Equal(new[] { primary }, plan.Kept);
            Assert.Equal(new[] { Zip127, dup.Path, Zip123 }, Paths(plan.Purge));
        }

        [Fact]
        public void Plan_NoPathMatch_NoRunningDirectory_VersionAloneKeepsThePrimary()
        {
            SelfCopies self = new SelfCopies { RunningVersion = " 1.2.6 ", NextKnown = true };

            PurgePlan plan = SelfPurgeRules.Plan(Id, UserCopies(), Set(), self);

            Assert.Equal(new[] { Folder126 }, Paths(plan.Kept));
            Assert.Equal(new[] { B127, B123 }, Keys(plan.Purge));
        }

        [Fact]
        public void Plan_NextLoadCopy_IsKept_EvenWhenNothingElseUsesIt()
        {
            PurgePlan plan = SelfPurgeRules.Plan(Id, UserCopies(), Set(), Running127FromUnpack(nextVersion: "1.2.3", nextPath: Zip123));

            Assert.Equal(new[] { Zip127, Zip123 }, Paths(plan.Kept));
            Assert.Equal(new[] { B126 }, Keys(plan.Purge));
        }

        [Fact]
        public void Plan_NextLoadDuplicate_IsKeptByPath_PrimaryGoes()
        {
            PurgeCopy primary = Copy(B123, Zip123);
            PurgeCopy dup = Copy(B123, @"C:\Data\Mods\bettermods_1.2.3_copy.zip", primary: false);
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(B127, Zip127), Copy(B126, Folder126), primary, dup };

            PurgePlan plan = SelfPurgeRules.Plan(Id, copies, Set(), Running127FromUnpack(nextVersion: "1.2.3", nextPath: dup.Path.ToUpperInvariant()));

            Assert.Equal(new[] { Zip127, dup.Path }, Paths(plan.Kept));
            Assert.Equal(new[] { Folder126, Zip123 }, Paths(plan.Purge));
        }

        [Fact]
        public void Plan_NextLoadByVersionOnly_KeepsThePrimary()
        {
            PurgePlan plan = SelfPurgeRules.Plan(Id, UserCopies(), Set(), Running127FromUnpack(nextVersion: "1.2.6", nextPath: null));

            Assert.Equal(new[] { Zip127, Folder126 }, Paths(plan.Kept));
            Assert.Equal(new[] { B123 }, Keys(plan.Purge));
        }

        [Fact]
        public void Plan_NextNotKnown_DoesNotKeepByNextFields()
        {
            SelfCopies self = Running127FromUnpack(nextVersion: "1.2.3", nextPath: Zip123);
            self.NextKnown = false;

            PurgePlan plan = SelfPurgeRules.Plan(Id, UserCopies(), Set(), self);

            Assert.Equal(new[] { Zip127 }, Paths(plan.Kept));
            Assert.Equal(new[] { B126, B123 }, Keys(plan.Purge));
        }

        [Fact]
        public void Plan_Reasons_RunningThenNextStartThenUsedKeys_NoDuplicates()
        {
            Dictionary<string, List<string>> reasons = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [B127] = new List<string> { "profile 'Main'", SelfPurgeRules.RunningReason, "the game's mod settings" },
                [B126] = new List<string> { "profile 'Old'" }
            };

            PurgePlan plan = SelfPurgeRules.Plan(Id, UserCopies(), Set(B127, B126), Running127FromUnpack(), reasons);

            Assert.Equal(
                new[] { SelfPurgeRules.RunningReason, SelfPurgeRules.NextStartReason, "profile 'Main'", "the game's mod settings" },
                reasons[B127]);
            Assert.Equal(new[] { "profile 'Old'" }, reasons[B126]);
            Assert.Equal(new[] { Zip127, Folder126 }, Paths(plan.Kept));
            Assert.Equal(new[] { B123 }, Keys(plan.Purge));
        }

        [Fact]
        public void Plan_Reasons_KeyInADifferentCase_MergedIntoTheExistingEntry()
        {
            // An ordinal dictionary: the existing key's own spelling is found and reused, not duplicated.
            Dictionary<string, List<string>> reasons = new Dictionary<string, List<string>>(StringComparer.Ordinal)
            {
                ["BetterMods@1.2.7"] = new List<string> { "profile 'Main'" }
            };

            SelfPurgeRules.Plan(Id, UserCopies(), Set(B127), Running127FromUnpack(), reasons);

            Assert.Single(reasons);
            Assert.Equal(
                new[] { SelfPurgeRules.RunningReason, SelfPurgeRules.NextStartReason, "profile 'Main'" },
                reasons["BetterMods@1.2.7"]);
        }

        [Fact]
        public void Plan_Reasons_NewEntriesForPinnedVersionsNothingElseUsed()
        {
            Dictionary<string, List<string>> reasons = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            SelfPurgeRules.Plan(Id, UserCopies(), Set(), Running127FromUnpack(nextVersion: "1.2.3", nextPath: Zip123), reasons);

            Assert.Equal(new[] { SelfPurgeRules.RunningReason }, reasons[B127]);
            Assert.Equal(new[] { SelfPurgeRules.NextStartReason }, reasons[B123]);
            Assert.False(reasons.ContainsKey(B126));
        }

        [Fact]
        public void Plan_NullSelf_IsAPlainPlan()
        {
            List<PurgeCopy> copies = UserCopies();
            Dictionary<string, List<string>> reasons = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
            {
                [B126] = new List<string> { "profile 'Old'" }
            };

            PurgePlan plain = VersionPurgeRules.Plan(copies, Set(B126));
            PurgePlan plan = SelfPurgeRules.Plan(Id, copies, Set(B126), null, reasons);

            Assert.Equal(plain.Kept, plan.Kept);
            Assert.Equal(plain.Purge, plan.Purge);
            Assert.Equal(new[] { Folder126 }, Paths(plan.Kept));
            Assert.Single(reasons);
            Assert.Equal(new[] { "profile 'Old'" }, reasons[B126]);
        }

        [Fact]
        public void Plan_NullSelf_NothingUsed_RemovesEveryCopy_AndIsRefused()
        {
            PurgePlan plan = SelfPurgeRules.Plan(Id, UserCopies(), Set(), null);

            Assert.True(plan.RemovesEveryCopy);
            Assert.NotNull(SelfPurgeRules.Refusal(plan));
        }

        [Fact]
        public void Plan_NullOrEmptyInputs_NoWork()
        {
            Assert.False(SelfPurgeRules.Plan(Id, null, null, Running127FromUnpack()).HasWork);
            Assert.False(SelfPurgeRules.Plan(null, new List<PurgeCopy>(), Set(), null).HasWork);
        }

        // ---------------------------------------------------------------- Refusal

        [Fact]
        public void Refusal_NullPlan_IsNull()
        {
            Assert.Null(SelfPurgeRules.Refusal(null));
        }

        [Fact]
        public void Refusal_PlanWithNoWork_IsNull()
        {
            Assert.Null(SelfPurgeRules.Refusal(new PurgePlan()));

            PurgePlan keepsAll = new PurgePlan();
            keepsAll.Kept.Add(Copy(B127, Zip127));
            Assert.Null(SelfPurgeRules.Refusal(keepsAll));
        }

        [Fact]
        public void Refusal_PlanWithKeptCopies_IsNull()
        {
            PurgePlan plan = new PurgePlan();
            plan.Kept.Add(Copy(B127, Zip127));
            plan.Purge.Add(Copy(B126, Folder126));

            Assert.Null(SelfPurgeRules.Refusal(plan));
        }

        [Fact]
        public void Refusal_WorkButNothingKept_IsNotNull()
        {
            PurgePlan plan = new PurgePlan();
            plan.Purge.Add(Copy(B127, Zip127));
            plan.Purge.Add(Copy(B126, Folder126));

            Assert.NotNull(SelfPurgeRules.Refusal(plan));
        }
    }
}
