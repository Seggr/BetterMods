using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace BetterMods.Compat
{
    /// <summary>
    /// Pure, game-free rate limiter behind <see cref="ModCompat.Used"/>: says whether a workaround's
    /// log messages may be written now, at most once per <see cref="Window"/> per workaround id.
    /// Ids are independent of each other. Thread-safe.
    /// <para>
    /// The clock is injectable (tests drive it); the default is a process-wide monotonic
    /// <see cref="Stopwatch"/>, so a wall-clock change never silences or floods the log. A clock that
    /// goes BACKWARDS (only possible with an injected one) re-anchors the window and allows the log.
    /// A clock that throws counts as "not now". Never throws.
    /// </para>
    /// </summary>
    internal sealed class CompatLogLimiter
    {
        /// <summary>The project rule: each workaround logs at most once per 10 minutes.</summary>
        public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(10);

        private static readonly Stopwatch Monotonic = Stopwatch.StartNew();

        private readonly Func<TimeSpan> clock;
        private readonly object gate = new object();
        private readonly Dictionary<string, TimeSpan> lastLogged = new Dictionary<string, TimeSpan>(StringComparer.Ordinal);

        /// <summary>The 10-minute production limiter on the monotonic clock.</summary>
        public CompatLogLimiter() : this(DefaultWindow, null)
        {
        }

        /// <param name="window">Minimum time between two logs of one id. Negative counts as zero (always allow).</param>
        /// <param name="clock">Elapsed time on any monotonic scale; null for the process stopwatch.</param>
        public CompatLogLimiter(TimeSpan window, Func<TimeSpan> clock)
        {
            Window = window < TimeSpan.Zero ? TimeSpan.Zero : window;
            this.clock = clock ?? (() => Monotonic.Elapsed);
        }

        /// <summary>Minimum time between two logs of the same workaround id.</summary>
        public TimeSpan Window { get; }

        /// <summary>
        /// True if <paramref name="workaroundId"/> may log now, and if so records "now" as its last
        /// log. False while it is inside its window, for a null/blank id, or when the clock throws.
        /// </summary>
        public bool TryAcquire(string workaroundId)
        {
            if (string.IsNullOrWhiteSpace(workaroundId)) return false;

            TimeSpan now;
            try
            {
                now = clock();
            }
            catch (Exception)
            {
                return false;
            }

            lock (gate)
            {
                if (lastLogged.TryGetValue(workaroundId, out TimeSpan previous)
                    && now >= previous
                    && now - previous < Window)
                {
                    return false;
                }

                lastLogged[workaroundId] = now;
                return true;
            }
        }

        /// <summary>Forgets every id's last log, so each may log again at once.</summary>
        public void Reset()
        {
            lock (gate)
            {
                lastLogged.Clear();
            }
        }
    }
}
