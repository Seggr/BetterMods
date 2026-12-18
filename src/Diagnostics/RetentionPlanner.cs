using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace BetterMods.Diagnostics
{
    /// <summary>
    /// Pure, test-linkable: the file names of the Diagnostics folder.
    /// <list type="bullet">
    /// <item>session id: <c>yyyyMMdd-HHmmss-xxxx</c> (UTC start time + 4 lower-case hex digits), so names
    /// sort chronologically;</item>
    /// <item><c>sessions\&lt;id&gt;.p&lt;NNN&gt;.jsonl</c> while open, <c>.jsonl.gz</c> once closed;</item>
    /// <item><c>rollups\&lt;id&gt;.hourly.jsonl.gz</c>.</item>
    /// </list>
    /// </summary>
    public static class DiagnosticsFileNames
    {
        public const string PlainSuffix = ".jsonl";
        public const string GzipSuffix = ".jsonl.gz";
        public const string RollupSuffix = ".hourly.jsonl.gz";
        public const string TempSuffix = ".tmp";

        private const string IdTimeFormat = "yyyyMMdd-HHmmss";

        public static string NewSessionId(DateTime utc, int random)
        {
            return utc.ToString(IdTimeFormat, CultureInfo.InvariantCulture) + "-" + (random & 0xFFFF).ToString("x4", CultureInfo.InvariantCulture);
        }

        public static string PartFileName(string sessionId, int part, bool compressed)
        {
            return sessionId + ".p" + part.ToString("000", CultureInfo.InvariantCulture) + (compressed ? GzipSuffix : PlainSuffix);
        }

        public static string RollupFileName(string sessionId) => sessionId + RollupSuffix;

        /// <summary>True for a well-formed session id; <paramref name="startUnixMs"/> is its start time.</summary>
        public static bool TryParseSessionId(string id, out long startUnixMs)
        {
            startUnixMs = 0;
            if (id == null || id.Length != IdTimeFormat.Length + 5 || id[IdTimeFormat.Length] != '-') return false;

            for (int i = IdTimeFormat.Length + 1; i < id.Length; i++)
            {
                char c = id[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            }

            if (!DateTime.TryParseExact(id.Substring(0, IdTimeFormat.Length), IdTimeFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime start))
            {
                return false;
            }

            startUnixMs = new DateTimeOffset(DateTime.SpecifyKind(start, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
            return true;
        }

        /// <summary>Parses a session part file name (no folder).</summary>
        public static bool TryParsePart(string fileName, out string sessionId, out int part, out bool compressed)
        {
            sessionId = null;
            part = 0;
            compressed = false;
            if (string.IsNullOrEmpty(fileName)) return false;

            string stem;
            if (fileName.EndsWith(GzipSuffix, StringComparison.Ordinal))
            {
                compressed = true;
                stem = fileName.Substring(0, fileName.Length - GzipSuffix.Length);
            }
            else if (fileName.EndsWith(PlainSuffix, StringComparison.Ordinal))
            {
                stem = fileName.Substring(0, fileName.Length - PlainSuffix.Length);
            }
            else
            {
                return false;
            }

            int dot = stem.LastIndexOf(".p", StringComparison.Ordinal);
            if (dot <= 0) return false;

            string id = stem.Substring(0, dot);
            string number = stem.Substring(dot + 2);
            if (number.Length < 3 || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out part) || part < 1) return false;
            if (!TryParseSessionId(id, out long _)) return false;

            sessionId = id;
            return true;
        }

        /// <summary>Parses a rollup file name (no folder).</summary>
        public static bool TryParseRollup(string fileName, out string sessionId)
        {
            sessionId = null;
            if (string.IsNullOrEmpty(fileName) || !fileName.EndsWith(RollupSuffix, StringComparison.Ordinal)) return false;

            string id = fileName.Substring(0, fileName.Length - RollupSuffix.Length);
            if (!TryParseSessionId(id, out long _)) return false;

            sessionId = id;
            return true;
        }
    }

    /// <summary>What the planner needs to know about one file.</summary>
    public sealed class RetentionFile
    {
        public const string KindSession = "session";
        public const string KindRollup = "rollup";

        public string Path;
        public string Kind;
        public string SessionId;
        public long Size;
    }

    /// <summary>The planner's answer.</summary>
    public sealed class RetentionPlan
    {
        public List<RetentionFile> Delete = new List<RetentionFile>();

        /// <summary>Total bytes left after the deletes.</summary>
        public long RemainingBytes;

        /// <summary>The current session's own files alone exceed the cap (another running game's files never
        /// count here, even when they keep the total over the cap).</summary>
        public bool OverCap;
    }

    /// <summary>
    /// Pure, test-linkable: which files to delete.
    /// <list type="number">
    /// <item>Session parts of sessions that STARTED more than <see cref="DiagnosticsFormat.SessionRetentionDays"/>
    /// days ago AND have a rollup (a session without one keeps its data until it is rolled up - or until the
    /// cap takes it).</item>
    /// <item>Rollups of sessions that started more than <see cref="DiagnosticsFormat.RollupRetentionDays"/> days ago.</item>
    /// <item>Then, while the total is over the cap: the oldest files first (by session start; session parts
    /// before the same session's rollup, parts in numeric part order).</item>
    /// </list>
    /// Files of <c>currentSessionId</c> and of <c>protectedSessions</c> (in use by another running game) are
    /// never deleted but count toward the total. Files with an unparsable session id are ignored entirely.
    /// </summary>
    public static class RetentionPlanner
    {
        public static RetentionPlan Plan(IEnumerable<RetentionFile> files, long nowUnixMs, long capBytes,
            string currentSessionId, ICollection<string> rolledUp, ICollection<string> protectedSessions)
        {
            RetentionPlan plan = new RetentionPlan();
            List<(RetentionFile File, long Start, int Part)> keep = new List<(RetentionFile, long, int)>();

            long sessionCutoff = nowUnixMs - DiagnosticsFormat.SessionRetentionDays * DiagnosticsFormat.DayMs;
            long rollupCutoff = nowUnixMs - DiagnosticsFormat.RollupRetentionDays * DiagnosticsFormat.DayMs;

            if (files != null)
            {
                foreach (RetentionFile file in files)
                {
                    if (file == null || !DiagnosticsFileNames.TryParseSessionId(file.SessionId, out long start)) continue;

                    bool pinned = IsPinned(file.SessionId, currentSessionId, protectedSessions);
                    bool expired = !pinned && (file.Kind == RetentionFile.KindSession
                        ? start < sessionCutoff && rolledUp != null && rolledUp.Contains(file.SessionId)
                        : file.Kind == RetentionFile.KindRollup && start < rollupCutoff);

                    if (expired) plan.Delete.Add(file);
                    else keep.Add((file, start, PartNumber(file)));
                }
            }

            long total = 0;
            long currentBytes = 0;
            foreach ((RetentionFile file, long _, int _) in keep)
            {
                long size = Math.Max(0, file.Size);
                total += size;
                if (string.Equals(file.SessionId, currentSessionId, StringComparison.Ordinal)) currentBytes += size;
            }

            if (total > capBytes)
            {
                keep.Sort((a, b) =>
                {
                    int byStart = a.Start.CompareTo(b.Start);
                    if (byStart != 0) return byStart;

                    int bySession = string.CompareOrdinal(a.File.SessionId, b.File.SessionId);
                    if (bySession != 0) return bySession;

                    int byKind = KindOrder(a.File.Kind).CompareTo(KindOrder(b.File.Kind));
                    if (byKind != 0) return byKind;

                    int byPart = a.Part.CompareTo(b.Part);
                    return byPart != 0 ? byPart : string.CompareOrdinal(a.File.Path, b.File.Path);
                });

                foreach ((RetentionFile file, long _, int _) in keep)
                {
                    if (total <= capBytes) break;
                    if (IsPinned(file.SessionId, currentSessionId, protectedSessions)) continue;

                    plan.Delete.Add(file);
                    total -= Math.Max(0, file.Size);
                }
            }

            plan.RemainingBytes = total;
            plan.OverCap = currentBytes > capBytes;
            return plan;
        }

        /// <summary>A session part's number (p999 before p1000); int.MaxValue for anything else, which then
        /// sorts by path.</summary>
        private static int PartNumber(RetentionFile file)
        {
            if (file.Kind != RetentionFile.KindSession || string.IsNullOrEmpty(file.Path)) return int.MaxValue;

            string name;
            try
            {
                name = System.IO.Path.GetFileName(file.Path);
            }
            catch (ArgumentException)
            {
                return int.MaxValue;
            }

            return DiagnosticsFileNames.TryParsePart(name, out string _, out int part, out bool _) ? part : int.MaxValue;
        }

        private static bool IsPinned(string sessionId, string currentSessionId, ICollection<string> protectedSessions)
        {
            return string.Equals(sessionId, currentSessionId, StringComparison.Ordinal)
                || (protectedSessions != null && protectedSessions.Contains(sessionId));
        }

        private static int KindOrder(string kind) => kind == RetentionFile.KindSession ? 0 : 1;
    }
}
