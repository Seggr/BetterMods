using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Licensing;
using Xunit;

namespace BetterMods.Tests
{
    public class LicenseQueueTests
    {
        private readonly HashSet<string> accepted = new HashSet<string>();
        private readonly LicenseQueue queue;

        public LicenseQueueTests()
        {
            queue = new LicenseQueue(info => !accepted.Contains(info.ModId));
        }

        private static LicenseInfo Info(string id, string fingerprint = "f") => new LicenseInfo { ModId = id, Version = "1.0.0", Fingerprint = fingerprint };

        private static LicenseRequest Request(LicensePromptKind kind, params string[] ids) => Request(kind, null, false, ids);

        private static LicenseRequest Request(LicensePromptKind kind, LicenseDeclinePlanner planner, bool inWorld, params string[] ids)
        {
            return new LicenseRequest(kind, ids.Select(id => Info(id)).ToList(), inWorld, planner, null);
        }

        private LicenseRequest Show(LicenseRequest request)
        {
            Assert.Empty(queue.Add(request));
            Assert.Empty(queue.Next(_ => LicenseShow.Now));
            Assert.Same(request, queue.Current);
            return request;
        }

        // ---------------------------------------------------------------- displaced prompts

        [Theory]
        [InlineData(LicensePromptKind.ServerJoin)]
        [InlineData(LicensePromptKind.WorldStart)]
        public void InstallDisplacedByAStart_AsksAgain_AndIsNeverDeclined(LicensePromptKind start)
        {
            LicenseRequest install = Show(Request(LicensePromptKind.Install, "alpha"));

            Assert.Empty(queue.Add(Request(start, "beta")));
            Assert.Null(queue.Current);
            Assert.False(install.Outcome.Cancelled);

            Assert.Empty(queue.Next(_ => LicenseShow.Now));
            Assert.Equal(start, queue.Current.Kind);
            queue.Answer(LicenseAnswer.Accept);
            queue.Finish();

            queue.Next(_ => LicenseShow.Now);
            Assert.Same(install, queue.Current);
            Assert.Equal("alpha", queue.NextItem().ModId);
            Assert.True(queue.Answer(LicenseAnswer.Accept));
            Assert.True(queue.Finish().Outcome.AllAllowed);
        }

        [Fact]
        public void InstallWhoseWindowDisappeared_AsksAgain()
        {
            LicenseRequest install = Show(Request(LicensePromptKind.Install, "alpha"));

            Assert.Empty(queue.PutAway());
            Assert.True(queue.HasWaiting);
            Assert.Equal((1, 1), PositionOfNext());
            Assert.Same(install, queue.Current);
            Assert.True(install.Outcome.AllAllowed);
        }

        private (int, int) PositionOfNext()
        {
            queue.Next(_ => LicenseShow.Now);
            return queue.Position();
        }

        [Fact]
        public void OtherQuestions_EndCancelled_WhenDisplaced()
        {
            LicenseRequest current = Show(Request(LicensePromptKind.StartUp, "alpha"));
            LicenseRequest waiting = Request(LicensePromptKind.Profile, "beta");
            queue.Add(waiting);

            List<LicenseRequest> ended = queue.Add(Request(LicensePromptKind.WorldStart, "gamma"));

            Assert.Equal(new[] { waiting, current }, ended);
            Assert.All(ended, request => Assert.True(request.Outcome.Cancelled));
            Assert.All(ended, request => Assert.Empty(request.Outcome.Declined));
        }

        [Fact]
        public void LeavingAWorld_EndsItsQuestions_NotInstalls()
        {
            LicenseRequest loaded = Request(LicensePromptKind.Loaded, null, true, "alpha");
            LicenseRequest install = Request(LicensePromptKind.Install, null, true, "beta");
            queue.Add(install);
            queue.Add(loaded);

            Assert.Equal(new[] { loaded }, queue.LeaveWorld());
            queue.Next(_ => LicenseShow.Now);
            Assert.Same(install, queue.Current);
        }

        // ---------------------------------------------------------------- order

        [Fact]
        public void InstallsWaitBehindOthers_AlsoOneThatWasPutBack()
        {
            Show(Request(LicensePromptKind.Install, "alpha"));
            LicenseRequest enable = Request(LicensePromptKind.Enable, "beta");
            queue.Add(enable);
            queue.PutAway();

            queue.Next(_ => LicenseShow.Now);
            Assert.Same(enable, queue.Current);
        }

        [Fact]
        public void InstallsCountAsOneSeries()
        {
            queue.Add(Request(LicensePromptKind.Install, "alpha"));
            queue.Add(Request(LicensePromptKind.Install, "beta"));

            Assert.Equal((1, 2), PositionOfNext());
            queue.Answer(LicenseAnswer.Accept);
            queue.Finish();
            Assert.Equal((2, 2), PositionOfNext());
        }

        [Fact]
        public void Next_HandlesLater_Never_AndAnsweredMeanwhile()
        {
            LicenseRequest never = Request(LicensePromptKind.Enable, "alpha");
            LicenseRequest settled = Request(LicensePromptKind.Profile, "beta");
            LicenseRequest later = Request(LicensePromptKind.Install, "gamma");
            queue.Add(never);
            queue.Add(settled);
            queue.Add(later);
            accepted.Add("beta");

            List<LicenseRequest> ended = queue.Next(request => request == never ? LicenseShow.Never : LicenseShow.Later);

            Assert.Equal(new[] { never, settled }, ended);
            Assert.True(never.Outcome.NotShown && never.Outcome.Cancelled);
            Assert.True(settled.Outcome.AllAllowed);
            Assert.Null(queue.Current);
            Assert.True(queue.HasWaiting);
        }

        // ---------------------------------------------------------------- answers

        [Fact]
        public void Answers_AreKept_ClosingEndsTheRequest()
        {
            LicenseRequest request = Show(Request(LicensePromptKind.StartUp, "alpha", "beta", "gamma"));

            Assert.False(queue.Answer(LicenseAnswer.Decline));
            Assert.Equal((2, 3), queue.Position());
            Assert.True(queue.Answer(LicenseAnswer.Closed));
            Assert.Same(request, queue.Finish());
            Assert.True(request.Outcome.Cancelled);
            Assert.True(request.Outcome.IsDeclined("ALPHA"));
            Assert.False(request.Outcome.IsDeclined("beta"));
        }

        [Fact]
        public void OneDecline_EndsAJoin()
        {
            Show(Request(LicensePromptKind.ServerJoin, "alpha", "beta"));

            Assert.True(queue.Answer(LicenseAnswer.Decline));
            Assert.False(queue.Finish().Outcome.AllAllowed);
        }

        [Fact]
        public void WhatCannotBeShown_IsLetThrough_AndSaidSo()
        {
            LicenseRequest request = Show(Request(LicensePromptKind.WorldStart, "alpha"));

            queue.SkipUnshown();

            Assert.Null(queue.NextItem());
            Assert.True(request.Outcome.AllAllowed);
            Assert.Equal("alpha", Assert.Single(request.Outcome.Unasked).ModId);
        }

        [Fact]
        public void LetAllThrough_LeavesNobodyWaiting()
        {
            Show(Request(LicensePromptKind.Profile, "alpha"));
            queue.Add(Request(LicensePromptKind.Install, "beta"));

            List<LicenseRequest> ended = queue.LetAllThrough();

            Assert.Equal(2, ended.Count);
            Assert.All(ended, request => Assert.True(request.Outcome.AllAllowed));
            Assert.Null(queue.Current);
            Assert.False(queue.HasWaiting);
        }

        [Fact]
        public void Decline_TakesDependentsAlong_AndDoesNotAskAboutThem()
        {
            LicensedCopy[] copies =
            {
                new LicensedCopy { ModId = "lib", Version = "1.0.0", Enabled = true },
                new LicensedCopy
                {
                    ModId = "mod", Version = "1.0.0", Name = "The mod", Enabled = true,
                    Dependencies = new[] { new KeyValuePair<string, string>("lib", "") }
                }
            };
            LicenseDeclinePlanner planner = new LicenseDeclinePlanner(copies, _ => true, (_, _) => true, _ => true);
            LicenseRequest request = Show(Request(LicensePromptKind.WorldStart, planner, false, "lib", "mod"));

            Assert.Equal("The mod", Assert.Single(request.DependentsOfNext()).Name);
            Assert.False(queue.Answer(LicenseAnswer.Decline));

            Assert.Null(queue.NextItem());
            Assert.False(request.Outcome.IsDeclined("mod"));
            Assert.True(request.Outcome.IsOff("mod"));
        }

        // ---------------------------------------------------------------- asking until nothing is open

        [Fact]
        public void Rounds_AskAgainAboutWhatIsNew_ThenGoOn()
        {
            Queue<List<LicenseInfo>> open = new Queue<List<LicenseInfo>>(new[]
            {
                new List<LicenseInfo> { Info("alpha") }, new List<LicenseInfo> { Info("beta") }, new List<LicenseInfo>()
            });
            List<string> asked = new List<string>();
            Action<LicenseOutcome> answered = null;
            int went = 0;

            Assert.False(LicenseRounds.Settle(open.Dequeue, (pending, then) =>
            {
                asked.AddRange(pending.Select(info => info.ModId));
                answered = then;
            }, outcome => outcome.AllAllowed, () => went++));

            answered(new LicenseOutcome());
            Assert.Equal(new[] { "alpha", "beta" }, asked);
            Assert.Equal(0, went);

            answered(new LicenseOutcome());
            Assert.Equal(1, went);
        }

        [Fact]
        public void Named_OnlyWhenThePromptsNamedExactlyThose()
        {
            LicenseOutcome outcome = new LicenseOutcome();
            Assert.True(outcome.Named(new LicensedCopy[0]));

            outcome.AlsoOff.Add("Beta");
            Assert.True(outcome.Named(new[] { new LicensedCopy { ModId = "beta" } }));
            Assert.False(outcome.Named(new LicensedCopy[0]));
            Assert.False(outcome.Named(new[] { new LicensedCopy { ModId = "beta" }, new LicensedCopy { ModId = "gamma" } }));
        }

        [Theory]
        [InlineData(false, false, true, "apply")]
        [InlineData(false, true, true, "store apply")]
        [InlineData(false, true, false, "store refuse")]
        [InlineData(true, false, true, "")]
        [InlineData(true, true, true, "")]
        public void Profile_IsAppliedOnly_WhenTheDeclinedModsAreOffInIt(bool closed, bool declined, bool held, string expected)
        {
            List<string> done = new List<string>();
            LicenseOutcome outcome = new LicenseOutcome { Cancelled = closed };
            if (declined) outcome.Declined.Add(new LicenseInfo { ModId = "alpha", Version = "1.0.0" });
            LicenseDeclinePlanner planner = new LicenseDeclinePlanner(
                new[] { new LicensedCopy { ModId = "alpha", Version = "1.0.0", Enabled = true } }, _ => true, (_, _) => true, _ => true);

            LicenseRounds.Apply(outcome, planner, off =>
            {
                done.Add("store");
                return off.ConvertAll(_ => held);
            }, () => done.Add("apply"), () => done.Add("refuse"));

            Assert.Equal(expected, string.Join(" ", done));
        }

        [Fact]
        public void Rounds_NothingOpen_GoesAheadAtOnce()
        {
            Assert.True(LicenseRounds.Settle(() => new List<LicenseInfo>(), (_, _) => Assert.Fail("asked"), _ => true, () => Assert.Fail("went on by itself")));
        }

        [Fact]
        public void Rounds_StopWhenTheAnswersCannotBeActedOn()
        {
            int asked = 0;
            LicenseRounds.Settle(() => new List<LicenseInfo> { Info("alpha") }, (_, then) =>
            {
                asked++;
                then(new LicenseOutcome { Cancelled = true });
            }, outcome => outcome.AllAllowed, () => Assert.Fail("went on"));

            Assert.Equal(1, asked);
        }

        [Fact]
        public void Rounds_DoNotLoopOnALicenseThatCannotBeShown_ButAskAboutAChangedOne()
        {
            LicenseInfo open = Info("alpha");
            int asked = 0, went = 0;

            LicenseRounds.Settle(() => new List<LicenseInfo> { open }, (pending, then) =>
            {
                Assert.True(++asked <= 2);
                LicenseOutcome outcome = new LicenseOutcome();
                outcome.Unasked.AddRange(pending);
                if (asked == 1) open = Info("alpha", "another");
                then(outcome);
            }, _ => true, () => went++);

            Assert.Equal(2, asked);
            Assert.Equal(1, went);
        }
    }
}
