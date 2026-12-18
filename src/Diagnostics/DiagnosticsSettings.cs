namespace BetterMods.Diagnostics
{
    /// <summary>
    /// Pure, test-linkable: the diagnostics recorder's settings, stored as the <c>Diagnostics</c> object of
    /// <c>ModConfig\bettermods.json</c> (<c>Profiles.BetterModsConfig.Diagnostics</c>). Public fields so
    /// Newtonsoft reads and writes them as they are; no attributes, so this file stays BCL-only.
    /// <para>
    /// Read ONCE per process, when <c>PatchBootstrap</c> installs the patches - with the startup hook that is
    /// before the singleplayer server's first <c>StartPre</c> - so a change takes effect at the next launch.
    /// Added without a schema bump (a plain key with defaults, absent in every older file = off).
    /// </para>
    /// </summary>
    public sealed class DiagnosticsSettings
    {
        public const int DefaultMaxDiskMB = 50;
        public const int MinMaxDiskMB = 5;
        public const int MaxMaxDiskMB = 10240;

        public const int DefaultSlowCallMs = 50;
        public const int MinSlowCallMs = 1;
        public const int MaxSlowCallMs = 60000;

        /// <summary>Record diagnostics to disk this launch. Default OFF.</summary>
        public bool Enabled = false;

        /// <summary>Upper bound for everything under the Diagnostics folder, in MiB; oldest files go first.</summary>
        public int MaxDiskMB = DefaultMaxDiskMB;

        /// <summary>A single tick listener / delayed callback call at or above this many milliseconds is a slow call.</summary>
        public int SlowCallMs = DefaultSlowCallMs;

        /// <summary>Record OS, CPU name, logical cores, total RAM and GPU name in the session.</summary>
        public bool RecordHardware = true;

        /// <summary>
        /// Total disk budget in bytes (after <see cref="Normalized"/>). A method, not a property: Newtonsoft
        /// would write a get-only property into <c>bettermods.json</c>.
        /// </summary>
        public long MaxDiskBytes() => (long)MaxDiskMB * 1024L * 1024L;

        /// <summary>
        /// A copy with every value in range: a non-positive size or threshold is the default, anything else
        /// is clamped to [min, max]. <paramref name="source"/> null is the defaults (off).
        /// </summary>
        public static DiagnosticsSettings Normalized(DiagnosticsSettings source)
        {
            DiagnosticsSettings result = new DiagnosticsSettings();
            if (source == null) return result;

            result.Enabled = source.Enabled;
            result.RecordHardware = source.RecordHardware;
            result.MaxDiskMB = Clamp(source.MaxDiskMB, DefaultMaxDiskMB, MinMaxDiskMB, MaxMaxDiskMB);
            result.SlowCallMs = Clamp(source.SlowCallMs, DefaultSlowCallMs, MinSlowCallMs, MaxSlowCallMs);
            return result;
        }

        private static int Clamp(int value, int fallback, int min, int max)
        {
            if (value <= 0) return fallback;
            if (value < min) return min;
            return value > max ? max : value;
        }
    }
}
