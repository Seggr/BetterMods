using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using BetterMods.Diagnostics;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Common;

namespace BetterMods.Profiling
{
    /// <summary>
    /// The game edge of the per-mod performance profiler: what the patches in
    /// <c>Patches\ModProfilerPatches</c> call, and what <c>GuiDialogModPerformance</c> reads.
    /// <para>
    /// <b>Startup</b> timings are always recorded (one timestamp pair per mod system per loader phase,
    /// a few hundred per world) into <see cref="Startup"/>. The same calls build the assembly to mod
    /// map that attributes tick time, on BOTH sides - in 1.23 a server-only mod is absent from the
    /// client's <c>IModLoader.Mods</c>, so the client's mod list cannot be the source.
    /// </para>
    /// <para>
    /// <b>Ticks</b> are recorded only while <see cref="Timing"/>: the window is open, or the diagnostics
    /// recorder (<c>Diagnostics\DiagnosticsRecorder</c>) is on for this launch - each keeps its own data. Tick listeners
    /// run on the client main thread and, in singleplayer, the <c>SingleplayerServer</c> thread, so
    /// every thread that records owns a <see cref="TickAccumulator"/> of its own (thread-static, found
    /// without a lock) and publishes an immutable <see cref="TickSnapshot"/> once per second; the
    /// window only ever reads those. No dictionary is mutated by two threads: the per-thread
    /// method-to-group cache is the owner's alone, and the shared maps below are behind
    /// <see cref="Sync"/> and only touched on a cache miss or at startup. A restart of profiling bumps
    /// <see cref="Generation"/>; each owner thread resets its own accumulator when it sees the new
    /// number, so a reset never writes into another thread's data.
    /// </para>
    /// <para>
    /// Nothing here may throw into the game: every entry point catches, and a failure is logged once.
    /// </para>
    /// </summary>
    public static class ModProfiler
    {
        /// <summary>The integrated server's thread (<c>ClientProgram</c>, verified 1.22.3 decompile).</summary>
        private const string SingleplayerServerThread = "SingleplayerServer";

        private static readonly object Sync = new object();

        private static volatile bool enabled;
        private static long generation;

        /// <summary>Assembly to group key, from the mod loader's own calls. Under <see cref="Sync"/>.</summary>
        private static readonly Dictionary<Assembly, string> AssemblyKeys = new Dictionary<Assembly, string>();

        /// <summary>Group key to the mod's display name. Under <see cref="Sync"/>.</summary>
        private static readonly Dictionary<string, string> ModNames = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Group key to group id, and the keys by id (copy-on-write, read without the lock).</summary>
        private static readonly Dictionary<string, int> GroupIds = new Dictionary<string, int>(StringComparer.Ordinal);
        private static string[] groupKeys = new string[0];

        private static readonly List<ThreadRecorder> Recorders = new List<ThreadRecorder>();

        private static readonly HashSet<string> LoggedOnce = new HashSet<string>(StringComparer.Ordinal);

        [ThreadStatic] private static ThreadRecorder threadRecorder;

        /// <summary>Set on a thread that ran a server-side loader phase, so its ticks count as server time.</summary>
        [ThreadStatic] private static bool serverThread;

        /// <summary>The last world join's startup timings (both sides).</summary>
        public static readonly StartupTimings Startup = new StartupTimings();

        /// <summary>True while the performance window is open: tick listeners and new delayed callbacks are timed.</summary>
        public static bool Enabled => enabled;

        /// <summary>
        /// True while anything wants tick timings: the window (<see cref="Enabled"/>) or the diagnostics
        /// recorder (<see cref="DiagnosticsRecorder.Active"/>, on for the whole launch when the setting is on).
        /// What the tick patches and the delayed-callback wrapping ask. Two volatile reads.
        /// </summary>
        public static bool Timing => enabled || DiagnosticsRecorder.Active;

        /// <summary>The current profiling session's number; bumped by every <see cref="Start"/>.</summary>
        public static long Generation => Volatile.Read(ref generation);

        public static long TicksPerSecond => Stopwatch.Frequency;

        // ---------------------------------------------------------------- on / off

        /// <summary>Starts a fresh tick profiling session: earlier tick figures are dropped (each thread on its own next call).</summary>
        public static void Start()
        {
            try
            {
                lock (Sync)
                {
                    Interlocked.Increment(ref generation);

                    // Threads that ended (a singleplayer server of an earlier world) have nothing more to say.
                    Recorders.RemoveAll(r => r.Thread == null || !r.Thread.IsAlive);
                }

                enabled = true;
            }
            catch (Exception e)
            {
                LogOnce("start", "[BetterMods] Could not start the performance profiler: " + e.Message);
            }
        }

        /// <summary>Stops timing ticks. The figures stay readable until the next <see cref="Start"/>.</summary>
        public static void Stop()
        {
            enabled = false;
        }

        // ---------------------------------------------------------------- startup

        /// <summary>
        /// One mod system finished one loader phase (the <c>ModLoader.TryRunModPhase</c> finalizer).
        /// <paramref name="start"/> is the prefix's <c>Stopwatch</c> timestamp. Never throws.
        /// </summary>
        public static void RecordStartup(object loader, Mod mod, ModSystem system, ICoreAPI api, ModRunPhase phase, long start, bool failed,
            Exception error = null)
        {
            long elapsed = Stopwatch.GetTimestamp() - start;

            try
            {
                bool isServer = api != null && api.Side == EnumAppSide.Server;
                if (isServer) serverThread = true;

                ModInfo info = mod?.Info;
                string modId = info?.ModID;
                string modName = info?.Name;
                bool coreMod = info != null && info.CoreMod;

                Type systemType = system?.GetType();
                MapAssembly(systemType?.Assembly, modId, modName, coreMod);
                MapContainerAssembly(mod, modId, modName, coreMod);

                Thread thread = Thread.CurrentThread;
                string threadName = thread.Name ?? ("thread " + thread.ManagedThreadId);

                Startup.Add(loader, new StartupRecord(isServer, threadName, modId, modName, coreMod,
                    systemType?.FullName, (int)phase, elapsed, failed));

                if (DiagnosticsRecorder.Active) DiagnosticsRecorder.OnModPhase(api, mod, systemType, (int)phase, start, elapsed, failed, error);
            }
            catch (Exception e)
            {
                LogOnce("startup", "[BetterMods] The performance profiler could not record a mod start: " + e.Message);
            }
        }

        /// <summary>
        /// The mod's own assembly, for code mods with no system in some assembly. Its own method so a
        /// game version without <c>ModContainer.Assembly</c> fails only this call (caught by the caller).
        /// </summary>
        private static void MapContainerAssembly(Mod mod, string modId, string modName, bool coreMod)
        {
            if (mod is ModContainer container) MapAssembly(container.Assembly, modId, modName, coreMod);
        }

        private static void MapAssembly(Assembly assembly, string modId, string modName, bool coreMod)
        {
            if (assembly == null || string.IsNullOrWhiteSpace(modId)) return;

            string key = ProfilerGroupRules.KeyForMod(modId, coreMod);

            lock (Sync)
            {
                // First mod wins: an assembly shared by two mods (a library) stays with the first one seen.
                if (!AssemblyKeys.ContainsKey(assembly)) AssemblyKeys[assembly] = key;
                if (!ProfilerGroupRules.IsSpecialKey(key) && !string.IsNullOrWhiteSpace(modName)) ModNames[key] = modName;
            }
        }

        // ---------------------------------------------------------------- ticks

        /// <summary>
        /// One tick handler call that started at <paramref name="start"/> just ended on this thread,
        /// attributed by <paramref name="handler"/>'s method. <paramref name="kind"/> is a
        /// <see cref="TickKinds"/> value and <paramref name="error"/> the exception that escaped the call, if
        /// any (observed only - the caller rethrows it untouched). Feeds the window while it is open and the
        /// diagnostics recorder while it records; the two never touch each other's data. Allocation-free once
        /// this thread has seen the method and no second or minute has rolled over. Never throws.
        /// </summary>
        public static void RecordTick(Delegate handler, long start, int kind = TickKinds.Listener, Exception error = null)
        {
            long now = Stopwatch.GetTimestamp();

            try
            {
                ThreadRecorder recorder = threadRecorder ?? CreateRecorder();

                bool window = enabled;
                if (window)
                {
                    // A plain atomic read (64-bit), not Interlocked.Read: that is a locked instruction on every call.
                    long current = Volatile.Read(ref generation);
                    if (recorder.Accumulator.Generation != current)
                    {
                        recorder.Accumulator.Reset(current);
                        recorder.Groups.Clear();
                        recorder.Published = null;
                    }
                }

                int group = recorder.GroupFor(handler?.Method);

                if (window && recorder.Accumulator.Record(group, now - start, now))
                {
                    recorder.Published = recorder.Accumulator.Snapshot();
                }

                if (DiagnosticsRecorder.Active)
                {
                    DiagnosticsRecorder.OnTick(recorder.Minutes, recorder.IsServer, group, kind, handler, now - start, now, error);
                }
            }
            catch (Exception e)
            {
                LogOnce("tick", "[BetterMods] The performance profiler could not record a tick: " + e.Message);
            }
        }

        /// <summary>
        /// Closes this thread's diagnostics minute early (a world leave, a loader's dispose phase) so a thread
        /// that is about to go quiet does not keep its last minute. No-op on a thread that never recorded.
        /// Never throws.
        /// </summary>
        public static void FlushThreadDiagnostics()
        {
            try
            {
                ThreadRecorder recorder = threadRecorder;
                if (recorder?.MinutesOrNull != null) DiagnosticsRecorder.FlushMinutes(recorder.MinutesOrNull, recorder.IsServer);
            }
            catch (Exception e)
            {
                LogOnce("flush", "[BetterMods] Diagnostics could not close a minute: " + e.Message);
            }
        }

        /// <summary>The group key of a group id (a mod id or a special key), or the unknown key for an id never handed out.</summary>
        internal static string GroupKey(int group)
        {
            string[] keys = Volatile.Read(ref groupKeys);
            return group >= 0 && group < keys.Length ? keys[group] : ProfilerGroupRules.UnknownKey;
        }

        /// <summary>
        /// The delayed-callback wrapper for an entity callback, or <paramref name="handler"/> itself when
        /// profiling is off or it is null. The wrapper times the call in try/finally; an exception passes
        /// through untouched.
        /// </summary>
        public static Action<float> WrapDelayed(Action<float> handler)
        {
            if (!Timing || handler == null) return handler;

            try
            {
                return new DelayedWrapper(handler).Invoke;
            }
            catch (Exception)
            {
                return handler;
            }
        }

        /// <summary>The block-callback form of <see cref="WrapDelayed(Action{float})"/>.</summary>
        public static Action<IWorldAccessor, BlockPos, float> WrapDelayed(Action<IWorldAccessor, BlockPos, float> handler)
        {
            if (!Timing || handler == null) return handler;

            try
            {
                return new DelayedBlockWrapper(handler).Invoke;
            }
            catch (Exception)
            {
                return handler;
            }
        }

        // ---------------------------------------------------------------- reading (the window)

        /// <summary>
        /// The Ticks view's rows for the current session. <paramref name="anyServer"/> tells whether a
        /// server-side thread has published anything. Never throws (empty on failure).
        /// </summary>
        public static List<TickRow> TickRows(out bool anyServer)
        {
            anyServer = false;

            try
            {
                long current = Volatile.Read(ref generation);
                ThreadRecorder[] recorders;
                lock (Sync) recorders = Recorders.ToArray();

                string[] keys = Volatile.Read(ref groupKeys);

                List<TickThreadData> data = new List<TickThreadData>();
                foreach (ThreadRecorder recorder in recorders)
                {
                    TickSnapshot snap = recorder.Published;
                    if (snap == null || snap.Generation != current) continue;

                    data.Add(new TickThreadData(recorder.IsServer, snap));
                    if (recorder.IsServer) anyServer = true;
                }

                return ProfilerReport.AggregateTicks(keys, data, Stopwatch.GetTimestamp(), key => Label(key, null));
            }
            catch (Exception e)
            {
                LogOnce("read", "[BetterMods] The performance profiler could not read its tick figures: " + e.Message);
                return new List<TickRow>();
            }
        }

        /// <summary>What the window shows for a group key; <paramref name="modName"/> is used when given, else the name recorded at startup.</summary>
        public static string Label(string key, string modName)
        {
            if (string.IsNullOrWhiteSpace(modName) && key != null && !ProfilerGroupRules.IsSpecialKey(key))
            {
                lock (Sync) ModNames.TryGetValue(key, out modName);
            }

            return ProfilerGroupRules.Label(key, modName);
        }

        /// <summary>Logs <paramref name="message"/> as a warning the first time <paramref name="id"/> is seen this process.</summary>
        public static void LogOnce(string id, string message)
        {
            try
            {
                lock (LoggedOnce)
                {
                    if (!LoggedOnce.Add(id ?? "")) return;
                }

                BetterModsModSystem.Logger?.Warning("{0}", message);
            }
            catch (Exception)
            {
                // Logging must never be what breaks a tick.
            }
        }

        // ---------------------------------------------------------------- internals

        private static ThreadRecorder CreateRecorder()
        {
            Thread thread = Thread.CurrentThread;
            bool isServer = serverThread || string.Equals(thread.Name, SingleplayerServerThread, StringComparison.Ordinal);

            ThreadRecorder recorder = new ThreadRecorder(thread, isServer);
            lock (Sync) Recorders.Add(recorder);

            threadRecorder = recorder;
            return recorder;
        }

        /// <summary>The group a method's time goes to; resolved under the lock, cached per thread by the caller.</summary>
        private static int ResolveGroup(MethodInfo method)
        {
            Assembly assembly = method?.DeclaringType?.Assembly;

            string key;
            if (assembly == null)
            {
                key = ProfilerGroupRules.UnknownKey;
            }
            else
            {
                string mapped;
                lock (Sync) AssemblyKeys.TryGetValue(assembly, out mapped);

                key = mapped ?? ProfilerGroupRules.KeyForAssembly(assembly.GetName().Name, null, false);
            }

            return GroupId(key);
        }

        private static int GroupId(string key)
        {
            lock (Sync)
            {
                if (GroupIds.TryGetValue(key, out int id)) return id;

                id = groupKeys.Length;
                string[] grown = new string[id + 1];
                Array.Copy(groupKeys, grown, id);
                grown[id] = key;

                GroupIds[key] = id;
                Volatile.Write(ref groupKeys, grown);
                return id;
            }
        }

        /// <summary>One thread's tick data. Everything but <see cref="Published"/> is touched by the owner thread only.</summary>
        private sealed class ThreadRecorder
        {
            private const int MaxCachedMethods = 50000;

            private volatile TickSnapshot published;
            private int nullMethodGroup = -1;

            public ThreadRecorder(Thread thread, bool isServer)
            {
                Thread = thread;
                IsServer = isServer;
                Accumulator = new TickAccumulator(Stopwatch.Frequency, -1);
            }

            public Thread Thread { get; }

            public bool IsServer { get; }

            public TickAccumulator Accumulator { get; }

            private TickMinuteAggregator minutes;

            /// <summary>This thread's diagnostics minute; created on first use (only while recording).</summary>
            public TickMinuteAggregator Minutes => minutes ??= new TickMinuteAggregator(Stopwatch.Frequency);

            public TickMinuteAggregator MinutesOrNull => minutes;

            /// <summary>Method to group id. Reference keys: a <c>MethodInfo</c> of a delegate is cached by the runtime, so the same object comes back.</summary>
            public Dictionary<MethodInfo, int> Groups { get; } = new Dictionary<MethodInfo, int>(ReferenceEqualityComparer.Instance);

            /// <summary>The owner's last published snapshot; the only member other threads read.</summary>
            public TickSnapshot Published
            {
                get => published;
                set => published = value;
            }

            public int GroupFor(MethodInfo method)
            {
                if (method == null)
                {
                    if (nullMethodGroup < 0) nullMethodGroup = GroupId(ProfilerGroupRules.UnknownKey);
                    return nullMethodGroup;
                }

                if (Groups.TryGetValue(method, out int group)) return group;

                group = ResolveGroup(method);

                // Insurance only: the runtime hands back one MethodInfo per method, so this stays at the
                // number of distinct handler methods. Should it ever not, the cache is rebuilt, not grown.
                if (Groups.Count >= MaxCachedMethods) Groups.Clear();
                Groups[method] = group;
                return group;
            }
        }

        /// <summary>
        /// Times an entity delayed callback. The game stores this object's <c>Invoke</c> instead of the
        /// mod's delegate; nothing in the game compares callback delegates (removal is by id), but
        /// <c>DelayedCallback.ToString</c> and the frame profiler's <c>ProfileName</c> show the target, so
        /// <see cref="ToString"/> names the wrapped callback.
        /// </summary>
        private sealed class DelayedWrapper
        {
            private readonly Action<float> inner;

            public DelayedWrapper(Action<float> inner)
            {
                this.inner = inner;
            }

            public void Invoke(float dt)
            {
                if (!Timing)
                {
                    inner(dt);
                    return;
                }

                long start = Stopwatch.GetTimestamp();
                Exception error = null;
                try
                {
                    inner(dt);
                }
                catch (Exception e) when ((error = e) == null)
                {
                    // Never entered: the filter only notes the exception (filters run before any finally)
                    // and returns false, so it propagates exactly as it would without the wrapper.
                    throw;
                }
                finally
                {
                    RecordTick(inner, start, TickKinds.Delayed, error);
                }
            }

            public override string ToString() => WrappedName(inner);
        }

        /// <summary>The block-callback form of <see cref="DelayedWrapper"/>.</summary>
        private sealed class DelayedBlockWrapper
        {
            private readonly Action<IWorldAccessor, BlockPos, float> inner;

            public DelayedBlockWrapper(Action<IWorldAccessor, BlockPos, float> inner)
            {
                this.inner = inner;
            }

            public void Invoke(IWorldAccessor world, BlockPos pos, float dt)
            {
                if (!Timing)
                {
                    inner(world, pos, dt);
                    return;
                }

                long start = Stopwatch.GetTimestamp();
                Exception error = null;
                try
                {
                    inner(world, pos, dt);
                }
                catch (Exception e) when ((error = e) == null)
                {
                    // Never entered: the filter only notes the exception (filters run before any finally)
                    // and returns false, so it propagates exactly as it would without the wrapper.
                    throw;
                }
                finally
                {
                    RecordTick(inner, start, TickKinds.Delayed, error);
                }
            }

            public override string ToString() => WrappedName(inner);
        }

        private static string WrappedName(Delegate inner)
        {
            try
            {
                return inner.Target + ":" + inner.Method + " (timed by BetterMods)";
            }
            catch (Exception)
            {
                return "(timed by BetterMods)";
            }
        }
    }
}
