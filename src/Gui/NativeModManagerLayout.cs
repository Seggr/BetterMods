using System.Runtime.CompilerServices;

namespace BetterMods.Gui
{
    /// <summary>
    /// Public, stable marker for other mods: BetterMods lays the main-menu Mods screen (and its in-game profiles dialog) out itself
    /// in the "mod manager" arrangement - a profile sidebar, a toolbar with filter chips, compact rows with an overflow menu and a
    /// status bar - whenever the window is large enough (<see cref="ModManagerLayoutRules.Fits"/>). A mod that restyles that screen
    /// can read this by reflection and leave the arrangement alone.
    /// <para>
    /// Contract (kept stable across BetterMods versions; <see cref="Version"/> is raised only if its meaning changes):
    /// <list type="bullet">
    /// <item><see cref="Version"/> - <c>public const int</c>, the contract version (1).</item>
    /// <item><see cref="Active"/> - <c>public static bool</c>: the main-menu Mods screen's most recent build used the native layout.
    /// Re-decided on every rebuild of that screen (every <c>GuiScreenMods.InitGui</c>), so read it after BetterMods' <c>InitGui</c>
    /// postfix has run.</item>
    /// <item><see cref="IsActiveOn"/> - <c>public static bool IsActiveOn(object composer)</c>: true for a <c>GuiComposer</c> that
    /// BetterMods built with the native layout (the Mods screen's or the in-game dialog's); false for any other object or null.</item>
    /// </list>
    /// </para>
    /// <para>
    /// BetterMods never looks for any other mod: this is a one-way signal.
    /// </para>
    /// </summary>
    public static class NativeModManagerLayout
    {
        /// <summary>The contract version described on this class.</summary>
        public const int Version = 1;

        private static readonly ConditionalWeakTable<object, object> Composers = new ConditionalWeakTable<object, object>();
        private static readonly object Marker = new object();

        /// <summary>The main-menu Mods screen's most recent build used the native layout.</summary>
        public static bool Active { get; private set; }

        /// <summary>True when <paramref name="composer"/> was built by BetterMods with the native layout.</summary>
        public static bool IsActiveOn(object composer)
        {
            return composer != null && Composers.TryGetValue(composer, out _);
        }

        /// <summary>Records the main-menu screen's decision for the build that just ran.</summary>
        internal static void SetMenuActive(bool active)
        {
            Active = active;
        }

        /// <summary>Marks (or unmarks) a composer as built with the native layout.</summary>
        internal static void Mark(object composer, bool active)
        {
            if (composer == null) return;

            Composers.Remove(composer);
            if (active) Composers.Add(composer, Marker);
        }
    }
}
