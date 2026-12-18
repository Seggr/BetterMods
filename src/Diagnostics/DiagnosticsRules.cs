using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BetterMods.Diagnostics
{
    /// <summary>
    /// Pure, test-linkable: the small decisions of the recorder - hashing, text clean-up, which log lines
    /// count, URL reduction, hardware strings, CPU percentage. No game types: the game's
    /// <c>EnumLogType</c> arrives as its int value.
    /// </summary>
    public static class DiagnosticsRules
    {
        // ------------------------------------------------------------ world id

        /// <summary>
        /// The world id as written to files: SHA-256 of the UTF-8 savegame identifier, the first 16 lower-case
        /// hex digits (64 bits). Null or empty input is null.
        /// </summary>
        public static string HashWorldId(string worldId)
        {
            if (string.IsNullOrEmpty(worldId)) return null;

            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(worldId));
            StringBuilder text = new StringBuilder(16);
            for (int i = 0; i < 8; i++) text.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
            return text.ToString();
        }

        // ------------------------------------------------------------ text

        /// <summary>At most <paramref name="max"/> characters (never splitting a surrogate pair); <paramref name="truncated"/> tells whether it was cut.</summary>
        public static string Truncate(string text, int max, out bool truncated)
        {
            truncated = false;
            if (text == null) return null;
            if (max < 0) max = 0;
            if (text.Length <= max) return text;

            truncated = true;
            int cut = max;
            if (cut > 0 && char.IsHighSurrogate(text[cut - 1])) cut--;
            return text.Substring(0, cut);
        }

        public static string Truncate(string text, int max) => Truncate(text, max, out bool _);

        // ------------------------------------------------------------ game log

        /// <summary>
        /// <c>EnumLogType</c> names by value (verified live 1.22.7 VintagestoryAPI): Chat 0, Event 1,
        /// StoryEvent 2, Build 3, VerboseDebug 4, Debug 5, Notification 6, Warning 7, Error 8, Fatal 9,
        /// Audit 10, Worldgen 11.
        /// </summary>
        private static readonly string[] LogLevelNames =
        {
            "chat", "event", "story_event", "build", "verbose_debug", "debug", "notification", "warning", "error", "fatal", "audit", "worldgen"
        };

        public static string LogLevelName(int logType)
        {
            return logType >= 0 && logType < LogLevelNames.Length ? LogLevelNames[logType] : "level_" + logType;
        }

        /// <summary>
        /// Which game log lines are recorded: Event, StoryEvent, Build, Notification, Warning, Error, Fatal.
        /// Not Chat and Audit (player text and player actions - not ours to keep), not VerboseDebug, Debug
        /// and Worldgen (volume).
        /// </summary>
        public static bool ShouldCaptureLog(int logType)
        {
            switch (logType)
            {
                case 1:
                case 2:
                case 3:
                case 6:
                case 7:
                case 8:
                case 9:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// The text of a log entry as <c>LoggerBase.Log(type, format, args)</c> hands it to <c>EntryAdded</c>:
        /// the format itself when there are no args, else <c>string.Format</c>; a bad format is kept as is.
        /// </summary>
        public static string FormatLogMessage(string format, object[] args)
        {
            if (format == null) return "";
            if (args == null || args.Length == 0) return format;

            try
            {
                return string.Format(CultureInfo.InvariantCulture, format, args);
            }
            catch (FormatException)
            {
                return format;
            }
        }

        // ------------------------------------------------------------ http

        /// <summary>
        /// Host and path of a request URL - never the query, fragment or user info. False for a relative or
        /// null URL.
        /// </summary>
        public static bool TryUrlParts(Uri uri, out string host, out string path)
        {
            host = null;
            path = null;
            if (uri == null || !uri.IsAbsoluteUri) return false;

            host = uri.IsDefaultPort ? uri.Host : uri.Host + ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
            path = uri.AbsolutePath;
            return true;
        }

        // ------------------------------------------------------------ hardware

        /// <summary>
        /// The GPU name from <c>ClientPlatformAbstract.GetGraphicCardInfos()</c>, whose text is (verified live
        /// 1.22.7, <c>ClientPlatformWindows</c>) <c>"GC Vendor: ...\nGC Version: ...\nGC Renderer: ...\nGC
        /// ShaderVersion: ..."</c>: the <c>GC Renderer</c> value, else null.
        /// </summary>
        public static string GpuFromGraphicCardInfos(string infos)
        {
            return LineValue(infos, "GC Renderer:", ':');
        }

        /// <summary>The first <c>model name</c> of a Linux <c>/proc/cpuinfo</c>, else null.</summary>
        public static string CpuFromProcCpuinfo(string cpuinfo)
        {
            return LineValue(cpuinfo, "model name", ':');
        }

        private static string LineValue(string text, string prefix, char separator)
        {
            if (string.IsNullOrEmpty(text)) return null;

            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (!line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;

                int at = line.IndexOf(separator);
                if (at < 0) continue;

                string value = line.Substring(at + 1).Trim();
                return value.Length == 0 ? null : value;
            }

            return null;
        }

        // ------------------------------------------------------------ process

        /// <summary>
        /// Process CPU use over an interval as a percentage of ALL logical cores (0..100):
        /// <c>cpuMs / (wallMs * cores) * 100</c>. Null when the interval or core count is not positive.
        /// </summary>
        public static double? CpuPercent(double cpuMs, double wallMs, int cores)
        {
            if (wallMs <= 0 || cores <= 0) return null;

            double pct = cpuMs / (wallMs * cores) * 100.0;
            if (pct < 0) pct = 0;
            return pct > 100 ? 100 : pct;
        }

        /// <summary><c>DeclaringType.FullName + "." + Name</c> of a handler method, or "?" parts when unknown.</summary>
        public static string HandlerName(string declaringTypeFullName, string methodName)
        {
            return (string.IsNullOrEmpty(declaringTypeFullName) ? "?" : declaringTypeFullName) + "." + (string.IsNullOrEmpty(methodName) ? "?" : methodName);
        }

        /// <summary>Unix milliseconds of a UTC <see cref="DateTime"/>.</summary>
        public static long UnixMs(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
    }
}
