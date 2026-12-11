using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Config;
using Xunit;

namespace BetterMods.Tests
{
    public class ConfigPagingTests
    {
        private const double HeadingHeight = 30.0;
        private const double SettingHeight = 40.0;

        private static ConfigDisplayHeading H(string title, int level = 0) => new ConfigDisplayHeading { Title = title, Level = level };

        private static ConfigDisplaySetting S(string title) => new ConfigDisplaySetting { Title = title };

        private static Func<int, double> Heights(IReadOnlyList<ConfigDisplayItem> items) =>
            i => items[i] is ConfigDisplayHeading ? HeadingHeight : SettingHeight;

        private static List<ConfigDisplayItem> Settings(int count, string prefix = "s")
        {
            List<ConfigDisplayItem> list = new List<ConfigDisplayItem>();
            for (int i = 0; i < count; i++) list.Add(S(prefix + i));
            return list;
        }

        /// <summary>
        /// <paramref name="sections"/> level-0 headings (or none when <paramref name="topLevel"/> is false),
        /// each with <paramref name="subs"/> level-1 headings of <paramref name="leaves"/> settings.
        /// </summary>
        private static List<ConfigDisplayItem> Synthetic(int sections, int subs, int leaves, bool topLevel = true)
        {
            List<ConfigDisplayItem> items = new List<ConfigDisplayItem>();
            for (int s = 0; s < sections; s++)
            {
                if (topLevel) items.Add(H("Section " + s));
                for (int u = 0; u < subs; u++)
                {
                    items.Add(H("Sub " + s + "." + u, 1));
                    for (int k = 0; k < leaves; k++) items.Add(S("s" + s + "." + u + "." + k));
                }
            }

            return items;
        }

        private static int CountSettings(IReadOnlyList<ConfigDisplayItem> items, int start, int end)
        {
            int count = 0;
            for (int i = start; i < end; i++)
            {
                if (items[i] is ConfigDisplaySetting) count++;
            }

            return count;
        }

        private static double PageHeight(ConfigPage page, Func<int, double> heightOf)
        {
            double used = page.Carried.Sum(c => heightOf(c));
            for (int i = page.Start; i < page.End; i++) used += heightOf(i);
            return used;
        }

        /// <summary>The structural promises every paging must keep.</summary>
        private static void AssertPagesValid(IReadOnlyList<ConfigDisplayItem> items, List<ConfigPage> pages, Func<int, double> heightOf, double budget, int cap)
        {
            Assert.NotEmpty(pages);
            Assert.Equal(0, pages[0].Start);
            Assert.Equal(items.Count, pages[^1].End);

            int total = CountSettings(items, 0, items.Count);
            int settingsBefore = 0;
            for (int p = 0; p < pages.Count; p++)
            {
                ConfigPage page = pages[p];
                string where = "page " + p + " [" + page.Start + ", " + page.End + ")";

                Assert.True(page.End > page.Start, where + " is empty");
                if (p > 0) Assert.True(page.Start == pages[p - 1].End, where + " does not follow the previous page");

                Assert.Equal(settingsBefore, page.FirstSetting);
                Assert.Equal(CountSettings(items, page.Start, page.End), page.SettingCount);
                settingsBefore += page.SettingCount;

                Assert.True(page.SettingCount <= cap, where + " holds " + page.SettingCount + " settings (cap " + cap + ")");

                // Over budget only when one setting alone (with the headings in front of it) cannot fit.
                double used = PageHeight(page, heightOf);
                Assert.True(used <= budget || page.SettingCount <= 1, where + " is " + used + " tall (budget " + budget + ") with " + page.SettingCount + " settings");

                foreach (int c in page.Carried)
                {
                    Assert.True(c < page.Start, where + " carries item " + c + " from on or after its start");
                    Assert.IsType<ConfigDisplayHeading>(items[c]);
                }

                Assert.False(string.IsNullOrWhiteSpace(page.Title), where + " has no title");

                // Never ends on a heading that could have moved to the next page (a page start in the same section).
                if (page.End < items.Count && items[page.End - 1] is ConfigDisplayHeading
                    && !(items[page.End] is ConfigDisplayHeading next && next.Level <= 0))
                {
                    Assert.True(page.SettingCount == 0, where + " ends on a heading it could have moved on");
                }
            }

            Assert.Equal(total, settingsBefore);

            // Every setting on exactly one page, and PageOfSetting finds the page that holds it.
            int ordinal = 0;
            for (int i = 0; i < items.Count; i++)
            {
                if (!(items[i] is ConfigDisplaySetting)) continue;

                int[] holding = Enumerable.Range(0, pages.Count).Where(p => i >= pages[p].Start && i < pages[p].End).ToArray();
                Assert.Single(holding);
                Assert.Equal(holding[0], ConfigPaging.PageOfSetting(pages, ordinal));
                ordinal++;
            }
        }

        // ---------------------------------------------------------------- one page

        [Fact]
        public void FileThatFits_IsOnePageCoveringAll()
        {
            List<ConfigDisplayItem> items = new List<ConfigDisplayItem> { H("General"), S("a"), S("b"), H("Sub", 1), S("c") };

            List<ConfigPage> pages = ConfigPaging.Build(items, Heights(items), 1000.0, ConfigPaging.MaxSettingsPerPage);

            ConfigPage page = Assert.Single(pages);
            Assert.Equal(ConfigPaging.FallbackTitle, page.Title);
            Assert.Equal(0, page.Start);
            Assert.Equal(items.Count, page.End);
            Assert.Empty(page.Carried);
            Assert.Equal(0, page.FirstSetting);
            Assert.Equal(3, page.SettingCount);
        }

        [Fact]
        public void FileExactlyAtBudget_StillFits_OneUnitLess_Pages()
        {
            List<ConfigDisplayItem> items = new List<ConfigDisplayItem> { H("General"), S("a"), S("b"), H("Sub", 1), S("c") };
            double total = 3 * SettingHeight + 2 * HeadingHeight;

            Assert.Single(ConfigPaging.Build(items, Heights(items), total, ConfigPaging.MaxSettingsPerPage));

            List<ConfigPage> split = ConfigPaging.Build(items, Heights(items), total - 1.0, ConfigPaging.MaxSettingsPerPage);
            Assert.True(split.Count > 1);
            AssertPagesValid(items, split, Heights(items), total - 1.0, ConfigPaging.MaxSettingsPerPage);
        }

        [Fact]
        public void EmptyOrNullItems_NoPages()
        {
            Assert.Empty(ConfigPaging.Build(null, i => 10.0, 100.0, ConfigPaging.MaxSettingsPerPage));
            Assert.Empty(ConfigPaging.Build(new List<ConfigDisplayItem>(), i => 10.0, 100.0, ConfigPaging.MaxSettingsPerPage));

            Assert.Equal(-1, ConfigPaging.PageOfSetting(null, 0));
            Assert.Equal(-1, ConfigPaging.PageOfSetting(new List<ConfigPage>(), 0));
        }

        // ---------------------------------------------------------------- invariants

        [Theory]
        [InlineData(4, 3, 5, 400.0)]
        [InlineData(2, 5, 30, 600.0)]
        [InlineData(1, 1, 300, 5000.0)]   // the settings cap, not the height, splits this one
        [InlineData(6, 2, 7, 250.0)]
        public void EverySettingOnExactlyOnePage_AndCountsSum(int sections, int subs, int leaves, double budget)
        {
            List<ConfigDisplayItem> items = Synthetic(sections, subs, leaves);

            List<ConfigPage> pages = ConfigPaging.Build(items, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);

            Assert.True(pages.Count > 1);
            AssertPagesValid(items, pages, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);
        }

        [Fact]
        public void SettingsBeforeFirstTopLevelHeading_AreASectionOfTheirOwn()
        {
            List<ConfigDisplayItem> items = new List<ConfigDisplayItem> { S("loose0"), S("loose1"), H("Main"), S("m0"), S("m1"), S("m2") };
            double budget = 3 * SettingHeight + HeadingHeight;   // Main fits; the whole file does not

            List<ConfigPage> pages = ConfigPaging.Build(items, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);

            Assert.Equal(2, pages.Count);
            Assert.Equal(ConfigPaging.FallbackTitle, pages[0].Title);
            Assert.Equal(2, pages[0].End);
            Assert.Equal("Main", pages[1].Title);
            Assert.Equal(2, pages[1].Start);
            AssertPagesValid(items, pages, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);
        }

        [Fact]
        public void MaxSettingsPerPage_IsOneHundred_AndCapsEveryPage()
        {
            Assert.Equal(100, ConfigPaging.MaxSettingsPerPage);

            List<ConfigDisplayItem> items = new List<ConfigDisplayItem> { H("Main") };
            items.AddRange(Settings(250));

            List<ConfigPage> pages = ConfigPaging.Build(items, i => 1.0, 1e9, ConfigPaging.MaxSettingsPerPage);

            Assert.Equal(new[] { 100, 100, 50 }, pages.Select(p => p.SettingCount));
            Assert.Equal(new[] { "Main (1/3)", "Main (2/3)", "Main (3/3)" }, pages.Select(p => p.Title));
            AssertPagesValid(items, pages, i => 1.0, 1e9, ConfigPaging.MaxSettingsPerPage);
        }

        [Fact]
        public void NoHeadingsAtAll_OverTheCap_PagesWithFallbackTitles()
        {
            List<ConfigDisplayItem> items = Settings(250);

            List<ConfigPage> pages = ConfigPaging.Build(items, i => 1.0, 1e9, ConfigPaging.MaxSettingsPerPage);

            Assert.Equal(new[] { 100, 100, 50 }, pages.Select(p => p.SettingCount));
            Assert.Equal(new[] { "Settings (1/3)", "Settings (2/3)", "Settings (3/3)" }, pages.Select(p => p.Title));
            Assert.All(pages, p => Assert.Empty(p.Carried));
        }

        [Fact]
        public void SingleItemTallerThanBudget_GetsAPageOfItsOwn()
        {
            List<ConfigDisplayItem> items = new List<ConfigDisplayItem> { H("Main"), S("before"), S("tall"), S("after") };
            Func<int, double> heightOf = i => i == 2 ? 1000.0 : Heights(items)(i);
            const double budget = 300.0;

            List<ConfigPage> pages = ConfigPaging.Build(items, heightOf, budget, ConfigPaging.MaxSettingsPerPage);

            ConfigPage tall = Assert.Single(pages, p => p.Start <= 2 && p.End > 2);
            Assert.Equal(2, tall.Start);
            Assert.Equal(3, tall.End);
            Assert.Equal(1, tall.SettingCount);
            AssertPagesValid(items, pages, heightOf, budget, ConfigPaging.MaxSettingsPerPage);
        }

        // ---------------------------------------------------------------- sections and headings

        [Fact]
        public void EachTopLevelHeading_StartsAPage()
        {
            List<ConfigDisplayItem> items = new List<ConfigDisplayItem>();
            foreach (string name in new[] { "Alpha", "Beta", "Gamma" })
            {
                items.Add(H(name));
                items.AddRange(Settings(4, name));
            }

            double budget = HeadingHeight + 4 * SettingHeight;   // each section fits; the file does not

            List<ConfigPage> pages = ConfigPaging.Build(items, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);

            Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, pages.Select(p => p.Title));
            Assert.Equal(new[] { 0, 5, 10 }, pages.Select(p => p.Start));
            Assert.All(pages, p => Assert.Empty(p.Carried));
            AssertPagesValid(items, pages, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);
        }

        [Fact]
        public void EachTopLevelHeading_StartsAPage_InLargerFile()
        {
            List<ConfigDisplayItem> items = Synthetic(5, 3, 9);
            const double budget = 500.0;

            List<ConfigPage> pages = ConfigPaging.Build(items, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);

            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] is ConfigDisplayHeading h && h.Level == 0)
                {
                    ConfigPage start = Assert.Single(pages, p => p.Start == i);
                    Assert.Empty(start.Carried);
                    Assert.StartsWith(h.Title, start.Title);
                }
            }

            AssertPagesValid(items, pages, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);
        }

        [Fact]
        public void ContinuationPage_CarriesSectionHeadingAndCurrentSubHeading()
        {
            List<ConfigDisplayItem> items = new List<ConfigDisplayItem> { H("Main"), H("Sub A", 1) };
            items.AddRange(Settings(20));
            double budget = 2 * HeadingHeight + 5 * SettingHeight;   // five settings under two headings

            List<ConfigPage> pages = ConfigPaging.Build(items, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);

            Assert.Equal(4, pages.Count);
            Assert.Empty(pages[0].Carried);
            Assert.Equal(7, pages[0].End);
            for (int p = 1; p < pages.Count; p++)
            {
                Assert.Equal(new[] { 0, 1 }, pages[p].Carried);
                Assert.Equal(5, pages[p].SettingCount);
            }

            Assert.Equal(new[] { "Main: Sub A (1/4)", "Main: Sub A (2/4)", "Main: Sub A (3/4)", "Main: Sub A (4/4)" }, pages.Select(p => p.Title));
            AssertPagesValid(items, pages, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);
        }

        [Fact]
        public void ContinuationPage_CarriesTheLatestSubHeading()
        {
            // Main, Sub A + 2, Sub B + 10: the second page starts inside Sub B, so it carries Main and Sub B.
            List<ConfigDisplayItem> items = new List<ConfigDisplayItem> { H("Main"), H("Sub A", 1), S("a0"), S("a1"), H("Sub B", 1) };
            items.AddRange(Settings(10, "b"));
            double budget = 3 * HeadingHeight + 5 * SettingHeight;

            List<ConfigPage> pages = ConfigPaging.Build(items, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);

            Assert.True(pages.Count >= 2);
            ConfigPage second = pages[1];
            Assert.IsType<ConfigDisplaySetting>(items[second.Start]);
            Assert.Equal(new[] { 0, 4 }, second.Carried);
            Assert.StartsWith("Main: Sub B (2/", second.Title);
            AssertPagesValid(items, pages, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);
        }

        [Fact]
        public void PageNeverEndsOnAHeading_WhenItCanMove()
        {
            // Main(30) Sub A(30) a0..a3(160) = 220; Sub B(30) still fits (250) but its first row does not (290).
            List<ConfigDisplayItem> items = new List<ConfigDisplayItem> { H("Main"), H("Sub A", 1) };
            items.AddRange(Settings(4, "a"));
            items.Add(H("Sub B", 1));
            items.AddRange(Settings(4, "b"));
            const double budget = 260.0;

            List<ConfigPage> pages = ConfigPaging.Build(items, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);

            Assert.True(pages.Count >= 2);
            Assert.Equal(6, pages[0].End);
            Assert.IsType<ConfigDisplaySetting>(items[pages[0].End - 1]);

            // Sub B moved down: the next page starts with it, so only the section heading is carried.
            Assert.Equal(6, pages[1].Start);
            Assert.Equal(new[] { 0 }, pages[1].Carried);
            Assert.Equal("Main: Sub B (2/2)", pages[1].Title);
            AssertPagesValid(items, pages, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);
        }

        [Fact]
        public void OnlyLevelOneHeadings_StillPages()
        {
            List<ConfigDisplayItem> items = Synthetic(1, 4, 10, topLevel: false);
            const double budget = 200.0;

            List<ConfigPage> pages = ConfigPaging.Build(items, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);

            Assert.True(pages.Count > 4);
            Assert.StartsWith("Sub 0.0 (1/", pages[0].Title);

            // A page that starts mid-group carries that group's (level-1) heading; one that starts on a heading carries nothing.
            foreach (ConfigPage page in pages)
            {
                if (items[page.Start] is ConfigDisplayHeading)
                {
                    Assert.Empty(page.Carried);
                }
                else
                {
                    int expected = Enumerable.Range(0, page.Start).Last(i => items[i] is ConfigDisplayHeading);
                    Assert.Equal(new[] { expected }, page.Carried);
                }
            }

            AssertPagesValid(items, pages, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);
        }

        // ---------------------------------------------------------------- PageOfSetting

        [Fact]
        public void PageOfSetting_FindsThePageHoldingEachOrdinal()
        {
            List<ConfigDisplayItem> items = new List<ConfigDisplayItem> { H("Main"), H("Sub A", 1) };
            items.AddRange(Settings(20));
            double budget = 2 * HeadingHeight + 5 * SettingHeight;

            List<ConfigPage> pages = ConfigPaging.Build(items, Heights(items), budget, ConfigPaging.MaxSettingsPerPage);

            Assert.Equal(0, ConfigPaging.PageOfSetting(pages, 0));
            Assert.Equal(0, ConfigPaging.PageOfSetting(pages, 4));
            Assert.Equal(1, ConfigPaging.PageOfSetting(pages, 5));
            Assert.Equal(3, ConfigPaging.PageOfSetting(pages, 19));

            Assert.Equal(-1, ConfigPaging.PageOfSetting(pages, -1));
            Assert.Equal(-1, ConfigPaging.PageOfSetting(pages, 20));
        }

        // ---------------------------------------------------------------- scale

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void HugeFile_3120Leaves_PagesWithoutLoss(bool topLevel)
        {
            // 12 x 10 x 26 = 3,120 settings; uneven row heights like real descriptions.
            List<ConfigDisplayItem> items = Synthetic(12, 10, 26, topLevel);
            Func<int, double> heightOf = i => items[i] is ConfigDisplayHeading ? 32.0 : 48.0 + (i % 7) * 12.0;
            const double budget = 7000.0;

            List<ConfigPage> pages = ConfigPaging.Build(items, heightOf, budget, ConfigPaging.MaxSettingsPerPage);

            Assert.Equal(3120, items.OfType<ConfigDisplaySetting>().Count());
            Assert.Equal(3120, pages.Sum(p => p.SettingCount));
            Assert.True(pages.Count >= 32, "expected at least 3120 / 100 pages, got " + pages.Count);
            AssertPagesValid(items, pages, heightOf, budget, ConfigPaging.MaxSettingsPerPage);

            if (topLevel)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i] is ConfigDisplayHeading h && h.Level == 0) Assert.Contains(pages, p => p.Start == i);
                }
            }
        }
    }
}
