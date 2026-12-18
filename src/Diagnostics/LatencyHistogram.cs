using System;
using System.Numerics;

namespace BetterMods.Diagnostics
{
    /// <summary>
    /// Pure, test-linkable: a log2 latency histogram in MICROSECONDS (not Stopwatch ticks - the tick length
    /// differs per OS, microseconds do not), plus count, sum and max. Merging is exact: counts, sums and
    /// buckets add, max takes the larger.
    /// <para>
    /// Bucket <c>0</c> holds 0 us (under one microsecond); bucket <c>i &gt;= 1</c> holds
    /// <c>2^(i-1) &lt;= us &lt; 2^i</c>, i.e. <c>i = BitOperations.Log2(us) + 1</c>. The last bucket
    /// (<see cref="BucketCount"/> - 1) also takes everything larger.
    /// </para>
    /// </summary>
    public sealed class LatencyHistogram
    {
        /// <summary>Buckets 0..39: bucket 39 starts at 2^38 us (about 76 hours).</summary>
        public const int BucketCount = 40;

        public long Count;
        public long SumUs;
        public long MaxUs;
        public readonly long[] Buckets = new long[BucketCount];

        /// <summary>The bucket a duration of <paramref name="us"/> microseconds falls in.</summary>
        public static int BucketIndex(long us)
        {
            if (us <= 0) return 0;

            int index = BitOperations.Log2((ulong)us) + 1;
            return index >= BucketCount ? BucketCount - 1 : index;
        }

        /// <summary>Inclusive lower bound of bucket <paramref name="index"/>, in us.</summary>
        public static long BucketLowerUs(int index) => index <= 0 ? 0 : 1L << (index - 1);

        /// <summary>Exclusive upper bound of bucket <paramref name="index"/>, in us (<c>long.MaxValue</c> for the last).</summary>
        public static long BucketUpperUs(int index)
        {
            if (index <= 0) return 1;
            return index >= BucketCount - 1 ? long.MaxValue : 1L << index;
        }

        public void Add(long us)
        {
            if (us < 0) us = 0;

            Count++;
            SumUs += us;
            if (us > MaxUs) MaxUs = us;
            Buckets[BucketIndex(us)]++;
        }

        public void Merge(LatencyHistogram other)
        {
            if (other == null) return;

            Count += other.Count;
            SumUs += other.SumUs;
            if (other.MaxUs > MaxUs) MaxUs = other.MaxUs;
            for (int i = 0; i < BucketCount; i++) Buckets[i] += other.Buckets[i];
        }

        /// <summary>Adds a serialized row (as read back from a file). Extra buckets fold into the last one.</summary>
        public void MergeRaw(long count, long sumUs, long maxUs, long[] buckets)
        {
            Count += Math.Max(0, count);
            SumUs += Math.Max(0, sumUs);
            if (maxUs > MaxUs) MaxUs = maxUs;
            if (buckets == null) return;

            for (int i = 0; i < buckets.Length; i++)
            {
                Buckets[i < BucketCount ? i : BucketCount - 1] += Math.Max(0, buckets[i]);
            }
        }

        /// <summary>The buckets up to and including the last non-zero one (empty when there are none).</summary>
        public long[] Trimmed()
        {
            int last = BucketCount - 1;
            while (last >= 0 && Buckets[last] == 0) last--;

            long[] result = new long[last + 1];
            Array.Copy(Buckets, result, last + 1);
            return result;
        }

        /// <summary>
        /// An upper-bound estimate of quantile <paramref name="q"/> (0..1): the exclusive upper bound of the
        /// bucket the q-th call falls in, capped at <see cref="MaxUs"/>. 0 when empty.
        /// </summary>
        public long QuantileUpperUs(double q)
        {
            if (Count <= 0) return 0;
            if (q < 0) q = 0;
            if (q > 1) q = 1;

            long rank = (long)Math.Ceiling(q * Count);
            if (rank < 1) rank = 1;

            long seen = 0;
            for (int i = 0; i < BucketCount; i++)
            {
                seen += Buckets[i];
                if (seen >= rank) return Math.Min(BucketUpperUs(i), MaxUs);
            }

            return MaxUs;
        }
    }
}
