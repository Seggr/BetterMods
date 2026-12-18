using System.Collections.Generic;
using BetterMods.Diagnostics;
using Xunit;

namespace BetterMods.Tests
{
    public class TickMinuteAggregatorTests
    {
        /// <summary>1000 ticks to a second: one tick is one millisecond.</summary>
        private const long Tps = 1000;

        /// <summary>2026-12-18 14:40:00.000 UTC, a whole minute.</summary>
        private const long Minute = 1797604800000;

        [Fact]
        public void NotStarted_IsDue_AndNotStarted()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);

            Assert.False(agg.Started);
            Assert.True(agg.IsDue(long.MinValue + 1));
            Assert.True(agg.IsDue(0));
        }

        [Fact]
        public void Begin_AlignsToWholeUtcMinute_AndEndsAtTheNext()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);

            agg.Begin(5000, Minute + 53123);

            Assert.True(agg.Started);
            Assert.Equal(Minute, agg.WindowStartUnixMs);
            Assert.False(agg.IsDue(5000));
            Assert.False(agg.IsDue(5000 + 6876));
            Assert.True(agg.IsDue(5000 + 6877));
        }

        [Fact]
        public void Begin_ExactlyOnTheMinute_RunsAFullMinute()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);

            agg.Begin(0, Minute);

            Assert.Equal(Minute, agg.WindowStartUnixMs);
            Assert.False(agg.IsDue(59_999));
            Assert.True(agg.IsDue(60_000));
        }

        [Fact]
        public void Begin_ScalesRemainingTimeToStopwatchTicks()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(10_000_000);

            agg.Begin(1_000, Minute + 59_000);

            Assert.False(agg.IsDue(1_000 + 10_000_000 - 1));
            Assert.True(agg.IsDue(1_000 + 10_000_000));
        }

        [Fact]
        public void Reset_ForgetsWindow_ButKeepsData()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);
            agg.Begin(0, Minute + 10);
            agg.Record(0, TickKinds.Listener, 3);

            agg.Reset();

            Assert.False(agg.Started);
            Assert.True(agg.IsDue(1));
            List<TickMinuteRow> rows = agg.Drain();
            Assert.Single(rows);
            Assert.Equal(Minute, rows[0].WindowStartUnixMs);
        }

        [Theory]
        [InlineData(0L, 0L)]
        [InlineData(59_999L, 0L)]
        [InlineData(60_000L, 60_000L)]
        [InlineData(-1L, -60_000L)]
        [InlineData(-60_000L, -60_000L)]
        [InlineData(-60_001L, -120_000L)]
        public void FloorTo_FloorsAlsoNegatives(long value, long expected)
        {
            Assert.Equal(expected, TickMinuteAggregator.FloorTo(value, 60_000));
        }

        [Fact]
        public void ToMicroseconds_TruncatesAndClampsNegative()
        {
            Assert.Equal(1000, new TickMinuteAggregator(1000).ToMicroseconds(1));
            Assert.Equal(0, new TickMinuteAggregator(1000).ToMicroseconds(-5));
            Assert.Equal(1, new TickMinuteAggregator(10_000_000).ToMicroseconds(10));
            Assert.Equal(0, new TickMinuteAggregator(10_000_000).ToMicroseconds(9));
            Assert.Equal(1_000_000, new TickMinuteAggregator(0).ToMicroseconds(1)); // bad tps = 1
        }

        [Fact]
        public void Drain_RowsPerGroupAndKind_WithHistogram_ThenEmpty()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);
            agg.Begin(0, Minute);
            agg.Record(2, TickKinds.Delayed, 5);
            agg.Record(2, TickKinds.Delayed, 1);
            agg.Record(0, TickKinds.BlockListener, 0);

            List<TickMinuteRow> rows = agg.Drain();

            Assert.Equal(2, rows.Count);
            TickMinuteRow block = rows.Find(r => r.Group == 0);
            TickMinuteRow delayed = rows.Find(r => r.Group == 2);
            Assert.Equal(TickKinds.BlockListener, block.Kind);
            Assert.Equal(1, block.Histogram.Count);
            Assert.Equal(1, block.Histogram.Buckets[0]);

            Assert.Equal(TickKinds.Delayed, delayed.Kind);
            Assert.Equal(Minute, delayed.WindowStartUnixMs);
            Assert.Equal(2, delayed.Histogram.Count);
            Assert.Equal(6000, delayed.Histogram.SumUs);
            Assert.Equal(5000, delayed.Histogram.MaxUs);
            Assert.Equal(1, delayed.Histogram.Buckets[LatencyHistogram.BucketIndex(5000)]);
            Assert.Equal(1, delayed.Histogram.Buckets[LatencyHistogram.BucketIndex(1000)]);

            Assert.Empty(agg.Drain());
        }

        [Fact]
        public void Drain_ZeroesData_NextMinuteStartsClean()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);
            agg.Begin(0, Minute);
            agg.Record(1, TickKinds.Listener, 50);
            agg.Drain();

            agg.Begin(60_000, Minute + 60_000);
            agg.Record(1, TickKinds.Listener, 2);
            List<TickMinuteRow> rows = agg.Drain();

            Assert.Single(rows);
            Assert.Equal(Minute + 60_000, rows[0].WindowStartUnixMs);
            Assert.Equal(1, rows[0].Histogram.Count);
            Assert.Equal(2000, rows[0].Histogram.MaxUs);
        }

        [Fact]
        public void Record_InvalidGroupOrKind_Ignored()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);
            agg.Record(-1, TickKinds.Listener, 1);
            agg.Record(0, -1, 1);
            agg.Record(0, TickKinds.Count, 1);
            agg.Record(0, TickKinds.Phase, 1);

            Assert.Empty(agg.Drain());
        }

        [Fact]
        public void Record_SlotGrowth_KeepsEarlierData()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);
            agg.Record(0, TickKinds.Listener, 1);
            agg.Record(7, TickKinds.Delayed, 2);
            agg.Record(1000, TickKinds.BlockListener, 3);
            agg.Record(0, TickKinds.Listener, 4);

            List<TickMinuteRow> rows = agg.Drain();

            Assert.Equal(3, rows.Count);
            Assert.Equal(2, rows.Find(r => r.Group == 0).Histogram.Count);
            Assert.Equal(5000, rows.Find(r => r.Group == 0).Histogram.SumUs);
            Assert.Equal(TickKinds.Delayed, rows.Find(r => r.Group == 7).Kind);
            Assert.Equal(TickKinds.BlockListener, rows.Find(r => r.Group == 1000).Kind);
            Assert.Equal(3000, rows.Find(r => r.Group == 1000).Histogram.MaxUs);
        }

        [Fact]
        public void RecordCall_FirstCall_BeginsWindow_AsksClockOnce_ReturnsNull()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);
            int clockCalls = 0;

            List<TickMinuteRow> closed = agg.RecordCall(0, TickKinds.Listener, 2, 1_000, () => { clockCalls++; return Minute + 30_000; });

            Assert.Null(closed);
            Assert.Equal(1, clockCalls);
            Assert.True(agg.Started);
            Assert.Equal(Minute, agg.WindowStartUnixMs);

            // Within the window: the clock is not asked, nothing closes.
            Assert.Null(agg.RecordCall(0, TickKinds.Listener, 3, 1_000 + 29_999, () => { clockCalls++; return 0; }));
            Assert.Equal(1, clockCalls);
        }

        [Fact]
        public void RecordCall_PastWindow_RollsWindow_ReturnsClosedRows_RecordsIntoNext()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);
            agg.RecordCall(1, TickKinds.Delayed, 4, 0, () => Minute + 50_000);
            agg.RecordCall(1, TickKinds.Delayed, 6, 5_000, () => 0);

            List<TickMinuteRow> closed = agg.RecordCall(1, TickKinds.Delayed, 1, 10_000, () => Minute + 60_000);

            TickMinuteRow row = Assert.Single(closed);
            Assert.Equal(Minute, row.WindowStartUnixMs);
            Assert.Equal(2, row.Histogram.Count);
            Assert.Equal(10_000, row.Histogram.SumUs);
            Assert.Equal(Minute + 60_000, agg.WindowStartUnixMs);

            TickMinuteRow nextRow = Assert.Single(agg.Close());
            Assert.Equal(Minute + 60_000, nextRow.WindowStartUnixMs);
            Assert.Equal(1, nextRow.Histogram.Count);
            Assert.Equal(1_000, nextRow.Histogram.SumUs);
        }

        [Fact]
        public void RecordCall_NullClock_BeginsAtUnixZero()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);

            Assert.Null(agg.RecordCall(0, TickKinds.Listener, 1, 0, null));
            Assert.Equal(0, agg.WindowStartUnixMs);
            Assert.True(agg.Started);
        }

        [Fact]
        public void CloseIfExpired_NothingOpen_ReturnsNull()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);

            Assert.Null(agg.CloseIfExpired(Minute + 999_999, DiagnosticsFormat.MinuteCloseGraceMs));
        }

        [Fact]
        public void CloseIfExpired_WithinMinuteOrGrace_LeavesWindowToOwner()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);
            agg.RecordCall(0, TickKinds.Listener, 1, 0, () => Minute + 10);

            Assert.Equal(2_000, DiagnosticsFormat.MinuteCloseGraceMs);
            Assert.Null(agg.CloseIfExpired(Minute + 30_000, DiagnosticsFormat.MinuteCloseGraceMs));
            Assert.Null(agg.CloseIfExpired(Minute + 60_000, DiagnosticsFormat.MinuteCloseGraceMs));
            Assert.Null(agg.CloseIfExpired(Minute + 61_999, DiagnosticsFormat.MinuteCloseGraceMs));
            Assert.True(agg.Started);
        }

        [Fact]
        public void CloseIfExpired_AfterGrace_DrainsAndForgets_OwnersNextCallBeginsFresh()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);
            agg.RecordCall(3, TickKinds.BlockListener, 7, 0, () => Minute + 10);

            List<TickMinuteRow> rows = agg.CloseIfExpired(Minute + 62_000, DiagnosticsFormat.MinuteCloseGraceMs);

            TickMinuteRow row = Assert.Single(rows);
            Assert.Equal(3, row.Group);
            Assert.Equal(Minute, row.WindowStartUnixMs);
            Assert.Equal(7_000, row.Histogram.SumUs);
            Assert.False(agg.Started);
            Assert.Null(agg.CloseIfExpired(Minute + 999_999, DiagnosticsFormat.MinuteCloseGraceMs));

            // The owner's next call (even before the old Stopwatch end) begins a new window and closes nothing.
            Assert.Null(agg.RecordCall(3, TickKinds.BlockListener, 1, 100, () => Minute + 3 * 60_000 + 5));
            Assert.Equal(Minute + 3 * 60_000, agg.WindowStartUnixMs);
            Assert.Equal(1_000, Assert.Single(agg.Close()).Histogram.SumUs);
        }

        [Fact]
        public void CloseIfExpired_OpenWindowWithNoCalls_ReturnsEmptyList()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);
            agg.Begin(0, Minute);

            List<TickMinuteRow> rows = agg.CloseIfExpired(Minute + 62_000, 2_000);

            Assert.NotNull(rows);
            Assert.Empty(rows);
            Assert.False(agg.Started);
        }

        [Fact]
        public void CloseIfExpired_NegativeGrace_TreatedAsZero()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);
            agg.Begin(0, Minute);

            Assert.Null(agg.CloseIfExpired(Minute + 59_999, -5_000));
            Assert.NotNull(agg.CloseIfExpired(Minute + 60_000, -5_000));
        }

        [Fact]
        public void Close_DrainsEarly_AndForgets_RowsAreAdditiveForTheSameMinute()
        {
            TickMinuteAggregator agg = new TickMinuteAggregator(Tps);
            agg.RecordCall(0, TickKinds.Listener, 2, 0, () => Minute + 1_000);

            List<TickMinuteRow> first = agg.Close();
            Assert.False(agg.Started);
            Assert.Empty(agg.Close());

            agg.RecordCall(0, TickKinds.Listener, 3, 20_000, () => Minute + 21_000);
            List<TickMinuteRow> second = agg.Close();

            Assert.Equal(Minute, Assert.Single(first).WindowStartUnixMs);
            Assert.Equal(Minute, Assert.Single(second).WindowStartUnixMs);
            Assert.Equal(2_000, first[0].Histogram.SumUs);
            Assert.Equal(3_000, second[0].Histogram.SumUs);
        }
    }
}
