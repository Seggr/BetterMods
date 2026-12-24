using System;
using System.Collections.Generic;

namespace BetterMods.Licensing
{
    /// <summary>
    /// Where the player is in the texts of one license, and which of them they have opened. A license can only
    /// be accepted once the first page of every text was on screen: the agreement comes after the license, and
    /// someone who never turns the page would accept a text they do not know is there. A page with the prompt's
    /// own details (<see cref="LicensePage.Details"/>) opens no text. Pure.
    /// </summary>
    public sealed class LicenseReading
    {
        private readonly IReadOnlyList<LicensePage> pages;
        private readonly HashSet<int> opened = new HashSet<int>();

        /// <param name="pages">In order, the pages of each document together, after the details if they have a page. At least one document.</param>
        public LicenseReading(IReadOnlyList<LicensePage> pages)
        {
            this.pages = pages;
        }

        /// <summary>The page to show, from 0.</summary>
        public int Page { get; private set; }

        public LicensePage Current => pages[Page];

        /// <summary>The texts; they are numbered from 0.</summary>
        public int Documents => pages[pages.Count - 1].Document + 1;

        /// <summary><see cref="Page"/> is on screen.</summary>
        public void Shown()
        {
            if (Current.Document != LicensePage.Details && Page == FirstPageOf(Current.Document)) opened.Add(Current.Document);
        }

        public void Turn(int by) => Page = Math.Clamp(Page + by, 0, pages.Count - 1);

        public void Open(int document) => Page = FirstPageOf(document);

        public bool CanAccept => opened.Count == Documents;

        /// <summary>The headings of the texts that were not opened yet.</summary>
        public List<string> Unopened()
        {
            List<string> headings = new List<string>();
            for (int document = 0; document < Documents; document++)
            {
                if (!opened.Contains(document)) headings.Add(pages[FirstPageOf(document)].Heading);
            }

            return headings;
        }

        private int FirstPageOf(int document)
        {
            int page = 0;
            while (page < pages.Count - 1 && pages[page].Document != document) page++;
            return page;
        }
    }
}
