using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Threading;
using BetterMods.Diagnostics;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>The BCL-only writer against a temp folder (real thread, real files, real gzip).</summary>
    public class DiagnosticsWriterTests
    {
        private const long MB = 1024 * 1024;
        private const int StopWaitMs = 30_000;

        private static string NewId(double daysAgo, int tag) => DiagnosticsFileNames.NewSessionId(DateTime.UtcNow.AddDays(-daysAgo), tag);

        private static SessionResource Resource(string id) => new SessionResource
        {
            Session = id,
            SessionStartUnixMs = 1,
            GameVersion = "1.22.7",
            BetterModsVersion = "1.2.12",
            SlowCallMs = 50,
            MaxDiskMB = 50,
            RecordHardware = true
        };

        private static List<string> ReadGz(string path)
        {
            List<string> lines = new List<string>();
            using FileStream file = File.OpenRead(path);
            using GZipStream gzip = new GZipStream(file, CompressionMode.Decompress);
            using StreamReader reader = new StreamReader(gzip, Encoding.UTF8);
            string line;
            while ((line = reader.ReadLine()) != null) lines.Add(line);
            return lines;
        }

        private static void WriteGz(string path, params string[] lines)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using FileStream file = new FileStream(path, FileMode.CreateNew);
            using GZipStream gzip = new GZipStream(file, CompressionLevel.Fastest);
            byte[] bytes = new UTF8Encoding(false).GetBytes(string.Join("\n", lines) + "\n");
            gzip.Write(bytes, 0, bytes.Length);
        }

        private static JsonElement Parse(string line) => JsonDocument.Parse(line).RootElement.Clone();

        private static string HeaderLine(string id, int part)
            => DiagnosticsLineSerializer.ToLine(new HeaderRecord { T = 1, Session = id, Part = part, Resource = Resource(id) });

        private static bool WaitFor(Func<bool> condition) => SpinWait.SpinUntil(condition, 20_000);

        [Fact]
        public void HeaderFirst_RecordsInOrder_AfterRecordExtras_FinalHook_GzipOnStop()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            string id = NewId(0, 0x1234);
            ConcurrentQueue<string> logs = new ConcurrentQueue<string>();
            int finalCalls = 0;

            DiagnosticsWriter writer = new DiagnosticsWriter(tmp.Path, id, Resource(id), 50 * MB, logs.Enqueue, null);
            writer.OnMinute = (now, final) =>
            {
                if (!final) return null;
                Interlocked.Increment(ref finalCalls);
                return new DiagRecord[] { new EventRecord { T = now, Name = EventRecord.SessionEnd, Reason = "exit", Dropped = 0 } };
            };
            writer.AfterRecord = r => r is EventRecord e && e.Name == EventRecord.WorldJoin
                ? new DiagRecord[] { new EventRecord { T = e.T, Name = EventRecord.ModEnabled, ModId = "newmod" } }
                : null;

            Assert.True(writer.TryEnqueue(new EventRecord { T = 1, Name = EventRecord.SessionStart }));
            Assert.True(writer.TryEnqueue(new EventRecord { T = 2, Name = EventRecord.WorldJoin }));
            Assert.True(writer.TryEnqueue(new LogRecord { T = 3, Src = "client", Lvl = "warning", Msg = "hello <world>" }));

            writer.Start();
            Assert.True(writer.Stop(StopWaitMs));

            Assert.False(writer.Failed);
            Assert.Equal(0, writer.Dropped);
            Assert.Equal(1, finalCalls);

            string sessions = Path.Combine(tmp.Path, DiagnosticsFormat.SessionsFolder);
            string[] files = Directory.GetFiles(sessions);
            Assert.Equal(new[] { Path.Combine(sessions, DiagnosticsFileNames.PartFileName(id, 1, true)) }, files);
            Assert.Empty(Directory.GetFiles(Path.Combine(tmp.Path, DiagnosticsFormat.RollupsFolder)));

            List<string> lines = ReadGz(files[0]);
            Assert.Equal(6, lines.Count);

            JsonElement header = Parse(lines[0]);
            Assert.Equal("header", header.GetProperty("type").GetString());
            Assert.Equal("session", header.GetProperty("kind").GetString());
            Assert.Equal(1, header.GetProperty("format").GetInt32());
            Assert.Equal(1, header.GetProperty("part").GetInt32());
            Assert.Equal(id, header.GetProperty("session").GetString());
            Assert.Equal("1.22.7", header.GetProperty("resource").GetProperty("game").GetString());

            string[] names = new string[5];
            for (int i = 1; i < 6; i++)
            {
                JsonElement e = Parse(lines[i]);
                names[i - 1] = e.GetProperty("type").GetString() + (e.TryGetProperty("name", out JsonElement n) ? ":" + n.GetString() : "");
            }

            Assert.Equal(new[] { "event:session_start", "event:world_join", "event:mod_enabled", "log", "event:session_end" }, names);
        }

        [Fact]
        public void FullQueue_DropsAndCounts_NeverBlocks()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            DiagnosticsWriter writer = new DiagnosticsWriter(tmp.Path, NewId(0, 1), null, 0, null, null);

            for (int i = 0; i < DiagnosticsFormat.QueueCapacity; i++)
            {
                Assert.True(writer.TryEnqueue(new EventRecord { T = i, Name = "e" }));
            }

            for (int i = 0; i < 5; i++)
            {
                Assert.False(writer.TryEnqueue(new EventRecord { T = i, Name = "over" }));
            }

            Assert.False(writer.TryEnqueue(null));
            Assert.Equal(5, writer.Dropped);
            Assert.Equal(5, writer.TakeDroppedSinceSample());
            Assert.Equal(0, writer.TakeDroppedSinceSample());
            Assert.Equal(5, writer.Dropped);

            Assert.True(writer.Stop(0)); // never started: nothing to wait for
        }

        [Fact]
        public void Startup_GzipsCrashedParts_RollsUpEarlierSessions_AppliesRetention()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            string sessions = Path.Combine(tmp.Path, DiagnosticsFormat.SessionsFolder);
            string rollups = Path.Combine(tmp.Path, DiagnosticsFormat.RollupsFolder);
            Directory.CreateDirectory(sessions);
            Directory.CreateDirectory(rollups);

            long hour = TickMinuteAggregator.FloorTo(DateTimeOffset.UtcNow.AddDays(-2).ToUnixTimeMilliseconds(), DiagnosticsFormat.HourMs);
            string tick = "{\"type\":\"tick\",\"t\":" + (hour + 60_000) + ",\"mod\":\"a\",\"ver\":\"1\",\"side\":\"client\",\"kind\":\"listener\",\"n\":2,\"sum_us\":10,\"max_us\":8,\"b\":[0,1,0,0,1]}";
            string earlierEvent = "{\"type\":\"event\",\"t\":5,\"name\":\"session_start\"}";

            // An earlier session, two closed parts: rolled up at this start, kept (under 7 days).
            string earlier = NewId(2, 0x0001);
            WriteGz(Path.Combine(sessions, DiagnosticsFileNames.PartFileName(earlier, 1, true)), HeaderLine(earlier, 1), earlierEvent, tick);
            WriteGz(Path.Combine(sessions, DiagnosticsFileNames.PartFileName(earlier, 2, true)), HeaderLine(earlier, 2), tick, "{\"type\":\"slow\",\"t\":1}");

            // A crashed session left a plain part with a cut last line: gzipped, then rolled up.
            string crashed = NewId(1, 0x0002);
            string crashedPlain = Path.Combine(sessions, DiagnosticsFileNames.PartFileName(crashed, 1, false));
            File.WriteAllText(crashedPlain, HeaderLine(crashed, 1) + "\n{\"type\":\"event\",\"t\":7,\"name\":\"world_leave\"}\n{\"type\":\"tick\",\"t\":12", new UTF8Encoding(false));

            // Rolled up 10 days ago: its parts go, its rollup stays.
            string expired = NewId(10, 0x0003);
            string expiredPart = Path.Combine(sessions, DiagnosticsFileNames.PartFileName(expired, 1, true));
            string expiredRollup = Path.Combine(rollups, DiagnosticsFileNames.RollupFileName(expired));
            WriteGz(expiredPart, HeaderLine(expired, 1));
            WriteGz(expiredRollup, "{\"type\":\"header\",\"t\":1,\"format\":1,\"kind\":\"rollup\",\"session\":\"" + expired + "\",\"resource\":{}}");

            // A 400-day-old rollup: deleted.
            string ancientRollup = Path.Combine(rollups, DiagnosticsFileNames.RollupFileName(NewId(400, 0x0004)));
            WriteGz(ancientRollup, "{\"type\":\"header\",\"t\":1}");

            string strayTmp = Path.Combine(sessions, DiagnosticsFileNames.PartFileName(earlier, 3, true) + DiagnosticsFileNames.TempSuffix);
            File.WriteAllText(strayTmp, "partial");
            string unrelated = Path.Combine(sessions, "readme.txt");
            File.WriteAllText(unrelated, "keep me");

            string current = NewId(0, 0x00ff);
            string earlierRollup = Path.Combine(rollups, DiagnosticsFileNames.RollupFileName(earlier));
            string crashedRollup = Path.Combine(rollups, DiagnosticsFileNames.RollupFileName(crashed));

            DiagnosticsWriter writer = new DiagnosticsWriter(tmp.Path, current, Resource(current), 50 * MB, null, null);
            writer.Start();
            bool done = WaitFor(() => File.Exists(earlierRollup) && File.Exists(crashedRollup) && !File.Exists(expiredPart) && !File.Exists(ancientRollup));
            Assert.True(writer.Stop(StopWaitMs));
            Assert.True(done, "startup maintenance did not finish in time");
            Assert.False(writer.Failed);

            // Crash leftovers compressed.
            Assert.False(File.Exists(crashedPlain));
            Assert.True(File.Exists(crashedPlain + ".gz"));
            Assert.False(File.Exists(strayTmp));
            Assert.True(File.Exists(unrelated));

            // Retention.
            Assert.True(File.Exists(expiredRollup));
            Assert.True(File.Exists(Path.Combine(sessions, DiagnosticsFileNames.PartFileName(earlier, 1, true))));
            Assert.False(File.Exists(Path.Combine(rollups, DiagnosticsFileNames.RollupFileName(current))));

            // The earlier session's rollup.
            List<string> lines = ReadGz(earlierRollup);
            JsonElement header = Parse(lines[0]);
            Assert.Equal("rollup", header.GetProperty("kind").GetString());
            Assert.Equal(earlier, header.GetProperty("session").GetString());
            Assert.False(header.TryGetProperty("part", out _));
            Assert.Equal(earlier, header.GetProperty("resource").GetProperty("session").GetString());
            Assert.Equal(earlierEvent, lines[1]);
            Assert.Equal(3, lines.Count);
            JsonElement tickHour = Parse(lines[2]);
            Assert.Equal("tick_hour", tickHour.GetProperty("type").GetString());
            Assert.Equal(hour, tickHour.GetProperty("t").GetInt64());
            Assert.Equal(2, tickHour.GetProperty("rows").GetInt32());
            Assert.Equal(4, tickHour.GetProperty("n").GetInt64());

            // The crashed session's rollup kept what parsed.
            List<string> crashedLines = ReadGz(crashedRollup);
            Assert.Equal(2, crashedLines.Count);
            Assert.Equal("{\"type\":\"event\",\"t\":7,\"name\":\"world_leave\"}", crashedLines[1]);
        }

        [Fact]
        public void Startup_LeavesSessionsOfAnotherRunningGameAlone()
        {
            if (!OperatingSystem.IsWindows()) return; // relies on Windows share-mode locking

            using ConfigTempFolder tmp = new ConfigTempFolder();
            string sessions = Path.Combine(tmp.Path, DiagnosticsFormat.SessionsFolder);
            string rollups = Path.Combine(tmp.Path, DiagnosticsFormat.RollupsFolder);
            Directory.CreateDirectory(sessions);

            string other = NewId(1, 0x0005);
            string otherPlain = Path.Combine(sessions, DiagnosticsFileNames.PartFileName(other, 1, false));
            File.WriteAllText(otherPlain, HeaderLine(other, 1) + "\n", new UTF8Encoding(false));

            string signal = NewId(2, 0x0006);
            WriteGz(Path.Combine(sessions, DiagnosticsFileNames.PartFileName(signal, 1, true)), HeaderLine(signal, 1));
            string signalRollup = Path.Combine(rollups, DiagnosticsFileNames.RollupFileName(signal));

            string current = NewId(0, 0x0007);
            using (FileStream held = new FileStream(otherPlain, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            {
                DiagnosticsWriter writer = new DiagnosticsWriter(tmp.Path, current, Resource(current), 50 * MB, null, null);
                writer.Start();
                bool done = WaitFor(() => File.Exists(signalRollup));
                Assert.True(writer.Stop(StopWaitMs));
                Assert.True(done, "startup maintenance did not finish in time");
            }

            Assert.True(File.Exists(otherPlain));
            Assert.False(File.Exists(otherPlain + ".gz"));
            Assert.False(File.Exists(Path.Combine(rollups, DiagnosticsFileNames.RollupFileName(other))));
        }

        [Fact]
        public void CurrentSessionOverCap_StopsRecordingOnce_LaterRecordsDropped()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            string id = NewId(0, 0x0008);
            ConcurrentQueue<string> logs = new ConcurrentQueue<string>();
            int failedCalls = 0;

            DiagnosticsWriter writer = new DiagnosticsWriter(tmp.Path, id, Resource(id), 100, logs.Enqueue, () => Interlocked.Increment(ref failedCalls));
            writer.Start();
            bool failed = WaitFor(() => writer.Failed);
            Assert.True(failed, "the writer did not stop at the cap");

            Assert.False(writer.TryEnqueue(new EventRecord { T = 1, Name = "late" }));
            Assert.True(writer.Stop(StopWaitMs));

            Assert.Equal(1, failedCalls);
            Assert.True(writer.Dropped >= 1);
            Assert.Single(logs, l => l.StartsWith("Diagnostics recording stopped", StringComparison.Ordinal));
        }

        [Fact]
        public void Rotation_PastEightMiB_NewPartWithItsOwnHeader_AllGzipped_NothingLost()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            string id = NewId(0, 0x0009);
            const int count = 9000;
            string msg = new string('x', 1000);

            DiagnosticsWriter writer = new DiagnosticsWriter(tmp.Path, id, Resource(id), 50 * MB, null, null);
            string sessions = Path.Combine(tmp.Path, DiagnosticsFormat.SessionsFolder);
            string p1 = Path.Combine(sessions, DiagnosticsFileNames.PartFileName(id, 1, true));
            string p2 = Path.Combine(sessions, DiagnosticsFileNames.PartFileName(id, 2, true));
            int rotated = 0;
            bool rotatedAfterGzip = false;
            writer.OnRotated = () =>
            {
                Interlocked.Increment(ref rotated);
                rotatedAfterGzip = File.Exists(p1) && File.Exists(Path.Combine(sessions, DiagnosticsFileNames.PartFileName(id, 2, false)));
            };

            writer.Start();
            for (int i = 0; i < count; i++)
            {
                Assert.True(writer.TryEnqueue(new LogRecord { T = i, Src = "client", Lvl = "event", Msg = msg }));
            }

            Assert.True(writer.Stop(StopWaitMs));
            Assert.False(writer.Failed);
            Assert.Equal(0, writer.Dropped);
            Assert.Equal(1, rotated);
            Assert.True(rotatedAfterGzip, "OnRotated ran before part 1 was gzipped and part 2 opened");

            Assert.Equal(2, Directory.GetFiles(sessions).Length);

            List<string> first = ReadGz(p1);
            List<string> second = ReadGz(p2);
            Assert.Equal(1, Parse(first[0]).GetProperty("part").GetInt32());
            Assert.Equal(2, Parse(second[0]).GetProperty("part").GetInt32());

            long firstBytes = 0;
            foreach (string line in first) firstBytes += Encoding.UTF8.GetByteCount(line) + 1;
            Assert.True(firstBytes <= DiagnosticsFormat.RotateBytes, "part 1 is " + firstBytes + " bytes");

            long expected = 0;
            foreach (List<string> part in new[] { first, second })
            {
                for (int i = 1; i < part.Count; i++)
                {
                    Assert.Equal(expected++, Parse(part[i]).GetProperty("t").GetInt64());
                }
            }

            Assert.Equal(count, expected);
        }

        [Fact]
        public void OnStarted_Once_AfterFirstPartOpen_AndStartupMaintenance()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            string id = NewId(0, 0x0101);
            string oldId = NewId(1, 0x0102);
            string sessions = Path.Combine(tmp.Path, DiagnosticsFormat.SessionsFolder);
            string rollups = Path.Combine(tmp.Path, DiagnosticsFormat.RollupsFolder);
            WriteGz(Path.Combine(sessions, DiagnosticsFileNames.PartFileName(oldId, 1, true)), HeaderLine(oldId, 1));

            int started = 0;
            bool partOpen = false;
            bool rolledUp = false;
            DiagnosticsWriter writer = new DiagnosticsWriter(tmp.Path, id, Resource(id), 50 * MB, null, null);
            writer.OnStarted = () =>
            {
                Interlocked.Increment(ref started);
                partOpen = File.Exists(Path.Combine(sessions, DiagnosticsFileNames.PartFileName(id, 1, false)));
                rolledUp = File.Exists(Path.Combine(rollups, DiagnosticsFileNames.RollupFileName(oldId)));
            };

            writer.Start();
            Assert.True(WaitFor(() => Volatile.Read(ref started) > 0));
            Assert.True(writer.Stop(StopWaitMs));

            Assert.Equal(1, started);
            Assert.True(partOpen);
            Assert.True(rolledUp);
        }

        [Fact]
        public void OnPulse_AboutEverySecond_WithUnixNow_RecordsWritten()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            string id = NewId(0, 0x0201);
            ConcurrentQueue<long> stamps = new ConcurrentQueue<long>();

            DiagnosticsWriter writer = new DiagnosticsWriter(tmp.Path, id, Resource(id), 50 * MB, null, null);
            writer.OnPulse = now =>
            {
                stamps.Enqueue(now);
                return stamps.Count == 1
                    ? new DiagRecord[] { new LogRecord { T = now, Src = "client", Lvl = "error", Msg = "pulse", Count = 3, FirstT = now - 10 } }
                    : null;
            };

            long before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            writer.Start();
            Assert.True(WaitFor(() => stamps.Count >= 2));
            Assert.True(writer.Stop(StopWaitMs));
            long after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            long[] seen = stamps.ToArray();
            Assert.InRange(seen[0], before, after);
            Assert.True(seen[1] - seen[0] >= 900, "pulses " + (seen[1] - seen[0]) + " ms apart");

            List<string> lines = ReadGz(Path.Combine(tmp.Path, DiagnosticsFormat.SessionsFolder, DiagnosticsFileNames.PartFileName(id, 1, true)));
            JsonElement pulse = Parse(Assert.Single(lines, l => l.Contains("\"msg\":\"pulse\"")));
            Assert.Equal(3, pulse.GetProperty("count").GetInt64());
            Assert.Equal(seen[0] - 10, pulse.GetProperty("first_t").GetInt64());
        }

        [Fact]
        public void HookThatThrows_IsLogged_WriterKeepsGoing()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            string id = NewId(0, 0x0301);
            ConcurrentQueue<string> logs = new ConcurrentQueue<string>();
            int pulses = 0;

            DiagnosticsWriter writer = new DiagnosticsWriter(tmp.Path, id, Resource(id), 50 * MB, logs.Enqueue, null);
            writer.OnStarted = () => throw new InvalidOperationException("start boom");
            writer.OnPulse = _ =>
            {
                Interlocked.Increment(ref pulses);
                throw new InvalidOperationException("pulse boom");
            };

            writer.Start();
            Assert.True(WaitFor(() => Volatile.Read(ref pulses) >= 2));
            Assert.True(writer.TryEnqueue(new EventRecord { T = 1, Name = "after" }));
            Assert.True(writer.Stop(StopWaitMs));

            Assert.False(writer.Failed);
            Assert.Contains(logs, l => l.Contains("start boom"));
            Assert.Contains(logs, l => l.Contains("pulse boom"));
            List<string> lines = ReadGz(Path.Combine(tmp.Path, DiagnosticsFormat.SessionsFolder, DiagnosticsFileNames.PartFileName(id, 1, true)));
            Assert.Contains(lines, l => l.Contains("\"name\":\"after\""));
        }

        [Fact]
        public void RequestFlush_WritesQueuedRecordsToTheLivePart_FlushCountGoesUp()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            string id = NewId(0, 0x0401);
            int started = 0;

            DiagnosticsWriter writer = new DiagnosticsWriter(tmp.Path, id, Resource(id), 50 * MB, null, null);
            writer.OnStarted = () => Interlocked.Increment(ref started);
            writer.Start();
            Assert.True(WaitFor(() => Volatile.Read(ref started) > 0));
            Assert.Equal(0, writer.FlushCount);

            Assert.True(writer.TryEnqueue(new EventRecord { T = 1, Name = "flushed" }));
            writer.RequestFlush();
            Assert.True(WaitFor(() => writer.FlushCount >= 1));

            string plain = Path.Combine(tmp.Path, DiagnosticsFormat.SessionsFolder, DiagnosticsFileNames.PartFileName(id, 1, false));
            string text;
            using (FileStream file = new FileStream(plain, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader reader = new StreamReader(file, Encoding.UTF8))
            {
                text = reader.ReadToEnd();
            }

            Assert.StartsWith("{\"type\":\"header\"", text);
            Assert.Contains("\"name\":\"flushed\"", text);

            writer.RequestFlush();
            Assert.True(WaitFor(() => writer.FlushCount >= 2));

            Assert.True(writer.Stop(StopWaitMs));
            Assert.False(writer.Failed);
        }

        [Fact]
        public void RequestFlush_BeforeStart_NeverBlocks()
        {
            using ConfigTempFolder tmp = new ConfigTempFolder();
            DiagnosticsWriter writer = new DiagnosticsWriter(tmp.Path, NewId(0, 0x0501), null, 0, null, null);

            writer.RequestFlush();

            Assert.Equal(0, writer.FlushCount);
            Assert.True(writer.Stop(0));
        }
    }
}
