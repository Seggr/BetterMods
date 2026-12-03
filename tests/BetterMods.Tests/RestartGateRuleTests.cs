using System;
using System.Text.RegularExpressions;
using BetterMods.Profiles;
using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    public class RestartGateRuleTests
    {
        private const string Id = "bettermods";
        private const string A = "1.2.3";
        private const string B = "1.2.4";
        private const string C = "1.3.0-rc.1";
        private const string D = "1.3.0";

        /// <summary>
        /// One process. Whether a restart is needed comes from the real <see cref="ResidentVersionTable"/>,
        /// asked the way RestartGate asks it: a null selection is BetterMods turned off.
        /// </summary>
        private sealed class Session
        {
            public readonly RestartGateRule Rule = new RestartGateRule();
            private readonly ResidentVersionTable resident = new ResidentVersionTable();

            public Session(string running, string selectedAtStart)
            {
                Assert.True(resident.Record(Id, running));
                Rule.RecordStart(Running, selectedAtStart, Needs(selectedAtStart));
            }

            public string Running => resident.VersionOf(Id);

            public bool? Needs(string selected) => resident.NeedsRestart(Id, selected != null, selected);

            public WorldStartAnswer Decide(string selected) => Rule.Decide(Running, selected, Needs(selected));

            public bool Due(string selected) => Rule.AnnounceDue(Running, selected, Needs(selected));

            /// <summary>Asks, and when due shows the popup, as RestartGate does. True when it was shown.</summary>
            public bool Pops(string selected)
            {
                if (!Due(selected)) return false;

                Rule.Announced(selected);
                return true;
            }
        }

        private static RestartGateRule CleanStart()
        {
            RestartGateRule rule = new RestartGateRule();
            rule.RecordStart(A, A, false);
            return rule;
        }

        private static RestartGateRule DifferentStart()
        {
            RestartGateRule rule = new RestartGateRule();
            rule.RecordStart(A, B, true);
            return rule;
        }

        // ---------------------------------------------------------------- 1: when a world is blocked

        [Fact]
        public void Decide_KnownDifference_Blocks()
        {
            Assert.Equal(WorldStartAnswer.Restart, CleanStart().Decide(A, B, true));
            Assert.Equal(WorldStartAnswer.StartedDifferent, DifferentStart().Decide(A, B, true));
        }

        [Theory]
        [InlineData(A, A, false)]
        [InlineData(A, B, false)]
        [InlineData(A, null, false)]
        [InlineData(null, null, false)]
        [InlineData(A, B, null)]
        [InlineData(A, A, null)]
        [InlineData(A, null, null)]
        [InlineData(null, B, null)]
        [InlineData(null, null, null)]
        [InlineData(null, B, true)]
        [InlineData("", B, true)]
        [InlineData(" \t", B, true)]
        [InlineData(A, null, true)]
        [InlineData(A, "", true)]
        [InlineData(A, " \r\n", true)]
        [InlineData(null, null, true)]
        public void Decide_FalseUnknownOrBlank_Allows_WhateverTheStart(string running, string selected, bool? needsRestart)
        {
            Assert.Equal(WorldStartAnswer.Allow, new RestartGateRule().Decide(running, selected, needsRestart));
            Assert.Equal(WorldStartAnswer.Allow, CleanStart().Decide(running, selected, needsRestart));
            Assert.Equal(WorldStartAnswer.Allow, DifferentStart().Decide(running, selected, needsRestart));
        }

        [Theory]
        [InlineData(A)]
        [InlineData(B)]
        public void TurnedOff_NeverBlocks(string selectedAtStart)
        {
            Session session = new Session(A, selectedAtStart);

            Assert.Equal(WorldStartAnswer.Allow, session.Decide(null));
            Assert.NotEqual(WorldStartAnswer.Allow, session.Decide(C));
            Assert.Equal(WorldStartAnswer.Allow, session.Decide(null));
        }

        [Theory]
        [InlineData("1.3.0-rc.1", "1.3.0", true)]
        [InlineData("1.3.0", "1.3.0-rc.1", true)]
        [InlineData("1.3.0-rc.1", "1.3.0-rc.2", true)]
        [InlineData("1.3.0-rc.1", "1.3.0-rc.1", false)]
        [InlineData("1.3.0-rc.1", "1.3.0-RC.1", false)]
        [InlineData("1.3.0-rc.1", " 1.3.0-rc.1 ", false)]
        [InlineData(" 1.3.0-RC.1\t", "1.3.0-rc.1", false)]
        public void Prereleases_AreOtherVersions_ButCaseAndPaddingAreNot(string running, string selected, bool blocks)
        {
            Session session = new Session(running, running);

            Assert.Equal(blocks ? WorldStartAnswer.Restart : WorldStartAnswer.Allow, session.Decide(selected));
            Assert.Equal(blocks, session.Due(selected));
        }

        // ---------------------------------------------------------------- 2: decided afresh every time

        [Fact]
        public void Decide_EveryAttemptIsNew_AndTheRunningVersionClearsIt()
        {
            Session session = new Session(A, A);

            foreach (string other in new[] { B, C, D, B })
            {
                Assert.Equal(WorldStartAnswer.Restart, session.Decide(other));
                Assert.Equal(WorldStartAnswer.Restart, session.Decide(other));
                Assert.Equal(WorldStartAnswer.Allow, session.Decide(A));
                Assert.Equal(WorldStartAnswer.Allow, session.Decide(A));
            }
        }

        [Fact]
        public void Decide_DoesNotDependOnThePopup_AndDoesNotUseItUp()
        {
            Session session = new Session(A, A);

            Assert.Equal(WorldStartAnswer.Restart, session.Decide(B));
            Assert.True(session.Pops(B));
            Assert.Equal(WorldStartAnswer.Restart, session.Decide(B));
            Assert.False(session.Due(B));
            Assert.Equal(WorldStartAnswer.Allow, session.Decide(A));
        }

        [Fact]
        public void Decide_UnknownInBetween_AllowsOnlyThatAttempt()
        {
            RestartGateRule rule = CleanStart();

            Assert.Equal(WorldStartAnswer.Restart, rule.Decide(A, B, true));
            Assert.Equal(WorldStartAnswer.Allow, rule.Decide(A, B, null));
            Assert.Equal(WorldStartAnswer.Restart, rule.Decide(A, B, true));
        }

        [Fact]
        public void StartupMismatch_RunningVersionClearsIt()
        {
            Session session = new Session(A, B);

            Assert.Equal(WorldStartAnswer.StartedDifferent, session.Decide(B));
            Assert.Equal(WorldStartAnswer.Allow, session.Decide(A));
        }

        // ---------------------------------------------------------------- 3: the state at the start

        [Fact]
        public void RecordStart_SetsStartRecorded_OnlyWhenKnown()
        {
            RestartGateRule rule = new RestartGateRule();
            Assert.False(rule.StartRecorded);

            rule.Decide(A, B, true);
            rule.AnnounceDue(A, B, true);
            Assert.False(rule.StartRecorded);

            rule.RecordStart(null, null, null);
            Assert.False(rule.StartRecorded);

            rule.RecordStart(A, A, false);
            Assert.True(rule.StartRecorded);
        }

        [Theory]
        [InlineData(A, A, false)]
        [InlineData(A, null, false)]
        public void RecordStart_Clean_HoldsAgainstALaterDifference(string running, string selected, bool? needsRestart)
        {
            RestartGateRule rule = new RestartGateRule();
            rule.RecordStart(running, selected, needsRestart);
            rule.RecordStart(A, B, true);

            Assert.Equal(WorldStartAnswer.Restart, rule.Decide(A, B, true));

            // The ignored call must not have marked the change as already announced either.
            Assert.True(rule.AnnounceDue(A, B, true));
        }

        [Theory]
        [InlineData(null, null, false)]
        [InlineData(A, B, null)]
        [InlineData(A, null, null)]
        [InlineData(null, null, null)]
        [InlineData(null, B, true)]
        [InlineData(" ", B, true)]
        [InlineData(A, " ", true)]
        public void RecordStart_Unknown_LeavesItToTheFirstKnownReading(string running, string selected, bool? needsRestart)
        {
            RestartGateRule rule = new RestartGateRule();
            rule.RecordStart(running, selected, needsRestart);
            rule.RecordStart(A, B, true);

            Assert.Equal(WorldStartAnswer.StartedDifferent, rule.Decide(A, B, true));
            Assert.False(rule.AnnounceDue(A, B, true));
        }

        [Theory]
        [MemberData(nameof(UnknownStates))]
        public void RecordStart_SeveralUnknown_ThenClean_IsClean(string running, string selected, bool? needsRestart)
        {
            RestartGateRule rule = new RestartGateRule();
            for (int i = 0; i < 3; i++)
            {
                rule.RecordStart(running, selected, needsRestart);
                Assert.False(rule.StartRecorded);
            }

            rule.RecordStart(A, A, false);
            Assert.True(rule.StartRecorded);

            rule.RecordStart(running, selected, needsRestart);
            rule.RecordStart(A, B, true);
            Assert.Equal(WorldStartAnswer.Restart, rule.Decide(A, B, true));
            Assert.True(rule.AnnounceDue(A, B, true));
        }

        [Theory]
        [MemberData(nameof(UnknownStates))]
        public void LockStart_BeforeAKnownReading_MeansNoMismatch(string running, string selected, bool? needsRestart)
        {
            foreach (bool unknownFirst in new[] { false, true })
            {
                RestartGateRule rule = new RestartGateRule();
                if (unknownFirst) rule.RecordStart(running, selected, needsRestart);

                rule.LockStart();
                Assert.True(rule.StartRecorded);

                rule.RecordStart(running, selected, needsRestart);
                rule.RecordStart(A, B, true);
                rule.RecordStart(A, C, true);
                rule.LockStart();

                foreach (string other in new[] { B, C })
                {
                    Assert.Equal(WorldStartAnswer.Restart, rule.Decide(A, other, true));
                    Assert.True(rule.AnnounceDue(A, other, true));
                }
            }
        }

        [Fact]
        public void LockStart_AfterAKnownReading_ReplacesNothing()
        {
            RestartGateRule different = DifferentStart();
            different.LockStart();
            different.RecordStart(A, C, true);

            Assert.True(different.StartRecorded);
            Assert.Equal(WorldStartAnswer.StartedDifferent, different.Decide(A, B, true));
            Assert.False(different.AnnounceDue(A, B, true));
            Assert.Equal(WorldStartAnswer.Restart, different.Decide(A, C, true));
            Assert.True(different.AnnounceDue(A, C, true));

            RestartGateRule clean = CleanStart();
            clean.LockStart();
            clean.RecordStart(A, B, true);

            Assert.Equal(WorldStartAnswer.Restart, clean.Decide(A, B, true));
            Assert.True(clean.AnnounceDue(A, B, true));
        }

        [Theory]
        [InlineData(A, A, false)]
        [InlineData(null, null, false)]
        [InlineData(null, null, null)]
        [InlineData(A, C, true)]
        public void RecordStart_Difference_HoldsAgainstLaterCalls(string running, string selected, bool? needsRestart)
        {
            RestartGateRule rule = DifferentStart();
            rule.RecordStart(running, selected, needsRestart);

            Assert.Equal(WorldStartAnswer.StartedDifferent, rule.Decide(A, B, true));
            Assert.False(rule.AnnounceDue(A, B, true));
        }

        [Fact]
        public void CleanStart_EveryLaterChange_IsAnOrdinaryRestart()
        {
            Session session = new Session(A, A);

            foreach (string selected in new[] { B, C, D }) Assert.Equal(WorldStartAnswer.Restart, session.Decide(selected));
        }

        /// <summary>
        /// The startup answer belongs to the version that was selected at the start, also after the
        /// mismatch was cleared. Any other version is a change made since.
        /// </summary>
        [Fact]
        public void StartupMismatch_FixedThenChanged_OnlyTheStartVersionGetsTheStartupAnswer()
        {
            Session session = new Session(A, B);

            foreach (string selected in new[] { C, D, B })
            {
                Assert.Equal(WorldStartAnswer.Allow, session.Decide(A));
                Assert.Equal(
                    selected == B ? WorldStartAnswer.StartedDifferent : WorldStartAnswer.Restart,
                    session.Decide(selected));
            }
        }

        // ---------------------------------------------------------------- 4: the popup nobody asked for

        [Fact]
        public void Announce_StaysDueUntilShown_ThenOncePerChange()
        {
            Session session = new Session(A, A);

            Assert.False(session.Due(A));
            Assert.True(session.Due(B));
            Assert.True(session.Due(B));

            session.Rule.Announced(B);
            for (int i = 0; i < 3; i++) Assert.False(session.Due(B));
        }

        [Fact]
        public void Announce_EachNewSelection_PopsOnce()
        {
            Session session = new Session(A, A);

            foreach (string selected in new[] { B, C, D, B, C })
            {
                Assert.True(session.Pops(selected));
                Assert.False(session.Pops(selected));
            }
        }

        [Fact]
        public void Announce_ReturningToTheRunningVersion_ResetsIt()
        {
            Session session = new Session(A, A);

            foreach (string selected in new[] { B, B, C, C, D })
            {
                Assert.True(session.Pops(selected));
                Assert.False(session.Pops(selected));
                Assert.False(session.Pops(A));
                Assert.False(session.Pops(A));
            }
        }

        [Fact]
        public void Announce_TurnedOffOrRunningVersionReinstalled_NeverPops()
        {
            Session session = new Session(C, C);

            Assert.False(session.Due(null));
            Assert.False(session.Due(C));
            Assert.False(session.Due(" 1.3.0-RC.1 "));

            Assert.True(session.Pops(B));
            Assert.False(session.Due(null));
            Assert.False(session.Due(C));
        }

        [Fact]
        public void Announce_TurnedOff_EndsTheChange()
        {
            Session session = new Session(A, A);

            Assert.True(session.Pops(B));
            Assert.False(session.Pops(null));
            Assert.True(session.Pops(B));
        }

        [Fact]
        public void Announce_StartupMismatch_DoesNotPop()
        {
            Session session = new Session(A, B);

            for (int i = 0; i < 3; i++) Assert.False(session.Due(B));
        }

        [Fact]
        public void Announce_StartupMismatch_AnotherSelectionPops()
        {
            Session session = new Session(A, B);

            Assert.True(session.Pops(C));
            Assert.False(session.Pops(C));
            Assert.True(session.Pops(D));
        }

        [Theory]
        [InlineData(B, false)]
        [InlineData(C, true)]
        public void Announce_StartupMismatch_ClearedThenDifferentAgain_PopsUnlessItIsTheStartVersion(string selected, bool pops)
        {
            Session session = new Session(A, B);

            Assert.False(session.Pops(A));
            Assert.Equal(pops, session.Pops(selected));
            Assert.False(session.Pops(selected));
        }

        /// <summary>
        /// One selection after another: the answer, then whether the popup comes up, then that
        /// neither asking again nor an unknown reading changes either.
        /// </summary>
        private static void Step(Session session, string selected, WorldStartAnswer answer, bool pops)
        {
            Assert.Equal(answer, session.Decide(selected));
            Assert.Equal(pops, session.Pops(selected));
            Assert.Equal(answer, session.Decide(selected));
            Assert.False(session.Pops(selected));

            foreach (string unknown in new[] { A, B, C, null })
            {
                Assert.Equal(WorldStartAnswer.Allow, session.Rule.Decide(session.Running, unknown, null));
                Assert.False(session.Rule.AnnounceDue(session.Running, unknown, null));
            }

            Assert.Equal(answer, session.Decide(selected));
            Assert.False(session.Pops(selected));
        }

        [Fact]
        public void Sequence_AwayFromTheStartVersionAndBack()
        {
            Session session = new Session(A, B);

            Step(session, B, WorldStartAnswer.StartedDifferent, false);
            Step(session, C, WorldStartAnswer.Restart, true);
            Step(session, B, WorldStartAnswer.StartedDifferent, false);
            Step(session, C, WorldStartAnswer.Restart, true);
            Step(session, A, WorldStartAnswer.Allow, false);
            Step(session, B, WorldStartAnswer.StartedDifferent, false);
            Step(session, A, WorldStartAnswer.Allow, false);
            Step(session, C, WorldStartAnswer.Restart, true);
            Step(session, " 1.3.0-RC.1 ", WorldStartAnswer.Restart, false);
            Step(session, D, WorldStartAnswer.Restart, true);
            Step(session, null, WorldStartAnswer.Allow, false);
            Step(session, D, WorldStartAnswer.Restart, true);
            Step(session, " 1.2.4 ", WorldStartAnswer.StartedDifferent, false);
            Step(session, D, WorldStartAnswer.Restart, true);
            Step(session, null, WorldStartAnswer.Allow, false);
            Step(session, B, WorldStartAnswer.StartedDifferent, false);
            Step(session, " 1.2.3 ", WorldStartAnswer.Allow, false);
        }

        [Fact]
        public void Sequence_CleanStart_UpdatesRollbacksAndClears()
        {
            Session session = new Session(C, C);

            Step(session, C, WorldStartAnswer.Allow, false);
            Step(session, D, WorldStartAnswer.Restart, true);
            Step(session, "2.0.0", WorldStartAnswer.Restart, true);
            Step(session, D, WorldStartAnswer.Restart, true);
            Step(session, "1.3.0-RC.1", WorldStartAnswer.Allow, false);
            Step(session, B, WorldStartAnswer.Restart, true);
            Step(session, A, WorldStartAnswer.Restart, true);
            Step(session, null, WorldStartAnswer.Allow, false);
            Step(session, A, WorldStartAnswer.Restart, true);
            Step(session, "1.3.0-rc.2", WorldStartAnswer.Restart, true);
            Step(session, "1.3.0-RC.2 ", WorldStartAnswer.Restart, false);
            Step(session, C, WorldStartAnswer.Allow, false);
            Step(session, "1.3.0-rc.2", WorldStartAnswer.Restart, true);
        }

        [Fact]
        public void Sequence_PrereleaseStartVersion_IsMatchedWhateverItsSpelling()
        {
            Session session = new Session(A, " 1.3.0-RC.1");

            Step(session, C, WorldStartAnswer.StartedDifferent, false);
            Step(session, D, WorldStartAnswer.Restart, true);
            Step(session, "1.3.0-Rc.1 ", WorldStartAnswer.StartedDifferent, false);
            Step(session, "1.3.0-rc.2", WorldStartAnswer.Restart, true);
            Step(session, A, WorldStartAnswer.Allow, false);
            Step(session, C, WorldStartAnswer.StartedDifferent, false);
        }

        /// <summary>A refused world start shows the popup too, also for the version selected at the start.</summary>
        [Fact]
        public void Sequence_PopupShownForARefusedStart_CountsAsShown()
        {
            Session session = new Session(A, B);

            session.Rule.Announced(B);
            Step(session, B, WorldStartAnswer.StartedDifferent, false);
            session.Rule.Announced(C);
            Step(session, C, WorldStartAnswer.Restart, false);
            session.Rule.Announced(B);
            Step(session, B, WorldStartAnswer.StartedDifferent, false);
            Step(session, C, WorldStartAnswer.Restart, true);
        }

        // ---------------------------------------------------------------- waiting for installs

        [Theory]
        // Nothing is being installed.
        [InlineData(WorldStartAnswer.Allow, false, false, WorldStartAnswer.Allow)]
        [InlineData(WorldStartAnswer.Restart, false, false, WorldStartAnswer.Restart)]
        [InlineData(WorldStartAnswer.StartedDifferent, false, false, WorldStartAnswer.StartedDifferent)]
        // Only other mods.
        [InlineData(WorldStartAnswer.Allow, false, true, WorldStartAnswer.Allow)]
        [InlineData(WorldStartAnswer.Restart, false, true, WorldStartAnswer.Wait)]
        [InlineData(WorldStartAnswer.StartedDifferent, false, true, WorldStartAnswer.Wait)]
        // BetterMods, still being looked up (no install job yet) or being installed.
        [InlineData(WorldStartAnswer.Allow, true, false, WorldStartAnswer.Wait)]
        [InlineData(WorldStartAnswer.Restart, true, false, WorldStartAnswer.Wait)]
        [InlineData(WorldStartAnswer.StartedDifferent, true, false, WorldStartAnswer.Wait)]
        [InlineData(WorldStartAnswer.Allow, true, true, WorldStartAnswer.Wait)]
        [InlineData(WorldStartAnswer.Restart, true, true, WorldStartAnswer.Wait)]
        [InlineData(WorldStartAnswer.StartedDifferent, true, true, WorldStartAnswer.Wait)]
        public void WithInstalls_EveryCombination(
            WorldStartAnswer answer, bool installingSelf, bool installing, WorldStartAnswer expected)
        {
            Assert.Equal(expected, RestartGateRule.WithInstalls(answer, installingSelf, installing));
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void WithInstalls_WaitEndsWithTheInstalls_AndUsesNothingUp(bool installingSelf, bool installing)
        {
            Session session = new Session(A, B);

            foreach (string selected in new[] { B, C, A, D, null })
            {
                WorldStartAnswer answer = session.Decide(selected);
                bool due = session.Due(selected);

                for (int i = 0; i < 2; i++)
                {
                    WorldStartAnswer during = RestartGateRule.WithInstalls(session.Decide(selected), installingSelf, installing);
                    Assert.Equal(installingSelf || answer != WorldStartAnswer.Allow ? WorldStartAnswer.Wait : WorldStartAnswer.Allow, during);

                    Assert.Equal(answer, RestartGateRule.WithInstalls(session.Decide(selected), false, false));
                    Assert.Equal(due, session.Due(selected));
                }
            }
        }

        [Fact]
        public void WithInstalls_BetterModsThenOthers_ThenTheRestart()
        {
            Session session = new Session(A, A);

            Assert.Equal(WorldStartAnswer.Wait, RestartGateRule.WithInstalls(session.Decide(A), true, true));

            // BetterMods is in place and selected; the rest of the run goes on, then ends.
            Assert.Equal(WorldStartAnswer.Wait, RestartGateRule.WithInstalls(session.Decide(B), false, true));
            Assert.Equal(WorldStartAnswer.Restart, RestartGateRule.WithInstalls(session.Decide(B), false, false));
            Assert.True(session.Pops(B));

            // The running version is selected again: the others stop nothing.
            Assert.Equal(WorldStartAnswer.Allow, RestartGateRule.WithInstalls(session.Decide(A), false, true));
        }

        [Fact]
        public void WithInstalls_UnknownState_WaitsOnlyForBetterMods()
        {
            WorldStartAnswer unknown = DifferentStart().Decide(A, B, null);

            Assert.Equal(WorldStartAnswer.Wait, RestartGateRule.WithInstalls(unknown, true, false));
            Assert.Equal(WorldStartAnswer.Wait, RestartGateRule.WithInstalls(unknown, true, true));
            Assert.Equal(WorldStartAnswer.Allow, RestartGateRule.WithInstalls(unknown, false, true));
            Assert.Equal(WorldStartAnswer.Allow, RestartGateRule.WithInstalls(unknown, false, false));
        }

        [Fact]
        public void WaitTexts_NeverOfferQuit_AndArePlainAscii()
        {
            string[] texts =
            {
                RestartGateRule.WaitTitle,
                RestartGateRule.WaitText(false),
                RestartGateRule.WaitText(true),
                RestartGateRule.InWorldWaitText
            };

            Assert.All(texts, text =>
            {
                Assert.False(string.IsNullOrWhiteSpace(text));
                Assert.DoesNotContain("quit", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("exit", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("close the game", text, StringComparison.OrdinalIgnoreCase);
                Assert.All(text, c => Assert.True(c >= ' ' && c <= '~' && c != '<' && c != '>'));
            });
        }

        [Fact]
        public void WaitTexts_NoRestartNeeded_DoNotMentionOne()
        {
            // The title is shared by both texts, so it may not mention one either.
            foreach (string text in new[]
                     { RestartGateRule.WaitTitle, RestartGateRule.WaitText(false), RestartGateRule.InWorldWaitText })
            {
                Assert.DoesNotContain("restart", text, StringComparison.OrdinalIgnoreCase);
            }

            At(RestartGateRule.WaitTitle, "wait");
            At(RestartGateRule.WaitText(false), "BetterMods");
            Assert.True(At(RestartGateRule.WaitText(false), "wait") < At(RestartGateRule.WaitText(false), "try again"));
        }

        /// <summary>
        /// The same text is shown for an update, a rollback and a lookup, so it may not name one of
        /// them. A restart may turn out not to be needed, so it may only be called possible.
        /// </summary>
        private static void AssertClaimsNothingUncertain(string text)
        {
            Assert.DoesNotContain("update", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("install", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("quit", text, StringComparison.OrdinalIgnoreCase);

            foreach (string sentence in text.Split('.'))
            {
                if (!sentence.Contains("restart", StringComparison.OrdinalIgnoreCase)) continue;

                Assert.Matches(@"(?i)\b(may|might|could)\b", sentence);
                Assert.DoesNotMatch(@"(?i)\b(must|will|needs|has to)\b", sentence);
            }
        }

        [Fact]
        public void WaitText_RestartNeeded_SaysToWaitFirst()
        {
            AssertClaimsNothingUncertain(RestartGateRule.WaitText(false));

            string text = RestartGateRule.WaitText(true);
            AssertClaimsNothingUncertain(text);
            Assert.True(At(text, "wait") < At(text, "restart"));
        }

        [Fact]
        public void InWorldWaitText_SaysWhyAndHowItFinishes()
        {
            string text = RestartGateRule.InWorldWaitText;

            AssertClaimsNothingUncertain(text);

            // It may not finish before the player leaves; a lookup or a failed download can.
            Assert.Contains(text.Split('.'), sentence =>
                Regex.IsMatch(sentence, @"(?i)\b(may|might) not (finish|end|complete)\b.*\b(until|unless|before)\b.*\bleave\b"));
        }

        [Fact]
        public void WaitText_TellsThePlayerToWait()
        {
            Assert.Matches(@"(?i)\bwait\b", RestartGateRule.WaitText(false));
            Assert.Matches(@"(?i)\bwait\b", RestartGateRule.WaitText(true));
        }

        [Fact]
        public void InWorldWaitText_TellsThePlayerToWait()
        {
            Assert.Matches(@"(?i)\bwait\b", RestartGateRule.InWorldWaitText);
        }

        /// <summary>
        /// Everything that says nothing about the selection. A restart cannot be needed for a blank
        /// version, so that is unknown too, and not BetterMods being off (which needs no restart).
        /// </summary>
        public static TheoryData<string, string, bool?> UnknownStates => new TheoryData<string, string, bool?>
        {
            { A, A, null },
            { A, B, null },
            { A, C, null },
            { A, null, null },
            { null, null, null },
            { null, B, true },
            { " ", A, false },
            { null, null, false },
            { A, null, true },
            { A, "", true },
            { A, "  ", true }
        };

        [Theory]
        [MemberData(nameof(UnknownStates))]
        public void Announce_Unknown_DoesNotUseUpAPendingPopup(string running, string selected, bool? needsRestart)
        {
            RestartGateRule rule = CleanStart();

            Assert.False(rule.AnnounceDue(running, selected, needsRestart));
            Assert.True(rule.AnnounceDue(A, B, true));
            Assert.False(rule.AnnounceDue(running, selected, needsRestart));
            Assert.True(rule.AnnounceDue(A, B, true));
        }

        [Theory]
        [MemberData(nameof(UnknownStates))]
        public void Announce_Unknown_DoesNotResetAShownPopup(string running, string selected, bool? needsRestart)
        {
            RestartGateRule rule = CleanStart();
            rule.Announced(B);

            Assert.False(rule.AnnounceDue(running, selected, needsRestart));
            Assert.False(rule.AnnounceDue(A, B, true));
        }

        [Theory]
        [MemberData(nameof(UnknownStates))]
        public void Announce_Unknown_DoesNotResetAStartupMismatch(string running, string selected, bool? needsRestart)
        {
            RestartGateRule rule = DifferentStart();

            Assert.False(rule.AnnounceDue(running, selected, needsRestart));
            Assert.False(rule.AnnounceDue(A, B, true));
        }

        /// <summary>
        /// Once per change of version. <see cref="ResidentVersionTable"/> ignores case and padding,
        /// so a spelling that differs only in those is not another version here either.
        /// </summary>
        [Theory]
        [InlineData("1.3.0", " 1.3.0 ")]
        [InlineData("1.3.0-rc.1", "1.3.0-RC.1")]
        public void Announce_SameVersionSpelledDifferently_IsNotANewChange(string first, string again)
        {
            Session changed = new Session(A, A);
            Assert.True(changed.Pops(first));
            Assert.False(changed.Due(again));
        }

        [Theory]
        [InlineData("1.3.0", " 1.3.0 ")]
        [InlineData("1.3.0-rc.1", "1.3.0-RC.1")]
        public void Announce_StartupMismatchSpelledDifferently_DoesNotPop(string first, string again)
        {
            Assert.False(new Session(A, first).Due(again));
        }

        // ---------------------------------------------------------------- 5: the words

        private static string Popup(WorldStartAnswer answer, string running = A, string selected = B, bool listed = true)
        {
            return RestartGateRule.PopupText(answer, running, selected, listed);
        }

        /// <summary>What the game's VtmlParser (VtmlParser.cs:35,136) shows for text: it decodes only these.</summary>
        private static string Shown(string vtml)
        {
            return vtml.Replace("&gt;", ">").Replace("&lt;", "<").Replace("&nbsp;", " ");
        }

        /// <summary>Where <paramref name="part"/> is, regardless of case. Fails when it is missing.</summary>
        private static int At(string text, string part)
        {
            Assert.Contains(part, text, StringComparison.OrdinalIgnoreCase);
            return text.IndexOf(part, StringComparison.OrdinalIgnoreCase);
        }

        [Theory]
        [InlineData(WorldStartAnswer.Restart, true)]
        [InlineData(WorldStartAnswer.Restart, false)]
        [InlineData(WorldStartAnswer.StartedDifferent, true)]
        [InlineData(WorldStartAnswer.StartedDifferent, false)]
        public void Popup_NamesBothVersions_AndIsAscii(WorldStartAnswer answer, bool listed)
        {
            string text = Popup(answer, C, "2.0.0-pre.7", listed);

            Assert.Contains(C, text);
            Assert.Contains("2.0.0-pre.7", text);
            Assert.All(text, c => Assert.True(c == '\n' || (c >= ' ' && c <= '~')));
        }

        [Fact]
        public void Popup_Ordinary_SaysWhichWay_AndToRestartBeforeLoadingAWorld()
        {
            string text = Popup(WorldStartAnswer.Restart);

            Assert.Equal("Restart the game", RestartGateRule.Title);
            Assert.Contains("from " + A + " to " + B, text);
            At(text, "Restart the game before loading a world");
            Assert.DoesNotContain("already differed", text, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Popup_StartupMismatch_GivesBothWaysInOrder()
        {
            string text = Popup(WorldStartAnswer.StartedDifferent);

            Assert.Contains(A + " is running", text);
            Assert.Contains(B + " is selected", text);

            int choose = At(text, "choose " + A + " in Mods");
            int quit = At(text, "quit, start the game without the BetterMods shortcut");
            int load = At(text, "load a world once, quit");
            int shortcut = At(text, "use the shortcut again");
            Assert.True(choose < quit && quit < load && load < shortcut);
        }

        [Fact]
        public void Popup_StartupMismatch_PromisesNothing()
        {
            string text = Popup(WorldStartAnswer.StartedDifferent);

            At(text, "may not fix this");
            Assert.True(At(text, "second way may not work") > At(text, "use the shortcut again"));
            Assert.DoesNotContain("will fix", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("will work", text, StringComparison.OrdinalIgnoreCase);
        }

        [Theory]
        [InlineData(WorldStartAnswer.Restart)]
        [InlineData(WorldStartAnswer.StartedDifferent)]
        public void Popup_UnlistedCopy_SaysReloadModsFirst(WorldStartAnswer answer)
        {
            Assert.DoesNotContain("Reload Mods", Popup(answer));

            string unlisted = Popup(answer, listed: false);
            Assert.True(At(unlisted, "go back to " + A) < At(unlisted, "press Reload Mods"));
            At(unlisted.Substring(At(unlisted, "press Reload Mods")), "first");
        }

        [Theory]
        [InlineData("1.3.0-<b>")]
        [InlineData("</font><a href=\"x\">1.3.0</a>")]
        [InlineData("1.3.0+a&b")]
        [InlineData("1.3.0-'q'")]
        public void Versions_AreShownLiterally_AndNeverAsTags(string version)
        {
            string[] texts =
            {
                Popup(WorldStartAnswer.Restart, A, version, false),
                Popup(WorldStartAnswer.Restart, version, A, false),
                Popup(WorldStartAnswer.StartedDifferent, A, version, false),
                Popup(WorldStartAnswer.StartedDifferent, version, A, false),
                RestartGateRule.InWorldText(A, version),
                RestartGateRule.InWorldText(version, A)
            };

            Assert.All(texts, text =>
            {
                Assert.DoesNotContain("<", text);
                Assert.DoesNotContain(">", text);
                Assert.Contains(version, Shown(text));
            });
        }

        [Fact]
        public void Versions_PaddingAndLineBreaks_AddNoLines()
        {
            string text = Popup(WorldStartAnswer.Restart, " 1.2.3\r\n", "1.3.0\n\nrc.1\t");

            Assert.Contains("from 1.2.3 to 1.3.0 rc.1.", text);
            Assert.DoesNotContain("\n", text);
        }

        [Fact]
        public void Versions_LongOne_IsShortened_WithoutCuttingAnEscape()
        {
            string text = Popup(WorldStartAnswer.Restart, A, new string('<', 60));

            Assert.DoesNotContain("<", text);

            string shown = Shown(text);
            Assert.Contains("<<<...", shown);
            Assert.DoesNotContain(new string('<', 60), shown);
            Assert.DoesNotContain("&", shown);
        }

        [Fact]
        public void InWorldText_NamesBothVersions()
        {
            string text = RestartGateRule.InWorldText(A, C);

            Assert.Contains(A + " is running", text);
            Assert.Contains(C + " is selected", text);
        }
    }
}
