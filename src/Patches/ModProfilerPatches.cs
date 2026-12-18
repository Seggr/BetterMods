using System;
using System.Diagnostics;
using System.Reflection;
using BetterMods.Diagnostics;
using BetterMods.Profiling;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Common;

namespace BetterMods.Patches
{
    /// <summary>
    /// Target lookup for the profiler patches: <c>AccessTools.Method</c> with explicit parameter types,
    /// and a miss logged ONCE per feature (Harmony may ask <c>Prepare</c> more than once). A miss skips
    /// that one patch class; the rest of the profiler, and every other patch, is unaffected.
    /// </summary>
    internal static class ProfilerPatchTarget
    {
        public static MethodInfo Find(Type type, string name, Type[] parameters, string feature)
        {
            try
            {
                MethodInfo method = AccessTools.Method(type, name, parameters);
                if (method != null) return method;
            }
            catch (Exception)
            {
                // Logged below as a miss.
            }

            ModProfiler.LogOnce("target:" + feature,
                "[BetterMods] " + type.Name + "." + name + " not found on this game version; the performance window shows no " +
                feature + ".");
            return null;
        }
    }

    /// <summary>
    /// Startup timing, always on. <c>ModLoader.TryRunModPhase(Mod, ModSystem, ICoreAPI, ModRunPhase)</c>
    /// (private, returns bool; verified live 1.22.7) runs one system's one phase, dispose included, and
    /// catches the system's exception itself (logs, returns false) - except a <c>FormatException</c>,
    /// which it rethrows with IL <c>throw</c>. Installed by <c>PatchBootstrap</c>, so with the startup
    /// hook it is in place before the integrated server's first <c>StartPre</c>.
    /// <para>
    /// The finalizer is VOID: under Harmony 2.4.2 that makes Harmony <c>rethrow</c> the original
    /// exception with its stack trace intact (an Exception-returning finalizer would reset it). It must
    /// not throw itself - on the exception path Harmony swallows a finalizer's own exception, on the
    /// normal path it would escape into the loader - so it calls code that catches everything.
    /// </para>
    /// </summary>
    [HarmonyPatch]
    public static class ModLoader_TryRunModPhase_ProfilerPatch
    {
        private static MethodInfo Target() => ProfilerPatchTarget.Find(typeof(ModLoader), "TryRunModPhase",
            new[] { typeof(Mod), typeof(ModSystem), typeof(ICoreAPI), typeof(ModRunPhase) }, "startup timings");

        [HarmonyPrepare]
        public static bool Prepare() => Target() != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => Target();

        [HarmonyPrefix]
        public static void Prefix(out long __state)
        {
            __state = Stopwatch.GetTimestamp();
        }

        [HarmonyFinalizer]
        public static void Finalizer(ModLoader __instance, Mod mod, ModSystem system, ICoreAPI api, ModRunPhase phase,
            bool __result, Exception __exception, long __state)
        {
            try
            {
                ModProfiler.RecordStartup(__instance, mod, system, api, phase, __state, __exception != null || !__result, __exception);
            }
            catch (Exception)
            {
                // RecordStartup catches everything; this only guards the loader.
            }
        }
    }

    /// <summary>
    /// Entity tick listeners, only while profiling (the window is open or diagnostics are recording). <c>GameTickListener.OnTriggered(long)</c> calls
    /// <c>Handler</c> (<c>Action&lt;float&gt;</c>) and, with no <c>ErrorHandler</c>, rethrows the handler's
    /// exception. When profiling is off the prefix stores 0 and the finalizer returns at once. Void
    /// finalizer: see <see cref="ModLoader_TryRunModPhase_ProfilerPatch"/>.
    /// </summary>
    [HarmonyPatch]
    public static class GameTickListener_OnTriggered_ProfilerPatch
    {
        private static MethodInfo Target() => ProfilerPatchTarget.Find(typeof(GameTickListener), nameof(GameTickListener.OnTriggered),
            new[] { typeof(long) }, "entity tick listener times");

        [HarmonyPrepare]
        public static bool Prepare() => Target() != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => Target();

        [HarmonyPrefix]
        public static void Prefix(out long __state)
        {
            __state = ModProfiler.Timing ? Stopwatch.GetTimestamp() : 0L;
        }

        [HarmonyFinalizer]
        public static void Finalizer(GameTickListener __instance, Exception __exception, long __state)
        {
            if (__state == 0L) return;

            try
            {
                ModProfiler.RecordTick(__instance?.Handler, __state, TickKinds.Listener, __exception);
            }
            catch (Exception)
            {
                // RecordTick catches everything; this only guards the tick.
            }
        }
    }

    /// <summary>
    /// Block tick listeners, only while profiling (the window is open or diagnostics are recording). <c>GameTickListenerBlock.OnTriggered(IWorldAccessor,
    /// BlockPos, long)</c> calls <c>HandlerBare</c> (<c>Action&lt;float&gt;</c>) when set, else
    /// <c>Handler</c> (<c>Action&lt;IWorldAccessor, BlockPos, float&gt;</c>) - the same order is used to
    /// attribute it. Same on/off and finalizer rules as the entity listener.
    /// </summary>
    [HarmonyPatch]
    public static class GameTickListenerBlock_OnTriggered_ProfilerPatch
    {
        private static MethodInfo Target() => ProfilerPatchTarget.Find(typeof(GameTickListenerBlock), nameof(GameTickListenerBlock.OnTriggered),
            new[] { typeof(IWorldAccessor), typeof(BlockPos), typeof(long) }, "block tick listener times");

        [HarmonyPrepare]
        public static bool Prepare() => Target() != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => Target();

        [HarmonyPrefix]
        public static void Prefix(out long __state)
        {
            __state = ModProfiler.Timing ? Stopwatch.GetTimestamp() : 0L;
        }

        [HarmonyFinalizer]
        public static void Finalizer(GameTickListenerBlock __instance, Exception __exception, long __state)
        {
            if (__state == 0L) return;

            try
            {
                Delegate handler = __instance?.HandlerBare;
                if (handler == null) handler = __instance?.Handler;

                ModProfiler.RecordTick(handler, __state, TickKinds.BlockListener, __exception);
            }
            catch (Exception)
            {
                // RecordTick catches everything; this only guards the tick.
            }
        }
    }

    /// <summary>
    /// Entity delayed callbacks. They run straight from <c>EventManager.TriggerGameTick</c> with no
    /// try/catch and no per-call method to patch, so the handler itself is wrapped - ONLY when profiling
    /// (window or diagnostics recorder) is on at registration; otherwise nothing changes and it costs nothing. Removal is by id, so the
    /// game never misses the original delegate. <c>EventManager.AddDelayedCallback(Action&lt;float&gt;, long)</c>.
    /// </summary>
    [HarmonyPatch]
    public static class EventManager_AddDelayedCallback_ProfilerPatch
    {
        private static MethodInfo Target() => ProfilerPatchTarget.Find(typeof(EventManager), nameof(EventManager.AddDelayedCallback),
            new[] { typeof(Action<float>), typeof(long) }, "entity delayed callback times");

        [HarmonyPrepare]
        public static bool Prepare() => Target() != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => Target();

        [HarmonyPrefix]
        public static void Prefix(ref Action<float> handler)
        {
            if (!ModProfiler.Timing) return;

            try
            {
                handler = ModProfiler.WrapDelayed(handler);
            }
            catch (Exception)
            {
                // Keep the original handler.
            }
        }
    }

    /// <summary>Block delayed callbacks: <c>EventManager.AddDelayedCallback(Action&lt;IWorldAccessor, BlockPos, float&gt;, BlockPos, long)</c>.</summary>
    [HarmonyPatch]
    public static class EventManager_AddDelayedCallbackBlock_ProfilerPatch
    {
        private static MethodInfo Target() => ProfilerPatchTarget.Find(typeof(EventManager), nameof(EventManager.AddDelayedCallback),
            new[] { typeof(Action<IWorldAccessor, BlockPos, float>), typeof(BlockPos), typeof(long) }, "block delayed callback times");

        [HarmonyPrepare]
        public static bool Prepare() => Target() != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => Target();

        [HarmonyPrefix]
        public static void Prefix(ref Action<IWorldAccessor, BlockPos, float> handler)
        {
            if (!ModProfiler.Timing) return;

            try
            {
                handler = ModProfiler.WrapDelayed(handler);
            }
            catch (Exception)
            {
                // Keep the original handler.
            }
        }
    }

    /// <summary>
    /// Single-per-position block delayed callbacks: <c>EventManager.AddSingleDelayedCallback(Action&lt;IWorldAccessor,
    /// BlockPos, float&gt;, BlockPos, long)</c> - internal virtual, so looked up by name.
    /// </summary>
    [HarmonyPatch]
    public static class EventManager_AddSingleDelayedCallback_ProfilerPatch
    {
        private static MethodInfo Target() => ProfilerPatchTarget.Find(typeof(EventManager), "AddSingleDelayedCallback",
            new[] { typeof(Action<IWorldAccessor, BlockPos, float>), typeof(BlockPos), typeof(long) }, "single block delayed callback times");

        [HarmonyPrepare]
        public static bool Prepare() => Target() != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => Target();

        [HarmonyPrefix]
        public static void Prefix(ref Action<IWorldAccessor, BlockPos, float> handler)
        {
            if (!ModProfiler.Timing) return;

            try
            {
                handler = ModProfiler.WrapDelayed(handler);
            }
            catch (Exception)
            {
                // Keep the original handler.
            }
        }
    }
}
