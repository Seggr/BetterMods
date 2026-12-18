using System;
using System.Collections.Generic;

namespace BetterMods.Diagnostics
{
    /// <summary>What <see cref="GroupRateLimiter.Hit"/> decided.</summary>
    public enum RateOutcome
    {
        /// <summary>Write a record now; <see cref="RateDecision.Count"/> calls are folded into it.</summary>
        Emit,

        /// <summary>Counted; it will be folded into the group's next record.</summary>
        Suppressed,

        /// <summary>A new group past the group limit: only counted in <see cref="GroupRateLimiter.Overflowed"/>.</summary>
        Overflow
    }

    /// <summary>The answer to one hit.</summary>
    public struct RateDecision
    {
        public RateOutcome Outcome;

        /// <summary>The group's first hit this session.</summary>
        public bool First;

        /// <summary>For <see cref="RateOutcome.Emit"/>: calls the record stands for (this one plus those suppressed since the last record).</summary>
        public long Count;

        /// <summary>For <see cref="RateOutcome.Emit"/>: the largest value among those calls.</summary>
        public double Max;
    }

    /// <summary>A group with suppressed hits whose window has passed (or all, at the end).</summary>
    public sealed class RatePending
    {
        public string Key;
        public object Tag;
        public long Count;
        public double Max;
    }

    /// <summary>
    /// Pure, test-linkable, THREAD-SAFE (one lock): at most one record per group per window.
    /// <para>
    /// A group's first hit is always emitted. After that a hit is emitted when at least
    /// <c>windowMs</c> has passed since the group's last record, carrying the hits suppressed meanwhile
    /// (count and max). Suppressed hits nobody follows up are collected by <see cref="TakePending"/>,
    /// which the writer thread calls once a minute and at the end. Time is a caller-supplied ms clock.
    /// </para>
    /// </summary>
    public sealed class GroupRateLimiter
    {
        private sealed class Group
        {
            public long LastEmitMs;
            public long PendingCount;
            public double PendingMax;
            public object Tag;
        }

        private readonly object sync = new object();
        private readonly Dictionary<string, Group> groups = new Dictionary<string, Group>(StringComparer.Ordinal);
        private readonly long windowMs;
        private readonly int maxGroups;
        private long overflowed;

        public GroupRateLimiter(long windowMs, int maxGroups)
        {
            this.windowMs = windowMs < 0 ? 0 : windowMs;
            this.maxGroups = maxGroups < 1 ? 1 : maxGroups;
        }

        /// <summary>Hits dropped because the group limit was reached.</summary>
        public long Overflowed
        {
            get { lock (sync) return overflowed; }
        }

        public int GroupCount
        {
            get { lock (sync) return groups.Count; }
        }

        /// <summary>
        /// One occurrence of <paramref name="key"/> at <paramref name="nowMs"/> with <paramref name="value"/>
        /// (for example a duration). <paramref name="tag"/> replaces the group's stored tag (the latest
        /// details, handed back by <see cref="TakePending"/>).
        /// </summary>
        public RateDecision Hit(string key, long nowMs, double value, object tag)
        {
            key = key ?? "";

            lock (sync)
            {
                if (!groups.TryGetValue(key, out Group group))
                {
                    if (groups.Count >= maxGroups)
                    {
                        overflowed++;
                        return new RateDecision { Outcome = RateOutcome.Overflow };
                    }

                    groups[key] = new Group { LastEmitMs = nowMs, Tag = tag };
                    return new RateDecision { Outcome = RateOutcome.Emit, First = true, Count = 1, Max = value };
                }

                group.Tag = tag;

                if (nowMs - group.LastEmitMs >= windowMs)
                {
                    RateDecision decision = new RateDecision
                    {
                        Outcome = RateOutcome.Emit,
                        Count = group.PendingCount + 1,
                        Max = group.PendingCount > 0 ? Math.Max(group.PendingMax, value) : value
                    };

                    group.LastEmitMs = nowMs;
                    group.PendingCount = 0;
                    group.PendingMax = 0;
                    return decision;
                }

                group.PendingMax = group.PendingCount == 0 ? value : Math.Max(group.PendingMax, value);
                group.PendingCount++;
                return new RateDecision { Outcome = RateOutcome.Suppressed };
            }
        }

        /// <summary>
        /// Groups with suppressed hits whose window has passed at <paramref name="nowMs"/> (every group with
        /// any when <paramref name="all"/>); each is reset as if it had just been recorded.
        /// </summary>
        public List<RatePending> TakePending(long nowMs, bool all)
        {
            List<RatePending> result = new List<RatePending>();

            lock (sync)
            {
                foreach (KeyValuePair<string, Group> entry in groups)
                {
                    Group group = entry.Value;
                    if (group.PendingCount == 0) continue;
                    if (!all && nowMs - group.LastEmitMs < windowMs) continue;

                    result.Add(new RatePending { Key = entry.Key, Tag = group.Tag, Count = group.PendingCount, Max = group.PendingMax });
                    group.PendingCount = 0;
                    group.PendingMax = 0;
                    group.LastEmitMs = nowMs;
                }
            }

            return result;
        }
    }

    /// <summary>
    /// Pure, test-linkable, THREAD-SAFE: at most <c>capacity</c> takes per fixed window (aligned to
    /// multiples of the window length on the caller's ms clock); the rest are counted.
    /// </summary>
    public sealed class WindowCap
    {
        private readonly object sync = new object();
        private readonly long windowMs;
        private readonly int capacity;
        private long windowStart = long.MinValue;
        private int taken;
        private long dropped;

        public WindowCap(long windowMs, int capacity)
        {
            this.windowMs = windowMs < 1 ? 1 : windowMs;
            this.capacity = capacity < 0 ? 0 : capacity;
        }

        public bool TryTake(long nowMs)
        {
            lock (sync)
            {
                long start = TickMinuteAggregator.FloorTo(nowMs, windowMs);
                if (start != windowStart)
                {
                    windowStart = start;
                    taken = 0;
                }

                if (taken < capacity)
                {
                    taken++;
                    return true;
                }

                dropped++;
                return false;
            }
        }

        /// <summary>The count of refused takes since the last call, then zero.</summary>
        public long TakeDropped()
        {
            lock (sync)
            {
                long value = dropped;
                dropped = 0;
                return value;
            }
        }
    }
}
