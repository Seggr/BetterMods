using System.Collections.Generic;
using BetterMods.Diagnostics;
using Xunit;

namespace BetterMods.Tests
{
    public class GroupRateLimiterTests
    {
        private const long Window = 10_000;

        [Fact]
        public void FirstHit_IsEmittedAsFirst_CountOne()
        {
            GroupRateLimiter limiter = new GroupRateLimiter(Window, 10);

            RateDecision d = limiter.Hit("a", 1000, 52.4, null);

            Assert.Equal(RateOutcome.Emit, d.Outcome);
            Assert.True(d.First);
            Assert.Equal(1, d.Count);
            Assert.Equal(52.4, d.Max);
            Assert.Equal(1, limiter.GroupCount);
        }

        [Fact]
        public void WithinWindow_Suppressed_ThenFoldedIntoNextRecord_CountAndMax()
        {
            GroupRateLimiter limiter = new GroupRateLimiter(Window, 10);
            limiter.Hit("a", 0, 10, null);

            Assert.Equal(RateOutcome.Suppressed, limiter.Hit("a", 1000, 90, null).Outcome);
            Assert.Equal(RateOutcome.Suppressed, limiter.Hit("a", 9999, 30, null).Outcome);

            RateDecision d = limiter.Hit("a", 10_000, 20, null);

            Assert.Equal(RateOutcome.Emit, d.Outcome);
            Assert.False(d.First);
            Assert.Equal(3, d.Count);
            Assert.Equal(90, d.Max);
        }

        [Fact]
        public void WindowRestartsAtEachRecord_AndPendingIsReset()
        {
            GroupRateLimiter limiter = new GroupRateLimiter(Window, 10);
            limiter.Hit("a", 0, 10, null);
            limiter.Hit("a", 5000, 99, null);
            limiter.Hit("a", 10_000, 1, null);

            Assert.Equal(RateOutcome.Suppressed, limiter.Hit("a", 19_999, 7, null).Outcome);
            RateDecision d = limiter.Hit("a", 20_000, 3, null);
            Assert.Equal(2, d.Count);
            Assert.Equal(7, d.Max);

            RateDecision lone = limiter.Hit("a", 40_000, 5, null);
            Assert.Equal(1, lone.Count);
            Assert.Equal(5, lone.Max);
        }

        [Fact]
        public void Groups_AreIndependent()
        {
            GroupRateLimiter limiter = new GroupRateLimiter(Window, 10);
            limiter.Hit("a", 0, 1, null);

            RateDecision b = limiter.Hit("b", 1, 1, null);

            Assert.Equal(RateOutcome.Emit, b.Outcome);
            Assert.True(b.First);
        }

        [Fact]
        public void TakePending_OnlyDueGroupsWithLeftovers_LatestTag_ThenReset()
        {
            GroupRateLimiter limiter = new GroupRateLimiter(Window, 10);
            limiter.Hit("a", 0, 1, "a0");
            limiter.Hit("a", 1000, 40, "a1");
            limiter.Hit("a", 2000, 15, "a2");
            limiter.Hit("b", 0, 1, "b0");          // no leftovers
            limiter.Hit("c", 5000, 1, "c0");
            limiter.Hit("c", 6000, 2, "c1");       // leftovers, not due at 12000

            Assert.Empty(limiter.TakePending(9_999, all: false));

            List<RatePending> pending = limiter.TakePending(12_000, all: false);

            RatePending a = Assert.Single(pending);
            Assert.Equal("a", a.Key);
            Assert.Equal("a2", a.Tag);
            Assert.Equal(2, a.Count);
            Assert.Equal(40, a.Max);

            Assert.Empty(limiter.TakePending(12_001, all: false));

            // Taken leftovers count as a record: the window restarts at the take.
            Assert.Equal(RateOutcome.Suppressed, limiter.Hit("a", 21_999, 1, null).Outcome);
            Assert.Equal(RateOutcome.Emit, limiter.Hit("a", 22_000, 1, null).Outcome);
        }

        [Fact]
        public void TakePending_All_TakesEveryLeftover()
        {
            GroupRateLimiter limiter = new GroupRateLimiter(Window, 10);
            limiter.Hit("c", 5000, 1, null);
            limiter.Hit("c", 6000, 2, null);
            limiter.Hit("d", 5000, 1, null);

            List<RatePending> pending = limiter.TakePending(6001, all: true);

            RatePending c = Assert.Single(pending);
            Assert.Equal("c", c.Key);
            Assert.Equal(1, c.Count);
            Assert.Equal(2, c.Max);
        }

        [Fact]
        public void GroupLimit_NewGroupsOverflow_ExistingStillWork()
        {
            GroupRateLimiter limiter = new GroupRateLimiter(Window, 2);
            limiter.Hit("a", 0, 1, null);
            limiter.Hit("b", 0, 1, null);

            Assert.Equal(RateOutcome.Overflow, limiter.Hit("c", 0, 1, null).Outcome);
            Assert.Equal(RateOutcome.Overflow, limiter.Hit("c", 50_000, 1, null).Outcome);

            Assert.Equal(2, limiter.Overflowed);
            Assert.Equal(2, limiter.GroupCount);
            Assert.Equal(RateOutcome.Emit, limiter.Hit("a", 50_000, 1, null).Outcome);
        }

        [Fact]
        public void Constructor_ClampsBadArguments_NullKeyIsEmptyKey()
        {
            GroupRateLimiter limiter = new GroupRateLimiter(-5, 0);

            Assert.Equal(RateOutcome.Emit, limiter.Hit(null, 0, 1, null).Outcome);
            Assert.Equal(RateOutcome.Emit, limiter.Hit("", 0, 1, null).Outcome); // window 0: every hit emits
            Assert.Equal(RateOutcome.Overflow, limiter.Hit("x", 0, 1, null).Outcome); // max groups 1
        }

        [Fact]
        public void WindowCap_AtMostCapacityPerAlignedWindow_RestCounted()
        {
            WindowCap cap = new WindowCap(60_000, 3);

            Assert.True(cap.TryTake(60_000));
            Assert.True(cap.TryTake(60_001));
            Assert.True(cap.TryTake(119_000));
            Assert.False(cap.TryTake(119_999));
            Assert.False(cap.TryTake(119_999));

            Assert.True(cap.TryTake(120_000)); // next aligned window
            Assert.Equal(2, cap.TakeDropped());
            Assert.Equal(0, cap.TakeDropped());
        }

        [Fact]
        public void WindowCap_ZeroCapacity_RefusesAll_NegativeClockWorks()
        {
            WindowCap none = new WindowCap(1000, -1);
            Assert.False(none.TryTake(0));
            Assert.Equal(1, none.TakeDropped());

            WindowCap cap = new WindowCap(1000, 1);
            Assert.True(cap.TryTake(-1));
            Assert.False(cap.TryTake(-1000));
            Assert.True(cap.TryTake(0));
        }
    }
}
