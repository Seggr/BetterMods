using System.Collections.Generic;
using Xunit;

namespace BetterMods.Tests
{
    public class SelfDisableRuleTests
    {
        private const string Id = "bettermods";
        private const string Own = "1.0.0";
        private const string OwnKey = "bettermods@1.0.0";
        private const string Key2 = "bettermods@2.0.0";
        private const string Key3 = "bettermods@3.0.0";

        private static List<string> L(params string[] entries) => new List<string>(entries);

        private static bool StaysOff(List<string> disabled, params string[] installed)
        {
            return SelfDisableRule.StaysOffOnRearm(disabled, Id, Own, installed);
        }

        // ---------------------------------------------------------------- StaysOffOnRearm

        [Fact]
        public void Rearm_OwnVersionNotDisabled_Rearms()
        {
            Assert.False(StaysOff(L("othermod@1.0.0"), Own, "2.0.0"));
            Assert.False(StaysOff(L(Key2), Own, "2.0.0"));
            Assert.False(SelfDisableRule.StaysOffOnRearm(L(Key2), Id, Own, null));
        }

        [Fact]
        public void Rearm_OwnVersionDisabled_AnotherInstalledVersionEnabled_Rearms()
        {
            Assert.False(StaysOff(L(OwnKey), Own, "2.0.0"));
            Assert.False(StaysOff(L(OwnKey), "2.0.0", Own));
            // This copy's file is gone, and the other one is still selected.
            Assert.False(StaysOff(L(OwnKey), "2.0.0"));
        }

        [Fact]
        public void Rearm_BareId_StaysOff()
        {
            Assert.True(StaysOff(L(Id), Own, "2.0.0"));
            Assert.True(StaysOff(L(OwnKey, Id), Own, "2.0.0"));
            Assert.True(StaysOff(L(Id, OwnKey), Own, "2.0.0"));
            Assert.True(SelfDisableRule.StaysOffOnRearm(L(Id), Id, Own, null));
        }

        [Fact]
        public void Rearm_BareId_NullOwnVersion_StaysOff()
        {
            Assert.True(SelfDisableRule.StaysOffOnRearm(L(Id), Id, null, L("2.0.0")));
            Assert.True(SelfDisableRule.StaysOffOnRearm(L(Id), Id, null, null));
        }

        [Fact]
        public void Rearm_EveryInstalledVersionDisabled_StaysOff()
        {
            Assert.True(StaysOff(L(OwnKey, Key2), Own, "2.0.0"));
            Assert.True(StaysOff(L(OwnKey, Key2, Key3), "3.0.0", "2.0.0", Own));
        }

        [Fact]
        public void Rearm_NoOtherInstalledVersion_StaysOff()
        {
            Assert.True(StaysOff(L(OwnKey), Own));
            Assert.True(StaysOff(L(OwnKey)));
            Assert.True(StaysOff(L(OwnKey), null, "", "   "));
            Assert.True(StaysOff(L(OwnKey), Own, null, " "));
        }

        [Fact]
        public void Rearm_InstalledVersionsUnknown_OwnVersionDisabled_StaysOff()
        {
            Assert.True(SelfDisableRule.StaysOffOnRearm(L(OwnKey), Id, Own, null));
        }

        [Fact]
        public void Rearm_ThreeInstalled_OneOtherEnabledIsEnough()
        {
            Assert.False(StaysOff(L(OwnKey, Key2), "3.0.0", "2.0.0", Own));
            Assert.False(StaysOff(L(OwnKey, Key3), "3.0.0", "2.0.0", Own));
        }

        [Fact]
        public void Rearm_EntriesForVersionsNoLongerInstalled_DecideNothing()
        {
            Assert.False(StaysOff(L(OwnKey, "bettermods@0.9.0"), Own, "2.0.0"));
            Assert.True(StaysOff(L(OwnKey, "bettermods@0.9.0", Key2), Own, "2.0.0"));
            Assert.True(StaysOff(L(OwnKey, Key3), Own));
            Assert.False(StaysOff(L("bettermods@0.9.0"), Own));
        }

        [Fact]
        public void Rearm_SimilarIds_DoNotCount()
        {
            Assert.False(StaysOff(L("bettermodsx", "bettermodsx@1.0.0"), Own));
            Assert.False(StaysOff(L(OwnKey, "bettermodsx", "bettermodsx@2.0.0"), Own, "2.0.0"));
        }

        [Fact]
        public void Rearm_PrereleaseIsAnotherVersion()
        {
            Assert.False(StaysOff(L(OwnKey), Own, "1.0.0-rc.1"));
            Assert.True(StaysOff(L(OwnKey, "bettermods@1.0.0-rc.1"), Own, "1.0.0-rc.1"));
        }

        [Fact]
        public void Rearm_IgnoresCaseAndPadding()
        {
            // The leniency SelfDisableRule documents; the game itself matches exactly.
            Assert.True(StaysOff(L(" BetterMods "), Own, "2.0.0"));
            Assert.True(StaysOff(L(" BETTERMODS@1.0.0 ", "BetterMods@2.0.0 "), " 1.0.0 ", " 2.0.0 "));
            Assert.False(StaysOff(L(" BetterMods@1.0.0"), Own, " 2.0.0 "));

            // The own version in another case or padded is not "another version".
            Assert.True(SelfDisableRule.StaysOffOnRearm(L("bettermods@1.0.0-rc.1"), "BetterMods", " 1.0.0-RC.1 ", L("1.0.0-Rc.1 ")));
        }

        [Fact]
        public void Rearm_NullOrEmptyDisabledList_Rearms()
        {
            Assert.False(StaysOff(null, Own));
            Assert.False(StaysOff(L(), Own, "2.0.0"));
            Assert.False(SelfDisableRule.StaysOffOnRearm(null, Id, Own, null));
            Assert.False(StaysOff(L(null, "", " "), Own));
        }

        // ---------------------------------------------------------------- IsSwitchedOff (first call)

        [Fact]
        public void FirstCall_OwnEntryOrBareId_IsOff()
        {
            Assert.True(SelfDisableRule.IsSwitchedOff(L(OwnKey), Id, Own));
            Assert.True(SelfDisableRule.IsSwitchedOff(L(Key2, OwnKey), Id, Own));
            Assert.True(SelfDisableRule.IsSwitchedOff(L(Id), Id, Own));
            Assert.True(SelfDisableRule.IsSwitchedOff(L(Id), Id, null));
            Assert.True(SelfDisableRule.IsSwitchedOff(L(" BetterMods@1.0.0 "), Id, " 1.0.0 "));
        }

        [Fact]
        public void FirstCall_AnotherVersionsEntry_DoesNotTurnItOff()
        {
            Assert.False(SelfDisableRule.IsSwitchedOff(L(Key2, Key3), Id, Own));
            Assert.False(SelfDisableRule.IsSwitchedOff(L("bettermods@1.0.0-rc.1", "bettermods@1.0", "bettermods@"), Id, Own));
            Assert.False(SelfDisableRule.IsSwitchedOff(L(OwnKey), Id, null));
        }

        [Fact]
        public void FirstCall_NothingRelevantDisabled_IsOn()
        {
            Assert.False(SelfDisableRule.IsSwitchedOff(null, Id, Own));
            Assert.False(SelfDisableRule.IsSwitchedOff(L(), Id, Own));
            Assert.False(SelfDisableRule.IsSwitchedOff(L(null, "", " ", "bettermodsx", "bettermodsx@1.0.0"), Id, Own));
        }
    }
}
