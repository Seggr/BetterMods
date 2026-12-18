namespace BetterMods.Diagnostics
{
    /// <summary>
    /// Pure, test-linkable: the constants of the diagnostics file format (<c>docs\DIAGNOSTICS-FORMAT.md</c>
    /// is the spec; keep the two in step).
    /// </summary>
    public static class DiagnosticsFormat
    {
        /// <summary>Format version written in every header line. Bump on any incompatible change.</summary>
        public const int Version = 1;

        /// <summary>Under <c>ModConfig\BetterMods\</c> - a subfolder, so the config editor never lists it.</summary>
        public const string FolderName = "Diagnostics";

        public const string SessionsFolder = "sessions";
        public const string RollupsFolder = "rollups";

        /// <summary>The offline HTML viewer, written next to the data at every recording launch and by "Open report".</summary>
        public const string ViewerFileName = "diagnostics-viewer.html";

        /// <summary>
        /// The data bundle the viewer loads with a plain <c>&lt;script src&gt;</c> (a <c>file://</c> page cannot
        /// read its neighbours): <c>window.BETTERMODS_DIAG = {...};</c> holding the session and rollup files as
        /// base64 gzip (<c>DiagnosticsBundle</c>).
        /// </summary>
        public const string DataFileName = "diagnostics-data.js";

        /// <summary>Format number of the data bundle object (<c>BETTERMODS_DIAG.format</c>).</summary>
        public const int BundleFormat = 1;

        /// <summary>
        /// Most base64 characters the bundle carries (64 MiB, i.e. about 48 MiB of gzip). Files are taken in
        /// bundle order (rollups, then session parts, each newest first) while they fit; the rest is left out
        /// and <c>truncated</c> is set.
        /// </summary>
        public const long BundleMaxBase64Bytes = 64L * 1024 * 1024;

        /// <summary>The recorder's own memory between launches (last mod list, last profile). Not a data file.</summary>
        public const string StateFileName = "state.json";

        public const long MinuteMs = 60_000;
        public const long HourMs = 3_600_000;
        public const long DayMs = 86_400_000;

        /// <summary>Session files (1-minute rows and everything else) are kept this long, once rolled up.</summary>
        public const int SessionRetentionDays = 7;

        /// <summary>Hourly rollup files are kept this long.</summary>
        public const int RollupRetentionDays = 365;

        /// <summary>A session part is closed and gzipped once its uncompressed size would pass this.</summary>
        public const long RotateBytes = 8L * 1024 * 1024;

        /// <summary>Records waiting for the writer thread; more are dropped and counted.</summary>
        public const int QueueCapacity = 20_000;

        /// <summary>How often the writer flushes its file to the OS.</summary>
        public const int FlushIntervalMs = 5_000;

        /// <summary>Process performance sample interval (writer thread), and the client/server game samples.</summary>
        public const long PerfIntervalMs = 60_000;

        public const int MaxMessageChars = 2_000;
        public const int MaxStackChars = 8_000;

        /// <summary>
        /// Distinct info-class log lines (event, story_event, build, notification) written per source per
        /// minute; more are dropped and counted per level. Repeats do not count (<see cref="LogRepeatWindowMs"/>).
        /// </summary>
        public const int LogLinesPerMinute = 300;

        /// <summary>Distinct warning / error / fatal log lines written per source per minute: a budget of their own.</summary>
        public const int LogProblemLinesPerMinute = 1_000;

        /// <summary>
        /// Identical log lines (same source, level and text) within this long of the key's last written line are
        /// folded into its next line's <c>count</c> instead of being written.
        /// </summary>
        public const long LogRepeatWindowMs = 60_000;

        /// <summary>Distinct log messages remembered for repeat folding at once (idle ones are forgotten).</summary>
        public const int MaxLogKeys = 2_000;

        /// <summary><c>EnumLogType</c> values span 0..11 (verified live 1.22.7); per-level log counters cover them (+1 slot for anything else).</summary>
        public const int LogLevelCount = 12;

        /// <summary>
        /// How long after a minute ends the writer thread closes a tick minute its owner thread left open (the
        /// owner normally closes it on its first call after the minute, within a tick).
        /// </summary>
        public const long MinuteCloseGraceMs = 2_000;

        /// <summary>
        /// Interval of the singleplayer server's sampler listener (server time). It samples when
        /// <see cref="PerfIntervalMs"/> of WALL time have passed since its last sample.
        /// </summary>
        public const int ServerSamplerListenerMs = 5_000;

        /// <summary>At most one slow-call record per handler per this many ms; the rest are aggregated.</summary>
        public const long SlowWindowMs = 10_000;

        /// <summary>After the first, at most one failure record per group per this many ms.</summary>
        public const long FailureWindowMs = 60_000;

        /// <summary>Distinct slow-call handlers / failure groups tracked per session; more are counted only.</summary>
        public const int MaxRateGroups = 2_000;

        public const string Client = "client";
        public const string Server = "server";

        public static string SideName(bool server) => server ? Server : Client;
    }

    /// <summary>Pure: the <c>kind</c> dimension of tick metrics, slow calls and failures.</summary>
    public static class TickKinds
    {
        /// <summary><c>GameTickListener</c> (entity/system tick listeners).</summary>
        public const int Listener = 0;

        /// <summary><c>GameTickListenerBlock</c> (block entity tick listeners).</summary>
        public const int BlockListener = 1;

        /// <summary>Delayed callbacks (entity, block and single-block), wrapped at registration.</summary>
        public const int Delayed = 2;

        /// <summary>Number of kinds that carry tick timings.</summary>
        public const int Count = 3;

        /// <summary>Failures only: a mod system's loader phase (<c>ModLoader.TryRunModPhase</c>).</summary>
        public const int Phase = 3;

        public static string Name(int kind)
        {
            switch (kind)
            {
                case Listener: return "listener";
                case BlockListener: return "block_listener";
                case Delayed: return "delayed";
                case Phase: return "phase";
                default: return "unknown";
            }
        }
    }

    /// <summary>Pure: the game's <c>ModRunPhase</c> numbers (public enum, verified live 1.22.7) as trace names.</summary>
    public static class PhaseNames
    {
        public const int Pre = 0;
        public const int Start = 1;
        public const int AssetsLoaded = 2;
        public const int AssetsFinalize = 3;
        public const int Normal = 4;
        public const int Dispose = 5;

        public static string Name(int phase, bool server)
        {
            switch (phase)
            {
                case Pre: return "start_pre";
                case Start: return "start";
                case AssetsLoaded: return "assets_loaded";
                case AssetsFinalize: return "assets_finalize";
                case Normal: return server ? "start_server_side" : "start_client_side";
                case Dispose: return "dispose";
                default: return "phase_" + phase;
            }
        }

        /// <summary>The mod system method a phase calls, for failure handler names.</summary>
        public static string MethodName(int phase, bool server)
        {
            switch (phase)
            {
                case Pre: return "StartPre";
                case Start: return "Start";
                case AssetsLoaded: return "AssetsLoaded";
                case AssetsFinalize: return "AssetsFinalize";
                case Normal: return server ? "StartServerSide" : "StartClientSide";
                case Dispose: return "Dispose";
                default: return "Phase" + phase;
            }
        }
    }
}
