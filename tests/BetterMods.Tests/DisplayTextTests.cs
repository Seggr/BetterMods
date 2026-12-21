using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary><see cref="ModUpdateRules.DisplayLine"/> (shown text) against <see cref="ModUpdateRules.AsciiLine"/> (identifiers), and where a text may be cut.</summary>
    public class DisplayTextTests
    {
        private const string Emoji = "\U0001F600";

        [Theory]
        [InlineData("J\u00fcrgen")]
        [InlineData("\u0418\u0432\u0430\u043d")]                 // Cyrillic
        [InlineData("\u592a\u90ce \u30e2\u30c3\u30c9")]          // Japanese
        [InlineData("\ud55c\uad6d\uc5b4")]                       // Korean
        [InlineData("\u0645\u0631\u062d\u0628\u0627")]           // Arabic
        [InlineData("\u0e17\u0e35\u0e48")]                       // Thai, with combining marks
        [InlineData("e\u0301 \u2603 \uff01")]                    // combining acute, symbol, full-width form
        [InlineData("a < b & c > d")]                            // markup is the caller's job
        public void DisplayLine_KeepsPrintableText(string text)
        {
            Assert.Equal(text, ModUpdateRules.DisplayLine(text, 60));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" \t\r\n ")]
        [InlineData("\u0001\u0002")]
        [InlineData("\u200b\u2060\ufeff")]
        public void DisplayLine_NothingToShow_IsEmpty(string text)
        {
            Assert.Equal("", ModUpdateRules.DisplayLine(text, 60));
        }

        [Theory]
        [InlineData("a\tb\r\nc", "a b c")]
        [InlineData("a\u00a0\u3000b", "a b")]       // no-break and ideographic space
        [InlineData("a\u2028b\u2029c\u0085d", "a b c d")]
        [InlineData("a\u007f\u009bb", "a b")]       // DEL and a C1 control
        [InlineData("  a   b  ", "a b")]
        [InlineData("a \u200b b", "a b")]           // a dropped character does not keep two spaces apart
        public void DisplayLine_ControlsAndWhitespace_BecomeOneSpace(string text, string expected)
        {
            Assert.Equal(expected, ModUpdateRules.DisplayLine(text, 60));
        }

        [Theory]
        [InlineData('\u00ad')]                      // soft hyphen
        [InlineData('\u200b')]
        [InlineData('\u200d')]
        [InlineData('\u200f')]
        [InlineData('\u202e')]                      // right-to-left override
        [InlineData('\u2066')]                      // isolate
        [InlineData('\u2069')]
        [InlineData('\ufeff')]
        [InlineData('\ufe0f')]                      // variation selector
        [InlineData('\u3164')]                      // Hangul filler
        public void DisplayLine_InvisibleCharacters_AreDropped(char invisible)
        {
            Assert.Equal("carryon", ModUpdateRules.DisplayLine("carry" + invisible + "on", 60));
        }

        [Theory]
        [InlineData("a" + Emoji + "b", "a?b")]
        [InlineData(Emoji + Emoji, "??")]
        [InlineData("a\U000E0041b", "ab")]          // an invisible tag character
        [InlineData("\ufdd0\uffff", "??")]          // not characters
        public void DisplayLine_UndrawableCharacters_BecomeOneQuestionMark(string text, string expected)
        {
            Assert.Equal(expected, ModUpdateRules.DisplayLine(text, 60));
        }

        [Fact]
        public void DisplayLine_LoneSurrogates_BecomeOneQuestionMarkEach()
        {
            // Not InlineData: a lone surrogate does not survive attribute metadata.
            Assert.Equal("a?b", ModUpdateRules.DisplayLine("a" + (char)0xD83D + "b", 60));
            Assert.Equal("a?", ModUpdateRules.DisplayLine("a" + (char)0xD83D, 60));
            Assert.Equal("?a", ModUpdateRules.DisplayLine("" + (char)0xDE00 + "a", 60));
        }

        [Fact]
        public void DisplayLine_Cut_EndsInDotsWithinTheLimit()
        {
            Assert.Equal(new string('\u0436', 7) + "...", ModUpdateRules.DisplayLine(new string('\u0436', 11), 10));
            Assert.Equal(new string('\u0436', 10), ModUpdateRules.DisplayLine(new string('\u0436', 10), 10));
        }

        [Fact]
        public void DisplayLine_Cut_NeverSeparatesCombiningMarks()
        {
            // The cut at 7 would fall between the base at 5 and its two marks.
            Assert.Equal("abcde...", ModUpdateRules.DisplayLine("abcdee\u0301\u0323fghij", 10));
            // Nothing but marks: still cut, still bounded.
            Assert.Equal(10, ModUpdateRules.DisplayLine(new string('\u0301', 50), 10).Length);
        }

        [Theory]
        [InlineData("abcdef", 3, 3)]
        [InlineData("abcdef", 6, 6)]
        [InlineData("abcdef", 99, 6)]                      // over-long: all of it
        [InlineData("abcdef", 0, 0)]
        [InlineData("abcdef", -1, 0)]
        [InlineData("", 3, 0)]
        [InlineData(null, 3, 0)]
        [InlineData("abe\u0301c", 3, 2)]                   // between a letter and its accent
        [InlineData("abe\u0301c", 4, 4)]                   // after the accent
        [InlineData("a\u0E17\u0E35\u0E48b", 2, 1)]         // Thai letter with two marks
        [InlineData("a\u0E17\u0E35\u0E48b", 3, 1)]
        [InlineData("a\u0E17\u0E35\u0E48b", 4, 4)]
        [InlineData("a\u0E19\u0E49\u0E33b", 3, 1)]         // before SARA AM, which follows a mark
        [InlineData("\u0E01\u0E19\u0E33", 2, 1)]           // before SARA AM
        [InlineData("a\ud83d\ude00b", 2, 1)]               // inside a surrogate pair
        [InlineData("a\ud83d\ude00b", 3, 3)]
        [InlineData("a\ud83d\ude00\u0301b", 3, 1)]         // a pair with a mark on it
        [InlineData("\u0301\u0301\u0301\u0301", 2, 2)]     // only marks: no better place
        [InlineData("\u0E17\u0E35\u0E48b", 2, 2)]          // the first letter's own marks: the same
        public void CutPoint_KeepsCharactersWhole(string text, int length, int expected)
        {
            Assert.Equal(expected, ModUpdateRules.CutPoint(text, length));
        }

        [Fact]
        public void AsciiLine_StaysStrict()
        {
            Assert.Equal("1.0-? x", ModUpdateRules.AsciiLine("1.0-\u03b2\u00a0\tx", 60));
            Assert.Equal("a?b", ModUpdateRules.AsciiLine("a\u202eb", 60));
            Assert.Equal("abcdefg...", ModUpdateRules.AsciiLine("abcdefghijk", 10));
        }

        [Theory]
        [InlineData("&#1048;&#x432;", "\u0418\u0432")]
        [InlineData("&#xFF01;", "\uff01")]          // past the surrogate block
        [InlineData("a&#x1F600;b", "a" + Emoji + "b")]
        [InlineData("a&#xD800;b", "a b")]
        [InlineData("a&#7;b", "a b")]
        [InlineData("a&#x110000;b", "a b")]
        public void StripHtml_NumericEntities(string html, string expected)
        {
            Assert.Equal(expected, ModUpdateRules.StripHtml(html));
        }
    }
}
