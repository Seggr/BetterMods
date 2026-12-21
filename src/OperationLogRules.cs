using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using BetterMods.Localization;
using BetterMods.Updates;

namespace BetterMods
{
    /// <summary>How serious one line of an <see cref="OperationLog"/> is.</summary>
    public enum OperationLogLevel
    {
        Info,
        Warning,
        Error
    }

    /// <summary>One line of an <see cref="OperationLog"/>: when, how serious, and the text (one physical line, no line breaks).</summary>
    public sealed class OperationLogLine
    {
        public DateTime Time;
        public OperationLogLevel Level;
        public string Text;
    }

    /// <summary>
    /// The pure half of <see cref="OperationLog"/>: how a logged message becomes lines, how the buffer is
    /// capped, and the plain-text / VTML forms the log window shows and copies. Game-free, so it is tested
    /// on its own.
    /// </summary>
    public static class OperationLogRules
    {
        /// <summary>Most lines one operation keeps. A purge logs a few dozen; this only stops a runaway.</summary>
        public const int MaxLines = 400;

        /// <summary>Longest single line kept, in characters (a longer one is cut and marked).</summary>
        public const int MaxLineChars = 1000;

        /// <summary>Most lines of one exception's stack trace kept (the game log has the full trace).</summary>
        public const int MaxStackLines = 6;

        /// <summary>Lines of context <see cref="ErrorReport"/> keeps before each error or warning.</summary>
        public const int DefaultContextLines = 3;

        /// <summary>The prefix every BetterMods log line carries; dropped from the window, which is BetterMods' own.</summary>
        public const string LogPrefix = "[BetterMods] ";

        /// <summary>
        /// The physical lines of one logged message: split on any line break, the <see cref="LogPrefix"/>
        /// dropped from the first, tabs turned into spaces, trailing blanks trimmed, empty lines dropped, each
        /// cut at <paramref name="maxChars"/> with a trailing "...". Null or blank text gives no lines.
        /// </summary>
        public static List<string> SplitMessage(string text, int maxChars = MaxLineChars)
        {
            List<string> lines = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return lines;

            string body = text.StartsWith(LogPrefix, StringComparison.Ordinal) ? text.Substring(LogPrefix.Length) : text;
            string[] parts = body.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

            foreach (string part in parts)
            {
                string line = part.Replace('\t', ' ').TrimEnd();
                if (line.Length == 0) continue;

                if (maxChars > 3 && line.Length > maxChars) line = line.Substring(0, ModUpdateRules.CutPoint(line, maxChars - 3)) + "...";
                lines.Add(line);
            }

            return lines;
        }

        /// <summary>
        /// What an exception adds to the log: "Type: message" for it and each inner exception (marked
        /// "caused by"), then up to <paramref name="maxStackLines"/> lines of the outermost stack trace,
        /// indented. Null gives no lines.
        /// </summary>
        public static List<string> ExceptionLines(Exception e, int maxStackLines = MaxStackLines)
        {
            List<string> lines = new List<string>();
            if (e == null) return lines;

            int depth = 0;
            for (Exception current = e; current != null && depth < 8; current = current.InnerException, depth++)
            {
                string head = (depth == 0 ? "" : "caused by ") + current.GetType().Name + ": " + (current.Message ?? "");
                lines.AddRange(SplitMessage(head));
            }

            if (maxStackLines > 0 && !string.IsNullOrWhiteSpace(e.StackTrace))
            {
                int taken = 0;
                foreach (string frame in SplitMessage(e.StackTrace))
                {
                    if (taken++ >= maxStackLines)
                    {
                        lines.Add("    ... (the full trace is in the game's log file)");
                        break;
                    }

                    lines.Add("    " + frame.Trim());
                }
            }

            return lines;
        }

        /// <summary>
        /// Caps <paramref name="lines"/> at <paramref name="max"/> by dropping the OLDEST lines first -
        /// information before warnings, warnings before errors - so the problems that make the log worth
        /// opening survive a long run. Returns how many lines were dropped.
        /// </summary>
        public static int TrimToCap(List<OperationLogLine> lines, int max = MaxLines)
        {
            if (lines == null || max < 0 || lines.Count <= max) return 0;

            int dropped = 0;
            foreach (OperationLogLevel level in new[] { OperationLogLevel.Info, OperationLogLevel.Warning, OperationLogLevel.Error })
            {
                for (int i = 0; i < lines.Count && lines.Count > max;)
                {
                    if ((lines[i]?.Level ?? OperationLogLevel.Info) == level)
                    {
                        lines.RemoveAt(i);
                        dropped++;
                    }
                    else
                    {
                        i++;
                    }
                }

                if (lines.Count <= max) break;
            }

            return dropped;
        }

        /// <summary>A line's level tag, fixed width: "ERROR", "WARN " or "     ".</summary>
        public static string LevelTag(OperationLogLevel level)
        {
            switch (level)
            {
                case OperationLogLevel.Error: return "ERROR";
                case OperationLogLevel.Warning: return "WARN ";
                default: return "     ";
            }
        }

        /// <summary>One line as plain text: "12:34:56 ERROR text".</summary>
        public static string FormatLine(OperationLogLine line)
        {
            if (line == null) return "";
            return line.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + LevelTag(line.Level) + " " + (line.Text ?? "");
        }

        /// <summary>True for a line the log window highlights and Copy error copies: a warning or an error.</summary>
        public static bool IsProblem(OperationLogLine line) => line != null && line.Level != OperationLogLevel.Info;

        /// <summary>
        /// What Copy error puts on the clipboard, as plain text: a header naming the operation, then every
        /// warning and error with up to <paramref name="contextBefore"/> lines before it (overlapping ranges
        /// merged, a "..." line where lines are skipped). With no warning or error at all, every line.
        /// Lines are joined by <paramref name="newline"/>.
        /// </summary>
        public static string ErrorReport(string title, IReadOnlyList<OperationLogLine> lines, int contextBefore = DefaultContextLines, string newline = "\n")
        {
            string nl = string.IsNullOrEmpty(newline) ? "\n" : newline;
            StringBuilder text = new StringBuilder();
            text.Append("BetterMods - ").Append(string.IsNullOrWhiteSpace(title) ? "operation log" : title.Trim()).Append(nl);

            if (lines == null || lines.Count == 0)
            {
                text.Append("(nothing was logged)").Append(nl);
                return text.ToString();
            }

            bool[] keep = new bool[lines.Count];
            bool anyProblem = false;
            int before = Math.Max(0, contextBefore);

            for (int i = 0; i < lines.Count; i++)
            {
                if (!IsProblem(lines[i])) continue;

                anyProblem = true;
                for (int j = Math.Max(0, i - before); j <= i; j++) keep[j] = true;
            }

            int last = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                if (anyProblem && !keep[i]) continue;

                if (last >= 0 && i > last + 1) text.Append("...").Append(nl);
                else if (last < 0 && i > 0) text.Append("...").Append(nl);

                text.Append(FormatLine(lines[i])).Append(nl);
                last = i;
            }

            return text.ToString();
        }

        /// <summary>
        /// The log window's body as VTML: one line per log line, the time, the level tag and the text, a
        /// warning in <paramref name="warningColorHex"/> and an error in <paramref name="errorColorHex"/>
        /// (both "#rrggbb"), each problem line also marked "&gt;&gt;" so it stands out without colour.
        /// Everything is escaped (&amp;, &lt;, &gt;), so file names cannot break the markup.
        /// </summary>
        public static string ToVtml(IReadOnlyList<OperationLogLine> lines, string errorColorHex, string warningColorHex)
        {
            if (lines == null || lines.Count == 0) return Escape(Tr.T("(nothing was logged)"));

            StringBuilder vtml = new StringBuilder();
            for (int i = 0; i < lines.Count; i++)
            {
                OperationLogLine line = lines[i];
                if (line == null) continue;
                if (vtml.Length > 0) vtml.Append('\n');

                string marker = IsProblem(line) ? "&gt;&gt; " : "   ";
                string body = marker + Escape(FormatLine(line));

                string color = line.Level == OperationLogLevel.Error ? errorColorHex
                    : line.Level == OperationLogLevel.Warning ? warningColorHex
                    : null;

                if (IsHexColor(color)) vtml.Append("<font color=\"").Append(color).Append("\">").Append(body).Append("</font>");
                else vtml.Append(body);
            }

            return vtml.ToString();
        }

        /// <summary>"N errors, M warnings" (either part left out when zero), or "No errors" when both are.</summary>
        public static string CountsText(int errors, int warnings)
        {
            List<string> parts = new List<string>();
            if (errors > 0) parts.Add(Tr.N(errors, "{0} error", "{0} errors"));
            if (warnings > 0) parts.Add(Tr.N(warnings, "{0} warning", "{0} warnings"));
            return parts.Count == 0 ? Tr.T("No errors") : string.Join(", ", parts);
        }

        /// <summary>"#rrggbb" for an RGB(A) colour in 0..1 (alpha ignored, components clamped); null for anything shorter than RGB.</summary>
        public static string ToHexColor(double[] rgba)
        {
            if (rgba == null || rgba.Length < 3) return null;

            StringBuilder hex = new StringBuilder("#");
            for (int i = 0; i < 3; i++)
            {
                double c = double.IsNaN(rgba[i]) ? 0.0 : Math.Max(0.0, Math.Min(1.0, rgba[i]));
                hex.Append(((int)Math.Round(c * 255.0)).ToString("x2", CultureInfo.InvariantCulture));
            }

            return hex.ToString();
        }

        private static bool IsHexColor(string color)
        {
            if (string.IsNullOrEmpty(color) || color.Length != 7 || color[0] != '#') return false;

            for (int i = 1; i < 7; i++)
            {
                if (!Uri.IsHexDigit(color[i])) return false;
            }

            return true;
        }

        private static string Escape(string text)
        {
            return (text ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
