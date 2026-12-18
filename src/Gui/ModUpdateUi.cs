using System;
using System.Collections.Generic;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Updates;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace BetterMods.Gui
{
    /// <summary>
    /// The update check's surface-level words - the main-menu status line and the in-game hint - so the
    /// two surfaces say the same thing. What a single card shows is <see cref="ModCardContent"/>'s.
    /// The English is ASCII only - Cairo's toy font API does no glyph fallback.
    /// </summary>
    internal static class ModUpdateUi
    {
        /// <summary>
        /// The main-menu status line and the label of the one button next to it (null for no button).
        /// The button installs every offered update when there are any, and re-checks otherwise.
        /// <para>
        /// Never "up to date": on a preview build almost nothing is tagged for the game version yet,
        /// and "nothing newer for this version" is all the DB can actually tell us.
        /// </para>
        /// <para>
        /// <paramref name="self"/> is the BetterMods restart notice, or null. It leads the summary of a
        /// run that installed BetterMods, so "Update all" says it too and an elided line keeps it.
        /// </para>
        /// </summary>
        public static string HeaderStatus(IEnumerable<ModVersionGroup> groups, SelfUpdateNotice self, out double[] color, out string buttonLabel, out bool buttonInstalls)
        {
            color = null;
            buttonLabel = null;
            buttonInstalls = false;

            if (ModUpdateService.IsInstalling)
            {
                return ModUpdateService.InstallLabel + " (" + ModUpdateService.InstallFinished + "/" + ModUpdateService.InstallTotal + ")...";
            }

            // "Update all" is tier 1 only; tier-2 offers (releases for an older game version) are
            // installed one by one, each after a confirmation, and only counted here.
            bool done = ModUpdateService.State == UpdateCheckState.Done;
            int updates = done ? ModUpdateService.CountUpdates(groups) : 0;
            int older = done ? ModUpdateService.CountOlderGameVersionOffers(groups) : 0;
            if (updates > 0)
            {
                buttonLabel = Tr.T("Update all"); // tr: button
                buttonInstalls = true;
            }

            if (ModUpdateService.InstallSummary != null)
            {
                bool restart = self != null && ModUpdateService.InstallSummaryIncludesSelf;
                if (ModUpdateService.InstallSummaryIsError || restart) color = GuiStyle.WarningTextColor;
                buttonLabel ??= Tr.T("Check again"); // tr: button; looks for mod updates once more
                return restart ? self.Headline + " " + ModUpdateService.InstallSummary : ModUpdateService.InstallSummary;
            }

            switch (ModUpdateService.State)
            {
                case UpdateCheckState.Checking:
                    return Tr.T("Checking for updates...");

                case UpdateCheckState.Failed:
                    color = GuiStyle.WarningTextColor;
                    buttonLabel = Tr.T("Retry"); // tr: button
                    return Tr.T("Update check failed");

                case UpdateCheckState.Done:
                    if (updates > 0)
                    {
                        string line = older > 0
                            // tr: {1} is the text "{0} more for {1}"
                            ? Tr.N(updates, "{0} update available, {1}", "{0} updates available, {1}", MoreForOlder(older))
                            : Tr.N(updates, "{0} update available", "{0} updates available");
                        return WithUnchecked(line);
                    }

                    buttonLabel = Tr.T("Check again");
                    if (older > 0)
                    {
                        color = GuiStyle.WarningTextColor;
                        // tr: {1} is "game 1.21.7" or "an older game version"; the card is the mod's row in the list
                        return WithUnchecked(Tr.N(older, "{0} update only for {1} - confirm on the card", "{0} updates only for {1} - confirm on the card", OlderLabel()));
                    }

                    if (ModUpdateService.CheckIncomplete)
                    {
                        color = GuiStyle.WarningTextColor;
                        return Tr.T("Some mods could not be checked");
                    }

                    return Tr.T("No newer releases for {0}", ModUpdateService.GameVersionChecked); // tr: {0} is the game version

                default:
                    buttonLabel = Tr.T("Check for updates"); // tr: button
                    return "";
            }
        }

        /// <summary>The in-game dialog's hint, or null when there is nothing to say.</summary>
        public static string InGameHint(IEnumerable<ModVersionGroup> groups)
        {
            if (ModUpdateService.State != UpdateCheckState.Done) return null;

            int updates = ModUpdateService.CountUpdates(groups);
            int older = ModUpdateService.CountOlderGameVersionOffers(groups);
            if (updates <= 0 && older <= 0) return null;

            if (updates <= 0)
            {
                // tr: {1} is "game 1.21.7" or "an older game version"
                return Tr.N(older,
                    "{0} mod update for {1} available - install from the Mods screen in the main menu.",
                    "{0} mod updates for {1} available - install from the Mods screen in the main menu.", OlderLabel());
            }

            if (older > 0)
            {
                // tr: {1} is a number, {2} is "game 1.21.7" or "an older game version"
                return Tr.N(updates,
                    "{0} mod update available (+{1} for {2}) - install it from the Mods screen in the main menu.",
                    "{0} mod updates available (+{1} for {2}) - install them from the Mods screen in the main menu.", older, OlderLabel());
            }

            return Tr.N(updates,
                "{0} mod update available - install it from the Mods screen in the main menu.",
                "{0} mod updates available - install them from the Mods screen in the main menu.");
        }

        private static string MoreForOlder(int older)
        {
            // tr: end of "3 updates available, 2 more for game 1.21.7"
            return Tr.N(older, "{0} more for {1}", "{0} more for {1}", OlderLabel());
        }

        private static string WithUnchecked(string line)
        {
            // tr: {0} is a whole sentence such as "3 updates available"
            return ModUpdateService.CheckIncomplete ? Tr.T("{0} (some mods unchecked)", line) : line;
        }

        /// <summary>The font both surfaces draw the BetterMods restart notice in.</summary>
        public static CairoFont SelfNoticeFont() => CairoFont.WhiteDetailText().WithColor(GuiStyle.WarningTextColor);

        /// <summary>
        /// How tall <paramref name="text"/> is in <see cref="SelfNoticeFont"/> once wrapped to
        /// <paramref name="width"/>; both unscaled. Never throws.
        /// </summary>
        public static double SelfNoticeHeight(string text, double width)
        {
            try
            {
                double guiScale = RuntimeEnv.GUIScale;
                if (!(guiScale > 0.01)) guiScale = 1.0;

                double height = new TextDrawUtil().GetMultilineTextHeight(SelfNoticeFont(), text, GuiElement.scaled(width)) / guiScale;
                return Math.Max(18.0, height);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not measure the restart notice: {0}", e.Message);
                return 54.0;
            }
        }

        /// <summary>The older game version tier 2 asked about, as words that follow "for".</summary>
        private static string OlderLabel()
        {
            string older = ModUpdateService.OlderGameVersion;
            return string.IsNullOrEmpty(older) ? Tr.C("after: for", "an older game version") : Tr.C("after: for", "game {0}", ModUpdateRules.DisplayLine(older, 20));
        }
    }
}
