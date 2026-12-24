using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Licensing;
using Xunit;

namespace BetterMods.Tests
{
    public class LicensePromptTextTests
    {
        private static LicenseInfo Info(string baseText = "text", string agreement = null)
        {
            return new LicenseInfo
            {
                ModId = "alpha",
                Name = "Alpha",
                Version = "1.2.0",
                Declaration = new LicenseDeclaration { Type = "MIT", BaseLicense = "LICENSE.txt", EndUserAgreement = agreement == null ? null : "EULA.txt" },
                BaseText = baseText,
                AgreementText = agreement
            };
        }

        [Theory]
        [InlineData(1, 1, "Mod license")]
        [InlineData(2, 5, "Mod license (2 of 5)")]
        public void Title_CountsOnlySeveral(int number, int total, string expected)
        {
            Assert.Equal(expected, LicensePromptText.Title(number, total));
        }

        [Fact]
        public void Header_NamesModTypeAndConsequence()
        {
            string header = LicensePromptText.HeaderVtml(Info(), LicensePromptKind.Install, changed: false);

            Assert.Contains("<strong>Alpha 1.2.0</strong>", header);
            Assert.Contains("License type: MIT", header);
            Assert.Contains("not installed", header);
            Assert.DoesNotContain("has changed", header);
            Assert.Contains("has changed", LicensePromptText.HeaderVtml(Info(), LicensePromptKind.Install, changed: true));
        }

        [Fact]
        public void Header_NamesBothTexts()
        {
            string header = LicensePromptText.HeaderVtml(Info(agreement: "agreement"), LicensePromptKind.Install, changed: false);

            Assert.Contains("LICENSE.txt", header);
            Assert.Contains("EULA.txt", header);
        }

        [Fact]
        public void Header_NamesWhatGoesOffWithIt_AsPlainText()
        {
            string header = LicensePromptText.HeaderVtml(Info(), LicensePromptKind.WorldStart, false, new[] { "Beta 1.0.0", "<i>Gamma" });

            Assert.Contains("also switches off", header);
            Assert.Contains("Beta 1.0.0", header);
            Assert.Contains("&lt;i&gt;Gamma", header);
            Assert.DoesNotContain("also switches off", LicensePromptText.HeaderVtml(Info(), LicensePromptKind.WorldStart, false, new string[0]));
            Assert.Contains("stay switched off", LicensePromptText.HeaderVtml(Info(), LicensePromptKind.Enable, false, new[] { "Beta" }));
        }

        [Fact]
        public void Pages_KnowTheirText_AndTheBlockedLineNamesIt()
        {
            List<LicensePage> pages = LicensePromptText.Pages(Info("a\nb\nc", "agreement"), 80, 2);

            Assert.Equal(new[] { 0, 0, 1 }, pages.Select(page => page.Document));
            Assert.Contains("EULA.txt", LicensePromptText.AcceptBlockedVtml(new[] { pages[2].Heading }));
            Assert.Equal("", LicensePromptText.AcceptBlockedVtml(new string[0]));
        }

        [Fact]
        public void EveryKind_SaysWhatDecliningDoes()
        {
            foreach (LicensePromptKind kind in Enum.GetValues<LicensePromptKind>())
            {
                Assert.Contains("If you decline", LicensePromptText.HeaderVtml(Info(), kind, changed: false));
            }
        }

        [Fact]
        public void AuthorText_CannotAddMarkup()
        {
            LicenseInfo info = Info("<a href=\"https://example.com\">x</a> &lt;b&gt; & <strong>y");
            info.Name = "<a href=\"x\">Alpha</a>";
            info.Declaration.Type = "<font size=99>";
            info.Declaration.BaseLicense = "<i>.txt";

            string header = LicensePromptText.HeaderVtml(info, LicensePromptKind.Enable, changed: false);
            Assert.Equal(2, header.Count(c => c == '<'));
            Assert.Equal(2, header.Count(c => c == '>'));

            foreach (LicensePage page in LicensePromptText.Pages(info))
            {
                Assert.DoesNotContain('<', page.Heading);
                Assert.DoesNotContain('>', page.Heading);
                Assert.DoesNotContain('<', page.Body);
                Assert.DoesNotContain('>', page.Body);
            }
        }

        [Fact]
        public void Pages_LicenseThenAgreement()
        {
            List<LicensePage> pages = LicensePromptText.Pages(Info("one", "two"));

            Assert.Equal(2, pages.Count);
            Assert.Contains("LICENSE.txt", pages[0].Heading);
            Assert.Equal("one", pages[0].Body);
            Assert.Contains("EULA.txt", pages[1].Heading);
            Assert.Equal("two", pages[1].Body);
        }

        [Fact]
        public void Split_CutsAtLineEnds_AndLosesNothing()
        {
            string text = string.Join("\n", Enumerable.Range(1, 25).Select(i => "line " + i));
            List<string> pages = LicensePromptText.Split(text, 40, 10);

            Assert.Equal(3, pages.Count);
            Assert.All(pages, page => Assert.True(page.Split('\n').Length <= 10));
            Assert.Equal(text, string.Join("\n", pages));
        }

        [Fact]
        public void Split_CountsWrappedLines()
        {
            // Three lines each at 40 columns, so three of them fit on ten lines.
            string text = string.Join("\n", Enumerable.Repeat(new string('a', 100), 6));

            Assert.Equal(new[] { 3, 3 }, LicensePromptText.Split(text, 40, 10).Select(page => page.Split('\n').Length));
        }

        [Fact]
        public void Split_OneEndlessLine_LosesNothing()
        {
            string text = string.Concat(Enumerable.Range(0, 5000).Select(i => (char)('a' + i % 26)));
            List<string> pages = LicensePromptText.Split(text, 40, 10);

            Assert.All(pages, page => Assert.True(page.Length <= 400));
            Assert.Equal(text, string.Concat(pages));
        }

        [Fact]
        public void Split_WideCharacters_FillPagesFaster()
        {
            Assert.Single(LicensePromptText.Split(new string('a', 400), 40, 10));
            Assert.Equal(2, LicensePromptText.Split(new string('\u4e00', 400), 40, 10).Count);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void Split_Nothing_IsOnePage(string text)
        {
            Assert.Equal(new[] { "" }, LicensePromptText.Split(text, 40, 10));
        }

        [Fact]
        public void CloseLabel_OnlyWhereClosingIsNotDeclining()
        {
            Assert.Equal("Not now", LicensePromptText.CloseLabel(LicensePromptKind.StartUp));
            Assert.NotNull(LicensePromptText.CloseLabel(LicensePromptKind.Profile));
            Assert.NotNull(LicensePromptText.CloseLabel(LicensePromptKind.WorldStart));
            Assert.Null(LicensePromptText.CloseLabel(LicensePromptKind.Install));
            Assert.Null(LicensePromptText.CloseLabel(LicensePromptKind.ServerJoin));
        }

        [Fact]
        public void List_ShowsThree_AndCountsTheRest()
        {
            Assert.Equal("Alpha 1.2.0", LicensePromptText.List(new[] { Info() }));
            Assert.EndsWith("and 2 more", LicensePromptText.List(Enumerable.Range(0, 5).Select(_ => Info()).ToList()));
        }
    }
}
