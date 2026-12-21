using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace BetterMods.Tests
{
    public class OperationLogRulesTests
    {
        private static readonly DateTime Base = new DateTime(2026, 1, 2, 12, 0, 0);

        // ---------------------------------------------------------------- helpers

        private static OperationLogLine L(int i, OperationLogLevel level = OperationLogLevel.Info, string text = null)
        {
            return new OperationLogLine { Time = Base.AddSeconds(i), Level = level, Text = text ?? "l" + i };
        }

        private static List<OperationLogLine> Lines(int count, params (int index, OperationLogLevel level)[] problems)
        {
            List<OperationLogLine> lines = Enumerable.Range(0, count).Select(i => L(i)).ToList();
            foreach ((int index, OperationLogLevel level) in problems) lines[index] = L(index, level);
            return lines;
        }

        private static string Info(int i) => "12:00:" + i.ToString("00") + "       l" + i;

        private static string Err(int i) => "12:00:" + i.ToString("00") + " ERROR l" + i;

        private static string Warn(int i) => "12:00:" + i.ToString("00") + " WARN  l" + i;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Recurse(int depth)
        {
            if (depth <= 0) throw new InvalidOperationException("deep");
            int r = Recurse(depth - 1);
            return r + 1;
        }

        private static Exception Thrown(Func<int> action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                return e;
            }

            throw new InvalidOperationException("expected a throw");
        }

        // ---------------------------------------------------------------- SplitMessage

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("\r\n\t\n")]
        public void SplitMessage_NullOrBlank_NoLines(string text)
        {
            Assert.Empty(OperationLogRules.SplitMessage(text));
        }

        [Fact]
        public void SplitMessage_StripsLeadingPrefix()
        {
            Assert.Equal(new[] { "Purged 2 copies" }, OperationLogRules.SplitMessage("[BetterMods] Purged 2 copies"));
        }

        [Fact]
        public void SplitMessage_PrefixOnlyAtTheStart()
        {
            Assert.Equal(new[] { "first", "[BetterMods] second" },
                OperationLogRules.SplitMessage("[BetterMods] first\n[BetterMods] second"));
            Assert.Equal(new[] { "x [BetterMods] y" }, OperationLogRules.SplitMessage("x [BetterMods] y"));
        }

        [Fact]
        public void SplitMessage_PrefixAlone_NoLines()
        {
            Assert.Empty(OperationLogRules.SplitMessage("[BetterMods] "));
        }

        [Fact]
        public void SplitMessage_SplitsOnCrLfCrAndLf()
        {
            Assert.Equal(new[] { "a", "b", "c", "d" }, OperationLogRules.SplitMessage("a\r\nb\rc\nd"));
        }

        [Fact]
        public void SplitMessage_TabsToSpaces_TrimsTrailing_DropsEmpty()
        {
            List<string> lines = OperationLogRules.SplitMessage("\tlead\tmid  \t\n\n   \r\n  keep leading   ");

            Assert.Equal(new[] { " lead mid", "  keep leading" }, lines);
        }

        [Fact]
        public void SplitMessage_LongLine_CutToMaxCharsWithEllipsis()
        {
            List<string> lines = OperationLogRules.SplitMessage(new string('x', 25), 10);

            Assert.Single(lines);
            Assert.Equal("xxxxxxx...", lines[0]);
            Assert.Equal(10, lines[0].Length);
        }

        [Theory]
        [InlineData("abcde\u0301fghij", "abcd...")]             // 5 would be kept, the 6th is the accent of the 5th
        [InlineData("abcd\u0E17\u0E35\u0E48xyz", "abcd...")]    // a Thai letter and its marks
        [InlineData("abcd\u0E19\u0E33xyz", "abcd...")]          // Thai SARA AM
        [InlineData("abcd\ud83d\ude00xyz", "abcd...")]          // a surrogate pair
        [InlineData("abce\u0301fghij", "abce\u0301...")]        // the accent is still kept
        public void SplitMessage_LongLine_NotCutInsideACharacter(string text, string expected)
        {
            Assert.Equal(new[] { expected }, OperationLogRules.SplitMessage(text, 8));
        }

        [Fact]
        public void SplitMessage_LineAtMaxChars_Untouched()
        {
            Assert.Equal(new[] { new string('x', 10) }, OperationLogRules.SplitMessage(new string('x', 10), 10));
        }

        [Fact]
        public void SplitMessage_DefaultCap_IsMaxLineChars()
        {
            string line = OperationLogRules.SplitMessage(new string('y', OperationLogRules.MaxLineChars + 50))[0];

            Assert.Equal(OperationLogRules.MaxLineChars, line.Length);
            Assert.EndsWith("...", line);
        }

        [Fact]
        public void SplitMessage_EachLineCutSeparately()
        {
            Assert.Equal(new[] { "abc...", "short" }, OperationLogRules.SplitMessage("abcdefghij\nshort", 6));
        }

        // ---------------------------------------------------------------- ExceptionLines

        [Fact]
        public void ExceptionLines_Null_NoLines()
        {
            Assert.Empty(OperationLogRules.ExceptionLines(null));
        }

        [Fact]
        public void ExceptionLines_NotThrown_TypeAndMessageOnly()
        {
            Assert.Equal(new[] { "InvalidOperationException: it broke" },
                OperationLogRules.ExceptionLines(new InvalidOperationException("it broke")));
        }

        [Fact]
        public void ExceptionLines_InnerExceptions_CausedBy()
        {
            Exception e = new InvalidOperationException("outer",
                new System.IO.IOException("middle", new UnauthorizedAccessException("inner")));

            Assert.Equal(new[]
            {
                "InvalidOperationException: outer",
                "caused by IOException: middle",
                "caused by UnauthorizedAccessException: inner"
            }, OperationLogRules.ExceptionLines(e));
        }

        [Fact]
        public void ExceptionLines_DeepStack_SixIndentedFramesThenPointer()
        {
            Exception e = Thrown(() => Recurse(12));
            List<string> lines = OperationLogRules.ExceptionLines(e);

            Assert.Equal("InvalidOperationException: deep", lines[0]);
            Assert.Equal(1 + OperationLogRules.MaxStackLines + 1, lines.Count);

            for (int i = 1; i <= OperationLogRules.MaxStackLines; i++)
            {
                Assert.StartsWith("    at ", lines[i]);
                Assert.NotEqual(' ', lines[i][4]);
            }

            Assert.Equal("    ... (the full trace is in the game's log file)", lines[lines.Count - 1]);
        }

        [Fact]
        public void ExceptionLines_ShortStack_NoPointer()
        {
            Exception e = Thrown(() => Recurse(0));
            List<string> lines = OperationLogRules.ExceptionLines(e);

            Assert.Equal("InvalidOperationException: deep", lines[0]);
            Assert.InRange(lines.Count, 2, 1 + OperationLogRules.MaxStackLines);
            Assert.All(lines.Skip(1), l => Assert.StartsWith("    at ", l));
            Assert.DoesNotContain(lines, l => l.Contains("full trace"));
        }

        [Fact]
        public void ExceptionLines_CustomStackCap()
        {
            Exception e = Thrown(() => Recurse(12));
            List<string> lines = OperationLogRules.ExceptionLines(e, 2);

            Assert.Equal(1 + 2 + 1, lines.Count);
            Assert.EndsWith("(the full trace is in the game's log file)", lines[3]);
        }

        [Fact]
        public void ExceptionLines_StackCapZero_HeadOnly()
        {
            Exception e = Thrown(() => Recurse(12));

            Assert.Equal(new[] { "InvalidOperationException: deep" }, OperationLogRules.ExceptionLines(e, 0));
        }

        [Fact]
        public void ExceptionLines_MultiLineMessage_Split()
        {
            Assert.Equal(new[] { "Exception: one", "two" },
                OperationLogRules.ExceptionLines(new Exception("one\r\ntwo")));
        }

        // ---------------------------------------------------------------- TrimToCap

        [Fact]
        public void TrimToCap_AtOrUnderCap_NoOp()
        {
            List<OperationLogLine> lines = Lines(5);

            Assert.Equal(0, OperationLogRules.TrimToCap(lines, 5));
            Assert.Equal(5, lines.Count);
            Assert.Equal(0, OperationLogRules.TrimToCap(lines, 10));
            Assert.Equal(5, lines.Count);
        }

        [Fact]
        public void TrimToCap_NullList_Zero()
        {
            Assert.Equal(0, OperationLogRules.TrimToCap(null, 3));
        }

        [Fact]
        public void TrimToCap_DropsOldestInfoFirst()
        {
            List<OperationLogLine> lines = Lines(6, (1, OperationLogLevel.Error), (3, OperationLogLevel.Warning));

            int dropped = OperationLogRules.TrimToCap(lines, 4);

            Assert.Equal(2, dropped);
            Assert.Equal(new[] { "l1", "l3", "l4", "l5" }, lines.Select(l => l.Text));
        }

        [Fact]
        public void TrimToCap_ThenOldestWarnings_ThenErrors()
        {
            List<OperationLogLine> lines = new List<OperationLogLine>
            {
                L(0, OperationLogLevel.Error),
                L(1, OperationLogLevel.Warning),
                L(2),
                L(3, OperationLogLevel.Error),
                L(4, OperationLogLevel.Warning),
                L(5)
            };

            Assert.Equal(3, OperationLogRules.TrimToCap(lines, 3));
            Assert.Equal(new[] { "l0", "l3", "l4" }, lines.Select(l => l.Text));

            Assert.Equal(2, OperationLogRules.TrimToCap(lines, 1));
            Assert.Equal(new[] { "l3" }, lines.Select(l => l.Text));
        }

        [Fact]
        public void TrimToCap_AllErrors_OldestDropped()
        {
            List<OperationLogLine> lines = Enumerable.Range(0, 5).Select(i => L(i, OperationLogLevel.Error)).ToList();

            Assert.Equal(2, OperationLogRules.TrimToCap(lines, 3));
            Assert.Equal(new[] { "l2", "l3", "l4" }, lines.Select(l => l.Text));
        }

        [Fact]
        public void TrimToCap_DefaultCap_IsMaxLines()
        {
            List<OperationLogLine> lines = Lines(OperationLogRules.MaxLines + 7);

            Assert.Equal(7, OperationLogRules.TrimToCap(lines));
            Assert.Equal(OperationLogRules.MaxLines, lines.Count);
            Assert.Equal("l7", lines[0].Text);
        }

        // ---------------------------------------------------------------- FormatLine / LevelTag

        [Fact]
        public void LevelTag_FixedWidth()
        {
            Assert.Equal("ERROR", OperationLogRules.LevelTag(OperationLogLevel.Error));
            Assert.Equal("WARN ", OperationLogRules.LevelTag(OperationLogLevel.Warning));
            Assert.Equal("     ", OperationLogRules.LevelTag(OperationLogLevel.Info));
        }

        [Fact]
        public void FormatLine_TimeTagText()
        {
            DateTime t = new DateTime(2026, 3, 4, 13, 4, 5);

            Assert.Equal("13:04:05 ERROR boom", OperationLogRules.FormatLine(new OperationLogLine { Time = t, Level = OperationLogLevel.Error, Text = "boom" }));
            Assert.Equal("13:04:05 WARN  hmm", OperationLogRules.FormatLine(new OperationLogLine { Time = t, Level = OperationLogLevel.Warning, Text = "hmm" }));
            Assert.Equal("13:04:05       ok", OperationLogRules.FormatLine(new OperationLogLine { Time = t, Level = OperationLogLevel.Info, Text = "ok" }));
        }

        [Fact]
        public void FormatLine_NullLineOrText()
        {
            Assert.Equal("", OperationLogRules.FormatLine(null));
            Assert.Equal("12:00:00       ", OperationLogRules.FormatLine(new OperationLogLine { Time = Base, Text = null }));
        }

        // ---------------------------------------------------------------- ErrorReport

        [Fact]
        public void ErrorReport_Header_UsesTrimmedTitle()
        {
            Assert.StartsWith("BetterMods - Purge Carry On\n", OperationLogRules.ErrorReport("  Purge Carry On  ", Lines(1)));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void ErrorReport_BlankTitle_OperationLog(string title)
        {
            Assert.StartsWith("BetterMods - operation log\n", OperationLogRules.ErrorReport(title, Lines(1)));
        }

        [Fact]
        public void ErrorReport_Empty_NothingWasLogged()
        {
            Assert.Equal("BetterMods - Purge\n(nothing was logged)\n", OperationLogRules.ErrorReport("Purge", new List<OperationLogLine>()));
            Assert.Equal("BetterMods - Purge\n(nothing was logged)\n", OperationLogRules.ErrorReport("Purge", null));
        }

        [Fact]
        public void ErrorReport_NoProblems_EveryLine()
        {
            string expected = "BetterMods - Purge\n" + string.Join("", Enumerable.Range(0, 5).Select(i => Info(i) + "\n"));

            Assert.Equal(expected, OperationLogRules.ErrorReport("Purge", Lines(5)));
        }

        [Fact]
        public void ErrorReport_ProblemWithContext_LeadingEllipsis()
        {
            List<OperationLogLine> lines = Lines(10, (7, OperationLogLevel.Error));

            Assert.Equal(
                "BetterMods - Purge\n...\n" + Info(5) + "\n" + Info(6) + "\n" + Err(7) + "\n",
                OperationLogRules.ErrorReport("Purge", lines, 2));
        }

        [Fact]
        public void ErrorReport_ProblemAtStart_NoLeadingEllipsis()
        {
            List<OperationLogLine> lines = Lines(4, (0, OperationLogLevel.Warning));

            Assert.Equal("BetterMods - Purge\n" + Warn(0) + "\n", OperationLogRules.ErrorReport("Purge", lines, 3));
        }

        [Fact]
        public void ErrorReport_ContextReachesStart_NoLeadingEllipsis()
        {
            List<OperationLogLine> lines = Lines(5, (2, OperationLogLevel.Error));

            Assert.Equal("BetterMods - Purge\n" + Info(0) + "\n" + Info(1) + "\n" + Err(2) + "\n",
                OperationLogRules.ErrorReport("Purge", lines, 3));
        }

        [Fact]
        public void ErrorReport_OverlappingRangesMerged_GapsMarked()
        {
            List<OperationLogLine> lines = Lines(10,
                (3, OperationLogLevel.Error), (5, OperationLogLevel.Warning), (9, OperationLogLevel.Error));

            string expected = "BetterMods - Purge\n"
                              + "...\n"
                              + Info(1) + "\n" + Info(2) + "\n" + Err(3) + "\n" + Info(4) + "\n" + Warn(5) + "\n"
                              + "...\n"
                              + Info(7) + "\n" + Info(8) + "\n" + Err(9) + "\n";

            Assert.Equal(expected, OperationLogRules.ErrorReport("Purge", lines, 2));
        }

        [Fact]
        public void ErrorReport_AdjacentRanges_NoEllipsisBetween()
        {
            // Ranges 0..2 and 3..5 touch without overlapping: nothing is skipped between them.
            List<OperationLogLine> lines = Lines(6, (2, OperationLogLevel.Error), (5, OperationLogLevel.Error));

            string report = OperationLogRules.ErrorReport("Purge", lines, 2);

            Assert.DoesNotContain("...", report);
            Assert.Equal(1 + 6, report.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        }

        [Fact]
        public void ErrorReport_DefaultContext_IsThree()
        {
            List<OperationLogLine> lines = Lines(10, (8, OperationLogLevel.Error));

            Assert.Equal(
                "BetterMods - Purge\n...\n" + Info(5) + "\n" + Info(6) + "\n" + Info(7) + "\n" + Err(8) + "\n",
                OperationLogRules.ErrorReport("Purge", lines));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-4)]
        public void ErrorReport_ZeroOrNegativeContext_ProblemsOnly(int context)
        {
            List<OperationLogLine> lines = Lines(6, (2, OperationLogLevel.Error), (4, OperationLogLevel.Warning));

            Assert.Equal("BetterMods - Purge\n...\n" + Err(2) + "\n...\n" + Warn(4) + "\n",
                OperationLogRules.ErrorReport("Purge", lines, context));
        }

        [Fact]
        public void ErrorReport_LinesAfterLastProblem_Omitted()
        {
            List<OperationLogLine> lines = Lines(6, (1, OperationLogLevel.Error));

            string report = OperationLogRules.ErrorReport("Purge", lines, 1);

            Assert.Equal("BetterMods - Purge\n" + Info(0) + "\n" + Err(1) + "\n", report);
        }

        [Fact]
        public void ErrorReport_UsesGivenNewline()
        {
            List<OperationLogLine> lines = Lines(5, (4, OperationLogLevel.Error));

            Assert.Equal(
                "BetterMods - Purge\r\n...\r\n" + Info(2) + "\r\n" + Info(3) + "\r\n" + Err(4) + "\r\n",
                OperationLogRules.ErrorReport("Purge", lines, 2, "\r\n"));
            Assert.Equal("BetterMods - Purge\r\n(nothing was logged)\r\n",
                OperationLogRules.ErrorReport("Purge", null, 2, "\r\n"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void ErrorReport_NullOrEmptyNewline_FallsBackToLf(string newline)
        {
            Assert.Equal("BetterMods - Purge\n" + Info(0) + "\n", OperationLogRules.ErrorReport("Purge", Lines(1), 3, newline));
        }

        // ---------------------------------------------------------------- ToVtml

        [Fact]
        public void ToVtml_EscapesAmpersandAndAngles()
        {
            List<OperationLogLine> lines = new List<OperationLogLine> { L(0, OperationLogLevel.Info, "a <b> & c&amp;") };

            Assert.Equal("   12:00:00       a &lt;b&gt; &amp; c&amp;amp;", OperationLogRules.ToVtml(lines, "#ff0000", "#ffff00"));
        }

        [Fact]
        public void ToVtml_ErrorAndWarning_FontAndMarker()
        {
            List<OperationLogLine> lines = new List<OperationLogLine>
            {
                L(0, OperationLogLevel.Error, "bad <x>"),
                L(1, OperationLogLevel.Warning, "meh")
            };

            Assert.Equal(
                "<font color=\"#ff0000\">&gt;&gt; 12:00:00 ERROR bad &lt;x&gt;</font>\n"
                + "<font color=\"#AbCd09\">&gt;&gt; 12:00:01 WARN  meh</font>",
                OperationLogRules.ToVtml(lines, "#ff0000", "#AbCd09"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("red")]
        [InlineData("#fff")]
        [InlineData("ff0000")]
        [InlineData("#ff00000")]
        [InlineData("#gg0000")]
        [InlineData("#ff00\"0")]
        public void ToVtml_InvalidColour_NoFontTagButMarkerStays(string colour)
        {
            List<OperationLogLine> lines = new List<OperationLogLine>
            {
                L(0, OperationLogLevel.Error, "bad"),
                L(1, OperationLogLevel.Warning, "meh")
            };

            string vtml = OperationLogRules.ToVtml(lines, colour, colour);

            Assert.Equal("&gt;&gt; 12:00:00 ERROR bad\n&gt;&gt; 12:00:01 WARN  meh", vtml);
            Assert.DoesNotContain("<font", vtml);
        }

        [Fact]
        public void ToVtml_InfoLine_NoColour()
        {
            List<OperationLogLine> lines = new List<OperationLogLine> { L(0, OperationLogLevel.Info, "fine") };

            Assert.Equal("   12:00:00       fine", OperationLogRules.ToVtml(lines, "#ff0000", "#ffff00"));
        }

        [Fact]
        public void ToVtml_JoinedByLf_NullLinesSkipped()
        {
            List<OperationLogLine> lines = new List<OperationLogLine> { null, L(0), null, L(1), L(2), null };

            string vtml = OperationLogRules.ToVtml(lines, "#ff0000", "#ffff00");

            Assert.Equal(string.Join("\n", "   " + Info(0), "   " + Info(1), "   " + Info(2)), vtml);
            Assert.DoesNotContain("\r", vtml);
        }

        [Fact]
        public void ToVtml_Empty_NothingWasLogged()
        {
            Assert.Equal("(nothing was logged)", OperationLogRules.ToVtml(new List<OperationLogLine>(), "#ff0000", "#ffff00"));
            Assert.Equal("(nothing was logged)", OperationLogRules.ToVtml(null, "#ff0000", "#ffff00"));
        }

        // ---------------------------------------------------------------- CountsText

        [Theory]
        [InlineData(1, 2, "1 error, 2 warnings")]
        [InlineData(2, 1, "2 errors, 1 warning")]
        [InlineData(1, 1, "1 error, 1 warning")]
        [InlineData(3, 0, "3 errors")]
        [InlineData(1, 0, "1 error")]
        [InlineData(0, 1, "1 warning")]
        [InlineData(0, 4, "4 warnings")]
        [InlineData(0, 0, "No errors")]
        [InlineData(-1, -2, "No errors")]
        public void CountsText_Cases(int errors, int warnings, string expected)
        {
            Assert.Equal(expected, OperationLogRules.CountsText(errors, warnings));
        }

        // ---------------------------------------------------------------- ToHexColor

        [Fact]
        public void ToHexColor_Basic()
        {
            Assert.Equal("#ff8080", OperationLogRules.ToHexColor(new[] { 1.0, 0.5, 0.5 }));
            Assert.Equal("#000000", OperationLogRules.ToHexColor(new[] { 0.0, 0.0, 0.0 }));
        }

        [Fact]
        public void ToHexColor_AlphaIgnored()
        {
            Assert.Equal("#ff8080", OperationLogRules.ToHexColor(new[] { 1.0, 0.5, 0.5, 0.25 }));
        }

        [Fact]
        public void ToHexColor_Clamped()
        {
            Assert.Equal("#ff00ff", OperationLogRules.ToHexColor(new[] { 2.0, -1.0, 7.5 }));
            Assert.Equal("#ff0000", OperationLogRules.ToHexColor(new[] { double.PositiveInfinity, double.NegativeInfinity, 0.0 }));
        }

        [Fact]
        public void ToHexColor_NaN_IsZero()
        {
            Assert.Equal("#00ff00", OperationLogRules.ToHexColor(new[] { double.NaN, 1.0, double.NaN }));
        }

        [Fact]
        public void ToHexColor_NullOrShort_Null()
        {
            Assert.Null(OperationLogRules.ToHexColor(null));
            Assert.Null(OperationLogRules.ToHexColor(new double[0]));
            Assert.Null(OperationLogRules.ToHexColor(new[] { 1.0, 0.5 }));
        }

        [Fact]
        public void ToHexColor_OutputAcceptedByToVtml()
        {
            string colour = OperationLogRules.ToHexColor(new[] { 0.9, 0.2, 0.2, 1.0 });
            List<OperationLogLine> lines = new List<OperationLogLine> { L(0, OperationLogLevel.Error, "x") };

            Assert.StartsWith("<font color=\"" + colour + "\">", OperationLogRules.ToVtml(lines, colour, colour));
        }
    }
}
