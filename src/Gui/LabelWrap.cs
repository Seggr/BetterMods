using System;
using System.Collections.Generic;
using BetterMods.Updates;

namespace BetterMods.Gui
{
    /// <summary>
    /// Breaks a one-line label into at most a few lines that each fit a width, for labels that sit
    /// in a fixed column (the config editor's setting names). Prefers to break after a space, dot,
    /// underscore, hyphen or slash, or between the words of a camelCase / PascalCase name
    /// (<c>ReplaceWorld|MapFrame</c>); breaks inside a word only when there is no such place. The
    /// last line is cut with an ellipsis when the rest still does not fit.
    /// <para>
    /// Pure and game-free: the caller passes the measure (unscaled width of a string in its font).
    /// </para>
    /// </summary>
    public static class LabelWrap
    {
        public const string Ellipsis = "...";

        /// <summary>
        /// The lines of <paramref name="text"/> (trimmed) within <paramref name="maxWidth"/> as
        /// <paramref name="measure"/> counts it, at most <paramref name="maxLines"/> (at least 1).
        /// Empty text gives no lines. Without a measure, or when the measure throws, the text is
        /// returned as one line, unchanged.
        /// </summary>
        public static List<string> Wrap(string text, double maxWidth, Func<string, double> measure, int maxLines)
        {
            List<string> lines = new List<string>();
            string rest = (text ?? "").Trim();
            if (rest.Length == 0) return lines;

            if (measure == null)
            {
                lines.Add(rest);
                return lines;
            }

            int limit = Math.Max(1, maxLines);

            try
            {
                while (rest.Length > 0)
                {
                    if (measure(rest) <= maxWidth)
                    {
                        lines.Add(rest);
                        break;
                    }

                    if (lines.Count == limit - 1)
                    {
                        lines.Add(Elide(rest, maxWidth, measure));
                        break;
                    }

                    int fit = LongestFittingPrefix(rest, maxWidth, measure);
                    int cut = Math.Max(1, BreakAtOrBefore(rest, fit));

                    string line = rest.Substring(0, cut).TrimEnd();
                    rest = rest.Substring(cut).TrimStart();
                    if (line.Length > 0) lines.Add(line);
                }
            }
            catch (Exception)
            {
                lines.Clear();
                lines.Add((text ?? "").Trim());
            }

            return lines;
        }

        /// <summary>
        /// <paramref name="text"/> cut to fit <paramref name="maxWidth"/> with <see cref="Ellipsis"/>;
        /// unchanged when it fits, the bare ellipsis (or nothing) when not even that does.
        /// </summary>
        public static string Elide(string text, double maxWidth, Func<string, double> measure)
        {
            if (string.IsNullOrEmpty(text) || measure == null) return text ?? "";
            if (measure(text) <= maxWidth) return text;
            if (measure(Ellipsis) > maxWidth) return "";

            int low = 0;
            int high = text.Length;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                if (measure(text.Substring(0, mid).TrimEnd() + Ellipsis) <= maxWidth) low = mid;
                else high = mid - 1;
            }

            return low <= 0 ? Ellipsis : text.Substring(0, ModUpdateRules.CutPoint(text, low)).TrimEnd() + Ellipsis;
        }

        /// <summary>The most leading characters whose (end-trimmed) text fits; 0 when not even one does.</summary>
        private static int LongestFittingPrefix(string text, double maxWidth, Func<string, double> measure)
        {
            int low = 0;
            int high = text.Length;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                if (measure(text.Substring(0, mid).TrimEnd()) <= maxWidth) low = mid;
                else high = mid - 1;
            }

            return low;
        }

        /// <summary>
        /// The best break position in 1..<paramref name="fit"/> (the line takes the characters before
        /// it): the last word boundary, else <paramref name="fit"/>, moved off a letter's marks. A boundary that would
        /// leave the line under a third of what fits is ignored, so a long word is split rather than
        /// leaving a stub.
        /// </summary>
        private static int BreakAtOrBefore(string text, int fit)
        {
            if (fit <= 0) return 0;
            if (fit >= text.Length) return text.Length;

            int shortest = Math.Max(1, fit / 3);
            for (int i = fit; i >= shortest; i--)
            {
                if (IsBreak(text, i)) return i;
            }

            return ModUpdateRules.CutPoint(text, fit);
        }

        /// <summary>True when a line may end before index <paramref name="i"/> (between i-1 and i).</summary>
        private static bool IsBreak(string text, int i)
        {
            if (i <= 0 || i >= text.Length) return false;

            char before = text[i - 1];
            char after = text[i];

            if (after == ' ') return true;
            if (before == ' ' || before == '.' || before == '_' || before == '-' || before == '/') return true;
            return char.IsUpper(after) && (char.IsLower(before) || char.IsDigit(before));
        }
    }
}
