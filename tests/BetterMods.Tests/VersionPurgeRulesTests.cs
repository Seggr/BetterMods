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

        private const string OffSuffix = " (mod off: the version switching it on uses)";

        private static PurgeReference Labelled(string label, string remembered, params string[] disabled) =>
            new PurgeReference { DisabledMods = disabled, RememberedKey = remembered, Label = label };

        private static Dictionary<string, List<string>> Reasons(
            IReadOnlyList<PurgeCopy> copies,
            IEnumerable<PurgeReference> references = null,
            IEnumerable<IEnumerable<string>> savegames = null,
            IReadOnlyList<string> names = null,
            string resident = null,
            string selected = null,
            string modId = Id)
        {
            Dictionary<string, List<string>> reasons = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            VersionPurgeRules.UsedKeys(modId, copies, references, savegames, resident, selected, reasons, names);
            return reasons;
        }

        [Fact]
        public void Reasons_ReferenceOn_IsItsLabel()
        {
            Dictionary<string, List<string>> reasons = Reasons(ThreeVersions(), new[] { Labelled("profile 'Main'", K1) });

            Assert.Equal(new[] { K3 }, reasons.Keys.ToArray());
            Assert.Equal(new[] { "profile 'Main'" }, reasons[K3]);
        }

        [Fact]
        public void Reasons_ReferenceOff_IsItsLabelWithTheOffNote()
        {
            Dictionary<string, List<string>> bare = Reasons(ThreeVersions(), new[] { Labelled("profile 'Main'", K1, Id) });
            Dictionary<string, List<string>> keys = Reasons(ThreeVersions(), new[] { Labelled("the game's mod settings", K2, K3, K2, K1) });

            Assert.Equal(new[] { "profile 'Main'" + OffSuffix }, bare[K1]);
            Assert.Equal(new[] { "the game's mod settings" + OffSuffix }, keys[K2]);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Reasons_BlankLabel_ReadsAProfile(string label)
        {
            Assert.Equal(new[] { "a profile" }, Reasons(ThreeVersions(), new[] { Labelled(label, null) })[K3]);
            Assert.Equal(new[] { "a profile" + OffSuffix }, Reasons(ThreeVersions(), new[] { Labelled(label, null, Id) })[K3]);
        }

        [Fact]
        public void Reasons_LabelIsTrimmed()
        {
            Assert.Equal(new[] { "profile 'Main'" }, Reasons(ThreeVersions(), new[] { Labelled("  profile 'Main'  ", null) })[K3]);
        }

        [Fact]
        public void Reasons_SavegamesNamedByIndex_FallbackASavegame()
        {
            Dictionary<string, List<string>> reasons = Reasons(
                ThreeVersions(),
                savegames: new[] { new[] { K3 }, new[] { K2 }, new[] { K1 }, new[] { "CARRYON@3.0.0" } },
                names: new[] { "Home", null, "   " });

            Assert.Equal(new[] { "savegame 'Home'", "a savegame" }, reasons[K3]);
            Assert.Equal(new[] { "a savegame" }, reasons[K2]);
            Assert.Equal(new[] { "a savegame" }, reasons[K1]);
        }

        [Fact]
        public void Reasons_SavegameName_IsTrimmed_AndANullListStillTakesItsIndex()
        {
            Dictionary<string, List<string>> reasons = Reasons(
                ThreeVersions(),
                savegames: new IEnumerable<string>[] { null, new[] { K2 } },
                names: new[] { "Skipped", "  Home  " });

            Assert.Equal(new[] { "savegame 'Home'" }, reasons[K2]);
        }

        [Fact]
        public void Reasons_NoNames_EverySavegameIsASavegame()
        {
            Dictionary<string, List<string>> reasons = Reasons(ThreeVersions(), savegames: new[] { new[] { K2 }, new[] { K1 } });

            Assert.Equal(new[] { "a savegame" }, reasons[K2]);
            Assert.Equal(new[] { "a savegame" }, reasons[K1]);
        }

        [Fact]
        public void Reasons_Resident_IsLoadedThisSession()
        {
            Assert.Equal(new[] { "loaded this session" }, Reasons(ThreeVersions(), resident: " 2.0.0 ")[K2]);
        }

        [Fact]
        public void Reasons_Selected_IsShownOnItsCard()
        {
            Assert.Equal(new[] { "shown on its card" }, Reasons(ThreeVersions(), selected: "CARRYON@1.0.0")[K1]);
        }

        [Fact]
        public void Reasons_KeysUseTheInstalledSpelling()
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Copy("CarryOn@3.0.0"), Copy(K1) };
            Dictionary<string, List<string>> reasons = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            VersionPurgeRules.UsedKeys(Id, copies, null, new[] { new[] { " carryon@3.0.0 " } }, null, "CARRYON@1.0.0", reasons, null);

            Assert.Equal(new[] { "CarryOn@3.0.0", K1 }, reasons.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        }

        [Fact]
        public void Reasons_EachReasonOnce_InTheOrderFound()
        {
            Dictionary<string, List<string>> reasons = Reasons(
                ThreeVersions(),
                new[] { Labelled("profile 'A'", null), Labelled("profile 'A'", null), Labelled("profile 'B'", null) },
                new[] { new[] { K3 }, new[] { K3, "carryon@3.0.0" } },
                resident: "3.0.0",
                selected: K3);

            Assert.Equal(new[] { K3 }, reasons.Keys.ToArray());
            Assert.Equal(new[] { "profile 'A'", "profile 'B'", "a savegame", "loaded this session", "shown on its card" }, reasons[K3]);
        }

        [Fact]
        public void Reasons_OnlyForUsedKeys_AndTheSetIsUnchanged()
        {
            List<PurgeCopy> copies = new List<PurgeCopy> { Outside(K3), Copy(K2), Copy(K1) };
            PurgeReference[] references = { Labelled("profile 'Main'", null, K2) };
            IEnumerable<string>[] savegames = { new[] { K3, "carryon@0.5.0" } };

            Dictionary<string, List<string>> reasons = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> with = VersionPurgeRules.UsedKeys(Id, copies, references, savegames, "3.0.0", K3, reasons, new[] { "Home" });
            HashSet<string> without = VersionPurgeRules.UsedKeys(Id, copies, references, savegames, "3.0.0", K3);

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
        /// The live reference as the mods screen builds it (ModsScreenProfileUi.Purge.cs PurgePlanFor): the
        /// applied profile's remembered version, none while a hidden profile is active.
        /// </summary>
        private static PurgeReference LiveReference(IEnumerable<string> live, string appliedProfileRemembered, bool hiddenProfileActive) =>
            new PurgeReference
            {
                DisabledMods = live,
                RememberedKey = hiddenProfileActive ? null : appliedProfileRemembered,
                Label = "the game's mod settings"
            };

        [Fact]
        public void Teepee_OffEverywhere_RememberedMiddle_SavegameOldest_PurgesOnlyTheNewest()
        {
            string[] allOff = { T137, T121, T1010 };
            PurgeReference profile = Labelled("profile 'Main'", T121, allOff);
            PurgeReference live = Labelled("the game's mod settings", T121, allOff);
            Dictionary<string, List<string>> reasons = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            HashSet<string> used = VersionPurgeRules.UsedKeys(
                Teepee, TeepeeCopies(), new[] { profile, live }, new[] { new[] { "othermod@1.0.0", T1010 } }, null, null, reasons, new[] { "Home" });

            Assert.Equal(new[] { T1010, T121 }, used.OrderBy(k => k, StringComparer.Ordinal).ToArray());

            PurgePlan plan = VersionPurgeRules.Plan(TeepeeCopies(), used);
            Assert.Equal(new[] { T137 }, Keys(plan.Purge));
            Assert.Equal(new[] { T121, T1010 }, Keys(plan.Kept));

            Assert.Equal(
                "1.2.1 - profile 'Main'" + OffSuffix + ", the game's mod settings" + OffSuffix + "; 1.0.10 - savegame 'Home'",
                VersionPurgeRules.KeptReasonsText(plan.Kept, reasons));
        }

        [Theory]
        [InlineData(null)]
        [InlineData(T121)]
        public void Teepee_LiveWithoutRememberedKey_TakesTheAppliedProfiles(string selected)
        {
            string[] allOff = { T137, T121, T1010 };
            PurgeReference profile = Labelled("profile 'Main'", T121, allOff);
            IEnumerable<string>[] savegames = { new[] { T1010 } };

            // The old wiring: the live reference had no remembered key, so "off" resolved to the newest.
            PurgeReference oldLive = new PurgeReference { DisabledMods = allOff, Label = "the game's mod settings" };
            HashSet<string> before = VersionPurgeRules.UsedKeys(Teepee, TeepeeCopies(), new[] { profile, oldLive }, savegames, null, selected);
            Assert.Contains(T137, before);

            // The screen now gives it the applied profile's remembered key.
            PurgeReference newLive = LiveReference(allOff, appliedProfileRemembered: T121, hiddenProfileActive: false);
            HashSet<string> used = VersionPurgeRules.UsedKeys(Teepee, TeepeeCopies(), new[] { profile, newLive }, savegames, null, selected);

            Assert.Equal(new[] { T1010, T121 }, used.OrderBy(k => k, StringComparer.Ordinal).ToArray());

            PurgePlan plan = VersionPurgeRules.Plan(TeepeeCopies(), used);
            Assert.Equal(new[] { T137 }, Keys(plan.Purge));
            Assert.Equal(new[] { T121, T1010 }, Keys(plan.Kept));
        }

        [Fact]
        public void Teepee_HiddenProfileActive_LiveHasNoRememberedKey_KeepsTheNewest()
        {
            // Documents the wiring: with a hidden profile applied the live list has no profile to take a
            // remembered version from, so switching it on would use the newest - which then stays.
            string[] allOff = { T137, T121, T1010 };
            PurgeReference live = LiveReference(allOff, appliedProfileRemembered: T121, hiddenProfileActive: true);

            Assert.Null(live.RememberedKey);
            Assert.Equal(new[] { T137 }, VersionPurgeRules.UsedKeys(Teepee, TeepeeCopies(), new[] { live }, null, null, null).ToArray());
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

        [Fact]
        public void NothingToPurgeReason_WithReasons_SaysWhatUsesEach()
        {
            Assert.Equal(
                "Each of its 2 installed versions is still used: 3.0.0 - profile 'Main'; 1.0.0 - savegame 'Home'.",
                VersionPurgeRules.NothingToPurgeReason(2, "  3.0.0 - profile 'Main'; 1.0.0 - savegame 'Home' "));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void NothingToPurgeReason_BlankReasons_IsTheGeneralSentence(string reasons)
        {
            Assert.Equal(VersionPurgeRules.NothingToPurgeReason(3), VersionPurgeRules.NothingToPurgeReason(3, reasons));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        [InlineData(1)]
        public void NothingToPurgeReason_NoneOrOneKept_IgnoresTheReasons(int kept)
        {
            Assert.Equal(VersionPurgeRules.NothingToPurgeReason(kept), VersionPurgeRules.NothingToPurgeReason(kept, "3.0.0 - profile 'Main'"));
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
                Why((K1, new[] { "savegame 'Home'" }), (K3, new[] { "profile 'Main'" + OffSuffix, "shown on its card" })));

            Assert.Equal("3.0.0 - profile 'Main'" + OffSuffix + ", shown on its card; 1.0.0 - savegame 'Home'", text);
        }

        [Fact]
        public void KeptReasonsText_NoReason_IsTheLastCopy()
        {
            Assert.Equal("3.0.0 - the last copy, never removed", VersionPurgeRules.KeptReasonsText(new[] { Copy(K3) }, Why()));
            Assert.Equal("3.0.0 - the last copy, never removed", VersionPurgeRules.KeptReasonsText(new[] { Copy(K3) }, null));
            Assert.Equal("3.0.0 - the last copy, never removed",
                VersionPurgeRules.KeptReasonsText(new[] { Copy(K3) }, Why((K3, Array.Empty<string>()))));
            Assert.Equal("3.0.0 - the last copy, never removed; 1.0.0 - a savegame",
                VersionPurgeRules.KeptReasonsText(new[] { Copy(K3), Copy(K1) }, Why((K1, new[] { "a savegame" }))));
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
        public void KeptReasonsText_IsAscii()
        {
            string text = VersionPurgeRules.KeptReasonsText(new[] { Copy(K3) }, Why((K3, new[] { "savegame 'Café ☃'" })));

            Assert.Equal("3.0.0 - savegame 'Caf? ?'", text);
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

        // ---------------------------------------------------------------- log text

        // Changed intentionally with the bare-id cleanup: the line now also says how many bare ids were
        // replaced and ends "N profile(s) changed" (was "... from the game settings and N profile(s).").

        [Fact]
        public void StaleCleanupLogText_Singular()
        {
            Assert.Equal(
                "[BetterMods] Purge: 'carryon' - removed 1 stale disabled entry from the game settings, replaced 1 bare id by the remaining versions' keys, 2 profile(s) changed.",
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
                + " bare ids by the remaining versions' keys, 1 profile(s) changed.",
                VersionPurgeRules.StaleCleanupLogText(Id, new PurgeKeyCleanup { LiveRemoved = live, BareIdsReplaced = live, ProfilesChanged = 1 }));
        }

        [Fact]
        public void StaleCleanupLogText_BareIdCountIsItsOwn()
        {
            Assert.Equal(
                "[BetterMods] Purge: 'carryon' - removed 0 stale disabled entries from the game settings, replaced 3 bare ids by the remaining versions' keys, 2 profile(s) changed.",
                VersionPurgeRules.StaleCleanupLogText(Id, new PurgeKeyCleanup { BareIdsReplaced = 3, ProfilesChanged = 2 }));
        }

        [Fact]
        public void StaleCleanupLogText_OtherGameVersionOnlyWhenPositive()
        {
            Assert.Equal(
                "[BetterMods] Purge: 'carryon' - removed 2 stale disabled entries from the game settings, replaced 0 bare ids by the remaining versions' keys, 3 profile(s) changed (1 of them for another game version).",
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
                "[BetterMods] Purge: 'carryon' - removed 0 stale disabled entries from the game settings, replaced 0 bare ids by the remaining versions' keys, 0 profile(s) changed.",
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
