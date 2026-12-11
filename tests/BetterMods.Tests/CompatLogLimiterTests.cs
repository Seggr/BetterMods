using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterMods.Compat;
using Xunit;

namespace BetterMods.Tests
{
    public class CompatLogLimiterTests
    {
        private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

        /// <summary>A limiter on a clock the test drives.</summary>
        private static CompatLogLimiter Limiter(TimeSpan window, Func<TimeSpan> clock) => new CompatLogLimiter(window, clock);

        [Fact]
        public void DefaultWindow_IsTenMinutes()
        {
            Assert.Equal(TimeSpan.FromMinutes(10), CompatLogLimiter.DefaultWindow);
            Assert.Equal(CompatLogLimiter.DefaultWindow, new CompatLogLimiter().Window);
        }

        [Fact]
        public void DefaultLimiter_FirstAllowed_ImmediateRepeatBlocked()
        {
            CompatLogLimiter limiter = new CompatLogLimiter();

            Assert.True(limiter.TryAcquire("komet-stale-texture"));
            Assert.False(limiter.TryAcquire("komet-stale-texture"));
        }

        [Fact]
        public void FirstTryAcquire_IsTrue()
        {
            TimeSpan now = TimeSpan.FromSeconds(5);
            Assert.True(Limiter(Window, () => now).TryAcquire("a"));
        }

        [Fact]
        public void RepeatInsideWindow_IsFalse()
        {
            TimeSpan now = TimeSpan.Zero;
            CompatLogLimiter limiter = Limiter(Window, () => now);

            Assert.True(limiter.TryAcquire("a"));
            Assert.False(limiter.TryAcquire("a"));

            now = TimeSpan.FromMinutes(5);
            Assert.False(limiter.TryAcquire("a"));

            now = Window - TimeSpan.FromTicks(1);
            Assert.False(limiter.TryAcquire("a"));
        }

        [Fact]
        public void ExactlyAtWindow_IsTrue_AndStartsANewWindow()
        {
            TimeSpan now = TimeSpan.FromSeconds(1);
            CompatLogLimiter limiter = Limiter(Window, () => now);

            Assert.True(limiter.TryAcquire("a"));

            now = TimeSpan.FromSeconds(1) + Window;
            Assert.True(limiter.TryAcquire("a"));

            now += TimeSpan.FromMinutes(9);
            Assert.False(limiter.TryAcquire("a"));
        }

        [Fact]
        public void Ids_AreIndependent()
        {
            TimeSpan now = TimeSpan.Zero;
            CompatLogLimiter limiter = Limiter(Window, () => now);

            Assert.True(limiter.TryAcquire("a"));
            Assert.True(limiter.TryAcquire("b"));
            Assert.False(limiter.TryAcquire("a"));
            Assert.False(limiter.TryAcquire("b"));

            // ordinal: a differently cased id is a different id
            Assert.True(limiter.TryAcquire("A"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("\t\n")]
        public void NullOrBlankId_IsFalse(string id)
        {
            CompatLogLimiter limiter = Limiter(Window, () => TimeSpan.Zero);

            Assert.False(limiter.TryAcquire(id));
            Assert.False(limiter.TryAcquire(id));
        }

        [Fact]
        public void ThrowingClock_IsFalse_AndDoesNotThrow()
        {
            CompatLogLimiter limiter = Limiter(Window, () => throw new InvalidOperationException("clock broke"));

            Assert.False(limiter.TryAcquire("a"));
            Assert.False(limiter.TryAcquire("a"));
        }

        [Fact]
        public void ThrowingClock_DoesNotRecordAnything()
        {
            bool broken = true;
            CompatLogLimiter limiter = Limiter(Window, () => broken ? throw new InvalidOperationException() : TimeSpan.FromMinutes(1));

            Assert.False(limiter.TryAcquire("a"));

            broken = false;
            Assert.True(limiter.TryAcquire("a"));
        }

        [Fact]
        public void BackwardsClock_IsTrue_AndReAnchors()
        {
            TimeSpan now = TimeSpan.FromMinutes(100);
            CompatLogLimiter limiter = Limiter(Window, () => now);

            Assert.True(limiter.TryAcquire("a"));

            now = TimeSpan.FromMinutes(50);
            Assert.True(limiter.TryAcquire("a"));

            // the window now runs from 50 min, not 100 min
            now = TimeSpan.FromMinutes(55);
            Assert.False(limiter.TryAcquire("a"));

            now = TimeSpan.FromMinutes(60);
            Assert.True(limiter.TryAcquire("a"));
        }

        [Fact]
        public void ZeroWindow_AlwaysAllows()
        {
            CompatLogLimiter limiter = Limiter(TimeSpan.Zero, () => TimeSpan.FromSeconds(3));

            Assert.Equal(TimeSpan.Zero, limiter.Window);
            for (int i = 0; i < 5; i++) Assert.True(limiter.TryAcquire("a"));
        }

        [Fact]
        public void NegativeWindow_CountsAsZero_AlwaysAllows()
        {
            CompatLogLimiter limiter = Limiter(TimeSpan.FromMinutes(-5), () => TimeSpan.FromSeconds(3));

            Assert.Equal(TimeSpan.Zero, limiter.Window);
            for (int i = 0; i < 5; i++) Assert.True(limiter.TryAcquire("a"));
        }

        [Fact]
        public void Reset_ReopensEveryId()
        {
            TimeSpan now = TimeSpan.Zero;
            CompatLogLimiter limiter = Limiter(Window, () => now);

            Assert.True(limiter.TryAcquire("a"));
            Assert.True(limiter.TryAcquire("b"));
            Assert.False(limiter.TryAcquire("a"));

            limiter.Reset();

            Assert.True(limiter.TryAcquire("a"));
            Assert.True(limiter.TryAcquire("b"));
            Assert.False(limiter.TryAcquire("a"));
        }

        [Fact]
        public void ConcurrentTryAcquire_OnOneId_ExactlyOneWins()
        {
            const int threads = 16;

            for (int round = 0; round < 50; round++)
            {
                CompatLogLimiter limiter = Limiter(Window, () => TimeSpan.FromMinutes(1));
                using Barrier start = new Barrier(threads);
                int wins = 0;

                Task[] tasks = Enumerable.Range(0, threads).Select(_ => Task.Factory.StartNew(() =>
                {
                    start.SignalAndWait();
                    if (limiter.TryAcquire("shared")) Interlocked.Increment(ref wins);
                }, TaskCreationOptions.LongRunning)).ToArray();

                Task.WaitAll(tasks);
                Assert.Equal(1, wins);
            }
        }
    }
}
