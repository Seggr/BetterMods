using System;
using System.Collections;
using System.Diagnostics;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods.Diagnostics
{
    /// <summary>
    /// Game edge: the client's frame and world-size sampler, registered only while recording, for one world.
    /// A renderer at <c>EnumRenderStage.Done</c> - so it runs once per rendered frame, on the main thread -
    /// that counts frames into a log2 frame-time histogram and, every
    /// <see cref="DiagnosticsFormat.PerfIntervalMs"/>, reads the loaded chunk and entity counts (main
    /// thread, as every game API read here) and queues one <c>client_perf</c> record. The engine has no
    /// public FPS counter (<c>HudDebugScreen</c> keeps its own private one), hence the renderer. The world
    /// disposes its renderers on leave; this one holds nothing that needs releasing.
    /// <para>
    /// Registered at <c>LevelFinalize</c> (the world is playable; the loading screen is gone - verified live
    /// 1.22.7, NOTES "Diagnostics recorder"), and its window opens at the first frame AFTER that, so neither
    /// loading-screen time nor the finalize frame's own hitch is counted. <see cref="Flush"/> writes the
    /// partial window at the world leave. Frame time while the game is paused (singleplayer escape menu or
    /// lost focus; <c>ICoreClientAPI.IsGamePaused</c>) is also summed as <c>paused_ms</c>.
    /// </para>
    /// </summary>
    internal sealed class DiagnosticsClientProbe : IRenderer
    {
        /// <summary>
        /// <c>ClientWorldMap.chunksLock</c> / <c>.chunks</c> (internal, verified live 1.22.7). The public
        /// <c>IWorldAccessor.LoadedChunkIndices</c> copies every key WITHOUT the lock the chunk threads write
        /// under; counting under the game's own lock is exact and allocation-free. Null = chunks unknown.
        /// </summary>
        private static readonly AccessTools.FieldRef<ClientWorldMap, object> ChunksLock =
            GameFields.Ref<ClientWorldMap, object>("chunksLock", "diagnostics record no client chunk count");

        private static readonly AccessTools.FieldRef<ClientWorldMap, ICollection> Chunks =
            GameFields.Ref<ClientWorldMap, ICollection>("chunks", "diagnostics record no client chunk count");

        private readonly ICoreClientAPI capi;
        private readonly LatencyHistogram frames = new LatencyHistogram();

        /// <summary>Stopwatch timestamp the current window opened at; 0 until the first frame after registration.</summary>
        private long windowStart;
        private long frameMaxUs;
        private long pausedUs;
        private bool failedOnce;
        private bool finished;

        public DiagnosticsClientProbe(ICoreClientAPI capi)
        {
            this.capi = capi;
        }

        public double RenderOrder => 1.0;

        public int RenderRange => 0;

        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            if (!DiagnosticsRecorder.Active || failedOnce || finished) return;

            try
            {
                long now = Stopwatch.GetTimestamp();
                if (windowStart == 0)
                {
                    // The first frame after LevelFinalize: its delta still holds the finalize work. Open the window here.
                    windowStart = now;
                    return;
                }

                long us = deltaTime <= 0 ? 0 : (long)(deltaTime * 1_000_000.0);
                frames.Add(us);
                if (us > frameMaxUs) frameMaxUs = us;
                if (SafePaused()) pausedUs += us;

                long elapsedMs = (now - windowStart) * 1000 / Stopwatch.Frequency;
                if (elapsedMs < DiagnosticsFormat.PerfIntervalMs) return;

                Emit(now, elapsedMs);
            }
            catch (Exception e)
            {
                failedOnce = true;
                DiagnosticsRecorder.LogOnce("probe", "[BetterMods] Diagnostics: the frame sampler stopped: " + e.Message);
            }
        }

        /// <summary>
        /// The world is being left (main thread): writes the partial window when it has frames, and stops the probe.
        /// Never throws.
        /// </summary>
        public void Flush()
        {
            if (finished) return;
            finished = true;

            try
            {
                if (failedOnce || windowStart == 0 || frames.Count == 0) return;

                long now = Stopwatch.GetTimestamp();
                Emit(now, (now - windowStart) * 1000 / Stopwatch.Frequency);
            }
            catch (Exception e)
            {
                DiagnosticsRecorder.LogOnce("probeflush", "[BetterMods] Diagnostics: could not write the last frame window: " + e.Message);
            }
        }

        private void Emit(long now, long elapsedMs)
        {
            ClientPerfRecord record = new ClientPerfRecord
            {
                T = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                DurMs = elapsedMs,
                Frames = frames.Count,
                FrameMaxMs = frameMaxUs / 1000.0,
                FrameHistogram = Copy(frames),
                Chunks = ChunkCount(),
                Entities = EntityCount(),
                PausedMs = pausedUs / 1000
            };

            frames.Count = 0;
            frames.SumUs = 0;
            frames.MaxUs = 0;
            Array.Clear(frames.Buckets, 0, frames.Buckets.Length);
            frameMaxUs = 0;
            pausedUs = 0;
            windowStart = now;

            DiagnosticsRecorder.Enqueue(record);
        }

        private bool SafePaused()
        {
            try
            {
                return capi.IsGamePaused;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private int? ChunkCount()
        {
            try
            {
                if (ChunksLock == null || Chunks == null || !(capi.World is ClientMain game) || game.WorldMap == null) return null;

                ClientWorldMap map = game.WorldMap;
                object gate = ChunksLock(map);
                ICollection chunks = Chunks(map);
                if (gate == null || chunks == null) return null;

                lock (gate) return chunks.Count;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private int? EntityCount()
        {
            try
            {
                return capi.World?.LoadedEntities?.Count;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static LatencyHistogram Copy(LatencyHistogram source)
        {
            LatencyHistogram copy = new LatencyHistogram();
            copy.Merge(source);
            return copy;
        }

        public void Dispose()
        {
        }
    }
}
