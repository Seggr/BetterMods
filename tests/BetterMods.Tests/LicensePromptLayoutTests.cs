using System;
using System.Linq;
using System.Text.RegularExpressions;
using BetterMods.Gui;
using BetterMods.Licensing;
using Xunit;

namespace BetterMods.Tests
{
    public class LicensePromptLayoutTests
    {
        private const double OneLine = 24.0;

        /// <summary>What the header takes in the window: about 18 per line of about 90 characters, and 6 below it.</summary>
        private static double HeightOf(string vtml)
        {
            return Regex.Replace(vtml, "</?strong>", "").Split('\n').Sum(line => Math.Max(1, (line.Length + 89) / 90)) * 18.0 + 6.0;
        }

        [Fact]
        public void LongestHeader_LeavesTheButtonsInTheWindow_At1080pAndGuiScale2()
        {
            LicenseInfo info = new LicenseInfo
            {
                ModId = "alpha",
                Name = new string('n', 200),
                Version = "1.0.0",
                BaseText = "license",
                AgreementText = "agreement",
                Declaration = new LicenseDeclaration { Type = new string('t', 200), BaseLicense = new string('b', 200), EndUserAgreement = new string('e', 200) }
            };
            string[] dependents = Enumerable.Range(0, 30).Select(i => new string('d', 80)).ToArray();
            string blocked = LicensePromptText.AcceptBlockedVtml(LicensePromptText.Pages(LicenseTexts.English(info)).ConvertAll(page => page.Heading));

            LicensePromptLayout layout = LicensePromptLayout.Fit(540.0,
                HeightOf(LicensePromptText.HeaderVtml(info, LicenseTexts.English(info), LicensePromptKind.WorldStart, true, dependents)),
                HeightOf(LicensePromptText.NameVtml(info)), 2.0 * LicensePromptLayout.RowHeight, HeightOf(blocked) + LicensePromptLayout.Gap);

            Assert.True(layout.HeaderScrolls);
            Assert.True(layout.BodyHeight >= 80.0, "body " + layout.BodyHeight);
            Assert.True(layout.Height <= LicensePromptLayout.MaxHeight(540.0), "height " + layout.Height);
        }

        [Fact]
        public void HeaderThatFits_StaysAboveTheText()
        {
            LicensePromptLayout layout = LicensePromptLayout.Fit(1080.0, 200.0, OneLine, 34.0, 34.0);

            Assert.False(layout.HeaderScrolls);
            Assert.Equal(200.0, layout.HeaderHeight);
            Assert.Equal(460.0, layout.BodyHeight);
        }

        [Theory]
        [InlineData(540.0)]
        [InlineData(600.0)]
        [InlineData(720.0)]
        [InlineData(1080.0)]
        public void NoHeaderHeight_PushesTheButtonsOut(double window)
        {
            for (double header = OneLine; header < 900.0; header += 7.0)
            {
                LicensePromptLayout layout = LicensePromptLayout.Fit(window, header, OneLine, 68.0, 52.0);
                Assert.True(layout.Height <= LicensePromptLayout.MaxHeight(window), window + ", header " + header + ": " + layout.Height);
                Assert.True(layout.BodyHeight >= 80.0);
            }
        }
    }
}
