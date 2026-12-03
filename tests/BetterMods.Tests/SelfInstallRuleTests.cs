using System.Collections.Generic;
using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    public class SelfInstallRuleTests
    {
        private const string Bare = "bettermods";
        private const string V1 = "bettermods@1.0.0";
        private const string V2 = "bettermods@2.0.0";
        private const string Other = "othermod@1.0.0";

        private static readonly long[] Times = { 0, 1, 2000, 29999, 30000, 30001, 3600000, long.MaxValue };

        private static List<string> L(params string[] entries) => new List<string>(entries);

        /// <summary>Unreadable, then BetterMods states that all differ from each other.</summary>
        private static List<string>[] States => new[] { null, L(), L(V1), L(V2), L(V1, V2), L(Bare), L(Bare, V1) };

        private static bool Installs(SelfInstallStep step)
        {
            return step == SelfInstallStep.InstallAndSelect || step == SelfInstallStep.InstallOnly;
        }

        // ---------------------------------------------------------------- an open world

        [Fact]
        public void WorldOpen_AlwaysWaits_HoweverLong()
        {
            foreach (List<string> start in States)
            foreach (List<string> now in States)
            foreach (bool chose in new[] { false, true })
            foreach (long time in Times)
            {
                Assert.Equal(SelfInstallStep.Wait, SelfInstallRule.Next(true, start, now, chose, time));
            }
        }

        // ---------------------------------------------------------------- not knowing whether one is open

        [Theory]
        [InlineData(0, SelfInstallStep.Wait)]
        [InlineData(29999, SelfInstallStep.Wait)]
        [InlineData(30000, SelfInstallStep.GiveUp)]
        [InlineData(30001, SelfInstallStep.GiveUp)]
        [InlineData(long.MaxValue, SelfInstallStep.GiveUp)]
        public void WorldUnknown_GivesUpAfter30Seconds_AndNeverInstalls(long unreadableForMs, SelfInstallStep expected)
        {
            foreach (List<string> start in States)
            foreach (List<string> now in States)
            foreach (bool chose in new[] { false, true })
            {
                SelfInstallStep step = SelfInstallRule.Next(null, start, now, chose, unreadableForMs);

                Assert.Equal(expected, step);
                Assert.False(Installs(step));
            }
        }

        /// <summary>
        /// No requirement: this is the rule's own timer contract. The caller clears the time whenever
        /// this is false, so an open world clears it even while the settings cannot be read.
        /// </summary>
        [Fact]
        public void IsUnreadable_IsTheWorld_OrTheSettingsOnceThereIsNoWorld()
        {
            Assert.True(SelfInstallRule.IsUnreadable(null, L()));
            Assert.True(SelfInstallRule.IsUnreadable(null, null));
            Assert.True(SelfInstallRule.IsUnreadable(false, null));
            Assert.False(SelfInstallRule.IsUnreadable(false, L()));
            Assert.False(SelfInstallRule.IsUnreadable(true, L()));
            Assert.False(SelfInstallRule.IsUnreadable(true, null));
        }

        /// <summary>No requirement: once everything can be read, the rule ignores how long it could not be.</summary>
        [Fact]
        public void ReadableAgain_IgnoresThePastUnreadableTime()
        {
            foreach (long time in Times)
            {
                Assert.Equal(SelfInstallStep.InstallAndSelect, SelfInstallRule.Next(false, L(V1), L(V1), false, time));
                Assert.Equal(SelfInstallStep.InstallOnly, SelfInstallRule.Next(false, L(V1), L(V2), false, time));
                Assert.Equal(SelfInstallStep.Wait, SelfInstallRule.Next(true, L(V1), L(V1), false, time));
            }
        }

        // ---------------------------------------------------------------- whether it is selected

        [Fact]
        public void NoWorld_SelectsOnlyWhenBothStatesAreKnown_TheSame_AndNothingWasChosen()
        {
            List<string>[] starts = States;
            List<string>[] nows = States;

            for (int s = 0; s < starts.Length; s++)
            for (int n = 0; n < nows.Length; n++)
            foreach (bool chose in new[] { false, true })
            foreach (long time in Times)
            {
                bool unchanged = starts[s] != null && nows[n] != null && s == n && !chose;
                SelfInstallStep step = SelfInstallRule.Next(false, starts[s], nows[n], chose, time);

                Assert.Equal(unchanged, step == SelfInstallStep.InstallAndSelect);
            }
        }

        [Theory]
        [InlineData(V1, V2)]
        [InlineData(V1, Bare)]
        [InlineData(Bare, V1)]
        [InlineData(V1, null)]
        [InlineData(null, V1)]
        [InlineData("bettermods@1.0.0-rc.1", "bettermods@1.0.0-RC.1")]
        public void AChangedVersionOrOnOffState_IsInstalledUnselected(string disabledAtStart, string disabledNow)
        {
            List<string> start = disabledAtStart == null ? L(Other) : L(Other, disabledAtStart);
            List<string> now = disabledNow == null ? L(Other) : L(Other, disabledNow);

            Assert.Equal(SelfInstallStep.InstallOnly, SelfInstallRule.Next(false, start, now, false, 0));
            Assert.Equal(SelfInstallStep.InstallOnly, SelfInstallRule.Next(false, start, now, true, 0));
        }

        [Fact]
        public void AChangeThatWasReversed_IsStillAChoice()
        {
            foreach (List<string> state in States)
            {
                if (state == null) continue;

                Assert.Equal(SelfInstallStep.InstallOnly, SelfInstallRule.Next(false, state, new List<string>(state), true, 0));
            }
        }

        [Fact]
        public void StartUnknown_IsNotTakenForUnchanged()
        {
            foreach (List<string> now in States)
            foreach (bool chose in new[] { false, true })
            foreach (long time in Times)
            {
                Assert.NotEqual(SelfInstallStep.InstallAndSelect, SelfInstallRule.Next(false, null, now, chose, time));
            }
        }

        /// <summary>
        /// The requirement is not to install as if nothing changed. The rule's comments go further:
        /// nothing is installed, with the same time limit as for the world.
        /// </summary>
        [Theory]
        [InlineData(0, SelfInstallStep.Wait)]
        [InlineData(29999, SelfInstallStep.Wait)]
        [InlineData(30000, SelfInstallStep.GiveUp)]
        [InlineData(long.MaxValue, SelfInstallStep.GiveUp)]
        public void SettingsUnknown_InstallNothing(long unreadableForMs, SelfInstallStep expected)
        {
            foreach (List<string> start in States)
            foreach (bool chose in new[] { false, true })
            {
                Assert.Equal(expected, SelfInstallRule.Next(false, start, null, chose, unreadableForMs));
            }
        }

        [Fact]
        public void OtherModsOrderAndDuplicates_AreNoChange()
        {
            Assert.Equal(SelfInstallStep.InstallAndSelect, SelfInstallRule.Next(false, L(V1, Other), L("newmod", V1), false, 0));
            Assert.Equal(SelfInstallStep.InstallAndSelect, SelfInstallRule.Next(false, L(), L(Other), false, 0));
            Assert.Equal(SelfInstallStep.InstallAndSelect, SelfInstallRule.Next(false, L(V1, V2), L(V2, V1, V2), false, 0));
        }

        [Fact]
        public void Next_ChangesNoInputs()
        {
            List<string> start = L(V2, Other, V1, V1);
            List<string> now = L(V1, V2, Other);

            SelfInstallRule.Next(false, start, now, false, 0);
            SelfInstallRule.Next(false, start, now, true, 0);

            Assert.Equal(L(V2, Other, V1, V1), start);
            Assert.Equal(L(V1, V2, Other), now);
        }
    }
}
