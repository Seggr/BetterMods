using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Localization;

namespace BetterMods.Profiles
{
    /// <summary>The single-select filter chips above the mod list (native layout only). Display only - never saved.</summary>
    public enum ModListChip
    {
        All,
        Enabled,
        Disabled,
        Updates,
        Code,
        Content
    }

    /// <summary>What the chips need to know about one row.</summary>
    public readonly struct ModChipFacts
    {
        public ModChipFacts(bool enabled, bool hasUpdate, bool isCode, bool isContent)
        {
            Enabled = enabled;
            HasUpdate = hasUpdate;
            IsCode = isCode;
            IsContent = isContent;
        }

        /// <summary>On in the profile being viewed.</summary>
        public bool Enabled { get; }

        /// <summary>The row has an update to offer right now.</summary>
        public bool HasUpdate { get; }

        /// <summary><c>ModInfo.Type</c> is Code.</summary>
        public bool IsCode { get; }

        /// <summary><c>ModInfo.Type</c> is Content.</summary>
        public bool IsContent { get; }
    }

    /// <summary>
    /// The filter chips' rules: which rows a chip keeps, the count on each chip, selection and the labels. Pure. The chip narrows
    /// what the text filter and the sort (<see cref="ModListView"/>) return - it never reorders and never runs first - so a filter,
    /// a sort and a chip compose. Like the text filter it picks which rows get a CELL; it never hides cells (NOTES, "cell index").
    /// </summary>
    public static class ModListChips
    {
        /// <summary>Every chip in display order.</summary>
        public static readonly IReadOnlyList<ModListChip> All = new[]
        {
            ModListChip.All, ModListChip.Enabled, ModListChip.Disabled, ModListChip.Updates, ModListChip.Code, ModListChip.Content
        };

        /// <summary>True when <paramref name="chip"/> keeps a row with <paramref name="facts"/>.</summary>
        public static bool Matches(ModListChip chip, ModChipFacts facts)
        {
            switch (chip)
            {
                case ModListChip.Enabled: return facts.Enabled;
                case ModListChip.Disabled: return !facts.Enabled;
                case ModListChip.Updates: return facts.HasUpdate;
                case ModListChip.Code: return facts.IsCode;
                case ModListChip.Content: return facts.IsContent;
                default: return true;
            }
        }

        /// <summary>
        /// The items <paramref name="chip"/> keeps, in their incoming order. Null items are dropped; a null list gives an empty one.
        /// A <paramref name="facts"/> that throws for an item keeps that item (never hide a row because it could not be read).
        /// </summary>
        public static List<T> Apply<T>(IEnumerable<T> items, Func<T, ModChipFacts> facts, ModListChip chip)
        {
            List<T> result = new List<T>();
            if (items == null) return result;

            foreach (T item in items)
            {
                if (item == null) continue;
                if (chip == ModListChip.All || facts == null || Keeps(chip, item, facts)) result.Add(item);
            }

            return result;
        }

        /// <summary>The count on every chip, indexed by <see cref="ModListChip"/> value.</summary>
        public static int[] Counts(IEnumerable<ModChipFacts> rows)
        {
            int[] counts = new int[All.Count];
            if (rows == null) return counts;

            foreach (ModChipFacts row in rows)
            {
                foreach (ModListChip chip in All)
                {
                    if (Matches(chip, row)) counts[(int)chip]++;
                }
            }

            return counts;
        }

        /// <summary>
        /// Single selection: a click selects the clicked chip; clicking the selected one keeps it (one chip is always selected, All
        /// being "no filter"). An undefined value keeps <paramref name="current"/>.
        /// </summary>
        public static ModListChip Select(ModListChip current, ModListChip clicked)
        {
            return Enum.IsDefined(typeof(ModListChip), clicked) ? clicked : current;
        }

        /// <summary>A chip's label.</summary>
        public static string Label(ModListChip chip)
        {
            switch (chip)
            {
                case ModListChip.Enabled: return Tr.T("Enabled"); // tr: filter chip, short: mods that are switched on
                case ModListChip.Disabled: return Tr.T("Disabled"); // tr: filter chip, short: mods that are switched off
                case ModListChip.Updates: return Tr.T("Updates"); // tr: filter chip, short: mods with an update
                case ModListChip.Code: return Tr.T("Code"); // tr: filter chip, short: mods with code
                case ModListChip.Content: return Tr.T("Content"); // tr: filter chip, short: mods with items, blocks... but no code
                default: return Tr.T("All"); // tr: filter chip: every mod
            }
        }

        /// <summary>A chip's text: label and count, two spaces apart ("Enabled  6"). Negative counts show as 0.</summary>
        public static string Text(ModListChip chip, int count)
        {
            return Label(chip) + "  " + Math.Max(0, count);
        }

        /// <summary>The widest count a list of <paramref name="total"/> rows can put on a chip, as "9...9" with as many digits - for sizing chips once.</summary>
        public static int WidestCount(int total)
        {
            int digits = Math.Max(1, Math.Max(0, total).ToString().Length);
            return (int)Math.Min(int.MaxValue, Math.Pow(10, digits) - 1);
        }

        private static bool Keeps<T>(ModListChip chip, T item, Func<T, ModChipFacts> facts)
        {
            try
            {
                return Matches(chip, facts(item));
            }
            catch (Exception)
            {
                return true;
            }
        }
    }
}
