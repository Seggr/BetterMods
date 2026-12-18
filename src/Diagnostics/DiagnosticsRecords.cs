using System;
using System.Buffers;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace BetterMods.Diagnostics
{
    /// <summary>
    /// Pure, test-linkable: one line of a diagnostics file. Every line is a JSON object with
    /// <c>type</c> (string) and <c>t</c> (Unix milliseconds, UTC) first; the rest is per type and
    /// documented in <c>docs\DIAGNOSTICS-FORMAT.md</c>. Optional fields are OMITTED when unknown (never
    /// written as null). Records are built on game threads and serialized on the writer thread, so a
    /// record must not be changed after it is queued.
    /// </summary>
    public abstract class DiagRecord
    {
        public long T;

        public abstract string Type { get; }

        public void Write(Utf8JsonWriter w)
        {
            w.WriteStartObject();
            w.WriteString("type", Type);
            w.WriteNumber("t", T);
            WriteFields(w);
            w.WriteEndObject();
        }

        protected abstract void WriteFields(Utf8JsonWriter w);

        // ------------------------------------------------------------ helpers for subclasses

        protected static void Opt(Utf8JsonWriter w, string name, string value)
        {
            if (value != null) w.WriteString(name, value);
        }

        protected static void Opt(Utf8JsonWriter w, string name, long? value)
        {
            if (value.HasValue) w.WriteNumber(name, value.Value);
        }

        protected static void Opt(Utf8JsonWriter w, string name, double? value)
        {
            if (value.HasValue && !double.IsNaN(value.Value) && !double.IsInfinity(value.Value)) w.WriteNumber(name, Round3(value.Value));
        }

        protected static void Opt(Utf8JsonWriter w, string name, bool? value)
        {
            if (value.HasValue) w.WriteBoolean(name, value.Value);
        }

        protected static void WriteMs(Utf8JsonWriter w, string name, double value) => w.WriteNumber(name, Round3(value));

        protected static void WriteHistogram(Utf8JsonWriter w, LatencyHistogram h, string prefix)
        {
            LatencyHistogram hist = h ?? new LatencyHistogram();
            w.WriteNumber(prefix + "n", hist.Count);
            w.WriteNumber(prefix + "sum_us", hist.SumUs);
            w.WriteNumber(prefix + "max_us", hist.MaxUs);
            w.WriteStartArray(prefix + "b");
            foreach (long bucket in hist.Trimmed()) w.WriteNumberValue(bucket);
            w.WriteEndArray();
        }

        public static double Round3(double value) => Math.Round(value, 3, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Pure: turns records into UTF-8 JSON lines (no trailing newline). Reuses one buffer, so one instance
    /// per thread (the writer's). Default escaping: non-ASCII and HTML-sensitive characters come out as
    /// <c>\uXXXX</c>, so a line can be embedded in a <c>&lt;script&gt;</c> block safely.
    /// </summary>
    public sealed class DiagnosticsLineSerializer
    {
        private readonly ArrayBufferWriter<byte> buffer = new ArrayBufferWriter<byte>(4096);
        private readonly Utf8JsonWriter writer;

        public DiagnosticsLineSerializer()
        {
            writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false });
        }

        public ReadOnlyMemory<byte> Serialize(DiagRecord record)
        {
            buffer.Clear();
            writer.Reset(buffer);
            record.Write(writer);
            writer.Flush();
            return buffer.WrittenMemory;
        }

        /// <summary>One record as a string line (tests, rollups).</summary>
        public static string ToLine(DiagRecord record)
        {
            DiagnosticsLineSerializer serializer = new DiagnosticsLineSerializer();
            return Encoding.UTF8.GetString(serializer.Serialize(record).Span);
        }
    }

    // ================================================================ header and session

    /// <summary>The session resource: who and what produced the file. Carried by every header line.</summary>
    public sealed class SessionResource
    {
        public string Session;
        public long SessionStartUnixMs;
        public string GameVersion;
        public string BetterModsVersion;
        public string DotNetVersion;
        public string ProfileId;
        public string ProfileName;
        public int SlowCallMs;
        public int MaxDiskMB;
        public bool RecordHardware;

        public void Write(Utf8JsonWriter w)
        {
            w.WriteStartObject();
            w.WriteString("session", Session ?? "");
            w.WriteNumber("start", SessionStartUnixMs);
            if (GameVersion != null) w.WriteString("game", GameVersion);
            if (BetterModsVersion != null) w.WriteString("bettermods", BetterModsVersion);
            if (DotNetVersion != null) w.WriteString("dotnet", DotNetVersion);
            if (ProfileId != null || ProfileName != null)
            {
                w.WriteStartObject("profile");
                if (ProfileId != null) w.WriteString("id", ProfileId);
                if (ProfileName != null) w.WriteString("name", ProfileName);
                w.WriteEndObject();
            }

            w.WriteStartObject("settings");
            w.WriteNumber("slow_call_ms", SlowCallMs);
            w.WriteNumber("max_disk_mb", MaxDiskMB);
            w.WriteBoolean("record_hardware", RecordHardware);
            w.WriteEndObject();
            w.WriteEndObject();
        }
    }

    /// <summary><c>header</c>: the first line of every file.</summary>
    public sealed class HeaderRecord : DiagRecord
    {
        public const string FileKindSession = "session";
        public const string FileKindRollup = "rollup";

        public string FileKind = FileKindSession;
        public string Session;
        public int Part;
        public SessionResource Resource;

        /// <summary>Rollups: the source session's resource object, copied verbatim (overrides <see cref="Resource"/>).</summary>
        public string RawResourceJson;

        public override string Type => "header";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            w.WriteNumber("format", DiagnosticsFormat.Version);
            w.WriteString("kind", FileKind ?? FileKindSession);
            w.WriteString("session", Session ?? "");
            if (Part > 0) w.WriteNumber("part", Part);

            w.WritePropertyName("resource");
            if (!string.IsNullOrEmpty(RawResourceJson))
            {
                w.WriteRawValue(RawResourceJson, skipInputValidation: false);
            }
            else if (Resource != null)
            {
                Resource.Write(w);
            }
            else
            {
                w.WriteStartObject();
                w.WriteEndObject();
            }
        }
    }

    /// <summary><c>hardware</c>: only when RecordHardware is on. May appear twice (the GPU is known only in a world); the last one wins.</summary>
    public sealed class HardwareRecord : DiagRecord
    {
        public string Os;
        public string Arch;
        public string Cpu;
        public int? Cores;
        public long? RamBytes;
        public string Gpu;

        public override string Type => "hardware";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            Opt(w, "os", Os);
            Opt(w, "arch", Arch);
            Opt(w, "cpu", Cpu);
            Opt(w, "cores", Cores);
            Opt(w, "ram_bytes", RamBytes);
            Opt(w, "gpu", Gpu);
        }
    }

    // ================================================================ tick metrics

    /// <summary><c>tick</c> (a 1-minute row) or <c>tick_hour</c> (a rollup row): one (mod, version, side, kind) histogram.</summary>
    public sealed class TickRecord : DiagRecord
    {
        public bool Hourly;
        public string Mod;
        public string Ver;
        public string Side;
        public string Kind;
        public LatencyHistogram Histogram;

        /// <summary><c>tick_hour</c> only: how many <c>tick</c> rows were merged.</summary>
        public int Rows;

        public override string Type => Hourly ? "tick_hour" : "tick";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            w.WriteString("mod", Mod ?? "");
            Opt(w, "ver", Ver);
            w.WriteString("side", Side ?? DiagnosticsFormat.Client);
            w.WriteString("kind", Kind ?? "");
            if (Hourly) w.WriteNumber("rows", Rows);
            WriteHistogram(w, Histogram, "");
        }
    }

    // ================================================================ slow calls and failures

    /// <summary><c>slow</c>: one call (or several, rate-limited) at or above the slow threshold.</summary>
    public sealed class SlowRecord : DiagRecord
    {
        public string Mod;
        public string Ver;
        public string Side;
        public string Kind;
        public string Handler;
        public double Ms;
        public long Count = 1;

        public override string Type => "slow";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            w.WriteString("mod", Mod ?? "");
            Opt(w, "ver", Ver);
            w.WriteString("side", Side ?? DiagnosticsFormat.Client);
            w.WriteString("kind", Kind ?? "");
            w.WriteString("handler", Handler ?? "");
            WriteMs(w, "ms", Ms);
            w.WriteNumber("count", Count);
        }
    }

    /// <summary><c>fail</c>: an exception seen escaping a timed call; full detail the first time per group, then counts.</summary>
    public sealed class FailRecord : DiagRecord
    {
        public string Mod;
        public string Ver;
        public string Side;
        public string Kind;
        public string Handler;
        public string Ex;
        public string Msg;
        public string Stack;
        public bool First;
        public long Count = 1;

        public override string Type => "fail";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            w.WriteString("mod", Mod ?? "");
            Opt(w, "ver", Ver);
            w.WriteString("side", Side ?? DiagnosticsFormat.Client);
            w.WriteString("kind", Kind ?? "");
            w.WriteString("handler", Handler ?? "");
            w.WriteString("ex", Ex ?? "");
            Opt(w, "msg", Msg);
            Opt(w, "stack", Stack);
            w.WriteBoolean("first", First);
            w.WriteNumber("count", Count);
        }
    }

    // ================================================================ log and http

    /// <summary>
    /// <c>log</c>: one game log line, or identical lines collapsed (<c>LogLimiter</c>): then <see cref="Count"/>
    /// occurrences from <see cref="FirstT"/> to <c>t</c>.
    /// </summary>
    public sealed class LogRecord : DiagRecord
    {
        public string Src;
        public string Lvl;
        public string Msg;
        public bool Trunc;

        /// <summary>Occurrences this line stands for; written only when above 1.</summary>
        public long Count = 1;

        /// <summary>Unix ms of the first of those occurrences (<c>t</c> is the last); written only with <see cref="Count"/> above 1.</summary>
        public long FirstT;

        public override string Type => "log";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            w.WriteString("src", Src ?? DiagnosticsFormat.Client);
            w.WriteString("lvl", Lvl ?? "");
            w.WriteString("msg", Msg ?? "");
            if (Trunc) w.WriteBoolean("trunc", true);
            if (Count > 1)
            {
                w.WriteNumber("count", Count);
                w.WriteNumber("first_t", FirstT);
            }
        }
    }

    /// <summary><c>http</c>: one of BetterMods' own mod DB requests.</summary>
    public sealed class HttpRecord : DiagRecord
    {
        public string Method;
        public string Host;
        public string Path;
        public int? Status;
        public double Ms;
        public bool Ok;
        public string Err;

        public override string Type => "http";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            w.WriteString("method", Method ?? "GET");
            w.WriteString("host", Host ?? "");
            w.WriteString("path", Path ?? "");
            Opt(w, "status", Status);
            WriteMs(w, "ms", Ms);
            w.WriteBoolean("ok", Ok);
            Opt(w, "err", Err);
        }
    }

    // ================================================================ performance

    /// <summary><c>perf</c>: process counters, sampled on the writer thread about every 60 s.</summary>
    public sealed class PerfRecord : DiagRecord
    {
        public long DurMs;
        public double? CpuPct;
        public long WsBytes;
        public long GcHeapBytes;
        public long Gc0;
        public long Gc1;
        public long Gc2;
        public double GcPauseMs;
        public int TpThreads;
        public long TpPending;
        public long QDropped;
        public long LogDropped;
        public long RateDropped;

        /// <summary>Process CPU time (all threads, user + kernel) during the interval, ms; null when unknown.</summary>
        public double? CpuMs;

        /// <summary>Bytes allocated on the managed heap during the interval (all threads); null when unknown.</summary>
        public long? AllocBytes;

        /// <summary>
        /// <see cref="LogDropped"/> by <c>EnumLogType</c> value (<c>LogLimiter.TakeDropped</c>: index 0..11,
        /// 12 = other); written as <c>log_dropped_lvl</c> with level names, non-zero entries only; null = none.
        /// </summary>
        public long[] LogDroppedByLevel;

        /// <summary>Log occurrences folded into a later line's <c>count</c> during the interval (not lost).</summary>
        public long LogFolded;

        public override string Type => "perf";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            w.WriteNumber("dur", DurMs);
            Opt(w, "cpu_pct", CpuPct);
            Opt(w, "cpu_ms", CpuMs);
            w.WriteNumber("ws_bytes", WsBytes);
            w.WriteNumber("gc_heap_bytes", GcHeapBytes);
            Opt(w, "alloc_bytes", AllocBytes);
            w.WriteNumber("gc0", Gc0);
            w.WriteNumber("gc1", Gc1);
            w.WriteNumber("gc2", Gc2);
            WriteMs(w, "gc_pause_ms", GcPauseMs);
            w.WriteNumber("tp_threads", TpThreads);
            w.WriteNumber("tp_pending", TpPending);
            w.WriteNumber("q_dropped", QDropped);
            w.WriteNumber("log_dropped", LogDropped);

            if (LogDroppedByLevel != null)
            {
                bool open = false;
                for (int level = 0; level < LogDroppedByLevel.Length; level++)
                {
                    if (LogDroppedByLevel[level] <= 0) continue;
                    if (!open)
                    {
                        w.WriteStartObject("log_dropped_lvl");
                        open = true;
                    }

                    w.WriteNumber(level < DiagnosticsFormat.LogLevelCount ? DiagnosticsRules.LogLevelName(level) : "other", LogDroppedByLevel[level]);
                }

                if (open) w.WriteEndObject();
            }

            w.WriteNumber("log_folded", LogFolded);
            w.WriteNumber("rate_dropped", RateDropped);
        }
    }

    /// <summary><c>client_perf</c>: frames and world size on the client main thread, about every 60 s in a world.</summary>
    public sealed class ClientPerfRecord : DiagRecord
    {
        public long DurMs;
        public long Frames;
        public double FrameMaxMs;
        public LatencyHistogram FrameHistogram;
        public int? Chunks;
        public int? Entities;

        /// <summary>Frame time (ms) during the window in which the game was paused (singleplayer escape menu, lost focus); null when unknown.</summary>
        public long? PausedMs;

        public override string Type => "client_perf";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            w.WriteNumber("dur", DurMs);
            w.WriteNumber("frames", Frames);
            WriteMs(w, "fps", DurMs > 0 ? Frames * 1000.0 / DurMs : 0);
            WriteMs(w, "frame_avg_ms", FrameHistogram != null && FrameHistogram.Count > 0 ? FrameHistogram.SumUs / 1000.0 / FrameHistogram.Count : 0);
            WriteMs(w, "frame_max_ms", FrameMaxMs);
            WriteHistogram(w, FrameHistogram, "frame_");
            Opt(w, "chunks", Chunks);
            Opt(w, "entities", Entities);
            Opt(w, "paused_ms", PausedMs);
        }
    }

    /// <summary><c>server_perf</c>: the singleplayer server's world size, on its own thread, about every 60 s.</summary>
    public sealed class ServerPerfRecord : DiagRecord
    {
        public int? Chunks;
        public int? Entities;

        public override string Type => "server_perf";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            Opt(w, "chunks", Chunks);
            Opt(w, "entities", Entities);
        }
    }

    // ================================================================ events

    /// <summary>A mod as listed in a <c>world_join</c> event.</summary>
    public sealed class ModEntry
    {
        public string Id;
        public string Ver;

        /// <summary><c>client</c>, <c>server</c> or <c>both</c>.</summary>
        public string Side;
    }

    /// <summary>A profile reference (id + display name).</summary>
    public sealed class ProfileRef
    {
        public string Id;
        public string Name;

        public void Write(Utf8JsonWriter w, string property)
        {
            w.WriteStartObject(property);
            if (Id != null) w.WriteString("id", Id);
            if (Name != null) w.WriteString("name", Name);
            w.WriteEndObject();
        }
    }

    /// <summary><c>event</c>: a custom event. <see cref="Name"/> decides which optional fields are present.</summary>
    public sealed class EventRecord : DiagRecord
    {
        public const string SessionStart = "session_start";
        public const string SessionEnd = "session_end";
        public const string WorldJoin = "world_join";
        public const string WorldLeave = "world_leave";
        public const string ProfileSwitch = "profile_switch";
        public const string ModEnabled = "mod_enabled";
        public const string ModDisabled = "mod_disabled";
        public const string ModVersionChanged = "mod_version_changed";
        public const string Crash = "crash";

        public string Name;

        public string World;
        public bool? Sp;
        public double? JoinMs;
        public ProfileRef Profile;
        public List<ModEntry> Mods;

        public ProfileRef FromProfile;
        public ProfileRef ToProfile;

        public string ModId;
        public string Ver;
        public string FromVer;
        public string ToVer;

        public string Reason;
        public long? Dropped;
        public string Ex;
        public string Msg;
        public string Stack;

        public override string Type => "event";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            w.WriteString("name", Name ?? "");
            Opt(w, "world", World);
            Opt(w, "sp", Sp);
            Opt(w, "join_ms", JoinMs);
            Profile?.Write(w, "profile");
            FromProfile?.Write(w, "from");
            ToProfile?.Write(w, "to");
            Opt(w, "mod", ModId);
            Opt(w, "ver", Ver);
            Opt(w, "from_ver", FromVer);
            Opt(w, "to_ver", ToVer);
            Opt(w, "reason", Reason);
            Opt(w, "dropped", Dropped);
            Opt(w, "ex", Ex);
            Opt(w, "msg", Msg);
            Opt(w, "stack", Stack);

            if (Mods != null)
            {
                w.WriteStartArray("mods");
                foreach (ModEntry mod in Mods)
                {
                    if (mod == null) continue;
                    w.WriteStartObject();
                    w.WriteString("id", mod.Id ?? "");
                    if (mod.Ver != null) w.WriteString("ver", mod.Ver);
                    w.WriteString("side", mod.Side ?? DiagnosticsFormat.Client);
                    w.WriteEndObject();
                }

                w.WriteEndArray();
            }
        }
    }

    // ================================================================ hourly rollups of perf

    /// <summary><c>perf_hour</c>: <see cref="PerfRecord"/>s of one UTC hour merged.</summary>
    public sealed class PerfHourRecord : DiagRecord
    {
        public int Samples;
        public int CpuSamples;
        public double CpuPctSum;
        public double CpuPctMax;
        public long WsBytesMax;
        public long GcHeapBytesMax;
        public long Gc0;
        public long Gc1;
        public long Gc2;
        public double GcPauseMs;
        public long TpPendingMax;
        public long QDropped;
        public long LogDropped;
        public long RateDropped;

        /// <summary>Sums over the samples that had the field; null when none had it (files of older builds).</summary>
        public double? CpuMs;
        public long? AllocBytes;

        public override string Type => "perf_hour";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            w.WriteNumber("samples", Samples);
            if (CpuSamples > 0)
            {
                WriteMs(w, "cpu_pct_avg", CpuPctSum / CpuSamples);
                WriteMs(w, "cpu_pct_max", CpuPctMax);
            }

            w.WriteNumber("ws_bytes_max", WsBytesMax);
            w.WriteNumber("gc_heap_bytes_max", GcHeapBytesMax);
            w.WriteNumber("gc0", Gc0);
            w.WriteNumber("gc1", Gc1);
            w.WriteNumber("gc2", Gc2);
            WriteMs(w, "gc_pause_ms", GcPauseMs);
            w.WriteNumber("tp_pending_max", TpPendingMax);
            w.WriteNumber("q_dropped", QDropped);
            w.WriteNumber("log_dropped", LogDropped);
            w.WriteNumber("rate_dropped", RateDropped);
            Opt(w, "cpu_ms", CpuMs);
            Opt(w, "alloc_bytes", AllocBytes);
        }
    }

    /// <summary><c>client_perf_hour</c>: <see cref="ClientPerfRecord"/>s of one UTC hour merged.</summary>
    public sealed class ClientPerfHourRecord : DiagRecord
    {
        public int Samples;
        public long DurMs;
        public long Frames;
        public double FrameMaxMs;
        public LatencyHistogram FrameHistogram = new LatencyHistogram();
        public int? ChunksMax;
        public int? EntitiesMax;

        /// <summary>Sum over the samples that had <c>paused_ms</c>; null when none had it.</summary>
        public long? PausedMs;

        public override string Type => "client_perf_hour";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            w.WriteNumber("samples", Samples);
            w.WriteNumber("dur", DurMs);
            w.WriteNumber("frames", Frames);
            WriteMs(w, "fps", DurMs > 0 ? Frames * 1000.0 / DurMs : 0);
            WriteMs(w, "frame_max_ms", FrameMaxMs);
            WriteHistogram(w, FrameHistogram, "frame_");
            Opt(w, "chunks_max", ChunksMax);
            Opt(w, "entities_max", EntitiesMax);
            Opt(w, "paused_ms", PausedMs);
        }
    }

    /// <summary><c>server_perf_hour</c>: <see cref="ServerPerfRecord"/>s of one UTC hour merged.</summary>
    public sealed class ServerPerfHourRecord : DiagRecord
    {
        public int Samples;
        public int? ChunksMax;
        public int? EntitiesMax;

        public override string Type => "server_perf_hour";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            w.WriteNumber("samples", Samples);
            Opt(w, "chunks_max", ChunksMax);
            Opt(w, "entities_max", EntitiesMax);
        }
    }
}
