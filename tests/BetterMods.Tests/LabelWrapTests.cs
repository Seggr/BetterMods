using System;
using System.Collections.Generic;
using System.Globalization;
using BetterMods.Gui;
using Xunit;

namespace BetterMods.Tests
{
    public class LabelWrapTests
    {
        /// <summary>A fixed-width font: every character is 8 units wide.</summary>
        private static readonly Func<string, double> Measure = s => s.Length * 8;

        private static double Chars(int count) => count * 8;

        /// <summary>Thai for "there is water here": no spaces, letters with one or two marks, and a SARA AM (U+0E33) at the end.</summary>
        private const string Thai = "\u0E17\u0E35\u0E48\u0E19\u0E35\u0E48\u0E21\u0E35\u0E19\u0E49\u0E33";

        /// <summary>Whether a text starting with <paramref name="c"/> was cut off the letter that sits under it.</summary>
        private static bool SitsOnTheLetterBefore(char c) => c == '\u0E33' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark;

        // ---------------------------------------------------------------- Wrap

        [Fact]
        public void Wrap_TextThatFits_IsOneLine()
        {
            Assert.Equal(new[] { "Short label" }, LabelWrap.Wrap("Short label", Chars(20), Measure, 2));
            Assert.Equal(new[] { "Exactly10!" }, LabelWrap.Wrap("Exactly10!", Chars(10), Measure, 2));
            // trimmed first
            Assert.Equal(new[] { "padded" }, LabelWrap.Wrap("   padded  ", Chars(6), Measure, 2));
        }

        [Fact]
        public void Wrap_CamelCase_BreaksBetweenWords()
        {
            // 13 characters fit ("ReplaceWorldM"); the break backs off to the word boundary
            Assert.Equal(new[] { "ReplaceWorld", "MapFrame" }, LabelWrap.Wrap("ReplaceWorldMapFrame", Chars(13), Measure, 2));
            // a digit before a capital is a boundary too
            Assert.Equal(new[] { "Tier2", "Chance" }, LabelWrap.Wrap("Tier2Chance", Chars(7), Measure, 2));
        }

        [Fact]
        public void Wrap_BreaksAfterASpace()
        {
            Assert.Equal(new[] { "max stack", "size" }, LabelWrap.Wrap("max stack size", Chars(10), Measure, 2));
        }

        [Theory]
        [InlineData('.')]
        [InlineData('_')]
        [InlineData('-')]
        [InlineData('/')]
        public void Wrap_BreaksAfterASeparator(char separator)
        {
            string text = "alpha" + separator + "beta" + separator + "gamma";
            // 12 characters fit ("alpha.beta.g"); the line ends after the separator
            Assert.Equal(new[] { "alpha" + separator + "beta" + separator, "gamma" }, LabelWrap.Wrap(text, Chars(12), Measure, 2));
        }

        [Fact]
        public void Wrap_LongSingleWord_SplitsMidWord()
        {
            Assert.Equal(new[] { "abcdefghij", "klmnopqrst", "uvwxyz" }, LabelWrap.Wrap("abcdefghijklmnopqrstuvwxyz", Chars(10), Measure, 3));
        }

        [Fact]
        public void Wrap_NoStubLineUnderAThird()
        {
            // the only boundary would leave "a" (under a third of the 10 that fit): split the word instead
            Assert.Equal(new[] { "a bcdefghi", "jklmnopqrs", "t" }, LabelWrap.Wrap("a bcdefghijklmnopqrst", Chars(10), Measure, 3));
            // the same for a camelCase boundary right at the start
            Assert.Equal("aBcdefghij", LabelWrap.Wrap("aBcdefghijklmno", Chars(10), Measure, 2)[0]);
        }

        [Fact]
        public void Wrap_MaxLines_EllipsisOnTheLastLine()
        {
            List<string> lines = LabelWrap.Wrap("alpha beta gamma delta", Chars(10), Measure, 2);
            Assert.Equal(new[] { "alpha beta", "gamma d..." }, lines);
            Assert.All(lines, l => Assert.True(Measure(l) <= Chars(10), l));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(0)]   // at least one line
        [InlineData(-3)]
        public void Wrap_OneLine_IsElided(int maxLines)
        {
            Assert.Equal(new[] { "alpha b..." }, LabelWrap.Wrap("alpha beta gamma", Chars(10), Measure, maxLines));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Wrap_NoText_GivesNoLines(string text)
        {
            Assert.Empty(LabelWrap.Wrap(text, Chars(10), Measure, 2));
        }

        [Fact]
        public void Wrap_NullMeasure_IsOneUnchangedLine()
        {
            Assert.Equal(new[] { "ReplaceWorldMapFrame is long" }, LabelWrap.Wrap(" ReplaceWorldMapFrame is long ", Chars(5), null, 2));
        }

        [Fact]
        public void Wrap_MeasureThatThrows_IsOneUnchangedLine()
        {
            Func<string, double> throws = s => throw new InvalidOperationException("no font");
            Assert.Equal(new[] { "ReplaceWorldMapFrame" }, LabelWrap.Wrap("ReplaceWorldMapFrame ", Chars(5), throws, 2));

            // one that fails part way drops the lines it already made
            // ("ReplaceWorld" is made, then measuring the rest "MapFrame" throws)
            Func<string, double> late = s => s.StartsWith("Map", StringComparison.Ordinal) ? throw new InvalidOperationException() : s.Length * 8;
            Assert.Equal(new[] { "ReplaceWorldMapFrame" }, LabelWrap.Wrap("ReplaceWorldMapFrame", Chars(13), late, 2));
        }

        [Fact]
        public void Wrap_Thai_KeepsMarksWithTheirLetter()
        {
            // 5 fit, but the 5th and 6th are the marks of the 4th
            Assert.Equal(new[] { "\u0E17\u0E35\u0E48", "\u0E19\u0E35\u0E48\u0E21\u0E35", "\u0E19\u0E49\u0E33" }, LabelWrap.Wrap(Thai, Chars(5), Measure, 9));

            for (int width = 3; width <= Thai.Length; width++) // 3: the longest letter with its marks
            {
                List<string> lines = LabelWrap.Wrap(Thai, Chars(width), Measure, 99);
                Assert.Equal(Thai, string.Concat(lines));
                Assert.All(lines, l => Assert.False(SitsOnTheLetterBefore(l[0]), "width " + width));
                Assert.All(lines, l => Assert.True(Measure(l) <= Chars(width), "width " + width));
            }
        }

        // ---------------------------------------------------------------- Elide

        [Fact]
        public void Elide_TextThatFits_IsUnchanged()
        {
            Assert.Equal("abcdef", LabelWrap.Elide("abcdef", Chars(6), Measure));
        }

        [Fact]
        public void Elide_CutsWithAnEllipsis()
        {
            Assert.Equal("abcdefg...", LabelWrap.Elide("abcdefghijklmnop", Chars(10), Measure));
            // no trailing space before the ellipsis
            Assert.Equal("abc...", LabelWrap.Elide("abc defghij", Chars(7), Measure));
        }

        [Fact]
        public void Elide_Thai_KeepsMarksWithTheirLetter()
        {
            Assert.Equal("\u0E17\u0E35\u0E48...", LabelWrap.Elide(Thai, Chars(8), Measure));

            for (int width = 6; width < Thai.Length; width++) // 6: the first letter with its marks, and the ellipsis
            {
                string cut = LabelWrap.Elide(Thai, Chars(width), Measure);
                Assert.EndsWith(LabelWrap.Ellipsis, cut, StringComparison.Ordinal);
                string kept = cut.Substring(0, cut.Length - LabelWrap.Ellipsis.Length);
                Assert.NotEmpty(kept);
                Assert.StartsWith(kept, Thai, StringComparison.Ordinal);
                Assert.False(SitsOnTheLetterBefore(Thai[kept.Length]), "width " + width);
            }
        }

        [Fact]
        public void Elide_NothingFits_IsEmpty()
        {
            Assert.Equal("", LabelWrap.Elide("abcdef", Chars(2), Measure));
            Assert.Equal("", LabelWrap.Elide("abcdef", 0, Measure));
        }

        [Fact]
        public void Elide_OnlyTheEllipsisFits_IsTheEllipsis()
        {
            Assert.Equal(LabelWrap.Ellipsis, LabelWrap.Elide("abcdef", Chars(3), Measure));
            Assert.Equal(LabelWrap.Ellipsis, LabelWrap.Elide("abcdef", Chars(3) + 7, Measure));
        }

        [Fact]
        public void Elide_NullOrEmptyTextOrNoMeasure()
        {
            Assert.Equal("", LabelWrap.Elide(null, Chars(10), Measure));
            Assert.Equal("", LabelWrap.Elide("", Chars(10), Measure));
            Assert.Equal("abcdefghijkl", LabelWrap.Elide("abcdefghijkl", Chars(2), null));
        }
    }
}
