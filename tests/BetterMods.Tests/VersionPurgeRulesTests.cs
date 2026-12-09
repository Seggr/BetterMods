using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Profiles;
using Xunit;

namespace BetterMods.Tests
{
    public class VersionPurgeRulesTests
    {
        private const string Id = "carryon";
        private const string K3 = "carryon@3.0.0";
        private const string K2 = "carryon@2.0.0";
        private const string K1 = "carryon@1.0.0";

        // ---------------------------------------------------------------- helpers

        private static PurgeCopy Copy(string key, bool primary = true, bool inModsFolder = true, bool blocked = false, string path = null)
        {
            string version = key.Substring(key.IndexOf('@') + 1);
            return new PurgeCopy
            {
                Key = key,
                Version = version,
                Path = path ?? (inModsFolder ? @"C:\Data\Mods\" : @"D:\Extra\") + "carryon_" + version + (primary ? "" : "_copy") + ".zip",
                Primary = primary,
                InModsFolder = inModsFolder,
                Blocked = blocked
            };
        }

        private static PurgeCopy Outside(string key, bool primary = true) => Copy(key, primary, inModsFolder: false);

        private static HashSet<string> Set(params string[] keys) => new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);

        private static List<PurgeCopy> ThreeVersions() => new List<PurgeCopy> { Copy(K3), Copy(K2), Copy(K1) };

        private static PurgeReference Profile(params string[] disabled) => new PurgeReference { DisabledMods = disabled };

        private static HashSet<string> Used(
            IReadOnlyList<PurgeCopy> copies,
            IEnumerable<PurgeReference> references = null,
            IEnumerable<IEnumerable<string>> savegames = null,
            string resident = null,
            string selected = null)
        {
            return VersionPurgeRules.UsedKeys(Id, copies, references, savegames, resident, selected);
        }

        private static string[] Keys(IEnumerable<PurgeCopy> copies) => copies.Select(c => c.Key).ToArray();

        // ---------------------------------------------------------------- resolution per profile

        [Fact]
        public void ResolveKey_NothingDisabled_IsNewest()
        {
            Assert.Equal(K3, VersionPurgeRules.ResolveKey(Id, new[] { K3, K2, K1 }, null, Array.Empty<string>(), null));
        }

        [Fact]
        public void ResolveKey_NewestDisabled_IsNextEnabled()
        {
            Assert.Equal(K2, VersionPurgeRules.ResolveKey(Id, new[] { K3, K2, K1 }, null, new[] { K3 }, null));
        }

        [Fact]
        public void ResolveKey_DisabledEntriesMatchCaseInsensitively()
        {
            Assert.Equal(K1, VersionPurgeRules.ResolveKey(Id, new[] { K3, K2, K1 }, null, new[] { "CarryOn@3.0.0", " carryon@2.0.0 " }, null));
        }

        [Fact]
        public void ResolveKey_SkipsBlocked()
        {
            Assert.Equal(K2, VersionPurgeRules.ResolveKey(Id, new[] { K3, K2, K1 }, new[] { true, false, false }, Array.Empty<string>(), null));
        }

        [Fact]
        public void ResolveKey_BareIdMeansAllOff_UsesNewestUnblocked()
        {
            // Every copy off: the version switching it on would use.
            Assert.Equal(K2, VersionPurgeRules.ResolveKey(Id, new[] { K3, K2, K1 }, new[] { true, false, false }, new[] { Id }, null));
        }

        [Fact]
        public void ResolveKey_BareIdWithRemembered_UsesRemembered()
        {
            Assert.Equal(K1, VersionPurgeRules.ResolveKey(Id, new[] { K3, K2, K1 }, null, new[] { Id, K3, K2, K1 }, K1));
        }

        [Fact]
        public void ResolveKey_RememberedNotInstalled_FallsBackToNewest()
        {
            Assert.Equal(K3, VersionPurgeRules.ResolveKey(Id, new[] { K3, K2, K1 }, null, new[] { Id }, "carryon@0.5.0"));
        }

        [Fact]
        public void ResolveKey_RememberedIgnoredWhileOn()
        {
            Assert.Equal(K3, VersionPurgeRules.ResolveKey(Id, new[] { K3, K2, K1 }, null, Array.Empty<string>(), K1));
        }

        [Fact]
        public void ResolveKey_EveryVersionListed_IsOff()
        {
            Assert.Equal(K3, VersionPurgeRules.ResolveKey(Id, new[] { K3, K2, K1 }, null, new[] { K3, K2, K1 }, null));
        }

        [Fact]
        public void ResolveKey_AllBlocked_IsNewest()
        {
            Assert.Equal(K3, VersionPurgeRules.ResolveKey(Id, new[] { K3, K2, K1 }, new[] { true, true, true }, null, null));
        }

        [Fact]
        public void ResolveKey_NothingInstalled_IsNull()
        {
            Assert.Null(VersionPurgeRules.ResolveKey(Id, Array.Empty<string>(), null, null, null));
            Assert.Null(VersionPurgeRules.ResolveKey(Id, null, null, null, null));
        }

        // A migrated profile: the bare id replaced by every installed key (BareIdRules.ReplaceBareIds),
        // so no bare id is left. It must resolve exactly as the bare-id profile it came from.
        [Theory]
        [InlineData("fff", null, K3)]
        [InlineData("fff", K1, K1)]
        [InlineData("fff", "CARRYON@2.0.0", K2)]
        [InlineData("fff", "carryon@0.5.0", K3)]
        [InlineData("tff", null, K2)]
        [InlineData("tff", K3, K3)]
        [InlineData("tff", "carryon@0.5.0", K2)]
        [InlineData("ttf", null, K1)]
        [InlineData("ttt", null, K3)]
        [InlineData("ttt", K2, K2)]
        public void ResolveKey_MigratedProfile_EveryKeyListed_ResolvesAsTheBareId(string blockedPattern, string remembered, string expected)
        {
            string[] keys = { K3, K2, K1 };
            bool[] blocked = blockedPattern.Select(c => c == 't').ToArray();

            string bare = VersionPurgeRules.ResolveKey(Id, keys, blocked, new[] { Id }, remembered);
            string migrated = VersionPurgeRules.ResolveKey(Id, keys, blocked, new[] { K3, K2, K1 }, remembered);
            string migratedOtherOrderAndCase = VersionPurgeRules.ResolveKey(
                Id, keys, blocked, new[] { "othermod@1.0.0", " CarryOn@1.0.0 ", "carryon@3.0.0", "CARRYON@2.0.0" }, remembered);

            Assert.Equal(expected, bare);
            Assert.Equal(bare, migrated);
            Assert.Equal(bare, migratedOtherOrderAndCase);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(K1)]
        [InlineData("carryon@0.5.0")]
        public void UsedKeys_MigratedProfile_KeepsWhatTheBareIdProfileKeeps(string remembered)
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(K3, blocked: true), Copy(K2), Copy(K1) };
            PurgeReference bare = new PurgeReference { DisabledMods = new[] { Id }, RememberedKey = remembered };
            PurgeReference migrated = new PurgeReference { DisabledMods = new[] { K3, K2, K1 }, RememberedKey = remembered };

            HashSet<string> fromBare = Used(copies, new[] { bare });
            HashSet<string> fromMigrated = Used(copies, new[] { migrated });

            Assert.Single(fromMigrated);
            Assert.Equal(fromBare.OrderBy(k => k), fromMigrated.OrderBy(k => k));
            Assert.Equal(remembered == K1 ? K1 : K2, fromMigrated.Single());
        }

        [Fact]
        public void UsedKeys_EachProfileResolvedOnItsOwn()
        {
            HashSet<string> used = Used(ThreeVersions(), new[] { Profile(), Profile(K3, K2) });
            Assert.Equal(new[] { K1, K3 }, used.OrderBy(k => k).ToArray());
        }

        [Fact]
        public void UsedKeys_OtherDisabledModsDoNotMatter()
        {
            HashSet<string> used = Used(ThreeVersions(), new[] { Profile("othermod@1.0.0", "othermod") });
            Assert.Equal(new[] { K3 }, used.ToArray());
        }

        [Fact]
        public void UsedKeys_BareIdProfile_KeepsWhatSwitchingOnWouldUse()
        {
            HashSet<string> used = Used(ThreeVersions(), new[] { Profile(Id) });
            Assert.Equal(new[] { K3 }, used.ToArray());
        }

        [Fact]
        public void UsedKeys_OtherVersionProfiles_AreJustMoreReferences()
        {
            // A 1.21 profile on the same data folder pinned to the oldest version.
            PurgeReference thisClient = Profile();
            PurgeReference otherClient = Profile(K3, K2);
            HashSet<string> used = Used(ThreeVersions(), new[] { thisClient, otherClient });
            Assert.Contains(K1, used);
            Assert.DoesNotContain(K2, used);
        }

        [Fact]
        public void UsedKeys_LiveSettings_AreAReference()
        {
            PurgeReference live = Profile(K3);
            HashSet<string> used = Used(ThreeVersions(), new[] { Profile(), live });
            Assert.Equal(new[] { K2, K3 }, used.OrderBy(k => k).ToArray());
        }

        [Fact]
        public void UsedKeys_SavegameModLists()
        {
            HashSet<string> used = Used(ThreeVersions(), savegames: new[] { new[] { "othermod@1.0.0", "CARRYON@1.0.0" }, null });
            Assert.Equal(new[] { K1 }, used.ToArray());
        }

        [Fact]
        public void UsedKeys_SavegameVersionNotInstalled_IsIgnored()
        {
            HashSet<string> used = Used(ThreeVersions(), savegames: new[] { new[] { "carryon@0.9.0" } });
            Assert.Empty(used);
        }

        [Fact]
        public void UsedKeys_Resident()
        {
            HashSet<string> used = Used(ThreeVersions(), resident: "2.0.0");
            Assert.Equal(new[] { K2 }, used.ToArray());
        }

        [Fact]
        public void UsedKeys_Selected()
        {
            HashSet<string> used = Used(ThreeVersions(), selected: K1);
            Assert.Equal(new[] { K1 }, used.ToArray());
        }

        [Fact]
        public void UsedKeys_NoCopies_IsEmpty()
        {
            Assert.Empty(Used(new List<PurgeCopy>(), new[] { Profile() }, selected: K1));
            Assert.Empty(VersionPurgeRules.UsedKeys(Id, null, null, null, null, null));
        }

        [Fact]
        public void UsedKeys_BlockedNewest_ProfileUsesNextOne()
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(K3, blocked: true), Copy(K2), Copy(K1) };
            Assert.Equal(new[] { K2 }, Used(copies, new[] { Profile() }).ToArray());
        }

        [Fact]
        public void UsedKeys_OutsideOnlyKeys_IgnoredFromSavegameResidentAndSelected()
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Outside(K3), Copy(K2), Copy(K1) };

            Assert.Empty(Used(copies, savegames: new[] { new[] { K3 } }));
            Assert.Empty(Used(copies, resident: "3.0.0"));
            Assert.Empty(Used(copies, selected: K3));
            Assert.Empty(Used(copies, savegames: new[] { new[] { K3 } }, resident: "3.0.0", selected: K3));
        }

        [Fact]
        public void UsedKeys_EverythingOnProfile_NewestOutsideOnly_ResolvesToNewestInModsFolder()
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Outside(K3), Copy(K2), Copy(K1) };
            Assert.Equal(new[] { K2 }, Used(copies, new[] { Profile() }).ToArray());
        }

        [Fact]
        public void UsedKeys_KeyWithACopyInsideAndOutside_Counts()
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Outside(K3), Copy(K3, primary: false), Copy(K1) };
            Assert.Equal(new[] { K3 }, Used(copies, selected: K3).ToArray());
        }

        // ---------------------------------------------------------------- plan

        [Fact]
        public void Plan_UnusedVersionsGo_UsedStay()
        {
            PurgePlan plan = VersionPurgeRules.Plan(ThreeVersions(), new HashSet<string>(new[] { K3 }, StringComparer.OrdinalIgnoreCase));
            Assert.Equal(new[] { K2, K1 }, Keys(plan.Purge));
            Assert.Equal(new[] { K3 }, Keys(plan.Kept));
            Assert.True(plan.HasWork);
        }

        [Fact]
        public void Plan_EverythingUsed_NoWork()
        {
            PurgePlan plan = VersionPurgeRules.Plan(ThreeVersions(), new HashSet<string>(new[] { K1, K2, K3 }));
            Assert.False(plan.HasWork);
            Assert.Equal(3, plan.Kept.Count);
        }

        [Fact]
        public void Plan_SingleVersion_NeverPurged()
        {
            PurgePlan plan = VersionPurgeRules.Plan(new List<PurgeCopy> { Copy(K1) }, new HashSet<string>());
            Assert.False(plan.HasWork);
            Assert.Equal(new[] { K1 }, Keys(plan.Kept));
        }

        [Fact]
        public void Plan_NothingUsed_NewestStays()
        {
            PurgePlan plan = VersionPurgeRules.Plan(ThreeVersions(), new HashSet<string>());
            Assert.Equal(new[] { K3 }, Keys(plan.Kept));
            Assert.Equal(new[] { K2, K1 }, Keys(plan.Purge));
        }

        [Fact]
        public void Plan_NothingUsed_OutsideCopyIgnored_InFolderCopyIsTheLastOneAndStays()
        {
            PurgeCopy outside = Outside(K2);
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(K3), outside };
            PurgePlan plan = VersionPurgeRules.Plan(copies, new HashSet<string>());

            Assert.Equal(new[] { K3 }, Keys(plan.Kept));
            Assert.Empty(plan.Purge);
            Assert.False(plan.HasWork);
            Assert.DoesNotContain(outside, plan.Kept);
            Assert.DoesNotContain(outside, plan.Purge);
        }

        [Fact]
        public void Plan_OnlyOutsideCopies_EmptyPlan()
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Outside(K3), Outside(K2), Outside(K1, primary: false) };

            PurgePlan unused = VersionPurgeRules.Plan(copies, new HashSet<string>());
            Assert.Empty(unused.Kept);
            Assert.Empty(unused.Purge);
            Assert.False(unused.HasWork);

            PurgePlan used = VersionPurgeRules.Plan(copies, Set(K3));
            Assert.Empty(used.Kept);
            Assert.Empty(used.Purge);
            Assert.False(used.HasWork);
        }

        [Fact]
        public void Plan_NewestOutside_UsedThere_InFolderNewestIsKept()
        {
            // UsedKeys never returns an outside-only key; even if handed one, Plan ignores it.
            List<PurgeCopy> copies = new List<PurgeCopy> { Outside(K3), Copy(K2), Copy(K1) };
            PurgePlan plan = VersionPurgeRules.Plan(copies, Set(K3));

            Assert.Equal(new[] { K2 }, Keys(plan.Kept));
            Assert.Equal(new[] { K1 }, Keys(plan.Purge));
        }

        [Fact]
        public void EndToEnd_NewestOutside_EverythingOnProfile_KeepsK2_PurgesK1()
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Outside(K3), Copy(K2), Copy(K1) };
            HashSet<string> used = VersionPurgeRules.UsedKeys(Id, copies, new[] { Profile() }, new[] { new[] { K3 } }, "3.0.0", K3);
            PurgePlan plan = VersionPurgeRules.Plan(copies, used);

            Assert.Equal(new[] { K2 }, Keys(plan.Kept));
            Assert.Equal(new[] { K1 }, Keys(plan.Purge));
        }

        [Fact]
        public void Plan_DuplicateOfUsedVersion_ExtraCopyGoes_PrimaryStays()
        {
            PurgeCopy primary = Copy(K3);
            PurgeCopy duplicate = Copy(K3, primary: false);
            PurgePlan plan = VersionPurgeRules.Plan(new List<PurgeCopy> { primary, duplicate, Copy(K1) }, new HashSet<string>(new[] { K3 }));

            Assert.Same(primary, Assert.Single(plan.Kept));
            Assert.Contains(duplicate, plan.Purge);
            Assert.Equal(new[] { K3, K1 }, Keys(plan.Purge));
        }

        [Fact]
        public void Plan_DuplicateOfUsedVersion_OutsideCopyIgnored_PrimaryIsTheKeeper()
        {
            PurgeCopy primary = Copy(K3);
            PurgeCopy outside = Copy(K3, primary: false, inModsFolder: false, path: @"D:\Extra\carryon.zip");
            PurgePlan plan = VersionPurgeRules.Plan(new List<PurgeCopy> { primary, outside }, Set(K3));

            Assert.Same(primary, Assert.Single(plan.Kept));
            Assert.Empty(plan.Purge);
            Assert.False(plan.HasWork);
            Assert.DoesNotContain(outside, plan.Kept);
        }

        [Fact]
        public void Plan_PrimaryOutside_DuplicateInside_Used_InsideDuplicateIsTheKeeper()
        {
            PurgeCopy outside = Outside(K3);
            PurgeCopy inside = Copy(K3, primary: false);
            List<PurgeCopy> copies = new List<PurgeCopy> { outside, inside, Copy(K1) };
            PurgePlan plan = VersionPurgeRules.Plan(copies, Set(K3));

            Assert.Same(inside, Assert.Single(plan.Kept));
            Assert.Equal(new[] { K1 }, Keys(plan.Purge));
            Assert.DoesNotContain(outside, plan.Purge);
        }

        [Fact]
        public void Plan_DuplicatesOfUnusedVersion_AllGo()
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(K3), Copy(K1), Copy(K1, primary: false) };
            PurgePlan plan = VersionPurgeRules.Plan(copies, new HashSet<string>(new[] { K3 }));
            Assert.Equal(new[] { K1, K1 }, Keys(plan.Purge));
        }

        [Fact]
        public void Plan_OnlyDuplicatesOfOneVersion_NothingUsed_OneStays()
        {
            PurgeCopy primary = Copy(K1);
            PurgeCopy duplicate = Copy(K1, primary: false);
            PurgePlan plan = VersionPurgeRules.Plan(new List<PurgeCopy> { primary, duplicate }, new HashSet<string>());

            Assert.Same(primary, Assert.Single(plan.Kept));
            Assert.Same(duplicate, Assert.Single(plan.Purge));
        }

        [Fact]
        public void Plan_UnusedOutsideCopy_IsIgnored()
        {
            PurgeCopy outside = Outside(K2);
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(K3), outside, Copy(K1) };
            PurgePlan plan = VersionPurgeRules.Plan(copies, Set(K3));

            Assert.Equal(new[] { K1 }, Keys(plan.Purge));
            Assert.Equal(new[] { K3 }, Keys(plan.Kept));
            Assert.DoesNotContain(K2, Keys(plan.Purge));
            Assert.DoesNotContain(K2, Keys(plan.Kept));
        }

        [Fact]
        public void Plan_Empty()
        {
            Assert.False(VersionPurgeRules.Plan(null, null).HasWork);
            Assert.False(VersionPurgeRules.Plan(new List<PurgeCopy>(), new HashSet<string>()).HasWork);
        }

        [Fact]
        public void EndToEnd_ProfilesSavegameResidentSelected()
        {
            List<PurgeCopy> copies = new List<PurgeCopy>
            {
                Copy("carryon@5.0.0"), Copy("carryon@4.0.0"), Copy(K3), Copy(K2), Copy(K1)
            };

            HashSet<string> used = VersionPurgeRules.UsedKeys(
                Id,
                copies,
                new[] { Profile(), Profile("carryon@5.0.0") },
                new[] { new[] { K3 } },
                "2.0.0",
                "carryon@5.0.0");

            PurgePlan plan = VersionPurgeRules.Plan(copies, used);
            Assert.Equal(new[] { K1 }, Keys(plan.Purge));
            Assert.Equal(new[] { "carryon@5.0.0", "carryon@4.0.0", K3, K2 }, Keys(plan.Kept));
        }

        // ---------------------------------------------------------------- exclusions and locations

        [Fact]
        public void Exclusion_Ordinary_IsNull()
        {
            Assert.Null(VersionPurgeRules.Exclusion(Id, coreMod: false, earlyLoaded: false));
        }

        [Theory]
        [InlineData("game")]
        [InlineData("creative")]
        [InlineData("survival")]
        public void Exclusion_Bundled(string modId)
        {
            Assert.NotNull(VersionPurgeRules.Exclusion(modId, false, false));
        }

        [Fact]
        public void Exclusion_Core_Shared_EarlyLoaded_NoId()
        {
            Assert.NotNull(VersionPurgeRules.Exclusion(Id, coreMod: true, earlyLoaded: false));
            Assert.NotNull(VersionPurgeRules.Exclusion("bettermods", false, false));
            Assert.NotNull(VersionPurgeRules.Exclusion("BetterMods", false, false));
            Assert.NotNull(VersionPurgeRules.Exclusion(Id, coreMod: false, earlyLoaded: true));
            Assert.NotNull(VersionPurgeRules.Exclusion(" ", false, false));
            Assert.NotNull(VersionPurgeRules.Exclusion(null, false, false));
        }

        [Fact]
        public void IsDeletableLocation_InsideMods()
        {
            Assert.True(VersionPurgeRules.IsDeletableLocation(@"C:\Data\Mods\a.zip", @"C:\Data\Mods", @"C:\Games\VS"));
            Assert.True(VersionPurgeRules.IsDeletableLocation(@"C:\Data\Mods\sub\folder", @"C:\Data\Mods\", @"C:\Games\VS"));
            Assert.True(VersionPurgeRules.IsDeletableLocation(@"c:\data\mods\A.ZIP", @"C:\Data\Mods", null));
        }

        [Fact]
        public void IsDeletableLocation_ModsFolderItself_No()
        {
            Assert.False(VersionPurgeRules.IsDeletableLocation(@"C:\Data\Mods", @"C:\Data\Mods", @"C:\Games\VS"));
            Assert.False(VersionPurgeRules.IsDeletableLocation(@"C:\Data\Mods\", @"C:\Data\Mods", @"C:\Games\VS"));
        }

        [Fact]
        public void IsDeletableLocation_Outside_No()
        {
            // --addModPath, a sibling with the same prefix, the game install.
            Assert.False(VersionPurgeRules.IsDeletableLocation(@"D:\Extra\a.zip", @"C:\Data\Mods", @"C:\Games\VS"));
            Assert.False(VersionPurgeRules.IsDeletableLocation(@"C:\Data\ModsOld\a.zip", @"C:\Data\Mods", @"C:\Games\VS"));
            Assert.False(VersionPurgeRules.IsDeletableLocation(@"C:\Data\Mods\..\a.zip", @"C:\Data\Mods", @"C:\Games\VS"));
        }

        [Fact]
        public void IsDeletableLocation_ModsInsideGameInstall_No()
        {
            Assert.False(VersionPurgeRules.IsDeletableLocation(@"C:\Games\VS\Mods\a.zip", @"C:\Games\VS\Mods", @"C:\Games\VS"));
        }

        [Fact]
        public void IsDeletableLocation_Blank_No()
        {
            Assert.False(VersionPurgeRules.IsDeletableLocation(null, @"C:\Data\Mods", null));
            Assert.False(VersionPurgeRules.IsDeletableLocation(@"C:\Data\Mods\a.zip", null, null));
            Assert.False(VersionPurgeRules.IsDeletableLocation(" ", " ", null));
        }

        // ---------------------------------------------------------------- texts

        [Fact]
        public void FileName_FileAndFolder()
        {
            Assert.Equal("a.zip", VersionPurgeRules.FileName(@"C:\Data\Mods\a.zip"));
            Assert.Equal("folder", VersionPurgeRules.FileName(@"C:\Data\Mods\folder\"));
            Assert.Equal("?", VersionPurgeRules.FileName(null));
        }

        [Fact]
        public void VersionCount_DistinctKeys()
        {
            Assert.Equal(2, VersionPurgeRules.VersionCount(new[] { Copy(K1), Copy(K1, primary: false), Copy(K2) }));
            Assert.Equal(0, VersionPurgeRules.VersionCount(null));
        }

        [Fact]
        public void ConfirmBody_ListsWhatGoesAndWhere()
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(K3), Copy(K3, primary: false), Copy(K2, inModsFolder: false, path: @"D:\Extra\carryon_2.zip"), Copy(K1) };
            PurgePlan plan = VersionPurgeRules.Plan(copies, Set(K3));

            string recycle = VersionPurgeRules.ConfirmBody("Carry On", plan, recycle: true);
            Assert.Contains("carryon_1.0.0.zip", recycle);
            Assert.Contains("3.0.0 (extra copy): carryon_3.0.0_copy.zip", recycle);
            Assert.Contains("Recycle Bin", recycle);
            Assert.Contains("Kept: 3.0.0", recycle);
            Assert.DoesNotContain(@"D:\Extra", recycle);
            Assert.DoesNotContain("carryon_2.zip", recycle);
            Assert.DoesNotContain("2.0.0", recycle);
            Assert.DoesNotContain("Left alone", recycle);
            Assert.DoesNotContain("cannot be undone", recycle);

            string permanent = VersionPurgeRules.ConfirmBody("Carry On", plan, recycle: false);
            Assert.Contains("cannot be undone", permanent);
            Assert.DoesNotContain("Recycle Bin", permanent);
        }

        [Fact]
        public void ConfirmBody_IsAscii()
        {
            PurgePlan plan = VersionPurgeRules.Plan(new List<PurgeCopy> { Copy(K3), Copy(K1, path: @"C:\Data\Mods\caf\u00e9.zip") }, new HashSet<string>(new[] { K3 }));
            string body = VersionPurgeRules.ConfirmBody("Caf\u00e9 \u2603", plan, recycle: true) + VersionPurgeRules.ConfirmTitle("\u2603");
            Assert.All(body, c => Assert.True(c == '\n' || (c >= 0x20 && c < 0x7f), "non-ASCII " + (int)c));
        }

        [Fact]
        public void PermanentFallbackBody_SaysSo()
        {
            string body = VersionPurgeRules.PermanentFallbackBody("Carry On", new[] { Copy(K1) });
            Assert.Contains("carryon_1.0.0.zip", body);
            Assert.Contains("cannot be undone", body);
        }

        [Fact]
        public void SummaryText_Variants()
        {
            Assert.Equal("Purged 2 versions of Carry On", VersionPurgeRules.SummaryText("Carry On", 2, 0, 0, 0));
            Assert.Equal("Purged 1 version and 1 extra copy of Carry On; 1 in use - restart and retry",
                VersionPurgeRules.SummaryText("Carry On", 1, 1, 1, 0));
            Assert.Equal("Purged 2 extra copies of Carry On", VersionPurgeRules.SummaryText("Carry On", 0, 2, 0, 0));
            Assert.Equal("Purged nothing of Carry On; 2 in use - restart and retry; 1 copy could not be removed (see the log)",
                VersionPurgeRules.SummaryText("Carry On", 0, 0, 2, 1));
            Assert.Equal("Purged 1 version of this mod", VersionPurgeRules.SummaryText(null, 1, 0, 0, 0));
        }

        [Fact]
        public void NothingToPurgeText()
        {
            Assert.Equal("No unused versions of Carry On", VersionPurgeRules.NothingToPurgeText("Carry On"));
            Assert.Equal("No unused versions of this mod", VersionPurgeRules.NothingToPurgeText(null));
        }

        [Fact]
        public void MessageTitle_NotEmpty()
        {
            Assert.False(string.IsNullOrWhiteSpace(VersionPurgeRules.MessageTitle));
        }

        [Fact]
        public void NothingToPurgeBody_OneVersion_NeverRemovesTheLast()
        {
            Assert.Equal(
                "No unused versions of Carry On.\n\nOnly one version is installed, and BetterMods never removes the last one.",
                VersionPurgeRules.NothingToPurgeBody("Carry On", 1));
        }

        [Theory]
        [InlineData(2)]
        [InlineData(5)]
        public void NothingToPurgeBody_SeveralUsed_SaysEachIsUsed(int kept)
        {
            string body = VersionPurgeRules.NothingToPurgeBody("Carry On", kept);

            Assert.StartsWith("No unused versions of Carry On.\n\n", body);
            Assert.Contains("Each of its " + kept + " installed versions is still used", body);
            Assert.DoesNotContain("Only one version", body);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void NothingToPurgeBody_NoneKept_NothingInTheModsFolder(int kept)
        {
            Assert.Equal(
                "No unused versions of Carry On.\n\nNo version of it is installed in the Mods folder.",
                VersionPurgeRules.NothingToPurgeBody("Carry On", kept));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(3)]
        public void NothingToPurgeBody_StartsWithTheStatusLine(int kept)
        {
            Assert.StartsWith(VersionPurgeRules.NothingToPurgeText("Carry On") + ".",
                VersionPurgeRules.NothingToPurgeBody("Carry On", kept));
        }

        [Theory]
        [InlineData("Carry On", 0)]
        [InlineData("Carry On", 1)]
        [InlineData("Carry On", 4)]
        [InlineData("Café — über 中文", 1)]
        [InlineData("Café — über 中文", 3)]
        [InlineData(null, 2)]
        public void NothingToPurgeBody_IsAscii(string name, int kept)
        {
            string body = VersionPurgeRules.NothingToPurgeBody(name, kept);

            Assert.All(body, c => Assert.True(c < 128, "non-ASCII char U+" + ((int)c).ToString("X4")));
        }

        // ---------------------------------------------------------------- toasts

        [Theory]
        [InlineData(1, 3, "Purge: 1 of 3 copies could not be removed")]
        [InlineData(3, 3, "Purge: 3 of 3 copies could not be removed")]
        [InlineData(5, 3, "Purge: 3 of 3 copies could not be removed")]
        [InlineData(-1, 3, "Purge: 0 of 3 copies could not be removed")]
        [InlineData(1, 1, "Purge: 1 of 1 copy could not be removed")]
        [InlineData(2, 0, "Purge: 2 copies could not be removed")]
        [InlineData(1, 0, "Purge: 1 copy could not be removed")]
        [InlineData(1, -4, "Purge: 1 copy could not be removed")]
        [InlineData(-2, 0, "Purge: 0 copies could not be removed")]
        public void ProblemToastText_Cases(int notRemoved, int total, string expected)
        {
            Assert.Equal(expected, VersionPurgeRules.ProblemToastText(notRemoved, total));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void FailedToastText_NoName_ThisMod(string name)
        {
            Assert.Equal("Purge of this mod failed", VersionPurgeRules.FailedToastText(name));
        }

        [Fact]
        public void FailedToastText_Name()
        {
            Assert.Equal("Purge of Carry On failed", VersionPurgeRules.FailedToastText("Carry On"));
        }

        [Theory]
        [InlineData(-1, "No version of it is installed in the Mods folder.")]
        [InlineData(0, "No version of it is installed in the Mods folder.")]
        [InlineData(1, "Only one version is installed, and BetterMods never removes the last one.")]
        [InlineData(3, "Each of its 3 installed versions is still used: by a profile, the game's own mod settings, "
                       + "a savegame, the copy this session loaded or the version the list shows.")]
        public void NothingToPurgeReason_Cases(int kept, string expected)
        {
            Assert.Equal(expected, VersionPurgeRules.NothingToPurgeReason(kept));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(4)]
        public void NothingToPurgeReason_IsTheBodysSecondParagraph(int kept)
        {
            Assert.EndsWith("\n\n" + VersionPurgeRules.NothingToPurgeReason(kept), VersionPurgeRules.NothingToPurgeBody("Carry On", kept));
        }
    }
}
