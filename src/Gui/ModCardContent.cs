using System;
using System.Collections.Generic;
using System.Text;
using BetterMods.Config;
using BetterMods.Diagnostics;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Startup;
using BetterMods.Updates;
using Vintagestory.API.Common;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace BetterMods.Gui
{
    /// <summary>What a surface lets a card do, and the dependency state of the rows it is building.</summary>
    internal sealed class ModCardActions
    {
        /// <summary>Installs a tier-1 update. Null in game, where nothing is installed.</summary>
        public Action<ModVersionGroup> Install;

        /// <summary>Installs a tier-2 update (a release for an older game version) after asking. Null in game.</summary>
        public Action<ModVersionGroup> InstallOlderRelease;

        /// <summary>Opens a mod id's DB page.</summary>
        public Action<string> OpenPage;

        /// <summary>Fixes a mod's dependencies in the viewed profile.</summary>
        public Action<ModVersionGroup> FixDependencies;

        /// <summary>Missing dependencies can be downloaded here (main menu).</summary>
        public bool CanDownload;

        /// <summary>Unmet dependencies of the rows being built; null for none known.</summary>
        public DependencyView Dependencies;

        /// <summary>
        /// BetterMods' own card's "Add Shortcut": the surface runs <see cref="Startup.StartupOffer.AddShortcut"/>
        /// and rebuilds (deferred) so the button shows its new state. Null for no button.
        /// </summary>
        public Action AddShortcut;

        /// <summary>
        /// BetterMods' own card's "Copy Steam launch options": the surface runs
        /// <see cref="Startup.StartupOffer.CopySteamOptions"/> and shows its message. Null for no button.
        /// </summary>
        public Action CopySteamOptions;

        /// <summary>
        /// Opens the config editor for a mod's files. The card shows "Settings" only when the session's
        /// config list (<see cref="Config.ConfigCatalogCache"/>) has at least one file for the mod -
        /// BetterMods' own card always (<see cref="Config.OwnSettings"/>). Null for no button.
        /// </summary>
        public Action<ConfigFileGroup> OpenConfig;

        /// <summary>
        /// "Purge unused versions" (menu only - a classic card's button row leaves it out). The surface
        /// sets it only for a mod it may purge; null for no entry. Main-menu mods screen only.
        /// </summary>
        public Action<ModVersionGroup> PurgeVersions;

        /// <summary>
        /// BetterMods' own card's diagnostics on/off icon (<see cref="Diagnostics.DiagnosticsToggleRules"/>): the surface flips
        /// <c>Diagnostics.Enabled</c> and rebuilds (deferred) so the icon and tooltips show the new state. Main-menu Mods
        /// screen only; null for no toggle.
        /// </summary>
        public Action ToggleDiagnostics;
    }

    /// <summary>
    /// What goes ON a mod card and what goes in its hover tooltip, for both surfaces, so the main-menu
    /// screen and the in-game dialog say the same thing. Runs once per row, before the cell is
    /// composed, and reads only cached state (the session's update check, the installed mod) - never
    /// a request.
    /// <para>
    /// Our own wording is ASCII: the card and the tooltip both draw through Cairo's toy font API, which
    /// does no glyph fallback. Third-party text keeps its script (<see cref="ModUpdateRules.DisplayLine"/>)
    /// and is also VTML-escaped for the tooltip.
    /// </para>
    /// </summary>
    internal static class ModCardContent
    {
        /// <summary>On BetterMods' own card: what its switch and its version picker change.</summary>
        private static string SharedStateNote =>
            // tr: "Apply Profile" is a button
            Tr.T("Every profile shares BetterMods' version and on/off switch. Changing either, including turning it off, applies to all profiles at once, without Apply Profile.");

        /// <summary>Longest a description may run in the tooltip, characters.</summary>
        private const int MaxDescriptionChars = 600;

        /// <summary>Most description lines the tooltip shows - its height is unbounded (NOTES).</summary>
        private const int MaxDescriptionLines = 8;

        /// <summary>Most dependencies the tooltip lists before summarising the rest.</summary>
        private const int MaxDependencies = 12;

        private const string ErrorColorHex = "#ff8080";
        private const string SuccessColorHex = "#80ff80";

        /// <summary><c>GuiStyle.WarningTextColor</c> (242, 202, 131) as VTML wants it.</summary>
        private const string WarningColorHex = "#f2ca83";

        /// <summary>
        /// Opens the header's smaller trailer - "(Code, Universal side)" - at 80% of the tooltip font,
        /// dimmed. VTML <c>&lt;font scale="N%"&gt;</c> sizes relative to the enclosing font
        /// (1.23 VtmlUtil.getFont); mixed sizes on one line share a baseline (RichTextComponentBase
        /// defaults to <c>EnumVerticalAlign.Bottom</c>, which GuiElementRichtext aligns by ascent).
        /// </summary>
        private const string SmallDimOpen = "<font scale=\"80%\" opacity=\"0.6\">";

        /// <summary>
        /// What separates the footer (dependencies, problems, update notes) from everything above it:
        /// one blank line plus a half-height one. Each text line advances by its OWN font's height
        /// (TextDrawUtil.Lineize), so a newline inside a half-size <c>&lt;font&gt;</c> is a half line -
        /// a gap visibly larger than the one blank line between authors and description. The footer's
        /// first line then starts with its own "\n", as every line does. Also the marker
        /// <see cref="AppendTooltipWarning"/> looks for to know a footer exists.
        /// </summary>
        private const string FooterGap = "\n<font scale=\"50%\">\n</font>";

        /// <summary>
        /// Dresses one row. <paramref name="group"/> may be null for a row BetterMods could not group
        /// (no usable mod id). <paramref name="actions"/> says what this surface can do; in game there
        /// is no install, and dependency fixes only switch on installed versions.
        /// <para>
        /// With the card unavailable on this game build the row stays vanilla - full detail text, no
        /// buttons - and the update and dependency state is appended to that text as plain lines
        /// instead, which is all a vanilla row can show.
        /// </para>
        /// </summary>
        public static void Apply(ModCellEntry cell, ModVersionGroup group, ModCardActions actions)
        {
            if (cell == null) return;
            actions ??= new ModCardActions();

            try
            {
                UpdateOffer offer = group != null ? ModUpdateService.OfferFor(group) : null;
                bool canInstall = actions.Install != null;
                List<DependencyIssue> issues = group != null && actions.Dependencies != null ? actions.Dependencies.IssuesFor(group) : new List<DependencyIssue>();

                if (!ModCellLayout.CardLayoutAvailable)
                {
                    AppendVanillaNotes(cell, offer, canInstall, issues);
                    return;
                }

                ModContainer mod = cell.Mod;
                string modId = InstalledModScanner.ModIdOf(mod);
                string status = IsFailed(mod) ? cell.DetailText : "";

                cell.HoverText = BuildTooltip(mod, cell.Title, status, offer, canInstall, issues, actions.CanDownload, modId);
                cell.DetailText = status;

                if (SharedModRule.IsShared(modId)) cell.HoverText += "\n\n" + Dim(SharedStateNote);

                bool ownCard = actions.AddShortcut != null && StartupOffer.IsOwnMod(mod);
                if (ownCard)
                {
                    // Once per rebuild: this row is dressed once per compose, never per frame.
                    StartupOffer.Refresh();
                    cell.HoverText += "\n\n" + StartupOffer.TooltipLine();
                }

                // Every row's version, not only a picker's: the title is elided against wherever the
                // version slot starts, so an exotic version string would otherwise squeeze it away.
                // The full string is in the tooltip header and, on a picker row, in the picker.
                if (!string.IsNullOrEmpty(cell.RightTopText)) cell.RightTopText = ModCellLayout.ElideVersionLabel(cell.RightTopText, cell.DetailTextFont);

                string target = offer?.TargetVersion != null ? ModUpdateRules.DisplayLine(offer.TargetVersion, 40) : null;

                // Any offer, either tier; the tooltip tells them apart.
                ModCard.SetUpdateMarker(cell, target != null && !offer.Installing);

                // Top line, right after the version: the installed release was retracted. The reason
                // is in the tooltip.
                ModCard.SetVersionNote(cell, offer != null && offer.Retracted ? Tr.T("(Retracted)") : null);

                // The button row is right-aligned in the order added below - Fix dependencies, Open mod
                // page, the update action - so the update keeps the corner. On a card too narrow for
                // all of them the mod page link drops first and the update action never does
                // (ModCardButtonPriority).
                bool fixable = false;
                foreach (DependencyIssue issue in issues) fixable |= !issue.GameProvided;

                // BetterMods' own card only, the leftmost: the diagnostics on/off icon. On a compact row it
                // stays on the row, left of the "..." button.
                if (actions.ToggleDiagnostics != null && DiagnosticsToggleRules.ShowsToggle(modId))
                {
                    ModCard.AddButton(cell, DiagnosticsToggleButton(actions.ToggleDiagnostics));
                }

                // BetterMods' own card only.
                if (ownCard)
                {
                    // Optional: on a narrow card it goes before Settings, Fix dependencies and the update
                    // action. Added before Add Shortcut, because the first of two optional buttons keeps its
                    // place longer, and that one is optional exactly when it is disabled. The "..." menu has
                    // its own order (ModManagerLayoutRules.MenuOrder).
                    if (actions.CopySteamOptions != null && StartupOffer.CanCopySteamOptions)
                    {
                        ModCard.AddButton(cell, new ModCardButton(StartupOffer.SteamButtonLabel, ModCardButtonPriority.Optional, ModCardButtonStyle.Button, actions.CopySteamOptions, ModCardActionKind.CopySteamOptions) { CardLabel = StartupOffer.SteamCardLabel });
                    }

                    // Added before Settings and the rest, so of the text buttons only the Steam one is left of
                    // it and the update action keeps the corner.
                    // Normal priority: it outlasts the mod page link, goes before the update action.
                    // Disabled once our shortcut is on the desktop, and always off Windows, where the
                    // tooltip carries the launch command instead. Then only optional: on a narrow card a
                    // button that does nothing must not push out Settings.
                    Action addShortcut = actions.AddShortcut;
                    ModCard.AddButton(cell, StartupOffer.CanAdd
                        ? new ModCardButton(StartupOffer.ButtonLabel, ModCardButtonPriority.Normal, ModCardButtonStyle.Button, addShortcut, ModCardActionKind.AddShortcut)
                        : new ModCardButton(StartupOffer.ButtonLabel, ModCardButtonPriority.Optional, ModCardButtonStyle.DisabledButton, null, ModCardActionKind.AddShortcut));
                }

                // The mod's config files. Normal priority: it outlasts the mod page link and sits left of
                // Fix dependencies, so the update action keeps the corner.
                // BetterMods' own card opens BetterMods' options instead of files.
                ConfigFileGroup configs = actions.OpenConfig == null ? null
                    : StartupOffer.IsOwnMod(mod) ? OwnSettingsGroup()
                    : ConfigCatalogCache.GroupFor(modId);
                if (configs != null)
                {
                    Action<ConfigFileGroup> openConfig = actions.OpenConfig;
                    ModCard.AddButton(cell, new ModCardButton(Tr.T("Settings"), ModCardButtonPriority.Normal, ModCardButtonStyle.Button, () => openConfig(configs), ModCardActionKind.Settings));
                }

                if (fixable && actions.FixDependencies != null && group != null)
                {
                    ModCard.AddButton(cell, string.Equals(DependencyFixService.RunningModId, group.ModId, StringComparison.OrdinalIgnoreCase)
                        // tr: on a mod's card while its dependencies are being fixed
                        ? new ModCardButton(Tr.T("Fixing..."), ModCardButtonPriority.Normal, ModCardButtonStyle.Info, null, ModCardActionKind.FixDependencies) { Busy = true }
                        // tr: button; switches on or downloads the mods this one needs
                        : new ModCardButton(Tr.T("Fix dependencies"), ModCardButtonPriority.Normal, ModCardButtonStyle.WarningButton, () => actions.FixDependencies(group), ModCardActionKind.FixDependencies));
                }

                // The mod's DB page. Only for mods the check found on the DB, which also rules out core
                // mods, the bundled ones and anything under the game install - the check never asks
                // about those.
                if (actions.OpenPage != null && !string.IsNullOrEmpty(modId) && ModUpdateService.IsKnownToModDb(modId) && ModPageLinks.Available())
                {
                    Action<string> openPage = actions.OpenPage;
                    ModCard.AddButton(cell, new ModCardButton(Tr.T("Open mod page"), ModCardButtonPriority.Optional, ModCardButtonStyle.Button, () => openPage(modId), ModCardActionKind.OpenPage));
                }

                // Removes the installed versions nothing uses. Only ever in the "..." menu, where it
                // sorts last (ModManagerLayoutRules.MenuOrder); the surface leaves it null for a mod it
                // may not purge.
                if (actions.PurgeVersions != null && group != null)
                {
                    Action<ModVersionGroup> purge = actions.PurgeVersions;
                    // tr: button; deletes the installed versions of a mod that no profile uses
                    ModCard.AddButton(cell, new ModCardButton(Tr.T("Purge unused versions"), ModCardButtonPriority.Optional, ModCardButtonStyle.Button, () => purge(group), ModCardActionKind.PurgeVersions, menuOnly: true));
                }

                // Last, so rightmost: the update action, or what there is to know about updates.
                if (offer == null) return;

                if (offer.Installing)
                {
                    ModCard.AddButton(cell, new ModCardButton(Tr.T("Updating..."), ModCardButtonPriority.Essential, ModCardButtonStyle.Info, null, ModCardActionKind.Update) { Busy = true });
                }
                else if (target != null && offer.IsOlderGameVersionOffer)
                {
                    // Tier 2: a release tagged only for an older game version. Warning-coloured label,
                    // and the click asks first.
                    // Major.minor is enough when the older version is a previous minor ("1.22" on
                    // 1.23.x); within the running minor (1.23.0 on 1.23.1) only the full version
                    // tells the player it is not their own.
                    string olderShort = ModUpdateRules.GameVersionLabel(offer.OlderGameVersion, ModUpdateService.GameVersionChecked);
                    string label = target + " (" + ModUpdateRules.DisplayLine(olderShort, 12) + ")";
                    // tr: a small label: there is an update to version {0}
                    ModCard.SetUpdateBadge(cell, Tr.T("Update {0}", label), warning: true);
                    ModCard.AddButton(cell, canInstall && actions.InstallOlderRelease != null
                        // tr: button; {0} is a version
                        ? new ModCardButton(Tr.T("Update to {0}", label), ModCardButtonPriority.Essential, ModCardButtonStyle.WarningButton, () => actions.InstallOlderRelease(group), ModCardActionKind.Update) { UpdateVersion = label }
                        // tr: {0} is a version
                        : new ModCardButton(Tr.T("{0} available", label), ModCardButtonPriority.Essential, ModCardButtonStyle.Warning, null, ModCardActionKind.Update) { UpdateVersion = label });
                }
                else if (target != null)
                {
                    Action<ModVersionGroup> install = actions.Install;
                    ModCard.SetUpdateBadge(cell, Tr.T("Update {0}", target), warning: false);
                    ModCard.AddButton(cell, canInstall
                        ? new ModCardButton(Tr.T("Update to {0}", target), ModCardButtonPriority.Essential, ModCardButtonStyle.Button, () => install(group), ModCardActionKind.Update) { UpdateVersion = target }
                        : new ModCardButton(Tr.T("{0} available", target), ModCardButtonPriority.Essential, ModCardButtonStyle.Info, null, ModCardActionKind.Update) { UpdateVersion = target });
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not dress a mod card: {0}", e.Message);
            }
        }

        /// <summary>BetterMods' own options for the config editor, read when it opens; null (no "Settings" entry) if that fails.</summary>
        private static ConfigFileGroup OwnSettingsGroup()
        {
            try
            {
                return OwnSettings.Group(ProfileStore.ReadOwnSettings, ProfileStore.SaveOwnSettings);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not offer BetterMods' own settings on its card: {0}", e.Message);
                return null;
            }
        }

        /// <summary>
        /// The diagnostics on/off icon for the setting as it stands now (read once per rebuild): plain pulse when on, slashed
        /// when off, with a tooltip that says the state, what a click does and when it takes effect.
        /// </summary>
        private static ModCardButton DiagnosticsToggleButton(Action toggle)
        {
            bool enabled = false;
            bool recording = false;
            try
            {
                enabled = ProfileStore.DiagnosticsConfig?.Enabled == true;
                recording = DiagnosticsRecorder.Active;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not read the diagnostics setting for the mod card: {0}", e.Message);
            }

            ModCardIcon icon = DiagnosticsToggleRules.IconFor(enabled) == DiagnosticsToggleIcon.Plain ? ModCardIcon.Diagnostics : ModCardIcon.DiagnosticsOff;
            return new ModCardButton(DiagnosticsToggleRules.ButtonLabel, ModCardButtonPriority.Normal, ModCardButtonStyle.Button, toggle)
            {
                Icon = icon,
                Tooltip = DiagnosticsToggleRules.Tooltip(enabled, recording)
            };
        }

        /// <summary>
        /// Adds a warning line to a card's tooltip after it was built - for what only the cell's own
        /// constructor knows (vanilla's version-mismatch sentence). Cleaned and escaped like the
        /// rest. Never throws.
        /// </summary>
        public static void AppendTooltipWarning(ModCellEntry cell, string text)
        {
            try
            {
                string line = Plain(text, 200);
                if (cell == null || line.Length == 0) return;

                string existing = cell.HoverText ?? "";
                if (existing.Contains(line, StringComparison.Ordinal)) return;

                // A problem, so it belongs to the footer: straight under it when there is one,
                // otherwise it opens the footer with the same gap BuildTooltip uses.
                string lead = existing.Length == 0 ? "" : existing.Contains(FooterGap, StringComparison.Ordinal) ? "\n" : FooterGap + "\n";
                cell.HoverText = existing + lead + Color(WarningColorHex, line);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not extend a mod card's tooltip: {0}", e.Message);
            }
        }

        /// <summary>A row the game could not load, or whose <c>modinfo.json</c> failed: its detail text is an error.</summary>
        private static bool IsFailed(ModContainer mod)
        {
            return mod == null || mod.Info == null || mod.Error.HasValue;
        }

        /// <summary>The pre-card behaviour: update state as extra lines under vanilla's detail text.</summary>
        private static void AppendVanillaNotes(ModCellEntry cell, UpdateOffer offer, bool canInstall, List<DependencyIssue> issues)
        {
            List<string> notes = new List<string>();

            if (SharedModRule.IsShared(InstalledModScanner.ModIdOf(cell.Mod))) notes.Add(SharedStateNote);

            // A vanilla row has no buttons, so dependency problems are information only here.
            foreach (DependencyIssue issue in issues ?? new List<DependencyIssue>())
            {
                notes.Add(IssueText(issue));
            }

            if (offer == null)
            {
                if (notes.Count > 0) cell.DetailText = string.IsNullOrEmpty(cell.DetailText) ? string.Join("\n", notes) : cell.DetailText + "\n" + string.Join("\n", notes);
                return;
            }

            string target = offer.TargetVersion != null ? ModUpdateRules.DisplayLine(offer.TargetVersion, 40) : null;

            if (offer.Installing) notes.Add(Tr.T("Updating..."));
            else if (target != null && offer.IsOlderGameVersionOffer)
            {
                // tr: {0} is a game version, {1} the mod's version; "Update all" is a button
                notes.Add(Tr.T("Release for game {0} available: {1} (untested here, not part of Update all)", ModUpdateRules.DisplayLine(offer.OlderGameVersion, 20), target));
            }
            else if (target != null)
            {
                notes.Add(canInstall
                    // tr: {0} is a version; "Update all" is a button further up
                    ? Tr.T("Update available: {0} (Update all, above)", target)
                    : Tr.T("Update available: {0}", target));
            }

            if (offer.Retracted)
            {
                notes.Add(string.IsNullOrEmpty(offer.RetractionReason)
                    ? Tr.T("The installed release was retracted on the mod DB.")
                    // tr: {0} is the reason, in the words of the mod DB
                    : Tr.T("The installed release was retracted on the mod DB: {0}", offer.RetractionReason));
            }

            if (canInstall && !offer.Installing && offer.InstallError != null && target != null)
            {
                notes.Add(Tr.T("Last update attempt failed: {0}", ModUpdateRules.DisplayLine(offer.InstallError, 120)));
            }

            if (notes.Count == 0) return;

            string extra = string.Join("\n", notes);
            cell.DetailText = string.IsNullOrEmpty(cell.DetailText) ? extra : cell.DetailText + "\n" + extra;
        }

        // ---------------------------------------------------------------- tooltip

        /// <summary>
        /// The card's tooltip, in VTML, in three groups:
        /// <list type="bullet">
        /// <item>header - one line: bold name, "(modid)", "vX", then "(Type, Side side)" smaller and
        /// dimmed; it wraps only when the tooltip is too narrow;</item>
        /// <item>body - authors and contributors, a blank line, the description;</item>
        /// <item>footer - after <see cref="FooterGap"/>, every line directly together: dependencies,
        /// the load error, dependency problems and fix results, then the update and retraction
        /// notes.</item>
        /// </list>
        /// Capped in length, because a hover panel taller than the screen loses its top rows (NOTES,
        /// singleplayer hover tooltips). Its height hugs the content; its width is the host's fixed
        /// wrap width.
        /// </summary>
        internal static string BuildTooltip(ModContainer mod, string cardTitle, string status, UpdateOffer offer, bool canInstall,
            List<DependencyIssue> issues, bool canDownload, string modId)
        {
            ModInfo info = mod?.Info;
            StringBuilder text = new StringBuilder();

            string name = info?.Name;
            if (string.IsNullOrWhiteSpace(name)) name = cardTitle;
            if (string.IsNullOrWhiteSpace(name)) name = mod?.FileName;

            // Header. The separating spaces may sit at a component's edge: RichTextComponent turns
            // edge spaces into padding rather than dropping them.
            text.Append("<strong>").Append(Plain(name, 80)).Append("</strong>");
            if (!string.IsNullOrWhiteSpace(modId)) text.Append(" ").Append(Dim("(" + Plain(modId, 60) + ")"));
            if (!string.IsNullOrWhiteSpace(info?.Version)) text.Append(" ").Append(Dim("v" + Plain(info.Version, 40)));
            // tr: {0} is the kind of mod (Code, Content, Theme), {1} where it runs (Client, Server, Universal)
            if (info != null) text.Append(" ").Append(SmallDimOpen).Append(Tr.T("({0}, {1} side)", TypeName(info.Type), ModDbBrowserUi.SideDisplay(info.Side.ToString()))).Append("</font>");

            // Body.
            if (info != null)
            {
                if (info.Authors != null && info.Authors.Count > 0)
                {
                    Line(text, Dim(Tr.T("Authors:") + " ") + Plain(string.Join(", ", info.Authors), 200)); // tr: names follow
                }

                if (info.Contributors != null && info.Contributors.Count > 0)
                {
                    Line(text, Dim(Tr.T("Contributors:") + " ") + Plain(string.Join(", ", info.Contributors), 200)); // tr: names follow
                }

                string description = Paragraph(info.Description);
                if (description.Length > 0)
                {
                    text.Append("\n");
                    Line(text, description);
                }
            }

            // Footer: opened by the first line that goes into it, so a mod with nothing to say there
            // ends on its description with no trailing gap.
            bool footerOpen = false;
            void Note(string line)
            {
                if (string.IsNullOrEmpty(line)) return;

                if (!footerOpen)
                {
                    text.Append(FooterGap);
                    footerOpen = true;
                }

                Line(text, line);
            }

            string dependencies = info != null ? Dependencies(info) : null;
            if (dependencies != null) Note(Dim(Tr.T("Dependencies:") + " ") + dependencies); // tr: a list of mods follows

            if (!string.IsNullOrWhiteSpace(status))
            {
                Note(Color(ErrorColorHex, Plain(status, 300)));
            }

            if (issues != null && issues.Count > 0)
            {
                bool fixable = false;
                bool needsDownload = false;
                int shown = 0;
                foreach (DependencyIssue issue in issues)
                {
                    fixable |= !issue.GameProvided;
                    needsDownload |= issue.Problem == DependencyProblem.Missing || issue.Problem == DependencyProblem.TooOld;

                    if (shown == MaxDependencies) continue;
                    shown++;
                    Note(Color(issue.GameProvided ? WarningColorHex : ErrorColorHex, Escape(IssueText(issue))));
                }

                if (issues.Count > shown) Note(Dim(Tr.N(issues.Count - shown, "and {0} more dependency problems", "and {0} more dependency problems")));

                if (fixable)
                {
                    Note(Dim(canDownload || !needsDownload
                        // tr: "Fix dependencies" is a button
                        ? Tr.T("Fix dependencies switches on what is installed and downloads what is not, for this profile only (BetterMods itself is shared by every profile).")
                        // tr: "Fix dependencies" is a button
                        : Tr.T("Fix dependencies switches on what is installed; anything that has to be downloaded is done from the Mods screen in the main menu.")));
                }
            }

            IReadOnlyList<string> lastProblems = DependencyFixService.LastProblemsFor(modId);
            if (lastProblems.Count > 0)
            {
                Note(Color(WarningColorHex, Tr.T("Last dependency fix could not do everything:")));
                int listed = 0;
                foreach (string problem in lastProblems)
                {
                    if (listed++ == 6)
                    {
                        Note(Dim(Tr.N(lastProblems.Count - 6, "and {0} more (see the log)", "and {0} more (see the log)")));
                        break;
                    }

                    Note(Color(WarningColorHex, "  " + Plain(problem, 200)));
                }
            }

            if (offer != null)
            {
                string target = offer.TargetVersion != null ? Plain(offer.TargetVersion, 40) : null;

                if (offer.Installing)
                {
                    Note(Color(SuccessColorHex, Tr.T("Updating...")));
                }
                else if (target != null && offer.IsOlderGameVersionOffer)
                {
                    string older = Plain(offer.OlderGameVersion, 30);
                    Note(Color(WarningColorHex, Tr.T("Update available for an older game version: {0}", target)) +
                         // tr: end of "Update available for an older game version: 1.2 - ..."; {0} and {1} are game versions
                         Dim(" - " + Tr.T("tagged for {0}, untested on {1}.", older, Plain(ModUpdateService.GameVersionChecked, 30))));
                }
                else if (target != null)
                {
                    Note(Color(SuccessColorHex, Tr.T("Update available: {0}", target)) +
                         // tr: end of "Update available: 1.2 - ..."; {0} is a game version
                         Dim(" - " + Tr.T("tagged for {0}.", Plain(ModUpdateService.GameVersionChecked, 30))));
                }

                if (offer.Retracted)
                {
                    string reason = Plain(offer.RetractionReason, 160);
                    Note(Color(WarningColorHex, reason.Length > 0
                        ? Tr.T("The installed release was retracted on the mod DB: {0}", reason)
                        : Tr.T("The installed release was retracted on the mod DB.")));
                }

                if (canInstall && !offer.Installing && offer.InstallError != null && target != null)
                {
                    Note(Color(ErrorColorHex, Tr.T("Last update attempt failed: {0}", Plain(offer.InstallError, 120))));
                }
            }

            return text.ToString();
        }

        /// <summary>The kind of a mod as the card and the tooltip name it.</summary>
        internal static string TypeName(EnumModType type)
        {
            switch (type)
            {
                case EnumModType.Code: return Tr.T("Code"); // tr: a kind of mod: it has program code
                case EnumModType.Content: return Tr.T("Content"); // tr: a kind of mod: it adds blocks, items... without code
                case EnumModType.Theme: return Tr.T("Theme"); // tr: a kind of mod: it only changes textures and sounds
                default: return type.ToString();
            }
        }

        /// <summary>
        /// One unmet dependency as plain text (not escaped): what is needed and what is wrong. The
        /// requirement is a minimum - <c>ModLoader.SatisfiesVersion</c> is <c>provided &gt;= requested</c>.
        /// </summary>
        private static string IssueText(DependencyIssue issue)
        {
            string id = ModUpdateRules.DisplayLine(issue.ModId, 60);
            // tr: {0} is a mod, {1} a version
            string needed = DependencyRules.IsAny(issue.Required) ? id : Tr.T("{0} {1} or newer", id, ModUpdateRules.DisplayLine(issue.Required, 40));
            string installed = ModUpdateRules.DisplayLine(issue.Installed, 40);

            switch (issue.Problem)
            {
                case DependencyProblem.Missing:
                    return Tr.T("Dependency {0}: not installed", needed); // tr: {0} is a mod another one needs, such as "configlib 1.2 or newer"

                case DependencyProblem.Disabled:
                    return SharedModRule.IsShared(issue.ModId)
                        ? Tr.T("Dependency {0}: switched off in every profile", needed)
                        : Tr.T("Dependency {0}: switched off in this profile", needed);

                case DependencyProblem.TooOld:
                    return installed.Length > 0
                        ? Tr.T("Dependency {0}: {1} is too old", needed, installed) // tr: {1} is the installed version
                        : Tr.T("Dependency {0}: the selected version is too old", needed);

                case DependencyProblem.GameTooOld:
                    return installed.Length > 0
                        ? Tr.T("Dependency {0}: this game provides {1} (cannot be fixed here)", needed, installed) // tr: {1} is a version
                        : Tr.T("Dependency {0}: this game provides an older version (cannot be fixed here)", needed);

                case DependencyProblem.CoreModDisabled:
                    return Tr.T("Dependency {0}: a core mod, switched off in this profile (not fixed here)", id); // tr: a core mod belongs to the game

                default:
                    return Tr.T("Dependency {0}", needed);
            }
        }

        /// <summary>
        /// "modid version" per dependency, ", "-separated; a missing or <c>*</c> version is "any".
        /// Null when there are none.
        /// </summary>
        private static string Dependencies(ModInfo info)
        {
            IReadOnlyList<ModDependency> dependencies = info.Dependencies;
            if (dependencies == null || dependencies.Count == 0) return null;

            List<string> parts = new List<string>();
            foreach (ModDependency dependency in dependencies)
            {
                if (dependency == null || string.IsNullOrWhiteSpace(dependency.ModID)) continue;
                if (parts.Count == MaxDependencies)
                {
                    parts.Add(Tr.N(dependencies.Count - MaxDependencies, "and {0} more", "and {0} more")); // tr: end of a list of mods
                    break;
                }

                string version = string.IsNullOrWhiteSpace(dependency.Version) || dependency.Version.Trim() == "*"
                    ? Tr.T("any") // tr: after a mod's name: any version of it will do
                    : dependency.Version.Trim();

                parts.Add(Plain(dependency.ModID, 60) + " " + Plain(version, 40));
            }

            return parts.Count == 0 ? null : string.Join(", ", parts);
        }

        /// <summary>
        /// A free-text description as VTML: line breaks kept (blank runs collapsed), each line made
        /// <see cref="Plain"/>, the whole capped by characters and by lines.
        /// </summary>
        private static string Paragraph(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";

            List<string> lines = new List<string>();
            int used = 0;
            bool truncated = false;

            foreach (string raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string line = ModUpdateRules.DisplayLine(raw, int.MaxValue);
                if (line.Length == 0) continue;

                if (lines.Count == MaxDescriptionLines || used >= MaxDescriptionChars)
                {
                    truncated = true;
                    break;
                }

                int remaining = MaxDescriptionChars - used;
                if (line.Length > remaining)
                {
                    truncated = true;
                    if (remaining < 10) break;

                    // DisplayLine supplies the ellipsis.
                    line = ModUpdateRules.DisplayLine(line, remaining);
                }

                used += line.Length;
                lines.Add(Escape(line));
                if (truncated) break;
            }

            string result = string.Join("\n", lines);
            if (truncated && !result.EndsWith("...", StringComparison.Ordinal)) result += " ...";
            return result;
        }

        private static void Line(StringBuilder text, string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            text.Append("\n").Append(line);
        }

        private static string Dim(string vtml) => "<font opacity=\"0.6\">" + vtml + "</font>";

        private static string Color(string hex, string vtml) => "<font color=\"" + hex + "\">" + vtml + "</font>";

        /// <summary>
        /// Third-party text made safe for one tooltip line: cleaned and whitespace-collapsed via
        /// <see cref="ModUpdateRules.DisplayLine"/>, then VTML-escaped - the parser decodes
        /// <c>&amp;lt;</c>/<c>&amp;gt;</c> in text tokens, so a mod name containing '&lt;' shows as
        /// written instead of opening a tag.
        /// </summary>
        private static string Plain(string text, int maxLength)
        {
            return Escape(ModUpdateRules.DisplayLine(text, maxLength));
        }

        private static string Escape(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
