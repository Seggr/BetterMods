using System.Collections.Generic;
using System.Text.Json;
using BetterMods.Diagnostics;
using Xunit;

namespace BetterMods.Tests
{
    public class HourlyRollupTests
    {
        /// <summary>2026-12-18 14:00:00 UTC, a whole hour (the spec examples' hour).</summary>
        private const long Hour = 1797602400000;

        private const string Resource = "{\"session\":\"20261218-144153-3fa2\",\"start\":1797604853000,\"game\":\"1.22.7\",\"settings\":{\"slow_call_ms\":50,\"max_disk_mb\":50,\"record_hardware\":true}}";
        private const string Header = "{\"type\":\"header\",\"t\":1797604853000,\"format\":1,\"kind\":\"session\",\"session\":\"20261218-144153-3fa2\",\"part\":1,\"resource\":" + Resource + "}";

        private static string Tick(long t, string mod, string ver, string side, string kind, long n, long sum, long max, string b)
        {
            string verPart = ver == null ? "" : ",\"ver\":\"" + ver + "\"";
            return "{\"type\":\"tick\",\"t\":" + t + ",\"mod\":\"" + mod + "\"" + verPart + ",\"side\":\"" + side + "\",\"kind\":\"" + kind + "\",\"n\":" + n + ",\"sum_us\":" + sum + ",\"max_us\":" + max + ",\"b\":" + b + "}";
        }

        private static JsonElement Parse(string line) => JsonDocument.Parse(line).RootElement.Clone();

        private static List<string> OfType(List<string> lines, string type)
            => lines.FindAll(l => Parse(l).GetProperty("type").GetString() == type);

        [Fact]
        public void SpecExamples_RollUpToSpecHourlyExamples()
        {
            HourlyRollup rollup = new HourlyRollup();
            rollup.AddLine(Header);
            rollup.AddLine("{\"type\":\"tick\",\"t\":1797604920000,\"mod\":\"carryon\",\"ver\":\"1.10.3\",\"side\":\"client\",\"kind\":\"listener\",\"n\":13,\"sum_us\":54508,\"max_us\":52000,\"b\":[0,0,1,2,1,2,1,3,0,0,1,1,0,0,0,0,1]}");
            rollup.AddLine("{\"type\":\"perf\",\"t\":1797604980000,\"dur\":60002,\"cpu_pct\":23.481,\"ws_bytes\":3221225472,\"gc_heap_bytes\":1288490188,\"gc0\":14,\"gc1\":3,\"gc2\":0,\"gc_pause_ms\":41.25,\"tp_threads\":12,\"tp_pending\":0,\"q_dropped\":0,\"log_dropped\":0,\"rate_dropped\":0}");
            rollup.AddLine("{\"type\":\"client_perf\",\"t\":1797604981000,\"dur\":60011,\"frames\":3541,\"fps\":59.006,\"frame_avg_ms\":16.922,\"frame_max_ms\":95,\"frame_n\":3541,\"frame_sum_us\":59919500,\"frame_max_us\":95000,\"frame_b\":[0,0,0,0,0,0,0,0,0,0,0,0,0,0,1012,2528,0,1],\"chunks\":2873,\"entities\":412}");
            rollup.AddLine("{\"type\":\"server_perf\",\"t\":1797604981500,\"chunks\":3510,\"entities\":688}");

            List<string> lines = rollup.Build("20261218-144153-3fa2", 1797700000000);

            Assert.Equal(5, lines.Count);
            Assert.Equal("{\"type\":\"header\",\"t\":1797700000000,\"format\":1,\"kind\":\"rollup\",\"session\":\"20261218-144153-3fa2\",\"resource\":" + Resource + "}", lines[0]);
            Assert.Equal("{\"type\":\"tick_hour\",\"t\":1797602400000,\"mod\":\"carryon\",\"ver\":\"1.10.3\",\"side\":\"client\",\"kind\":\"listener\",\"rows\":1,\"n\":13,\"sum_us\":54508,\"max_us\":52000,\"b\":[0,0,1,2,1,2,1,3,0,0,1,1,0,0,0,0,1]}", lines[1]);
            Assert.Equal("{\"type\":\"perf_hour\",\"t\":1797602400000,\"samples\":1,\"cpu_pct_avg\":23.481,\"cpu_pct_max\":23.481,\"ws_bytes_max\":3221225472,\"gc_heap_bytes_max\":1288490188,\"gc0\":14,\"gc1\":3,\"gc2\":0,\"gc_pause_ms\":41.25,\"tp_pending_max\":0,\"q_dropped\":0,\"log_dropped\":0,\"rate_dropped\":0}", lines[2]);
            Assert.Equal("{\"type\":\"client_perf_hour\",\"t\":1797602400000,\"samples\":1,\"dur\":60011,\"frames\":3541,\"fps\":59.006,\"frame_max_ms\":95,\"frame_n\":3541,\"frame_sum_us\":59919500,\"frame_max_us\":95000,\"frame_b\":[0,0,0,0,0,0,0,0,0,0,0,0,0,0,1012,2528,0,1],\"chunks_max\":2873,\"entities_max\":412}", lines[3]);
            Assert.Equal("{\"type\":\"server_perf_hour\",\"t\":1797602400000,\"samples\":1,\"chunks_max\":3510,\"entities_max\":688}", lines[4]);
        }

        [Fact]
        public void Ticks_BucketedByUtcHour_MergedPerKey_RowsCounted()
        {
            HourlyRollup rollup = new HourlyRollup();
            rollup.AddLine(Tick(Hour, "a", "1", "client", "listener", 2, 10, 8, "[0,1,0,0,1]"));
            rollup.AddLine(Tick(Hour + 3_599_999, "a", "1", "client", "listener", 3, 20, 5, "[0,0,0,3]"));
            rollup.AddLine(Tick(Hour + 3_600_000, "a", "1", "client", "listener", 1, 1, 1, "[0,1]"));

            List<string> ticks = OfType(rollup.Build("s", 0), "tick_hour");

            Assert.Equal(2, ticks.Count);
            JsonElement first = Parse(ticks[0]);
            Assert.Equal(Hour, first.GetProperty("t").GetInt64());
            Assert.Equal(2, first.GetProperty("rows").GetInt32());
            Assert.Equal(5, first.GetProperty("n").GetInt64());
            Assert.Equal(30, first.GetProperty("sum_us").GetInt64());
            Assert.Equal(8, first.GetProperty("max_us").GetInt64());
            Assert.Equal("[0,1,0,3,1]", first.GetProperty("b").GetRawText());

            JsonElement second = Parse(ticks[1]);
            Assert.Equal(Hour + 3_600_000, second.GetProperty("t").GetInt64());
            Assert.Equal(1, second.GetProperty("rows").GetInt32());
        }

        [Fact]
        public void Ticks_DistinctVerSideKind_AreSeparateRows_SortedByMod()
        {
            HourlyRollup rollup = new HourlyRollup();
            rollup.AddLine(Tick(Hour, "zz", "1", "client", "listener", 1, 1, 1, "[0,1]"));
            rollup.AddLine(Tick(Hour, "aa", "1", "client", "listener", 1, 1, 1, "[0,1]"));
            rollup.AddLine(Tick(Hour, "aa", "2", "client", "listener", 1, 1, 1, "[0,1]"));
            rollup.AddLine(Tick(Hour, "aa", null, "client", "listener", 1, 1, 1, "[0,1]"));
            rollup.AddLine(Tick(Hour, "aa", "1", "server", "listener", 1, 1, 1, "[0,1]"));
            rollup.AddLine(Tick(Hour, "aa", "1", "client", "delayed", 1, 1, 1, "[0,1]"));

            List<string> ticks = OfType(rollup.Build("s", 0), "tick_hour");

            Assert.Equal(6, ticks.Count);
            Assert.All(ticks, l => Assert.Equal(1, Parse(l).GetProperty("rows").GetInt32()));
            Assert.Equal("zz", Parse(ticks[5]).GetProperty("mod").GetString());
            Assert.Contains(ticks, l => !Parse(l).TryGetProperty("ver", out _));
        }

        [Fact]
        public void Verbatim_JoinEventHardware_CopiedExactlyInOrder_BetweenHeaderAndHourlyRows()
        {
            string hw = "{\"type\":\"hardware\",\"t\":1,\"os\":\"x \\u003C\\u0022\"}";
            string ev = "{\"type\":\"event\",\"t\":2,\"name\":\"session_start\",\"unknown_field\":[1,{\"a\":null}]}";
            string join = "{\"type\":\"join\",\"t\":3,\"complete\":false,\"ms\":0,\"sides\":[]}";

            HourlyRollup rollup = new HourlyRollup();
            rollup.AddLine(Header);
            rollup.AddLine(ev);
            rollup.AddLine(Tick(Hour, "a", "1", "client", "listener", 1, 1, 1, "[0,1]"));
            rollup.AddLine("  " + hw + "  ");
            rollup.AddLine(join);

            List<string> lines = rollup.Build("s", 0);

            Assert.Equal(5, lines.Count);
            Assert.StartsWith("{\"type\":\"header\"", lines[0]);
            Assert.Equal(ev, lines[1]);
            Assert.Equal(hw, lines[2]);
            Assert.Equal(join, lines[3]);
            Assert.StartsWith("{\"type\":\"tick_hour\"", lines[4]);
        }

        [Fact]
        public void SlowFailLogHttpAndUnknown_NotRolledUp_CountedAsSkipped()
        {
            HourlyRollup rollup = new HourlyRollup();
            rollup.AddLine("{\"type\":\"slow\",\"t\":1,\"mod\":\"a\",\"ms\":60,\"count\":1}");
            rollup.AddLine("{\"type\":\"fail\",\"t\":1}");
            rollup.AddLine("{\"type\":\"log\",\"t\":1,\"msg\":\"x\"}");
            rollup.AddLine("{\"type\":\"http\",\"t\":1}");
            rollup.AddLine("{\"type\":\"from_the_future\",\"t\":1}");

            List<string> lines = rollup.Build("s", 0);

            Assert.Single(lines);
            Assert.Equal(5, rollup.LinesRead);
            Assert.Equal(5, rollup.LinesSkipped);
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("{\"type\":\"tick\",\"t\":1797604920000,\"mod\":\"carr")]
        [InlineData("[1,2,3]")]
        [InlineData("{\"t\":1}")]
        [InlineData("{\"type\":5,\"t\":1}")]
        [InlineData("{\"type\":\"event\",\"t\":1}{")]
        public void BadOrTruncatedLines_Skipped_NeverThrow(string line)
        {
            HourlyRollup rollup = new HourlyRollup();
            rollup.AddLine(line);

            Assert.Equal(1, rollup.LinesRead);
            Assert.Equal(1, rollup.LinesSkipped);
            Assert.Single(rollup.Build("s", 0));
        }

        [Fact]
        public void BlankLines_NotCounted_TruncatedLastLineDoesNotSpoilTheRest()
        {
            HourlyRollup rollup = new HourlyRollup();
            rollup.AddLine(null);
            rollup.AddLine("");
            rollup.AddLine("   ");
            rollup.AddLine(Tick(Hour, "a", "1", "client", "listener", 1, 1, 1, "[0,1]"));
            rollup.AddLine("{\"type\":\"tick\",\"t\":" + Hour + ",\"mod\":\"a\",\"ver\":\"1\",\"side\":\"cl");

            Assert.Equal(2, rollup.LinesRead);
            Assert.Equal(1, rollup.LinesSkipped);
            JsonElement row = Parse(Assert.Single(OfType(rollup.Build("s", 0), "tick_hour")));
            Assert.Equal(1, row.GetProperty("rows").GetInt32());
        }

        [Fact]
        public void Header_FirstResourceWins_NoHeader_EmptyResource()
        {
            HourlyRollup rollup = new HourlyRollup();
            Assert.Null(rollup.ResourceJson);
            Assert.EndsWith("\"resource\":{}}", rollup.Build("s", 0)[0]);

            rollup.AddLine(Header);
            rollup.AddLine("{\"type\":\"header\",\"t\":2,\"format\":1,\"kind\":\"session\",\"session\":\"x\",\"part\":2,\"resource\":{\"session\":\"other\"}}");

            Assert.Equal(Resource, rollup.ResourceJson);
            JsonElement header = Parse(rollup.Build("20261218-144153-3fa2", 77)[0]);
            Assert.Equal("rollup", header.GetProperty("kind").GetString());
            Assert.Equal(77, header.GetProperty("t").GetInt64());
            Assert.False(header.TryGetProperty("part", out _));
        }

        [Fact]
        public void Perf_CpuAveragedOverSamplesThatHadIt_SumsAndMaxes()
        {
            HourlyRollup rollup = new HourlyRollup();
            rollup.AddLine("{\"type\":\"perf\",\"t\":" + (Hour + 1) + ",\"dur\":60000,\"cpu_pct\":10,\"ws_bytes\":100,\"gc_heap_bytes\":7,\"gc0\":1,\"gc1\":1,\"gc2\":1,\"gc_pause_ms\":1.5,\"tp_pending\":3,\"q_dropped\":1,\"log_dropped\":2,\"rate_dropped\":3}");
            rollup.AddLine("{\"type\":\"perf\",\"t\":" + (Hour + 2) + ",\"dur\":60000,\"cpu_pct\":30,\"ws_bytes\":50,\"gc_heap_bytes\":9,\"gc0\":2,\"gc1\":0,\"gc2\":0,\"gc_pause_ms\":2.25,\"tp_pending\":1,\"q_dropped\":1,\"log_dropped\":0,\"rate_dropped\":0}");
            rollup.AddLine("{\"type\":\"perf\",\"t\":" + (Hour + 3) + ",\"dur\":60000,\"ws_bytes\":10}");
            rollup.AddLine("{\"type\":\"perf\",\"t\":" + (Hour + 3_600_000) + ",\"dur\":60000,\"ws_bytes\":10}");

            List<string> perf = OfType(rollup.Build("s", 0), "perf_hour");

            Assert.Equal(2, perf.Count);
            Assert.Equal(
                "{\"type\":\"perf_hour\",\"t\":" + Hour + ",\"samples\":3,\"cpu_pct_avg\":20,\"cpu_pct_max\":30,\"ws_bytes_max\":100,\"gc_heap_bytes_max\":9,\"gc0\":3,\"gc1\":1,\"gc2\":1,\"gc_pause_ms\":3.75,\"tp_pending_max\":3,\"q_dropped\":2,\"log_dropped\":2,\"rate_dropped\":3}",
                perf[0]);
            Assert.DoesNotContain("cpu_pct", perf[1]);
        }

        [Fact]
        public void Perf_CpuMsAndAllocBytes_SummedOverSamplesThatHadThem_AppendedAfterRateDropped()
        {
            HourlyRollup rollup = new HourlyRollup();
            rollup.AddLine("{\"type\":\"perf\",\"t\":" + (Hour + 1) + ",\"dur\":60000,\"cpu_ms\":1000.25,\"alloc_bytes\":5368709120}");
            rollup.AddLine("{\"type\":\"perf\",\"t\":" + (Hour + 2) + ",\"dur\":60000,\"cpu_ms\":500.5}");
            rollup.AddLine("{\"type\":\"perf\",\"t\":" + (Hour + 3) + ",\"dur\":60000,\"alloc_bytes\":1024}");
            rollup.AddLine("{\"type\":\"perf\",\"t\":" + (Hour + 4) + ",\"dur\":60000,\"cpu_ms\":\"bad\",\"alloc_bytes\":null}");

            JsonElement row = Parse(Assert.Single(OfType(rollup.Build("s", 0), "perf_hour")));

            Assert.Equal(4, row.GetProperty("samples").GetInt32());
            Assert.Equal(1500.75, row.GetProperty("cpu_ms").GetDouble(), 3);
            Assert.Equal(5368709120L + 1024, row.GetProperty("alloc_bytes").GetInt64());
        }

        [Fact]
        public void Perf_CpuMsAndAllocBytes_AbsentWhenNoSampleHadThem()
        {
            HourlyRollup rollup = new HourlyRollup();
            rollup.AddLine("{\"type\":\"perf\",\"t\":" + Hour + ",\"dur\":60000,\"ws_bytes\":1}");

            string line = Assert.Single(OfType(rollup.Build("s", 0), "perf_hour"));

            Assert.DoesNotContain("cpu_ms", line);
            Assert.DoesNotContain("alloc_bytes", line);
        }

        [Fact]
        public void Perf_ZeroCpuMsAndAllocBytes_StillWritten()
        {
            HourlyRollup rollup = new HourlyRollup();
            rollup.AddLine("{\"type\":\"perf\",\"t\":" + Hour + ",\"dur\":60000,\"cpu_ms\":0,\"alloc_bytes\":0}");

            JsonElement row = Parse(Assert.Single(OfType(rollup.Build("s", 0), "perf_hour")));

            Assert.Equal(0, row.GetProperty("cpu_ms").GetDouble());
            Assert.Equal(0, row.GetProperty("alloc_bytes").GetInt64());
        }

        [Fact]
        public void Perf_SpecFullExample_RollsUpEveryFieldIncludingNewOnes()
        {
            HourlyRollup rollup = new HourlyRollup();
            rollup.AddLine("{\"type\":\"perf\",\"t\":1797604980000,\"dur\":60002,\"cpu_pct\":23.481,\"cpu_ms\":225400.5,\"ws_bytes\":3221225472,\"gc_heap_bytes\":1288490188,\"alloc_bytes\":5368709120,\"gc0\":14,\"gc1\":3,\"gc2\":0,\"gc_pause_ms\":41.25,\"tp_threads\":12,\"tp_pending\":0,\"q_dropped\":0,\"log_dropped\":5,\"log_dropped_lvl\":{\"notification\":5},\"log_folded\":466,\"rate_dropped\":0}");

            string line = Assert.Single(OfType(rollup.Build("s", 0), "perf_hour"));

            Assert.Equal(
                "{\"type\":\"perf_hour\",\"t\":1797602400000,\"samples\":1,\"cpu_pct_avg\":23.481,\"cpu_pct_max\":23.481,\"ws_bytes_max\":3221225472,\"gc_heap_bytes_max\":1288490188,\"gc0\":14,\"gc1\":3,\"gc2\":0,\"gc_pause_ms\":41.25,\"tp_pending_max\":0,\"q_dropped\":0,\"log_dropped\":5,\"rate_dropped\":0,\"cpu_ms\":225400.5,\"alloc_bytes\":5368709120}",
                line);
        }

        [Fact]
        public void ClientAndServerPerf_MergedPerHour_OptionalMaxesOmittedWhenNeverSeen()
        {
            HourlyRollup rollup = new HourlyRollup();
            rollup.AddLine("{\"type\":\"client_perf\",\"t\":" + Hour + ",\"dur\":1000,\"frames\":50,\"frame_max_ms\":40,\"frame_n\":50,\"frame_sum_us\":1000000,\"frame_max_us\":40000,\"frame_b\":[0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,50]}");
            rollup.AddLine("{\"type\":\"client_perf\",\"t\":" + (Hour + 60_000) + ",\"dur\":3000,\"frames\":150,\"frame_max_ms\":20,\"frame_n\":150,\"frame_sum_us\":2000000,\"frame_max_us\":20000,\"frame_b\":[0,0,0,0,0,0,0,0,0,0,0,0,0,0,150],\"chunks\":12}");
            rollup.AddLine("{\"type\":\"server_perf\",\"t\":" + Hour + "}");

            List<string> lines = rollup.Build("s", 0);
            JsonElement client = Parse(Assert.Single(OfType(lines, "client_perf_hour")));
            JsonElement server = Parse(Assert.Single(OfType(lines, "server_perf_hour")));

            Assert.Equal(2, client.GetProperty("samples").GetInt32());
            Assert.Equal(4000, client.GetProperty("dur").GetInt64());
            Assert.Equal(200, client.GetProperty("frames").GetInt64());
            Assert.Equal(50.0, client.GetProperty("fps").GetDouble());
            Assert.Equal(40, client.GetProperty("frame_max_ms").GetDouble());
            Assert.Equal(200, client.GetProperty("frame_n").GetInt64());
            Assert.Equal(40000, client.GetProperty("frame_max_us").GetInt64());
            Assert.Equal(12, client.GetProperty("chunks_max").GetInt32());
            Assert.False(client.TryGetProperty("entities_max", out _));

            Assert.Equal(1, server.GetProperty("samples").GetInt32());
            Assert.False(server.TryGetProperty("chunks_max", out _));
        }
    }
}
