using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Localization;

namespace BetterMods.Profiles
{
    /// <summary>How the mod list toolbar orders the rows. Display only - never saved.</summary>
    public enum ModListSort
    {
        /// <summary>By display name, case-insensitive; equal names keep their incoming order.</summary>
        Name,

        /// <summary>Switched-on mods first, then the rest; <see cref="Name"/> order within each part.</summary>
        EnabledFirst,

        /// <summary>Mods with an update to offer first, then the rest; <see cref="Name"/> order within each part.</summary>
        UpdatesFirst
    }

    /// <summary>What the toolbar's master checkbox shows for the rows it would act on.</summary>
    public enum MasterToggleState
    {
        /// <summary>No unlocked row is on - or there is no unlocked row at all.</summary>
        None,

        /// <summary>Some unlocked rows are on, some are off.</summary>
        Some,

        /// <summary>Every unlocked row is on.</summary>
        All
    }

    /// <summary>
    /// One row of a mod list as the toolbar sees it. Plain values only, so the view rules can be
    /// exercised without the game; <see cref="Item"/> carries whatever the surface needs to find the
    /// row again (the main menu passes its <c>ModCellEntry</c>).
    /// </summary>
    public sealed class ModListRow<T>
    {
        public ModListRow(T item, string modId, string name, bool enabled, bool hasUpdate, bool locked, IReadOnlyList<string> keys, string enableKey)
        {
            Item = item;
            ModId = modId ?? "";
            Name = name ?? "";
            Enabled = enabled;
            HasUpdate = hasUpdate;
            Locked = locked;
            Keys = keys ?? Array.Empty<string>();
            EnableKey = enableKey;
        }

        public T Item { get; }

        /// <summary><c>ModInfo.ModID</c>; empty for a row no profile can address.</summary>
        public string ModId { get; }

        /// <summary>The name the row shows (the mod's <c>ModInfo.Name</c>).</summary>
        public string Name { get; }

        /// <summary>On in the profile being viewed.</summary>
        public bool Enabled { get; }

        /// <summary>The row has an update to offer right now.</summary>
        public bool HasUpdate { get; }

        /// <summary>
        /// Never changed by the master checkbox: BetterMods itself, a core game mod, a blocked mod, or a
        /// row no profile can address. Locked rows are still listed, filtered, sorted and counted.
        /// </summary>
        public bool Locked { get; }

        /// <summary><c>"modid@version"</c> for every installed version of the mod - what one profile write covers.</summary>
        public IReadOnlyList<string> Keys { get; }

        /// <summary>
        /// The version key a single click on the row's own checkbox would switch on
        /// (<c>ModVersionGroup.SelectedKey</c>). Enabling in bulk uses exactly this, so a bulk enable
        /// never swaps a version and never raises a restart notice.
        /// </summary>
        public string EnableKey { get; }
    }

    /// <summary>
    /// The mod list toolbar's rules: filter, sort, the master checkbox's state and what it writes, and
    /// the count line. Pure - no game types, never touches the profile store.
    /// </summary>
    public static class ModListView
    {
        /// <summary>Between "K shown" and "N of M on" while a filter is active.</summary>
        public const string CountSeparator = " · ";

        /// <summary>
        /// The rows whose <see cref="ModListRow{T}.Name"/> or <see cref="ModListRow{T}.ModId"/>
        /// contains <paramref name="text"/>, case-insensitive, in their incoming order. Blank or null
        /// text keeps every row. Leading and trailing whitespace in the text is ignored. Null rows are
        /// dropped.
        /// </summary>
        public static List<ModListRow<T>> Filter<T>(IEnumerable<ModListRow<T>> rows, string text)
        {
            List<ModListRow<T>> result = new List<ModListRow<T>>();
            if (rows == null) return result;

            string needle = Normalise(text);
            foreach (ModListRow<T> row in rows)
            {
                if (row == null) continue;
                if (needle.Length == 0 || Matches(row, needle)) result.Add(row);
            }

            return result;
        }

        /// <summary>True when <paramref name="text"/> would hide anything, i.e. it is not blank.</summary>
        public static bool IsFiltering(string text)
        {
            return Normalise(text).Length > 0;
        }

        /// <summary>
        /// The rows in <paramref name="mode"/> order. Every mode is stable: rows that compare equal
        /// keep their incoming order. <see cref="ModListSort.EnabledFirst"/> and
        /// <see cref="ModListSort.UpdatesFirst"/> order each part by name. Null rows are dropped.
        /// </summary>
        public static List<ModListRow<T>> Sort<T>(IEnumerable<ModListRow<T>> rows, ModListSort mode)
        {
            if (rows == null) return new List<ModListRow<T>>();

            // LINQ's OrderBy is a stable sort; List.Sort is not.
            IEnumerable<ModListRow<T>> present = rows.Where(row => row != null);

            switch (mode)
            {
                case ModListSort.EnabledFirst:
                    return present
                        .OrderBy(row => row.Enabled ? 0 : 1)
                        .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList();

                case ModListSort.UpdatesFirst:
                    return present
                        .OrderBy(row => row.HasUpdate ? 0 : 1)
                        .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList();

                default:
                    return present
                        .OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList();
            }
        }

        /// <summary><see cref="Filter{T}"/> then <see cref="Sort{T}"/>: the rows the list shows.</summary>
        public static List<ModListRow<T>> Apply<T>(IEnumerable<ModListRow<T>> rows, string filterText, ModListSort mode)
        {
            return Sort(Filter(rows, filterText), mode);
        }

        /// <summary>The mode the sort button moves to next: Name, Enabled first, Updates first, and round again.</summary>
        public static ModListSort NextSort(ModListSort mode)
        {
            switch (mode)
            {
                case ModListSort.Name: return ModListSort.EnabledFirst;
                case ModListSort.EnabledFirst: return ModListSort.UpdatesFirst;
                default: return ModListSort.Name;
            }
        }

        /// <summary>The sort button's label for <paramref name="mode"/>.</summary>
        public static string SortLabel(ModListSort mode)
        {
            switch (mode)
            {
                case ModListSort.EnabledFirst: return Tr.T("Sort: Enabled first"); // tr: button
                case ModListSort.UpdatesFirst: return Tr.T("Sort: Updates first"); // tr: button
                default: return Tr.T("Sort: Name"); // tr: button
            }
        }

        /// <summary>Every label <see cref="SortLabel"/> can return, for sizing the button once.</summary>
        public static IReadOnlyList<string> AllSortLabels()
        {
            return new[] { SortLabel(ModListSort.Name), SortLabel(ModListSort.EnabledFirst), SortLabel(ModListSort.UpdatesFirst) };
        }

        /// <summary>
        /// The master checkbox's state over <paramref name="visible"/>, counting UNLOCKED rows only:
        /// <see cref="MasterToggleState.All"/> when every one is on, <see cref="MasterToggleState.Some"/>
        /// when they are mixed, otherwise <see cref="MasterToggleState.None"/> - which is also the answer
        /// when there is no unlocked row at all (see <see cref="CanToggle{T}"/>).
        /// </summary>
        public static MasterToggleState MasterState<T>(IEnumerable<ModListRow<T>> visible)
        {
            int on = 0;
            int off = 0;

            if (visible != null)
            {
                foreach (ModListRow<T> row in visible)
                {
                    if (row == null || row.Locked) continue;
                    if (row.Enabled) on++;
                    else off++;
                }
            }

            if (on == 0) return MasterToggleState.None;
            return off == 0 ? MasterToggleState.All : MasterToggleState.Some;
        }

        /// <summary>True when <paramref name="visible"/> holds at least one row the master checkbox may change.</summary>
        public static bool CanToggle<T>(IEnumerable<ModListRow<T>> visible)
        {
            return visible != null && visible.Any(row => row != null && !row.Locked && row.Keys.Count > 0);
        }

        /// <summary>
        /// What a click on the master checkbox does: switch everything on, unless everything already is
        /// (<see cref="MasterToggleState.All"/>), in which case switch everything off.
        /// </summary>
        public static bool ClickEnables(MasterToggleState state)
        {
            return state != MasterToggleState.All;
        }

        /// <summary>
        /// The profile writes for switching every unlocked row in <paramref name="visible"/> on
        /// (<paramref name="enable"/>) or off, in the shape <c>ProfileStore.SetVersionSelections</c>
        /// takes: <c>Key</c> = all of the mod's version keys, <c>Value</c> = the key to leave on, or
        /// null for off. On uses <see cref="ModListRow{T}.EnableKey"/>, the version a single click
        /// would enable.
        /// <para>
        /// Skipped: locked rows, rows already in the wanted state, rows with no keys, and - when
        /// enabling - rows with no <see cref="ModListRow{T}.EnableKey"/>. The rows that ARE written are
        /// appended to <paramref name="changed"/> when it is given, in the same order.
        /// </para>
        /// </summary>
        public static List<KeyValuePair<List<string>, string>> BulkSelections<T>(
            IEnumerable<ModListRow<T>> visible, bool enable, List<ModListRow<T>> changed = null)
        {
            List<KeyValuePair<List<string>, string>> selections = new List<KeyValuePair<List<string>, string>>();
            if (visible == null) return selections;

            foreach (ModListRow<T> row in visible)
            {
                if (row == null || row.Locked || row.Enabled == enable) continue;

                List<string> keys = row.Keys.Where(key => !string.IsNullOrWhiteSpace(key)).ToList();
                if (keys.Count == 0) continue;

                string enabledKey = null;
                if (enable)
                {
                    if (string.IsNullOrWhiteSpace(row.EnableKey)) continue;
                    enabledKey = row.EnableKey;
                }

                selections.Add(new KeyValuePair<List<string>, string>(keys, enabledKey));
                changed?.Add(row);
            }

            return selections;
        }

        /// <summary>
        /// The count line: <c>"N of M on"</c> for the whole list (<paramref name="enabled"/> of
        /// <paramref name="total"/>), prefixed <c>"K shown · "</c> while <paramref name="filtering"/>.
        /// Negative inputs count as 0.
        /// </summary>
        public static string CountText(int shown, int enabled, int total, bool filtering)
        {
            // tr: mods switched on, of all mods
            string count = Tr.N(Math.Max(0, enabled), "{0} of {1} on", "{0} of {1} on", Math.Max(0, total));
            if (!filtering) return count;

            return Tr.N(Math.Max(0, shown), "{0} shown", "{0} shown") + CountSeparator + count; // tr: mods the filter shows
        }

        /// <summary><see cref="CountText(int, int, int, bool)"/> straight from the rows.</summary>
        public static string CountText<T>(IReadOnlyCollection<ModListRow<T>> all, int shown, bool filtering)
        {
            int total = 0;
            int enabled = 0;

            if (all != null)
            {
                foreach (ModListRow<T> row in all)
                {
                    if (row == null) continue;
                    total++;
                    if (row.Enabled) enabled++;
                }
            }

            return CountText(shown, enabled, total, filtering);
        }

        // ---------------------------------------------------------------- internals

        private static string Normalise(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "" : text.Trim();
        }

        private static bool Matches<T>(ModListRow<T> row, string needle)
        {
            return row.Name.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0
                || row.ModId.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
