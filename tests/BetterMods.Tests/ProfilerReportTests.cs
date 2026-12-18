using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Profiling;
using Xunit;

namespace BetterMods.Tests
{
    public class ProfilerReportTests
    {
        /// <summary>1000 ticks per second: one tick is one millisecond.</summary>
        private const long Tps = 1000;

        private static string[] Lines(string text) => text.Split('\n');

        // ---------------------------------------------------------------- numbers

        [Fact]
        public void TicksToMs_Converts()
        {
            Assert.Equal(1000.0, ProfilerReport.TicksToMs(1000, 1000), 9);
            Assert.Equal(1.5, ProfilerReport.TicksToMs(15000, 10_000_000), 9);
            Assert.Equal(0.0, ProfilerReport.TicksToMs(0, 1000), 9);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-10)]
        public void TicksToMs_NonPositiveRate_IsOneTickPerSecond(long tps)
        {
            Assert.Equal(5000.0, ProfilerReport.TicksToMs(5, tps), 9);
        }

        [Theory]
        [InlineData(0.0, "0")]
        [InlineData(0.004, "0")]
        [InlineData(-3.0, "0")]
        [InlineData(double.NaN, "0")]
        [InlineData(double.NegativeInfinity, "0")]
        [InlineData(double.PositiveInfinity, "inf")]
        [InlineData(0.006, "0.01")]
        [InlineData(1.234, "1.23")]
        [InlineData(9.99, "9.99")]
        [InlineData(10.0, "10.0")]
        [InlineData(12.34, "12.3")]
        [InlineData(999.9, "999.9")]
        [InlineData(1000.0, "1000")]
        [InlineData(1234.6, "1235")]
        [InlineData(123456.0, "123456")]
        public void Ms_Thresholds(double ms, string expected)
        {
            Assert.Equal(expected, ProfilerReport.Ms(ms));
        }

        [Theory]
        [InlineData(-1L, "0")]
        [InlineData(0L, "0")]
        [InlineData(9999L, "9999")]
        [InlineData(10000L, "10.0k")]
        [InlineData(12345L, "12.3k")]
        [InlineData(999900L, "999.9k")]
        [InlineData(1000000L, "1.00M")]
        [InlineData(1234567L, "1.23M")]
        public void Count_Thresholds(long count, string expected)
        {
            Assert.Equal(expected, ProfilerReport.Count(count));
        }

        [Theory]
        [InlineData(StartupTimings.PhasePre, false, "StartPre")]
        [InlineData(StartupTimings.PhaseStart, true, "Start")]
        [InlineData(StartupTimings.PhaseAssetsLoaded, false, "AssetsLoaded")]
        [InlineData(StartupTimings.PhaseAssetsFinalize, true, "AssetsFinalize")]
        [InlineData(StartupTimings.PhaseNormal, false, "StartClientSide")]
        [InlineData(StartupTimings.PhaseNormal, true, "StartServerSide")]
        [InlineData(StartupTimings.PhaseDispose, false, "Dispose")]
        [InlineData(9, false, "phase 9")]
        [InlineData(-1, true, "phase -1")]
        public void PhaseLabel_PerPhase(int phase, bool server, string expected)
        {
            Assert.Equal(expected, ProfilerReport.PhaseLabel(phase, server));
        }

        // ---------------------------------------------------------------- ticks

        private static TickThreadData Thread(bool server, Action<TickAccumulator> fill)
        {
            TickAccumulator acc = new TickAccumulator(Tps);
            fill(acc);
            return new TickThreadData(server, acc.Snapshot());
        }

        [Fact]
        public void AggregateTicks_SumsThreadsPerSide_MaxIsLarger_SortedByWindowAverage()
        {
            string[] keys = { "alpha", "beta", "gamma", "delta" };

            TickThreadData clientA = Thread(false, a =>
            {
                a.Record(0, 100, 0);
                a.Record(0, 40, 1000);
                a.Record(1, 10, 1000);
                a.Advance(2000);
            });
            TickThreadData clientB = Thread(false, a =>
            {
                a.Record(0, 60, 0);
                a.Advance(1000);
            });
            TickThreadData server = Thread(true, a =>
            {
                a.Record(1, 500, 0);
                a.Record(2, 0, 0);
                a.Record(4, 999, 0); // beyond the key list: ignored
                a.Advance(2000);
            });

            List<TickRow> rows = ProfilerReport.AggregateTicks(keys, new[] { clientA, null, clientB, server, new TickThreadData(false, null) },
                2000, k => "L:" + k);

            Assert.Equal(new[] { "beta", "alpha", "gamma" }, rows.Select(r => r.Key));
            Assert.Equal("L:beta", rows[0].Label);

            TickRow alpha = rows[1];
            Assert.Equal(100.0, alpha.Client.AvgMsPerSecond, 9); // 140 / 2 s + 60 / 2 s
            Assert.Equal(200.0, alpha.Client.TotalMs, 9);
            Assert.Equal(3, alpha.Client.Calls);
            Assert.Equal(100.0, alpha.Client.MaxMs, 9);
            Assert.Equal(0, alpha.Server.Calls);
            Assert.Equal(0.0, alpha.Server.TotalMs, 9);

            TickRow beta = rows[0];
            Assert.Equal(5.0, beta.Client.AvgMsPerSecond, 9);
            Assert.Equal(1, beta.Client.Calls);
            Assert.Equal(250.0, beta.Server.AvgMsPerSecond, 9);
            Assert.Equal(500.0, beta.Server.TotalMs, 9);
            Assert.Equal(500.0, beta.Server.MaxMs, 9);

            TickRow gamma = rows[2];
            Assert.Equal(1, gamma.Server.Calls);
            Assert.Equal(0.0, gamma.Server.TotalMs, 9);
        }

        [Fact]
        public void AggregateTicks_Ties_ByTotalThenLabelIgnoringCase()
        {
            string[] keys = { "x", "y", "z" };
            Dictionary<string, string> labels = new Dictionary<string, string> { { "x", "Xray" }, { "y", "bravo" }, { "z", "Alpha" } };

            // Everything in the second in progress: every window average is zero.
            TickThreadData t = Thread(false, a =>
            {
                a.Record(0, 50, 0);
                a.Record(1, 80, 0);
                a.Record(2, 80, 0);
            });

            List<TickRow> rows = ProfilerReport.AggregateTicks(keys, new[] { t }, 0, k => labels[k]);

            Assert.Equal(new[] { "Alpha", "bravo", "Xray" }, rows.Select(r => r.Label));
            Assert.All(rows, r => Assert.Equal(0.0, r.Client.AvgMsPerSecond, 9));
        }

        [Fact]
        public void AggregateTicks_NullKeyIsUnknown_NullLabelFuncUsesKey()
        {
            TickThreadData t = Thread(true, a => a.Record(0, 5, 0));

            List<TickRow> rows = ProfilerReport.AggregateTicks(new string[] { null }, new[] { t }, 0, null);

            TickRow row = Assert.Single(rows);
            Assert.Equal(ProfilerGroupRules.UnknownKey, row.Key);
            Assert.Equal(ProfilerGroupRules.UnknownKey, row.Label);
        }

        [Fact]
        public void AggregateTicks_NullInputs_Empty()
        {
            TickThreadData t = Thread(false, a => a.Record(0, 5, 0));

            Assert.Empty(ProfilerReport.AggregateTicks(null, new[] { t }, 0, k => k));
            Assert.Empty(ProfilerReport.AggregateTicks(new[] { "a" }, null, 0, k => k));
            Assert.Empty(ProfilerReport.AggregateTicks(new[] { "a" }, new TickThreadData[0], 0, k => k));
        }

        [Fact]
        public void AggregateTicks_YoungSession_AveragesOverCoveredSeconds()
        {
            // Started at second 5; at second 7 two seconds are covered, not ten.
            TickThreadData t = Thread(false, a =>
            {
                a.Record(0, 300, 5000);
                a.Record(0, 100, 6000);
                a.Advance(7000);
            });

            TickRow row = Assert.Single(ProfilerReport.AggregateTicks(new[] { "a" }, new[] { t }, 7500, k => k));
            Assert.Equal(200.0, row.Client.AvgMsPerSecond, 9);
        }

        // ---------------------------------------------------------------- startup

        private static StartupRecord S(bool server, string modId, int phase, long ticks, bool failed = false,
            bool core = false, string name = null, string system = "Sys")
        {
            return new StartupRecord(server, server ? "server" : "client", modId, name, core, system, phase, ticks, failed);
        }

        private static readonly Func<string, string, string> Label = ProfilerGroupRules.Label;

        [Fact]
        public void AggregateStartup_FoldsBaseGame_ExcludesDispose_CountsFailures_Sorted()
        {
            StartupRecord[] records =
            {
                S(false, "mymod", StartupTimings.PhasePre, 100, name: "My Mod"),
                S(true, "MyMod", StartupTimings.PhaseNormal, 50, failed: true, name: "My Mod"),
                S(false, "mymod", StartupTimings.PhaseDispose, 1000, failed: true, name: "My Mod"),
                S(false, "game", StartupTimings.PhaseStart, 30),
                S(true, "Survival", StartupTimings.PhaseAssetsLoaded, 20),
                S(false, "corething", StartupTimings.PhasePre, 5, core: true),
                S(false, "other", StartupTimings.PhasePre, 200),
                S(false, "onlydispose", StartupTimings.PhaseDispose, 9999),
                null
            };

            List<StartupModRow> rows = ProfilerReport.AggregateStartup(records, Tps, Label);

            Assert.Equal(new[] { "other", "mymod", ProfilerGroupRules.BaseGameKey }, rows.Select(r => r.Key));

            StartupModRow mine = rows[1];
            Assert.Equal("My Mod (mymod)", mine.Label);
            Assert.Equal(100.0, mine.ClientMs, 9);
            Assert.Equal(50.0, mine.ServerMs, 9);
            Assert.Equal(150.0, mine.TotalMs, 9);
            Assert.Equal(1, mine.Failures); // the failed dispose does not count

            StartupModRow baseGame = rows[2];
            Assert.Equal(ProfilerGroupRules.BaseGameLabel, baseGame.Label);
            Assert.Equal(35.0, baseGame.ClientMs, 9);
            Assert.Equal(20.0, baseGame.ServerMs, 9);
            Assert.Equal(0, baseGame.Failures);

            Assert.Equal(0, rows[0].Failures);
        }

        [Fact]
        public void AggregateStartup_TieOnTotal_ByLabel_NullLabelFuncUsesKey()
        {
            StartupRecord[] records =
            {
                S(false, "zeta", StartupTimings.PhasePre, 10),
                S(true, "Alpha", StartupTimings.PhasePre, 10),
                S(false, "beta", StartupTimings.PhasePre, 10)
            };

            List<StartupModRow> rows = ProfilerReport.AggregateStartup(records, Tps, null);
            Assert.Equal(new[] { "alpha", "beta", "zeta" }, rows.Select(r => r.Label));
        }

        [Fact]
        public void AggregateStartup_NullRecords_Empty()
        {
            Assert.Empty(ProfilerReport.AggregateStartup(null, Tps, Label));
            Assert.Empty(ProfilerReport.StartupDetail(null, Tps, Label));
        }

        [Fact]
        public void StartupDetail_EveryRecordIncludingDispose_BaseGameNamesTheMod_Sorted()
        {
            StartupRecord[] records =
            {
                S(false, "mymod", StartupTimings.PhasePre, 100, name: "My Mod", system: "B.Sys"),
                S(true, "mymod", StartupTimings.PhaseNormal, 100, failed: true, name: "My Mod", system: "A.Sys"),
                S(false, "mymod", StartupTimings.PhaseDispose, 500, name: "My Mod", system: "C.Sys"),
                S(true, "Survival", StartupTimings.PhaseAssetsLoaded, 20, system: "Vintagestory.GameContent.X"),
                S(false, "corething", StartupTimings.PhaseNormal, 20, core: true, system: "Core"),
                null
            };

            List<StartupDetailRow> rows = ProfilerReport.StartupDetail(records, Tps, Label);

            Assert.Equal(5, rows.Count);

            Assert.Equal("C.Sys", rows[0].SystemType);
            Assert.Equal("Dispose", rows[0].Phase);
            Assert.Equal(500.0, rows[0].Ms, 9);

            // Same ms and label: by system type, ordinal.
            Assert.Equal("A.Sys", rows[1].SystemType);
            Assert.Equal("StartServerSide", rows[1].Phase);
            Assert.True(rows[1].IsServer);
            Assert.True(rows[1].Failed);
            Assert.Equal("My Mod (mymod)", rows[1].Label);
            Assert.Equal("B.Sys", rows[2].SystemType);
            Assert.Equal("StartPre", rows[2].Phase);
            Assert.False(rows[2].Failed);

            // Same ms: by label - "Vintage Story (Survival)" after "Vintage Story (corething)", case-insensitive.
            Assert.Equal("Vintage Story (corething)", rows[3].Label);
            Assert.Equal("StartClientSide", rows[3].Phase);
            Assert.Equal("Vintage Story (Survival)", rows[4].Label);
            Assert.Equal("AssetsLoaded", rows[4].Phase);
        }

        [Fact]
        public void StartupDetail_BlankModId_IsUnknownViaLabelFunc()
        {
            StartupDetailRow row = Assert.Single(ProfilerReport.StartupDetail(
                new[] { S(false, "", StartupTimings.PhasePre, 1, core: true) }, Tps, Label));

            Assert.Equal(ProfilerGroupRules.UnknownLabel, row.Label);
        }

        // ---------------------------------------------------------------- text tables

        private static TickRow TickRowOf(string label, long clientCalls, long serverCalls)
        {
            TickRow row = new TickRow { Key = label, Label = label };
            row.Client.Calls = clientCalls;
            row.Client.AvgMsPerSecond = clientCalls > 0 ? 1.5 : 0;
            row.Client.TotalMs = clientCalls > 0 ? 1234.0 : 0;
            row.Client.MaxMs = clientCalls > 0 ? 12.34 : 0;
            row.Server.Calls = serverCalls;
            row.Server.AvgMsPerSecond = serverCalls > 0 ? 0.25 : 0;
            row.Server.TotalMs = serverCalls > 0 ? 99.0 : 0;
            row.Server.MaxMs = serverCalls > 0 ? 3.0 : 0;
            return row;
        }

        [Fact]
        public void TicksTable_BothSides_EveryLineExactlyTotalChars()
        {
            List<TickRow> rows = new List<TickRow> { TickRowOf("My Mod (mymod)", 12345, 3), TickRowOf("Other", 1, 0) };

            string[] lines = Lines(ProfilerReport.TicksTable(rows, 100, true, 10));

            Assert.Equal(4, lines.Length);
            Assert.All(lines, l => Assert.Equal(100, l.Length));
            Assert.Contains("Client", lines[0]);
            Assert.Contains("Server", lines[0]);
            Assert.StartsWith("Mod", lines[1]);
            Assert.Contains("12.3k", lines[2]);
            Assert.Contains("1234", lines[2]);
            Assert.Equal(100 - 2 * ProfilerReport.TickSideWidth, lines[2].IndexOf(" | ", StringComparison.Ordinal));
        }

        [Fact]
        public void TicksTable_SideWithNoCalls_ShowsDashes()
        {
            string[] lines = Lines(ProfilerReport.TicksTable(new[] { TickRowOf("Other", 1, 0) }, 100, true, 10));

            string serverBlock = lines[2].Substring(100 - ProfilerReport.TickSideWidth);
            Assert.Equal(4, serverBlock.Count(c => c == '-'));
            Assert.Equal("", serverBlock.Replace(" | ", "").Replace("-", "").Trim());

            string clientBlock = lines[2].Substring(100 - 2 * ProfilerReport.TickSideWidth, ProfilerReport.TickSideWidth);
            Assert.DoesNotContain("-", clientBlock);
        }

        [Fact]
        public void TicksTable_ClientOnly_NoServerBlock()
        {
            string[] lines = Lines(ProfilerReport.TicksTable(new[] { TickRowOf("Other", 1, 5) }, 60, false, 10));

            Assert.All(lines, l => Assert.Equal(60, l.Length));
            Assert.DoesNotContain("Server", lines[0]);
            Assert.Equal(1, lines[2].Split(" | ").Length - 1);
        }

        [Fact]
        public void TicksTable_NarrowWindow_KeepsMinimumLabelColumn()
        {
            string[] lines = Lines(ProfilerReport.TicksTable(new[] { TickRowOf("A very long mod label", 1, 1) }, 20, true, 10));

            int width = ProfilerReport.MinLabelWidth + 2 * ProfilerReport.TickSideWidth;
            Assert.All(lines, l => Assert.Equal(width, l.Length));
            Assert.StartsWith("A very long~", lines[2]);
        }

        [Fact]
        public void TicksTable_LongLabel_CutWithTilde()
        {
            int labelWidth = 100 - 2 * ProfilerReport.TickSideWidth; // 28
            string label = new string('x', 40);

            string row = Lines(ProfilerReport.TicksTable(new[] { TickRowOf(label, 1, 1) }, 100, true, 10))[2];
            Assert.Equal(new string('x', labelWidth - 1) + "~", row.Substring(0, labelWidth));
        }

        [Fact]
        public void TicksTable_RowCap_AddsMoreLine()
        {
            List<TickRow> rows = Enumerable.Range(0, 5).Select(i => TickRowOf("m" + i, 1, 1)).ToList();

            string[] lines = Lines(ProfilerReport.TicksTable(rows, 100, true, 2));

            Assert.Equal(5, lines.Length);
            Assert.StartsWith("m0", lines[2]);
            Assert.StartsWith("m1", lines[3]);
            Assert.Equal("(3 more not shown)", lines[4]);
        }

        [Fact]
        public void TicksTable_Empty_SaysNothingTimed()
        {
            foreach (IReadOnlyList<TickRow> rows in new[] { null, new TickRow[0] })
            {
                string[] lines = Lines(ProfilerReport.TicksTable(rows, 100, true, 10));
                Assert.Equal(3, lines.Length);
                Assert.Equal("(nothing timed yet)", lines[2]);
            }
        }

        [Fact]
        public void StartupTable_Widths_Dashes_FailedBlankWhenNone()
        {
            List<StartupModRow> rows = new List<StartupModRow>
            {
                new StartupModRow { Key = "a", Label = "Client only", ClientMs = 12.5, ServerMs = 0, Failures = 2 },
                new StartupModRow { Key = "b", Label = "Server only", ClientMs = 0, ServerMs = 3.25 }
            };

            string[] lines = Lines(ProfilerReport.StartupTable(rows, 80, 10));

            Assert.Equal(3, lines.Length);
            Assert.All(lines, l => Assert.Equal(80, l.Length));
            Assert.StartsWith("Mod", lines[0]);
            Assert.EndsWith(" failed", lines[0]);

            string[] first = lines[1].Substring(39).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(new[] { "12.5", "-", "12.5", "2" }, first);

            string[] second = lines[2].Substring(39).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(new[] { "-", "3.25", "3.25" }, second);
            Assert.EndsWith("       ", lines[2]); // blank failed column
        }

        [Fact]
        public void StartupTable_RowCapAndEmpty()
        {
            List<StartupModRow> rows = Enumerable.Range(0, 4)
                .Select(i => new StartupModRow { Key = "m" + i, Label = "m" + i, ClientMs = 1 }).ToList();

            string[] capped = Lines(ProfilerReport.StartupTable(rows, 80, 3));
            Assert.Equal(5, capped.Length);
            Assert.Equal("(1 more not shown)", capped[4]);

            string[] empty = Lines(ProfilerReport.StartupTable(new StartupModRow[0], 80, 3));
            Assert.Equal(new[] { empty[0], "(no world start recorded)" }, empty);
            Assert.Equal("(no world start recorded)", Lines(ProfilerReport.StartupTable(null, 80, 3))[1]);
        }

        [Fact]
        public void StartupTable_NarrowWindow_KeepsMinimumLabelColumn()
        {
            string[] lines = Lines(ProfilerReport.StartupTable(
                new[] { new StartupModRow { Label = "A label longer than twelve", ClientMs = 1 } }, 10, 10));

            Assert.All(lines, l => Assert.Equal(ProfilerReport.MinLabelWidth + 41, l.Length));
            Assert.StartsWith("A label lon~ ", lines[1]);
        }

        [Fact]
        public void StartupDetailTable_ColumnsAlign_FailedMark_SystemCutFromLeft()
        {
            // totalChars 100: mod column min(28, (100 - 30) / 3) = 23, system column 100 - 54 = 46.
            string longSystem = "Vintagestory.GameContent." + new string('N', 40) + ".MySystem";
            List<StartupDetailRow> rows = new List<StartupDetailRow>
            {
                new StartupDetailRow { Label = "My Mod (mymod)", SystemType = "Short.Sys", Phase = "StartServerSide", IsServer = true, Ms = 12.5, Failed = true },
                new StartupDetailRow { Label = "Other", SystemType = longSystem, Phase = "Start", IsServer = false, Ms = 0.5 }
            };

            string[] lines = Lines(ProfilerReport.StartupDetailTable(rows, 100, 10));

            Assert.Equal(3, lines.Length);
            Assert.Equal(54, lines[0].IndexOf("System", StringComparison.Ordinal));
            Assert.Equal(30, lines[0].IndexOf("Mod", StringComparison.Ordinal));

            Assert.StartsWith("!", lines[1]);
            Assert.Equal("     12.5 S  StartServerSide My Mod (mymod)          Short.Sys", lines[1].Substring(1));

            Assert.StartsWith(" ", lines[2]);
            Assert.Equal(" C ", lines[2].Substring(10, 3));
            Assert.Equal(100, lines[2].Length);
            Assert.Equal("~" + longSystem.Substring(longSystem.Length - 45), lines[2].Substring(54));
            Assert.EndsWith(".MySystem", lines[2]);
        }

        [Fact]
        public void StartupDetailTable_ModColumnCappedAt28_AndRowCapAndEmpty()
        {
            List<StartupDetailRow> rows = Enumerable.Range(0, 3)
                .Select(i => new StartupDetailRow { Label = "m" + i, SystemType = "S", Phase = "Start", Ms = 1 }).ToList();

            string[] lines = Lines(ProfilerReport.StartupDetailTable(rows, 400, 2));
            Assert.Equal(1 + 9 + 3 + 1 + 15 + 1 + 28 + 1, lines[0].IndexOf("System", StringComparison.Ordinal));
            Assert.Equal(4, lines.Length);
            Assert.Equal("(1 more not shown)", lines[3]);

            Assert.Equal("(no world start recorded)", Lines(ProfilerReport.StartupDetailTable(new StartupDetailRow[0], 100, 5))[1]);
            Assert.Equal("(no world start recorded)", Lines(ProfilerReport.StartupDetailTable(null, 100, 5))[1]);
        }

        [Fact]
        public void Tables_NoTrailingNewline()
        {
            Assert.False(ProfilerReport.TicksTable(null, 80, true, 5).EndsWith("\n"));
            Assert.False(ProfilerReport.StartupTable(null, 80, 5).EndsWith("\n"));
            Assert.False(ProfilerReport.StartupDetailTable(null, 80, 5).EndsWith("\n"));
        }

        // ---------------------------------------------------------------- Fit / FitEnd

        [Theory]
        [InlineData(null, 5, "")]
        [InlineData("", 5, "")]
        [InlineData("abc", 0, "")]
        [InlineData("abc", -3, "")]
        [InlineData("abc", 3, "abc")]
        [InlineData("abc", 10, "abc")]
        [InlineData("abcdef", 4, "abc~")]
        [InlineData("abcdef", 1, "~")]
        [InlineData("a\tb\nc\rd", 10, "a b c d")]
        public void Fit_CutsEndWithTilde(string text, int width, string expected)
        {
            Assert.Equal(expected, ProfilerReport.Fit(text, width));
        }

        [Theory]
        [InlineData(null, 5, "")]
        [InlineData("abc", 0, "")]
        [InlineData("abc", 3, "abc")]
        [InlineData("abcdef", 4, "~def")]
        [InlineData("abcdef", 1, "~")]
        [InlineData("a.b\tSystem", 7, "~System")]
        [InlineData("x\ny", 5, "x y")]
        public void FitEnd_KeepsEndWithTildeAtStart(string text, int width, string expected)
        {
            Assert.Equal(expected, ProfilerReport.FitEnd(text, width));
        }

        [Fact]
        public void Fit_ResultNeverWiderThanWidth()
        {
            string text = new string('q', 50);
            for (int w = 0; w < 60; w++)
            {
                Assert.True(ProfilerReport.Fit(text, w).Length <= w);
                Assert.True(ProfilerReport.FitEnd(text, w).Length <= w);
            }
        }
    }
}
