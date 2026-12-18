using BetterMods.Diagnostics;
using Xunit;

namespace BetterMods.Tests
{
    public class DiagnosticsEntryRulesTests
    {
        [Theory]
        [InlineData(true, true, true, DiagnosticsEntryState.Recording)]
        [InlineData(true, false, false, DiagnosticsEntryState.Recording)]
        [InlineData(false, true, true, DiagnosticsEntryState.NextLaunch)]
        [InlineData(false, true, false, DiagnosticsEntryState.NextLaunch)]
        [InlineData(false, false, true, DiagnosticsEntryState.OffWithData)]
        [InlineData(false, false, false, DiagnosticsEntryState.Off)]
        public void State_FromRecordingSettingsAndFolder(bool recording, bool enabled, bool folder, DiagnosticsEntryState expected)
        {
            Assert.Equal(expected, DiagnosticsEntryRules.State(recording, enabled, folder));
        }

        [Theory]
        [InlineData(DiagnosticsEntryState.Recording, DiagnosticsEntryAction.OpenReport)]
        [InlineData(DiagnosticsEntryState.NextLaunch, DiagnosticsEntryAction.OpenReport)]
        [InlineData(DiagnosticsEntryState.OffWithData, DiagnosticsEntryAction.OpenReport)]
        [InlineData(DiagnosticsEntryState.Off, DiagnosticsEntryAction.AskToEnable)]
        public void ActionFor_AsksOnlyWhenOffWithNothingToShow(DiagnosticsEntryState state, DiagnosticsEntryAction expected)
        {
            Assert.Equal(expected, DiagnosticsEntryRules.ActionFor(state));
        }

        [Theory]
        [InlineData(DiagnosticsEntryState.Recording, "is ON for this launch")]
        [InlineData(DiagnosticsEntryState.NextLaunch, "starts with the next game launch. Click to open the report")]
        [InlineData(DiagnosticsEntryState.OffWithData, "is off. Click to open the report of earlier recordings")]
        [InlineData(DiagnosticsEntryState.Off, "is off. Click to turn it on")]
        public void Tooltip_FirstLineSaysStateAndClick(DiagnosticsEntryState state, string expected)
        {
            string text = DiagnosticsEntryRules.Tooltip(state, @"C:\x\Diagnostics", 50);

            string first = text.Split('\n')[0];
            Assert.Contains(expected, first);
            Assert.StartsWith("Diagnostics recording", first);
        }

        [Fact]
        public void Tooltip_FolderAndCap_InvariantNumbers_AsciiOnly()
        {
            string text = DiagnosticsEntryRules.Tooltip(DiagnosticsEntryState.Recording, @"C:\Users\x\ModConfig\BetterMods\Diagnostics", 1234);

            Assert.Contains("\n\nData folder: C:\\Users\\x\\ModConfig\\BetterMods\\Diagnostics\n", text);
            Assert.Contains("Up to 1234 MB on disk", text);
            Assert.Contains("Diagnostics.MaxDiskMB", text);
            Assert.Contains(DiagnosticsSettings.MinMaxDiskMB + " to " + DiagnosticsSettings.MaxMaxDiskMB + ").", text);
            Assert.Contains("Nothing leaves this computer.", text);
            foreach (char c in text) Assert.True(c < 128, "non-ASCII char U+" + ((int)c).ToString("X4"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void Tooltip_UnknownFolder_LineOmitted(string folder)
        {
            string text = DiagnosticsEntryRules.Tooltip(DiagnosticsEntryState.Off, folder, 50);

            Assert.DoesNotContain("Data folder", text);
            Assert.Contains("Up to 50 MB on disk", text);
        }

        [Fact]
        public void Labels_AsciiOnly_AndNonEmpty()
        {
            foreach (string s in new[] { DiagnosticsEntryRules.ButtonLabel, DiagnosticsEntryRules.EnableTitle, DiagnosticsEntryRules.EnableQuestion, DiagnosticsEntryRules.EnableConfirm })
            {
                Assert.False(string.IsNullOrWhiteSpace(s));
                foreach (char c in s) Assert.True(c < 128);
            }

            Assert.Contains("next game launch", DiagnosticsEntryRules.EnableQuestion);
        }
    }
}
