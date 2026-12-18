using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace BetterMods.Diagnostics
{
    /// <summary>
    /// BCL-only, game-free: the process counters of a <c>perf</c> record. Used by the writer thread only
    /// (not thread-safe). Every counter is read in its own try, so one that a platform lacks leaves its
    /// field at 0 (or <c>cpu_pct</c> / <c>cpu_ms</c> / <c>alloc_bytes</c> absent) instead of losing the sample.
    /// <para>
    /// Every "during the interval" field is a DELTA of a process-cumulative counter (NOTES, "Diagnostics
    /// recorder", has the check against a real session): <c>TotalProcessorTime</c>
    /// (user + kernel of all threads), <c>GC.CollectionCount(gen)</c> - which counts a collection of that
    /// generation OR HIGHER, so <c>gc0</c> is every GC and <c>gc0 &gt;= gc1 &gt;= gc2</c> -,
    /// <c>GC.GetTotalPauseDuration</c> (wall time the runtime held managed threads suspended) and
    /// <c>GC.GetTotalAllocatedBytes</c>. <c>cpu_pct</c> divides by ALL logical cores, so one busy core of 28
    /// is 3.6 %.
    /// </para>
    /// </summary>
    public sealed class ProcessSampler
    {
        private Process process;
        private long lastTimestamp;
        private TimeSpan lastCpu;
        private bool haveCpu;
        private readonly int[] lastGc = new int[3];
        private TimeSpan lastPause;
        private long lastAllocated = -1;

        public ProcessSampler()
        {
            lastTimestamp = Stopwatch.GetTimestamp();
            lastAllocated = SafeAllocated();

            try
            {
                process = Process.GetCurrentProcess();
                lastCpu = process.TotalProcessorTime;
                haveCpu = true;
            }
            catch (Exception)
            {
                haveCpu = false;
            }

            for (int gen = 0; gen < 3; gen++) lastGc[gen] = SafeCollectionCount(gen);
            lastPause = SafePause();
        }

        /// <summary>A <see cref="PerfRecord"/> for the interval since the last call (or since construction).</summary>
        public PerfRecord Sample(long nowUnixMs)
        {
            long now = Stopwatch.GetTimestamp();
            double wallMs = (now - lastTimestamp) * 1000.0 / Stopwatch.Frequency;
            lastTimestamp = now;

            PerfRecord record = new PerfRecord { T = nowUnixMs, DurMs = (long)Math.Round(wallMs) };

            try
            {
                if (process != null)
                {
                    process.Refresh();
                    record.WsBytes = process.WorkingSet64;

                    TimeSpan cpu = process.TotalProcessorTime;
                    if (haveCpu)
                    {
                        double cpuMs = Math.Max(0, (cpu - lastCpu).TotalMilliseconds);
                        record.CpuMs = cpuMs;
                        record.CpuPct = DiagnosticsRules.CpuPercent(cpuMs, wallMs, Environment.ProcessorCount);
                    }

                    lastCpu = cpu;
                    haveCpu = true;
                }
            }
            catch (Exception)
            {
                haveCpu = false;
            }

            try
            {
                record.GcHeapBytes = GC.GetGCMemoryInfo().HeapSizeBytes;
            }
            catch (Exception)
            {
                // Left at 0.
            }

            int gc0 = SafeCollectionCount(0);
            int gc1 = SafeCollectionCount(1);
            int gc2 = SafeCollectionCount(2);
            record.Gc0 = Math.Max(0, gc0 - lastGc[0]);
            record.Gc1 = Math.Max(0, gc1 - lastGc[1]);
            record.Gc2 = Math.Max(0, gc2 - lastGc[2]);
            lastGc[0] = gc0;
            lastGc[1] = gc1;
            lastGc[2] = gc2;

            TimeSpan pause = SafePause();
            record.GcPauseMs = Math.Max(0, (pause - lastPause).TotalMilliseconds);
            lastPause = pause;

            long allocated = SafeAllocated();
            if (allocated >= 0 && lastAllocated >= 0) record.AllocBytes = Math.Max(0, allocated - lastAllocated);
            lastAllocated = allocated;

            try
            {
                record.TpThreads = ThreadPool.ThreadCount;
                record.TpPending = ThreadPool.PendingWorkItemCount;
            }
            catch (Exception)
            {
                // Left at 0.
            }

            return record;
        }

        private static int SafeCollectionCount(int generation)
        {
            try
            {
                return GC.CollectionCount(generation);
            }
            catch (Exception)
            {
                return 0;
            }
        }

        /// <summary>Bytes allocated by all threads since the process started (not precise: no lock taken), or -1.</summary>
        private static long SafeAllocated()
        {
            try
            {
                return GC.GetTotalAllocatedBytes(false);
            }
            catch (Exception)
            {
                return -1;
            }
        }

        private static TimeSpan SafePause()
        {
            try
            {
                return GC.GetTotalPauseDuration();
            }
            catch (Exception)
            {
                return TimeSpan.Zero;
            }
        }
    }

    /// <summary>
    /// BCL-only, game-free: the machine part of a <c>hardware</c> record (everything but the GPU, which only
    /// the game's GL context can tell). Never throws; an unknown value stays null.
    /// </summary>
    public static class HardwareProbe
    {
        public static HardwareRecord Collect(long nowUnixMs)
        {
            HardwareRecord record = new HardwareRecord { T = nowUnixMs };

            Try(() => record.Os = RuntimeInformation.OSDescription);
            Try(() => record.Arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant());
            Try(() => record.Cores = Environment.ProcessorCount);
            Try(() =>
            {
                long total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
                if (total > 0) record.RamBytes = total;
            });
            Try(() => record.Cpu = CpuName());

            return record;
        }

        private static string CpuName()
        {
            if (OperatingSystem.IsWindows())
            {
                using Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                string name = key?.GetValue("ProcessorNameString") as string;
                return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            }

            if (OperatingSystem.IsLinux() && File.Exists("/proc/cpuinfo"))
            {
                return DiagnosticsRules.CpuFromProcCpuinfo(File.ReadAllText("/proc/cpuinfo"));
            }

            return null;
        }

        private static void Try(Action action)
        {
            try
            {
                action();
            }
            catch (Exception)
            {
                // Unknown stays null.
            }
        }
    }
}
