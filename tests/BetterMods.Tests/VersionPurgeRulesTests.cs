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
            string resident = null,
            string selected = null,
            bool shownOn = true)
        {
            return VersionPurgeRules.UsedKeys(Id, copies, references, resident, selected, null, shownOn);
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

        [Fact]
        public void UsedKeys_MigratedProfile_KeepsWhatTheBareIdProfileKeeps_Nothing()
        {
            // Both forms mean "mod off"; a reference with the mod off uses nothing, so both keep nothing.
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(K3, blocked: true), Copy(K2), Copy(K1) };
            PurgeReference bare = Profile(Id);
            PurgeReference migrated = Profile(K3, K2, K1);

            HashSet<string> fromBare = Used(copies, new[] { bare }, resident: "2.0.0", selected: K1);
            HashSet<string> fromMigrated = Used(copies, new[] { migrated }, resident: "2.0.0", selected: K1);

            Assert.Empty(fromBare);
            Assert.Empty(fromMigrated);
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
        public void UsedKeys_BareIdProfile_KeepsNothing()
        {
            HashSet<string> used = Used(ThreeVersions(), new[] { Profile(Id) });
            Assert.Empty(used);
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
        public void UsedKeys_AWorldsListKeepsNothing_AVersionOnlyAWorldListsIsPurged()
        {
            // A world recorded CARRYON@1.0.0; savegames are no longer an input, so nothing keeps 1.0.0 -
            // the world is offered it back when it starts (WorldRestoreRules).
            HashSet<string> used = Used(ThreeVersions(), new[] { Profile() });
            Assert.Equal(new[] { K3 }, used.ToArray());

            PurgePlan plan = VersionPurgeRules.Plan(ThreeVersions(), used);
            Assert.Contains(K1, Keys(plan.Purge));
            Assert.Equal(new[] { K3 }, Keys(plan.Kept));
        }

        [Fact]
        public void UsedKeys_OnlyAWorldListsAnything_NothingIsUsed_EveryCopyGoes()
        {
            // No reference at all: the mod is unused. Every version a world might name goes, and so
            // does the newest - there is no "last copy" rule.
            HashSet<string> used = Used(ThreeVersions());
            Assert.Empty(used);

            PurgePlan plan = VersionPurgeRules.Plan(ThreeVersions(), used);
            Assert.Equal(new[] { K3, K2, K1 }, Keys(plan.Purge));
            Assert.Empty(plan.Kept);
            Assert.True(plan.RemovesEveryCopy);
        }

        [Fact]
        public void UsedKeys_Resident()
        {
            // On somewhere (resolves to K3): the loaded version is kept too.
            HashSet<string> used = Used(ThreeVersions(), new[] { Profile() }, resident: "2.0.0");
            Assert.Equal(new[] { K2, K3 }, used.OrderBy(k => k).ToArray());
        }

        [Fact]
        public void UsedKeys_Resident_IgnoredWhenTheModIsUnused()
        {
            Assert.Empty(Used(ThreeVersions(), resident: "2.0.0"));
            Assert.Empty(Used(ThreeVersions(), new[] { Profile(Id) }, resident: "2.0.0"));
        }

        [Fact]
        public void UsedKeys_Selected()
        {
            HashSet<string> used = Used(ThreeVersions(), new[] { Profile() }, selected: K1);
            Assert.Equal(new[] { K1, K3 }, used.OrderBy(k => k).ToArray());
        }

        [Fact]
        public void UsedKeys_Selected_IgnoredWhenTheModIsUnused()
        {
            Assert.Empty(Used(ThreeVersions(), selected: K1));
            Assert.Empty(Used(ThreeVersions(), new[] { Profile(K3, K2, K1) }, selected: K1));
        }

        // ---------------------------------------------------------------- UsedKeys: on / off everywhere

        [Fact]
        public void UsedKeys_AllReferencesOff_WithResidentAndSelected_EmptySetAndReasons()
        {
            PurgeReference[] references = { Labelled("profile 'A'", Id), Labelled("profile 'B'", K3, K2, K1), Labelled("the game's mod settings", Id) };
            Dictionary<string, List<string>> reasons = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            HashSet<string> used = VersionPurgeRules.UsedKeys(Id, ThreeVersions(), references, "2.0.0", K1, reasons);

            Assert.Empty(used);
            Assert.Empty(reasons);
        }

        [Fact]
        public void UsedKeys_NoReferences_Empty()
        {
            Assert.Empty(Used(ThreeVersions(), null, resident: "3.0.0", selected: K3));
            Assert.Empty(Used(ThreeVersions(), Array.Empty<PurgeReference>(), resident: "3.0.0", selected: K3));
            Assert.Empty(Used(ThreeVersions(), new PurgeReference[] { null, null }, resident: "3.0.0", selected: K3));
        }

        [Fact]
        public void UsedKeys_OneOnOthersOff_OnlyTheOnKey_PlusResident_PlusSelectedWhenShownOn()
        {
            // The on reference pins K2; the off ones would have resolved to K3 / K1 and add nothing.
            PurgeReference[] references = { Profile(Id), Profile(K3), Profile(K3, K2, K1) };

            Assert.Equal(new[] { K2 }, Used(ThreeVersions(), references).ToArray());
            Assert.Equal(new[] { K1, K2 }, Used(ThreeVersions(), references, resident: "1.0.0").OrderBy(k => k).ToArray());
            Assert.Equal(new[] { K2, K3 }, Used(ThreeVersions(), references, selected: K3, shownOn: true).OrderBy(k => k).ToArray());
            Assert.Equal(new[] { K1, K2, K3 }, Used(ThreeVersions(), references, resident: "1.0.0", selected: K3).OrderBy(k => k).ToArray());
        }

        [Fact]
        public void UsedKeys_ShownOff_NoSelected_ResidentStillCounts()
        {
            HashSet<string> used = Used(ThreeVersions(), new[] { Profile(K3) }, resident: "1.0.0", selected: K3, shownOn: false);

            Assert.Equal(new[] { K1, K2 }, used.OrderBy(k => k).ToArray());
        }

        [Fact]
        public void UsedKeys_ShownOn_DefaultsToTrue()
        {
            PurgeReference[] references = { Profile(K3) };

            HashSet<string> byDefault = VersionPurgeRules.UsedKeys(Id, ThreeVersions(), references, null, K1);
            HashSet<string> withReasonsByDefault = VersionPurgeRules.UsedKeys(Id, ThreeVersions(), references, null, K1, new Dictionary<string, List<string>>());

            Assert.Equal(new[] { K1, K2 }, byDefault.OrderBy(k => k).ToArray());
            Assert.Equal(byDefault.OrderBy(k => k), withReasonsByDefault.OrderBy(k => k));
            Assert.Equal(byDefault.OrderBy(k => k), Used(ThreeVersions(), references, selected: K1, shownOn: true).OrderBy(k => k));
        }

        [Fact]
        public void UsedKeys_EveryEnabledVersionBlocked_CountsAsOff()
        {
            // K3 is blocked; the profile disables K2 and K1, so nothing it enables can load: off.
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(K3, blocked: true), Copy(K2), Copy(K1) };
            PurgeReference blockedOnly = Profile(K2, K1);

            Assert.Empty(Used(copies, new[] { blockedOnly }, resident: "3.0.0", selected: K3));

            List<PurgeCopy> allBlocked = new List<PurgeCopy> { Copy(K3, blocked: true), Copy(K2, blocked: true), Copy(K1, blocked: true) };
            Assert.Empty(Used(allBlocked, new[] { Profile() }, resident: "2.0.0", selected: K2));

            // Next to a reference that has it on, the blocked-only one still adds nothing.
            Assert.Equal(new[] { K2 }, Used(copies, new[] { blockedOnly, Profile() }).ToArray());
        }

        [Fact]
        public void UsedKeys_Reasons_PlainLabelOnly_NoOffNote()
        {
            PurgeReference[] references = { Labelled("profile 'Main'"), Labelled("profile 'Off'", Id), Labelled("the game's mod settings", K3) };
            Dictionary<string, List<string>> reasons = Reasons(ThreeVersions(), references);

            Assert.Equal(new[] { "profile 'Main'" }, reasons[K3]);
            Assert.Equal(new[] { "the game's mod settings" }, reasons[K2]);
            Assert.False(reasons.ContainsKey(K1));
            Assert.DoesNotContain(reasons.Values.SelectMany(v => v), r => r.Contains("mod off") || r.Contains("profile 'Off'"));
        }

        [Fact]
        public void UsedKeys_NoCopies_IsEmpty()
        {
            Assert.Empty(Used(new List<PurgeCopy>(), new[] { Profile() }, selected: K1));
            Assert.Empty(VersionPurgeRules.UsedKeys(Id, null, null, null, null));
        }

        [Fact]
        public void UsedKeys_BlockedNewest_ProfileUsesNextOne()
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(K3, blocked: true), Copy(K2), Copy(K1) };
            Assert.Equal(new[] { K2 }, Used(copies, new[] { Profile() }).ToArray());
        }

        [Fact]
        public void UsedKeys_OutsideOnlyKeys_IgnoredFromResidentAndSelected()
        {
            // On in the profile (pinned to K1), so resident and selected would count - but K3 is outside only.
            List<PurgeCopy> copies = new List<PurgeCopy> { Outside(K3), Copy(K2), Copy(K1) };
            PurgeReference[] on = { Profile(K2) };

            Assert.Equal(new[] { K1 }, Used(copies, on, resident: "3.0.0").ToArray());
            Assert.Equal(new[] { K1 }, Used(copies, on, selected: K3).ToArray());
            Assert.Equal(new[] { K1 }, Used(copies, on, resident: "3.0.0", selected: K3).ToArray());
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
            Assert.Equal(new[] { K1, K3 }, Used(copies, new[] { Profile(K3) }, selected: K3).OrderBy(k => k).ToArray());
        }

        // ---------------------------------------------------------------- ResolveKey: switchedOff

        public static IEnumerable<object[]> SwitchedOffCases()
        {
            // disabled, remembered, expected key, expected switchedOff
            yield return new object[] { new[] { Id }, null, K3, true };
            yield return new object[] { new[] { Id }, K1, K1, true };
            yield return new object[] { new[] { "CarryOn" }, K2, K2, true };
            yield return new object[] { new[] { K3, K2, K1 }, null, K3, true };
            yield return new object[] { new[] { K3, K2, K1 }, K2, K2, true };
            yield return new object[] { new[] { "othermod@1.0.0", " CARRYON@1.0.0 ", K3, "carryon@2.0.0" }, K1, K1, true };
            yield return new object[] { Array.Empty<string>(), null, K3, false };
            yield return new object[] { Array.Empty<string>(), K1, K3, false };
            yield return new object[] { null, K1, K3, false };
            yield return new object[] { new[] { K3 }, K3, K2, false };
            yield return new object[] { new[] { K3, K2 }, null, K1, false };
            yield return new object[] { new[] { "othermod", "othermod@1.0.0" }, null, K3, false };
        }

        [Theory]
        [MemberData(nameof(SwitchedOffCases))]
        public void ResolveKey_SwitchedOff_TrueExactlyWhenTheModIsOff(string[] disabled, string remembered, string expectedKey, bool expectedOff)
        {
            string key = VersionPurgeRules.ResolveKey(Id, new[] { K3, K2, K1 }, null, disabled, remembered, out bool switchedOff);

            Assert.Equal(expectedKey, key);
            Assert.Equal(expectedOff, switchedOff);
            // The overload without the out parameter resolves the same key.
            Assert.Equal(key, VersionPurgeRules.ResolveKey(Id, new[] { K3, K2, K1 }, null, disabled, remembered));
        }

        [Fact]
        public void ResolveKey_SwitchedOff_NothingInstalled_IsFalseAndNull()
        {
            Assert.Null(VersionPurgeRules.ResolveKey(Id, Array.Empty<string>(), null, new[] { Id }, null, out bool switchedOff));
            Assert.False(switchedOff);

            Assert.Null(VersionPurgeRules.ResolveKey(Id, null, null, new[] { Id }, null, out switchedOff));
            Assert.False(switchedOff);
        }

        // ---------------------------------------------------------------- UsedKeys: reasons

        private static PurgeReference Labelled(string label, params string[] disabled) =>
            new PurgeReference { DisabledMods = disabled, Label = label };

        private static Dictionary<string, List<string>> Reasons(
            IReadOnlyList<PurgeCopy> copies,
            IEnumerable<PurgeReference> references = null,
            string resident = null,
            string selected = null,
            string modId = Id)
        {
            Dictionary<string, List<string>> reasons = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            VersionPurgeRules.UsedKeys(modId, copies, references, resident, selected, reasons);
            return reasons;
        }

        [Fact]
        public void Reasons_ReferenceOn_IsItsLabel()
        {
            Dictionary<string, List<string>> reasons = Reasons(ThreeVersions(), new[] { Labelled("profile 'Main'") });

            Assert.Equal(new[] { K3 }, reasons.Keys.ToArray());
            Assert.Equal(new[] { "profile 'Main'" }, reasons[K3]);
        }

        [Fact]
        public void Reasons_ReferenceOff_GivesNoReason()
        {
            Dictionary<string, List<string>> bare = Reasons(ThreeVersions(), new[] { Labelled("profile 'Main'", Id) });
            Dictionary<string, List<string>> keys = Reasons(ThreeVersions(), new[] { Labelled("the game's mod settings", K3, K2, K1) });

            Assert.Empty(bare);
            Assert.Empty(keys);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Reasons_BlankLabel_ReadsAProfile(string label)
        {
            Assert.Equal(new[] { "a profile" }, Reasons(ThreeVersions(), new[] { Labelled(label) })[K3]);
            Assert.Empty(Reasons(ThreeVersions(), new[] { Labelled(label, Id) }));
        }

        [Fact]
        public void Reasons_LabelIsTrimmed()
        {
            Assert.Equal(new[] { "profile 'Main'" }, Reasons(ThreeVersions(), new[] { Labelled("  profile 'Main'  ") })[K3]);
        }

        [Fact]
        public void Reasons_AWorldsListKeepsNothing_NoSavegameReason()
        {
            // Versions only worlds name (K2, K1) get no reason and no entry: nothing keeps them.
            Dictionary<string, List<string>> reasons = Reasons(ThreeVersions(), new[] { Labelled("profile 'Main'") });

            Assert.Equal(new[] { K3 }, reasons.Keys.ToArray());
            Assert.Equal(new[] { "profile 'Main'" }, reasons[K3]);
            Assert.DoesNotContain(reasons.Values.SelectMany(v => v), r => r.Contains("savegame"));
        }

        [Fact]
        public void Reasons_NothingButWorlds_NoReasonsAtAll()
        {
            Assert.Empty(Reasons(ThreeVersions()));
        }

        [Fact]
        public void Reasons_Resident_IsLoadedThisSession()
        {
            Assert.Equal(new[] { "loaded this session" }, Reasons(ThreeVersions(), new[] { Labelled("profile 'Main'") }, resident: " 2.0.0 ")[K2]);
        }

        [Fact]
        public void Reasons_Resident_NoneWhenTheModIsUnused()
        {
            Assert.Empty(Reasons(ThreeVersions(), resident: " 2.0.0 "));
            Assert.Empty(Reasons(ThreeVersions(), new[] { Labelled("profile 'Main'", Id) }, resident: " 2.0.0 "));
        }

        [Fact]
        public void Reasons_Selected_IsShownOnItsCard()
        {
            Assert.Equal(new[] { "shown on its card" }, Reasons(ThreeVersions(), new[] { Labelled("profile 'Main'") }, selected: "CARRYON@1.0.0")[K1]);
        }

        [Fact]
        public void Reasons_Selected_NoneWhenTheModIsUnusedOrShownOff()
        {
            Assert.Empty(Reasons(ThreeVersions(), selected: "CARRYON@1.0.0"));
            Assert.Empty(Reasons(ThreeVersions(), new[] { Labelled("profile 'Main'", Id) }, selected: "CARRYON@1.0.0"));

            Dictionary<string, List<string>> shownOff = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            VersionPurgeRules.UsedKeys(Id, ThreeVersions(), new[] { Labelled("profile 'Main'") }, null, "CARRYON@1.0.0", shownOff, shownOn: false);
            Assert.Equal(new[] { K3 }, shownOff.Keys.ToArray());
        }

        [Fact]
        public void Reasons_KeysUseTheInstalledSpelling()
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy("CarryOn@3.0.0"), Copy(K1) };
            Dictionary<string, List<string>> reasons = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            VersionPurgeRules.UsedKeys(Id, copies, new[] { Profile("carryon@3.0.0") }, " 3.0.0 ", "CARRYON@1.0.0", reasons);

            Assert.Equal(new[] { "CarryOn@3.0.0", K1 }, reasons.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        }

        [Fact]
        public void Reasons_EachReasonOnce_InTheOrderFound()
        {
            Dictionary<string, List<string>> reasons = Reasons(
                ThreeVersions(),
                new[] { Labelled("profile 'A'"), Labelled("profile 'A'"), Labelled("profile 'B'") },
                resident: "3.0.0",
                selected: K3);

            Assert.Equal(new[] { K3 }, reasons.Keys.ToArray());
            Assert.Equal(new[] { "profile 'A'", "profile 'B'", "loaded this session", "shown on its card" }, reasons[K3]);
        }

        [Fact]
        public void Reasons_OnlyForUsedKeys_AndTheSetIsUnchanged()
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Outside(K3), Copy(K2), Copy(K1) };
            PurgeReference[] references = { Labelled("profile 'Main'", K2) };

            Dictionary<string, List<string>> reasons = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> with = VersionPurgeRules.UsedKeys(Id, copies, references, "3.0.0", K3, reasons);
            HashSet<string> without = VersionPurgeRules.UsedKeys(Id, copies, references, "3.0.0", K3);

            Assert.Equal(new[] { K1 }, with.ToArray());
            Assert.Equal(with.OrderBy(k => k), without.OrderBy(k => k));
            Assert.Equal(new[] { K1 }, reasons.Keys.ToArray());
            Assert.Equal(new[] { "profile 'Main'" }, reasons[K1]);
        }

        // ---------------------------------------------------------------- teepee regression

        private const string Teepee = "teepee";
        private const string T137 = "teepee@1.3.7";
        private const string T121 = "teepee@1.2.1";
        private const string T1010 = "teepee@1.0.10";

        private static PurgeCopy TeepeeCopy(string key)
        {
            string version = key.Substring(key.IndexOf('@') + 1);
            return new PurgeCopy { Key = key, Version = version, Path = @"C:\Data\Mods\teepee_" + version + ".zip", InModsFolder = true };
        }

        private static List<PurgeCopy> TeepeeCopies() => new List<PurgeCopy> { TeepeeCopy(T137), TeepeeCopy(T121), TeepeeCopy(T1010) };

        /// <summary>
        /// The live reference as the mods screen builds it (ModsScreenProfileUi.Purge.cs PurgePlanFor): its
        /// disabled list and label only - no remembered version any more.
        /// </summary>
        private static PurgeReference LiveReference(IEnumerable<string> live) =>
            new PurgeReference { DisabledMods = live, Label = "the game's mod settings" };

        /// <summary>Teepee off everywhere: nothing used, every copy goes, the mod is uninstalled.</summary>
        private static void AssertTeepeeUninstalled(HashSet<string> used)
        {
            Assert.Empty(used);

            PurgePlan plan = VersionPurgeRules.Plan(TeepeeCopies(), used);
            Assert.Equal(new[] { T137, T121, T1010 }, Keys(plan.Purge));
            Assert.Empty(plan.Kept);
            Assert.True(plan.RemovesEveryCopy);
        }

        [Fact]
        public void Teepee_OffEverywhere_WorldListsOldest_EveryCopyGoes()
        {
            // The savegame 'Home' still records teepee@1.0.10, but a world's list keeps nothing, and a
            // reference with the mod off uses nothing: the mod is unused and uninstalled.
            string[] allOff = { T137, T121, T1010 };
            PurgeReference profile = Labelled("profile 'Main'", allOff);
            PurgeReference live = Labelled("the game's mod settings", allOff);
            Dictionary<string, List<string>> reasons = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            HashSet<string> used = VersionPurgeRules.UsedKeys(Teepee, TeepeeCopies(), new[] { profile, live }, null, null, reasons);

            AssertTeepeeUninstalled(used);
            Assert.Empty(reasons);
        }

        [Theory]
        [InlineData(null)]
        [InlineData(T121)]
        public void Teepee_OffInProfileAndLive_EveryCopyGoes_WhateverTheCardShows(string selected)
        {
            string[] allOff = { T137, T121, T1010 };
            PurgeReference profile = Labelled("profile 'Main'", allOff);
            PurgeReference live = LiveReference(allOff);

            AssertTeepeeUninstalled(VersionPurgeRules.UsedKeys(Teepee, TeepeeCopies(), new[] { profile, live }, "1.2.1", selected));
            AssertTeepeeUninstalled(VersionPurgeRules.UsedKeys(Teepee, TeepeeCopies(), new[] { profile, live }, "1.2.1", selected, null, shownOn: false));
        }

        [Fact]
        public void Teepee_HiddenProfileActive_LiveOnlyAndOff_EveryCopyGoes()
        {
            // With a hidden profile applied the live list is the only reference; with the mod off there
            // (bare id or every key listed) nothing is used - not even the newest.
            AssertTeepeeUninstalled(VersionPurgeRules.UsedKeys(Teepee, TeepeeCopies(), new[] { LiveReference(new[] { T137, T121, T1010 }) }, null, null));
            AssertTeepeeUninstalled(VersionPurgeRules.UsedKeys(Teepee, TeepeeCopies(), new[] { LiveReference(new[] { Teepee }) }, null, T137));
        }

        [Fact]
        public void Teepee_AfterThePurge_DisabledListsKeepTheRemainingCopiesOff()
        {
            List<string> remaining = VersionPurgeRules.RemainingKeys(
                TeepeeCopies().Select(c => new KeyValuePair<string, string>(c.Key, c.Path)),
                new[] { TeepeeCopy(T137).Path });
            HashSet<string> stale = VersionPurgeRules.StaleDisabledKeys(new[] { T137 }, remaining);
            Assert.Equal(new[] { T137 }, stale.ToArray());

            // A migrated profile: every key listed.
            List<string> profile = VersionPurgeRules.CleanAfterPurge(
                new[] { T137, "othermod@1.0.0", T121, T1010 }, Teepee, stale, remaining, ignoreCase: true, keepUnresolved: false,
                out int removed, out List<string> bare);
            Assert.Equal(new[] { "othermod@1.0.0", T121, T1010 }, profile);
            Assert.Equal(1, removed);
            Assert.Empty(bare);

            // A live list an older BetterMods left with the bare id.
            List<string> live = VersionPurgeRules.CleanAfterPurge(
                new[] { Teepee, T137 }, Teepee, stale, remaining, ignoreCase: false, keepUnresolved: false, out removed, out bare);
            Assert.Equal(new[] { T121, T1010 }, live);
            Assert.Equal(1, removed);
            Assert.Equal(new[] { Teepee }, bare);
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
        public void Plan_SingleUnusedVersion_IsPurged()
        {
            PurgePlan plan = VersionPurgeRules.Plan(new List<PurgeCopy> { Copy(K1) }, new HashSet<string>());
            Assert.True(plan.HasWork);
            Assert.Equal(new[] { K1 }, Keys(plan.Purge));
            Assert.Empty(plan.Kept);
            Assert.True(plan.RemovesEveryCopy);
        }

        [Fact]
        public void Plan_NothingUsed_EveryCopyGoes()
        {
            PurgePlan plan = VersionPurgeRules.Plan(ThreeVersions(), new HashSet<string>());
            Assert.Empty(plan.Kept);
            Assert.Equal(new[] { K3, K2, K1 }, Keys(plan.Purge));
            Assert.True(plan.RemovesEveryCopy);
        }

        [Fact]
        public void Plan_NothingUsed_DuplicatesIncluded_EveryModsFolderCopyGoes()
        {
            PurgeCopy k3 = Copy(K3);
            PurgeCopy k3Dup = Copy(K3, primary: false);
            PurgeCopy k1 = Copy(K1);
            PurgeCopy k1Dup = Copy(K1, primary: false);
            PurgePlan plan = VersionPurgeRules.Plan(new List<PurgeCopy> { k3, k3Dup, k1, k1Dup }, Set());

            Assert.Equal(new[] { k3, k3Dup, k1, k1Dup }, plan.Purge);
            Assert.Empty(plan.Kept);
            Assert.True(plan.RemovesEveryCopy);
        }

        [Fact]
        public void Plan_NullUsed_IsNothingUsed()
        {
            PurgePlan plan = VersionPurgeRules.Plan(ThreeVersions(), null);
            Assert.Equal(new[] { K3, K2, K1 }, Keys(plan.Purge));
            Assert.True(plan.RemovesEveryCopy);
        }

        [Fact]
        public void Plan_SomeUsed_DoesNotRemoveEveryCopy()
        {
            Assert.False(VersionPurgeRules.Plan(ThreeVersions(), Set(K1)).RemovesEveryCopy);
            Assert.False(VersionPurgeRules.Plan(new List<PurgeCopy> { Copy(K3), Copy(K3, primary: false) }, Set(K3)).RemovesEveryCopy);
            Assert.False(VersionPurgeRules.Plan(ThreeVersions(), Set(K3, K2, K1)).RemovesEveryCopy);
        }

        [Fact]
        public void Plan_EmptyOrOutsideOnly_NoWork_DoesNotRemoveEveryCopy()
        {
            PurgePlan none = VersionPurgeRules.Plan(null, null);
            PurgePlan empty = VersionPurgeRules.Plan(new List<PurgeCopy>(), Set());
            PurgePlan outside = VersionPurgeRules.Plan(new List<PurgeCopy> { Outside(K3), Outside(K1) }, Set());

            foreach (PurgePlan plan in new[] { none, empty, outside })
            {
                Assert.False(plan.HasWork);
                Assert.False(plan.RemovesEveryCopy);
                Assert.Empty(plan.Purge);
                Assert.Empty(plan.Kept);
            }
        }

        [Fact]
        public void Plan_NothingUsed_OutsideCopyIgnored_InFolderCopyGoes()
        {
            PurgeCopy outside = Outside(K2);
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(K3), outside };
            PurgePlan plan = VersionPurgeRules.Plan(copies, new HashSet<string>());

            Assert.Empty(plan.Kept);
            Assert.Equal(new[] { K3 }, Keys(plan.Purge));
            Assert.True(plan.HasWork);
            Assert.True(plan.RemovesEveryCopy);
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
        public void Plan_NewestOutside_UsedThere_IgnoredSoTheInFolderCopiesAreUnused()
        {
            // UsedKeys never returns an outside-only key; even if handed one, Plan ignores it - and with no
            // "last copy" rule nothing in the Mods folder is kept.
            List<PurgeCopy> copies = new List<PurgeCopy> { Outside(K3), Copy(K2), Copy(K1) };
            PurgePlan plan = VersionPurgeRules.Plan(copies, Set(K3));

            Assert.Empty(plan.Kept);
            Assert.Equal(new[] { K2, K1 }, Keys(plan.Purge));
            Assert.True(plan.RemovesEveryCopy);
        }

        [Fact]
        public void EndToEnd_NewestOutside_EverythingOnProfile_KeepsK2_PurgesK1()
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Outside(K3), Copy(K2), Copy(K1) };
            HashSet<string> used = VersionPurgeRules.UsedKeys(Id, copies, new[] { Profile() }, "3.0.0", K3);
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
        public void Plan_OnlyDuplicatesOfOneVersion_NothingUsed_BothGo()
        {
            PurgeCopy primary = Copy(K1);
            PurgeCopy duplicate = Copy(K1, primary: false);
            PurgePlan plan = VersionPurgeRules.Plan(new List<PurgeCopy> { primary, duplicate }, new HashSet<string>());

            Assert.Empty(plan.Kept);
            Assert.Equal(new[] { primary, duplicate }, plan.Purge);
            Assert.True(plan.RemovesEveryCopy);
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
        public void EndToEnd_ProfilesResidentSelected_AVersionOnlyAWorldListsGoes()
        {
            List<PurgeCopy> copies = new List<PurgeCopy>
            {
                Copy("carryon@5.0.0"), Copy("carryon@4.0.0"), Copy(K3), Copy(K2), Copy(K1)
            };

            // A world recorded K3: that no longer keeps it.
            HashSet<string> used = VersionPurgeRules.UsedKeys(
                Id,
                copies,
                new[] { Profile(), Profile("carryon@5.0.0") },
                "2.0.0",
                "carryon@5.0.0");

            PurgePlan plan = VersionPurgeRules.Plan(copies, used);
            Assert.Equal(new[] { K3, K1 }, Keys(plan.Purge));
            Assert.Equal(new[] { "carryon@5.0.0", "carryon@4.0.0", K2 }, Keys(plan.Kept));
        }

        // ---------------------------------------------------------------- plan: keepPaths (pinned copies)

        [Fact]
        public void Plan_KeepPaths_PinnedUnusedCopy_IsKept()
        {
            List<PurgeCopy> copies = ThreeVersions();
            PurgePlan plan = VersionPurgeRules.Plan(copies, Set(K3), new[] { copies[2].Path });

            Assert.Equal(new[] { K3, K1 }, Keys(plan.Kept));
            Assert.Equal(new[] { K2 }, Keys(plan.Purge));
        }

        [Fact]
        public void Plan_KeepPaths_PinnedDuplicate_IsKeeper_PrimaryGoesAsExtra()
        {
            PurgeCopy primary = Copy(K2);
            PurgeCopy duplicate = Copy(K2, primary: false);
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(K3), primary, duplicate };

            PurgePlan plan = VersionPurgeRules.Plan(copies, Set(K3, K2), new[] { duplicate.Path });

            Assert.Equal(new[] { copies[0], duplicate }, plan.Kept);
            Assert.Equal(new[] { primary }, plan.Purge);
        }

        [Fact]
        public void Plan_KeepPaths_TwoPinnedCopiesOfOneVersion_BothStay()
        {
            PurgeCopy primary = Copy(K2);
            PurgeCopy duplicate = Copy(K2, primary: false);
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(K3), primary, duplicate };

            PurgePlan plan = VersionPurgeRules.Plan(copies, Set(), new[] { primary.Path, duplicate.Path });

            Assert.Equal(new[] { primary, duplicate }, plan.Kept);
            Assert.Equal(new[] { K3 }, Keys(plan.Purge));
        }

        [Fact]
        public void Plan_KeepPaths_ComparedCaseInsensitively_AfterMakingAbsolute()
        {
            List<PurgeCopy> copies = new List<PurgeCopy>
            {
                Copy(K3), Copy(K2, path: @"C:\Data\Mods\CarryOn_Folder"), Copy(K1)
            };

            // Different case, a trailing separator, a ".." segment and surrounding blanks: still the same copy.
            PurgePlan plan = VersionPurgeRules.Plan(copies, Set(), new[] { @"  c:\data\MODS\sub\..\carryon_folder\ " });

            Assert.Equal(new[] { K2 }, Keys(plan.Kept));
            Assert.Equal(new[] { K3, K1 }, Keys(plan.Purge));
        }

        [Fact]
        public void Plan_KeepPaths_NullOrEmptyOrBlank_IsTheOldBehaviour()
        {
            PurgeCopy dup = Copy(K3, primary: false);
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(K3), dup, Copy(K2), Copy(K1), Outside(K1) };
            HashSet<string> used = Set(K3, K1);

            PurgePlan baseline = VersionPurgeRules.Plan(copies, used);
            foreach (IEnumerable<string> keep in new IEnumerable<string>[] { null, Array.Empty<string>(), new[] { null, "", "   " } })
            {
                PurgePlan plan = VersionPurgeRules.Plan(copies, used, keep);
                Assert.Equal(baseline.Kept, plan.Kept);
                Assert.Equal(baseline.Purge, plan.Purge);
            }

            Assert.Equal(new[] { K3, K1 }, Keys(baseline.Kept));
            Assert.Equal(new[] { K3, K2 }, Keys(baseline.Purge));
            Assert.Same(dup, baseline.Purge[0]);
        }

        [Fact]
        public void Plan_KeepPaths_PinOnOutsideCopy_HasNoEffect()
        {
            PurgeCopy outside = Outside(K2);
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy(K3), Copy(K2), outside, Copy(K1) };

            PurgePlan baseline = VersionPurgeRules.Plan(copies, Set(K3));
            PurgePlan plan = VersionPurgeRules.Plan(copies, Set(K3), new[] { outside.Path });

            Assert.Equal(baseline.Kept, plan.Kept);
            Assert.Equal(baseline.Purge, plan.Purge);
            Assert.DoesNotContain(outside, plan.Kept);
            Assert.DoesNotContain(outside, plan.Purge);
            Assert.Equal(new[] { K2, K1 }, Keys(plan.Purge));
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
        public void Exclusion_Core_EarlyLoaded_NoId()
        {
            Assert.NotNull(VersionPurgeRules.Exclusion(Id, coreMod: true, earlyLoaded: false));
            Assert.NotNull(VersionPurgeRules.Exclusion(Id, coreMod: false, earlyLoaded: true));
            Assert.NotNull(VersionPurgeRules.Exclusion("othermod", coreMod: false, earlyLoaded: true));
            Assert.NotNull(VersionPurgeRules.Exclusion(" ", false, false));
            Assert.NotNull(VersionPurgeRules.Exclusion(null, false, false));
        }

        [Fact]
        public void Exclusion_BetterModsItself_IsNotExcluded_EvenWhenEarlyLoaded()
        {
            // User decision 2026-12-09: BetterMods may purge its own old copies (SelfPurgeRules keeps the
            // running and next-start copies). The startup hook never early-loads it, so the flag is ignored.
            Assert.Null(VersionPurgeRules.Exclusion("bettermods", false, false));
            Assert.Null(VersionPurgeRules.Exclusion("BetterMods", false, false));
            Assert.Null(VersionPurgeRules.Exclusion("bettermods", coreMod: false, earlyLoaded: true));
            Assert.Null(VersionPurgeRules.Exclusion("BetterMods", coreMod: false, earlyLoaded: true));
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
            Assert.StartsWith("No profile or running game uses these copies of Carry On:\n", recycle);
            Assert.DoesNotContain("savegame", recycle);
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
        public void ConfirmBody_KeepsNonLatinNames()
        {
            PurgePlan plan = VersionPurgeRules.Plan(new List<PurgeCopy> { Copy(K3), Copy(K1, path: @"C:\Data\Mods\caf\u00e9.zip") }, new HashSet<string>(new[] { K3 }));
            string body = VersionPurgeRules.ConfirmBody("Caf\u00e9 \u2603", plan, recycle: true) + VersionPurgeRules.ConfirmTitle("\u2603");
            Assert.Contains("these copies of Caf\u00e9 \u2603:", body);
            Assert.DoesNotContain("Caf?", body);
            Assert.All(body, c => Assert.True(c == '\n' || !char.IsControl(c), "control char " + (int)c));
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
        public void NothingToPurgeBody_OneVersion_IsStillUsed()
        {
            Assert.Equal(
                "No unused versions of Carry On.\n\nIts only installed version is still used: by a profile, the game's own mod settings, "
                + "the copy this session loaded or the version the list shows.",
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
            Assert.DoesNotContain("Its only installed version", body);
            Assert.DoesNotContain("never removes", body);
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
        public void NothingToPurgeBody_KeepsTheName(string name, int kept)
        {
            string body = VersionPurgeRules.NothingToPurgeBody(name, kept);

            Assert.Contains(name ?? "this mod", body);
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
        [InlineData(1, "Its only installed version is still used: by a profile, the game's own mod settings, "
                       + "the copy this session loaded or the version the list shows.")]
        [InlineData(3, "Each of its 3 installed versions is still used: by a profile, the game's own mod settings, "
                       + "the copy this session loaded or the version the list shows.")]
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

        [Fact]
        public void NothingToPurgeReason_WithReasons_SaysWhatUsesEach()
        {
            Assert.Equal(
                "Each of its 2 installed versions is still used: 3.0.0 - profile 'Main'; 1.0.0 - savegame 'Home'.",
                VersionPurgeRules.NothingToPurgeReason(2, "  3.0.0 - profile 'Main'; 1.0.0 - savegame 'Home' "));
        }

        [Fact]
        public void NothingToPurgeReason_OneKept_WithReasons_SaysWhatUsesIt()
        {
            Assert.Equal(
                "Its only installed version is still used: 3.0.0 - profile 'Main', loaded this session.",
                VersionPurgeRules.NothingToPurgeReason(1, " 3.0.0 - profile 'Main', loaded this session  "));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void NothingToPurgeReason_BlankReasons_IsTheGeneralSentence(string reasons)
        {
            Assert.Equal(VersionPurgeRules.NothingToPurgeReason(1), VersionPurgeRules.NothingToPurgeReason(1, reasons));
            Assert.Equal(VersionPurgeRules.NothingToPurgeReason(3), VersionPurgeRules.NothingToPurgeReason(3, reasons));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        public void NothingToPurgeReason_NoneKept_IgnoresTheReasons(int kept)
        {
            Assert.Equal(VersionPurgeRules.NothingToPurgeReason(kept), VersionPurgeRules.NothingToPurgeReason(kept, "3.0.0 - profile 'Main'"));
        }

        [Theory]
        [InlineData(0, null)]
        [InlineData(0, "3.0.0 - profile 'Main'")]
        [InlineData(1, null)]
        [InlineData(1, "3.0.0 - profile 'Main'")]
        [InlineData(4, null)]
        [InlineData(4, "3.0.0 - profile 'Main'; 1.0.0 - loaded this session")]
        public void NothingToPurgeReason_NeverMentionsALastCopyRule(int kept, string reasons)
        {
            string text = VersionPurgeRules.NothingToPurgeReason(kept, reasons);

            Assert.DoesNotContain("never removes", text);
            Assert.DoesNotContain("last one", text);
            Assert.All(text, c => Assert.True(c >= 0x20 && c < 0x7f, "non-ASCII char U+" + ((int)c).ToString("X4")));
        }

        // ---------------------------------------------------------------- kept reasons

        private static Dictionary<string, List<string>> Why(params (string Key, string[] Reasons)[] entries)
        {
            Dictionary<string, List<string>> reasons = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach ((string key, string[] list) in entries) reasons[key] = new List<string>(list);
            return reasons;
        }

        [Fact]
        public void KeptReasonsText_VersionDashReasons_JoinedBySemicolons_InKeptOrder()
        {
            string text = VersionPurgeRules.KeptReasonsText(
                new[] { Copy(K3), Copy(K1) },
                Why((K1, new[] { "savegame 'Home'" }), (K3, new[] { "profile 'Main'", "shown on its card" })));

            Assert.Equal("3.0.0 - profile 'Main', shown on its card; 1.0.0 - savegame 'Home'", text);
        }

        [Fact]
        public void KeptReasonsText_NoReason_IsJustTheVersion()
        {
            Assert.Equal("3.0.0", VersionPurgeRules.KeptReasonsText(new[] { Copy(K3) }, Why()));
            Assert.Equal("3.0.0", VersionPurgeRules.KeptReasonsText(new[] { Copy(K3) }, null));
            Assert.Equal("3.0.0", VersionPurgeRules.KeptReasonsText(new[] { Copy(K3) }, Why((K3, Array.Empty<string>()))));
            Assert.Equal("3.0.0; 1.0.0 - a savegame",
                VersionPurgeRules.KeptReasonsText(new[] { Copy(K3), Copy(K1) }, Why((K1, new[] { "a savegame" }))));
            Assert.DoesNotContain("last copy", VersionPurgeRules.KeptReasonsText(new[] { Copy(K3), Copy(K1) }, null));
        }

        [Fact]
        public void KeptReasonsText_EachVersionOnce()
        {
            string text = VersionPurgeRules.KeptReasonsText(
                new[] { Copy(K3), Copy(K3, primary: false), Copy("CARRYON@3.0.0"), Copy(K1) },
                Why((K3, new[] { "profile 'Main'" }), (K1, new[] { "a savegame" })));

            Assert.Equal("3.0.0 - profile 'Main'; 1.0.0 - a savegame", text);
        }

        [Fact]
        public void KeptReasonsText_ReasonsMatchedIgnoringCase()
        {
            Assert.Equal("3.0.0 - profile 'Main'",
                VersionPurgeRules.KeptReasonsText(new[] { Copy(K3) }, Why(("CARRYON@3.0.0", new[] { "profile 'Main'" }))));
        }

        [Fact]
        public void KeptReasonsText_NoCopies_IsEmpty_AndNullsAreSkipped()
        {
            Assert.Equal("", VersionPurgeRules.KeptReasonsText(null, Why((K3, new[] { "x" }))));
            Assert.Equal("", VersionPurgeRules.KeptReasonsText(Array.Empty<PurgeCopy>(), null));
            Assert.Equal("1.0.0 - a savegame", VersionPurgeRules.KeptReasonsText(new[] { null, Copy(K1) }, Why((K1, new[] { "a savegame" }))));
        }

        [Fact]
        public void KeptReasonsText_KeepsNonLatinNames()
        {
            string text = VersionPurgeRules.KeptReasonsText(new[] { Copy(K3) }, Why((K3, new[] { "savegame 'Café ☃'" })));

            Assert.Equal("3.0.0 - savegame 'Café ☃'", text);
        }

        [Fact]
        public void ConfirmBody_WithReasons_KeptLineSaysWhatKeepsEach()
        {
            PurgePlan plan = VersionPurgeRules.Plan(ThreeVersions(), Set(K3, K1));
            string reasons = VersionPurgeRules.KeptReasonsText(plan.Kept, Why((K3, new[] { "profile 'Main'" }), (K1, new[] { "savegame 'Home'" })));

            string body = VersionPurgeRules.ConfirmBody("Carry On", plan, recycle: true, keptReasons: reasons);

            Assert.Contains("\nKept: 3.0.0 - profile 'Main'; 1.0.0 - savegame 'Home'\n", body);
            Assert.Contains("- 2.0.0: carryon_2.0.0.zip", body);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void ConfirmBody_BlankReasons_KeptLineListsTheVersions(string reasons)
        {
            PurgePlan plan = VersionPurgeRules.Plan(ThreeVersions(), Set(K3, K1));

            string body = VersionPurgeRules.ConfirmBody("Carry On", plan, recycle: true, keptReasons: reasons);

            Assert.Contains("\nKept: 3.0.0, 1.0.0\n", body);
            Assert.Equal(VersionPurgeRules.ConfirmBody("Carry On", plan, recycle: true), body);
        }

        // ---------------------------------------------------------------- uninstall question (every copy goes)

        private const string OffEverywhere = " is switched off in every profile and in the game's mod settings. This removes ";
        private const string WorldLine = "A world that lists it offers to download it again when it starts.";
        private const string InUseLine = "A copy that is in use (loaded this session) is left alone; restart the game and purge again.";

        private static PurgePlan UnusedPlan(params PurgeCopy[] copies) => VersionPurgeRules.Plan(copies.ToList(), Set());

        [Fact]
        public void UninstallTitle_AndButton()
        {
            Assert.Equal("Uninstall Carry On?", VersionPurgeRules.UninstallTitle("Carry On"));
            Assert.Equal("Uninstall", VersionPurgeRules.UninstallButton);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void UninstallTitleAndBody_NoName_ThisMod(string name)
        {
            Assert.Equal("Uninstall this mod?", VersionPurgeRules.UninstallTitle(name));
            Assert.StartsWith("this mod" + OffEverywhere, VersionPurgeRules.UninstallBody(name, UnusedPlan(Copy(K1)), recycle: true));
        }

        [Fact]
        public void UninstallBody_OneCopy_ItsOnlyInstalledCopy()
        {
            PurgePlan plan = UnusedPlan(Copy(K1));
            Assert.True(plan.RemovesEveryCopy);

            string body = VersionPurgeRules.UninstallBody("Carry On", plan, recycle: true);

            Assert.StartsWith("Carry On" + OffEverywhere + "its only installed copy - the mod will be uninstalled:\n\n", body);
            Assert.Contains("\n- 1.0.0: carryon_1.0.0.zip\n", body);
            Assert.DoesNotContain("all 1", body);
        }

        [Fact]
        public void UninstallBody_ManyCopies_AllNInstalledCopies_EveryFileListed()
        {
            PurgePlan plan = UnusedPlan(Copy(K3), Copy(K3, primary: false), Copy(K2), Copy(K1));

            string body = VersionPurgeRules.UninstallBody("Carry On", plan, recycle: true);

            Assert.StartsWith("Carry On" + OffEverywhere + "all 4 installed copies - the mod will be uninstalled:\n\n", body);
            Assert.Contains("\n- 3.0.0: carryon_3.0.0.zip\n- 3.0.0: carryon_3.0.0_copy.zip\n- 2.0.0: carryon_2.0.0.zip\n- 1.0.0: carryon_1.0.0.zip\n", body);
            Assert.DoesNotContain("its only", body);
            Assert.DoesNotContain("Kept", body);
            Assert.DoesNotContain("extra copy", body);
        }

        [Fact]
        public void UninstallBody_RecycleVsPermanent()
        {
            PurgePlan plan = UnusedPlan(Copy(K3), Copy(K1));

            string recycle = VersionPurgeRules.UninstallBody("Carry On", plan, recycle: true);
            Assert.Contains("\nThey go to the Recycle Bin.\n", recycle);
            Assert.DoesNotContain("cannot be undone", recycle);
            Assert.DoesNotContain("permanently", recycle);

            string permanent = VersionPurgeRules.UninstallBody("Carry On", plan, recycle: false);
            Assert.Contains("\nThey are deleted permanently. This cannot be undone.\n", permanent);
            Assert.DoesNotContain("Recycle Bin", permanent);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void UninstallBody_WorldLineAndInUseLine_InUseLast(bool recycle)
        {
            string body = VersionPurgeRules.UninstallBody("Carry On", UnusedPlan(Copy(K3), Copy(K1)), recycle);

            Assert.Contains("\n\n" + WorldLine + "\n\n", body);
            Assert.EndsWith("\n\n" + InUseLine, body);
        }

        [Theory]
        [InlineData(1, 1, "its only copy in the Mods folder; 1 copy elsewhere")]
        [InlineData(1, 2, "its only copy in the Mods folder; 2 copies elsewhere stay untouched:")]
        [InlineData(3, 1, "all 3 copies in the Mods folder; 1 copy elsewhere")]
        [InlineData(3, 4, "all 3 copies in the Mods folder; 4 copies elsewhere stay untouched:")]
        public void UninstallBody_OtherCopies_NotUninstalled_ElsewhereStayUntouched(int copies, int otherCopies, string expected)
        {
            PurgeCopy[] all = { Copy(K3), Copy(K2), Copy(K1) };
            PurgePlan plan = UnusedPlan(all.Take(copies).ToArray());

            string body = VersionPurgeRules.UninstallBody("Carry On", plan, recycle: true, otherCopies: otherCopies);

            Assert.StartsWith("Carry On" + OffEverywhere + expected, body);
            Assert.Contains("untouched", body);
            Assert.DoesNotContain("uninstalled", body);
            Assert.DoesNotContain("installed copies", body);
            Assert.Contains(WorldLine, body);
            Assert.Contains(InUseLine, body);
            foreach (PurgeCopy copy in plan.Purge) Assert.Contains("- " + copy.Version + ": " + VersionPurgeRules.FileName(copy.Path), body);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-3)]
        public void UninstallBody_NoOtherCopies_IsUninstalled(int otherCopies)
        {
            string body = VersionPurgeRules.UninstallBody("Carry On", UnusedPlan(Copy(K3), Copy(K1)), recycle: true, otherCopies: otherCopies);

            Assert.Contains("the mod will be uninstalled:", body);
            Assert.DoesNotContain("elsewhere", body);
            Assert.Equal(VersionPurgeRules.UninstallBody("Carry On", UnusedPlan(Copy(K3), Copy(K1)), recycle: true), body);
        }

        [Fact]
        public void UninstallBody_OutsideCopiesOfThePlanAreNotListed()
        {
            PurgePlan plan = VersionPurgeRules.Plan(new List<PurgeCopy> { Copy(K3), Copy(K2, inModsFolder: false, path: @"D:\Extra\carryon_2.zip") }, Set());

            string body = VersionPurgeRules.UninstallBody("Carry On", plan, recycle: true, otherCopies: 1);

            Assert.Contains("- 3.0.0: carryon_3.0.0.zip", body);
            Assert.DoesNotContain("carryon_2.zip", body);
            Assert.DoesNotContain(@"D:\Extra", body);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void UninstallBody_NullPlan_Empty(bool recycle)
        {
            Assert.Equal("", VersionPurgeRules.UninstallBody("Carry On", null, recycle));
            Assert.Equal("", VersionPurgeRules.UninstallBody("Carry On", null, recycle, otherCopies: 2));
        }

        [Theory]
        [InlineData(true, 0)]
        [InlineData(false, 2)]
        public void UninstallTitleAndBody_KeepNonLatinNames(bool recycle, int otherCopies)
        {
            // Regular (not verbatim) strings, so the \u escapes really are non-ASCII characters.
            PurgePlan plan = UnusedPlan(
                Copy(K3, path: "C:\\Data\\Mods\\caf\u00e9 \u2603.zip"),
                new PurgeCopy { Key = "carryon@1.0.0-\u03b2", Version = "1.0.0-\u03b2", Path = "C:\\Data\\Mods\\\u4e2d\u6587\\", InModsFolder = true });

            string text = VersionPurgeRules.UninstallTitle("Caf\u00e9 \u2014 \u00fcber \u4e2d\u6587")
                          + VersionPurgeRules.UninstallBody("Caf\u00e9 \u2014 \u00fcber \u4e2d\u6587", plan, recycle, otherCopies);

            Assert.Contains("\u00fcber \u4e2d\u6587", text);
            Assert.Contains("1.0.0-\u03b2", text);
            Assert.DoesNotContain("Caf?", text);
            Assert.Contains("all 2", text);
        }

        // ---------------------------------------------------------------- stale disabled entries

        private static KeyValuePair<string, string> Listed(string key, string path) => new KeyValuePair<string, string>(key, path);

        private const string ModsA3 = @"C:\Data\Mods\carryon_3.0.0.zip";
        private const string ModsA2 = @"C:\Data\Mods\carryon_2.0.0.zip";
        private const string ModsA1 = @"C:\Data\Mods\carryon_1.0.0.zip";

        // A path Path.GetFullPath rejects (embedded NUL).
        private const string Unreadable = "C:\\Data\\Mods\\bad\0name.zip";

        [Fact]
        public void RemainingKeys_RemovedPathDropsItsCopy()
        {
            List<string> keys = VersionPurgeRules.RemainingKeys(
                new[] { Listed(K3, ModsA3), Listed(K2, ModsA2), Listed(K1, ModsA1) },
                new[] { ModsA2, ModsA1 });

            Assert.Equal(new[] { K3 }, keys);
        }

        [Fact]
        public void RemainingKeys_PathsComparedMadeAbsolute()
        {
            // A non-normalised spelling and a trailing separator still match once made absolute.
            List<string> keys = VersionPurgeRules.RemainingKeys(
                new[] { Listed(K3, ModsA3), Listed(K2, @"C:\Data\Mods\carryon_2.0.0\") },
                new[] { @"C:\Data\Mods\sub\..\carryon_2.0.0", @" C:\Data\Mods\.\carryon_3.0.0.zip " });

            Assert.Empty(keys);
        }

        [Fact]
        public void RemainingKeys_PathMatchIsOrdinal()
        {
            // Exact match only: a removed path differing in case is not the listed copy.
            List<string> keys = VersionPurgeRules.RemainingKeys(
                new[] { Listed(K2, ModsA2) },
                new[] { ModsA2.ToUpperInvariant() });

            Assert.Equal(new[] { K2 }, keys);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void RemainingKeys_CopyWithoutPath_NeverGone(string path)
        {
            List<string> keys = VersionPurgeRules.RemainingKeys(
                new[] { Listed(K2, path) },
                new[] { path, ModsA2, Unreadable, null, "", " " });

            Assert.Equal(new[] { K2 }, keys);
        }

        [Fact]
        public void RemainingKeys_CopyWithUnreadablePath_NeverGone()
        {
            List<string> keys = VersionPurgeRules.RemainingKeys(
                new[] { Listed(K2, Unreadable), Listed(K1, ModsA1) },
                new[] { Unreadable, ModsA2 });

            Assert.Equal(new[] { K2, K1 }, keys);
        }

        [Fact]
        public void RemainingKeys_KeysTrimmed_BlanksSkipped_EachOnceCaseInsensitive()
        {
            List<string> keys = VersionPurgeRules.RemainingKeys(
                new[]
                {
                    Listed(" carryon@3.0.0 ", @"C:\Data\Mods\a.zip"),
                    Listed(null, @"C:\Data\Mods\b.zip"),
                    Listed("", @"C:\Data\Mods\c.zip"),
                    Listed("  ", @"C:\Data\Mods\d.zip"),
                    Listed("CARRYON@3.0.0", @"C:\Data\Mods\e.zip"),
                    Listed(K2, @"C:\Data\Mods\f.zip"),
                    Listed(K3, @"C:\Data\Mods\g.zip")
                },
                null);

            Assert.Equal(new[] { K3, K2 }, keys);
        }

        [Fact]
        public void RemainingKeys_DuplicateAtAnotherPath_KeepsItsKey()
        {
            List<string> keys = VersionPurgeRules.RemainingKeys(
                new[] { Listed(K2, ModsA2), Listed(K2, @"C:\Data\Mods\carryon_2.0.0_copy.zip") },
                new[] { ModsA2 });

            Assert.Equal(new[] { K2 }, keys);
        }

        [Fact]
        public void RemainingKeys_OutsideCopy_KeepsItsKey()
        {
            List<string> keys = VersionPurgeRules.RemainingKeys(
                new[] { Listed(K2, ModsA2), Listed(K2, @"D:\Extra\carryon_2.0.0.zip") },
                new[] { ModsA2 });

            Assert.Equal(new[] { K2 }, keys);
        }

        [Fact]
        public void RemainingKeys_NullInputs_Safe()
        {
            Assert.Empty(VersionPurgeRules.RemainingKeys(null, null));
            Assert.Empty(VersionPurgeRules.RemainingKeys(null, new[] { ModsA1 }));
            Assert.Equal(new[] { K1 }, VersionPurgeRules.RemainingKeys(new[] { Listed(K1, ModsA1) }, null));
            Assert.Equal(new[] { K1 }, VersionPurgeRules.RemainingKeys(new[] { Listed(K1, ModsA1) }, new string[] { null }));
        }

        [Fact]
        public void StaleDisabledKeys_DeletedNotRemaining()
        {
            HashSet<string> stale = VersionPurgeRules.StaleDisabledKeys(new[] { K2, K1 }, new[] { K3, K2 });
            Assert.Equal(new[] { K1 }, stale.ToArray());
        }

        [Fact]
        public void StaleDisabledKeys_TrimmedAndCaseInsensitive()
        {
            HashSet<string> stale = VersionPurgeRules.StaleDisabledKeys(new[] { " carryon@1.0.0 ", "CARRYON@1.0.0", K2 }, new[] { K3 });

            Assert.Equal(2, stale.Count);
            Assert.Contains("carryon@1.0.0", stale);
            Assert.Contains(K2, stale);
            Assert.DoesNotContain(" carryon@1.0.0 ", stale);
        }

        [Fact]
        public void StaleDisabledKeys_NeverBareIdsOrBlanks()
        {
            HashSet<string> stale = VersionPurgeRules.StaleDisabledKeys(new[] { Id, " carryon ", null, "", "  ", K1 }, null);

            Assert.Equal(new[] { K1 }, stale.ToArray());
        }

        [Fact]
        public void StaleDisabledKeys_SetHasCaseInsensitiveComparer()
        {
            HashSet<string> stale = VersionPurgeRules.StaleDisabledKeys(new[] { K1 }, null);

            Assert.Contains("CarryOn@1.0.0", stale);
            Assert.True(stale.Comparer.Equals("CARRYON@1.0.0", "carryon@1.0.0"));
            Assert.False(stale.Add("CarryOn@1.0.0"));
        }

        [Fact]
        public void StaleDisabledKeys_RemainingCopyDiffersOnlyByCaseOrWhitespace_KeyKept()
        {
            Assert.Empty(VersionPurgeRules.StaleDisabledKeys(new[] { K1 }, new[] { "  CARRYON@1.0.0  " }));
            Assert.Empty(VersionPurgeRules.StaleDisabledKeys(new[] { " CarryOn@1.0.0" }, new[] { K1 }));
        }

        [Fact]
        public void StaleDisabledKeys_EveryDeletedVersionStillHasACopy_Empty()
        {
            Assert.Empty(VersionPurgeRules.StaleDisabledKeys(new[] { K2, K1 }, new[] { K3, K2, K1 }));
        }

        [Fact]
        public void StaleDisabledKeys_NullInputs_Safe()
        {
            Assert.Empty(VersionPurgeRules.StaleDisabledKeys(null, null));
            Assert.Empty(VersionPurgeRules.StaleDisabledKeys(null, new[] { K1 }));
            Assert.Equal(new[] { K1 }, VersionPurgeRules.StaleDisabledKeys(new[] { K1 }, null).ToArray());
            Assert.Equal(new[] { K1 }, VersionPurgeRules.StaleDisabledKeys(new[] { K1 }, new string[] { null, " " }).ToArray());
        }

        [Fact]
        public void RemoveKeys_TrimmedCaseInsensitiveMatches()
        {
            List<string> result = VersionPurgeRules.RemoveKeys(
                new[] { " CarryOn@1.0.0 ", K3, "CARRYON@2.0.0" },
                new[] { "  carryon@1.0.0", K2 },
                out int removed);

            Assert.Equal(new[] { K3 }, result);
            Assert.Equal(2, removed);
        }

        [Fact]
        public void RemoveKeys_ListedTwice_RemovedAndCountedTwice()
        {
            List<string> result = VersionPurgeRules.RemoveKeys(new[] { K1, K3, "carryon@1.0.0 " }, new[] { K1 }, out int removed);

            Assert.Equal(new[] { K3 }, result);
            Assert.Equal(2, removed);
        }

        [Fact]
        public void RemoveKeys_OtherEntriesKeepExactTextAndPosition()
        {
            string[] list = { " othermod@1.0.0 ", K1, "CarryOn@3.0.0", "", null, "  ", Id, "othermod" };
            List<string> result = VersionPurgeRules.RemoveKeys(list, new[] { K1 }, out int removed);

            Assert.Equal(new[] { " othermod@1.0.0 ", "CarryOn@3.0.0", "", null, "  ", Id, "othermod" }, result);
            Assert.Equal(1, removed);
        }

        [Fact]
        public void RemoveKeys_BareIdNeverRemoved_EvenWhenStale()
        {
            List<string> result = VersionPurgeRules.RemoveKeys(new[] { Id, " CarryOn ", K1 }, new[] { Id, "carryon" }, out int removed);

            Assert.Equal(new[] { Id, " CarryOn ", K1 }, result);
            Assert.Equal(0, removed);
        }

        [Fact]
        public void RemoveKeys_OtherModsAndRemainingVersionsUntouched_NothingAdded()
        {
            string[] list = { "othermod@1.0.0", K3, K2, "othermod@2.0.0" };
            List<string> result = VersionPurgeRules.RemoveKeys(list, new[] { K1, "othermod@9.9.9" }, out int removed);

            Assert.Equal(list, result);
            Assert.Equal(0, removed);
        }

        [Fact]
        public void RemoveKeys_ReturnsANewList()
        {
            List<string> list = new List<string> { K3, K1 };
            List<string> result = VersionPurgeRules.RemoveKeys(list, new[] { K1 }, out _);

            Assert.NotSame(list, result);
            Assert.Equal(new[] { K3, K1 }, list);
        }

        [Fact]
        public void RemoveKeys_NullList_EmptyAndZero()
        {
            List<string> result = VersionPurgeRules.RemoveKeys(null, new[] { K1 }, out int removed);

            Assert.NotNull(result);
            Assert.Empty(result);
            Assert.Equal(0, removed);
        }

        [Fact]
        public void RemoveKeys_NullOrEmptyStale_ListUnchanged()
        {
            string[] list = { K3, " CarryOn@1.0.0 ", Id, null };

            List<string> fromNull = VersionPurgeRules.RemoveKeys(list, null, out int removedNull);
            Assert.Equal(list, fromNull);
            Assert.Equal(0, removedNull);

            List<string> fromEmpty = VersionPurgeRules.RemoveKeys(list, Array.Empty<string>(), out int removedEmpty);
            Assert.Equal(list, fromEmpty);
            Assert.Equal(0, removedEmpty);

            List<string> fromBlanks = VersionPurgeRules.RemoveKeys(list, new[] { null, "", " " }, out int removedBlanks);
            Assert.Equal(list, fromBlanks);
            Assert.Equal(0, removedBlanks);
        }

        // ---------------------------------------------------------------- CleanAfterPurge

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CleanAfterPurge_StaleKeysGo_BareIdBecomesTheRemainingKeys(bool ignoreCase)
        {
            List<string> result = VersionPurgeRules.CleanAfterPurge(
                new[] { "x@1", K1, Id, "other", K2 }, Id, new[] { K1 }, new[] { K3, K2 }, ignoreCase, false,
                out int removed, out List<string> bare);

            Assert.Equal(new[] { "x@1", K3, "other", K2 }, result);
            Assert.Equal(1, removed);
            Assert.Equal(new[] { Id }, bare);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CleanAfterPurge_NoDuplicates(bool ignoreCase)
        {
            List<string> result = VersionPurgeRules.CleanAfterPurge(
                new[] { Id, K3, Id, K1, K1 }, Id, new[] { K1 }, new[] { K3, K2, K3 }, ignoreCase, false,
                out int removed, out List<string> bare);

            Assert.Equal(new[] { K2, K3 }, result);
            Assert.Equal(result.Count, result.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Equal(2, removed);
            Assert.Equal(new[] { Id, Id }, bare);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CleanAfterPurge_NoCopyLeft_BareIdDropped(bool ignoreCase)
        {
            List<string> result = VersionPurgeRules.CleanAfterPurge(
                new[] { Id, K1, "x@1" }, Id, new[] { K1 }, Array.Empty<string>(), ignoreCase, false, out int removed, out List<string> bare);

            Assert.Equal(new[] { "x@1" }, result);
            Assert.Equal(1, removed);
            Assert.Equal(new[] { Id }, bare);

            Assert.Equal(new[] { "x@1" }, VersionPurgeRules.CleanAfterPurge(new[] { Id, "x@1" }, Id, null, null, ignoreCase, false, out removed, out bare));
            Assert.Equal(0, removed);
            Assert.Equal(new[] { Id }, bare);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CleanAfterPurge_NoCopyLeft_KeepUnresolved_BareIdKept(bool ignoreCase)
        {
            List<string> result = VersionPurgeRules.CleanAfterPurge(
                new[] { Id, K1, "x@1" }, Id, new[] { K1 }, new[] { "other@1" }, ignoreCase, true, out int removed, out List<string> bare);

            Assert.Equal(new[] { Id, "x@1" }, result);
            Assert.Equal(1, removed);
            Assert.Empty(bare);
        }

        [Fact]
        public void CleanAfterPurge_KeepUnresolved_StillReplacesABareIdWithACopyLeft()
        {
            List<string> result = VersionPurgeRules.CleanAfterPurge(
                new[] { Id }, Id, new[] { K1 }, new[] { K3 }, true, true, out int removed, out List<string> bare);

            Assert.Equal(new[] { K3 }, result);
            Assert.Equal(0, removed);
            Assert.Equal(new[] { Id }, bare);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CleanAfterPurge_OtherModsBareIdsUntouched(bool ignoreCase)
        {
            // "other" has a copy left and "gone" none; neither is the purged mod, so both stay as they are.
            List<string> result = VersionPurgeRules.CleanAfterPurge(
                new[] { "other", Id, "gone", " Other " }, Id, new[] { K1 }, new[] { K3, "other@1.0.0" }, ignoreCase, false,
                out int removed, out List<string> bare);

            Assert.Equal(new[] { "other", K3, "gone", " Other " }, result);
            Assert.Equal(0, removed);
            Assert.Equal(new[] { Id }, bare);
        }

        [Fact]
        public void CleanAfterPurge_LiveExactMatch_MisCasedBareIdIsDropped_ProfileMatchReplacesIt()
        {
            List<string> live = VersionPurgeRules.CleanAfterPurge(
                new[] { "CarryOn", "x@1" }, Id, new[] { K1 }, new[] { K3 }, ignoreCase: false, keepUnresolved: false, out _, out List<string> liveBare);
            List<string> profile = VersionPurgeRules.CleanAfterPurge(
                new[] { "CarryOn", "x@1" }, Id, new[] { K1 }, new[] { K3 }, ignoreCase: true, keepUnresolved: false, out _, out List<string> profileBare);

            Assert.Equal(new[] { "x@1" }, live);
            Assert.Equal(new[] { "CarryOn" }, liveBare);
            Assert.Equal(new[] { K3, "x@1" }, profile);
            Assert.Equal(new[] { "CarryOn" }, profileBare);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void CleanAfterPurge_BlankModId_IsRemoveKeysOnly(string modId)
        {
            string[] list = { Id, K1, "other", "x@1", K1 };

            List<string> result = VersionPurgeRules.CleanAfterPurge(list, modId, new[] { K1 }, new[] { K3 }, false, false, out int removed, out List<string> bare);
            List<string> expected = VersionPurgeRules.RemoveKeys(list, new[] { K1 }, out int expectedRemoved);

            Assert.Equal(expected, result);
            Assert.Equal(new[] { Id, "other", "x@1" }, result);
            Assert.Equal(expectedRemoved, removed);
            Assert.Equal(2, removed);
            Assert.NotNull(bare);
            Assert.Empty(bare);
        }

        [Fact]
        public void CleanAfterPurge_NothingToDo_EqualCopyAndZeroCounts()
        {
            string[] list = { "x@1", K3, "other" };

            List<string> result = VersionPurgeRules.CleanAfterPurge(list, Id, new[] { K1 }, new[] { K3 }, true, false, out int removed, out List<string> bare);

            Assert.Equal(list, result);
            Assert.Equal(0, removed);
            Assert.Empty(bare);
        }

        [Fact]
        public void CleanAfterPurge_NullList_EmptyAndZero()
        {
            List<string> result = VersionPurgeRules.CleanAfterPurge(null, Id, new[] { K1 }, new[] { K3 }, true, false, out int removed, out List<string> bare);

            Assert.NotNull(result);
            Assert.Empty(result);
            Assert.Equal(0, removed);
            Assert.Empty(bare);
        }

        [Fact]
        public void CleanAfterPurge_NeverChangesItsInput()
        {
            string[] before = { Id, K1, "x@1" };
            List<string> list = new List<string>(before);

            List<string> result = VersionPurgeRules.CleanAfterPurge(list, Id, new[] { K1 }, new[] { K3 }, false, false, out _, out _);

            Assert.NotSame(list, result);
            Assert.Equal(before, list);
        }

        // ---------------------------------------------------------------- CleanAfterPurge: uninstall (no copy remains)

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CleanAfterPurge_Uninstall_StaleKeysDropped_BareIdDropped_OtherModsUntouched(bool ignoreCase)
        {
            // Every copy of carryon went: all its keys are stale and nothing of it remains.
            List<string> remaining = VersionPurgeRules.RemainingKeys(
                new[] { Listed(K3, ModsA3), Listed(K2, ModsA2), Listed(K1, ModsA1) },
                new[] { ModsA3, ModsA2, ModsA1 });
            Assert.Empty(remaining);

            HashSet<string> stale = VersionPurgeRules.StaleDisabledKeys(new[] { K3, K2, K1 }, remaining);
            Assert.Equal(3, stale.Count);

            string[] list = { "othermod@1.0.0", K3, Id, "othermod", K2, " CarryOn@1.0.0 ", "gone" };
            List<string> result = VersionPurgeRules.CleanAfterPurge(list, Id, stale, remaining, ignoreCase, keepUnresolved: false,
                out int removed, out List<string> bare);

            Assert.Equal(new[] { "othermod@1.0.0", "othermod", "gone" }, result);
            Assert.Equal(3, removed);
            Assert.Equal(new[] { Id }, bare);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CleanAfterPurge_Uninstall_KeepUnresolved_BareIdKept_StaleKeysStillDropped(bool ignoreCase)
        {
            // A profile for another game version: its install may still load the mod from a folder this
            // client cannot see, so its "every copy off" stays.
            string[] list = { "othermod@1.0.0", K3, Id, "othermod", K1 };
            List<string> result = VersionPurgeRules.CleanAfterPurge(list, Id, new[] { K3, K2, K1 }, Array.Empty<string>(), ignoreCase, keepUnresolved: true,
                out int removed, out List<string> bare);

            Assert.Equal(new[] { "othermod@1.0.0", Id, "othermod" }, result);
            Assert.Equal(2, removed);
            Assert.Empty(bare);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CleanAfterPurge_Uninstall_OnlyOtherModsRemain_OtherModsUntouched(bool ignoreCase)
        {
            // Remaining keys of other mods never stand in for the purged mod's bare id.
            string[] list = { "other", Id, "other@2.0.0", K2 };
            List<string> result = VersionPurgeRules.CleanAfterPurge(list, Id, new[] { K3, K2, K1 }, new[] { "other@2.0.0", "x@1" }, ignoreCase, keepUnresolved: false,
                out int removed, out List<string> bare);

            Assert.Equal(new[] { "other", "other@2.0.0" }, result);
            Assert.Equal(1, removed);
            Assert.Equal(new[] { Id }, bare);
        }

        // ---------------------------------------------------------------- log text

        // Changed intentionally with the bare-id cleanup: the line now also says how many bare ids were
        // replaced and ends "N profiles changed" (was "... from the game settings and N profile(s).").

        [Fact]
        public void StaleCleanupLogText_Singular()
        {
            Assert.Equal(
                "[BetterMods] Purge: 'carryon' - removed 1 stale disabled entry from the game settings, replaced 1 bare id by the remaining versions' keys, 2 profiles changed.",
                VersionPurgeRules.StaleCleanupLogText(Id, new PurgeKeyCleanup { LiveRemoved = 1, BareIdsReplaced = 1, ProfilesChanged = 2 }));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(2)]
        [InlineData(5)]
        public void StaleCleanupLogText_Plural(int live)
        {
            Assert.Equal(
                "[BetterMods] Purge: 'carryon' - removed " + live + " stale disabled entries from the game settings, replaced " + live
                + " bare ids by the remaining versions' keys, 1 profile changed.",
                VersionPurgeRules.StaleCleanupLogText(Id, new PurgeKeyCleanup { LiveRemoved = live, BareIdsReplaced = live, ProfilesChanged = 1 }));
        }

        [Fact]
        public void StaleCleanupLogText_BareIdCountIsItsOwn()
        {
            Assert.Equal(
                "[BetterMods] Purge: 'carryon' - removed 0 stale disabled entries from the game settings, replaced 3 bare ids by the remaining versions' keys, 2 profiles changed.",
                VersionPurgeRules.StaleCleanupLogText(Id, new PurgeKeyCleanup { BareIdsReplaced = 3, ProfilesChanged = 2 }));
        }

        [Fact]
        public void StaleCleanupLogText_OtherGameVersionOnlyWhenPositive()
        {
            Assert.Equal(
                "[BetterMods] Purge: 'carryon' - removed 2 stale disabled entries from the game settings, replaced 0 bare ids by the remaining versions' keys, 3 profiles changed (1 of them for another game version).",
                VersionPurgeRules.StaleCleanupLogText(Id, new PurgeKeyCleanup { LiveRemoved = 2, ProfilesChanged = 3, OtherVersionProfilesChanged = 1 }));

            Assert.DoesNotContain("another game version",
                VersionPurgeRules.StaleCleanupLogText(Id, new PurgeKeyCleanup { LiveRemoved = 2, ProfilesChanged = 3, OtherVersionProfilesChanged = 0 }));
            Assert.DoesNotContain("another game version",
                VersionPurgeRules.StaleCleanupLogText(Id, new PurgeKeyCleanup { LiveRemoved = 2, ProfilesChanged = 3, OtherVersionProfilesChanged = -1 }));
        }

        [Fact]
        public void StaleCleanupLogText_NullCleanup_ReadsAsZeros()
        {
            Assert.Equal(
                "[BetterMods] Purge: 'carryon' - removed 0 stale disabled entries from the game settings, replaced 0 bare ids by the remaining versions' keys, 0 profiles changed.",
                VersionPurgeRules.StaleCleanupLogText(Id, null));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void CleanupFailedToastText_BlankName_ThisMod(string name)
        {
            Assert.Equal("Purge of this mod: the mod settings could not be updated", VersionPurgeRules.CleanupFailedToastText(name));
        }

        [Fact]
        public void CleanupFailedToastText_Name()
        {
            Assert.Equal("Purge of Carry On: the mod settings could not be updated", VersionPurgeRules.CleanupFailedToastText("Carry On"));
        }

        [Fact]
        public void EndToEnd_StaleKeys_BetterRuins_PurgeTwoKeepNewest()
        {
            const string R5 = "betterruins@0.6.5";
            const string R4 = "betterruins@0.6.4";
            const string R0 = "betterruins@0.6.0";
            const string P5 = @"C:\Data\Mods\betterruins_0.6.5.zip";
            const string P4 = @"C:\Data\Mods\betterruins_0.6.4.zip";
            const string P0 = @"C:\Data\Mods\betterruins_0.6.0.zip";

            List<string> remaining = VersionPurgeRules.RemainingKeys(
                new[] { Listed(R5, P5), Listed(R4, P4), Listed(R0, P0) },
                new[] { P4, P0 });
            Assert.Equal(new[] { R5 }, remaining);

            HashSet<string> stale = VersionPurgeRules.StaleDisabledKeys(new[] { R4, R0 }, remaining);
            Assert.Equal(new[] { R0, R4 }, stale.OrderBy(k => k, StringComparer.Ordinal).ToArray());

            string[] disabled = { R0, "betterruins", "othermod@1.2.3", R4, R5 };
            List<string> result = VersionPurgeRules.RemoveKeys(disabled, stale, out int removed);

            Assert.Equal(new[] { "betterruins", "othermod@1.2.3", R5 }, result);
            Assert.Equal(2, removed);
        }
    }
}
