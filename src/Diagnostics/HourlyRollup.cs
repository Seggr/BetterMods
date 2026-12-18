using System;
using System.Collections.Generic;
using System.Text.Json;

namespace BetterMods.Diagnostics
{
    /// <summary>
    /// Pure, test-linkable: one session's hourly rollup, fed the session's lines in file order.
    /// <list type="bullet">
    /// <item><c>tick</c> rows merge into <c>tick_hour</c> per (UTC hour, mod, ver, side, kind): counts, sums
    /// and buckets add, max takes the larger, <c>rows</c> counts the merged rows.</item>
    /// <item><c>perf</c>, <c>client_perf</c>, <c>server_perf</c> merge into <c>perf_hour</c>,
    /// <c>client_perf_hour</c>, <c>server_perf_hour</c> per UTC hour of their <c>t</c>.</item>
    /// <item><c>join</c>, <c>event</c> and <c>hardware</c> lines are copied verbatim (they are small and
    /// are what a year of history needs).</item>
    /// <item>Everything else (<c>slow</c>, <c>fail</c>, <c>log</c>, <c>http</c>), unknown types and unreadable
    /// lines (a truncated last line after a crash) are skipped.</item>
    /// </list>
    /// Output order: header, verbatim lines in input order, then hourly rows by hour (ticks by mod, side,
    /// kind). Never throws for bad input.
    /// </summary>
    public sealed class HourlyRollup
    {
        private readonly Dictionary<string, TickRecord> ticks = new Dictionary<string, TickRecord>(StringComparer.Ordinal);
        private readonly SortedDictionary<long, PerfHourRecord> perf = new SortedDictionary<long, PerfHourRecord>();
        private readonly SortedDictionary<long, ClientPerfHourRecord> clientPerf = new SortedDictionary<long, ClientPerfHourRecord>();
        private readonly SortedDictionary<long, ServerPerfHourRecord> serverPerf = new SortedDictionary<long, ServerPerfHourRecord>();
        private readonly List<string> verbatim = new List<string>();

        /// <summary>The first header's <c>resource</c> object as raw JSON, or null when no header was read.</summary>
        public string ResourceJson { get; private set; }

        public int LinesRead { get; private set; }
        public int LinesSkipped { get; private set; }

        public void AddLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            LinesRead++;

            try
            {
                using JsonDocument document = JsonDocument.Parse(line);
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out JsonElement typeElement) || typeElement.ValueKind != JsonValueKind.String)
                {
                    LinesSkipped++;
                    return;
                }

                long t = Long(root, "t");
                switch (typeElement.GetString())
                {
                    case "header":
                        if (ResourceJson == null && root.TryGetProperty("resource", out JsonElement resource) && resource.ValueKind == JsonValueKind.Object)
                        {
                            ResourceJson = resource.GetRawText();
                        }

                        break;
                    case "join":
                    case "event":
                    case "hardware":
                        verbatim.Add(line.Trim());
                        break;
                    case "tick":
                        AddTick(root, t);
                        break;
                    case "perf":
                        AddPerf(root, t);
                        break;
                    case "client_perf":
                        AddClientPerf(root, t);
                        break;
                    case "server_perf":
                        AddServerPerf(root, t);
                        break;
                    default:
                        LinesSkipped++;
                        break;
                }
            }
            catch (Exception)
            {
                LinesSkipped++;
            }
        }

        /// <summary>The rollup file's lines (header first). <paramref name="createdUnixMs"/> stamps the header.</summary>
        public List<string> Build(string sessionId, long createdUnixMs)
        {
            List<string> lines = new List<string>();
            DiagnosticsLineSerializer serializer = new DiagnosticsLineSerializer();

            lines.Add(Line(serializer, new HeaderRecord
            {
                T = createdUnixMs,
                FileKind = HeaderRecord.FileKindRollup,
                Session = sessionId,
                RawResourceJson = ResourceJson
            }));

            lines.AddRange(verbatim);

            List<TickRecord> tickRows = new List<TickRecord>(ticks.Values);
            tickRows.Sort((a, b) =>
            {
                int c = a.T.CompareTo(b.T);
                if (c == 0) c = string.CompareOrdinal(a.Mod, b.Mod);
                if (c == 0) c = string.CompareOrdinal(a.Side, b.Side);
                if (c == 0) c = string.CompareOrdinal(a.Kind, b.Kind);
                if (c == 0) c = string.CompareOrdinal(a.Ver ?? "", b.Ver ?? "");
                return c;
            });

            foreach (TickRecord row in tickRows) lines.Add(Line(serializer, row));
            foreach (PerfHourRecord row in perf.Values) lines.Add(Line(serializer, row));
            foreach (ClientPerfHourRecord row in clientPerf.Values) lines.Add(Line(serializer, row));
            foreach (ServerPerfHourRecord row in serverPerf.Values) lines.Add(Line(serializer, row));

            return lines;
        }

        private static string Line(DiagnosticsLineSerializer serializer, DiagRecord record)
        {
            return System.Text.Encoding.UTF8.GetString(serializer.Serialize(record).Span);
        }

        private static long HourOf(long t) => TickMinuteAggregator.FloorTo(t, DiagnosticsFormat.HourMs);

        private void AddTick(JsonElement root, long t)
        {
            long hour = HourOf(t);
            string mod = Str(root, "mod") ?? "";
            string ver = Str(root, "ver");
            string side = Str(root, "side") ?? DiagnosticsFormat.Client;
            string kind = Str(root, "kind") ?? "";

            string key = hour + "|" + mod + "|" + (ver ?? "\u0001") + "|" + side + "|" + kind;
            if (!ticks.TryGetValue(key, out TickRecord row))
            {
                row = new TickRecord { T = hour, Hourly = true, Mod = mod, Ver = ver, Side = side, Kind = kind, Histogram = new LatencyHistogram() };
                ticks[key] = row;
            }

            row.Rows++;
            row.Histogram.MergeRaw(Long(root, "n"), Long(root, "sum_us"), Long(root, "max_us"), Buckets(root, "b"));
        }

        private void AddPerf(JsonElement root, long t)
        {
            long hour = HourOf(t);
            if (!perf.TryGetValue(hour, out PerfHourRecord row))
            {
                row = new PerfHourRecord { T = hour };
                perf[hour] = row;
            }

            row.Samples++;
            if (root.TryGetProperty("cpu_pct", out JsonElement cpu) && cpu.ValueKind == JsonValueKind.Number)
            {
                double value = cpu.GetDouble();
                row.CpuSamples++;
                row.CpuPctSum += value;
                if (value > row.CpuPctMax) row.CpuPctMax = value;
            }

            row.WsBytesMax = Math.Max(row.WsBytesMax, Long(root, "ws_bytes"));
            row.GcHeapBytesMax = Math.Max(row.GcHeapBytesMax, Long(root, "gc_heap_bytes"));
            row.Gc0 += Long(root, "gc0");
            row.Gc1 += Long(root, "gc1");
            row.Gc2 += Long(root, "gc2");
            row.GcPauseMs += Double(root, "gc_pause_ms");
            row.TpPendingMax = Math.Max(row.TpPendingMax, Long(root, "tp_pending"));
            row.QDropped += Long(root, "q_dropped");
            row.LogDropped += Long(root, "log_dropped");
            row.RateDropped += Long(root, "rate_dropped");

            // Fields added later: summed only over the samples that have them, absent when none did.
            if (Has(root, "cpu_ms")) row.CpuMs = (row.CpuMs ?? 0) + Double(root, "cpu_ms");
            if (Has(root, "alloc_bytes")) row.AllocBytes = (row.AllocBytes ?? 0) + Long(root, "alloc_bytes");
        }

        private static bool Has(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number;
        }

        private void AddClientPerf(JsonElement root, long t)
        {
            long hour = HourOf(t);
            if (!clientPerf.TryGetValue(hour, out ClientPerfHourRecord row))
            {
                row = new ClientPerfHourRecord { T = hour };
                clientPerf[hour] = row;
            }

            row.Samples++;
            row.DurMs += Long(root, "dur");
            row.Frames += Long(root, "frames");
            row.FrameMaxMs = Math.Max(row.FrameMaxMs, Double(root, "frame_max_ms"));
            row.FrameHistogram.MergeRaw(Long(root, "frame_n"), Long(root, "frame_sum_us"), Long(root, "frame_max_us"), Buckets(root, "frame_b"));
            row.ChunksMax = Max(row.ChunksMax, OptInt(root, "chunks"));
            row.EntitiesMax = Max(row.EntitiesMax, OptInt(root, "entities"));
            if (Has(root, "paused_ms")) row.PausedMs = (row.PausedMs ?? 0) + Long(root, "paused_ms");
        }

        private void AddServerPerf(JsonElement root, long t)
        {
            long hour = HourOf(t);
            if (!serverPerf.TryGetValue(hour, out ServerPerfHourRecord row))
            {
                row = new ServerPerfHourRecord { T = hour };
                serverPerf[hour] = row;
            }

            row.Samples++;
            row.ChunksMax = Max(row.ChunksMax, OptInt(root, "chunks"));
            row.EntitiesMax = Max(row.EntitiesMax, OptInt(root, "entities"));
        }

        private static int? Max(int? a, int? b)
        {
            if (!a.HasValue) return b;
            if (!b.HasValue) return a;
            return Math.Max(a.Value, b.Value);
        }

        private static string Str(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        private static long Long(JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Number) return 0;
            if (value.TryGetInt64(out long whole)) return whole;
            return (long)value.GetDouble();
        }

        private static double Double(JsonElement root, string name)
        {
            return root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;
        }

        private static int? OptInt(JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Number) return null;
            return value.TryGetInt32(out int number) ? number : (int?)null;
        }

        private static long[] Buckets(JsonElement root, string name)
        {
            if (!root.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Array) return null;

            List<long> result = new List<long>();
            foreach (JsonElement item in value.EnumerateArray())
            {
                result.Add(item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out long n) ? n : 0);
            }

            return result.ToArray();
        }
    }
}
