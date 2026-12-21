using System;
using System.Collections.Generic;
using BetterMods.Localization;

namespace BetterMods.Config
{
    /// <summary>One page of the config editor: a run of <see cref="ConfigDisplayModel.Items"/>.</summary>
    public sealed class ConfigPage
    {
        /// <summary>What the section selector shows for the page (plain text, not yet ASCII-cut).</summary>
        public string Title { get; init; } = "";

        /// <summary>First item index on the page, into the model's items.</summary>
        public int Start { get; init; }

        /// <summary>One past the last item index on the page.</summary>
        public int End { get; init; }

        /// <summary>
        /// Headings from before <see cref="Start"/> that the page shows again at its top, so a section
        /// split across pages still says where the rows belong: the section's own heading, then the
        /// sub-heading in force. Item indices, in display order; empty on a page that starts a section.
        /// </summary>
        public IReadOnlyList<int> Carried { get; init; } = Array.Empty<int>();

        /// <summary>How many settings come before this page (0-based ordinal of its first setting).</summary>
        public int FirstSetting { get; init; }

        /// <summary>How many settings the page shows (carried headings are not settings).</summary>
        public int SettingCount { get; init; }
    }

    /// <summary>
    /// Splits a config file's rows into pages for the editor, so no page is taller than the editor's list
    /// texture can be (see <c>Gui.ClippedList</c>) or holds more than a fixed number of settings.
    /// <para>
    /// A file that fits stays one page, exactly as before. Otherwise pages follow the top-level
    /// (level 0) headings: every such heading starts a page, and a section too big for one page
    /// continues on as many more as it needs, each repeating the section heading and the sub-heading in
    /// force (<see cref="ConfigPage.Carried"/>). A page never ends on a heading when it could move it to
    /// the next page instead. Every setting is on exactly one page; none is dropped.
    /// </para>
    /// <para>Pure: no game, no UI. Never throws for well-formed input; null items mean no pages.</para>
    /// </summary>
    public static class ConfigPaging
    {
        /// <summary>Most settings one page shows; bounds the per-frame and compose cost of a page.</summary>
        public const int MaxSettingsPerPage = 100;

        /// <summary>The selector title of a page in a file without top-level headings.</summary>
        public static string FallbackTitle => Tr.T("Settings");

        /// <summary>
        /// The pages for <paramref name="items"/>. <paramref name="heightOf"/> gives an item's height in
        /// the editor - an upper bound, the same unit as <paramref name="maxPageHeight"/> - and is asked
        /// about each item, carried headings included. A single item taller than the budget still gets a
        /// page of its own. Empty when there are no items.
        /// </summary>
        public static List<ConfigPage> Build(IReadOnlyList<ConfigDisplayItem> items, Func<int, double> heightOf, double maxPageHeight, int maxSettingsPerPage)
        {
            List<ConfigPage> pages = new List<ConfigPage>();
            if (items == null || items.Count == 0) return pages;

            Func<int, double> height = heightOf ?? (_ => 0.0);
            int cap = Math.Max(1, maxSettingsPerPage);
            double budget = maxPageHeight > 0.0 ? maxPageHeight : double.MaxValue;

            int totalSettings = 0;
            double totalHeight = 0.0;
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] is ConfigDisplaySetting) totalSettings++;
                totalHeight += Math.Max(0.0, height(i));
            }

            if (totalSettings <= cap && totalHeight <= budget)
            {
                pages.Add(new ConfigPage { Title = FallbackTitle, Start = 0, End = items.Count, SettingCount = totalSettings });
                return pages;
            }

            // Sections: each level-0 heading starts one; anything before the first is a section of its own.
            List<int> starts = new List<int> { 0 };
            for (int i = 1; i < items.Count; i++)
            {
                if (items[i] is ConfigDisplayHeading heading && heading.Level <= 0) starts.Add(i);
            }

            int settingsBefore = 0;
            for (int s = 0; s < starts.Count; s++)
            {
                int sectionStart = starts[s];
                int sectionEnd = s + 1 < starts.Count ? starts[s + 1] : items.Count;
                if (sectionEnd <= sectionStart) continue;

                ConfigDisplayHeading sectionHeading = items[sectionStart] as ConfigDisplayHeading;
                if (sectionHeading != null && sectionHeading.Level > 0) sectionHeading = null;

                List<ConfigPage> sectionPages = new List<ConfigPage>();
                int i = sectionStart;
                while (i < sectionEnd)
                {
                    List<int> carried = Carry(items, sectionStart, sectionHeading != null, i);
                    double used = 0.0;
                    foreach (int c in carried) used += Math.Max(0.0, height(c));

                    int count = 0;
                    int j = i;
                    while (j < sectionEnd)
                    {
                        bool isSetting = items[j] is ConfigDisplaySetting;
                        double h = Math.Max(0.0, height(j));
                        if (count > 0 && (used + h > budget || (isSetting && count + 1 > cap))) break;

                        used += h;
                        if (isSetting) count++;
                        j++;
                    }

                    // Do not leave headings dangling at the foot of a page: they go with the rows they head.
                    if (j < sectionEnd)
                    {
                        int k = j;
                        while (k > i && items[k - 1] is ConfigDisplayHeading) k--;
                        if (k > i && CountSettings(items, i, k) > 0) j = k;
                    }

                    int onPage = CountSettings(items, i, j);
                    sectionPages.Add(new ConfigPage
                    {
                        Start = i,
                        End = j,
                        Carried = carried,
                        FirstSetting = settingsBefore,
                        SettingCount = onPage
                    });

                    settingsBefore += onPage;
                    i = j;
                }

                string sectionTitle = sectionHeading != null && !string.IsNullOrWhiteSpace(sectionHeading.Title) ? sectionHeading.Title.Trim() : null;
                for (int p = 0; p < sectionPages.Count; p++)
                {
                    ConfigPage page = sectionPages[p];
                    pages.Add(new ConfigPage
                    {
                        Title = PageTitle(items, page, sectionTitle, p, sectionPages.Count),
                        Start = page.Start,
                        End = page.End,
                        Carried = page.Carried,
                        FirstSetting = page.FirstSetting,
                        SettingCount = page.SettingCount
                    });
                }
            }

            return pages;
        }

        /// <summary>Index of the page holding the setting with ordinal <paramref name="settingOrdinal"/>, or -1.</summary>
        public static int PageOfSetting(IReadOnlyList<ConfigPage> pages, int settingOrdinal)
        {
            if (pages == null || settingOrdinal < 0) return -1;

            for (int p = 0; p < pages.Count; p++)
            {
                ConfigPage page = pages[p];
                if (page != null && settingOrdinal >= page.FirstSetting && settingOrdinal < page.FirstSetting + page.SettingCount) return p;
            }

            return -1;
        }

        /// <summary>
        /// The headings a page starting at <paramref name="start"/> repeats: the section heading (when
        /// the page does not start with it) and the latest sub-heading before <paramref name="start"/>
        /// (when the page does not start with a heading of its own).
        /// </summary>
        private static List<int> Carry(IReadOnlyList<ConfigDisplayItem> items, int sectionStart, bool sectionHeaded, int start)
        {
            List<int> carried = new List<int>();
            if (start <= sectionStart) return carried;

            if (sectionHeaded) carried.Add(sectionStart);

            if (items[start] is ConfigDisplayHeading) return carried;

            for (int i = start - 1; i > sectionStart || (!sectionHeaded && i == sectionStart); i--)
            {
                if (items[i] is ConfigDisplayHeading heading && heading.Level > 0)
                {
                    carried.Add(i);
                    break;
                }
            }

            return carried;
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

        /// <summary>
        /// "Section", or for a section on several pages "Section: Sub-heading (2/5)" - the sub-heading
        /// being the first one the page shows (carried or its own), if any.
        /// </summary>
        private static string PageTitle(IReadOnlyList<ConfigDisplayItem> items, ConfigPage page, string sectionTitle, int index, int count)
        {
            if (count <= 1) return sectionTitle ?? FallbackTitle;

            string sub = null;
            foreach (int c in page.Carried)
            {
                if (items[c] is ConfigDisplayHeading carried && carried.Level > 0)
                {
                    sub = carried.Title;
                    break;
                }
            }

            if (sub == null)
            {
                for (int i = page.Start; i < page.End; i++)
                {
                    if (items[i] is ConfigDisplayHeading heading && heading.Level > 0)
                    {
                        sub = heading.Title;
                        break;
                    }
                }
            }

            sub = string.IsNullOrWhiteSpace(sub) ? null : sub.Trim();
            string head = sectionTitle != null
                ? (sub != null ? sectionTitle + ": " + sub : sectionTitle)
                : sub ?? FallbackTitle;

            return head + " (" + (index + 1) + "/" + count + ")";
        }
    }
}
