using System;
using BetterMods.Profiling;
using Xunit;

namespace BetterMods.Tests
{
    public class TickAccumulatorTests
    {
        /// <summary>1000 ticks to a second, so a timestamp of N * 1000 is the start of second N.</summary>
        private const long Tps = 1000;

        private static long At(long second, long offset = 0) => second * Tps + offset;

        [Fact]
        public void Record_FirstCall_IsTrue_SameSecond_False_NewSecond_True()
        {
            TickAccumulator acc = new TickAccumulator(Tps);

            Assert.True(acc.Record(0, 5, At(3)));
            Assert.False(acc.Record(0, 5, At(3, 500)));
            Assert.False(acc.Record(1, 5, At(3, 999)));
            Assert.True(acc.Record(0, 5, At(4)));
            Assert.False(acc.Record(0, 5, At(4, 1)));
            Assert.True(acc.Record(0, 5, At(7)));
        }

        [Fact]
        public void Record_EarlierTimestamp_DoesNotRollBack()
        {
            TickAccumulator acc = new TickAccumulator(Tps);
            acc.Record(0, 5, At(5));

            Assert.False(acc.Record(0, 5, At(2)));
            Assert.Equal(5, acc.Snapshot().Second);
        }

        [Fact]
        public void Record_NegativeGroupOrElapsed_IgnoredAndDoesNotStartClock()
        {
            TickAccumulator acc = new TickAccumulator(Tps);

            Assert.False(acc.Record(-1, 5, At(0)));
            Assert.False(acc.Record(0, -5, At(0)));

            TickSnapshot empty = acc.Snapshot();
            Assert.Equal(0, empty.GroupCount);
            Assert.Equal(long.MinValue, empty.StartSecond);

            // The clock was not started, so the next real call is still "first of the session".
            Assert.True(acc.Record(0, 5, At(0)));
            Assert.Equal(5, acc.Snapshot().Total(0));
            Assert.Equal(1, acc.Snapshot().Calls(0));
        }

        [Fact]
        public void Record_ZeroElapsed_CountsAsCall()
        {
            TickAccumulator acc = new TickAccumulator(Tps);
            acc.Record(2, 0, 0);

            TickSnapshot snap = acc.Snapshot();
            Assert.Equal(1, snap.Calls(2));
            Assert.Equal(0, snap.Total(2));
        }

        [Fact]
        public void Record_HighGroup_GrowsArrays_LowerGroupsKeepValues()
        {
            TickAccumulator acc = new TickAccumulator(Tps);
            acc.Record(0, 11, 0);
            acc.Record(3, 22, 0);
            acc.Record(100, 33, 0);
            acc.Record(1000, 44, 0);

            TickSnapshot snap = acc.Snapshot();
            Assert.True(snap.GroupCount >= 1001);
            Assert.Equal(11, snap.Total(0));
            Assert.Equal(22, snap.Total(3));
            Assert.Equal(33, snap.Total(100));
            Assert.Equal(44, snap.Total(1000));
            Assert.Equal(0, snap.Total(50));
            Assert.Equal(0, snap.Calls(999));
        }

        [Fact]
        public void Record_GrowthAfterCompletedSecond_WindowStillReadsOldRow()
        {
            TickAccumulator acc = new TickAccumulator(Tps);
            acc.Record(0, 100, At(0));
            acc.Record(50, 7, At(1)); // grows after second 0 was stored with the short row

            acc.Advance(At(2));
            TickSnapshot snap = acc.Snapshot();
            Assert.Equal(100, snap.WindowTicks(0, 2));
            Assert.Equal(7, snap.WindowTicks(50, 2));
        }

        [Fact]
        public void TotalCallsMax_PerGroup()
        {
            TickAccumulator acc = new TickAccumulator(Tps);
            acc.Record(2, 30, At(0));
            acc.Record(2, 50, At(1));
            acc.Record(2, 10, At(5));
            acc.Record(1, 7, At(5));

            TickSnapshot snap = acc.Snapshot();
            Assert.Equal(90, snap.Total(2));
            Assert.Equal(3, snap.Calls(2));
            Assert.Equal(50, snap.Max(2));
            Assert.Equal(7, snap.Total(1));
            Assert.Equal(1, snap.Calls(1));
            Assert.Equal(7, snap.Max(1));
        }

        [Fact]
        public void Advance_FirstCall_True_SameSecond_False_LaterSecond_True()
        {
            TickAccumulator acc = new TickAccumulator(Tps);

            Assert.True(acc.Advance(At(1)));
            Assert.False(acc.Advance(At(1, 999)));
            Assert.True(acc.Advance(At(2)));
            Assert.False(acc.Advance(At(0)));
        }

        [Fact]
        public void Advance_DoesNotRecord()
        {
            TickAccumulator acc = new TickAccumulator(Tps);
            acc.Advance(At(0));
            acc.Advance(At(4));

            TickSnapshot snap = acc.Snapshot();
            Assert.Equal(0, snap.GroupCount);
            Assert.Equal(0, snap.WindowTicks(0, 4));
            Assert.Equal(0, snap.StartSecond);
            Assert.Equal(4, snap.Second);
        }

        [Fact]
        public void Window_CompletedSecondsOnly_InProgressSecondExcluded()
        {
            TickAccumulator acc = new TickAccumulator(Tps);
            acc.Record(0, 100, At(0));
            acc.Record(0, 40, At(1));
            acc.Record(0, 3, At(2)); // second 2 in progress

            TickSnapshot snap = acc.Snapshot();
            Assert.Equal(2, snap.Second);
            Assert.Equal(140, snap.WindowTicks(0, 2));
            Assert.Equal(100, snap.WindowTicks(0, 1));
            Assert.Equal(0, snap.WindowTicks(0, 0));
        }

        [Fact]
        public void WindowTicks_OnlySecondsNowMinus10ToNowMinus1()
        {
            TickAccumulator acc = new TickAccumulator(Tps);
            acc.Record(0, 100, At(0));
            acc.Record(0, 7, At(5));
            acc.Advance(At(6));

            TickSnapshot snap = acc.Snapshot();
            Assert.Equal(107, snap.WindowTicks(0, 6));
            Assert.Equal(107, snap.WindowTicks(0, 10)); // [0, 9]
            Assert.Equal(7, snap.WindowTicks(0, 11));   // [1, 10]: second 0 out
            Assert.Equal(7, snap.WindowTicks(0, 15));   // [5, 14]
            Assert.Equal(0, snap.WindowTicks(0, 16));   // [6, 15]
            Assert.Equal(100, snap.WindowTicks(0, 5));  // [-5, 4]: second 5 excluded
            Assert.Equal(100, snap.WindowTicks(0, 1));
        }

        [Fact]
        public void Advance_GapOfExactlyWindow_KeepsLastSecond()
        {
            TickAccumulator acc = new TickAccumulator(Tps);
            acc.Record(0, 100, At(0));
            Assert.True(acc.Advance(At(10)));

            Assert.Equal(100, acc.Snapshot().WindowTicks(0, 10));
        }

        [Fact]
        public void Advance_GapLongerThanWindow_OldSecondDropsOut()
        {
            TickAccumulator acc = new TickAccumulator(Tps);
            acc.Record(0, 100, At(0));
            Assert.True(acc.Advance(At(25)));

            TickSnapshot snap = acc.Snapshot();
            Assert.Equal(25, snap.Second);
            Assert.Equal(0, snap.WindowTicks(0, 25));
            Assert.Equal(0, snap.WindowTicks(0, 1)); // ring slot of second 0 was overwritten by an empty second
            Assert.Equal(100, snap.Total(0));         // totals are kept
            Assert.Equal(10, snap.WindowSecondsCovered(25));

            acc.Record(0, 9, At(25));
            acc.Advance(At(26));
            Assert.Equal(9, acc.Snapshot().WindowTicks(0, 26));
        }

        [Fact]
        public void Reset_DropsEverything_SetsGeneration_NextRecordIsFirst()
        {
            TickAccumulator acc = new TickAccumulator(Tps, generation: 3);
            Assert.Equal(3, acc.Generation);
            acc.Record(4, 100, At(0));
            acc.Record(4, 100, At(1));

            acc.Reset(7);

            TickSnapshot snap = acc.Snapshot();
            Assert.Equal(7, snap.Generation);
            Assert.Equal(0, snap.GroupCount);
            Assert.Equal(0, snap.Total(4));
            Assert.Equal(long.MinValue, snap.StartSecond);
            Assert.Equal(0, snap.WindowTicks(4, 2));

            Assert.True(acc.Record(4, 5, At(1, 10)));
            TickSnapshot after = acc.Snapshot();
            Assert.Equal(1, after.StartSecond);
            Assert.Equal(5, after.Total(4));
            Assert.Equal(0, after.WindowTicks(4, 2)); // the pre-reset second 1 is gone
        }

        [Fact]
        public void Snapshot_IsIndependentCopy()
        {
            TickAccumulator acc = new TickAccumulator(Tps, generation: 1);
            acc.Record(0, 100, At(0));
            acc.Record(0, 10, At(1));

            TickSnapshot first = acc.Snapshot();

            acc.Record(0, 1000, At(1, 5));
            acc.Record(0, 2000, At(2));
            acc.Record(1, 3000, At(3));
            acc.Advance(At(20));
            acc.Reset(2);

            Assert.Equal(1, first.Generation);
            Assert.Equal(110, first.Total(0));
            Assert.Equal(2, first.Calls(0));
            Assert.Equal(100, first.Max(0));
            Assert.Equal(100, first.WindowTicks(0, 2));
            Assert.Equal(0, first.Total(1));
            Assert.Equal(1, first.Second);
            Assert.Equal(0, first.StartSecond);
        }

        [Fact]
        public void Snapshot_CarriesGenerationAndRate()
        {
            TickAccumulator acc = new TickAccumulator(12345, generation: 42);
            TickSnapshot snap = acc.Snapshot();

            Assert.Equal(42, snap.Generation);
            Assert.Equal(12345, snap.TicksPerSecond);
            Assert.Equal(12345, acc.TicksPerSecond);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(999, 0)]
        [InlineData(1000, 1)]
        [InlineData(1999, 1)]
        [InlineData(-1, -1)]
        [InlineData(-999, -1)]
        [InlineData(-1000, -1)]
        [InlineData(-1001, -2)]
        [InlineData(-2000, -2)]
        public void SecondOf_FloorsIncludingNegatives(long timestamp, long expected)
        {
            Assert.Equal(expected, new TickAccumulator(Tps).SecondOf(timestamp));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-5)]
        public void NonPositiveRate_CountsAsOne(long tps)
        {
            TickAccumulator acc = new TickAccumulator(tps);
            Assert.Equal(1, acc.TicksPerSecond);
            Assert.Equal(-3, acc.SecondOf(-3));
            Assert.Equal(7, acc.SecondOf(7));
        }

        [Fact]
        public void NegativeTimestamps_RollAndWindowWork()
        {
            TickAccumulator acc = new TickAccumulator(Tps);
            Assert.True(acc.Record(0, 10, -1500)); // second -2
            Assert.True(acc.Record(0, 5, -200));   // second -1
            Assert.True(acc.Advance(0));

            TickSnapshot snap = acc.Snapshot();
            Assert.Equal(-2, snap.StartSecond);
            Assert.Equal(15, snap.WindowTicks(0, 0));
            Assert.Equal(10, snap.WindowTicks(0, -1));
            Assert.Equal(2, snap.WindowSecondsCovered(0));
        }

        [Fact]
        public void WindowSecondsCovered_NothingRecorded_IsOne()
        {
            TickSnapshot snap = new TickAccumulator(Tps).Snapshot();
            Assert.Equal(1, snap.WindowSecondsCovered(0));
            Assert.Equal(1, snap.WindowSecondsCovered(1000));
        }

        [Theory]
        [InlineData(5, 1)]   // same second as the start: clamped up
        [InlineData(2, 1)]   // before the start: clamped up
        [InlineData(6, 1)]
        [InlineData(8, 3)]
        [InlineData(15, 10)]
        [InlineData(16, 10)] // clamped down
        [InlineData(1000, 10)]
        public void WindowSecondsCovered_ClampedOneToTen(long nowSecond, int expected)
        {
            TickAccumulator acc = new TickAccumulator(Tps);
            acc.Record(0, 1, At(5));

            Assert.Equal(expected, acc.Snapshot().WindowSecondsCovered(nowSecond));
        }

        [Fact]
        public void Snapshot_OutOfRangeGroup_ReadsZero()
        {
            TickAccumulator acc = new TickAccumulator(Tps);
            acc.Record(0, 100, At(0));
            acc.Advance(At(1));
            TickSnapshot snap = acc.Snapshot();

            Assert.Equal(0, snap.Total(-1));
            Assert.Equal(0, snap.Calls(-1));
            Assert.Equal(0, snap.Max(-1));
            Assert.Equal(0, snap.WindowTicks(-1, 1));
            Assert.Equal(0, snap.Total(int.MaxValue));
            Assert.Equal(0, snap.Calls(500));
            Assert.Equal(0, snap.Max(500));
            Assert.Equal(0, snap.WindowTicks(500, 1));
        }

        [Fact]
        public void TickSnapshot_NullArrays_ReadAsEmpty()
        {
            TickSnapshot snap = new TickSnapshot(9, 0, long.MinValue, 0, null, null, null, null, null);

            Assert.Equal(9, snap.Generation);
            Assert.Equal(1, snap.TicksPerSecond);
            Assert.Equal(0, snap.GroupCount);
            Assert.Equal(0, snap.Total(0));
            Assert.Equal(0, snap.Calls(0));
            Assert.Equal(0, snap.Max(0));
            Assert.Equal(0, snap.WindowTicks(0, 5));
            Assert.Equal(1, snap.WindowSecondsCovered(5));
        }
    }
}
