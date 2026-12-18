using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using BetterMods.Profiles;
using BetterMods.Profiling;
using BetterMods.Startup;
using BetterMods.Updates;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.Client;

namespace BetterMods.Diagnostics
{
    /// <summary>
    /// The game edge of the opt-in local diagnostics recorder (<c>docs\DIAGNOSTICS-FORMAT.md</c>).
    /// <para>
    /// <b>Off</b> (the default): <see cref="Start"/> reads the setting and returns. <see cref="Active"/> stays
    /// false, so every hook is a volatile-bool check - no files, no threads, no allocations; the mod DB client
    /// is built without the timing handler.
    /// </para>
    /// <para>
    /// <b>On</b>: <see cref="Start"/> runs once per process from <c>PatchBootstrap</c> - on a cold launch that
    /// is the startup hook, before the singleplayer server's first <c>StartPre</c> - and starts a
    /// <see cref="DiagnosticsWriter"/>. From then on it records, independently of the Mod Performance window
    /// (which neither starts nor resets it): per-mod tick minutes (fed by <c>ModProfiler.RecordTick</c> on
    /// the ticking thread), slow calls, failures seen by the profiler's void finalizers and the delayed
    /// wrapper (observed, never altered), world-join traces from <c>TryRunModPhase</c>, the game log
    /// (<c>ILogger.EntryAdded</c>, client and singleplayer server), BetterMods' own mod DB requests,
    /// process / frame / world-size counters, and custom events. Game API reads happen on the thread that
    /// owns them (client main thread, server thread). Everything catches; nothing here may throw into the game.
    /// </para>
    /// </summary>
    public static class DiagnosticsRecorder
    {
        private static volatile bool active;

        private static readonly object Sync = new object();
        private static bool startAttempted;
        private static bool stopped;

        private static DiagnosticsWriter writer;
        private static DiagnosticsSettings settings = new DiagnosticsSettings();
        private static string gameVersion;
        private static long slowTicks = long.MaxValue;
        private static ProcessSampler processSampler;
        private static string stopReason;

        /// <summary>Group key (mod id) to the version that registered it, from the loader calls.</summary>
        private static readonly ConcurrentDictionary<string, string> Versions = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        private static readonly GroupRateLimiter SlowLimiter = new GroupRateLimiter(DiagnosticsFormat.SlowWindowMs, DiagnosticsFormat.MaxRateGroups);
        private static readonly GroupRateLimiter FailLimiter = new GroupRateLimiter(DiagnosticsFormat.FailureWindowMs, DiagnosticsFormat.MaxRateGroups);

        /// <summary>Repeat collapsing and per-source, per-level-class budgets of the game log capture (both sources).</summary>
        private static readonly LogLimiter LogLimits = new LogLimiter(DiagnosticsFormat.LogRepeatWindowMs, DiagnosticsFormat.LogLinesPerMinute,
            DiagnosticsFormat.LogProblemLinesPerMinute, DiagnosticsFormat.MaxLogKeys);

        private static long lastRateOverflow;

        /// <summary>Every thread's tick-minute aggregator seen so far, so the writer can close minutes a quiet thread left open.</summary>
        private sealed class TrackedMinutes
        {
            public TickMinuteAggregator Minutes;
            public bool Server;
            public Thread Owner;
        }

        private static readonly List<TrackedMinutes> Tracked = new List<TrackedMinutes>();

        /// <summary>Cached delegate for <see cref="TickMinuteAggregator.RecordCall"/>: asked only when a minute rolls.</summary>
        private static readonly Func<long> UnixNowFunc = UnixNow;

        /// <summary>The current world's frame sampler (main thread), flushed at the world leave.</summary>
        private static DiagnosticsClientProbe currentProbe;

        private static readonly HashSet<string> LoggedOnce = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Set while this thread is inside the log capture or logging for the recorder: lines logged then are not captured.</summary>
        [ThreadStatic] private static bool inCapture;

        /// <summary>Loader phases since the last emitted join (both sides). Under <see cref="Sync"/>.</summary>
        private static readonly List<PhaseSample> PendingPhases = new List<PhaseSample>();
        private const int MaxPendingPhases = 20000;

        /// <summary>Server APIs already hooked (logger) / sampled; weak, so a left world is never kept alive.</summary>
        private static readonly ConditionalWeakTable<object, object> LoggedServerApis = new ConditionalWeakTable<object, object>();
        private static readonly ConditionalWeakTable<object, object> SampledServerApis = new ConditionalWeakTable<object, object>();

        /// <summary>The singleplayer server's mods of the current world, captured on its thread at its start phase.</summary>
        private static volatile List<ModEntry> serverMods;

        // Main thread only.
        private static string currentWorld;
        private static bool gpuRecorded;

        // Writer thread only.
        private static RecorderState lastState;
        private static bool stateLoaded;

        /// <summary>True while recording. Checked by every hook; false for the whole launch when the setting is off.</summary>
        public static bool Active => active;

        /// <summary>The Diagnostics folder (<c>ModConfig\BetterMods\Diagnostics</c>), or null when unknown.</summary>
        public static string RootDirectory
        {
            get
            {
                try
                {
                    return Path.Combine(StartupHookInstaller.HookDirectory, DiagnosticsFormat.FolderName);
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        // ================================================================ start / stop

        /// <summary>
        /// Reads the setting and, when it is on, starts recording. Once per process (later calls do nothing);
        /// never throws. Called by <c>PatchBootstrap</c> after the profile store is loaded and before the
        /// patches are installed.
        /// </summary>
        public static void Start()
        {
            lock (Sync)
            {
                if (startAttempted) return;
                startAttempted = true;
            }

            try
            {
                DiagnosticsSettings read = ProfileStore.DiagnosticsConfig;
                if (read == null || !read.Enabled) return;

                settings = read;
                gameVersion = ModUpdateService.GameVersionChecked;
                slowTicks = Math.Max(1, read.SlowCallMs * Stopwatch.Frequency / 1000);

                string root = RootDirectory;
                if (string.IsNullOrEmpty(root)) return;

                long now = UnixNow();
                string sessionId = DiagnosticsFileNames.NewSessionId(DateTime.UtcNow, Random.Shared.Next());

                SessionResource resource = new SessionResource
                {
                    Session = sessionId,
                    SessionStartUnixMs = now,
                    GameVersion = gameVersion,
                    BetterModsVersion = PatchBootstrap.RunningVersion(),
                    DotNetVersion = Environment.Version.ToString(),
                    SlowCallMs = read.SlowCallMs,
                    MaxDiskMB = read.MaxDiskMB,
                    RecordHardware = read.RecordHardware
                };

                ProfileRef profile = ActiveProfileRef();
                resource.ProfileId = profile?.Id;
                resource.ProfileName = profile?.Name;

                DiagnosticsWriter created = new DiagnosticsWriter(root, sessionId, resource, read.MaxDiskBytes(), WriterLog, () => active = false)
                {
                    OnMinute = OnWriterMinute,
                    OnPulse = OnWriterPulse,
                    AfterRecord = OnWriterRecord,
                    OnStarted = OnWriterStarted,
                    OnRotated = () => RequestBundle(null)
                };

                if (read.RecordHardware) created.TryEnqueue(HardwareProbe.Collect(now));
                created.TryEnqueue(new EventRecord { T = now, Name = EventRecord.SessionStart });

                processSampler = new ProcessSampler();
                writer = created;
                active = true;
                created.Start();

                AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
                AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

                SubscribeClientLogger();

                Notify("[BetterMods] Diagnostics recording is ON for this launch (session " + sessionId + "), writing to " + root +
                       ". Switch it off with Diagnostics.Enabled in ModConfig\\bettermods.json.");
            }
            catch (Exception e)
            {
                active = false;
                LogOnce("start", "[BetterMods] Diagnostics recording could not start: " + e.Message);
            }
        }

        /// <summary>Writes what is queued, a <c>session_end</c>, closes and gzips (best effort, bounded wait). Never throws.</summary>
        public static void Stop(string reason)
        {
            lock (Sync)
            {
                if (stopped || writer == null) return;
                stopped = true;
            }

            try
            {
                stopReason = reason;
                active = false;
                bool closed = writer.Stop(2000);

                // The session's last part is gzipped now: the bundle gets the whole session (bounded - the process is exiting).
                if (closed && !writer.Failed) DiagnosticsBundle.RunNow(writer.RootDirectory, WarnBundle, BundleExitDeadlineMs);
            }
            catch (Exception)
            {
                // Exiting anyway.
            }
        }

        /// <summary>Longest the exit waits for the final data bundle; past it the previous bundle stays.</summary>
        private const int BundleExitDeadlineMs = 3000;

        /// <summary>
        /// Regenerates the viewer's data bundle (<see cref="DiagnosticsBundle"/>) on a background thread, then runs
        /// <paramref name="then"/> there. While recording, the writer first writes what is queued and flushes the
        /// live part (waited for up to a second), so the bundle holds the last few seconds too. Works on the
        /// Diagnostics folder of earlier launches when not recording. Never throws.
        /// </summary>
        public static void RequestBundle(Action then)
        {
            try
            {
                string root = writer?.RootDirectory ?? RootDirectory;
                if (string.IsNullOrEmpty(root))
                {
                    then?.Invoke();
                    return;
                }

                DiagnosticsBundle.Request(root, WarnBundle, FlushWriterForBundle, then);
            }
            catch (Exception e)
            {
                LogOnce("bundle", "[BetterMods] Diagnostics could not refresh the report data: " + e.Message);
            }
        }

        /// <summary>Bundle thread: asks the writer for an immediate flush and waits up to a second for it.</summary>
        private static void FlushWriterForBundle()
        {
            DiagnosticsWriter current = writer;
            if (current == null || !active || current.Failed || DiagnosticsWriter.IsWriterThread) return;

            long before = current.FlushCount;
            current.RequestFlush();

            long deadline = Environment.TickCount64 + 1000;
            while (current.FlushCount == before && Environment.TickCount64 < deadline && active) Thread.Sleep(20);
        }

        /// <summary>Writer thread, once the first part is open: the viewer next to the data, then a fresh bundle.</summary>
        private static void OnWriterStarted()
        {
            DiagnosticsReport.EnsureViewer();
            RequestBundle(null);
        }

        private static void WarnBundle(string message) => Warn("[BetterMods] " + message);

        private static void OnProcessExit(object sender, EventArgs e) => Stop("exit");

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            try
            {
                Exception exception = e.ExceptionObject as Exception;
                Enqueue(new EventRecord
                {
                    T = UnixNow(),
                    Name = EventRecord.Crash,
                    Ex = exception?.GetType().FullName ?? e.ExceptionObject?.GetType().FullName,
                    Msg = DiagnosticsRules.Truncate(exception?.Message, DiagnosticsFormat.MaxMessageChars),
                    Stack = DiagnosticsRules.Truncate(exception?.ToString(), DiagnosticsFormat.MaxStackChars)
                });

                if (e.IsTerminating) Stop("crash");
            }
            catch (Exception)
            {
                // Best effort only.
            }
        }

        /// <summary>Queues a record for the writer (any thread). A no-op when not recording; never blocks, never throws.</summary>
        public static void Enqueue(DiagRecord record)
        {
            if (!active) return;

            try
            {
                writer?.TryEnqueue(record);
            }
            catch (Exception)
            {
                // A record lost is better than a tick broken.
            }
        }

        // ================================================================ ticks (ticking thread)

        /// <summary>One timed tick call (from <c>ModProfiler.RecordTick</c>, which catches). Owner thread of <paramref name="minutes"/> only.</summary>
        internal static void OnTick(TickMinuteAggregator minutes, bool server, int group, int kind, Delegate handler, long elapsed, long now, Exception error)
        {
            // The recorder's own server sampler is measurement, not mod work: never in tick rows (BetterMods is a
            // client-only mod, so `bettermods` never has server rows). Its exceptions are its own business too.
            if (handler?.Target is ServerSampler) return;

            if (!minutes.Tracked) Track(minutes, server);

            List<TickMinuteRow> closed = minutes.RecordCall(group, kind, elapsed, now, UnixNowFunc);
            if (closed != null) EnqueueRows(closed, server);

            if (elapsed >= slowTicks) RecordSlow(server, group, kind, handler, elapsed);

            if (error != null)
            {
                string key = ModProfiler.GroupKey(group);
                MethodInfoName(handler, out string handlerName);
                RecordFailure(server, key, VersionOf(key), kind, handlerName, error);
            }
        }

        /// <summary>Closes <paramref name="minutes"/>' current window early (its owner thread). Never throws.</summary>
        internal static void FlushMinutes(TickMinuteAggregator minutes, bool server)
        {
            try
            {
                EnqueueRows(minutes.Close(), server);
            }
            catch (Exception e)
            {
                LogOnce("minute", "[BetterMods] Diagnostics could not close a minute: " + e.Message);
            }
        }

        private static void Track(TickMinuteAggregator minutes, bool server)
        {
            lock (Tracked)
            {
                if (minutes.Tracked) return;
                minutes.Tracked = true;
                Tracked.Add(new TrackedMinutes { Minutes = minutes, Server = server, Owner = Thread.CurrentThread });
            }
        }

        private static void EnqueueRows(List<TickMinuteRow> rows, bool server)
        {
            if (rows == null) return;
            foreach (TickRecord record in TickRecordsOf(rows, server)) Enqueue(record);
        }

        private static IEnumerable<TickRecord> TickRecordsOf(List<TickMinuteRow> rows, bool server)
        {
            string side = DiagnosticsFormat.SideName(server);
            foreach (TickMinuteRow row in rows)
            {
                string key = ModProfiler.GroupKey(row.Group);
                yield return new TickRecord
                {
                    T = row.WindowStartUnixMs,
                    Mod = key,
                    Ver = VersionOf(key),
                    Side = side,
                    Kind = TickKinds.Name(row.Kind),
                    Histogram = row.Histogram
                };
            }
        }

        /// <summary>
        /// Writer thread: closes every tracked minute its owner thread left open past the grace time (all of them
        /// when <paramref name="all"/> - the exit) and forgets aggregators of threads that ended. The rows are
        /// returned for the writer to write directly.
        /// </summary>
        private static List<DiagRecord> SweepMinutes(long nowUnix, bool all)
        {
            List<DiagRecord> records = new List<DiagRecord>();

            TrackedMinutes[] snapshot;
            lock (Tracked) snapshot = Tracked.ToArray();

            foreach (TrackedMinutes tracked in snapshot)
            {
                try
                {
                    List<TickMinuteRow> rows = all
                        ? tracked.Minutes.Close()
                        : tracked.Minutes.CloseIfExpired(nowUnix, DiagnosticsFormat.MinuteCloseGraceMs);

                    if (rows != null) records.AddRange(TickRecordsOf(rows, tracked.Server));

                    if (!tracked.Owner.IsAlive && !tracked.Minutes.Started)
                    {
                        lock (Tracked) Tracked.Remove(tracked);
                    }
                }
                catch (Exception e)
                {
                    LogOnce("sweep", "[BetterMods] Diagnostics could not close a quiet thread's minute: " + e.Message);
                }
            }

            return records;
        }

        private static void RecordSlow(bool server, int group, int kind, Delegate handler, long elapsed)
        {
            long nowMs = UnixNow();
            string key = ModProfiler.GroupKey(group);
            MethodInfoName(handler, out string handlerName);
            string side = DiagnosticsFormat.SideName(server);
            string kindName = TickKinds.Name(kind);
            double ms = elapsed * 1000.0 / Stopwatch.Frequency;

            SlowRecord template = new SlowRecord { Mod = key, Ver = VersionOf(key), Side = side, Kind = kindName, Handler = handlerName };
            RateDecision decision = SlowLimiter.Hit(side + "|" + kindName + "|" + handlerName, nowMs, ms, template);
            if (decision.Outcome != RateOutcome.Emit) return;

            Enqueue(SlowFrom(template, nowMs, decision.Max, decision.Count));
        }

        private static SlowRecord SlowFrom(SlowRecord template, long t, double ms, long count)
        {
            return new SlowRecord
            {
                T = t,
                Mod = template.Mod,
                Ver = template.Ver,
                Side = template.Side,
                Kind = template.Kind,
                Handler = template.Handler,
                Ms = ms,
                Count = count
            };
        }

        private static void RecordFailure(bool server, string modKey, string version, int kind, string handlerName, Exception error)
        {
            long nowMs = UnixNow();
            string side = DiagnosticsFormat.SideName(server);
            string kindName = TickKinds.Name(kind);
            string exType = error.GetType().FullName ?? error.GetType().Name;

            FailRecord template = new FailRecord
            {
                Mod = modKey,
                Ver = version,
                Side = side,
                Kind = kindName,
                Handler = handlerName,
                Ex = exType,
                Msg = DiagnosticsRules.Truncate(SafeMessage(error), DiagnosticsFormat.MaxMessageChars)
            };

            RateDecision decision = FailLimiter.Hit(side + "|" + kindName + "|" + handlerName + "|" + exType, nowMs, 0, template);
            if (decision.Outcome != RateOutcome.Emit) return;

            FailRecord record = FailFrom(template, nowMs, decision.Count, decision.First);
            if (decision.First) record.Stack = DiagnosticsRules.Truncate(SafeToString(error), DiagnosticsFormat.MaxStackChars);
            Enqueue(record);
        }

        private static FailRecord FailFrom(FailRecord template, long t, long count, bool first)
        {
            return new FailRecord
            {
                T = t,
                Mod = template.Mod,
                Ver = template.Ver,
                Side = template.Side,
                Kind = template.Kind,
                Handler = template.Handler,
                Ex = template.Ex,
                Msg = template.Msg,
                First = first,
                Count = count
            };
        }

        // ================================================================ loader phases (client and server threads)

        /// <summary>
        /// One mod system finished one loader phase (from <c>ModProfiler.RecordStartup</c>, which catches).
        /// Collects the join trace, notes the mod's version, hooks the singleplayer server (logger, sampler,
        /// mod list) on its own thread, records a phase failure that escaped the loader.
        /// </summary>
        internal static void OnModPhase(ICoreAPI api, Mod mod, Type systemType, int phase, long start, long elapsed, bool failed, Exception error)
        {
            bool server = api != null && api.Side == EnumAppSide.Server;

            ModInfo info = mod?.Info;
            string modId = info?.ModID;
            string version = info?.Version;
            string key = ProfilerGroupRules.KeyForMod(modId, info != null && info.CoreMod);
            if (!ProfilerGroupRules.IsSpecialKey(key)) Versions[key] = version ?? "";

            if (server) HookServer(api, phase);

            if (phase == PhaseNames.Dispose)
            {
                // The loader is shutting down on this thread: its tick listeners are done.
                ModProfiler.FlushThreadDiagnostics();
            }
            else
            {
                lock (Sync)
                {
                    if (PendingPhases.Count < MaxPendingPhases)
                    {
                        PendingPhases.Add(new PhaseSample(server, modId, version, systemType?.FullName, phase, start, elapsed, failed));
                    }
                }
            }

            if (error != null)
            {
                RecordFailure(server, key, version, TickKinds.Phase,
                    DiagnosticsRules.HandlerName(systemType?.FullName, PhaseNames.MethodName(phase, server)), error);
            }
        }

        private static void HookServer(ICoreAPI api, int phase)
        {
            try
            {
                if (!LoggedServerApis.TryGetValue(api, out object _))
                {
                    LoggedServerApis.AddOrUpdate(api, null);
                    Subscribe(api.Logger, server: true);
                }

                if (phase != PhaseNames.Normal || SampledServerApis.TryGetValue(api, out object _)) return;
                SampledServerApis.AddOrUpdate(api, null);

                serverMods = ModsOf(api.ModLoader, DiagnosticsFormat.Server);

                if (api is ICoreServerAPI sapi)
                {
                    ServerSampler sampler = new ServerSampler(sapi);
                    sapi.Event.RegisterGameTickListener(sampler.OnTick, DiagnosticsFormat.ServerSamplerListenerMs);
                }
            }
            catch (Exception e)
            {
                LogOnce("server", "[BetterMods] Diagnostics could not hook the singleplayer server: " + e.Message);
            }
        }

        /// <summary>
        /// The singleplayer server's world-size sampler: a server tick listener every
        /// <see cref="DiagnosticsFormat.ServerSamplerListenerMs"/> that samples on its first call and then whenever
        /// <see cref="DiagnosticsFormat.PerfIntervalMs"/> of WALL time have passed. Server tick listeners run on
        /// <c>ServerMain.ElapsedMilliseconds</c> = <c>totalUnpausedTime</c>, which stops while the singleplayer game
        /// is paused (<c>ClientProgram</c> suspends the server whenever <c>platform.IsGamePaused</c>; verified live
        /// 1.22.7) - a 60 s listener therefore fired about once per world in a mostly paused session. While the
        /// server is suspended nothing runs on its thread (and its counts cannot change), so there are no rows then.
        /// Its own calls are kept out of the <c>tick</c> rows (<see cref="OnTick"/>).
        /// </summary>
        private sealed class ServerSampler
        {
            private readonly ICoreServerAPI sapi;
            private long last;

            public ServerSampler(ICoreServerAPI sapi)
            {
                this.sapi = sapi;
            }

            public void OnTick(float dt)
            {
                try
                {
                    long now = Stopwatch.GetTimestamp();
                    if (last != 0 && (now - last) * 1000 / Stopwatch.Frequency < DiagnosticsFormat.PerfIntervalMs) return;

                    last = now;
                    SampleServer(sapi);
                }
                catch (Exception)
                {
                    // A listener with no error handler rethrows into the server tick: nothing may escape.
                }
            }
        }

        /// <summary>Server thread, about every wall minute while the server runs: the server's loaded chunk and entity counts.</summary>
        private static void SampleServer(ICoreServerAPI sapi)
        {
            if (!active) return;

            int? chunks = null;
            int? entities = null;

            try
            {
                // A copy made under the server's read lock (WorldAPI.AllLoadedChunks, verified live 1.22.7); once a minute.
                chunks = sapi.WorldManager?.AllLoadedChunks?.Count;
            }
            catch (Exception)
            {
                // Unknown.
            }

            try
            {
                entities = sapi.World?.LoadedEntities?.Count;
            }
            catch (Exception)
            {
                // Unknown.
            }

            Enqueue(new ServerPerfRecord { T = UnixNow(), Chunks = chunks, Entities = entities });
        }

        // ================================================================ world join / leave (client main thread)

        /// <summary>
        /// The client side started (<c>BetterModsModSystem.StartClientSide</c>): log, join completion - and, at
        /// <c>LevelFinalize</c>, the frame sampler. Never throws.
        /// </summary>
        public static void OnWorldStarted(ICoreClientAPI capi)
        {
            if (!active || capi == null) return;

            try
            {
                SubscribeClientLogger();
            }
            catch (Exception e)
            {
                LogOnce("clientlog", "[BetterMods] Diagnostics could not watch the client log: " + e.Message);
            }

            try
            {
                capi.Event.LevelFinalize += () => OnLevelFinalize(capi);
            }
            catch (Exception e)
            {
                LogOnce("finalize", "[BetterMods] Diagnostics could not watch the world join: " + e.Message);
            }
        }

        private static void OnLevelFinalize(ICoreClientAPI capi)
        {
            if (!active) return;

            try
            {
                // Frames are sampled from here on: the world is playable. StartClientSide is ~10 s earlier, under
                // the loading screen (no world frames are rendered then; NOTES, "Diagnostics recorder").
                DiagnosticsClientProbe probe = new DiagnosticsClientProbe(capi);
                capi.Event.RegisterRenderer(probe, EnumRenderStage.Done, "bettermods-diagnostics");
                currentProbe = probe;
            }
            catch (Exception e)
            {
                LogOnce("renderer", "[BetterMods] Diagnostics could not sample frames: " + e.Message);
            }

            try
            {
                long now = Stopwatch.GetTimestamp();
                long nowUnix = UnixNow();

                bool sp = SafeIsSinglePlayer(capi);
                string world = null;
                try
                {
                    world = DiagnosticsRules.HashWorldId(capi.World?.SavegameIdentifier);
                }
                catch (Exception)
                {
                    // Unknown world.
                }

                currentWorld = world;
                JoinRecord join = BuildJoin(world, sp, complete: true, now, nowUnix);
                Enqueue(join);

                List<ModEntry> mods = MergeMods(ModsOf(capi.ModLoader, DiagnosticsFormat.Client), sp ? serverMods : null);
                Enqueue(new EventRecord
                {
                    T = nowUnix,
                    Name = EventRecord.WorldJoin,
                    World = world,
                    Sp = sp,
                    JoinMs = join.Ms,
                    Profile = ActiveProfileRef(),
                    Mods = mods
                });

                if (settings.RecordHardware && !gpuRecorded)
                {
                    gpuRecorded = true;
                    HardwareRecord hardware = HardwareProbe.Collect(nowUnix);
                    try
                    {
                        // GL strings: main thread only (it is, LevelFinalize runs there).
                        hardware.Gpu = DiagnosticsRules.GpuFromGraphicCardInfos(ScreenManager.Platform?.GetGraphicCardInfos());
                    }
                    catch (Exception)
                    {
                        // No GPU name.
                    }

                    Enqueue(hardware);
                }
            }
            catch (Exception e)
            {
                LogOnce("join", "[BetterMods] Diagnostics could not record the world join: " + e.Message);
            }
        }

        /// <summary>The world is being left (<c>BetterModsModSystem.Dispose</c>, client main thread). Never throws.</summary>
        public static void OnWorldLeave()
        {
            if (!active) return;

            try
            {
                // The partial frame window (up to a minute of play) before the renderers go.
                DiagnosticsClientProbe probe = currentProbe;
                currentProbe = null;
                probe?.Flush();
            }
            catch (Exception e)
            {
                LogOnce("probeleave", "[BetterMods] Diagnostics could not write the last frame window: " + e.Message);
            }

            try
            {
                long now = Stopwatch.GetTimestamp();
                long nowUnix = UnixNow();

                bool pending;
                lock (Sync) pending = PendingPhases.Count > 0;

                // A join that never reached LevelFinalize (it failed, or was abandoned): keep what it did.
                if (pending) Enqueue(BuildJoin(currentWorld, null, complete: false, null, nowUnix));

                Enqueue(new EventRecord { T = nowUnix, Name = EventRecord.WorldLeave, World = currentWorld });
                ModProfiler.FlushThreadDiagnostics();

                currentWorld = null;
                serverMods = null;
            }
            catch (Exception e)
            {
                LogOnce("leave", "[BetterMods] Diagnostics could not record the world leave: " + e.Message);
            }

            try
            {
                // ClientMain.Dispose clears the client logger's watchers AFTER the mod systems are disposed
                // (verified live 1.22.7: api.Dispose(), then Platform.Logger.ClearWatchers()), so subscribe
                // again one frame later, back in the menu.
                ScreenManager.EnqueueMainThreadTask(SubscribeClientLoggerSafe);
            }
            catch (Exception e)
            {
                LogOnce("relog", "[BetterMods] Diagnostics could not watch the client log after the world: " + e.Message);
            }
        }

        private static JoinRecord BuildJoin(string world, bool? sp, bool complete, long? endTimestamp, long nowUnix)
        {
            List<PhaseSample> samples;
            lock (Sync)
            {
                samples = new List<PhaseSample>(PendingPhases);
                PendingPhases.Clear();
            }

            JoinRecord join = new JoinRecord { World = world, Sp = sp, Complete = complete };
            long origin = JoinTraceBuilder.Build(join, samples, Stopwatch.Frequency, endTimestamp);

            long now = Stopwatch.GetTimestamp();
            join.T = origin == long.MaxValue ? nowUnix : nowUnix - (long)((now - origin) * 1000.0 / Stopwatch.Frequency);
            return join;
        }

        private static List<ModEntry> ModsOf(IModLoader loader, string side)
        {
            List<ModEntry> result = new List<ModEntry>();

            try
            {
                if (loader?.Mods == null) return result;

                foreach (Mod mod in loader.Mods)
                {
                    ModInfo info = mod?.Info;
                    if (info == null || string.IsNullOrWhiteSpace(info.ModID)) continue;
                    result.Add(new ModEntry { Id = info.ModID, Ver = info.Version, Side = side });
                }
            }
            catch (Exception)
            {
                // Whatever was read.
            }

            return result;
        }

        private static List<ModEntry> MergeMods(List<ModEntry> client, List<ModEntry> server)
        {
            Dictionary<string, ModEntry> byId = new Dictionary<string, ModEntry>(StringComparer.OrdinalIgnoreCase);
            List<ModEntry> result = new List<ModEntry>();

            foreach (ModEntry mod in client)
            {
                if (byId.ContainsKey(mod.Id)) continue;
                byId[mod.Id] = mod;
                result.Add(mod);
            }

            if (server != null)
            {
                foreach (ModEntry mod in server)
                {
                    if (byId.TryGetValue(mod.Id, out ModEntry known))
                    {
                        if (known.Side == DiagnosticsFormat.Client) known.Side = "both";
                        continue;
                    }

                    ModEntry copy = new ModEntry { Id = mod.Id, Ver = mod.Ver, Side = DiagnosticsFormat.Server };
                    byId[copy.Id] = copy;
                    result.Add(copy);
                }
            }

            result.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        // ================================================================ game log

        private static void SubscribeClientLoggerSafe()
        {
            try
            {
                SubscribeClientLogger();
            }
            catch (Exception)
            {
                // ScreenManager.OnNewFrame runs queued tasks unguarded: nothing may escape.
            }
        }

        private static void SubscribeClientLogger()
        {
            if (!active) return;
            Subscribe(ScreenManager.Platform?.Logger, server: false);
        }

        /// <summary>
        /// Watches <paramref name="logger"/>'s <c>EntryAdded</c> (public on <c>ILogger</c>, raised synchronously
        /// on the logging thread by <c>LoggerBase.Log</c> after the line is written; verified live 1.22.7).
        /// Remove-then-add, so a repeat call never doubles the handler.
        /// </summary>
        private static void Subscribe(ILogger logger, bool server)
        {
            if (logger == null) return;

            if (server)
            {
                logger.EntryAdded -= OnServerLog;
                logger.EntryAdded += OnServerLog;
            }
            else
            {
                logger.EntryAdded -= OnClientLog;
                logger.EntryAdded += OnClientLog;
            }
        }

        private static void OnClientLog(EnumLogType logType, string message, object[] args) => CaptureLog(false, logType, message, args);

        private static void OnServerLog(EnumLogType logType, string message, object[] args) => CaptureLog(true, logType, message, args);

        private static void CaptureLog(bool server, EnumLogType logType, string format, object[] args)
        {
            if (!active || inCapture || DiagnosticsWriter.IsWriterThread) return;

            int level = (int)logType;
            if (!DiagnosticsRules.ShouldCaptureLog(level)) return;

            inCapture = true;
            try
            {
                long nowMs = UnixNow();

                // Formatted first: repeats are recognised by their text. Cheap next to the logger's own file write.
                string text = DiagnosticsRules.Truncate(DiagnosticsRules.FormatLogMessage(format, args), DiagnosticsFormat.MaxMessageChars, out bool truncated);

                LogDecision decision = LogLimits.Hit(server, level, text, truncated, nowMs);
                if (decision.Outcome != LogOutcome.Write) return;

                Enqueue(new LogRecord
                {
                    T = nowMs,
                    Src = DiagnosticsFormat.SideName(server),
                    Lvl = DiagnosticsRules.LogLevelName(level),
                    Msg = text,
                    Trunc = truncated,
                    Count = decision.Count,
                    FirstT = decision.FirstT
                });
            }
            catch (Exception)
            {
                // A log line lost is better than a log call broken.
            }
            finally
            {
                inCapture = false;
            }
        }

        // ================================================================ writer-thread hooks

        private static IEnumerable<DiagRecord> OnWriterMinute(long nowUnix, bool final)
        {
            List<DiagRecord> records = new List<DiagRecord>();

            if (final)
            {
                // Everything still open: every thread's tick minute and every folded log repeat.
                records.AddRange(SweepMinutes(nowUnix, all: true));
                records.AddRange(LogPendingRecords(nowUnix, all: true));
            }

            PerfRecord perf = processSampler?.Sample(nowUnix);
            if (perf != null)
            {
                DiagnosticsWriter current = writer;
                perf.QDropped = current?.TakeDroppedSinceSample() ?? 0;

                long[] droppedByLevel = LogLimits.TakeDropped();
                perf.LogDroppedByLevel = droppedByLevel;
                if (droppedByLevel != null)
                {
                    foreach (long count in droppedByLevel) perf.LogDropped += count;
                }

                perf.LogFolded = LogLimits.TakeFolded();

                long overflow = SlowLimiter.Overflowed + FailLimiter.Overflowed;
                perf.RateDropped = Math.Max(0, overflow - lastRateOverflow);
                lastRateOverflow = overflow;
                records.Add(perf);
            }

            foreach (RatePending pending in SlowLimiter.TakePending(nowUnix, final))
            {
                if (pending.Tag is SlowRecord template) records.Add(SlowFrom(template, nowUnix, pending.Max, pending.Count));
            }

            foreach (RatePending pending in FailLimiter.TakePending(nowUnix, final))
            {
                if (pending.Tag is FailRecord template) records.Add(FailFrom(template, nowUnix, pending.Count, false));
            }

            if (final)
            {
                records.Add(new EventRecord
                {
                    T = nowUnix,
                    Name = EventRecord.SessionEnd,
                    Reason = stopReason ?? "exit",
                    Dropped = writer?.Dropped ?? 0
                });
            }

            return records;
        }

        /// <summary>
        /// Writer thread, about once a second: tick minutes whose owner thread went quiet (a paused singleplayer
        /// game stops the client's and the server's tick listeners alike) and folded log repeats whose window passed.
        /// </summary>
        private static IEnumerable<DiagRecord> OnWriterPulse(long nowUnix)
        {
            List<DiagRecord> records = SweepMinutes(nowUnix, all: false);
            records.AddRange(LogPendingRecords(nowUnix, all: false));
            return records;
        }

        private static List<DiagRecord> LogPendingRecords(long nowUnix, bool all)
        {
            List<DiagRecord> records = new List<DiagRecord>();

            foreach (LogPending pending in LogLimits.TakePending(nowUnix, all))
            {
                records.Add(new LogRecord
                {
                    T = pending.LastT,
                    Src = DiagnosticsFormat.SideName(pending.Server),
                    Lvl = DiagnosticsRules.LogLevelName(pending.Level),
                    Msg = pending.Message,
                    Trunc = pending.Truncated,
                    Count = pending.Count,
                    FirstT = pending.FirstT
                });
            }

            return records;
        }

        /// <summary>After a <c>world_join</c> is written: what changed since the last recorded join (persisted in <c>state.json</c>).</summary>
        private static IEnumerable<DiagRecord> OnWriterRecord(DiagRecord record)
        {
            if (!(record is EventRecord joined) || joined.Name != EventRecord.WorldJoin) return null;

            string path = Path.Combine(writer.RootDirectory, DiagnosticsFormat.StateFileName);

            if (!stateLoaded)
            {
                stateLoaded = true;
                try
                {
                    if (File.Exists(path)) lastState = RecorderState.Parse(File.ReadAllText(path, Encoding.UTF8));
                }
                catch (Exception)
                {
                    lastState = null;
                }
            }

            RecorderState current = RecorderState.FromJoin(joined.Mods, joined.Profile);
            List<EventRecord> changes = ModListDiff.Compare(lastState, current, joined.T);
            lastState = current;

            string tmp = path + DiagnosticsFileNames.TempSuffix;
            try
            {
                File.WriteAllText(tmp, current.Serialize(), new UTF8Encoding(false));
                File.Move(tmp, path, overwrite: true);
            }
            catch (Exception e)
            {
                WriterLog("could not save " + path + " (" + e.Message + ")");
                try
                {
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
                catch (Exception)
                {
                    // Left for the next start's clean-up.
                }
            }

            return changes;
        }

        // ================================================================ helpers

        private static string VersionOf(string key)
        {
            if (key == ProfilerGroupRules.BaseGameKey || key == ProfilerGroupRules.EngineKey) return gameVersion;
            if (key == null || key == ProfilerGroupRules.UnknownKey) return null;

            return Versions.TryGetValue(key, out string version) && !string.IsNullOrEmpty(version) ? version : null;
        }

        private static void MethodInfoName(Delegate handler, out string name)
        {
            try
            {
                System.Reflection.MethodInfo method = handler?.Method;
                name = DiagnosticsRules.HandlerName(method?.DeclaringType?.FullName, method?.Name);
            }
            catch (Exception)
            {
                name = DiagnosticsRules.HandlerName(null, null);
            }
        }

        private static ProfileRef ActiveProfileRef()
        {
            try
            {
                ModProfile profile = ProfileStore.ActiveProfile;
                return profile == null ? null : new ProfileRef { Id = profile.Id, Name = profile.Name };
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool SafeIsSinglePlayer(ICoreClientAPI capi)
        {
            try
            {
                return capi.IsSinglePlayer;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string SafeMessage(Exception e)
        {
            try
            {
                return e.Message;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string SafeToString(Exception e)
        {
            try
            {
                return e.ToString();
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static long UnixNow() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        /// <summary>Logs a warning once per id per process, without the line being captured. Never throws.</summary>
        internal static void LogOnce(string id, string message)
        {
            lock (LoggedOnce)
            {
                if (!LoggedOnce.Add(id ?? "")) return;
            }

            Warn(message);
        }

        /// <summary>The writer's problem lines (writer thread, already excluded from the capture).</summary>
        private static void WriterLog(string message) => Warn("[BetterMods] " + message);

        /// <summary>Logs a warning that the game log capture does not record (braces escaped). Never throws.</summary>
        internal static void Warn(string message)
        {
            bool was = inCapture;
            inCapture = true;
            try
            {
                // The game logger formats even a plain message: escape braces (cf. ConfigCatalog).
                BetterModsModSystem.Logger?.Warning(Escape(message));
            }
            catch (Exception)
            {
                // Logging must never break anything.
            }
            finally
            {
                inCapture = was;
            }
        }

        private static void Notify(string message)
        {
            bool was = inCapture;
            inCapture = true;
            try
            {
                BetterModsModSystem.Logger?.Notification(Escape(message));
            }
            catch (Exception)
            {
                // Logging must never break anything.
            }
            finally
            {
                inCapture = was;
            }
        }

        private static string Escape(string message) => (message ?? "").Replace("{", "{{").Replace("}", "}}");
    }
}
