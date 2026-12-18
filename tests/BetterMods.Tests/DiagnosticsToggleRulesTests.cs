using System.Linq;
using BetterMods.Diagnostics;
using Xunit;

namespace BetterMods.Tests
{
    public class DiagnosticsToggleRulesTests
    {
        private static void AssertAscii(string text)
        {
            Assert.All(text, c => Assert.InRange((int)c, 0x20, 0x7E));
        }

        // ---------------------------------------------------------------- ShowsToggle

        [Theory]
        [InlineData("bettermods")]
        [InlineData("BetterMods")]
        [InlineData(" bettermods ")]
        public void ShowsToggle_BetterModsAnyCaseOrPadding_True(string modId)
        {
            Assert.True(DiagnosticsToggleRules.ShowsToggle(modId));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("bettermods2")]
        [InlineData("betteruix")]
        [InlineData("game")]
        public void ShowsToggle_OtherOrBlankIds_False(string modId)
        {
            Assert.False(DiagnosticsToggleRules.ShowsToggle(modId));
        }

        // ---------------------------------------------------------------- IconFor / AfterClick

        [Theory]
        [InlineData(true, DiagnosticsToggleIcon.Plain)]
        [InlineData(false, DiagnosticsToggleIcon.Slashed)]
        public void IconFor_PlainWhenOn_SlashedWhenOff(bool enabled, DiagnosticsToggleIcon expected)
        {
            Assert.Equal(expected, DiagnosticsToggleRules.IconFor(enabled));
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void AfterClick_Negates(bool enabled, bool expected)
        {
            Assert.Equal(expected, DiagnosticsToggleRules.AfterClick(enabled));
        }

        // ---------------------------------------------------------------- Tooltip

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void Tooltip_StartsWithSetting_SaysWhatClickDoes_Ascii(bool enabled, bool recording)
        {
            string t = DiagnosticsToggleRules.Tooltip(enabled, recording);

            Assert.StartsWith(enabled ? "Diagnostics: on" : "Diagnostics: off", t);
            Assert.Contains(enabled ? "disable" : "enable", t, System.StringComparison.OrdinalIgnoreCase);
            if (enabled) Assert.Contains("Click to disable", t);
            else Assert.Contains("to enable", t);
            AssertAscii(t);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Tooltip_NotRecording_MentionsNextGameLaunch(bool enabled)
        {
            Assert.Contains("next game launch", DiagnosticsToggleRules.Tooltip(enabled, false));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Tooltip_Recording_MentionsCurrentLaunch(bool enabled)
        {
            Assert.Contains("this launch", DiagnosticsToggleRules.Tooltip(enabled, true));
        }

        [Fact]
        public void Tooltip_DisableWhileRecording_SaysDataIsKept()
        {
            Assert.Contains("data is kept", DiagnosticsToggleRules.Tooltip(true, true));
        }

        [Fact]
        public void Tooltip_AllFourTextsDiffer()
        {
            string[] all =
            {
                DiagnosticsToggleRules.Tooltip(true, true),
                DiagnosticsToggleRules.Tooltip(true, false),
                DiagnosticsToggleRules.Tooltip(false, true),
                DiagnosticsToggleRules.Tooltip(false, false)
            };

            Assert.Equal(4, all.Distinct().Count());
        }

        // ---------------------------------------------------------------- ToggleLog

        private const string UnsavedSuffix = "(Not saved to bettermods.json";

        [Theory]
        [InlineData(true, true, true)]
        [InlineData(true, true, false)]
        [InlineData(true, false, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, true)]
        [InlineData(false, true, false)]
        [InlineData(false, false, true)]
        [InlineData(false, false, false)]
        public void ToggleLog_PrefixAsciiAndUnsavedSuffixOnlyWhenNotSaved(bool nowEnabled, bool recording, bool saved)
        {
            string line = DiagnosticsToggleRules.ToggleLog(nowEnabled, recording, saved);

            Assert.StartsWith("[BetterMods]", line);
            AssertAscii(line);
            if (saved) Assert.DoesNotContain(UnsavedSuffix, line);
            else Assert.EndsWith("the change lasts for this session only.)", line);
            if (!saved) Assert.Contains(UnsavedSuffix, line);
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void ToggleLog_Unsaved_IsSavedTextPlusSuffix(bool nowEnabled, bool recording)
        {
            string saved = DiagnosticsToggleRules.ToggleLog(nowEnabled, recording, true);
            string unsaved = DiagnosticsToggleRules.ToggleLog(nowEnabled, recording, false);

            Assert.StartsWith(saved, unsaved);
            Assert.True(unsaved.Length > saved.Length);
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void ToggleLog_Off_SaysDataIsKept(bool recording, bool saved)
        {
            Assert.Contains("data is kept", DiagnosticsToggleRules.ToggleLog(false, recording, saved));
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void ToggleLog_SaysOnOrOff(bool recording, bool saved)
        {
            Assert.Contains("switched on", DiagnosticsToggleRules.ToggleLog(true, recording, saved));
            Assert.Contains("switched off", DiagnosticsToggleRules.ToggleLog(false, recording, saved));
        }
    }
}
