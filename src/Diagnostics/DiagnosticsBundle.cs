using System;
using System.Buffers;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace BetterMods.Diagnostics
{
    /// <summary>One file the bundle may carry: a session part or a rollup.</summary>
    public sealed class BundleSource
    {
        /// <summary>Path inside the bundle, forward slashes, always ending in <c>.gz</c> (e.g. <c>sessions/&lt;id&gt;.p001.jsonl.gz</c>).</summary>
        public string BundlePath;

        public string FullPath;
        public bool Rollup;
        public string SessionId;
        public int Part;

        /// <summary>A part still being written (or left by a crash): gzipped when bundled.</summary>
        public bool Plain;

        /// <summary>Size of the gzip bytes: the file's length, or for a plain part the size once compressed.</summary>
        public long GzBytes;

        /// <summary>A plain part's gzip, made while planning (so its size is known); null for <c>.gz</c> files.</summary>
        public byte[] Gzipped;
    }

    /// <summary>What a bundle generation did.</summary>
    public sealed class BundleResult
    {
        public int Files;
        public int Available;
        public long Base64Bytes;
        public bool Truncated;
    }

    /// <summary>
    /// BCL-only, game-free (test-linkable with a temp folder): the viewer's data bundle,
    /// <c>&lt;Diagnostics&gt;\diagnostics-data.js</c> (<c>docs\DIAGNOSTICS-FORMAT.md</c>, "Data bundle"):
    /// <code>window.BETTERMODS_DIAG = {"format":1,"folder":"...","generated":&lt;unix ms&gt;,"files":[{"path":"...","bytes":N,"b64":"..."}],"truncated":false};</code>
    /// <list type="bullet">
    /// <item>Every entry is gzip: <c>.gz</c> files as they are, plain (live) parts compressed on the fly.</item>
    /// <item>Order: rollups, then session parts; each newest first (session id descending, then part
    /// descending). The longest prefix of that order whose base64 fits <c>budget</c> is taken;
    /// <c>truncated</c> is true when anything was left out (or vanished while bundling).</item>
    /// <item>Safe to embed as a script: strings go through the default <c>System.Text.Json</c> encoder (so
    /// <c>&lt;</c>, <c>&gt;</c>, <c>&amp;</c>, U+2028 / U+2029 and all non-ASCII come out as <c>\uXXXX</c>); base64
    /// has no character that needs escaping.</item>
    /// <item>Written via <c>diagnostics-data.js.tmp</c> and a replace; never throws.</item>
    /// </list>
    /// <see cref="Request"/> runs generations on one background thread at a time (requests during a run
    /// coalesce into one more run); <see cref="RunNow"/> is the bounded synchronous form for the exit.
    /// </summary>
    public static class DiagnosticsBundle
    {
        private const string Prefix = "window.BETTERMODS_DIAG = ";
        private const int ReadChunk = 3 * 16 * 1024;

        // ================================================================ planning (pure)

        /// <summary>Base64 length of <paramref name="bytes"/> bytes (padded).</summary>
        public static long Base64Length(long bytes) => bytes <= 0 ? 0 : (bytes + 2) / 3 * 4;

        /// <summary>
        /// The bundle order: rollups first, then session parts; within each, session id descending (ids sort
        /// chronologically), then part number descending. A plain part whose <c>.gz</c> also exists (caught mid
        /// compression) is dropped. A new list; the input is not changed.
        /// </summary>
        public static List<BundleSource> Order(IEnumerable<BundleSource> sources)
        {
            List<BundleSource> list = new List<BundleSource>();
            HashSet<string> gzParts = new HashSet<string>(StringComparer.Ordinal);

            if (sources == null) return list;

            foreach (BundleSource source in sources)
            {
                if (source == null) continue;
                list.Add(source);
                if (!source.Rollup && !source.Plain) gzParts.Add(source.SessionId + "|" + source.Part);
            }

            list.RemoveAll(s => !s.Rollup && s.Plain && gzParts.Contains(s.SessionId + "|" + s.Part));

            list.Sort((a, b) =>
            {
                if (a.Rollup != b.Rollup) return a.Rollup ? -1 : 1;
                int bySession = string.CompareOrdinal(b.SessionId, a.SessionId);
                return bySession != 0 ? bySession : b.Part.CompareTo(a.Part);
            });

            return list;
        }

        /// <summary>How many leading entries of <paramref name="gzSizes"/> fit in <paramref name="budgetBase64"/> characters of base64.</summary>
        public static int FitPrefix(IReadOnlyList<long> gzSizes, long budgetBase64)
        {
            if (gzSizes == null) return 0;

            long total = 0;
            for (int i = 0; i < gzSizes.Count; i++)
            {
                total += Base64Length(gzSizes[i]);
                if (total > budgetBase64) return i;
            }

            return gzSizes.Count;
        }

        /// <summary>A JSON string literal (quotes included) with the default, script-safe escaping.</summary>
        public static string JsonString(string value)
        {
            return "\"" + JsonEncodedText.Encode(value ?? "").ToString() + "\"";
        }

        // ================================================================ files

        /// <summary>The session parts and rollups under <paramref name="root"/> (no IO beyond listing and lengths). Never throws.</summary>
        public static List<BundleSource> Scan(string root)
        {
            List<BundleSource> result = new List<BundleSource>();
            if (string.IsNullOrEmpty(root)) return result;

            foreach (string path in SafeFiles(Path.Combine(root, DiagnosticsFormat.SessionsFolder)))
            {
                string name = Path.GetFileName(path);
                if (!DiagnosticsFileNames.TryParsePart(name, out string id, out int part, out bool compressed)) continue;

                result.Add(new BundleSource
                {
                    BundlePath = DiagnosticsFormat.SessionsFolder + "/" + DiagnosticsFileNames.PartFileName(id, part, compressed: true),
                    FullPath = path,
                    SessionId = id,
                    Part = part,
                    Plain = !compressed,
                    GzBytes = compressed ? SafeLength(path) : 0
                });
            }

            foreach (string path in SafeFiles(Path.Combine(root, DiagnosticsFormat.RollupsFolder)))
            {
                string name = Path.GetFileName(path);
                if (!DiagnosticsFileNames.TryParseRollup(name, out string id)) continue;

                result.Add(new BundleSource
                {
                    BundlePath = DiagnosticsFormat.RollupsFolder + "/" + name,
                    FullPath = path,
                    Rollup = true,
                    SessionId = id,
                    GzBytes = SafeLength(path)
                });
            }

            return result;
        }

        /// <summary>
        /// Writes <c>&lt;root&gt;\diagnostics-data.js</c> from the files under <paramref name="root"/>. False (with
        /// <paramref name="error"/>) when it could not, or when <paramref name="cancelled"/> said stop - the old
        /// bundle then stays. Never throws.
        /// </summary>
        public static bool Generate(string root, long nowUnixMs, long budgetBase64, Func<bool> cancelled, out BundleResult result, out string error)
        {
            result = new BundleResult();
            error = null;
            if (string.IsNullOrEmpty(root))
            {
                error = "no Diagnostics folder";
                return false;
            }

            string target = Path.Combine(root, DiagnosticsFormat.DataFileName);
            string tmp = target + DiagnosticsFileNames.TempSuffix;

            try
            {
                Directory.CreateDirectory(root);

                List<BundleSource> ordered = Order(Scan(root));
                result.Available = ordered.Count;

                // Sizes first: a plain part has to be compressed to know what it costs.
                List<long> sizes = new List<long>(ordered.Count);
                long running = 0;
                foreach (BundleSource source in ordered)
                {
                    if (cancelled != null && cancelled()) return Cancel(tmp, out error);

                    // Past the budget nothing more is taken, so do not compress what would not fit anyway.
                    if (source.Plain && running <= budgetBase64)
                    {
                        source.Gzipped = GzipPlain(source.FullPath);
                        source.GzBytes = source.Gzipped?.Length ?? 0;
                    }

                    sizes.Add(source.GzBytes);
                    running += Base64Length(source.GzBytes);
                }

                int take = FitPrefix(sizes, budgetBase64);
                bool truncated = take < ordered.Count;

                using (FileStream output = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                {
                    WriteAscii(output, Prefix + "{\"format\":" + DiagnosticsFormat.BundleFormat +
                                       ",\"folder\":" + JsonString(Path.GetFullPath(root)) +
                                       ",\"generated\":" + nowUnixMs +
                                       ",\"files\":[");

                    bool first = true;
                    for (int i = 0; i < take; i++)
                    {
                        if (cancelled != null && cancelled())
                        {
                            output.Dispose();
                            return Cancel(tmp, out error);
                        }

                        BundleSource source = ordered[i];
                        byte[] gz = source.Plain ? source.Gzipped : SafeReadAll(source.FullPath);
                        if (gz == null)
                        {
                            // Rotated, gzipped or deleted by retention since the scan: left out.
                            truncated = true;
                            continue;
                        }

                        WriteAscii(output, (first ? "\n" : ",\n") + "{\"path\":" + JsonString(source.BundlePath) +
                                           ",\"bytes\":" + gz.Length + ",\"b64\":\"");
                        WriteBase64(output, gz);
                        WriteAscii(output, "\"}");

                        first = false;
                        result.Files++;
                        result.Base64Bytes += Base64Length(gz.Length);
                    }

                    WriteAscii(output, "\n],\"truncated\":" + (truncated ? "true" : "false") + "};\n");
                    output.Flush(true);
                }

                File.Move(tmp, target, overwrite: true);
                result.Truncated = truncated;
                return true;
            }
            catch (Exception e)
            {
                TryDelete(tmp);
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        // ================================================================ background runs

        private static readonly object GenerateGate = new object();
        private static readonly object RequestSync = new object();
        private static readonly List<Action> PendingThen = new List<Action>();
        private static bool running;
        private static bool again;
        private static string pendingRoot;
        private static Action<string> pendingLog;
        private static Action pendingPrepare;

        /// <summary>True while a background generation runs (or is about to).</summary>
        public static bool Busy
        {
            get
            {
                lock (RequestSync) return running;
            }
        }

        /// <summary>
        /// Regenerates the bundle on a background thread, never the caller's. <paramref name="prepare"/> runs on
        /// that thread first (e.g. flush the live part); <paramref name="then"/> runs there after the generation,
        /// whether it worked or not (e.g. open the browser). A request while one is running is served by one more
        /// run after it, so its <paramref name="then"/> sees data at least as new as the request. Never throws.
        /// </summary>
        public static void Request(string root, Action<string> log, Action prepare = null, Action then = null)
        {
            try
            {
                lock (RequestSync)
                {
                    pendingRoot = root;
                    pendingLog = log;
                    if (prepare != null) pendingPrepare = prepare;
                    if (then != null) PendingThen.Add(then);

                    if (running)
                    {
                        again = true;
                        return;
                    }

                    running = true;
                }

                Thread thread = new Thread(Loop)
                {
                    IsBackground = true,
                    Name = "BetterMods diagnostics bundle",
                    Priority = ThreadPriority.BelowNormal
                };
                thread.Start();
            }
            catch (Exception e)
            {
                lock (RequestSync) running = false;
                SafeLog(log, "could not start the diagnostics bundle (" + e.Message + ")");
            }
        }

        /// <summary>
        /// Regenerates the bundle on the calling thread, giving up after <paramref name="deadlineMs"/> (the old
        /// bundle then stays). For the exit, after the writer closed its last part. Never throws.
        /// </summary>
        public static bool RunNow(string root, Action<string> log, int deadlineMs)
        {
            long start = Stopwatch.GetTimestamp();
            Func<bool> late = () => (Stopwatch.GetTimestamp() - start) * 1000 / Stopwatch.Frequency > deadlineMs;

            bool entered = false;
            try
            {
                Monitor.TryEnter(GenerateGate, Math.Max(0, deadlineMs), ref entered);
                if (!entered) return false;

                bool ok = Generate(root, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), DiagnosticsFormat.BundleMaxBase64Bytes, late, out BundleResult _, out string error);
                if (!ok && error != null) SafeLog(log, "could not write the diagnostics bundle (" + error + ")");
                return ok;
            }
            catch (Exception e)
            {
                SafeLog(log, "could not write the diagnostics bundle (" + e.Message + ")");
                return false;
            }
            finally
            {
                if (entered) Monitor.Exit(GenerateGate);
            }
        }

        private static void Loop()
        {
            while (true)
            {
                string root;
                Action<string> log;
                Action prepare;
                List<Action> then;

                lock (RequestSync)
                {
                    root = pendingRoot;
                    log = pendingLog;
                    prepare = pendingPrepare;
                    pendingPrepare = null;
                    then = new List<Action>(PendingThen);
                    PendingThen.Clear();
                    again = false;
                }

                try
                {
                    prepare?.Invoke();
                }
                catch (Exception e)
                {
                    SafeLog(log, "the diagnostics bundle preparation failed (" + e.Message + ")");
                }

                try
                {
                    lock (GenerateGate)
                    {
                        if (!Generate(root, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), DiagnosticsFormat.BundleMaxBase64Bytes, null, out BundleResult _, out string error))
                        {
                            SafeLog(log, "could not write the diagnostics bundle (" + error + ")");
                        }
                    }
                }
                catch (Exception e)
                {
                    SafeLog(log, "could not write the diagnostics bundle (" + e.Message + ")");
                }

                foreach (Action action in then)
                {
                    try
                    {
                        action();
                    }
                    catch (Exception e)
                    {
                        SafeLog(log, "a diagnostics bundle follow-up failed (" + e.Message + ")");
                    }
                }

                lock (RequestSync)
                {
                    if (!again)
                    {
                        running = false;
                        return;
                    }
                }
            }
        }

        // ================================================================ helpers

        private static bool Cancel(string tmp, out string error)
        {
            TryDelete(tmp);
            error = null;
            return false;
        }

        /// <summary>A plain part (possibly still being written, last line possibly cut) as gzip bytes; null when unreadable.</summary>
        private static byte[] GzipPlain(string path)
        {
            try
            {
                using FileStream input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);
                using MemoryStream buffer = new MemoryStream();
                using (GZipStream gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
                {
                    input.CopyTo(gzip);
                }

                return buffer.ToArray();
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static byte[] SafeReadAll(string path)
        {
            try
            {
                using FileStream input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536);
                using MemoryStream copy = new MemoryStream(input.CanSeek ? (int)Math.Min(int.MaxValue, input.Length) : 0);
                input.CopyTo(copy);
                return copy.ToArray();
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void WriteAscii(Stream output, string text)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            output.Write(bytes, 0, bytes.Length);
        }

        private static void WriteBase64(Stream output, byte[] data)
        {
            byte[] encoded = ArrayPool<byte>.Shared.Rent(Base64.GetMaxEncodedToUtf8Length(ReadChunk));
            try
            {
                for (int offset = 0; offset < data.Length; offset += ReadChunk)
                {
                    int length = Math.Min(ReadChunk, data.Length - offset);
                    bool final = offset + length >= data.Length;
                    Base64.EncodeToUtf8(new ReadOnlySpan<byte>(data, offset, length), encoded, out int _, out int written, final);
                    output.Write(encoded, 0, written);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(encoded);
            }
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

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception)
            {
                // Left for the next run, which overwrites it.
            }
        }

        private static void SafeLog(Action<string> log, string message)
        {
            try
            {
                log?.Invoke(message);
            }
            catch (Exception)
            {
                // Logging must not break the bundle thread.
            }
        }
    }
}
