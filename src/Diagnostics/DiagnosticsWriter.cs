using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace BetterMods.Diagnostics
{
    /// <summary>
    /// BCL-only, game-free (test-linkable with a temp folder): the background writer of one recording
    /// session. Game threads only ever call <see cref="TryEnqueue"/> - a lock-free queue bounded at
    /// <see cref="DiagnosticsFormat.QueueCapacity"/>; a full queue drops the record and counts it, it never
    /// blocks. Everything else happens on the writer's own background thread:
    /// <list type="bullet">
    /// <item>the session part file (<c>sessions\&lt;id&gt;.pNNN.jsonl</c>, header first), rotated and
    /// gzipped past <see cref="DiagnosticsFormat.RotateBytes"/> and at the end;</item>
    /// <item>a flush to the OS every <see cref="DiagnosticsFormat.FlushIntervalMs"/>;</item>
    /// <item>the <see cref="OnMinute"/> hook about once a minute (performance sample, rate-limited
    /// leftovers) and once more, with <c>final</c> true, when stopping; the <see cref="OnPulse"/> hook about
    /// once a second (tick minutes a quiet thread left open, folded log repeats); <see cref="OnStarted"/>
    /// and <see cref="OnRotated"/> (the recorder refreshes the viewer and the data bundle there);</item>
    /// <item>startup maintenance: gzip of parts a crashed session left plain, hourly rollups of every
    /// earlier session that has none, then retention and the disk cap
    /// (<see cref="RetentionPlanner"/>); the cap is checked again after every rotation and whenever the
    /// running estimate passes it.</item>
    /// </list>
    /// Any IO error (disk full included) stops the writer for good: <c>onFailed</c> runs once and the
    /// problem is logged once. Files another running game holds open are left alone.
    /// </summary>
    public sealed class DiagnosticsWriter
    {
        [ThreadStatic] private static bool isWriterThread;

        /// <summary>True on the writer's own thread (the game log capture ignores lines logged there).</summary>
        public static bool IsWriterThread => isWriterThread;

        private static readonly byte[] Newline = { (byte)'\n' };

        private readonly string root;
        private readonly string sessionsDir;
        private readonly string rollupsDir;
        private readonly string sessionId;
        private readonly SessionResource resource;
        private readonly long capBytes;
        private readonly Action<string> log;
        private readonly Action onFailed;

        private readonly ConcurrentQueue<DiagRecord> queue = new ConcurrentQueue<DiagRecord>();
        private readonly ManualResetEventSlim wake = new ManualResetEventSlim(false);
        private readonly DiagnosticsLineSerializer serializer = new DiagnosticsLineSerializer();

        private int queued;
        private long dropped;
        private long droppedSinceSample;
        private volatile bool stopRequested;
        private volatile bool failed;
        private Thread thread;

        private FileStream stream;
        private string partPath;
        private int part;
        private long partBytes;
        private long closedSessionBytes;
        private long otherBytes;

        public DiagnosticsWriter(string root, string sessionId, SessionResource resource, long capBytes, Action<string> log, Action onFailed)
        {
            this.root = root;
            sessionsDir = Path.Combine(root, DiagnosticsFormat.SessionsFolder);
            rollupsDir = Path.Combine(root, DiagnosticsFormat.RollupsFolder);
            this.sessionId = sessionId;
            this.resource = resource;
            this.capBytes = capBytes > 0 ? capBytes : DiagnosticsSettings.DefaultMaxDiskMB * 1024L * 1024L;
            this.log = log;
            this.onFailed = onFailed;
        }

        /// <summary>
        /// Writer thread: called about once a minute with the Unix ms time, and once more with <c>final</c>
        /// true when stopping; whatever it returns is written. Must not throw (a throw is caught and logged).
        /// </summary>
        public Func<long, bool, IEnumerable<DiagRecord>> OnMinute;

        /// <summary>Writer thread: after a queued record was written, extra records it implies (e.g. mod changes at a world join).</summary>
        public Func<DiagRecord, IEnumerable<DiagRecord>> AfterRecord;

        /// <summary>
        /// Writer thread: about once a second with the Unix ms time (not when stopping - the final minute hook
        /// covers that); whatever it returns is written. For work that must not wait a minute: tick minutes
        /// whose owner thread went quiet, folded log repeats whose window passed. Must not throw.
        /// </summary>
        public Func<long, IEnumerable<DiagRecord>> OnPulse;

        /// <summary>Writer thread: once, after the first part is open and the start-up maintenance (rollups, retention) ran.</summary>
        public Action OnStarted;

        /// <summary>Writer thread: after a part was closed, gzipped and the next one opened.</summary>
        public Action OnRotated;

        private long flushRequested;
        private long flushCount;

        /// <summary>Times the writer flushed its part to the OS on request (<see cref="RequestFlush"/>).</summary>
        public long FlushCount => Interlocked.Read(ref flushCount);

        /// <summary>
        /// Any thread: asks the writer to write what is queued and flush the part to the OS now (instead of within
        /// <see cref="DiagnosticsFormat.FlushIntervalMs"/>); <see cref="FlushCount"/> goes up once done. Never blocks.
        /// </summary>
        public void RequestFlush()
        {
            Interlocked.Exchange(ref flushRequested, 1);
            Nudge();
        }

        public string RootDirectory => root;
        public string SessionId => sessionId;

        /// <summary>Records dropped because the queue was full or the writer had stopped, this session.</summary>
        public long Dropped => Interlocked.Read(ref dropped);

        public bool Failed => failed;

        /// <summary>Queue drops since the last call (for the next <c>perf</c> record).</summary>
        public long TakeDroppedSinceSample() => Interlocked.Exchange(ref droppedSinceSample, 0);

        /// <summary>Any thread; never blocks, never throws. False when the record was dropped.</summary>
        public bool TryEnqueue(DiagRecord record)
        {
            if (record == null) return false;

            if (failed)
            {
                Interlocked.Increment(ref dropped);
                return false;
            }

            if (Interlocked.Increment(ref queued) > DiagnosticsFormat.QueueCapacity)
            {
                Interlocked.Decrement(ref queued);
                Interlocked.Increment(ref dropped);
                Interlocked.Increment(ref droppedSinceSample);
                return false;
            }

            queue.Enqueue(record);
            return true;
        }

        public void Start()
        {
            thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "BetterMods diagnostics writer",
                Priority = ThreadPriority.BelowNormal
            };
            thread.Start();
        }

        /// <summary>Asks the writer to write what is queued, run the final hook, close and gzip; waits up to <paramref name="waitMs"/>.</summary>
        public bool Stop(int waitMs)
        {
            stopRequested = true;
            wake.Set();

            try
            {
                return thread == null || thread.Join(waitMs);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Wakes the writer early (records are otherwise picked up within half a second).</summary>
        public void Nudge()
        {
            try
            {
                wake.Set();
            }
            catch (Exception)
            {
                // Disposed or similar: the writer is gone anyway.
            }
        }

        // ================================================================ writer thread

        private void Run()
        {
            isWriterThread = true;

            try
            {
                Directory.CreateDirectory(sessionsDir);
                Directory.CreateDirectory(rollupsDir);

                part = 1;
                OpenPart();
                if (!failed) Maintain();
                if (!failed) RunAction(OnStarted, "start");

                long nextFlush = Environment.TickCount64 + DiagnosticsFormat.FlushIntervalMs;
                long nextMinute = Environment.TickCount64 + DiagnosticsFormat.PerfIntervalMs;
                long nextPulse = Environment.TickCount64 + 1000;

                while (!failed)
                {
                    bool stopping = stopRequested;
                    Drain();

                    long now = Environment.TickCount64;
                    if (!stopping && now >= nextPulse)
                    {
                        nextPulse = now + 1000;
                        RunPulseHook();
                    }

                    if (!stopping && now >= nextMinute)
                    {
                        nextMinute = now + DiagnosticsFormat.PerfIntervalMs;
                        RunMinuteHook(false);
                    }

                    if (stopping)
                    {
                        Drain();
                        RunMinuteHook(true);
                        ClosePart(compress: true);
                        break;
                    }

                    if (Interlocked.Exchange(ref flushRequested, 0) != 0)
                    {
                        Drain();
                        Flush();
                        Interlocked.Increment(ref flushCount);
                    }

                    if (now >= nextFlush)
                    {
                        nextFlush = now + DiagnosticsFormat.FlushIntervalMs;
                        Flush();
                        CheckCap(force: false);
                    }

                    wake.Wait(500);
                    wake.Reset();
                }
            }
            catch (Exception e)
            {
                Fail("the diagnostics writer stopped: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private void Drain()
        {
            while (queue.TryDequeue(out DiagRecord record))
            {
                Interlocked.Decrement(ref queued);
                if (failed) continue;

                Write(record);

                Func<DiagRecord, IEnumerable<DiagRecord>> after = AfterRecord;
                if (after == null) continue;

                IEnumerable<DiagRecord> extra = null;
                try
                {
                    extra = after(record);
                }
                catch (Exception e)
                {
                    Log("a diagnostics hook failed: " + e.Message);
                }

                if (extra == null) continue;
                foreach (DiagRecord more in extra) Write(more);
            }
        }

        private void RunPulseHook()
        {
            Func<long, IEnumerable<DiagRecord>> hook = OnPulse;
            if (hook == null) return;

            try
            {
                IEnumerable<DiagRecord> records = hook(NowUnixMs());
                if (records == null) return;

                foreach (DiagRecord record in records) Write(record);
            }
            catch (Exception e)
            {
                Log("the diagnostics pulse hook failed: " + e.Message);
            }
        }

        private void RunAction(Action action, string what)
        {
            if (action == null) return;

            try
            {
                action();
            }
            catch (Exception e)
            {
                Log("the diagnostics " + what + " hook failed: " + e.Message);
            }
        }

        private void RunMinuteHook(bool final)
        {
            Func<long, bool, IEnumerable<DiagRecord>> hook = OnMinute;
            if (hook == null) return;

            try
            {
                IEnumerable<DiagRecord> records = hook(NowUnixMs(), final);
                if (records == null) return;

                foreach (DiagRecord record in records) Write(record);
            }
            catch (Exception e)
            {
                Log("the diagnostics minute hook failed: " + e.Message);
            }
        }

        private void Write(DiagRecord record)
        {
            if (failed || record == null || stream == null) return;

            try
            {
                ReadOnlyMemory<byte> line = serializer.Serialize(record);

                if (partBytes > 0 && partBytes + line.Length + 1 > DiagnosticsFormat.RotateBytes)
                {
                    Rotate();
                    if (failed || stream == null) return;
                    line = serializer.Serialize(record);
                }

                stream.Write(line.Span);
                stream.Write(Newline, 0, 1);
                partBytes += line.Length + 1;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ObjectDisposedException)
            {
                Fail("could not write " + partPath + " (" + e.Message + ")");
            }
        }

        private void OpenPart()
        {
            try
            {
                partPath = Path.Combine(sessionsDir, DiagnosticsFileNames.PartFileName(sessionId, part, compressed: false));
                stream = new FileStream(partPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536);
                partBytes = 0;

                // Write directly: the header must be the first line, and Write would see partBytes == 0.
                ReadOnlyMemory<byte> header = serializer.Serialize(new HeaderRecord
                {
                    T = NowUnixMs(),
                    FileKind = HeaderRecord.FileKindSession,
                    Session = sessionId,
                    Part = part,
                    Resource = resource
                });
                stream.Write(header.Span);
                stream.Write(Newline, 0, 1);
                partBytes = header.Length + 1;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Fail("could not create " + partPath + " (" + e.Message + ")");
            }
        }

        private void Rotate()
        {
            ClosePart(compress: true);
            if (failed) return;

            part++;
            OpenPart();
            if (!failed) CheckCap(force: true);
            if (!failed) RunAction(OnRotated, "rotation");
        }

        private void ClosePart(bool compress)
        {
            FileStream current = stream;
            stream = null;
            if (current == null) return;

            try
            {
                current.Flush();
                current.Dispose();
                closedSessionBytes += compress ? GzipFile(partPath) : partBytes;
                partBytes = 0;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
            {
                Fail("could not close " + partPath + " (" + e.Message + ")");
            }
        }

        private void Flush()
        {
            try
            {
                stream?.Flush();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ObjectDisposedException)
            {
                Fail("could not write " + partPath + " (" + e.Message + ")");
            }
        }

        /// <summary>Compresses <paramref name="plainPath"/> to <c>&lt;plainPath&gt;.gz</c> (via a .tmp, then a move) and deletes it. Returns the gz size.</summary>
        private static long GzipFile(string plainPath)
        {
            string gzPath = plainPath + ".gz";
            string tmpPath = gzPath + DiagnosticsFileNames.TempSuffix;

            try
            {
                using (FileStream input = new FileStream(plainPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536))
                using (FileStream output = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                using (GZipStream gzip = new GZipStream(output, CompressionLevel.Optimal))
                {
                    input.CopyTo(gzip);
                }

                File.Move(tmpPath, gzPath, overwrite: true);
                File.Delete(plainPath);
                return new FileInfo(gzPath).Length;
            }
            catch (Exception)
            {
                TryDelete(tmpPath);
                throw;
            }
        }

        // ================================================================ maintenance

        private void Maintain()
        {
            HashSet<string> protectedSessions = new HashSet<string>(StringComparer.Ordinal);
            Dictionary<string, List<(int Part, string Path, bool Compressed)>> sessions = ScanSessions();

            // 1. Plain parts of other sessions: a crash, or another game running right now.
            foreach (KeyValuePair<string, List<(int Part, string Path, bool Compressed)>> session in sessions)
            {
                if (session.Key == sessionId) continue;

                foreach ((int _, string path, bool compressed) in session.Value)
                {
                    if (compressed) continue;

                    if (!IsUnused(path))
                    {
                        protectedSessions.Add(session.Key);
                        continue;
                    }

                    try
                    {
                        GzipFile(path);
                    }
                    catch (Exception e)
                    {
                        Log("could not compress " + path + " (" + e.Message + ")");
                        protectedSessions.Add(session.Key);
                    }
                }
            }

            DeleteStrayTemps(sessionsDir);
            DeleteStrayTemps(rollupsDir);

            // 2. Hourly rollups of every earlier session that has none yet.
            sessions = ScanSessions();
            HashSet<string> rolledUp = ScanRollups();
            List<string> ids = new List<string>(sessions.Keys);
            ids.Sort(StringComparer.Ordinal);

            foreach (string id in ids)
            {
                if (failed || stopRequested) break;
                if (id == sessionId || protectedSessions.Contains(id) || rolledUp.Contains(id)) continue;

                if (BuildRollup(id, sessions[id])) rolledUp.Add(id);
                Drain();
            }

            // 3. Retention and the cap.
            CheckCap(force: true, protectedSessions, rolledUp);
        }

        private bool BuildRollup(string id, List<(int Part, string Path, bool Compressed)> parts)
        {
            HourlyRollup rollup = new HourlyRollup();
            parts.Sort((a, b) => a.Part.CompareTo(b.Part));

            foreach ((int _, string path, bool compressed) in parts)
            {
                if (!compressed) continue;

                try
                {
                    using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
                    using GZipStream gzip = new GZipStream(file, CompressionMode.Decompress);
                    using StreamReader reader = new StreamReader(gzip);

                    string line;
                    while ((line = reader.ReadLine()) != null) rollup.AddLine(line);
                }
                catch (Exception)
                {
                    // A truncated part (crash mid-write): keep what was read, carry on with the next part.
                }
            }

            string target = Path.Combine(rollupsDir, DiagnosticsFileNames.RollupFileName(id));
            string tmp = target + DiagnosticsFileNames.TempSuffix;

            try
            {
                using (FileStream output = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                using (GZipStream gzip = new GZipStream(output, CompressionLevel.Optimal))
                using (StreamWriter writer = new StreamWriter(gzip, new System.Text.UTF8Encoding(false)))
                {
                    writer.NewLine = "\n";
                    foreach (string line in rollup.Build(id, NowUnixMs())) writer.WriteLine(line);
                }

                File.Move(tmp, target, overwrite: true);
                return true;
            }
            catch (Exception e)
            {
                TryDelete(tmp);
                if (e is IOException && IsDiskFull((IOException)e)) Fail("the disk is full (" + e.Message + ")");
                else Log("could not write the rollup of session " + id + " (" + e.Message + ")");
                return false;
            }
        }

        private void CheckCap(bool force) => CheckCap(force, null, null);

        private void CheckCap(bool force, HashSet<string> protectedSessions, HashSet<string> rolledUp)
        {
            if (failed) return;
            if (!force && otherBytes + closedSessionBytes + partBytes <= capBytes) return;

            try
            {
                rolledUp ??= ScanRollups();

                // The runtime checks (rotation, estimate past the cap) get no set from Maintain: a session whose
                // plain part another running game still holds open is never deleted, whenever we look.
                protectedSessions ??= new HashSet<string>(StringComparer.Ordinal);

                List<RetentionFile> files = new List<RetentionFile>();
                foreach (KeyValuePair<string, List<(int Part, string Path, bool Compressed)>> session in ScanSessions())
                {
                    foreach ((int _, string path, bool compressed) in session.Value)
                    {
                        if (!compressed && session.Key != sessionId && !protectedSessions.Contains(session.Key) && !IsUnused(path))
                        {
                            protectedSessions.Add(session.Key);
                        }

                        long size = SafeLength(path);
                        if (string.Equals(path, partPath, StringComparison.OrdinalIgnoreCase)) size = Math.Max(size, partBytes);
                        files.Add(new RetentionFile { Path = path, Kind = RetentionFile.KindSession, SessionId = session.Key, Size = size });
                    }
                }

                foreach (string path in SafeFiles(rollupsDir))
                {
                    if (DiagnosticsFileNames.TryParseRollup(Path.GetFileName(path), out string id))
                    {
                        files.Add(new RetentionFile { Path = path, Kind = RetentionFile.KindRollup, SessionId = id, Size = SafeLength(path) });
                    }
                }

                RetentionPlan plan = RetentionPlanner.Plan(files, NowUnixMs(), capBytes, sessionId, rolledUp, protectedSessions);
                foreach (RetentionFile file in plan.Delete) TryDelete(file.Path);

                long current = 0;
                foreach (RetentionFile file in files)
                {
                    if (file.SessionId == sessionId) current += file.Size;
                }

                otherBytes = Math.Max(0, plan.RemainingBytes - current);

                if (plan.OverCap)
                {
                    Fail("this session reached the MaxDiskMB cap (" + (capBytes / (1024 * 1024)) + " MB); recording stopped for this launch");
                }
            }
            catch (Exception e)
            {
                Log("the diagnostics clean-up failed: " + e.Message);
            }
        }

        private Dictionary<string, List<(int Part, string Path, bool Compressed)>> ScanSessions()
        {
            Dictionary<string, List<(int, string, bool)>> sessions = new Dictionary<string, List<(int, string, bool)>>(StringComparer.Ordinal);

            foreach (string path in SafeFiles(sessionsDir))
            {
                if (!DiagnosticsFileNames.TryParsePart(Path.GetFileName(path), out string id, out int number, out bool compressed)) continue;

                if (!sessions.TryGetValue(id, out List<(int, string, bool)> list))
                {
                    list = new List<(int, string, bool)>();
                    sessions[id] = list;
                }

                list.Add((number, path, compressed));
            }

            return sessions;
        }

        private HashSet<string> ScanRollups()
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (string path in SafeFiles(rollupsDir))
            {
                if (DiagnosticsFileNames.TryParseRollup(Path.GetFileName(path), out string id)) ids.Add(id);
            }

            return ids;
        }

        private static List<string> SafeFiles(string directory)
        {
            List<string> result = new List<string>();
            try
            {
                if (Directory.Exists(directory)) result.AddRange(Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly));
            }
            catch (Exception)
            {
                // Nothing listed.
            }

            return result;
        }

        private static void DeleteStrayTemps(string directory)
        {
            foreach (string path in SafeFiles(directory))
            {
                if (path.EndsWith(DiagnosticsFileNames.TempSuffix, StringComparison.Ordinal) && IsUnused(path)) TryDelete(path);
            }
        }

        /// <summary>True when nobody holds the file open (an exclusive open succeeds).</summary>
        private static bool IsUnused(string path)
        {
            try
            {
                using FileStream probe = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static long SafeLength(string path)
        {
            try
            {
                return new FileInfo(path).Length;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static bool TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>ERROR_DISK_FULL (0x70) / ERROR_HANDLE_DISK_FULL (0x27) on Windows, ENOSPC (28) elsewhere.</summary>
        private static bool IsDiskFull(IOException e)
        {
            int code = e.HResult & 0xFFFF;
            return code == 0x70 || code == 0x27 || code == 28;
        }

        private void Fail(string reason)
        {
            if (failed) return;
            failed = true;

            try
            {
                stream?.Dispose();
            }
            catch (Exception)
            {
                // Already broken.
            }

            stream = null;
            Log("Diagnostics recording stopped: " + reason + ".");

            try
            {
                onFailed?.Invoke();
            }
            catch (Exception)
            {
                // The recorder's own switch-off must not take the writer thread with it.
            }

            // Whatever is still queued is dropped.
            while (queue.TryDequeue(out DiagRecord _))
            {
                Interlocked.Decrement(ref queued);
                Interlocked.Increment(ref dropped);
            }
        }

        private void Log(string message)
        {
            try
            {
                log?.Invoke(message);
            }
            catch (Exception)
            {
                // Logging must not break the writer.
            }
        }

        private static long NowUnixMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }
}
