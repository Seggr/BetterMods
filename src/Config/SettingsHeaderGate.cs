using System;

namespace BetterMods.Config
{
    /// <summary>
    /// Decides whether BetterMods may add its mod tabs to a Settings window header, or rebuild one of
    /// its tabs: only in vanilla's own window. Pure (strings and bools, no game types) and total: any
    /// null, empty or unexpected input, or an exception, is "no" - the window then stays vanilla.
    /// <para>
    /// The window is vanilla's when the <c>GuiCompositeSettings</c> handler's runtime type is EXACTLY
    /// <see cref="MenuHostType"/> (main menu) or <see cref="InGameHostType"/> (in game) - a subclass
    /// does not count: BetterUIX's <c>GuiScreenUixSettings : GuiScreenSettings</c> runs vanilla's
    /// <c>OnScreenLoaded</c> first and then builds its own composer under the same name (NOTES,
    /// "Settings window"). And the composer is the one vanilla's private <c>ComposerHeader(dialogName,
    /// currentTab)</c> builds: named <c>dialogName + "main"</c> in the menu (<c>handler.dialogBase</c>)
    /// and <c>dialogName + "ingame"</c> in game (<c>handler.GuiComposers.Create</c>), LIVE 1.22.7.
    /// </para>
    /// </summary>
    public static class SettingsHeaderGate
    {
        /// <summary>The main-menu Settings screen (public, <c>new GuiCompositeSettings(this, onMainScreen: true)</c>).</summary>
        public const string MenuHostType = "Vintagestory.Client.NoObf.GuiScreenSettings";

        /// <summary>The in-game escape menu (internal, <c>new GuiCompositeSettings(this, onMainScreen: false)</c>).</summary>
        public const string InGameHostType = "Vintagestory.Client.NoObf.GuiDialogEscapeMenu";

        /// <summary>What <c>ComposerHeader</c> appends to <c>dialogName</c> in the main menu.</summary>
        public const string MenuSuffix = "main";

        /// <summary>What <c>ComposerHeader</c> appends to <c>dialogName</c> in game.</summary>
        public const string InGameSuffix = "ingame";

        /// <summary>
        /// True when <paramref name="handlerTypeFullName"/> (<c>handler.GetType().FullName</c>) is exactly
        /// one of vanilla's two Settings hosts. Used where no composer exists yet
        /// (<c>updateButtonBounds</c>, which runs at the start of <c>ComposerHeader</c>).
        /// </summary>
        public static bool IsVanillaHost(string handlerTypeFullName)
        {
            try
            {
                return SuffixFor(handlerTypeFullName) != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// The composer name vanilla's header gets for <paramref name="dialogName"/> in the host
        /// <paramref name="handlerTypeFullName"/>; null when that is not a vanilla host or the name is empty.
        /// </summary>
        public static string ExpectedComposerName(string handlerTypeFullName, string dialogName)
        {
            try
            {
                string suffix = SuffixFor(handlerTypeFullName);
                if (suffix == null || string.IsNullOrEmpty(dialogName)) return null;
                return dialogName + suffix;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// The <c>ComposerHeader</c> postfix may add the mod tabs: a vanilla host, and the composer it
        /// returned is named <paramref name="dialogName"/> + that host's suffix (ordinal).
        /// </summary>
        public static bool MayAddTabs(string handlerTypeFullName, string dialogName, string composerName)
        {
            try
            {
                string expected = ExpectedComposerName(handlerTypeFullName, dialogName);
                return expected != null && string.Equals(expected, composerName, StringComparison.Ordinal);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// A deferred rebuild (a tab click, a paging arrow, the editor asking) may run: the same test as
        /// <see cref="MayAddTabs"/> against the composer the host shows NOW
        /// (<paramref name="shownComposerName"/>) and the <paramref name="dialogName"/> of the last header
        /// the tabs were added to, plus the vanilla window is still on show
        /// (<paramref name="isStillShown"/>: the menu screen is the current screen / the escape menu is open).
        /// </summary>
        public static bool MayRebuild(string handlerTypeFullName, string dialogName, string shownComposerName, bool isStillShown)
        {
            try
            {
                return isStillShown && MayAddTabs(handlerTypeFullName, dialogName, shownComposerName);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string SuffixFor(string handlerTypeFullName)
        {
            if (string.Equals(handlerTypeFullName, MenuHostType, StringComparison.Ordinal)) return MenuSuffix;
            if (string.Equals(handlerTypeFullName, InGameHostType, StringComparison.Ordinal)) return InGameSuffix;
            return null;
        }
    }
}
