namespace BetterMods
{
    /// <summary>
    /// Pure decision behind the "Mod Profiles" hotkey's "no key" default, kept free of game types
    /// (key codes are plain ints, as <c>KeyCombination.KeyCode</c> stores them) so it can be
    /// exercised on its own. NOTES, "Registering a hotkey with no default key", has the evidence.
    /// <para>
    /// There is no single "unbound" key code that both Controls screens render as unbound:
    /// </para>
    /// <list type="bullet">
    /// <item>Vanilla renders a negative code as <c>"?"</c> (<c>KeyCombination.ToString</c>), but
    /// <c>511</c> as the text <c>"511"</c> - it falls through to <c>((GlKeys)511).ToString()</c>.</item>
    /// <item>Komet's Controls page treats ONLY <see cref="KometUnbound"/> (511) as unbound ("not
    /// bound", no clear button, left out of its clash check) and shows a negative code as a bound
    /// <c>"?"</c> that clashes with every other <c>"?"</c>.</item>
    /// </list>
    /// So the sentinel follows the environment, and a saved sentinel of the other kind is rewritten.
    /// The 511 side is compat workaround <c>CompatWorkarounds.KometUnboundHotkey</c> (found in Komet
    /// 3.2.0), applied only while Komet is loaded; remove it once Komet treats a negative code as unbound.
    /// Neither value can ever match a real key event (keyboard codes are 0-129, mouse buttons
    /// 240-255), and both are safe as an index into the engine's 512-entry key-state arrays except
    /// -1, which is why <c>IsHotKeyPressed</c> must never be called on the vanilla sentinel.
    /// </summary>
    internal static class HotkeyRules
    {
        /// <summary>Vanilla's own "no key": any negative code renders as "?".</summary>
        public const int VanillaUnbound = -1;

        /// <summary>Komet's "no key" (<c>EngineOptions.NoKey</c>), what its own "unbind" writes.</summary>
        public const int KometUnbound = 511;

        /// <summary>The "no key" default to register the hotkey with.</summary>
        public static int UnboundKeyCode(bool kometPresent)
        {
            return kometPresent ? KometUnbound : VanillaUnbound;
        }

        /// <summary>
        /// The key code a SAVED mapping should be rewritten to, or null to leave it alone. Only an
        /// "unbound" sentinel of the wrong kind for this environment is rewritten; a real binding
        /// (anything in 0-510) is never touched.
        /// </summary>
        public static int? MigratedKeyCode(int savedKeyCode, bool kometPresent)
        {
            if (kometPresent) return savedKeyCode < 0 ? KometUnbound : (int?)null;
            return savedKeyCode == KometUnbound ? VanillaUnbound : (int?)null;
        }
    }
}
