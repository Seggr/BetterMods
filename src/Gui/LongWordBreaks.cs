using System;
using System.Collections.Generic;
using BetterMods.Updates;

namespace BetterMods.Gui
{
    /// <summary>
    /// Line breaks for text without spaces. The game wraps at spaces only, except in Japanese and Korean. A "word"
    /// wider than its box - a sentence in Chinese or Thai, a long URL, a row of "=====" - loses a character at
    /// each break it makes (<c>TextDrawUtil.Lineize</c>), or is drawn past the edge. So such a word gets its breaks
    /// here, and the game never has to cut one. Everything else is left to the game.
    /// <para>Pure: the caller passes the measure, the width of a string in the font it is drawn with.</para>
    /// </summary>
    public sealed class LongWordBreaks
    {
        /// <summary>The most characters that count as one letter with its marks.</summary>
        private const int LongestLetter = 32;

        private readonly bool wrapsAnywhere;
        private readonly double limit;
        private readonly Func<string, double> measure;

        /// <summary>A word of at most this many ordinary characters is not worth measuring.</summary>
        private readonly int shortWord;

        /// <summary>How many characters fitted the last time.</summary>
        private int guess = 16;

        /// <param name="boxWidth">Of the box the text is drawn in, in the units of <paramref name="measure"/>.</param>
        /// <param name="measure">Has to grow with the text.</param>
        /// <param name="wrapsAnywhere">
        /// The game wraps after any character in the current language. It loses none then, and breaks of ours would only
        /// leave lines half empty, so there are none.
        /// </param>
        public LongWordBreaks(double boxWidth, Func<string, double> measure, bool wrapsAnywhere)
        {
            this.measure = measure;
            this.wrapsAnywhere = wrapsAnywhere;

            // Less than the box: the game also cuts a word that is exactly as wide, and rounds the box.
            limit = boxWidth * 0.98 - 2.0;
            shortWord = (int)Math.Clamp(limit / (2.0 * Math.Max(1.0, measure("W"))), 0.0, 100.0);
        }

        /// <summary>
        /// The pieces of one line of text, to be drawn below each other; one, the line itself, when no word in it is
        /// too wide. Put together again they are the line: nothing is added or left out. A break never separates a
        /// letter from its marks, nor the halves of a surrogate pair.
        /// </summary>
        /// <param name="line">Without line breaks, as it is shown (not escaped).</param>
        public List<string> Break(string line)
        {
            List<string> pieces = new List<string>();
            if (wrapsAnywhere || !HasLongWord(line))
            {
                pieces.Add(line);
                return pieces;
            }

            // Where the piece starts, and where the line on the screen does: the game may wrap inside a piece.
            int piece = 0;
            int shown = 0;
            int start = 0;

            while (NextWord(line, ref start, out int end))
            {
                while (start < end)
                {
                    int fit = LongestFit(line, shown, start, end);
                    if (fit == end - start) break;

                    if (shown < start && LongestFit(line, start, start, end) == end - start)
                    {
                        // The game wraps before it.
                        shown = start;
                        break;
                    }

                    int cut = CutPoint(line, start, fit);
                    if (cut == 0 && shown == start) cut = FirstLetter(line, start, end);

                    start += cut;
                    pieces.Add(line.Substring(piece, start - piece));
                    piece = shown = start;
                    if (cut > 0) guess = cut;
                }

                start = end;
            }

            if (piece < line.Length) pieces.Add(line.Substring(piece));
            return pieces;
        }

        private bool HasLongWord(string line)
        {
            int start = 0;
            while (NextWord(line, ref start, out int end))
            {
                if (!IsShort(line, start, end) && LongestFit(line, start, start, end) < end - start) return true;
                start = end;
            }

            return false;
        }

        /// <summary>Few enough characters, and none of those that can be much wider than a "W".</summary>
        private bool IsShort(string line, int start, int end)
        {
            if (end - start > shortWord) return false;
            for (int i = start; i < end; i++)
            {
                if (line[i] >= 0x0590) return false;
            }

            return true;
        }

        /// <summary>Moves <paramref name="start"/> to the next word, from where it is. False when there is none.</summary>
        private static bool NextWord(string line, ref int start, out int end)
        {
            while (start < line.Length && line[start] == ' ') start++;
            end = start < line.Length ? line.IndexOf(' ', start) : -1;
            if (end < 0) end = line.Length;
            return start < line.Length;
        }

        /// <summary>
        /// How many characters from <paramref name="start"/> on fit, behind what is on the screen's line since
        /// <paramref name="shown"/>. Looks around the last result first: a word can be a whole license long, and
        /// must not be measured as a whole for each of its lines.
        /// </summary>
        private int LongestFit(string line, int shown, int start, int end)
        {
            bool Fits(int count) => measure(line.Substring(shown, start + count - shown)) <= limit;

            int length = end - start;
            int fits = 0;
            int tooMany = length + 1;

            int next = Math.Clamp(guess, 1, length);
            for (int step = 1; tooMany - fits > 1; step *= 2)
            {
                if (Fits(next)) fits = next;
                else tooMany = next;

                // Between the two: the rest is a plain search.
                if (fits > 0 && tooMany <= length) break;
                next = fits > 0 ? Math.Min(fits + step, length) : Math.Max(tooMany - step, 1);
            }

            while (tooMany - fits > 1)
            {
                int middle = fits + (tooMany - fits) / 2;
                if (Fits(middle)) fits = middle;
                else tooMany = middle;
            }

            return fits;
        }

        /// <summary><paramref name="count"/>, moved back to where the text may be cut; 0 when it may not be before that.</summary>
        private static int CutPoint(string line, int start, int count)
        {
            // With a letter in front, that is a place to cut, so that no answer means "here anyway".
            string text = "a" + line.Substring(start, Math.Min(count + 1, line.Length - start));
            return ModUpdateRules.CutPoint(text, count + 1) - 1;
        }

        /// <summary>
        /// The first letter with its marks, for a box that is too narrow even for that; of endless marks only the first.
        /// There is always a place to cut in front of a surrogate pair, so the end of that is never inside one.
        /// </summary>
        private static int FirstLetter(string line, int start, int end)
        {
            int count = 1;
            while (count < LongestLetter && start + count < end && CutPoint(line, start, count) != count) count++;
            return count;
        }
    }
}
