using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Profiles;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// <see cref="BareIdRules"/>: bare ids are read, never written, and replaced by the keys of the
    /// installed copies. ProfileStore.MigrateBareIds itself needs game types and is not run; the last
    /// section models its order of calls.
    /// </summary>
    public class BareIdRulesTests
    {
        private static List<string> L(params string[] entries) => new List<string>(entries);

        // ---------------------------------------------------------------- IsBareId

        [Theory]
        [InlineData("foo", true)]
        [InlineData("Foo", true)]
        [InlineData(" foo ", true)]
        [InlineData("bettermods", true)]
        [InlineData("foo@1.0.0", false)]
        [InlineData("foo@", false)]
        [InlineData("@1.0.0", false)]
        [InlineData("@", false)]
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData("\t", false)]
        [InlineData(null, false)]
        public void IsBareId_NonBlankWithNoAt(string entry, bool expected)
        {
            Assert.Equal(expected, BareIdRules.IsBareId(entry));
        }

        // ---------------------------------------------------------------- ReplaceBareIds

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Replace_BareId_TakesItsPlace_AsTheKeyOfEveryInstalledCopy(bool ignoreCase)
        {
            List<string> result = BareIdRules.ReplaceBareIds(
                L("a@1", "foo", "b@1"), L("foo@2.0.0", "bar@1.0.0", "foo@1.0.0"), ignoreCase, out List<string> replaced);

            Assert.Equal(L("a@1", "foo@2.0.0", "foo@1.0.0", "b@1"), result);
            Assert.Equal(L("foo"), replaced);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Replace_KeyAlreadyListed_IsNotAddedTwice(bool ignoreCase)
        {
            List<string> result = BareIdRules.ReplaceBareIds(
                L("foo@1", "foo", "foo"), L("foo@2", "foo@1", "foo@2"), ignoreCase, out List<string> replaced);

            Assert.Equal(L("foo@1", "foo@2"), result);
            Assert.Equal(L("foo", "foo"), replaced);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Replace_BareIdWithNoInstalledCopy_IsDropped(bool ignoreCase)
        {
            List<string> result = BareIdRules.ReplaceBareIds(L("foo", "a@1"), L("bar@1", "foobar@1"), ignoreCase, out List<string> replaced);

            Assert.Equal(L("a@1"), result);
            Assert.Equal(L("foo"), replaced);
        }

        [Fact]
        public void Replace_ExactMatch_BareIdInAnotherCaseOrPadded_IsDropped()
        {
            // The game's match: "Foo" and " foo" keep nothing off, so nothing replaces them.
            List<string> result = BareIdRules.ReplaceBareIds(L("Foo", " foo", "x@1"), L("foo@1", "foo@2"), false, out List<string> replaced);

            Assert.Equal(L("x@1"), result);
            Assert.Equal(L("Foo", " foo"), replaced);
        }

        [Fact]
        public void Replace_ExactMatch_KeysInAnotherCaseAreOtherCopies()
        {
            Assert.Equal(L("FOO@1", "foo@1"), BareIdRules.ReplaceBareIds(L("FOO@1", "foo"), L("foo@1"), false, out _));
        }

        [Fact]
        public void Replace_IgnoreCase_TrimsAndMatchesAnyCase()
        {
            List<string> result = BareIdRules.ReplaceBareIds(L(" Foo ", "x@1"), L("foo@1", " FOO@2 ", "bar@1"), true, out List<string> replaced);

            Assert.Equal(L("foo@1", "FOO@2", "x@1"), result);
            Assert.Equal(L(" Foo "), replaced);
        }

        [Fact]
        public void Replace_IgnoreCase_AKeyListedInAnotherCaseOrPadded_IsNotAddedAgain()
        {
            List<string> result = BareIdRules.ReplaceBareIds(L("FOO@1", " foo@2 ", "foo"), L("foo@1", "foo@2", "foo@3"), true, out _);

            // The other entries keep their text; only the missing copy is added.
            Assert.Equal(L("FOO@1", " foo@2 ", "foo@3"), result);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Replace_BlankOrAtlessInstalledKeys_AreIgnored(bool ignoreCase)
        {
            List<string> result = BareIdRules.ReplaceBareIds(
                L("foo", "a@1"), L(null, "", "  ", "foo", "@1", "foo@1"), ignoreCase, out List<string> replaced);

            Assert.Equal(L("foo@1", "a@1"), result);
            Assert.Equal(L("foo"), replaced);

            Assert.Equal(L("a@1"), BareIdRules.ReplaceBareIds(L("foo", "a@1"), L(null, "", "foo", "@1"), ignoreCase, out _));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Replace_NoBareId_ReturnsAnEqualCopy_AndReplacesNothing(bool ignoreCase)
        {
            List<string> entries = L("a@1", null, "", "  ", "B@2", "@x");
            List<string> result = BareIdRules.ReplaceBareIds(entries, L("a@1", "a@2"), ignoreCase, out List<string> replaced);

            Assert.NotSame(entries, result);
            Assert.Equal(entries, result);
            Assert.Empty(replaced);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Replace_KeepsOtherEntriesAndTheirPlaces(bool ignoreCase)
        {
            List<string> result = BareIdRules.ReplaceBareIds(
                L(null, "z@1", "", "foo", "z@1", "bar", "@x"), L("bar@1", "foo@1"), ignoreCase, out List<string> replaced);

            Assert.Equal(L(null, "z@1", "", "foo@1", "z@1", "bar@1", "@x"), result);
            Assert.Equal(L("foo", "bar"), replaced);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Replace_NeverChangesItsInputs(bool ignoreCase)
        {
            string[] entriesBefore = { "foo", "a@1", " Foo ", null, "bar" };
            string[] installedBefore = { "foo@1", " foo@2 ", "bar@1", null };
            List<string> entries = L(entriesBefore);
            List<string> installed = L(installedBefore);

            List<string> result = BareIdRules.ReplaceBareIds(entries, installed, ignoreCase, out _);

            Assert.NotSame(entries, result);
            Assert.Equal(entriesBefore, entries);
            Assert.Equal(installedBefore, installed);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Replace_NullInputs_AreSafe(bool ignoreCase)
        {
            Assert.Empty(BareIdRules.ReplaceBareIds(null, null, ignoreCase, out List<string> replaced));
            Assert.Empty(replaced);

            Assert.Empty(BareIdRules.ReplaceBareIds(L("foo"), null, ignoreCase, out replaced));
            Assert.Equal(L("foo"), replaced);

            Assert.Equal(L("a@1"), BareIdRules.ReplaceBareIds(L("a@1"), null, ignoreCase, out replaced));
            Assert.Empty(replaced);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Replace_ResultNeverHoldsABareId_AndKeepsTheSameCopiesOff(bool ignoreCase)
        {
            List<string> installed = L("foo@2", "foo@1", "bar@1", "baz@3");
            List<string>[] cases =
            {
                L("foo"), L("foo", "bar"), L("foo@1", "foo"), L("bar", "baz@3", "qux"), L("foo", "foo", "bar", "bar@1")
            };

            foreach (List<string> entries in cases)
            {
                List<string> result = BareIdRules.ReplaceBareIds(entries, installed, ignoreCase, out _);

                Assert.DoesNotContain(result, BareIdRules.IsBareId);
                Assert.Equal(result.Count, result.Distinct(StringComparer.Ordinal).Count());
                foreach (string key in installed)
                {
                    // Off before (by its key or the bare id) exactly when off after (by its key).
                    string modId = key.Substring(0, key.IndexOf('@'));
                    Assert.Equal(entries.Contains(key) || entries.Contains(modId), result.Contains(key));
                }
            }
        }

        // ---------------------------------------------------------------- DropStaleBareIds

        [Fact]
        public void DropStale_ACopySwitchedOnElsewhere_DropsTheBareIdForThatMod()
        {
            List<string> result = BareIdRules.DropStaleBareIds(L("foo@1", "foo", "bar"), L("foo@1", "foo@2", "foo", "bar"), out List<string> dropped);

            Assert.Equal(L("foo@1", "bar"), result);
            Assert.Equal(L("foo"), dropped);
        }

        [Fact]
        public void DropStale_NothingSwitchedOn_ChangesNothing()
        {
            List<string> live = L("foo@1", "foo@2", "foo");
            List<string> result = BareIdRules.DropStaleBareIds(live, L("foo@1", "foo@2", "foo"), out List<string> dropped);

            Assert.NotSame(live, result);
            Assert.Equal(live, result);
            Assert.Empty(dropped);
        }

        [Fact]
        public void DropStale_AnotherModSwitchedOn_KeepsThisBareId()
        {
            Assert.Equal(L("foo@1", "foo"), BareIdRules.DropStaleBareIds(L("foo@1", "foo"), L("bar@1", "foo@1"), out List<string> dropped));
            Assert.Empty(dropped);
        }

        [Fact]
        public void DropStale_NullBaseline_ChangesNothing()
        {
            List<string> live = L("foo@1", "foo");
            Assert.Equal(live, BareIdRules.DropStaleBareIds(live, null, out List<string> dropped));
            Assert.Empty(dropped);
        }

        [Fact]
        public void DropStale_KeysCompareTrimmedAndIgnoringCase()
        {
            // " FOO@2 " in the baseline is still there as "foo@2": nothing was switched on.
            Assert.Equal(L("foo@2", "foo"), BareIdRules.DropStaleBareIds(L("foo@2", "foo"), L(" FOO@2 "), out List<string> dropped));
            Assert.Empty(dropped);

            Assert.Equal(L(" Foo@2 "), BareIdRules.DropStaleBareIds(L(" Foo@2 ", "foo"), L("foo@2", "foo@1"), out dropped));
            Assert.Equal(L("foo"), dropped);
        }

        [Fact]
        public void DropStale_BareIdInAnotherCase_IsKept()
        {
            // Matched exactly, as the game does; ReplaceBareIds deals with it.
            Assert.Equal(L("foo@1", "Foo"), BareIdRules.DropStaleBareIds(L("foo@1", "Foo"), L("foo@1", "foo@2"), out List<string> dropped));
            Assert.Empty(dropped);

            Assert.Equal(L("foo"), BareIdRules.DropStaleBareIds(L("foo"), L("Foo@2"), out dropped));
            Assert.Empty(dropped);
        }

        [Fact]
        public void DropStale_BareAndBlankBaselineEntries_SayNothing()
        {
            Assert.Equal(L("foo"), BareIdRules.DropStaleBareIds(L("foo"), L("foo", "bar", null, "", "  "), out List<string> dropped));
            Assert.Empty(dropped);
        }

        [Fact]
        public void DropStale_NoBareIdInLive_ReturnsAnEqualCopy()
        {
            List<string> live = L("foo@1", null, "");
            List<string> result = BareIdRules.DropStaleBareIds(live, L("foo@2"), out List<string> dropped);

            Assert.NotSame(live, result);
            Assert.Equal(live, result);
            Assert.Empty(dropped);
        }

        [Fact]
        public void DropStale_NeverChangesItsInputs_AndIsNullSafe()
        {
            string[] liveBefore = { "foo@1", "foo", null, "bar" };
            string[] baselineBefore = { "foo@1", "foo@2", null, "bar@1" };
            List<string> live = L(liveBefore);
            List<string> baseline = L(baselineBefore);

            List<string> result = BareIdRules.DropStaleBareIds(live, baseline, out List<string> dropped);

            Assert.Equal(L(null, "foo@1"), result.OrderBy(e => e, StringComparer.Ordinal).ToList());
            Assert.Equal(L("foo", "bar"), dropped);
            Assert.Equal(liveBefore, live);
            Assert.Equal(baselineBefore, baseline);

            Assert.Empty(BareIdRules.DropStaleBareIds(null, null, out dropped));
            Assert.Empty(dropped);
            Assert.Empty(BareIdRules.DropStaleBareIds(null, L("foo@1"), out dropped));
            Assert.Empty(dropped);
        }

        // ---------------------------------------------------------------- DropStale, then Replace

        /// <summary>ProfileStore.MigrateBareIds' order of calls on the live list and the baseline.</summary>
        private static List<string> Migrate(List<string> live, List<string> baseline, List<string> installed, out List<string> newBaseline)
        {
            List<string> updated = BareIdRules.DropStaleBareIds(live, baseline, out _);
            updated = BareIdRules.ReplaceBareIds(updated, installed, ignoreCase: false, out _);
            newBaseline = baseline == null ? null : BareIdRules.ReplaceBareIds(baseline, installed, ignoreCase: false, out _);
            return updated;
        }

        [Fact]
        public void DropThenReplace_ACopySwitchedOnInTheModsScreen_StaysOn()
        {
            // BetterMods wrote foo@1, foo@2 and the bare id; the Mods screen then switched foo@2 on.
            List<string> live = Migrate(L("foo@1", "foo"), L("foo@1", "foo@2", "foo"), L("foo@2", "foo@1"), out List<string> baseline);

            Assert.Equal(L("foo@1"), live);
            // The baseline still says foo@2 was off, so the reconciliation sees it switched on.
            Assert.Equal(L("foo@1", "foo@2"), baseline);
        }

        [Fact]
        public void ReplaceAlone_WouldSwitchTheCopyBackOff()
        {
            // Why the order matters: without the drop, the bare id would turn back into foo@2.
            Assert.Equal(L("foo@1", "foo@2"), BareIdRules.ReplaceBareIds(L("foo@1", "foo"), L("foo@2", "foo@1"), false, out _));
        }

        [Fact]
        public void DropThenReplace_NothingSwitchedOn_KeepsEveryCopyOff()
        {
            List<string> live = Migrate(L("foo@1", "foo@2", "foo", "x@1"), L("foo@1", "foo@2", "foo", "x@1"), L("foo@2", "foo@1", "foo@3"), out List<string> baseline);

            // foo@3 arrived while the bare id kept it off: it stays off, now by its own key.
            Assert.Equal(L("foo@1", "foo@2", "foo@3", "x@1"), live);
            Assert.Equal(L("foo@1", "foo@2", "foo@3", "x@1"), baseline);
        }

        [Fact]
        public void DropThenReplace_IsIdempotent()
        {
            List<string> installed = L("foo@2", "foo@1");
            List<string> live = Migrate(L("foo@1", "foo"), L("foo@1", "foo@2", "foo"), installed, out List<string> baseline);

            Assert.Equal(live, Migrate(live, baseline, installed, out List<string> again));
            Assert.Equal(baseline, again);
        }

        // ---------------------------------------------------------------- MeansAllOff

        private static readonly string[] Newest3 = { "foo@3", "foo@2", "foo@1" };

        private static Func<string, bool> Off(params string[] keys)
        {
            HashSet<string> set = new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);
            return set.Contains;
        }

        [Fact]
        public void MeansAllOff_BareIdInTheSet_IsTrue()
        {
            Assert.True(BareIdRules.MeansAllOff(new HashSet<string> { "foo@1", "foo" }, "foo"));
        }

        [Fact]
        public void MeansAllOff_OnlyKeysOrAnotherMod_IsFalse()
        {
            Assert.False(BareIdRules.MeansAllOff(new HashSet<string> { "foo@1", "foo@2", "bar" }, "foo"));
            Assert.False(BareIdRules.MeansAllOff(new HashSet<string>(), "foo"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void MeansAllOff_BlankId_IsFalse_EvenWhenTheSetHoldsIt(string modId)
        {
            Assert.False(BareIdRules.MeansAllOff(new HashSet<string> { "", "foo" }, modId));
        }

        [Fact]
        public void MeansAllOff_NullSet_IsFalse()
        {
            Assert.False(BareIdRules.MeansAllOff(null, "foo"));
            Assert.False(BareIdRules.MeansAllOff(null, null));
        }

        [Fact]
        public void MeansAllOff_CaseSensitiveSet_MatchesExactly()
        {
            HashSet<string> ordinal = new HashSet<string>(StringComparer.Ordinal) { "Foo" };

            Assert.True(BareIdRules.MeansAllOff(ordinal, "Foo"));
            Assert.False(BareIdRules.MeansAllOff(ordinal, "foo"));
            Assert.False(BareIdRules.MeansAllOff(ordinal, "FOO"));
        }

        [Fact]
        public void MeansAllOff_IgnoreCaseSet_MatchesAnyCase()
        {
            HashSet<string> ignoreCase = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Foo" };

            Assert.True(BareIdRules.MeansAllOff(ignoreCase, "Foo"));
            Assert.True(BareIdRules.MeansAllOff(ignoreCase, "foo"));
            Assert.True(BareIdRules.MeansAllOff(ignoreCase, "FOO"));
            Assert.False(BareIdRules.MeansAllOff(ignoreCase, "foo2"));
        }

        // ---------------------------------------------------------------- EnabledVersions

        [Fact]
        public void EnabledVersions_AllOff_IsEmpty()
        {
            Assert.Empty(BareIdRules.EnabledVersions(Newest3, null, true, Off()));
            Assert.Empty(BareIdRules.EnabledVersions(Newest3, new[] { false, false, false }, true, null));
        }

        [Fact]
        public void EnabledVersions_NothingDisabled_IsEveryIndex_NewestFirst()
        {
            Assert.Equal(new[] { 0, 1, 2 }, BareIdRules.EnabledVersions(Newest3, null, false, Off()));
            Assert.Equal(new[] { 0, 1, 2 }, BareIdRules.EnabledVersions(Newest3, null, false, null));
        }

        [Fact]
        public void EnabledVersions_DisabledVersions_AreSkipped()
        {
            Assert.Equal(new[] { 1, 2 }, BareIdRules.EnabledVersions(Newest3, null, false, Off("foo@3")));
            Assert.Equal(new[] { 0, 2 }, BareIdRules.EnabledVersions(Newest3, null, false, Off("FOO@2")));
            Assert.Empty(BareIdRules.EnabledVersions(Newest3, null, false, Off("foo@3", "foo@2", "foo@1")));
        }

        [Fact]
        public void EnabledVersions_BlockedVersions_AreSkipped()
        {
            Assert.Equal(new[] { 1, 2 }, BareIdRules.EnabledVersions(Newest3, new[] { true, false, false }, false, Off()));
            Assert.Equal(new[] { 0 }, BareIdRules.EnabledVersions(Newest3, new[] { false, true, true }, false, Off()));
            Assert.Empty(BareIdRules.EnabledVersions(Newest3, new[] { true, true, true }, false, Off()));
        }

        [Fact]
        public void EnabledVersions_DisabledAndBlocked_BothSkip()
        {
            Assert.Equal(new[] { 2 }, BareIdRules.EnabledVersions(Newest3, new[] { false, true, false }, false, Off("foo@3")));
        }

        [Fact]
        public void EnabledVersions_NullBlocked_IsNotBlocked()
        {
            Assert.Equal(new[] { 0, 1, 2 }, BareIdRules.EnabledVersions(Newest3, null, false, Off()));
        }

        [Fact]
        public void EnabledVersions_ShortBlocked_PastItsEndIsNotBlocked()
        {
            Assert.Equal(new[] { 1, 2 }, BareIdRules.EnabledVersions(Newest3, new[] { true }, false, Off()));
            Assert.Equal(new[] { 0, 1, 2 }, BareIdRules.EnabledVersions(Newest3, Array.Empty<bool>(), false, Off()));
        }

        [Fact]
        public void EnabledVersions_MoreThanOne_AllReturned_NewestFirst()
        {
            List<int> enabled = BareIdRules.EnabledVersions(
                new[] { "foo@5", "foo@4", "foo@3", "foo@2", "foo@1" }, new[] { false, true, false, false, false }, false, Off("foo@5", "foo@2"));

            Assert.Equal(new[] { 2, 4 }, enabled);
        }

        [Fact]
        public void EnabledVersions_NullOrNoKeys_IsEmpty()
        {
            Assert.Empty(BareIdRules.EnabledVersions(null, null, false, Off()));
            Assert.Empty(BareIdRules.EnabledVersions(Array.Empty<string>(), null, false, Off()));
        }

        [Fact]
        public void EnabledVersions_NullKey_IsAskedAsEmptyText()
        {
            List<string> asked = new List<string>();
            List<int> enabled = BareIdRules.EnabledVersions(new[] { null, "foo@1" }, null, false, k => { asked.Add(k); return false; });

            Assert.Equal(new[] { 0, 1 }, enabled);
            Assert.Equal(new[] { "", "foo@1" }, asked);
        }

        // ---------------------------------------------------------------- SwitchedOffVersion

        [Fact]
        public void SwitchedOff_RememberedInstalled_Wins()
        {
            Assert.Equal(2, BareIdRules.SwitchedOffVersion(Newest3, null, "foo@1"));
            Assert.Equal(1, BareIdRules.SwitchedOffVersion(Newest3, new[] { false, false, false }, "foo@2"));
        }

        [Fact]
        public void SwitchedOff_RememberedWins_EvenWhenBlocked()
        {
            Assert.Equal(0, BareIdRules.SwitchedOffVersion(Newest3, new[] { true, false, false }, "foo@3"));
            Assert.Equal(2, BareIdRules.SwitchedOffVersion(Newest3, new[] { true, true, true }, "foo@1"));
        }

        [Theory]
        [InlineData("FOO@1")]
        [InlineData("Foo@1")]
        [InlineData("foo@1")]
        public void SwitchedOff_Remembered_MatchesIgnoringCase(string remembered)
        {
            Assert.Equal(2, BareIdRules.SwitchedOffVersion(Newest3, null, remembered));
        }

        [Fact]
        public void SwitchedOff_RememberedNotInstalled_FallsThroughToNewestUnblocked()
        {
            Assert.Equal(0, BareIdRules.SwitchedOffVersion(Newest3, null, "foo@0.5"));
            Assert.Equal(1, BareIdRules.SwitchedOffVersion(Newest3, new[] { true, false, false }, "foo@0.5"));
            Assert.Equal(2, BareIdRules.SwitchedOffVersion(Newest3, new[] { true, true, false }, "bar@1"));
        }

        [Fact]
        public void SwitchedOff_NoRemembered_IsNewestUnblocked()
        {
            Assert.Equal(0, BareIdRules.SwitchedOffVersion(Newest3, null, null));
            Assert.Equal(1, BareIdRules.SwitchedOffVersion(Newest3, new[] { true, false, true }, null));
            // A short blocked list: past its end is not blocked.
            Assert.Equal(1, BareIdRules.SwitchedOffVersion(Newest3, new[] { true }, null));
        }

        [Fact]
        public void SwitchedOff_EverythingBlocked_IsZero()
        {
            Assert.Equal(0, BareIdRules.SwitchedOffVersion(Newest3, new[] { true, true, true }, null));
            Assert.Equal(0, BareIdRules.SwitchedOffVersion(Newest3, new[] { true, true, true }, "foo@0.5"));
        }

        [Fact]
        public void SwitchedOff_NullOrNoKeys_IsZero()
        {
            Assert.Equal(0, BareIdRules.SwitchedOffVersion(null, null, null));
            Assert.Equal(0, BareIdRules.SwitchedOffVersion(null, new[] { true }, "foo@1"));
            Assert.Equal(0, BareIdRules.SwitchedOffVersion(Array.Empty<string>(), null, "foo@1"));
        }
    }
}
