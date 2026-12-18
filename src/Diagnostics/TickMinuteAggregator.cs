using System;
using System.Collections.Generic;

namespace BetterMods.Diagnostics
{
    /// <summary>
    /// Pure, test-linkable: one thread's tick timings for the current wall-clock minute, per
    /// (group, kind), as <see cref="LatencyHistogram"/> data in flat arrays.
    /// <para>
    /// One OWNER thread records (<see cref="RecordCall"/>); any other thread may close a window the owner
    /// left open (<see cref="CloseIfExpired"/> - the recorder's writer thread, when the owner stopped
    /// ticking: a paused singleplayer game suspends both the client's and the server's tick listeners, an
    /// idle thread, a thread that ended). Every member takes one private lock, uncontended in practice: the
    /// per-call path is a lock, an index, three adds and one bucket increment, allocation-free once the
    /// group has been seen. The owner's call rolls the window itself when it is over: the closed minute's
    /// rows come back from <see cref="RecordCall"/> and the next window begins.
    /// </para>
    /// <para>
    /// Minutes are aligned to UTC wall-clock minutes: a window begins with "now" both as a timestamp and
    /// as Unix milliseconds and ends at the next whole minute. Rows are additive - a minute that was closed
    /// early (<see cref="Close"/> at a world leave) and continued later yields two rows for the same
    /// minute, and a reader sums them.
    /// </para>
    /// </summary>
    public sealed class TickMinuteAggregator
    {
        private const int B = LatencyHistogram.BucketCount;

        private readonly object sync = new object();
        private readonly long ticksPerSecond;
        private readonly double usPerTick;

        private long[] count = new long[0];
        private long[] sum = new long[0];
        private long[] max = new long[0];
        private long[] buckets = new long[0];

        private long windowEnd = long.MinValue;
        private long windowStartUnixMs;
        private int slotsUsed;

        public TickMinuteAggregator(long ticksPerSecond)
        {
            this.ticksPerSecond = ticksPerSecond > 0 ? ticksPerSecond : 1;
            usPerTick = 1_000_000.0 / this.ticksPerSecond;
        }

        /// <summary>
        /// Set once by whoever keeps a list of aggregators (the recorder), so each is registered only once.
        /// Not used by the aggregator itself.
        /// </summary>
        public bool Tracked { get; set; }

        /// <summary>True once a window was begun and until it is closed or <see cref="Reset"/>.</summary>
        public bool Started
        {
            get
            {
                lock (sync) return windowEnd != long.MinValue;
            }
        }

        /// <summary>Start of the current window, Unix ms (a whole UTC minute).</summary>
        public long WindowStartUnixMs
        {
            get
            {
                lock (sync) return windowStartUnixMs;
            }
        }

        /// <summary>True when the current window is over at <paramref name="now"/>, or none was begun.</summary>
        public bool IsDue(long now)
        {
            lock (sync) return now >= windowEnd;
        }

        /// <summary>Starts the window holding <paramref name="nowUnixMs"/>; it ends at the next whole minute.</summary>
        public void Begin(long now, long nowUnixMs)
        {
            lock (sync) BeginLocked(now, nowUnixMs);
        }

        /// <summary>Forgets the window (not the data: <see cref="Drain"/> first). The next call is due.</summary>
        public void Reset()
        {
            lock (sync) windowEnd = long.MinValue;
        }

        /// <summary>Converts Stopwatch ticks to whole microseconds (negative = 0).</summary>
        public long ToMicroseconds(long ticks) => ticks <= 0 ? 0 : (long)(ticks * usPerTick);

        /// <summary>Adds one call to the current window. A negative group or a kind outside <see cref="TickKinds.Count"/> is ignored.</summary>
        public void Record(int group, int kind, long elapsedTicks)
        {
            lock (sync) RecordLocked(group, kind, elapsedTicks);
        }

        /// <summary>
        /// The owner thread's one call per timed handler call, at <paramref name="now"/> (its <c>Stopwatch</c>
        /// timestamp). When the window is over - or none is open - the closed window's rows are drained, the
        /// next window begins at <paramref name="unixNowMs"/>() (asked only then), and the call is recorded
        /// into it. Returns the closed window's rows, or null when nothing was closed.
        /// </summary>
        public List<TickMinuteRow> RecordCall(int group, int kind, long elapsedTicks, long now, Func<long> unixNowMs)
        {
            lock (sync)
            {
                List<TickMinuteRow> closed = null;
                if (now >= windowEnd)
                {
                    if (windowEnd != long.MinValue) closed = DrainLocked();
                    BeginLocked(now, unixNowMs != null ? unixNowMs() : 0);
                }

                RecordLocked(group, kind, elapsedTicks);
                return closed;
            }
        }

        /// <summary>
        /// Any thread: when a window is open and its minute ended at least <paramref name="graceMs"/> before
        /// <paramref name="nowUnixMs"/>, its rows are drained and the window is forgotten (the owner's next
        /// call begins a new one). Null otherwise - nothing open, or the owner still has the grace time to
        /// close it itself. An empty list is a closed window with no calls.
        /// </summary>
        public List<TickMinuteRow> CloseIfExpired(long nowUnixMs, long graceMs)
        {
            lock (sync)
            {
                if (windowEnd == long.MinValue) return null;
                if (nowUnixMs < windowStartUnixMs + DiagnosticsFormat.MinuteMs + Math.Max(0, graceMs)) return null;

                List<TickMinuteRow> rows = DrainLocked();
                windowEnd = long.MinValue;
                return rows;
            }
        }

        /// <summary>Any thread: drains the open window early (a world leave, a loader's dispose, the exit) and forgets it.</summary>
        public List<TickMinuteRow> Close()
        {
            lock (sync)
            {
                List<TickMinuteRow> rows = DrainLocked();
                windowEnd = long.MinValue;
                return rows;
            }
        }

        /// <summary>The window's non-empty rows, then everything zeroed. Rows carry <see cref="WindowStartUnixMs"/>.</summary>
        public List<TickMinuteRow> Drain()
        {
            lock (sync) return DrainLocked();
        }

        /// <summary>Floors <paramref name="value"/> to a multiple of <paramref name="step"/> (also for negatives).</summary>
        public static long FloorTo(long value, long step)
        {
            long q = value / step;
            if (value < 0 && q * step != value) q--;
            return q * step;
        }

        private void BeginLocked(long now, long nowUnixMs)
        {
            long minuteStart = FloorTo(nowUnixMs, DiagnosticsFormat.MinuteMs);
            long remainingMs = minuteStart + DiagnosticsFormat.MinuteMs - nowUnixMs;

            windowStartUnixMs = minuteStart;
            windowEnd = now + remainingMs * ticksPerSecond / 1000;
            if (windowEnd <= now) windowEnd = now + 1;
        }

        private void RecordLocked(int group, int kind, long elapsedTicks)
        {
            if (group < 0 || kind < 0 || kind >= TickKinds.Count) return;

            int slot = group * TickKinds.Count + kind;
            if (slot >= count.Length) Grow(slot + 1);
            if (slot >= slotsUsed) slotsUsed = slot + 1;

            long us = ToMicroseconds(elapsedTicks);
            count[slot]++;
            sum[slot] += us;
            if (us > max[slot]) max[slot] = us;
            buckets[slot * B + LatencyHistogram.BucketIndex(us)]++;
        }

        private List<TickMinuteRow> DrainLocked()
        {
            List<TickMinuteRow> rows = new List<TickMinuteRow>();

            for (int slot = 0; slot < slotsUsed; slot++)
            {
                if (count[slot] == 0) continue;

                LatencyHistogram histogram = new LatencyHistogram
                {
                    Count = count[slot],
                    SumUs = sum[slot],
                    MaxUs = max[slot]
                };
                Array.Copy(buckets, slot * B, histogram.Buckets, 0, B);

                rows.Add(new TickMinuteRow(slot / TickKinds.Count, slot % TickKinds.Count, windowStartUnixMs, histogram));
            }

            if (slotsUsed > 0)
            {
                Array.Clear(count, 0, slotsUsed);
                Array.Clear(sum, 0, slotsUsed);
                Array.Clear(max, 0, slotsUsed);
                Array.Clear(buckets, 0, slotsUsed * B);
            }

            slotsUsed = 0;
            return rows;
        }

        private void Grow(int length)
        {
            int size = Math.Max(length, Math.Max(24, count.Length * 2));
            Array.Resize(ref count, size);
            Array.Resize(ref sum, size);
            Array.Resize(ref max, size);
            Array.Resize(ref buckets, size * B);
        }
    }

    /// <summary>Pure, immutable: one (group, kind) row of a closed minute.</summary>
    public sealed class TickMinuteRow
    {
        public TickMinuteRow(int group, int kind, long windowStartUnixMs, LatencyHistogram histogram)
        {
            Group = group;
            Kind = kind;
            WindowStartUnixMs = windowStartUnixMs;
            Histogram = histogram;
        }

        public int Group { get; }
        public int Kind { get; }
        public long WindowStartUnixMs { get; }
        public LatencyHistogram Histogram { get; }
    }
}
