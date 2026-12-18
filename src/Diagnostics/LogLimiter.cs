using System;
using System.Collections.Generic;

namespace BetterMods.Diagnostics
{
    /// <summary>What <see cref="LogLimiter.Hit"/> decided for one log line.</summary>
    public enum LogOutcome
    {
        /// <summary>Write a <c>log</c> line now; it stands for <see cref="LogDecision.Count"/> occurrences.</summary>
        Write,

        /// <summary>A repeat: counted into the key's next line (nothing is lost).</summary>
        Folded,

        /// <summary>Over the per-minute budget of its source and level class: only counted per level.</summary>
        Dropped
    }

    /// <summary>The answer to one log line.</summary>
    public struct LogDecision
    {
        public LogOutcome Outcome;

        /// <summary>For <see cref="LogOutcome.Write"/>: occurrences the line stands for (this one plus the folded ones before it).</summary>
        public long Count;

        /// <summary>For <see cref="LogOutcome.Write"/> with <see cref="Count"/> &gt; 1: Unix ms of the first folded occurrence.</summary>
        public long FirstT;
    }

    /// <summary>A key with folded repeats nobody followed up, handed back by <see cref="LogLimiter.TakePending"/>.</summary>
    public sealed class LogPending
    {
        public bool Server;
        public int Level;
        public string Message;
        public bool Truncated;
        public long Count;
        public long FirstT;
        public long LastT;
    }

    /// <summary>
    /// Pure, test-linkable, THREAD-SAFE (one lock): the game-log capture's repeat collapsing and rate limit
    /// (<c>docs\DIAGNOSTICS-FORMAT.md</c>, "log"). Time is the caller's Unix ms clock.
    /// <list type="bullet">
    /// <item><b>Repeats collapse.</b> Key = (source, level, exact message text after truncation). The first
    /// occurrence is written at once. Further occurrences within <c>repeatWindowMs</c> of the key's last
    /// written line are FOLDED - counted, not written. The next occurrence after the window writes one line
    /// carrying the folded ones (<c>count</c>, <c>first_t</c>); folds nobody follows up come out of
    /// <see cref="TakePending"/> once the window has passed (and all of them at the end). A repeat never
    /// spends budget beyond one line per key per window, so a message spammed every frame costs about one
    /// line a minute and starves nothing.</item>
    /// <item><b>Budgets are per source and level class</b> (problems = warning / error / fatal; info =
    /// everything else recorded), per fixed minute. Only a NEW key's line (or a known key's line after its
    /// window) spends budget; past the budget a known key folds anyway and a new key is dropped and counted
    /// per level (<see cref="TakeDropped"/>). The problem budget is separate and larger, so info chatter can
    /// never crowd out a warning or an error.</item>
    /// <item>At most <c>maxKeys</c> keys are remembered; idle keys are forgotten by <see cref="TakePending"/>.
    /// A new key past the limit is written (budget permitting) without repeat tracking.</item>
    /// </list>
    /// </summary>
    public sealed class LogLimiter
    {
        /// <summary><c>EnumLogType</c> values span 0..11 (verified live 1.22.7); the per-level drop counters cover them.</summary>
        public const int LevelCount = DiagnosticsFormat.LogLevelCount;

        private sealed class Entry
        {
            public long LastWriteMs;
            public long PendingCount;
            public long PendingFirstT;
            public long PendingLastT;
            public bool Truncated;
        }

        private sealed class Budget
        {
            public long WindowStart = long.MinValue;
            public int Used;
        }

        private readonly object sync = new object();
        private readonly Dictionary<(bool Server, int Level, string Message), Entry> entries =
            new Dictionary<(bool, int, string), Entry>();

        /// <summary>[server ? 1 : 0, problem ? 1 : 0].</summary>
        private readonly Budget[] budgets = { new Budget(), new Budget(), new Budget(), new Budget() };

        private readonly long repeatWindowMs;
        private readonly int infoPerMinute;
        private readonly int problemPerMinute;
        private readonly int maxKeys;

        private readonly long[] dropped = new long[LevelCount + 1];
        private long folded;

        public LogLimiter(long repeatWindowMs, int infoPerMinute, int problemPerMinute, int maxKeys)
        {
            this.repeatWindowMs = Math.Max(0, repeatWindowMs);
            this.infoPerMinute = Math.Max(0, infoPerMinute);
            this.problemPerMinute = Math.Max(0, problemPerMinute);
            this.maxKeys = Math.Max(0, maxKeys);
        }

        /// <summary>Warning (7), Error (8) and Fatal (9): the levels with their own, larger budget.</summary>
        public static bool IsProblem(int level) => level == 7 || level == 8 || level == 9;

        /// <summary>Keys remembered right now (tests, diagnostics).</summary>
        public int KeyCount
        {
            get
            {
                lock (sync) return entries.Count;
            }
        }

        /// <summary>One log line of <paramref name="level"/> from the client (<paramref name="server"/> false) or the server.</summary>
        public LogDecision Hit(bool server, int level, string message, bool truncated, long nowMs)
        {
            (bool, int, string) key = (server, level, message ?? "");

            lock (sync)
            {
                if (entries.TryGetValue(key, out Entry entry))
                {
                    if (nowMs - entry.LastWriteMs < repeatWindowMs || !TrySpend(server, level, nowMs))
                    {
                        Fold(entry, nowMs);
                        return new LogDecision { Outcome = LogOutcome.Folded };
                    }

                    LogDecision decision = new LogDecision
                    {
                        Outcome = LogOutcome.Write,
                        Count = entry.PendingCount + 1,
                        FirstT = entry.PendingCount > 0 ? entry.PendingFirstT : nowMs
                    };

                    entry.LastWriteMs = nowMs;
                    entry.PendingCount = 0;
                    return decision;
                }

                if (!TrySpend(server, level, nowMs))
                {
                    dropped[LevelIndex(level)]++;
                    return new LogDecision { Outcome = LogOutcome.Dropped };
                }

                if (entries.Count < maxKeys)
                {
                    entries[key] = new Entry { LastWriteMs = nowMs, Truncated = truncated };
                }

                return new LogDecision { Outcome = LogOutcome.Write, Count = 1, FirstT = nowMs };
            }
        }

        /// <summary>
        /// Keys with folded repeats whose window has passed at <paramref name="nowMs"/> (every key with any when
        /// <paramref name="all"/>); each is reset as if it had just been written. Also forgets keys with nothing
        /// folded whose window has passed. Spends no budget: at most one line per key per window.
        /// </summary>
        public List<LogPending> TakePending(long nowMs, bool all)
        {
            List<LogPending> result = new List<LogPending>();

            lock (sync)
            {
                List<(bool, int, string)> idle = null;

                foreach (KeyValuePair<(bool Server, int Level, string Message), Entry> pair in entries)
                {
                    Entry entry = pair.Value;
                    bool windowPassed = nowMs - entry.LastWriteMs >= repeatWindowMs;

                    if (entry.PendingCount == 0)
                    {
                        if (windowPassed) (idle ??= new List<(bool, int, string)>()).Add(pair.Key);
                        continue;
                    }

                    if (!all && !windowPassed) continue;

                    result.Add(new LogPending
                    {
                        Server = pair.Key.Server,
                        Level = pair.Key.Level,
                        Message = pair.Key.Message,
                        Truncated = entry.Truncated,
                        Count = entry.PendingCount,
                        FirstT = entry.PendingFirstT,
                        LastT = entry.PendingLastT
                    });

                    entry.PendingCount = 0;
                    entry.LastWriteMs = nowMs;
                }

                if (idle != null)
                {
                    foreach ((bool, int, string) key in idle) entries.Remove(key);
                }
            }

            result.Sort((a, b) => a.LastT.CompareTo(b.LastT));
            return result;
        }

        /// <summary>
        /// Lines dropped over the budget since the last call, per <c>EnumLogType</c> value (index 0..11; index 12
        /// holds anything outside that range), then zeroed. Null when none were dropped.
        /// </summary>
        public long[] TakeDropped()
        {
            lock (sync)
            {
                long total = 0;
                foreach (long value in dropped) total += value;
                if (total == 0) return null;

                long[] copy = (long[])dropped.Clone();
                Array.Clear(dropped, 0, dropped.Length);
                return copy;
            }
        }

        /// <summary>Occurrences folded into a later line's <c>count</c> since the last call (not lost), then zero.</summary>
        public long TakeFolded()
        {
            lock (sync)
            {
                long value = folded;
                folded = 0;
                return value;
            }
        }

        private void Fold(Entry entry, long nowMs)
        {
            if (entry.PendingCount == 0) entry.PendingFirstT = nowMs;
            entry.PendingLastT = nowMs;
            entry.PendingCount++;
            folded++;
        }

        private bool TrySpend(bool server, int level, long nowMs)
        {
            bool problem = IsProblem(level);
            Budget budget = budgets[(server ? 2 : 0) + (problem ? 1 : 0)];

            long start = TickMinuteAggregator.FloorTo(nowMs, DiagnosticsFormat.MinuteMs);
            if (start != budget.WindowStart)
            {
                budget.WindowStart = start;
                budget.Used = 0;
            }

            if (budget.Used >= (problem ? problemPerMinute : infoPerMinute)) return false;

            budget.Used++;
            return true;
        }

        private static int LevelIndex(int level) => level >= 0 && level < LevelCount ? level : LevelCount;
    }
}
