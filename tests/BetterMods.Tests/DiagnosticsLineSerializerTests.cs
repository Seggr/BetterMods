using System.Collections.Generic;
using System.Text.Json;
using BetterMods.Diagnostics;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>Lines as docs\DIAGNOSTICS-FORMAT.md shows them; the expected strings are the spec's examples.</summary>
    public class DiagnosticsLineSerializerTests
    {
        private static JsonElement Parse(string line) => JsonDocument.Parse(line).RootElement.Clone();

        [Fact]
        public void Header_MatchesSpecExample()
        {
            HeaderRecord header = new HeaderRecord
            {
                T = 1797604853000,
                Session = "20261218-144153-3fa2",
                Part = 1,
                Resource = new SessionResource
                {
                    Session = "20261218-144153-3fa2",
                    SessionStartUnixMs = 1797604853000,
                    GameVersion = "1.22.7",
                    BetterModsVersion = "1.2.12",
                    DotNetVersion = "10.0.1",
                    ProfileId = "3b0c6f0e-6a55-4c33-9a8e-2d1f0c7b9e41",
                    ProfileName = "Survival",
                    SlowCallMs = 50,
                    MaxDiskMB = 50,
                    RecordHardware = true
                }
            };

            Assert.Equal(
                "{\"type\":\"header\",\"t\":1797604853000,\"format\":1,\"kind\":\"session\",\"session\":\"20261218-144153-3fa2\",\"part\":1,\"resource\":{\"session\":\"20261218-144153-3fa2\",\"start\":1797604853000,\"game\":\"1.22.7\",\"bettermods\":\"1.2.12\",\"dotnet\":\"10.0.1\",\"profile\":{\"id\":\"3b0c6f0e-6a55-4c33-9a8e-2d1f0c7b9e41\",\"name\":\"Survival\"},\"settings\":{\"slow_call_ms\":50,\"max_disk_mb\":50,\"record_hardware\":true}}}",
                DiagnosticsLineSerializer.ToLine(header));
        }

        [Fact]
        public void Header_Rollup_WritesRawResourceVerbatim_NoPart()
        {
            const string raw = "{\"session\":\"20261218-144153-3fa2\",\"start\":1797604853000,\"game\":\"1.22.7\"}";
            HeaderRecord header = new HeaderRecord
            {
                T = 5,
                FileKind = HeaderRecord.FileKindRollup,
                Session = "20261218-144153-3fa2",
                RawResourceJson = raw,
                Resource = new SessionResource { Session = "ignored" }
            };

            Assert.Equal(
                "{\"type\":\"header\",\"t\":5,\"format\":1,\"kind\":\"rollup\",\"session\":\"20261218-144153-3fa2\",\"resource\":" + raw + "}",
                DiagnosticsLineSerializer.ToLine(header));
        }

        [Fact]
        public void Header_NoResource_IsEmptyObject_NoProfileWhenUnknown()
        {
            Assert.EndsWith("\"resource\":{}}", DiagnosticsLineSerializer.ToLine(new HeaderRecord { T = 1, Session = "s" }));

            string line = DiagnosticsLineSerializer.ToLine(new HeaderRecord { T = 1, Session = "s", Resource = new SessionResource { Session = "s" } });
            Assert.DoesNotContain("profile", line);
            Assert.DoesNotContain("game", line);
            Assert.DoesNotContain("null", line);
        }

        [Fact]
        public void Hardware_MatchesSpecExample_AllOptional()
        {
            HardwareRecord hw = new HardwareRecord
            {
                T = 1797604853010,
                Os = "Microsoft Windows 10.0.22621",
                Arch = "x64",
                Cpu = "AMD Ryzen 7 5800X 8-Core Processor",
                Cores = 16,
                RamBytes = 34284339200,
                Gpu = "NVIDIA GeForce RTX 3070/PCIe/SSE2"
            };

            Assert.Equal(
                "{\"type\":\"hardware\",\"t\":1797604853010,\"os\":\"Microsoft Windows 10.0.22621\",\"arch\":\"x64\",\"cpu\":\"AMD Ryzen 7 5800X 8-Core Processor\",\"cores\":16,\"ram_bytes\":34284339200,\"gpu\":\"NVIDIA GeForce RTX 3070/PCIe/SSE2\"}",
                DiagnosticsLineSerializer.ToLine(hw));
            Assert.Equal("{\"type\":\"hardware\",\"t\":7}", DiagnosticsLineSerializer.ToLine(new HardwareRecord { T = 7 }));
        }

        [Fact]
        public void Tick_MatchesSpecExample_VerOptional()
        {
            LatencyHistogram h = new LatencyHistogram { Count = 13, SumUs = 54508, MaxUs = 52000 };
            long[] b = { 0, 0, 1, 2, 1, 2, 1, 3, 0, 0, 1, 1, 0, 0, 0, 0, 1 };
            for (int i = 0; i < b.Length; i++) h.Buckets[i] = b[i];

            TickRecord tick = new TickRecord { T = 1797604920000, Mod = "carryon", Ver = "1.10.3", Side = "client", Kind = "listener", Histogram = h };

            Assert.Equal(
                "{\"type\":\"tick\",\"t\":1797604920000,\"mod\":\"carryon\",\"ver\":\"1.10.3\",\"side\":\"client\",\"kind\":\"listener\",\"n\":13,\"sum_us\":54508,\"max_us\":52000,\"b\":[0,0,1,2,1,2,1,3,0,0,1,1,0,0,0,0,1]}",
                DiagnosticsLineSerializer.ToLine(tick));

            string noVer = DiagnosticsLineSerializer.ToLine(new TickRecord { T = 1, Mod = "*unknown", Side = "server", Kind = "delayed" });
            Assert.Equal("{\"type\":\"tick\",\"t\":1,\"mod\":\"*unknown\",\"side\":\"server\",\"kind\":\"delayed\",\"n\":0,\"sum_us\":0,\"max_us\":0,\"b\":[]}", noVer);
        }

        [Fact]
        public void Slow_MatchesSpecExample()
        {
            SlowRecord slow = new SlowRecord
            {
                T = 1797604961233, Mod = "carryon", Ver = "1.10.3", Side = "server", Kind = "block_listener",
                Handler = "CarryOn.Server.BlockEntityCarried.OnTick", Ms = 52.4171234, Count = 1
            };

            Assert.Equal(
                "{\"type\":\"slow\",\"t\":1797604961233,\"mod\":\"carryon\",\"ver\":\"1.10.3\",\"side\":\"server\",\"kind\":\"block_listener\",\"handler\":\"CarryOn.Server.BlockEntityCarried.OnTick\",\"ms\":52.417,\"count\":1}",
                DiagnosticsLineSerializer.ToLine(slow));
        }

        [Fact]
        public void Fail_MatchesSpecExamples_FirstWithStack_LaterWithout()
        {
            FailRecord first = new FailRecord
            {
                T = 1797604961500, Mod = "examplemod", Ver = "0.4.1", Side = "server", Kind = "delayed",
                Handler = "ExampleMod.Systems.Spawner.OnDelayedSpawn", Ex = "System.NullReferenceException",
                Msg = "Object reference not set to an instance of an object.",
                Stack = "System.NullReferenceException: Object reference not set to an instance of an object.\n   at ExampleMod.Systems.Spawner.OnDelayedSpawn(Single dt) in Spawner.cs:line 88",
                First = true, Count = 1
            };
            FailRecord later = new FailRecord
            {
                T = 1797605021500, Mod = "examplemod", Ver = "0.4.1", Side = "server", Kind = "delayed",
                Handler = "ExampleMod.Systems.Spawner.OnDelayedSpawn", Ex = "System.NullReferenceException",
                Msg = "Object reference not set to an instance of an object.", First = false, Count = 57
            };

            Assert.Equal(
                "{\"type\":\"fail\",\"t\":1797604961500,\"mod\":\"examplemod\",\"ver\":\"0.4.1\",\"side\":\"server\",\"kind\":\"delayed\",\"handler\":\"ExampleMod.Systems.Spawner.OnDelayedSpawn\",\"ex\":\"System.NullReferenceException\",\"msg\":\"Object reference not set to an instance of an object.\",\"stack\":\"System.NullReferenceException: Object reference not set to an instance of an object.\\n   at ExampleMod.Systems.Spawner.OnDelayedSpawn(Single dt) in Spawner.cs:line 88\",\"first\":true,\"count\":1}",
                DiagnosticsLineSerializer.ToLine(first));
            Assert.Equal(
                "{\"type\":\"fail\",\"t\":1797605021500,\"mod\":\"examplemod\",\"ver\":\"0.4.1\",\"side\":\"server\",\"kind\":\"delayed\",\"handler\":\"ExampleMod.Systems.Spawner.OnDelayedSpawn\",\"ex\":\"System.NullReferenceException\",\"msg\":\"Object reference not set to an instance of an object.\",\"first\":false,\"count\":57}",
                DiagnosticsLineSerializer.ToLine(later));
        }

        [Fact]
        public void Log_TruncOnlyWhenCut_HtmlCharsEscaped()
        {
            LogRecord log = new LogRecord { T = 1797604922210, Src = "server", Lvl = "warning", Msg = "[examplemod] Could not find block code examplemod:crate-<oak>" };

            string line = DiagnosticsLineSerializer.ToLine(log);

            Assert.Equal(
                "{\"type\":\"log\",\"t\":1797604922210,\"src\":\"server\",\"lvl\":\"warning\",\"msg\":\"[examplemod] Could not find block code examplemod:crate-\\u003Coak\\u003E\"}",
                line);
            Assert.Equal(log.Msg, Parse(line).GetProperty("msg").GetString());

            log.Trunc = true;
            Assert.EndsWith(",\"trunc\":true}", DiagnosticsLineSerializer.ToLine(log));
        }

        [Fact]
        public void Http_MatchesSpecExample_StatusAndErrOptional()
        {
            HttpRecord ok = new HttpRecord { T = 1797604923001, Method = "GET", Host = "mods.vintagestory.at", Path = "/api/mod/carryon", Status = 200, Ms = 183.442, Ok = true };
            Assert.Equal(
                "{\"type\":\"http\",\"t\":1797604923001,\"method\":\"GET\",\"host\":\"mods.vintagestory.at\",\"path\":\"/api/mod/carryon\",\"status\":200,\"ms\":183.442,\"ok\":true}",
                DiagnosticsLineSerializer.ToLine(ok));

            HttpRecord failed = new HttpRecord { T = 1, Host = "h", Path = "/", Ms = 1, Err = "canceled" };
            Assert.Equal(
                "{\"type\":\"http\",\"t\":1,\"method\":\"GET\",\"host\":\"h\",\"path\":\"/\",\"ms\":1,\"ok\":false,\"err\":\"canceled\"}",
                DiagnosticsLineSerializer.ToLine(failed));
        }

        [Fact]
        public void Perf_MatchesSpecExample_CpuOptional()
        {
            PerfRecord perf = new PerfRecord
            {
                T = 1797604980000, DurMs = 60002, CpuPct = 23.481, WsBytes = 3221225472, GcHeapBytes = 1288490188,
                Gc0 = 14, Gc1 = 3, Gc2 = 0, GcPauseMs = 41.25, TpThreads = 12, TpPending = 0
            };

            // log_folded is a plain delta: always written (0 here). cpu_ms / alloc_bytes / log_dropped_lvl are optional.
            Assert.Equal(
                "{\"type\":\"perf\",\"t\":1797604980000,\"dur\":60002,\"cpu_pct\":23.481,\"ws_bytes\":3221225472,\"gc_heap_bytes\":1288490188,\"gc0\":14,\"gc1\":3,\"gc2\":0,\"gc_pause_ms\":41.25,\"tp_threads\":12,\"tp_pending\":0,\"q_dropped\":0,\"log_dropped\":0,\"log_folded\":0,\"rate_dropped\":0}",
                DiagnosticsLineSerializer.ToLine(perf));

            perf.CpuPct = null;
            Assert.DoesNotContain("cpu_pct", DiagnosticsLineSerializer.ToLine(perf));
            perf.CpuPct = double.NaN;
            Assert.DoesNotContain("cpu_pct", DiagnosticsLineSerializer.ToLine(perf));
        }

        [Fact]
        public void Perf_MatchesFullSpecExample_NewCountersInSpecOrder()
        {
            long[] droppedByLevel = new long[DiagnosticsFormat.LogLevelCount + 1];
            droppedByLevel[6] = 5; // notification
            PerfRecord perf = new PerfRecord
            {
                T = 1797604980000, DurMs = 60002, CpuPct = 23.481, CpuMs = 225400.5, WsBytes = 3221225472, GcHeapBytes = 1288490188,
                AllocBytes = 5368709120, Gc0 = 14, Gc1 = 3, Gc2 = 0, GcPauseMs = 41.25, TpThreads = 12, TpPending = 0,
                LogDropped = 5, LogDroppedByLevel = droppedByLevel, LogFolded = 466
            };

            Assert.Equal(
                "{\"type\":\"perf\",\"t\":1797604980000,\"dur\":60002,\"cpu_pct\":23.481,\"cpu_ms\":225400.5,\"ws_bytes\":3221225472,\"gc_heap_bytes\":1288490188,\"alloc_bytes\":5368709120,\"gc0\":14,\"gc1\":3,\"gc2\":0,\"gc_pause_ms\":41.25,\"tp_threads\":12,\"tp_pending\":0,\"q_dropped\":0,\"log_dropped\":5,\"log_dropped_lvl\":{\"notification\":5},\"log_folded\":466,\"rate_dropped\":0}",
                DiagnosticsLineSerializer.ToLine(perf));
        }

        [Fact]
        public void Perf_LogDroppedByLevel_NonZeroOnly_OtherSlot_AbsentWhenAllZero()
        {
            long[] levels = new long[DiagnosticsFormat.LogLevelCount + 1];
            PerfRecord perf = new PerfRecord { T = 1, LogDroppedByLevel = levels };
            Assert.DoesNotContain("log_dropped_lvl", DiagnosticsLineSerializer.ToLine(perf));

            levels[8] = 3;  // error
            levels[1] = 2;  // event
            levels[DiagnosticsFormat.LogLevelCount] = 1;
            Assert.Contains("\"log_dropped_lvl\":{\"event\":2,\"error\":3,\"other\":1}", DiagnosticsLineSerializer.ToLine(perf));
        }

        [Fact]
        public void Log_Collapsed_CountAndFirstT_OnlyAboveOne()
        {
            LogRecord single = new LogRecord { T = 5, Src = "client", Lvl = "error", Msg = "m" };
            Assert.DoesNotContain("count", DiagnosticsLineSerializer.ToLine(single));
            Assert.DoesNotContain("first_t", DiagnosticsLineSerializer.ToLine(single));

            LogRecord collapsed = new LogRecord { T = 1797604982105, Src = "client", Lvl = "error", Msg = "Missing mapping", Count = 466, FirstT = 1797604922300 };
            Assert.Equal(
                "{\"type\":\"log\",\"t\":1797604982105,\"src\":\"client\",\"lvl\":\"error\",\"msg\":\"Missing mapping\",\"count\":466,\"first_t\":1797604922300}",
                DiagnosticsLineSerializer.ToLine(collapsed));
        }

        [Fact]
        public void ClientPerf_MatchesSpecExample()
        {
            LatencyHistogram h = new LatencyHistogram { Count = 3541, SumUs = 59919500, MaxUs = 95000 };
            h.Buckets[14] = 1012;
            h.Buckets[15] = 2528;
            h.Buckets[17] = 1;

            ClientPerfRecord rec = new ClientPerfRecord { T = 1797604981000, DurMs = 60011, Frames = 3541, FrameMaxMs = 95, FrameHistogram = h, Chunks = 2873, Entities = 412 };

            Assert.Equal(
                "{\"type\":\"client_perf\",\"t\":1797604981000,\"dur\":60011,\"frames\":3541,\"fps\":59.006,\"frame_avg_ms\":16.922,\"frame_max_ms\":95,\"frame_n\":3541,\"frame_sum_us\":59919500,\"frame_max_us\":95000,\"frame_b\":[0,0,0,0,0,0,0,0,0,0,0,0,0,0,1012,2528,0,1],\"chunks\":2873,\"entities\":412}",
                DiagnosticsLineSerializer.ToLine(rec));
        }

        [Fact]
        public void ServerPerf_MatchesSpecExample_FieldsOptional()
        {
            Assert.Equal(
                "{\"type\":\"server_perf\",\"t\":1797604981500,\"chunks\":3510,\"entities\":688}",
                DiagnosticsLineSerializer.ToLine(new ServerPerfRecord { T = 1797604981500, Chunks = 3510, Entities = 688 }));
            Assert.Equal("{\"type\":\"server_perf\",\"t\":1}", DiagnosticsLineSerializer.ToLine(new ServerPerfRecord { T = 1 }));
        }

        [Fact]
        public void Events_MatchSpecExamples()
        {
            Assert.Equal("{\"type\":\"event\",\"t\":1797604853010,\"name\":\"session_start\"}",
                DiagnosticsLineSerializer.ToLine(new EventRecord { T = 1797604853010, Name = EventRecord.SessionStart }));

            EventRecord join = new EventRecord
            {
                T = 1797604895000, Name = EventRecord.WorldJoin, World = "9f2c1a7be04d3c55", Sp = true, JoinMs = 5000,
                Profile = new ProfileRef { Id = "3b0c6f0e-6a55-4c33-9a8e-2d1f0c7b9e41", Name = "Survival" },
                Mods = new List<ModEntry>
                {
                    new ModEntry { Id = "carryon", Ver = "1.10.3", Side = "both" },
                    null,
                    new ModEntry { Id = "game", Ver = "1.22.7", Side = "both" }
                }
            };
            Assert.Equal(
                "{\"type\":\"event\",\"t\":1797604895000,\"name\":\"world_join\",\"world\":\"9f2c1a7be04d3c55\",\"sp\":true,\"join_ms\":5000,\"profile\":{\"id\":\"3b0c6f0e-6a55-4c33-9a8e-2d1f0c7b9e41\",\"name\":\"Survival\"},\"mods\":[{\"id\":\"carryon\",\"ver\":\"1.10.3\",\"side\":\"both\"},{\"id\":\"game\",\"ver\":\"1.22.7\",\"side\":\"both\"}]}",
                DiagnosticsLineSerializer.ToLine(join));

            Assert.Equal(
                "{\"type\":\"event\",\"t\":1797604895000,\"name\":\"profile_switch\",\"from\":{\"id\":\"a\",\"name\":\"Creative\"},\"to\":{\"id\":\"b\",\"name\":\"Survival\"}}",
                DiagnosticsLineSerializer.ToLine(new EventRecord { T = 1797604895000, Name = EventRecord.ProfileSwitch, FromProfile = new ProfileRef { Id = "a", Name = "Creative" }, ToProfile = new ProfileRef { Id = "b", Name = "Survival" } }));

            Assert.Equal(
                "{\"type\":\"event\",\"t\":1797604895000,\"name\":\"mod_version_changed\",\"mod\":\"carryon\",\"from_ver\":\"1.10.2\",\"to_ver\":\"1.10.3\"}",
                DiagnosticsLineSerializer.ToLine(new EventRecord { T = 1797604895000, Name = EventRecord.ModVersionChanged, ModId = "carryon", FromVer = "1.10.2", ToVer = "1.10.3" }));

            Assert.Equal(
                "{\"type\":\"event\",\"t\":1797605880000,\"name\":\"session_end\",\"reason\":\"exit\",\"dropped\":0}",
                DiagnosticsLineSerializer.ToLine(new EventRecord { T = 1797605880000, Name = EventRecord.SessionEnd, Reason = "exit", Dropped = 0 }));
        }

        [Fact]
        public void OptionalFields_AreOmitted_NeverNull()
        {
            string[] lines =
            {
                DiagnosticsLineSerializer.ToLine(new EventRecord { T = 1, Name = EventRecord.WorldLeave }),
                DiagnosticsLineSerializer.ToLine(new HardwareRecord { T = 1 }),
                DiagnosticsLineSerializer.ToLine(new SlowRecord { T = 1 }),
                DiagnosticsLineSerializer.ToLine(new FailRecord { T = 1 }),
                DiagnosticsLineSerializer.ToLine(new HttpRecord { T = 1 }),
                DiagnosticsLineSerializer.ToLine(new ClientPerfRecord { T = 1 }),
                DiagnosticsLineSerializer.ToLine(new JoinRecord { T = 1 }),
            };

            foreach (string line in lines)
            {
                Assert.DoesNotContain("null", line);
                Assert.Equal(JsonValueKind.Object, Parse(line).ValueKind);
            }

            Assert.Equal("{\"type\":\"event\",\"t\":1,\"name\":\"world_leave\"}", lines[0]);
            Assert.Equal("{\"type\":\"join\",\"t\":1,\"complete\":false,\"ms\":0,\"sides\":[]}", lines[6]);
        }

        [Fact]
        public void Escaping_QuotesControlUnicodeHtml_OneAsciiLine_RoundTrips()
        {
            string nasty = "a\"b\\c\nd\re\tf\u0001g\u001fh é ü 中 \U0001F600 <script>alert('x')</script> & 1+1 " + (char)0x2028 + (char)0x7F;
            string line = DiagnosticsLineSerializer.ToLine(new LogRecord { T = 1, Src = "client", Lvl = "error", Msg = nasty });

            foreach (char c in line)
            {
                Assert.True(c >= 0x20 && c < 0x7F, "non-printable-ASCII char U+" + ((int)c).ToString("X4") + " in " + line);
            }

            foreach (string raw in new[] { "<", ">", "&", "'", "+" })
            {
                Assert.DoesNotContain(raw, line);
            }

            Assert.Equal(nasty, Parse(line).GetProperty("msg").GetString());
        }

        [Fact]
        public void Numbers_Ms_RoundedToThreeDecimals()
        {
            Assert.Equal(1.235, DiagRecord.Round3(1.2354));
            Assert.Equal(-2.5, DiagRecord.Round3(-2.5));

            string line = DiagnosticsLineSerializer.ToLine(new SlowRecord { T = 1, Ms = 1.0 / 3.0 });
            Assert.Contains("\"ms\":0.333,", line);
        }

        [Fact]
        public void Serializer_Reused_ProducesIndependentLines()
        {
            DiagnosticsLineSerializer serializer = new DiagnosticsLineSerializer();
            string a = System.Text.Encoding.UTF8.GetString(serializer.Serialize(new EventRecord { T = 1, Name = "a" }).Span);
            string b = System.Text.Encoding.UTF8.GetString(serializer.Serialize(new EventRecord { T = 2, Name = "b" }).Span);

            Assert.Equal("{\"type\":\"event\",\"t\":1,\"name\":\"a\"}", a);
            Assert.Equal("{\"type\":\"event\",\"t\":2,\"name\":\"b\"}", b);
        }
    }
}
