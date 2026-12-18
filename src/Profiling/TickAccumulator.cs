using System;

namespace BetterMods.Profiling
{
    /// <summary>
    /// Pure, test-linkable: one thread's tick timings, per group, as raw <c>Stopwatch</c> ticks.
    /// <para>
    /// SINGLE-THREADED by contract: only the thread that owns it calls <see cref="Record"/> and
    /// <see cref="Reset"/>. Other threads never touch it - they read the immutable
    /// <see cref="TickSnapshot"/> it hands out once per second (<see cref="Record"/> returns true when
    /// a second has just completed, and the owner then publishes <see cref="Snapshot"/>). That keeps
    /// the per-call path free of locks, interlocked operations and allocations: an array index and
    /// three adds. Arrays only grow when a group id is seen for the first time.
    /// </para>
    /// <para>
    /// Time is a caller-supplied timestamp in the same units as the elapsed values, with
    /// <c>ticksPerSecond</c> of them to a second (<c>Stopwatch.Frequency</c> in the game), so tests can
    /// drive it with any clock. The rolling window keeps the last <see cref="WindowSeconds"/>
    /// COMPLETED seconds, each as one row of per-group totals stamped with its second number.
    /// </para>
    /// </summary>
    public sealed class TickAccumulator
    {
        /// <summary>Length of the rolling window, in whole seconds.</summary>
        public const int WindowSeconds = 10;

        private readonly long ticksPerSecond;

        private long[] total = new long[0];
        private long[] calls = new long[0];
        private long[] max = new long[0];

        /// <summary>The second in progress.</summary>
        private long[] current = new long[0];

        /// <summary>Completed seconds, a ring indexed by second number modulo the window.</summary>
        private readonly long[][] rows = new long[WindowSeconds][];
        private readonly long[] rowSeconds = new long[WindowSeconds];

        private long currentSecond;
        private long startSecond;
        private bool started;

        public TickAccumulator(long ticksPerSecond, long generation = 0)
        {
            this.ticksPerSecond = ticksPerSecond > 0 ? ticksPerSecond : 1;
            Generation = generation;
            ClearRows();
        }

        /// <summary>Caller's tag for the data held now (the game edge's profiling-session number). Copied into every snapshot.</summary>
        public long Generation { get; private set; }

        public long TicksPerSecond => ticksPerSecond;

        /// <summary>Drops everything and tags what follows with <paramref name="generation"/>.</summary>
        public void Reset(long generation)
        {
            Generation = generation;
            total = new long[0];
            calls = new long[0];
            max = new long[0];
            current = new long[0];
            started = false;
            currentSecond = 0;
            startSecond = 0;
            ClearRows();
        }

        /// <summary>
        /// Adds one timed call of <paramref name="elapsed"/> ticks to <paramref name="group"/>, ending at
        /// <paramref name="now"/>. A negative group or elapsed value is ignored (false). True when this
        /// call is the first in a new second, i.e. at least one second has just completed and a fresh
        /// <see cref="Snapshot"/> would show it. The very first call of a session also returns true.
        /// </summary>
        public bool Record(int group, long elapsed, long now)
        {
            if (group < 0 || elapsed < 0) return false;

            bool rolled = Advance(now);

            if (group >= total.Length) Grow(group + 1);

            total[group] += elapsed;
            calls[group]++;
            if (elapsed > max[group]) max[group] = elapsed;
            current[group] += elapsed;

            return rolled;
        }

        /// <summary>
        /// Moves the clock to <paramref name="now"/> without recording anything: completes the second in
        /// progress (and any empty ones after it) when <paramref name="now"/> is in a later second. True
        /// when a second completed (or on the first call of a session).
        /// </summary>
        public bool Advance(long now)
        {
            long second = SecondOf(now);

            if (!started)
            {
                started = true;
                currentSecond = second;
                startSecond = second;
                return true;
            }

            if (second <= currentSecond) return false;

            // Close the second in progress, then mark the empty ones in between - at most a window's
            // worth: anything older drops out of the window anyway.
            Store(currentSecond, current);
            current = new long[current.Length];

            long firstEmpty = Math.Max(currentSecond + 1, second - WindowSeconds);
            for (long s = firstEmpty; s < second; s++) Store(s, new long[0]);

            currentSecond = second;
            return true;
        }

        /// <summary>An immutable copy for other threads: totals, calls, max and the completed seconds.</summary>
        public TickSnapshot Snapshot()
        {
            long[][] rowCopy = new long[WindowSeconds][];
            long[] secondCopy = new long[WindowSeconds];
            for (int i = 0; i < WindowSeconds; i++)
            {
                rowCopy[i] = rows[i] == null ? new long[0] : (long[])rows[i].Clone();
                secondCopy[i] = rowSeconds[i];
            }

            return new TickSnapshot(Generation, ticksPerSecond, started ? startSecond : long.MinValue, currentSecond,
                (long[])total.Clone(), (long[])calls.Clone(), (long[])max.Clone(), rowCopy, secondCopy);
        }

        /// <summary>The whole second <paramref name="timestamp"/> falls in; floors for negative values too.</summary>
        public long SecondOf(long timestamp)
        {
            long q = timestamp / ticksPerSecond;
            if (timestamp < 0 && q * ticksPerSecond != timestamp) q--;

            return q;
        }

        private void Store(long second, long[] row)
        {
            int slot = (int)(((second % WindowSeconds) + WindowSeconds) % WindowSeconds);
            rows[slot] = row;
            rowSeconds[slot] = second;
        }

        private void ClearRows()
        {
            for (int i = 0; i < WindowSeconds; i++)
            {
                rows[i] = null;
                rowSeconds[i] = long.MinValue;
            }
        }

        private void Grow(int length)
        {
            int size = Math.Max(length, Math.Max(8, total.Length * 2));
            Array.Resize(ref total, size);
            Array.Resize(ref calls, size);
            Array.Resize(ref max, size);
            Array.Resize(ref current, size);
        }
    }

    /// <summary>
    /// Pure, immutable: what a <see cref="TickAccumulator"/> held when its owner published it. Safe to
    /// read from any thread. Group indexes beyond an array's length read as zero.
    /// </summary>
    public sealed class TickSnapshot
    {
        private readonly long[] total;
        private readonly long[] calls;
        private readonly long[] max;
        private readonly long[][] rows;
        private readonly long[] rowSeconds;

        public TickSnapshot(long generation, long ticksPerSecond, long startSecond, long second,
            long[] total, long[] calls, long[] max, long[][] rows, long[] rowSeconds)
        {
            Generation = generation;
            TicksPerSecond = ticksPerSecond > 0 ? ticksPerSecond : 1;
            StartSecond = startSecond;
            Second = second;
            this.total = total ?? new long[0];
            this.calls = calls ?? new long[0];
            this.max = max ?? new long[0];
            this.rows = rows ?? new long[0][];
            this.rowSeconds = rowSeconds ?? new long[0];
        }

        public long Generation { get; }

        public long TicksPerSecond { get; }

        /// <summary>The second of the session's first recorded call, or <c>long.MinValue</c> when nothing was recorded.</summary>
        public long StartSecond { get; }

        /// <summary>The second that was in progress when this was taken (not part of the window yet).</summary>
        public long Second { get; }

        /// <summary>How many group slots this snapshot has room for.</summary>
        public int GroupCount => total.Length;

        public long Total(int group) => At(total, group);

        public long Calls(int group) => At(calls, group);

        public long Max(int group) => At(max, group);

        /// <summary>
        /// Ticks spent in <paramref name="group"/> during the <see cref="TickAccumulator.WindowSeconds"/>
        /// whole seconds before <paramref name="nowSecond"/>, i.e. seconds [now - window, now - 1].
        /// Seconds the owner thread never completed count as zero.
        /// </summary>
        public long WindowTicks(int group, long nowSecond)
        {
            long sum = 0;
            for (int i = 0; i < rows.Length && i < rowSeconds.Length; i++)
            {
                long s = rowSeconds[i];
                if (s >= nowSecond - TickAccumulator.WindowSeconds && s <= nowSecond - 1) sum += At(rows[i], group);
            }

            return sum;
        }

        /// <summary>
        /// How many whole seconds the window covers at <paramref name="nowSecond"/>: the full window,
        /// or fewer while the session is younger than that (never less than 1, so it is safe to divide by).
        /// </summary>
        public int WindowSecondsCovered(long nowSecond)
        {
            if (StartSecond == long.MinValue) return 1;

            long covered = nowSecond - StartSecond;
            if (covered < 1) return 1;

            return covered > TickAccumulator.WindowSeconds ? TickAccumulator.WindowSeconds : (int)covered;
        }

        private static long At(long[] values, int index)
        {
            return values != null && index >= 0 && index < values.Length ? values[index] : 0;
        }
    }
}
