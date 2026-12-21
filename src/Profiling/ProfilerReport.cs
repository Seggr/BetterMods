using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BetterMods.Localization;

namespace BetterMods.Profiling
{
    /// <summary>One side's tick figures for one row, in milliseconds.</summary>
    public sealed class TickSideStats
    {
        /// <summary>Average milliseconds per second over the rolling window.</summary>
        public double AvgMsPerSecond { get; set; }

        /// <summary>Milliseconds since profiling started.</summary>
        public double TotalMs { get; set; }

        public long Calls { get; set; }

        /// <summary>Longest single call, milliseconds.</summary>
        public double MaxMs { get; set; }
    }

    /// <summary>One row of the Ticks view: a group (mod, base game, engine, unknown) on both sides.</summary>
    public sealed class TickRow
    {
        public string Key { get; set; }
        public string Label { get; set; }
        public TickSideStats Client { get; } = new TickSideStats();
        public TickSideStats Server { get; } = new TickSideStats();
    }

    /// <summary>One thread's published data, and which side that thread runs.</summary>
    public sealed class TickThreadData
    {
        public TickThreadData(bool isServer, TickSnapshot snapshot)
        {
            IsServer = isServer;
            Snapshot = snapshot;
        }

        public bool IsServer { get; }
        public TickSnapshot Snapshot { get; }
    }

    /// <summary>One row of the Startup view: a group's startup time per side (dispose excluded).</summary>
    public sealed class StartupModRow
    {
        public string Key { get; set; }
        public string Label { get; set; }
        public double ClientMs { get; set; }
        public double ServerMs { get; set; }
        public double TotalMs => ClientMs + ServerMs;
        public int Failures { get; set; }
    }

    /// <summary>One row of the Systems view: one system's run of one phase on one side.</summary>
    public sealed class StartupDetailRow
    {
        public string Label { get; set; }
        public string SystemType { get; set; }
        public string Phase { get; set; }
        public bool IsServer { get; set; }
        public double Ms { get; set; }
        public bool Failed { get; set; }
    }

    /// <summary>
    /// Pure, test-linkable: everything the performance window shows, computed from plain data -
    /// aggregation across threads, sorting, number formatting and the fixed-width text tables. No game
    /// types; labels come from a caller-supplied lookup.
    /// </summary>
    public static class ProfilerReport
    {
        // ---------------------------------------------------------------- numbers

        /// <summary>Stopwatch ticks to milliseconds; a non-positive rate counts as 1 tick per second.</summary>
        public static double TicksToMs(long ticks, long ticksPerSecond)
        {
            return ticks * 1000.0 / (ticksPerSecond > 0 ? ticksPerSecond : 1);
        }

        /// <summary>
        /// Milliseconds, short: "0" below 0.005, two decimals below 10, one below 1000, none above.
        /// Invariant culture; NaN and negatives read as "0".
        /// </summary>
        public static string Ms(double ms)
        {
            if (double.IsNaN(ms) || ms < 0.005) return "0";
            if (double.IsInfinity(ms)) return "inf";
            if (ms < 10.0) return ms.ToString("0.00", CultureInfo.InvariantCulture);
            if (ms < 1000.0) return ms.ToString("0.0", CultureInfo.InvariantCulture);

            return ms.ToString("0", CultureInfo.InvariantCulture);
        }

        /// <summary>A count, short: as is below 10000, then "12.3k", then "1.23M". Negatives read as "0".</summary>
        public static string Count(long count)
        {
            if (count < 0) return "0";
            if (count < 10000) return count.ToString(CultureInfo.InvariantCulture);
            if (count < 1000000) return (count / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "k";

            return (count / 1000000.0).ToString("0.00", CultureInfo.InvariantCulture) + "M";
        }

        /// <summary>A loader phase as the mod author knows it. <see cref="StartupTimings"/> has the numbers.</summary>
        public static string PhaseLabel(int phase, bool isServer)
        {
            switch (phase)
            {
                case StartupTimings.PhasePre: return "StartPre";
                case StartupTimings.PhaseStart: return "Start";
                case StartupTimings.PhaseAssetsLoaded: return "AssetsLoaded";
                case StartupTimings.PhaseAssetsFinalize: return "AssetsFinalize";
                case StartupTimings.PhaseNormal: return isServer ? "StartServerSide" : "StartClientSide";
                case StartupTimings.PhaseDispose: return "Dispose";
                default: return "phase " + phase.ToString(CultureInfo.InvariantCulture);
            }
        }

        // ---------------------------------------------------------------- ticks

        /// <summary>
        /// One row per group key that saw at least one call on either side, summed over every thread of
        /// a side (max is the larger). <paramref name="keys"/>[i] is group i's key; the window average
        /// is taken at <paramref name="now"/> (a timestamp in the snapshots' units). Sorted by combined
        /// window average, then combined total, then label - all descending except the label.
        /// </summary>
        public static List<TickRow> AggregateTicks(IReadOnlyList<string> keys, IEnumerable<TickThreadData> threads,
            long now, Func<string, string> label)
        {
            List<TickRow> result = new List<TickRow>();
            if (keys == null || threads == null) return result;

            TickRow[] rows = new TickRow[keys.Count];

            foreach (TickThreadData thread in threads)
            {
                TickSnapshot snap = thread?.Snapshot;
                if (snap == null) continue;

                long tps = snap.TicksPerSecond;
                long nowSecond = FloorDiv(now, tps);
                int covered = snap.WindowSecondsCovered(nowSecond);
                int count = Math.Min(keys.Count, snap.GroupCount);

                for (int g = 0; g < count; g++)
                {
                    long calls = snap.Calls(g);
                    if (calls <= 0) continue;

                    TickRow row = rows[g];
                    if (row == null)
                    {
                        string key = keys[g] ?? ProfilerGroupRules.UnknownKey;
                        row = rows[g] = new TickRow { Key = key, Label = label != null ? label(key) : key };
                    }

                    TickSideStats side = thread.IsServer ? row.Server : row.Client;
                    side.AvgMsPerSecond += TicksToMs(snap.WindowTicks(g, nowSecond), tps) / covered;
                    side.TotalMs += TicksToMs(snap.Total(g), tps);
                    side.Calls += calls;
                    side.MaxMs = Math.Max(side.MaxMs, TicksToMs(snap.Max(g), tps));
                }
            }

            foreach (TickRow row in rows)
            {
                if (row != null) result.Add(row);
            }

            result.Sort(CompareTickRows);
            return result;
        }

        private static int CompareTickRows(TickRow a, TickRow b)
        {
            int c = (b.Client.AvgMsPerSecond + b.Server.AvgMsPerSecond).CompareTo(a.Client.AvgMsPerSecond + a.Server.AvgMsPerSecond);
            if (c != 0) return c;

            c = (b.Client.TotalMs + b.Server.TotalMs).CompareTo(a.Client.TotalMs + a.Server.TotalMs);
            if (c != 0) return c;

            return string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase);
        }

        // ---------------------------------------------------------------- startup

        /// <summary>
        /// One row per group (mod; the base game's mods fold into one row, see
        /// <see cref="ProfilerGroupRules.KeyForMod"/>), client and server milliseconds over every phase
        /// except dispose, plus how many runs failed. Sorted by total descending, then label.
        /// </summary>
        public static List<StartupModRow> AggregateStartup(IEnumerable<StartupRecord> records, long ticksPerSecond,
            Func<string, string, string> label)
        {
            Dictionary<string, StartupModRow> byKey = new Dictionary<string, StartupModRow>(StringComparer.Ordinal);
            List<StartupModRow> result = new List<StartupModRow>();
            if (records == null) return result;

            foreach (StartupRecord record in records)
            {
                if (record == null || record.Phase == StartupTimings.PhaseDispose) continue;

                string key = ProfilerGroupRules.KeyForMod(record.ModId, record.CoreMod);
                if (!byKey.TryGetValue(key, out StartupModRow row))
                {
                    row = new StartupModRow { Key = key, Label = label != null ? label(key, record.ModName) : key };
                    byKey[key] = row;
                    result.Add(row);
                }

                double ms = TicksToMs(record.ElapsedTicks, ticksPerSecond);
                if (record.IsServer) row.ServerMs += ms;
                else row.ClientMs += ms;

                if (record.Failed) row.Failures++;
            }

            result.Sort((a, b) =>
            {
                int c = b.TotalMs.CompareTo(a.TotalMs);
                return c != 0 ? c : string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase);
            });

            return result;
        }

        /// <summary>Every record (dispose included) as a row, slowest first, then by label and system.</summary>
        public static List<StartupDetailRow> StartupDetail(IEnumerable<StartupRecord> records, long ticksPerSecond,
            Func<string, string, string> label)
        {
            List<StartupDetailRow> result = new List<StartupDetailRow>();
            if (records == null) return result;

            foreach (StartupRecord record in records)
            {
                if (record == null) continue;

                string key = ProfilerGroupRules.KeyForMod(record.ModId, record.CoreMod);
                // The base game's row names the mod inside it; the detail is about which one.
                string rowLabel = key == ProfilerGroupRules.BaseGameKey && !string.IsNullOrEmpty(record.ModId)
                    ? ProfilerGroupRules.BaseGameLabel + " (" + record.ModId + ")"
                    : label != null ? label(key, record.ModName) : key;

                result.Add(new StartupDetailRow
                {
                    Label = rowLabel,
                    SystemType = record.SystemType,
                    Phase = PhaseLabel(record.Phase, record.IsServer),
                    IsServer = record.IsServer,
                    Ms = TicksToMs(record.ElapsedTicks, ticksPerSecond),
                    Failed = record.Failed
                });
            }

            result.Sort((a, b) =>
            {
                int c = b.Ms.CompareTo(a.Ms);
                if (c != 0) return c;

                c = string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : string.Compare(a.SystemType, b.SystemType, StringComparison.Ordinal);
            });

            return result;
        }

        // ---------------------------------------------------------------- text tables

        /// <summary>Narrowest label column any table uses.</summary>
        public const int MinLabelWidth = 12;

        private const int MsPerSecWidth = 7;
        private const int TotalWidth = 9;
        private const int CallsWidth = 7;
        private const int MaxWidth = 7;

        /// <summary>Width of one side's block in the Ticks table, separator included.</summary>
        public const int TickSideWidth = 3 + MsPerSecWidth + 1 + TotalWidth + 1 + CallsWidth + 1 + MaxWidth;

        /// <summary>
        /// The Ticks view as fixed-width lines (for a monospaced font), at most
        /// <paramref name="totalChars"/> wide unless even the narrowest label column does not fit.
        /// The server block is left out when <paramref name="showServer"/> is false (multiplayer). A side
        /// with no calls shows "-". At most <paramref name="maxRows"/> rows, then a "more" line.
        /// </summary>
        public static string TicksTable(IReadOnlyList<TickRow> rows, int totalChars, bool showServer, int maxRows)
        {
            int blocks = showServer ? 2 : 1;
            int labelWidth = Math.Max(MinLabelWidth, totalChars - blocks * TickSideWidth);

            StringBuilder sb = new StringBuilder();

            sb.Append(Pad("", labelWidth)).Append(BlockTitle("Client"));
            if (showServer) sb.Append(BlockTitle("Server"));
            sb.Append('\n');

            sb.Append(Pad("Mod", labelWidth)).Append(SideHeader());
            if (showServer) sb.Append(SideHeader());
            sb.Append('\n');

            int shown = 0;
            if (rows != null)
            {
                foreach (TickRow row in rows)
                {
                    if (shown >= maxRows) break;
                    shown++;

                    sb.Append(Pad(Fit(row.Label, labelWidth), labelWidth)).Append(SideCells(row.Client));
                    if (showServer) sb.Append(SideCells(row.Server));
                    sb.Append('\n');
                }
            }

            if (shown == 0) sb.Append(Tr.T("(nothing timed yet)")).Append('\n');
            else if (rows.Count > shown) sb.Append(NotShown(rows.Count - shown)).Append('\n');

            return sb.ToString().TrimEnd('\n');
        }

        /// <summary>The Startup view: label, client ms, server ms, total ms, failed runs (blank when none).</summary>
        public static string StartupTable(IReadOnlyList<StartupModRow> rows, int totalChars, int maxRows)
        {
            const int numberWidth = 10;
            const int failWidth = 7;
            int fixedWidth = 3 * (1 + numberWidth) + 1 + failWidth;
            int labelWidth = Math.Max(MinLabelWidth, totalChars - fixedWidth);

            StringBuilder sb = new StringBuilder();
            sb.Append(Pad("Mod", labelWidth))
                .Append(' ').Append(PadLeft("client ms", numberWidth))
                .Append(' ').Append(PadLeft("server ms", numberWidth))
                .Append(' ').Append(PadLeft("total ms", numberWidth))
                .Append(' ').Append(PadLeft("failed", failWidth))
                .Append('\n');

            int shown = 0;
            if (rows != null)
            {
                foreach (StartupModRow row in rows)
                {
                    if (shown >= maxRows) break;
                    shown++;

                    sb.Append(Pad(Fit(row.Label, labelWidth), labelWidth))
                        .Append(' ').Append(PadLeft(row.ClientMs > 0 ? Ms(row.ClientMs) : "-", numberWidth))
                        .Append(' ').Append(PadLeft(row.ServerMs > 0 ? Ms(row.ServerMs) : "-", numberWidth))
                        .Append(' ').Append(PadLeft(Ms(row.TotalMs), numberWidth))
                        .Append(' ').Append(PadLeft(row.Failures > 0 ? row.Failures.ToString(CultureInfo.InvariantCulture) : "", failWidth))
                        .Append('\n');
                }
            }

            if (shown == 0) sb.Append(Tr.T("(no world start recorded)")).Append('\n');
            else if (rows.Count > shown) sb.Append(NotShown(rows.Count - shown)).Append('\n');

            return sb.ToString().TrimEnd('\n');
        }

        /// <summary>
        /// The Systems view: ms, side (C/S), phase, mod, system type. A failed run is marked "!" before
        /// its ms. The system type is cut from the LEFT when too long, so the class name stays readable.
        /// </summary>
        public static string StartupDetailTable(IReadOnlyList<StartupDetailRow> rows, int totalChars, int maxRows)
        {
            const int msWidth = 9;
            const int phaseWidth = 15;
            int modWidth = Math.Max(MinLabelWidth, Math.Min(28, (totalChars - msWidth - phaseWidth - 6) / 3));
            int systemWidth = Math.Max(MinLabelWidth, totalChars - (1 + msWidth + 3 + 1 + phaseWidth + 1 + modWidth + 1));

            StringBuilder sb = new StringBuilder();
            sb.Append(' ').Append(PadLeft("ms", msWidth))
                .Append(" S ")
                .Append(' ').Append(Pad("phase", phaseWidth))
                .Append(' ').Append(Pad("Mod", modWidth))
                .Append(' ').Append("System")
                .Append('\n');

            int shown = 0;
            if (rows != null)
            {
                foreach (StartupDetailRow row in rows)
                {
                    if (shown >= maxRows) break;
                    shown++;

                    sb.Append(row.Failed ? '!' : ' ').Append(PadLeft(Ms(row.Ms), msWidth))
                        .Append(row.IsServer ? " S " : " C ")
                        .Append(' ').Append(Pad(Fit(row.Phase, phaseWidth), phaseWidth))
                        .Append(' ').Append(Pad(Fit(row.Label, modWidth), modWidth))
                        .Append(' ').Append(FitEnd(row.SystemType, systemWidth))
                        .Append('\n');
                }
            }

            if (shown == 0) sb.Append(Tr.T("(no world start recorded)")).Append('\n');
            else if (rows.Count > shown) sb.Append(NotShown(rows.Count - shown)).Append('\n');

            return sb.ToString().TrimEnd('\n');
        }

        /// <summary>Cuts <paramref name="text"/> to <paramref name="width"/> characters, marking a cut with "~" at the end.</summary>
        public static string Fit(string text, int width)
        {
            text = Flatten(text);
            if (width <= 0) return "";
            if (text.Length <= width) return text;

            return width == 1 ? "~" : text.Substring(0, width - 1) + "~";
        }

        /// <summary>Cuts <paramref name="text"/> to <paramref name="width"/> characters keeping its END, marking a cut with "~" at the start.</summary>
        public static string FitEnd(string text, int width)
        {
            text = Flatten(text);
            if (width <= 0) return "";
            if (text.Length <= width) return text;

            return width == 1 ? "~" : "~" + text.Substring(text.Length - (width - 1));
        }

        /// <summary>The line under a cut table. The tables' own headings stay English: fixed columns in a monospaced font.</summary>
        private static string NotShown(int rows)
        {
            // tr: under a table that is cut off; {0} counts its missing rows
            return Tr.N(rows, "({0} more not shown)", "({0} more not shown)");
        }

        private static string BlockTitle(string title)
        {
            // " | " then the title, padded across the block.
            return Pad(" | " + title, TickSideWidth);
        }

        private static string SideHeader()
        {
            return " | " + PadLeft("ms/s", MsPerSecWidth) + " " + PadLeft("total ms", TotalWidth) + " " +
                   PadLeft("calls", CallsWidth) + " " + PadLeft("max ms", MaxWidth);
        }

        private static string SideCells(TickSideStats side)
        {
            if (side == null || side.Calls <= 0)
            {
                return " | " + PadLeft("-", MsPerSecWidth) + " " + PadLeft("-", TotalWidth) + " " +
                       PadLeft("-", CallsWidth) + " " + PadLeft("-", MaxWidth);
            }

            return " | " + PadLeft(Ms(side.AvgMsPerSecond), MsPerSecWidth) + " " + PadLeft(Ms(side.TotalMs), TotalWidth) + " " +
                   PadLeft(Count(side.Calls), CallsWidth) + " " + PadLeft(Ms(side.MaxMs), MaxWidth);
        }

        private static string Pad(string text, int width)
        {
            text ??= "";
            return text.Length >= width ? text : text.PadRight(width);
        }

        private static string PadLeft(string text, int width)
        {
            text ??= "";
            return text.Length >= width ? text : text.PadLeft(width);
        }

        /// <summary>No line breaks or tabs inside a cell: they would break the fixed-width layout.</summary>
        private static string Flatten(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";

            return text.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        }

        private static long FloorDiv(long value, long divisor)
        {
            if (divisor <= 0) divisor = 1;

            long q = value / divisor;
            if (value < 0 && q * divisor != value) q--;

            return q;
        }
    }
}
