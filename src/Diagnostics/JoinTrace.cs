using System;
using System.Collections.Generic;
using System.Text.Json;

namespace BetterMods.Diagnostics
{
    /// <summary>Pure: one mod system's one loader phase, as the <c>TryRunModPhase</c> finalizer saw it.</summary>
    public sealed class PhaseSample
    {
        public PhaseSample(bool server, string modId, string modVersion, string systemType, int phase,
            long startTimestamp, long elapsedTicks, bool failed)
        {
            Server = server;
            ModId = modId;
            ModVersion = modVersion;
            SystemType = systemType;
            Phase = phase;
            StartTimestamp = startTimestamp;
            ElapsedTicks = elapsedTicks < 0 ? 0 : elapsedTicks;
            Failed = failed;
        }

        public bool Server { get; }
        public string ModId { get; }
        public string ModVersion { get; }
        public string SystemType { get; }
        public int Phase { get; }
        public long StartTimestamp { get; }
        public long ElapsedTicks { get; }
        public bool Failed { get; }
    }

    public sealed class PhaseSpan
    {
        public string Sys;
        public string Phase;
        public double StartMs;
        public double Ms;
        public bool Failed;
    }

    public sealed class ModSpan
    {
        public string Id;
        public string Ver;
        public double StartMs;

        /// <summary>SUM of this mod's phase durations on this side (self time, not wall span: phases of all mods interleave).</summary>
        public double Ms;

        public bool Failed;
        public List<PhaseSpan> Phases = new List<PhaseSpan>();
    }

    public sealed class SideSpan
    {
        public string Side;
        public double StartMs;

        /// <summary>Wall span: last phase end minus first phase start on this side.</summary>
        public double Ms;

        public List<ModSpan> Mods = new List<ModSpan>();
    }

    /// <summary><c>join</c>: one world join's trace, join &gt; side &gt; mod &gt; phase. Offsets are ms from the join's first phase start.</summary>
    public sealed class JoinRecord : DiagRecord
    {
        public string World;
        public bool? Sp;

        /// <summary>False when the world was left (or the join failed) before the client finished loading.</summary>
        public bool Complete;

        /// <summary>From the first phase start to the client's LevelFinalize (or the last phase end when incomplete).</summary>
        public double Ms;

        public List<SideSpan> Sides = new List<SideSpan>();

        public override string Type => "join";

        protected override void WriteFields(Utf8JsonWriter w)
        {
            Opt(w, "world", World);
            Opt(w, "sp", Sp);
            w.WriteBoolean("complete", Complete);
            WriteMs(w, "ms", Ms);

            w.WriteStartArray("sides");
            foreach (SideSpan side in Sides)
            {
                w.WriteStartObject();
                w.WriteString("side", side.Side);
                WriteMs(w, "start_ms", side.StartMs);
                WriteMs(w, "ms", side.Ms);

                w.WriteStartArray("mods");
                foreach (ModSpan mod in side.Mods)
                {
                    w.WriteStartObject();
                    w.WriteString("id", mod.Id ?? "");
                    if (mod.Ver != null) w.WriteString("ver", mod.Ver);
                    WriteMs(w, "start_ms", mod.StartMs);
                    WriteMs(w, "ms", mod.Ms);
                    w.WriteBoolean("failed", mod.Failed);

                    w.WriteStartArray("phases");
                    foreach (PhaseSpan phase in mod.Phases)
                    {
                        w.WriteStartObject();
                        w.WriteString("sys", phase.Sys ?? "");
                        w.WriteString("phase", phase.Phase ?? "");
                        WriteMs(w, "start_ms", phase.StartMs);
                        WriteMs(w, "ms", phase.Ms);
                        w.WriteBoolean("failed", phase.Failed);
                        w.WriteEndObject();
                    }

                    w.WriteEndArray();
                    w.WriteEndObject();
                }

                w.WriteEndArray();
                w.WriteEndObject();
            }

            w.WriteEndArray();
        }
    }

    /// <summary>
    /// Pure, test-linkable: groups <see cref="PhaseSample"/>s into a <see cref="JoinRecord"/>'s sides,
    /// mods and phases. Sides, mods and phases are ordered by their first start; the server comes first
    /// on a tie. <see cref="PhaseNames.Dispose"/> samples are ignored (they belong to a world leave).
    /// </summary>
    public static class JoinTraceBuilder
    {
        /// <summary>
        /// Fills <paramref name="record"/>'s sides from <paramref name="samples"/> and returns the first
        /// phase start timestamp (<c>long.MaxValue</c> when there were none). <see cref="JoinRecord.Ms"/>
        /// is set to <paramref name="endTimestamp"/> minus that start, or to the last phase end when
        /// <paramref name="endTimestamp"/> is null.
        /// </summary>
        public static long Build(JoinRecord record, IReadOnlyList<PhaseSample> samples, long ticksPerSecond, long? endTimestamp)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));

            double msPerTick = 1000.0 / (ticksPerSecond > 0 ? ticksPerSecond : 1);

            List<PhaseSample> list = new List<PhaseSample>();
            if (samples != null)
            {
                foreach (PhaseSample sample in samples)
                {
                    if (sample != null && sample.Phase != PhaseNames.Dispose) list.Add(sample);
                }
            }

            if (list.Count == 0)
            {
                record.Ms = 0;
                return long.MaxValue;
            }

            long origin = long.MaxValue;
            long lastEnd = long.MinValue;
            foreach (PhaseSample sample in list)
            {
                origin = Math.Min(origin, sample.StartTimestamp);
                lastEnd = Math.Max(lastEnd, sample.StartTimestamp + sample.ElapsedTicks);
            }

            // Stable order: by start, server first on a tie.
            list.Sort((a, b) =>
            {
                int byStart = a.StartTimestamp.CompareTo(b.StartTimestamp);
                return byStart != 0 ? byStart : b.Server.CompareTo(a.Server);
            });

            Dictionary<bool, SideSpan> sides = new Dictionary<bool, SideSpan>();
            Dictionary<bool, long> sideEnds = new Dictionary<bool, long>();
            Dictionary<string, ModSpan> mods = new Dictionary<string, ModSpan>(StringComparer.OrdinalIgnoreCase);

            foreach (PhaseSample sample in list)
            {
                if (!sides.TryGetValue(sample.Server, out SideSpan side))
                {
                    side = new SideSpan { Side = DiagnosticsFormat.SideName(sample.Server), StartMs = (sample.StartTimestamp - origin) * msPerTick };
                    sides[sample.Server] = side;
                    record.Sides.Add(side);
                    sideEnds[sample.Server] = long.MinValue;
                }

                long end = sample.StartTimestamp + sample.ElapsedTicks;
                if (end > sideEnds[sample.Server]) sideEnds[sample.Server] = end;

                string modKey = (sample.Server ? "s|" : "c|") + (sample.ModId ?? "");
                if (!mods.TryGetValue(modKey, out ModSpan mod))
                {
                    mod = new ModSpan { Id = sample.ModId ?? "", Ver = sample.ModVersion, StartMs = (sample.StartTimestamp - origin) * msPerTick };
                    mods[modKey] = mod;
                    side.Mods.Add(mod);
                }

                double ms = sample.ElapsedTicks * msPerTick;
                mod.Ms += ms;
                if (sample.Failed) mod.Failed = true;

                mod.Phases.Add(new PhaseSpan
                {
                    Sys = sample.SystemType,
                    Phase = PhaseNames.Name(sample.Phase, sample.Server),
                    StartMs = (sample.StartTimestamp - origin) * msPerTick,
                    Ms = ms,
                    Failed = sample.Failed
                });
            }

            foreach (KeyValuePair<bool, SideSpan> entry in sides)
            {
                entry.Value.Ms = (sideEnds[entry.Key] - origin) * msPerTick - entry.Value.StartMs;
            }

            long finish = endTimestamp ?? lastEnd;
            record.Ms = Math.Max(0, (finish - origin) * msPerTick);
            return origin;
        }
    }
}
