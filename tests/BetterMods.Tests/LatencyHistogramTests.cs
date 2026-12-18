using System;
using BetterMods.Diagnostics;
using Xunit;

namespace BetterMods.Tests
{
    public class LatencyHistogramTests
    {
        [Theory]
        [InlineData(-5L, 0)]
        [InlineData(0L, 0)]
        [InlineData(1L, 1)]
        [InlineData(2L, 2)]
        [InlineData(3L, 2)]
        [InlineData(4L, 3)]
        [InlineData(511L, 9)]
        [InlineData(512L, 10)]
        [InlineData(1023L, 10)]
        [InlineData(1024L, 11)]
        [InlineData(8192L, 14)]
        [InlineData(16383L, 14)]
        [InlineData(16384L, 15)]
        [InlineData(1L << 37, 38)]
        [InlineData(1L << 38, 39)]
        [InlineData(1L << 39, 39)]
        [InlineData(long.MaxValue, 39)]
        public void BucketIndex_IsFloorLog2PlusOne_CappedAtLastBucket(long us, int expected)
        {
            Assert.Equal(expected, LatencyHistogram.BucketIndex(us));
        }

        [Fact]
        public void BucketBounds_MatchSpecExamples()
        {
            Assert.Equal(0, LatencyHistogram.BucketLowerUs(0));
            Assert.Equal(1, LatencyHistogram.BucketUpperUs(0));
            Assert.Equal(1, LatencyHistogram.BucketLowerUs(1));
            Assert.Equal(2, LatencyHistogram.BucketUpperUs(1));
            Assert.Equal(512, LatencyHistogram.BucketLowerUs(10));
            Assert.Equal(1024, LatencyHistogram.BucketUpperUs(10));
            Assert.Equal(8192, LatencyHistogram.BucketLowerUs(14));
            Assert.Equal(16384, LatencyHistogram.BucketUpperUs(14));
            Assert.Equal(65536, LatencyHistogram.BucketLowerUs(17));
            Assert.Equal(524288, LatencyHistogram.BucketLowerUs(20));
            Assert.Equal(1048576, LatencyHistogram.BucketUpperUs(20));
            Assert.Equal(long.MaxValue, LatencyHistogram.BucketUpperUs(LatencyHistogram.BucketCount - 1));
        }

        [Fact]
        public void BucketBounds_AgreeWithBucketIndex_ForEveryBucket()
        {
            for (int i = 1; i < LatencyHistogram.BucketCount - 1; i++)
            {
                Assert.Equal(i, LatencyHistogram.BucketIndex(LatencyHistogram.BucketLowerUs(i)));
                Assert.Equal(i, LatencyHistogram.BucketIndex(LatencyHistogram.BucketUpperUs(i) - 1));
                Assert.Equal(i + 1, LatencyHistogram.BucketIndex(LatencyHistogram.BucketUpperUs(i)));
                Assert.Equal(LatencyHistogram.BucketUpperUs(i), LatencyHistogram.BucketLowerUs(i + 1));
            }
        }

        [Fact]
        public void Add_CountsSumsMaxAndBucket_NegativeIsZero()
        {
            LatencyHistogram h = new LatencyHistogram();
            h.Add(3);
            h.Add(100);
            h.Add(-7);

            Assert.Equal(3, h.Count);
            Assert.Equal(103, h.SumUs);
            Assert.Equal(100, h.MaxUs);
            Assert.Equal(1, h.Buckets[0]);
            Assert.Equal(1, h.Buckets[2]);
            Assert.Equal(1, h.Buckets[7]);
        }

        [Fact]
        public void Merge_IsExact_SameAsAddingEverythingToOne()
        {
            long[] a = { 0, 1, 5, 900, 70000 };
            long[] b = { 2, 3, 1_000_000, 16 };

            LatencyHistogram left = new LatencyHistogram();
            LatencyHistogram right = new LatencyHistogram();
            LatencyHistogram all = new LatencyHistogram();
            foreach (long us in a) { left.Add(us); all.Add(us); }
            foreach (long us in b) { right.Add(us); all.Add(us); }

            left.Merge(right);
            left.Merge(null);

            Assert.Equal(all.Count, left.Count);
            Assert.Equal(all.SumUs, left.SumUs);
            Assert.Equal(all.MaxUs, left.MaxUs);
            Assert.Equal(all.Buckets, left.Buckets);
        }

        [Fact]
        public void MergeRaw_AddsSerializedRow_TrimmedBucketsAndMaxLarger()
        {
            LatencyHistogram h = new LatencyHistogram();
            h.Add(52000);

            h.MergeRaw(13, 54508, 30000, new long[] { 0, 0, 1, 2, 1, 2, 1, 3, 0, 0, 1, 1, 0, 0, 0, 0, 1 });

            Assert.Equal(14, h.Count);
            Assert.Equal(52000 + 54508, h.SumUs);
            Assert.Equal(52000, h.MaxUs);
            Assert.Equal(1, h.Buckets[2]);
            Assert.Equal(3, h.Buckets[7]);
            Assert.Equal(2, h.Buckets[16]); // one from the row + 52000 us (32768..65535)
        }

        [Fact]
        public void MergeRaw_ExtraBucketsFoldIntoLast_NegativesIgnored_NullBucketsOk()
        {
            LatencyHistogram h = new LatencyHistogram();
            long[] raw = new long[LatencyHistogram.BucketCount + 3];
            raw[LatencyHistogram.BucketCount - 1] = 1;
            raw[LatencyHistogram.BucketCount] = 2;
            raw[LatencyHistogram.BucketCount + 2] = 4;
            raw[0] = -9;

            h.MergeRaw(7, 100, 5, raw);
            h.MergeRaw(-3, -50, -1, null);

            Assert.Equal(7, h.Count);
            Assert.Equal(100, h.SumUs);
            Assert.Equal(5, h.MaxUs);
            Assert.Equal(0, h.Buckets[0]);
            Assert.Equal(7, h.Buckets[LatencyHistogram.BucketCount - 1]);
        }

        [Fact]
        public void Trimmed_DropsTrailingZeros_EmptyWhenNone()
        {
            LatencyHistogram h = new LatencyHistogram();
            Assert.Empty(h.Trimmed());

            h.Add(0);
            h.Add(5);
            Assert.Equal(new long[] { 1, 0, 0, 1 }, h.Trimmed());
        }

        [Fact]
        public void Quantile_WalksToCeilRank_ReturnsBucketUpperBound_CappedAtMax()
        {
            LatencyHistogram h = new LatencyHistogram();
            h.Add(1);   // bucket 1 (upper 2)
            h.Add(3);   // bucket 2 (upper 4)
            h.Add(3);
            h.Add(100); // bucket 7 (upper 128), max 100

            Assert.Equal(2, h.QuantileUpperUs(0.25));
            Assert.Equal(4, h.QuantileUpperUs(0.5));
            Assert.Equal(4, h.QuantileUpperUs(0.75));
            Assert.Equal(100, h.QuantileUpperUs(0.99));
            Assert.Equal(100, h.QuantileUpperUs(1));
        }

        [Fact]
        public void Quantile_EmptyIsZero_QClamped()
        {
            Assert.Equal(0, new LatencyHistogram().QuantileUpperUs(0.5));

            LatencyHistogram h = new LatencyHistogram();
            h.Add(1);
            h.Add(1000);
            Assert.Equal(2, h.QuantileUpperUs(-1));
            Assert.Equal(2, h.QuantileUpperUs(0));
            Assert.Equal(1000, h.QuantileUpperUs(5));
        }

        [Fact]
        public void Quantile_ZeroDurations_AreUnderOneMicrosecond()
        {
            LatencyHistogram h = new LatencyHistogram();
            h.Add(0);
            h.Add(0);

            Assert.Equal(0, h.QuantileUpperUs(1));
        }
    }
}
