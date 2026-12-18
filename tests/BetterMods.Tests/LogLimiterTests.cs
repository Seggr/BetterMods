using System.Collections.Generic;
using BetterMods.Diagnostics;
using Xunit;

namespace BetterMods.Tests
{
    public class LogLimiterTests
    {
        /// <summary>2026-12-18 14:40:00.000 UTC, a whole minute.</summary>
        private const long Minute = 1797604800000;

        private const int Notification = 6;
        private const int Event = 1;
        private const int Warning = 7;
        private const int Error = 8;
        private const int Fatal = 9;

        private static LogLimiter Spec() => new LogLimiter(DiagnosticsFormat.LogRepeatWindowMs, DiagnosticsFormat.LogLinesPerMinute,
            DiagnosticsFormat.LogProblemLinesPerMinute, DiagnosticsFormat.MaxLogKeys);

        [Fact]
        public void SpecConstants_Match_Docs()
        {
            Assert.Equal(60_000, DiagnosticsFormat.LogRepeatWindowMs);
            Assert.Equal(300, DiagnosticsFormat.LogLinesPerMinute);
            Assert.Equal(1_000, DiagnosticsFormat.LogProblemLinesPerMinute);
            Assert.Equal(2_000, DiagnosticsFormat.MaxLogKeys);
        }

        [Theory]
        [InlineData(7, true)]
        [InlineData(8, true)]
        [InlineData(9, true)]
        [InlineData(3, false)]
        [InlineData(4, false)]
        [InlineData(6, false)]
        [InlineData(10, false)]
        public void IsProblem_WarningErrorFatalOnly(int level, bool expected)
        {
            Assert.Equal(expected, LogLimiter.IsProblem(level));
        }

        [Fact]
        public void FirstOccurrence_WrittenAtOnce_CountOne()
        {
            LogLimiter limiter = Spec();

            LogDecision d = limiter.Hit(false, Error, "boom", false, Minute + 5);

            Assert.Equal(LogOutcome.Write, d.Outcome);
            Assert.Equal(1, d.Count);
            Assert.Equal(Minute + 5, d.FirstT);
            Assert.Equal(1, limiter.KeyCount);
        }

        [Fact]
        public void RepeatsWithin60s_Fold_NextAfterWindow_CarriesCountAndFirstT()
        {
            LogLimiter limiter = Spec();
            long t0 = Minute + 1_000;

            Assert.Equal(LogOutcome.Write, limiter.Hit(false, Error, "boom", false, t0).Outcome);
            Assert.Equal(LogOutcome.Folded, limiter.Hit(false, Error, "boom", false, t0 + 10).Outcome);
            Assert.Equal(LogOutcome.Folded, limiter.Hit(false, Error, "boom", false, t0 + 20).Outcome);
            Assert.Equal(LogOutcome.Folded, limiter.Hit(false, Error, "boom", false, t0 + 59_999).Outcome);

            LogDecision d = limiter.Hit(false, Error, "boom", false, t0 + 60_000);

            Assert.Equal(LogOutcome.Write, d.Outcome);
            Assert.Equal(4, d.Count);
            Assert.Equal(t0 + 10, d.FirstT);
            Assert.Equal(3, limiter.TakeFolded());
            Assert.Equal(0, limiter.TakeFolded());

            // The window restarts at that line: the next repeat folds again.
            Assert.Equal(LogOutcome.Folded, limiter.Hit(false, Error, "boom", false, t0 + 60_001).Outcome);
        }

        [Fact]
        public void AfterWindowWithNothingFolded_WritesCountOne()
        {
            LogLimiter limiter = Spec();

            limiter.Hit(false, Event, "hello", false, Minute);
            LogDecision d = limiter.Hit(false, Event, "hello", false, Minute + 60_000);

            Assert.Equal(LogOutcome.Write, d.Outcome);
            Assert.Equal(1, d.Count);
            Assert.Equal(Minute + 60_000, d.FirstT);
        }

        [Fact]
        public void Key_IsSourceLevelAndExactMessage()
        {
            LogLimiter limiter = Spec();

            Assert.Equal(LogOutcome.Write, limiter.Hit(false, Error, "boom", false, Minute).Outcome);
            Assert.Equal(LogOutcome.Write, limiter.Hit(true, Error, "boom", false, Minute).Outcome);
            Assert.Equal(LogOutcome.Write, limiter.Hit(false, Warning, "boom", false, Minute).Outcome);
            Assert.Equal(LogOutcome.Write, limiter.Hit(false, Error, "boom ", false, Minute).Outcome);
            Assert.Equal(LogOutcome.Write, limiter.Hit(false, Error, "Boom", false, Minute).Outcome);
            Assert.Equal(LogOutcome.Folded, limiter.Hit(false, Error, "boom", false, Minute + 1).Outcome);
            Assert.Equal(5, limiter.KeyCount);
        }

        [Fact]
        public void NullMessage_IsTheEmptyMessage()
        {
            LogLimiter limiter = Spec();

            Assert.Equal(LogOutcome.Write, limiter.Hit(false, Error, null, false, Minute).Outcome);
            Assert.Equal(LogOutcome.Folded, limiter.Hit(false, Error, "", false, Minute + 1).Outcome);
        }

        [Fact]
        public void InfoBudget_300DistinctPerSourcePerMinute_RestDroppedAndCountedPerLevel()
        {
            LogLimiter limiter = Spec();

            for (int i = 0; i < 300; i++)
            {
                Assert.Equal(LogOutcome.Write, limiter.Hit(false, Notification, "n" + i, false, Minute + i).Outcome);
            }

            Assert.Equal(LogOutcome.Dropped, limiter.Hit(false, Notification, "over1", false, Minute + 400).Outcome);
            Assert.Equal(LogOutcome.Dropped, limiter.Hit(false, Event, "over2", false, Minute + 401).Outcome);
            Assert.Equal(LogOutcome.Dropped, limiter.Hit(false, Notification, "over3", false, Minute + 402).Outcome);

            // The other source has its own budget.
            Assert.Equal(LogOutcome.Write, limiter.Hit(true, Notification, "server", false, Minute + 403).Outcome);

            // A known key still folds past the budget (nothing lost).
            Assert.Equal(LogOutcome.Folded, limiter.Hit(false, Notification, "n0", false, Minute + 404).Outcome);

            long[] dropped = limiter.TakeDropped();
            Assert.NotNull(dropped);
            Assert.Equal(LogLimiter.LevelCount + 1, dropped.Length);
            Assert.Equal(2, dropped[Notification]);
            Assert.Equal(1, dropped[Event]);
            Assert.Null(limiter.TakeDropped());

            // The next fixed minute refills the budget.
            Assert.Equal(LogOutcome.Write, limiter.Hit(false, Notification, "next", false, Minute + 60_000).Outcome);
        }

        [Fact]
        public void ProblemBudget_Separate1000_InfoChatterNeverStarvesErrors()
        {
            LogLimiter limiter = Spec();

            for (int i = 0; i < 300; i++) limiter.Hit(false, Notification, "n" + i, false, Minute + 1);
            Assert.Equal(LogOutcome.Dropped, limiter.Hit(false, Notification, "over", false, Minute + 2).Outcome);

            for (int i = 0; i < 1000; i++)
            {
                int level = i % 3 == 0 ? Warning : i % 3 == 1 ? Error : Fatal;
                Assert.Equal(LogOutcome.Write, limiter.Hit(false, level, "p" + i, false, Minute + 3).Outcome);
            }

            Assert.Equal(LogOutcome.Dropped, limiter.Hit(false, Error, "too many", false, Minute + 4).Outcome);
            Assert.Equal(LogOutcome.Write, limiter.Hit(true, Error, "server error", false, Minute + 5).Outcome);

            long[] dropped = limiter.TakeDropped();
            Assert.Equal(1, dropped[Notification]);
            Assert.Equal(1, dropped[Error]);
            Assert.Equal(0, dropped[Warning]);
        }

        [Fact]
        public void RepeatsSpendNoBudget_ASpammedLineCostsOneLinePerWindow()
        {
            LogLimiter limiter = Spec();

            int writes = 0;
            for (int i = 0; i < 10_000; i++)
            {
                if (limiter.Hit(false, Error, "spam", false, Minute + i).Outcome == LogOutcome.Write) writes++;
            }

            Assert.Equal(1, writes);

            // 999 more distinct errors still fit this minute's problem budget.
            for (int i = 0; i < 999; i++)
            {
                Assert.Equal(LogOutcome.Write, limiter.Hit(false, Error, "e" + i, false, Minute + 20_000).Outcome);
            }

            Assert.Equal(9_999, limiter.TakeFolded());
        }

        [Fact]
        public void KnownKey_AfterWindow_ButBudgetSpent_FoldsInsteadOfDropping()
        {
            LogLimiter limiter = Spec();
            limiter.Hit(false, Notification, "key", false, Minute);

            long next = Minute + 60_000;
            for (int i = 0; i < 300; i++) limiter.Hit(false, Notification, "fill" + i, false, next);

            Assert.Equal(LogOutcome.Folded, limiter.Hit(false, Notification, "key", false, next + 1).Outcome);
            Assert.Null(limiter.TakeDropped());

            List<LogPending> pending = limiter.TakePending(next + 2, all: true);
            LogPending p = Assert.Single(pending, x => x.Message == "key");
            Assert.Equal(1, p.Count);
        }

        [Fact]
        public void TakePending_OnlyAfterWindow_TLastFolded_ThenReset()
        {
            LogLimiter limiter = Spec();
            long t0 = Minute + 100;

            limiter.Hit(true, Warning, "w", true, t0);
            limiter.Hit(true, Warning, "w", true, t0 + 5);
            limiter.Hit(true, Warning, "w", true, t0 + 7);

            Assert.Empty(limiter.TakePending(t0 + 59_999, all: false));

            LogPending p = Assert.Single(limiter.TakePending(t0 + 60_000, all: false));
            Assert.True(p.Server);
            Assert.Equal(Warning, p.Level);
            Assert.Equal("w", p.Message);
            Assert.True(p.Truncated);
            Assert.Equal(2, p.Count);
            Assert.Equal(t0 + 5, p.FirstT);
            Assert.Equal(t0 + 7, p.LastT);

            // Reset as if written at the flush: nothing left; idle past its window it is forgotten, so it is new again.
            Assert.Empty(limiter.TakePending(t0 + 200_000, all: true));
            Assert.Equal(LogOutcome.Write, limiter.Hit(true, Warning, "w", true, t0 + 200_001).Outcome);
        }

        [Fact]
        public void TakePending_FlushResetsWindow_RepeatAfterFlushFolds()
        {
            LogLimiter limiter = Spec();

            limiter.Hit(false, Error, "x", false, Minute);
            limiter.Hit(false, Error, "x", false, Minute + 1);
            Assert.Single(limiter.TakePending(Minute + 60_000, all: false));

            Assert.Equal(LogOutcome.Folded, limiter.Hit(false, Error, "x", false, Minute + 60_001).Outcome);
        }

        [Fact]
        public void TakePending_All_TakesEvenWithinWindow_SortedByLastT()
        {
            LogLimiter limiter = Spec();

            limiter.Hit(false, Error, "late", false, Minute);
            limiter.Hit(false, Error, "early", false, Minute);
            limiter.Hit(false, Error, "late", false, Minute + 30);
            limiter.Hit(false, Error, "early", false, Minute + 10);
            limiter.Hit(false, Error, "quiet", false, Minute);

            Assert.Empty(limiter.TakePending(Minute + 31, all: false));

            List<LogPending> all = limiter.TakePending(Minute + 31, all: true);
            Assert.Equal(2, all.Count);
            Assert.Equal("early", all[0].Message);
            Assert.Equal("late", all[1].Message);
        }

        [Fact]
        public void IdleKeys_ForgottenOnlyAfterWindow_ThenWrittenAgainAsNew()
        {
            LogLimiter limiter = Spec();

            limiter.Hit(false, Event, "a", false, Minute);
            limiter.Hit(false, Event, "b", false, Minute + 30_000);
            Assert.Equal(2, limiter.KeyCount);

            limiter.TakePending(Minute + 59_999, all: false);
            Assert.Equal(2, limiter.KeyCount);

            limiter.TakePending(Minute + 60_000, all: false);
            Assert.Equal(1, limiter.KeyCount);

            limiter.TakePending(Minute + 90_000, all: true);
            Assert.Equal(0, limiter.KeyCount);

            LogDecision d = limiter.Hit(false, Event, "a", false, Minute + 90_001);
            Assert.Equal(LogOutcome.Write, d.Outcome);
            Assert.Equal(1, d.Count);
        }

        [Fact]
        public void KeyWithPending_NotEvicted_UntilTaken()
        {
            LogLimiter limiter = Spec();

            limiter.Hit(false, Event, "a", false, Minute);
            limiter.Hit(false, Event, "a", false, Minute + 1);

            List<LogPending> taken = limiter.TakePending(Minute + 60_000, all: false);
            Assert.Single(taken);
            Assert.Equal(1, limiter.KeyCount);

            limiter.TakePending(Minute + 120_000, all: false);
            Assert.Equal(0, limiter.KeyCount);
        }

        [Fact]
        public void MaxKeys_NewKeysPastLimit_WrittenWithoutCollapsing_StillBudgeted()
        {
            LogLimiter limiter = new LogLimiter(60_000, 300, 1000, 2);

            limiter.Hit(false, Error, "a", false, Minute);
            limiter.Hit(false, Error, "b", false, Minute);
            Assert.Equal(2, limiter.KeyCount);

            Assert.Equal(LogOutcome.Write, limiter.Hit(false, Error, "c", false, Minute + 1).Outcome);
            Assert.Equal(LogOutcome.Write, limiter.Hit(false, Error, "c", false, Minute + 2).Outcome);
            Assert.Equal(2, limiter.KeyCount);
            Assert.Equal(LogOutcome.Folded, limiter.Hit(false, Error, "a", false, Minute + 3).Outcome);

            LogLimiter tiny = new LogLimiter(60_000, 1, 1, 0);
            Assert.Equal(LogOutcome.Write, tiny.Hit(false, Event, "x", false, Minute).Outcome);
            Assert.Equal(LogOutcome.Dropped, tiny.Hit(false, Event, "x", false, Minute + 1).Outcome);
        }

        [Fact]
        public void TakeDropped_OutOfRangeLevel_CountedInLastSlot()
        {
            LogLimiter limiter = new LogLimiter(60_000, 0, 0, 10);

            Assert.Equal(LogOutcome.Dropped, limiter.Hit(false, 99, "x", false, Minute).Outcome);
            Assert.Equal(LogOutcome.Dropped, limiter.Hit(false, -1, "y", false, Minute).Outcome);
            Assert.Equal(LogOutcome.Dropped, limiter.Hit(false, Error, "z", false, Minute).Outcome);

            long[] dropped = limiter.TakeDropped();
            Assert.Equal(2, dropped[LogLimiter.LevelCount]);
            Assert.Equal(1, dropped[Error]);
            Assert.Equal(0, limiter.KeyCount);
        }

        [Fact]
        public void Budget_IsPerFixedUtcMinute_NotRolling()
        {
            LogLimiter limiter = new LogLimiter(60_000, 2, 2, 100);

            Assert.Equal(LogOutcome.Write, limiter.Hit(false, Event, "a", false, Minute + 59_000).Outcome);
            Assert.Equal(LogOutcome.Write, limiter.Hit(false, Event, "b", false, Minute + 59_500).Outcome);
            Assert.Equal(LogOutcome.Dropped, limiter.Hit(false, Event, "c", false, Minute + 59_999).Outcome);
            Assert.Equal(LogOutcome.Write, limiter.Hit(false, Event, "d", false, Minute + 60_000).Outcome);
        }
    }
}
