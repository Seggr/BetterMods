using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BetterMods.Gui;
using BetterMods.Licensing;
using Xunit;

namespace BetterMods.Tests
{
    public class LongWordBreaksTests
    {
        private const double Box = 660.0;

        private const string Chinese = "\u672c\u8bb8\u53ef\u534f\u8bae\u89c4\u5b9a\u4e86\u60a8\u4f7f\u7528\u672c\u6a21\u7ec4\u7684\u6761\u6b3e\u548c\u6761\u4ef6\uff0c";
        private const string Thai = "\u0e02\u0e49\u0e2d\u0e15\u0e01\u0e25\u0e07\u0e19\u0e35\u0e49\u0e01\u0e33\u0e2b\u0e19\u0e14\u0e40\u0e07\u0e37\u0e48\u0e2d\u0e19\u0e44\u0e02";
        private const string Japanese = "\u672c\u5951\u7d04\u306f\u3001\u3053\u306eMOD\u306e\u4f7f\u7528\u6761\u4ef6\u3092\u5b9a\u3081\u307e\u3059\u3002";

        /// <summary>Marks take no room, CJK and the pairs as much as they are high, the rest about half of that.</summary>
        private static double Width(string text)
        {
            double width = 0.0;
            foreach (char c in text)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                width += char.IsSurrogate(c) ? 7.5 : c >= 0x2E80 ? 15.0 : c == 'W' ? 14.0 : 8.0;
            }

            return width;
        }

        private static LongWordBreaks Breaks(double box = Box) => new LongWordBreaks(box, Width, wrapsAnywhere: false);

        private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

        /// <summary>
        /// The lines the game makes of a text where it wraps at spaces: <c>TextDrawUtil.Lineize</c> (1.22.8), with
        /// the characters it loses. Checked against the game's own on 2026-12-24, with its real fonts.
        /// </summary>
        private static List<string> AsTheGameWraps(string text, double box)
        {
            List<string> lines = new List<string>();
            string line = "";

            for (int caret = 0; caret < text.Length;)
            {
                int end = text.IndexOfAny(new[] { ' ', '\n' }, caret);
                char separator = end < 0 ? '\0' : text[end];
                string word = end < 0 ? text.Substring(caret) : text.Substring(caret, end - caret);
                caret = end < 0 ? text.Length : end + 1;

                if (Width(line + word) >= box)
                {
                    if (word.Length > 0 && line.Length == 0)
                    {
                        for (int tries = 500; word.Length > 0 && Width(word) >= box && tries > 0; tries--)
                        {
                            word = word.Substring(0, word.Length - 1);
                            caret--;
                        }

                        line = word;
                        word = "";
                    }

                    lines.Add(line);
                    line = "";
                }

                line += word;
                if (separator == ' ') line += " ";
                if (separator != '\n') continue;

                lines.Add(line);
                line = "";
            }

            lines.Add(line);
            return lines;
        }

        private static string Ink(IEnumerable<string> lines) => string.Concat(lines).Replace(" ", "").Replace("\n", "");

        public static IEnumerable<object[]> Texts()
        {
            yield return new object[] { Repeat(Chinese, 12) };
            yield return new object[] { Repeat("\u8bb8", 900) };
            yield return new object[] { "\u7b2c\u4e00\u6761 " + Repeat(Chinese, 5) + " (1) " + Repeat(Chinese, 3) };
            yield return new object[] { Repeat(Thai, 12) };
            yield return new object[] { "1. " + Repeat(Thai, 2) + " " + Repeat(Thai, 9) + " " + Thai };
            yield return new object[] { Repeat(Japanese, 9) };
            yield return new object[] { "Read https://example.com/" + Repeat("terms/of/use-", 30) + " first, then go on" };
            yield return new object[] { Repeat("=", 300) };
            yield return new object[] { Repeat("x", 900) };
            yield return new object[] { Repeat("\U0001F600", 200) };
            yield return new object[] { "a " + Repeat("\U0001F600\u0301", 200) + "  b" };
            yield return new object[] { "   " + Repeat(Chinese, 4) + "   " };
        }

        [Theory]
        [MemberData(nameof(Texts))]
        public void NothingIsLost_AndNoLineIsTooWide(string text)
        {
            foreach (double box in new[] { 280.0, 659.0, Box, 1320.0 })
            {
                List<string> pieces = Breaks(box).Break(text);
                Assert.Equal(text, string.Concat(pieces));

                // With the line that follows: the game only loses characters of a word that something comes after.
                List<string> drawn = AsTheGameWraps(string.Join("\n", pieces) + "\nend", box);
                Assert.Equal(Ink(new[] { text, "end" }), Ink(drawn));
                Assert.All(drawn, line => Assert.True(Width(line.TrimEnd()) < box, line));

                foreach (string piece in pieces.Skip(1))
                {
                    Assert.False(char.IsLowSurrogate(piece[0]), "half a surrogate pair");
                    Assert.NotEqual(UnicodeCategory.NonSpacingMark, CharUnicodeInfo.GetUnicodeCategory(piece[0]));
                    Assert.NotEqual('\u0e33', piece[0]);
                }
            }
        }

        [Fact]
        public void WithoutTheBreaks_TheGameLosesCharacters()
        {
            string text = Repeat("=", 300);
            Assert.NotEqual(text + "end", Ink(AsTheGameWraps(text + "\nend", Box)));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("short")]
        [InlineData("The quick brown fox jumps over the lazy dog, and then it does so again and again until the line is far too long for the box it is in.")]
        [InlineData("\u7b2c\u4e00\u6761 \u8bb8\u53ef")]
        public void TextTheGameWrapsWell_IsLeftAlone(string text)
        {
            Assert.Equal(text, Assert.Single(Breaks().Break(text)));
        }

        [Fact]
        public void ManyLongWordsOfNormalText_AreLeftAlone()
        {
            string text = Repeat("\u0e02\u0e49\u0e2d\u0e15\u0e01\u0e25\u0e07 agreement ", 200);
            Assert.Equal(text, Assert.Single(Breaks().Break(text)));
        }

        [Fact]
        public void ALineIsFilledUp_BeforeItIsBroken()
        {
            List<string> pieces = Breaks().Break("1. " + Repeat("\u8bb8", 100));

            Assert.StartsWith("1. \u8bb8", pieces[0]);
            Assert.All(pieces.SkipLast(1), piece => Assert.True(Width(piece) > 0.9 * Box, piece));
        }

        [Fact]
        public void ABoxNarrowerThanALetter_StillKeepsLettersWhole()
        {
            Assert.Equal(new[] { "\u0e02\u0e49", "\U0001F600", "x" }, Breaks(5.0).Break("\u0e02\u0e49\U0001F600x"));
        }

        /// <summary>Japanese and Korean: the game fills each line by itself, and breaks in between would leave holes.</summary>
        [Fact]
        public void WhereTheGameWrapsAnywhere_ThereAreNoBreaks()
        {
            string text = Repeat("\u8bb8", 20) + " " + Repeat("\u8bb8", 38) + " " + Repeat("\u8bb8", 60);

            Assert.Equal(text, Assert.Single(new LongWordBreaks(43.0, line => line.Length, wrapsAnywhere: true).Break(text)));
            Assert.True(new LongWordBreaks(43.0, line => line.Length, wrapsAnywhere: false).Break(text).Count > 1);
        }

        [Fact]
        public void EndlessMarks_AreNotOneLetter()
        {
            // A font that gives each mark a width of its own.
            LongWordBreaks breaks = new LongWordBreaks(43.0, line => line.Length, wrapsAnywhere: false);
            string text = "e" + new string('\u0301', 300000);
            List<string> pieces = breaks.Break(text);

            Assert.Equal(text, string.Concat(pieces));
            Assert.Equal(32, pieces[0].Length);
            Assert.All(pieces, piece => Assert.True(piece.Length < 43));
        }

        [Fact]
        public void ALetterAtTheCap_LeavesThePairBehindItWhole()
        {
            string letter = "e" + new string('\u0301', 30);
            Assert.Equal(new[] { letter, "\U0001F600" }, Breaks(5.0).Break(letter + "\U0001F600"));
        }

        [Fact]
        public void AWholeLicenseWithoutASpace_IsNotMeasuredOverAndOver()
        {
            long measured = 0;
            LongWordBreaks breaks = new LongWordBreaks(Box, text =>
            {
                measured += text.Length;
                return Width(text);
            }, wrapsAnywhere: false);

            string license = Repeat("\u8bb8", 300000);
            Assert.Equal(license, string.Concat(breaks.Break(license)));
            Assert.True(measured < 20L * license.Length, measured + " characters measured");
        }

        // ---------------------------------------------------------------- in the prompt

        private static LicenseTexts Texts(string license)
        {
            return new LicenseTexts { License = LicenseDocument.English("LICENSE.txt", license) };
        }

        [Theory]
        [InlineData(Chinese)]
        [InlineData(Thai)]
        [InlineData("=")]
        public void Pages_HoldTheWholeText_AndCountTheInsertedLines(string part)
        {
            string text = string.Join("\n", Enumerable.Range(1, 40).Select(_ => Repeat(part, 200 / part.Length)));
            LicenseTexts texts = Texts(text);
            List<LicensePage> pages = LicensePromptText.Pages(texts, 76, 30, Breaks().Break);

            Assert.Equal(text.Replace("\n", ""), string.Concat(pages.Select(page => page.Body)).Replace("\n", ""));

            // Every piece is one line for the game as well, and all pages but the last are full, give or take a paragraph.
            Assert.All(pages, page => Assert.True(AsTheGameWraps(page.Body, Box).Count <= 30));
            Assert.All(pages.SkipLast(1), page => Assert.True(page.Body.Split('\n').Length > 24));

            // What is accepted is the text without them.
            Assert.Equal(text, texts.License.Text);
        }

        [Fact]
        public void Pages_MeasureWhatIsShown()
        {
            // A tab is four spaces, an emoji a question mark, and "<" is one character however it is written.
            string text = "\t" + Repeat("<", 200) + Repeat("\U0001F600", 200);
            LicensePage page = Assert.Single(LicensePromptText.Pages(Texts(text), 76, 120, Breaks().Break));

            Assert.Equal("    " + Repeat("&lt;", 200) + Repeat("?", 200), page.Body.Replace("\n", ""));
            Assert.All(page.Body.Replace("&lt;", "<").Split('\n'), line => Assert.True(Width(line) < Box));
        }

        [Fact]
        public void BreakVtml_KeepsTheMarkup()
        {
            LongWordBreaks breaks = Breaks();
            List<bool> bold = new List<bool>();
            string vtml = "<strong>" + Repeat("&lt;", 100) + "</strong>\n" + Repeat("\u8bb8", 60) + "\nshort &gt;";

            string broken = LicensePromptText.BreakVtml(vtml, (line, isBold) =>
            {
                bold.Add(isBold);
                return breaks.Break(line);
            });

            Assert.Equal(new[] { true, false, false }, bold);
            Assert.Equal(vtml.Replace("\n", ""), broken.Replace("\n", ""));
            Assert.StartsWith("<strong>&lt;", broken);
            Assert.EndsWith("\nshort &gt;", broken);
            Assert.True(broken.Split('\n').Length >= 5);
        }

        [Fact]
        public void BreakVtml_ChineseSentenceAroundLongFileNames()
        {
            // The zh-cn sentence about the two texts: no space in it.
            string vtml = "\u9700\u8981\u4f60\u63a5\u53d7\u4e24\u4efd\u6587\u672c\uff1a\u8bb8\u53ef\uff08" + new string('a', 60) +
                          "\uff09\u548c\u6700\u7ec8\u7528\u6237\u8bb8\u53ef\u534f\u8bae\uff08" + new string('b', 60) + "\uff09\u3002";
            LongWordBreaks breaks = Breaks();

            string broken = LicensePromptText.BreakVtml(vtml, (line, _) => breaks.Break(line));

            Assert.Equal(vtml + "end", Ink(AsTheGameWraps(broken + "\nend", Box)));
        }
    }
}
