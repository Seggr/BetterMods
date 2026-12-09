using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Profiles;
using Xunit;

namespace BetterMods.Tests
{
    public class SharedModRuleTests
    {
        private const string Bare = "bettermods";
        private const string V1 = "bettermods@1.0.0";
        private const string V2 = "bettermods@2.0.0";
        private const string V3 = "bettermods@3.0.0";
        private const string V4 = "bettermods@4.0.0";
        private const string Stale = "bettermods@0.9.0";
        private const string Other = "othermod@1.0.0";

        // ---------------------------------------------------------------- helpers

        private static List<string> L(params string[] entries) => new List<string>(entries);

        /// <summary>Newest first.</summary>
        private static List<string> Both => L(V2, V1);

        private static List<string> Three => L(V3, V2, V1);

        /// <summary>
        /// What the GAME loads, independent of SharedModRule: ModLoader.DisableMods uses an ordinal
        /// HashSet with no trimming, then the newest remaining copy wins.
        /// </summary>
        internal static string GameLoads(IEnumerable<string> live, IEnumerable<string> installedNewestFirst)
        {
            HashSet<string> disabled = new HashSet<string>(live);
            return disabled.Contains(Bare) ? null : installedNewestFirst.FirstOrDefault(k => !disabled.Contains(k));
        }

        /// <summary>Same entries, any order, and no extra duplicates.</summary>
        private static void AssertEntries(IEnumerable<string> actual, params string[] expected)
        {
            Assert.Equal(expected.OrderBy(e => e, StringComparer.Ordinal), actual.OrderBy(e => e, StringComparer.Ordinal));
        }

        private static IEnumerable<List<string>> EveryLiveState()
        {
            string[] possible = { Bare, V1, V2, V3, Stale, Other };
            for (int mask = 0; mask < 1 << possible.Length; mask++)
            {
                yield return possible.Where((_, i) => (mask & (1 << i)) != 0).ToList();
            }
        }

        private static string Show(IEnumerable<string> entries) => "[" + string.Join(", ", entries) + "]";

        // ---------------------------------------------------------------- IsShared / IsSharedEntry

        [Theory]
        [InlineData("bettermods", true)]
        [InlineData("BetterMods", true)]
        [InlineData("bettermods@1.0.0", true)]
        [InlineData("BETTERMODS@1.0.0-rc.1", true)]
        [InlineData(" bettermods@1.0.0 ", true)]
        [InlineData("bettermods@", true)]
        [InlineData("bettermodsx", false)]
        [InlineData("bettermodsx@1.0.0", false)]
        [InlineData("xbettermods@1.0.0", false)]
        [InlineData("better", false)]
        [InlineData("othermod@bettermods", false)]
        [InlineData("@bettermods", false)]
        [InlineData("@1.0.0", false)]
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData(null, false)]
        public void IsSharedEntry_IsBetterModsAndNothingElse(string entry, bool expected)
        {
            // The predicate both world mod list comparisons filter with. The comparisons themselves
            // need game types and are not covered here.
            Assert.Equal(expected, SharedModRule.IsSharedEntry(entry));
        }

        [Theory]
        [InlineData("bettermods", true)]
        [InlineData("BetterMods", true)]
        [InlineData("bettermodsx", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsShared_MatchesTheIdOnly(string modId, bool expected)
        {
            Assert.Equal(expected, SharedModRule.IsShared(modId));
        }

        // ---------------------------------------------------------------- Project

        [Fact]
        public void Project_DisagreeingProfiles_AllTakeTheLiveState_AndRepeatingChangesNothing()
        {
            List<string> live = L("liveonly@1.0.0", V1);
            foreach (List<string> profile in new[] { L(Other), L(Other, V2), L(Bare, Other, V1, V2), L(V1, Other) })
            {
                List<string> once = SharedModRule.Project(profile, live);

                AssertEntries(once, Other, V1);
                Assert.Equal(once, SharedModRule.Project(once, live));
                Assert.True(SharedModRule.InStep(once, live));
            }
        }

        [Fact]
        public void Project_LiveBareId_SwitchesOffAProfileThatHadItOn()
        {
            List<string> profile = SharedModRule.Project(L(V1), L(Bare));

            AssertEntries(profile, Bare);
            Assert.Null(SharedModRule.SelectedKey(profile, Both));
        }

        [Fact]
        public void Project_ExternalNewerVersion_IsNotDisabledByAnOldPin()
        {
            List<string> profile = SharedModRule.Project(L(Other, V2), L());

            AssertEntries(profile, Other);
            Assert.Equal(V2, SharedModRule.SelectedKey(profile, Both));
        }

        [Fact]
        public void Project_ThreeInstalled_ExternalNewestWinsOverAStoredPin()
        {
            List<string> profile = SharedModRule.Project(L(V3, V2), L(V1));

            AssertEntries(profile, V1);
            Assert.Equal(V3, SharedModRule.SelectedKey(profile, Three));
        }

        [Fact]
        public void Project_KeepsOtherEntriesTextOrderAndDuplicates()
        {
            List<string> profile = L("Zeta@1", V2, " alpha ", "bettermodsx", "Zeta@1", "@broken", "bettermodsx@1.0.0");

            List<string> projected = SharedModRule.Project(profile, L(V1, "liveonly"));

            Assert.Equal(
                new[] { "Zeta@1", " alpha ", "bettermodsx", "Zeta@1", "@broken", "bettermodsx@1.0.0" },
                projected.Where(e => !SharedModRule.IsSharedEntry(e)));
            AssertEntries(projected.Where(SharedModRule.IsSharedEntry), V1);
        }

        [Fact]
        public void Project_CopiesLiveEntriesVerbatim_OnceEach()
        {
            AssertEntries(
                SharedModRule.Project(L(), L(V1, V1, Stale, "BetterMods@2.0.0")),
                V1, Stale, "BetterMods@2.0.0");
        }

        [Fact]
        public void Project_NullInputs_AreEmpty()
        {
            Assert.Empty(SharedModRule.Project(null, null));
            AssertEntries(SharedModRule.Project(null, L(V1, Other)), V1);
            AssertEntries(SharedModRule.Project(L(V1, Other), null), Other);
        }

        // ---------------------------------------------------------------- InStep

        [Fact]
        public void InStep_IgnoresOrderDuplicatesAndOtherMods()
        {
            Assert.True(SharedModRule.InStep(L(V1, Other, Bare), L(Bare, V1, V1, "another")));
            Assert.True(SharedModRule.InStep(null, L(Other)));
        }

        [Fact]
        public void InStep_SeesEveryRealDifference()
        {
            Assert.False(SharedModRule.InStep(L(V1), L(V2)));
            Assert.False(SharedModRule.InStep(L(V1), L(V1, Bare)));
            Assert.False(SharedModRule.InStep(L(), L(V1)));
            // The game matches exactly, so a copy in another case is not a copy.
            Assert.False(SharedModRule.InStep(L("BetterMods@1.0.0"), L(V1)));
        }

        // ---------------------------------------------------------------- IsDisabled

        [Theory]
        // Versioned entries: exactly the key.
        [InlineData("bettermods@2.0.0", V2, true)]
        [InlineData("BetterMods@2.0.0", V2, false)]
        [InlineData(" bettermods@2.0.0", V2, false)]
        [InlineData("bettermods@2.0.0 ", V2, false)]
        [InlineData("bettermods@1.0.0", V2, false)]
        [InlineData("bettermods@2.0.0-rc.1", V2, false)]
        [InlineData("bettermods@2.0.0-RC.1", "bettermods@2.0.0-rc.1", false)]
        [InlineData("bettermods@", V2, false)]
        [InlineData("bettermodsx@2.0.0", V2, false)]
        // Bare entries: exactly the key's id, whatever the version.
        [InlineData("bettermods", V1, true)]
        [InlineData("bettermods", V2, true)]
        [InlineData("BetterMods", V2, false)]
        [InlineData(" bettermods", V2, false)]
        [InlineData("bettermods ", V2, false)]
        [InlineData("bettermodsx", V2, false)]
        // The key is taken exactly as well.
        [InlineData("bettermods", "BetterMods@2.0.0", false)]
        [InlineData("BetterMods", "BetterMods@2.0.0", true)]
        [InlineData("BetterMods@2.0.0", "BetterMods@2.0.0", true)]
        [InlineData("bettermods@2.0.0", " bettermods@2.0.0", false)]
        [InlineData("bettermods", "bettermods", true)]
        [InlineData("bettermods@2.0.0", "bettermods", false)]
        [InlineData("", V2, false)]
        [InlineData(null, V2, false)]
        public void IsDisabled_MatchesExactlyLikeTheGame(string entry, string key, bool expected)
        {
            Assert.Equal(expected, SharedModRule.IsDisabled(L(entry), key));
            Assert.Equal(expected, SharedModRule.IsDisabled(L(null, Other, entry, ""), key));
        }

        [Fact]
        public void IsDisabled_NullOrEmptyInputs_AreNotDisabled()
        {
            Assert.False(SharedModRule.IsDisabled(null, V2));
            Assert.False(SharedModRule.IsDisabled(L(), V2));
            Assert.False(SharedModRule.IsDisabled(L(V2, null), null));
            Assert.False(SharedModRule.IsDisabled(null, null));
        }

        // ---------------------------------------------------------------- SelectedKey

        [Fact]
        public void SelectedKey_LiveExactDisable_BeatsAnExternalNewerVersion()
        {
            Assert.Equal(V1, SharedModRule.SelectedKey(L(V2), Both));
        }

        [Fact]
        public void SelectedKey_OneInstalled()
        {
            Assert.Equal(V1, SharedModRule.SelectedKey(L(), L(V1)));
            Assert.Equal(V1, SharedModRule.SelectedKey(L(V2), L(V1)));
            Assert.Null(SharedModRule.SelectedKey(L(V1), L(V1)));
            Assert.Null(SharedModRule.SelectedKey(L(Bare), L(V1)));
        }

        [Fact]
        public void SelectedKey_NoneInstalled_IsNull()
        {
            Assert.Null(SharedModRule.SelectedKey(L(), L()));
            Assert.Null(SharedModRule.SelectedKey(null, null));
        }

        [Fact]
        public void SelectedKey_PrereleaseAndReleaseAreDifferentVersions()
        {
            const string rc = "bettermods@2.0.0-rc.1";

            Assert.Equal(rc, SharedModRule.SelectedKey(L(V2), L(V2, rc, V1)));
            Assert.Equal(V2, SharedModRule.SelectedKey(L(rc), L(V2, rc, V1)));
        }

        [Fact]
        public void SelectedKey_MalformedDuplicateStaleAndSimilarEntries_DisableNothing()
        {
            List<string> live = L(
                null, "", "  ", "@", "@2.0.0", "bettermods@", Stale, Stale, "bettermodsx", "bettermodsx@2.0.0", "bettermods@2");

            Assert.Equal(V2, SharedModRule.SelectedKey(live, Both));
        }

        [Fact]
        public void SelectedKey_EveryLiveState_IsWhatTheGameLoads()
        {
            foreach (List<string> live in EveryLiveState())
            {
                string expected = GameLoads(live, Three);
                string actual = SharedModRule.SelectedKey(live, Three);
                Assert.True(expected == actual, $"live {Show(live)}: game loads {expected ?? "none"}, got {actual ?? "none"}");
            }
        }

        [Theory]
        [InlineData("BetterMods")]
        [InlineData("BetterMods@2.0.0")]
        [InlineData(" bettermods ")]
        [InlineData(" bettermods@2.0.0 ")]
        public void SelectedKey_EntryTheGameDoesNotMatch_IsStillWhatTheGameLoads(string entry)
        {
            Assert.Equal(GameLoads(L(entry), Both), SharedModRule.SelectedKey(L(entry), Both));
        }

        // ---------------------------------------------------------------- Select

        [Fact]
        public void Select_Pick1_WhenAlreadySelected_KeepsOnly2Disabled_AndReportsNoChange()
        {
            List<string> live = L(V2);
            List<string> result = SharedModRule.Select(live, Both, V1);

            AssertEntries(result, V2);
            Assert.True(SharedModRule.InStep(live, result));
        }

        [Fact]
        public void Select_TurnOnFromBareId_WithVersion2Selected()
        {
            AssertEntries(SharedModRule.Select(L(Bare, Other), Both, V2), Other, V1);
        }

        [Fact]
        public void Select_EveryLiveState_PickingAVersionMakesTheGameLoadIt()
        {
            foreach (List<string> live in EveryLiveState())
            {
                foreach (string pick in Three)
                {
                    List<string> result = SharedModRule.Select(live, Three, pick);
                    string[] expected = live.Where(e => e == Stale || e == Other).Concat(Three.Where(k => k != pick)).ToArray();

                    AssertEntries(result, expected);
                    Assert.Equal(pick, GameLoads(result, Three));
                    Assert.Equal(pick, SharedModRule.SelectedKey(result, Three));
                    Assert.True(SharedModRule.InStep(result, SharedModRule.Select(result, Three, pick)));
                }
            }
        }

        [Fact]
        public void Select_EveryLiveState_OffDisablesEveryVersion_AndWritesNoBareId()
        {
            foreach (List<string> live in EveryLiveState())
            {
                List<string> result = SharedModRule.Select(live, Three, null);
                // A live bare id is cleared: the per-version keys say everything.
                string[] expected = live.Where(e => e == Stale || e == Other).Concat(Three).ToArray();

                AssertEntries(result, expected);
                Assert.Null(GameLoads(result, Three));
                Assert.True(SharedModRule.InStep(result, SharedModRule.Select(result, Three, null)));
            }
        }

        [Fact]
        public void Select_OneInstalled_OffThenOn()
        {
            List<string> off = SharedModRule.Select(L(Other), L(V1), null);

            AssertEntries(off, Other, V1);
            Assert.Null(GameLoads(off, L(V1)));
            AssertEntries(SharedModRule.Select(off, L(V1), V1), Other);
        }

        [Fact]
        public void Select_NoneInstalled_OffLeavesTheLiveListUnchanged()
        {
            // Nothing to disable, so nothing is written - no bare id either.
            AssertEntries(SharedModRule.Select(L(Other), L(), null), Other);
            Assert.Empty(SharedModRule.Select(null, null, null));
            Assert.Empty(SharedModRule.Select(L(), null, null));
        }

        [Fact]
        public void Select_OffWithNoVersionKey_ReturnsAnUnchangedCopy_KeepingALiveBareId()
        {
            // Dropping the bare id here would switch BetterMods ON; the caller refuses this case.
            string[] before = { Bare, Other, Stale, "BetterMods", " bettermods@2.0.0 ", "", null };

            foreach (List<string> keys in new[] { null, L(), L(Bare), L(Bare, "BetterMods", "", null, "  "), L("bettermodsx@1.0.0", Other) })
            {
                List<string> live = L(before);
                List<string> result = SharedModRule.Select(live, keys, null);

                Assert.NotSame(live, result);
                Assert.Equal(before, result);
                Assert.Equal(before, live);
            }
        }

        [Fact]
        public void Select_ABareIdAmongTheKeys_IsIgnored_AndNeverWritten()
        {
            AssertEntries(SharedModRule.Select(L(Other), L(Bare, V2, V1), null), Other, V2, V1);
            AssertEntries(SharedModRule.Select(L(Other), L(V2, Bare, V1), V1), Other, V2);
            AssertEntries(SharedModRule.Select(L(Bare, Other), L(Bare, V1), V1), Other);
            AssertEntries(SharedModRule.Select(L(Bare, Other), L("BetterMods", V1), null), Other, V1);
        }

        [Fact]
        public void Select_EveryLiveStateAndChoice_NeverWritesABareId()
        {
            List<string> failures = new List<string>();
            List<List<string>> keySets = new List<List<string>> { Three, Both, L(V1), L(Bare, V2, V1), L("BetterMods@2.0.0", V2) };

            foreach (List<string> live in EveryLiveState())
            {
                foreach (List<string> keys in keySets)
                {
                    foreach (string pick in keys.Where(k => k != Bare).Cast<string>().Append(null))
                    {
                        List<string> result = SharedModRule.Select(live, keys, pick);
                        int bareBefore = live.Count(BareIdRules.IsBareId);
                        int bareAfter = result.Count(BareIdRules.IsBareId);

                        // Never adds one; only ever keeps one that was there, and only when nothing was written.
                        bool ok = bareAfter <= bareBefore && (bareAfter == 0 || result.SequenceEqual(live));
                        if (!ok) failures.Add($"live {Show(live)}, keys {Show(keys)}, pick {pick ?? "off"}: {Show(result)}");
                    }
                }
            }

            Assert.True(failures.Count == 0, failures.Count + " wrong:\n" + string.Join("\n", failures.Take(20)));
        }

        [Fact]
        public void Select_PicksAPrereleaseWithoutTouchingItsRelease()
        {
            const string rc = "bettermods@2.0.0-rc.1";
            List<string> installed = L(V2, rc, V1);

            List<string> result = SharedModRule.Select(L(), installed, rc);

            AssertEntries(result, V2, V1);
            Assert.Equal(rc, GameLoads(result, installed));
        }

        [Fact]
        public void Select_RewritesMiscasedPaddedAndDuplicateEntriesIntoExactOnes()
        {
            List<string> live = L("BetterMods", " bettermods@1.0.0 ", "BETTERMODS@2.0.0", V1, V1, Other);

            AssertEntries(SharedModRule.Select(live, Both, V2), Other, V1);
            AssertEntries(SharedModRule.Select(live, Both, null), Other, V1, V2);
        }

        [Fact]
        public void Select_KeysThatDifferOnlyByCase_AreSeparateCopies()
        {
            const string upper = "BetterMods@2.0.0";
            List<string> keys = L(V2, upper, V1);

            List<string> lower = SharedModRule.Select(L(Other), keys, V2);
            AssertEntries(lower, Other, upper, V1);
            Assert.False(SharedModRule.IsDisabled(lower, V2));

            List<string> other = SharedModRule.Select(lower, keys, upper);
            AssertEntries(other, Other, V2, V1);
            Assert.False(SharedModRule.IsDisabled(other, upper));

            List<string> off = SharedModRule.Select(other, keys, null);
            AssertEntries(off, Other, V2, upper, V1);
            Assert.All(keys, key => Assert.True(SharedModRule.IsDisabled(off, key)));
        }

        [Fact]
        public void Select_LeavesMalformedAndSimilarEntriesAlone()
        {
            string[] rest = { "", "@", "@2.0.0", "bettermodsx", "bettermodsx@2.0.0", Other, Other };

            AssertEntries(SharedModRule.Select(rest, Both, V2), rest.Append(V1).ToArray());
        }

        // ---------------------------------------------------------------- Install

        [Fact]
        public void Install_WhenOn_SelectsTheNewVersion()
        {
            AssertEntries(SharedModRule.Install(L(), L(V1), V2, false, out bool on), V1);
            Assert.True(on);
        }

        [Fact]
        public void Install_AnOlderVersionWhenOn_IsARollback()
        {
            List<string> result = SharedModRule.Install(L(Other), L(V2), V1, false, out bool on);

            AssertEntries(result, Other, V2);
            Assert.True(on);
            Assert.Equal(V1, GameLoads(result, Both));
        }

        [Fact]
        public void Install_WhenOff_StaysOff_AndTurningOnThenSelectsIt()
        {
            List<string> off = SharedModRule.Install(L(Bare, V1), L(V1), V2, false, out bool on);

            AssertEntries(off, Bare, V1, V2);
            Assert.False(on);
            AssertEntries(SharedModRule.Select(off, Both, V2), V1);
        }

        [Fact]
        public void Install_WhenOffWithoutTheBareId_StaysOff()
        {
            // Only the one installed version is disabled: that is off as well.
            AssertEntries(SharedModRule.Install(L(V1), L(V1), V2, false, out bool on), V1, V2);
            Assert.False(on);
            AssertEntries(SharedModRule.Install(L(V2), L(V2), V1, false, out on), V1, V2);
            Assert.False(on);
        }

        [Fact]
        public void Install_WhenOff_ButAskedToEnable_SelectsIt()
        {
            AssertEntries(SharedModRule.Install(L(Bare, V1), L(V1), V2, true, out bool on), V1);
            Assert.True(on);
        }

        [Fact]
        public void Install_WhenOff_AndAlreadyDisabled_ReportsNoChange()
        {
            List<string> live = L(Bare, V1, V2);
            List<string> result = SharedModRule.Install(live, L(V1), V2, false, out bool on);

            Assert.False(on);
            AssertEntries(result, Bare, V1, V2);
            Assert.True(SharedModRule.InStep(live, result));
        }

        [Fact]
        public void Install_WhenOn_ClearsAStaleDisableForThatVersion()
        {
            AssertEntries(SharedModRule.Install(L(V2, Stale), L(V1), V2, false, out bool on), V1, Stale);
            Assert.True(on);
        }

        [Fact]
        public void Install_EveryLiveState_SelectsTheNewVersionOrStaysOff()
        {
            foreach (List<string> live in EveryLiveState())
            {
                bool wasOn = GameLoads(live, Three) != null;
                List<string> result = SharedModRule.Install(live, Three, V4, false, out bool on);

                Assert.Equal(wasOn, on);
                Assert.Equal(wasOn ? V4 : null, GameLoads(result, L(V4, V3, V2, V1)));
                Assert.Equal(live.Contains(Other), result.Contains(Other));
                Assert.Equal(live.Contains(Stale), result.Contains(Stale));
            }
        }

        [Fact]
        public void Install_TheSelectedVersionAgain_WithVersion2Disabled_KeepsItSelected()
        {
            // Live @2 with 1 and 2 installed: 1 is selected, so BetterMods is on.
            List<string> result = SharedModRule.Install(L(V2), Both, V1, false, out bool on);

            AssertEntries(result, V2);
            Assert.True(on);
        }

        [Fact]
        public void Install_AnInstalledVersionAgain_EveryLiveState_SelectsItOrStaysOff()
        {
            List<string> failures = new List<string>();
            foreach (List<string> live in EveryLiveState())
            {
                foreach (string again in Three)
                {
                    string expected = GameLoads(live, Three) == null ? null : again;
                    string actual = GameLoads(SharedModRule.Install(live, Three, again, false, out _), Three);
                    if (actual != expected) failures.Add($"live {Show(live)}, install {again}: {actual ?? "off"}, not {expected ?? "off"}");
                }
            }

            Assert.True(failures.Count == 0, failures.Count + " wrong:\n" + string.Join("\n", failures));
        }

        [Fact]
        public void Install_NoneInstalled_LiveDisablesNothing_DoesNotSwitchItOff()
        {
            // Nothing in the live setting switches BetterMods off, so an install must not either.
            List<string> result = SharedModRule.Install(L(Other), L(), V2, false, out bool on);

            AssertEntries(result, Other);
            Assert.True(on);
        }

        [Fact]
        public void Install_NoneInstalled_LiveBareId_StaysOff()
        {
            AssertEntries(SharedModRule.Install(L(Bare), null, V2, false, out bool on), Bare, V2);
            Assert.False(on);
        }

        [Theory]
        [InlineData("BetterMods@2.0.0")]
        [InlineData(" bettermods@2.0.0 ")]
        public void Install_WhenOff_AnEntryTheGameDoesNotMatch_StillStaysOff(string unmatched)
        {
            // Off because the only installed version is disabled. The unmatched entry does not
            // disable version 2 in the game, so the exact key has to be written.
            List<string> live = L(V1, unmatched);
            Assert.Null(GameLoads(live, L(V1)));

            List<string> result = SharedModRule.Install(live, L(V1), V2, false, out bool on);

            Assert.False(on);
            Assert.Null(GameLoads(result, Both));
        }

        [Theory]
        [InlineData(Stale)]
        [InlineData("BetterMods")]
        [InlineData("BetterMods@2.0.0")]
        [InlineData(" bettermods@2.0.0 ")]
        [InlineData(V2)]
        public void Install_NoneInstalled_AnyLiveEntry_StaysOff(string entry)
        {
            List<string> result = SharedModRule.Install(L(entry, Other), L(), V2, false, out bool on);

            Assert.False(on);
            Assert.Null(GameLoads(result, L(V2)));
            AssertEntries(result, new[] { entry, Other, V2 }.Distinct().ToArray());
        }

        [Theory]
        [InlineData(Bare)]
        [InlineData(Stale)]
        [InlineData("BetterMods")]
        [InlineData("BetterMods@2.0.0")]
        [InlineData(V2)]
        public void Install_NoneInstalled_AskedToEnable_IsOnWhateverTheEntry(string entry)
        {
            List<string> result = SharedModRule.Install(L(entry, Other), L(), V2, true, out bool on);

            Assert.True(on);
            Assert.Equal(V2, GameLoads(result, L(V2)));
            Assert.Contains(Other, result);
        }

        [Fact]
        public void Install_BlankVersion_ChangesNothing()
        {
            foreach (string blank in new[] { null, "", "  " })
            {
                AssertEntries(SharedModRule.Install(L(V1, Other), Both, blank, false, out _), V1, Other);
            }
        }

        // ---------------------------------------------------------------- InstallOnly

        [Fact]
        public void InstallOnly_NewKey_EveryLiveState_IsDisabled_AndChangesNothingElse()
        {
            foreach (List<string> live in EveryLiveState())
            {
                List<string> before = new List<string>(live);
                List<string> result = SharedModRule.InstallOnly(live, Three, V4);

                // Everything that was there, in its place, and the new key once.
                Assert.Equal(before.Append(V4), result);
                Assert.Equal(before, live);

                // The newest copy by far, and still the game loads what it loaded before.
                Assert.True(GameLoads(before, Three) == GameLoads(result, L(V4, V3, V2, V1)), Show(before));
            }
        }

        [Fact]
        public void InstallOnly_AnOlderNewKey_IsDisabledToo()
        {
            List<string> result = SharedModRule.InstallOnly(L(V3, Other), L(V3, V2), V1);

            Assert.Equal(L(V3, Other, V1), result);
            Assert.Equal(V2, GameLoads(result, Three));

            // V2 is turned off afterwards: V1 does not take its place.
            Assert.Null(GameLoads(result.Append(V2), Three));
        }

        [Fact]
        public void InstallOnly_WhenOff_StaysOff_AndTheNewCopyCanBePickedLater()
        {
            List<string> off = SharedModRule.InstallOnly(L(Bare, V1, Other), L(V1), V2);

            Assert.Equal(L(Bare, V1, Other, V2), off);
            Assert.Null(GameLoads(off, Both));

            List<string> picked = SharedModRule.Select(off, Both, V2);
            AssertEntries(picked, Other, V1);
            Assert.Equal(V2, GameLoads(picked, Both));
        }

        [Fact]
        public void InstallOnly_AlreadyDisabled_ChangesNothing()
        {
            // A new copy whose entry was left behind, an existing one, and both with the bare id.
            Assert.Equal(L(V2, Other), SharedModRule.InstallOnly(L(V2, Other), L(V1), V2));
            Assert.Equal(L(V2, Other), SharedModRule.InstallOnly(L(V2, Other), Both, V2));
            Assert.Equal(L(Bare, V2), SharedModRule.InstallOnly(L(Bare, V2), L(V1), V2));
            Assert.Equal(L(Bare, V2), SharedModRule.InstallOnly(L(Bare, V2), Both, V2));
        }

        /// <summary>
        /// Entries are per version, so another copy of an installed version shares its entry.
        /// Disabling it would turn off the player's own copy too, and BetterMods if no other is on.
        /// </summary>
        [Theory]
        [InlineData(V2, V1, V1)] // V1 is the only one on
        [InlineData(Stale, V1, V2)] // both are on, and V2 is selected
        [InlineData(Stale, V2, V2)] // the selected one again
        [InlineData(V2, V2, V1)] // disabled, and the newest
        [InlineData(Bare, V1, null)] // BetterMods is off
        public void InstallOnly_ExistingKey_KeepsItsStateAndTheList(string disabled, string key, string loads)
        {
            List<string> result = SharedModRule.InstallOnly(L(disabled, Other), Both, key);

            Assert.Equal(L(disabled, Other), result);
            Assert.Equal(loads, GameLoads(result, Both));
        }

        [Fact]
        public void InstallOnly_TheOnlyInstalledVersionAgain_KeepsItOnOrOff()
        {
            Assert.Empty(SharedModRule.InstallOnly(L(), L(V1), V1));
            Assert.Equal(L(V1), SharedModRule.InstallOnly(L(V1), L(V1), V1));
            Assert.Equal(L(Bare, V1), SharedModRule.InstallOnly(L(Bare, V1), L(V1), V1));
        }

        [Fact]
        public void InstallOnly_ExistingKey_EveryLiveState_ChangesNothing()
        {
            foreach (List<string> live in EveryLiveState())
            {
                List<string> before = new List<string>(live);

                foreach (string key in Three)
                {
                    List<string> result = SharedModRule.InstallOnly(live, Three, key);

                    Assert.Equal(before, result);
                    Assert.Equal(before, live);
                    Assert.True(SharedModRule.IsDisabled(before, key) == SharedModRule.IsDisabled(result, key), Show(before));
                    Assert.True(GameLoads(before, Three) == GameLoads(result, Three), Show(before));
                }
            }
        }

        [Theory]
        [InlineData("BetterMods@2.0.0-rc.1")]
        [InlineData("bettermods@2.0.0-RC.1")]
        [InlineData(" bettermods@2.0.0-rc.1 ")]
        [InlineData("bettermods@2.0.0")]
        public void InstallOnly_SimilarEntriesAndKeys_DoNotCount(string similar)
        {
            const string key = "bettermods@2.0.0-rc.1";

            // The game matches exactly, so only exactly this key disables this copy.
            Assert.Equal(L(similar, key), SharedModRule.InstallOnly(L(similar), L(V1), key));
            Assert.Equal(L(Other, key), SharedModRule.InstallOnly(L(Other), L(similar, V1), key));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" \t")]
        public void InstallOnly_BlankKey_ChangesNothing(string blank)
        {
            Assert.Equal(L(V1, Other), SharedModRule.InstallOnly(L(V1, Other), Both, blank));
            Assert.Equal(L(V1, Other), SharedModRule.InstallOnly(L(V1, Other), null, blank));
            Assert.Empty(SharedModRule.InstallOnly(null, Both, blank));
        }

        [Fact]
        public void InstallOnly_NullLists_AreEmpty()
        {
            Assert.Equal(L(V2), SharedModRule.InstallOnly(null, L(V1), V2));
            Assert.Equal(L(V2), SharedModRule.InstallOnly(null, null, V2));
            Assert.Equal(L(V1, V2), SharedModRule.InstallOnly(L(V1), null, V2));
            Assert.Equal(L(V2), SharedModRule.InstallOnly(L(), L(null, "", " "), V2));
        }

        [Fact]
        public void InstallOnly_KeepsOddEntries_AndChangesNoInputs()
        {
            string[] liveBefore = { "BetterMods", V1, V1, Other, Other, " bettermods@2.0.0 ", "", null };
            string[] keysBefore = { V2, V1, V1, null };
            List<string> live = L(liveBefore);
            List<string> keys = L(keysBefore);

            foreach (string key in new[] { V3, V1, V2, null, "" })
            {
                List<string> result = SharedModRule.InstallOnly(live, keys, key);

                Assert.NotSame(live, result);
                Assert.Equal(liveBefore, result.Take(liveBefore.Length));
                Assert.Equal(liveBefore, live);
                Assert.Equal(keysBefore, keys);
            }
        }

        // ---------------------------------------------------------------- purity

        [Fact]
        public void NothingChangesItsInputs()
        {
            string[] liveBefore = { "BetterMods", V1, V1, Other, " bettermods@2.0.0 ", "", null };
            string[] keysBefore = { V2, V1, V1 };
            List<string> live = L(liveBefore);
            List<string> keys = L(keysBefore);

            List<List<string>> results = new List<List<string>>
            {
                SharedModRule.Project(live, live),
                SharedModRule.Select(live, keys, V2),
                SharedModRule.Select(live, keys, null),
                SharedModRule.Select(live, null, null),
                SharedModRule.Install(live, keys, V3, false, out _),
                SharedModRule.Install(live, keys, V3, true, out _),
                SharedModRule.Install(live, keys, null, false, out _)
            };
            SharedModRule.SelectedKey(live, keys);
            SharedModRule.InStep(live, keys);

            Assert.Equal(liveBefore, live);
            Assert.Equal(keysBefore, keys);
            Assert.All(results, r => Assert.NotSame(live, r));
        }

        // ---------------------------------------------------------------- sequences

        /// <summary>
        /// Three disagreeing profiles, mirrored after each step. Models ProfileStore's order of
        /// calls; it does not exercise ProfileStore.
        /// </summary>
        private sealed class Session
        {
            private const string Running = "1.0.0";

            private static readonly string[][] Others =
            {
                new string[0],
                new[] { Other, "bettermodsx" },
                new[] { "zeta@1", "bettermodsx@2.0.0", "alpha" }
            };

            private readonly List<string>[] profiles =
            {
                L(V2), L(Other, Bare, "bettermodsx"), L("zeta@1", V1, "bettermodsx@2.0.0", V3, "alpha")
            };

            private List<string> live = L("liveonly@1.0.0");
            private List<string> installed = L(V1);

            /// <summary>A file added by something else: the live setting is not written.</summary>
            public void External(string key)
            {
                installed = installed.Append(key).OrderByDescending(k => Version.Parse(VersionOf(k))).ToList();
            }

            public void Install(string key)
            {
                live = SharedModRule.Install(live, installed, key, false, out _);
                External(key);
            }

            public void Pick(string key) => live = SharedModRule.Select(live, installed, key);

            public void Off() => Pick(null);

            private static string VersionOf(string key) => key.Substring(key.IndexOf('@') + 1);

            public void Check(string step, string expected)
            {
                Assert.True(expected == GameLoads(live, installed), step + ": live " + Show(live));
                Assert.Equal(expected, SharedModRule.SelectedKey(live, installed));
                Assert.Contains("liveonly@1.0.0", live);

                for (int i = 0; i < profiles.Length; i++)
                {
                    profiles[i] = SharedModRule.Project(profiles[i], live);

                    Assert.True(SharedModRule.InStep(profiles[i], live), step + ": profile " + i);
                    Assert.Equal(profiles[i], SharedModRule.Project(profiles[i], live));
                    Assert.Equal(Others[i], profiles[i].Where(e => !SharedModRule.IsSharedEntry(e)));
                    // What an older BetterMods would apply from this profile.
                    Assert.Equal(expected, GameLoads(profiles[i], installed));
                }

                // The running copy's re-arm rule agrees: it stays off exactly while BetterMods is off.
                Assert.Equal(expected == null, SelfDisableRule.StaysOffOnRearm(live, Bare, Running, installed.Select(VersionOf)));
            }
        }

        [Fact]
        public void Sequence_UpdateRollbackOffOn_KeepsEveryProfileInStep()
        {
            Session s = new Session();
            s.Check("start", V1);

            for (int round = 1; round <= 3; round++)
            {
                if (round == 1) s.Install(V2);
                else s.Pick(V2);
                s.Check(round + " update to 2", V2);

                s.Pick(V1);
                s.Check(round + " roll back to 1", V1);

                s.Off();
                s.Check(round + " off", null);

                s.Off();
                s.Check(round + " off again", null);

                s.Pick(V1);
                s.Check(round + " on", V1);
            }
        }

        [Fact]
        public void Sequence_InstallsWhileOnAndOff_AndFromOutside()
        {
            const string v5 = "bettermods@5.0.0";
            const string v6 = "bettermods@6.0.0";

            Session s = new Session();
            s.Check("start", V1);

            s.Install(V3);
            s.Check("update to 3", V3);

            s.Install(V2);
            s.Check("install older 2", V2);

            s.Off();
            s.Check("off", null);

            s.Install(V4);
            s.Check("install 4 while off", null);

            s.Pick(V4);
            s.Check("on", V4);

            s.Pick(V1);
            s.Check("roll back to 1", V1);

            s.External(v5);
            s.Check("one-click install of 5", v5);

            s.Off();
            s.Check("off", null);

            // No bare id is written any more, so a copy added from outside while off has no entry
            // and the game loads it - as it would any other mod's new copy.
            s.External(v6);
            s.Check("one-click install of 6 while off loads it", v6);

            s.Off();
            s.Check("off again", null);

            s.Pick(v6);
            s.Check("on with 6", v6);
        }
    }
}
