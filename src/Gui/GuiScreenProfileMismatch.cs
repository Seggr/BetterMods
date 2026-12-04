using System;
using System.Collections.Generic;
using System.Text;
using BetterMods.Localization;
using BetterMods.Profiles;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods.Gui
{
    /// <summary>What the player picked on <see cref="GuiScreenProfileMismatch"/>.</summary>
    public enum ProfileMismatchChoice
    {
        /// <summary>Go back to the world list and start nothing.</summary>
        Cancel,

        /// <summary>Start the world on the active profile, re-binding the world to it.</summary>
        PlayWithActive,

        /// <summary>Apply the suggested profile, then start the world.</summary>
        SwitchToSuggested,

        /// <summary>
        /// The world is bound to a profile made for another game version: make a copy of it for this
        /// version (the original is left alone), apply the copy, start the world and bind it to the copy.
        /// </summary>
        MigrateBound
    }

    /// <summary>
    /// Everything the prompt needs to say. Built by <see cref="SavegameProfileGate"/>, which owns the
    /// decision about whether there is anything worth saying at all.
    /// </summary>
    public class ProfileMismatchPrompt
    {
        public string WorldName;

        /// <summary>The profile that is about to be used.</summary>
        public string ActiveProfileName;

        /// <summary>Name behind the Switch button, or null when there is nothing to switch to.</summary>
        public string SuggestedProfileName;

        /// <summary>True when the suggestion enables exactly the world's recorded mod list.</summary>
        public bool SuggestedIsExact;

        /// <summary>True when the suggestion is also the profile the world is bound to.</summary>
        public bool SuggestedIsBound;

        /// <summary>How many profiles matched the world's list exactly. 0 when none did.</summary>
        public int ExactMatchCount;

        /// <summary>
        /// The profile the world is bound to, when that is neither the active nor the suggested one.
        /// Null otherwise — the binding is then already covered by the suggestion line.
        /// </summary>
        public string BoundProfileName;

        /// <summary>Mods the world loaded with that will not be enabled, as <c>"modid@version"</c>.</summary>
        public List<string> Missing = new List<string>();

        /// <summary>Same mod, different version. Information only.</summary>
        public List<ModVersionDifference> Differences = new List<ModVersionDifference>();

        /// <summary>How many non-core mods the world's recorded list holds. -1 when there is no record.</summary>
        public int RecordedModCount = -1;

        /// <summary>
        /// The profile the world is bound to when that one is for ANOTHER game version - never
        /// suggested, never applied here. Null otherwise.
        /// </summary>
        public string OtherVersionBoundName;

        /// <summary><c>"Vintage Story 1.23"</c> for <see cref="OtherVersionBoundName"/>.</summary>
        public string OtherVersionBoundLabel;

        /// <summary>A copy of <see cref="OtherVersionBoundName"/> for this version can be offered (the third button).</summary>
        public bool CanMigrateBound;

        /// <summary>
        /// The profile whose mods are set right now when it is for another game version (the other
        /// install applied it); "Play" then applies the active profile first. Null otherwise.
        /// </summary>
        public string AppliedOtherVersionName;

        /// <summary><c>"Vintage Story 1.23"</c> for <see cref="AppliedOtherVersionName"/>.</summary>
        public string AppliedOtherVersionLabel;

        /// <summary>The running game version's major.minor, e.g. <c>"1.22"</c>, for button labels.</summary>
        public string RunningTag = "";

        /// <summary><c>"Vintage Story 1.22"</c>.</summary>
        public string RunningLabel = "";

        /// <summary>"Play" applies the active profile before starting (see <see cref="AppliedOtherVersionName"/>).</summary>
        public bool PlayApplies => !string.IsNullOrEmpty(AppliedOtherVersionName);

        public bool HasRecord => RecordedModCount >= 0;
    }

    /// <summary>
    /// Asked when the world being started does not line up with the profile that is about to be used —
    /// because the world is bound elsewhere, because mods it loaded with will not be enabled, because
    /// another profile matches it exactly, or any combination of the three.
    /// <para>
    /// One screen, one decision, on purpose. The three conditions overlap constantly (a world bound to
    /// another profile usually IS missing mods, and that other profile usually IS the exact match), so
    /// stacking a prompt per condition would ask the same question up to three times.
    /// </para>
    /// <para>
    /// This is a screen rather than an in-screen popup on purpose. <c>GuiComposer.OnMouseUp</c>
    /// (GuiComposer.cs:432-442) foreaches the whole element table without breaking or checking
    /// <c>Handled</c>, so an anchored popup over the world list would leak its click through, and it
    /// would have to be re-added after every <c>InitGui()</c>. A screen has neither problem.
    /// </para>
    /// <para>
    /// The shape is <c>GuiScreenConfirmAction</c>'s (VintagestoryLib,
    /// Vintagestory.Client/GuiScreenConfirmAction.cs:8-19), which is <c>internal</c> and so cannot be
    /// used directly. <see cref="ShouldDisposePreviousScreen"/> is false so that
    /// <c>ScreenManager.LoadScreen</c> leaves the screen underneath alive — the world list is in
    /// <c>CachedScreens</c> and would survive anyway, but the world-modify screen is not.
    /// </para>
    /// </summary>
    public class GuiScreenProfileMismatch : GuiScreen
    {
        private const string CancelButtonKey = "bettermods-mismatch-cancel";
        private const string PlayButtonKey = "bettermods-mismatch-play";
        private const string SwitchButtonKey = "bettermods-mismatch-switch";
        private const string MigrateButtonKey = "bettermods-mismatch-migrate";
        private const string BodyKey = "bettermods-mismatch-body";
        private const string ScrollbarKey = "scrollbar";

        /// <summary>Longest profile name a button label will carry before it is elided.</summary>
        private const int ButtonNameLimit = 18;

        /// <summary>How many missing mods are listed before the rest are summarised.</summary>
        private const int MissingListLimit = 8;

        /// <summary>How many version differences are listed before the rest are summarised.</summary>
        private const int DifferenceListLimit = 4;

        /// <summary>Height reserved for the headline, unscaled.</summary>
        private const double TitleHeight = 34.0;

        /// <summary>Gap between the headline and the body, unscaled.</summary>
        private const double TitleGap = 10.0;

        /// <summary>Gap between the body and the button row, unscaled.</summary>
        private const double ButtonGap = 14.0;

        /// <summary>Height reserved for the button row, unscaled - the buttons size themselves.</summary>
        private const double ButtonRowHeight = 40.0;

        /// <summary>Width the scrollbar and the inset's own padding need beside the body, unscaled.</summary>
        private const double ScrollbarGutter = 40.0;

        /// <summary>Shortest the body may get before the dialog simply stops shrinking, unscaled.</summary>
        private const double MinBodyHeight = 60.0;

        /// <summary>
        /// Narrowest the dialog is ever made, unscaled: the 200 floor the body already had, plus its
        /// scrollbar gutter. Below this the window is simply too small and the dialog overhangs it.
        /// </summary>
        private const double MinDialogWidth = 200.0 + ScrollbarGutter;

        private readonly Action<ProfileMismatchChoice> onChoice;
        private bool answered;

        public override bool ShouldDisposePreviousScreen => false;

        /// <summary>Always <see cref="PopupKinds.ProfileMismatch"/>; see <see cref="GuiScreenBetterModsConfirm.PopupKind"/>.</summary>
        public string PopupKind => PopupKinds.ProfileMismatch;

        public GuiScreenProfileMismatch(
            ProfileMismatchPrompt prompt,
            Action<ProfileMismatchChoice> onChoice,
            ScreenManager screenManager,
            GuiScreen parentScreen)
            : base(screenManager, parentScreen)
        {
            this.onChoice = onChoice;

            // A modal decision: the only ways out are its own buttons and Escape. With the sidebar
            // shown, it would be drawn over the prompt wherever the two overlap and would take every
            // click there first (GuiScreen.OnMouseDown/Up/Move), and its buttons and logo would
            // navigate away mid-question. False stops it rendering AND taking input; the background
            // logo then centres itself on the full window, as it does under GuiScreenGetUpdate.
            ShowMainMenu = false;

            string active = Sanitize(prompt.ActiveProfileName);
            string suggested = Sanitize(prompt.SuggestedProfileName);
            bool canSwitch = !string.IsNullOrEmpty(suggested);

            // One third button at most: a profile for this version that fits beats copying one that
            // was made for another.
            bool canMigrate = !canSwitch && prompt.CanMigrateBound && !string.IsNullOrEmpty(prompt.OtherVersionBoundName);

            string text = BuildText(prompt, active, suggested, canSwitch, canMigrate);

            // Exactly the inputs dialogBase reads on 1.23: the FRAMEBUFFER size and
            // RuntimeEnv.GUIScale, which since 1.23 is ClientSettings.GUIScale * DPIHScale. The
            // setting alone undersizes the dialog on a HiDPI display.
            int windowWidth = screenManager.GamePlatform.FramebufferSize.Width;
            int windowHeight = screenManager.GamePlatform.FramebufferSize.Height;

            double guiScale = RuntimeEnv.GUIScale;
            if (!(guiScale > 0.01)) guiScale = 1.0;

            // The width dialogBase's own default branch computes (GuiScreen.cs:38-42), so the body is
            // measured against the box it will really be drawn in rather than a fixed 650.
            // Capped so the whole dialog - this width plus dialogBase's 2 * ElementToDialogPadding -
            // fits the window with a margin either side; dialogBase uses an explicit width verbatim,
            // so nothing else would stop it hanging off both edges on a narrow window.
            double maxDialogWidth = windowWidth / guiScale
                - 2.0 * GuiStyle.ElementToDialogPadding
                - 2.0 * MenuLayout.UnscaledWindowMargin;
            double dialogWidth = Math.Max(
                MinDialogWidth,
                Math.Min(Math.Max(400.0, windowWidth * 0.5) / guiScale + 40.0, maxDialogWidth));
            double bodyWidth = Math.Max(200.0, dialogWidth - ScrollbarGutter);

            // The budget dialogBase clamps itself to when it is left to pick a height
            // (GuiScreen.cs:43-46). An EXPLICIT height is not clamped, and the dialog is
            // AutosizedMainDialog + FixedMiddle, so anything taller than this is centred and hangs off
            // both edges of the screen - with the buttons at the bottom, off the screen entirely and
            // Escape mapped to Cancel, that makes the world unstartable. So the body scrolls instead.
            double maxContentHeight = Math.Max(300.0, windowHeight) / guiScale - 120.0;
            double maxBodyHeight = Math.Max(MinBodyHeight, maxContentHeight - (TitleHeight + TitleGap + ButtonGap + ButtonRowHeight));

            CairoFont font = CairoFont.WhiteSmallText().WithFontSize(17f).WithLineHeightMultiplier(1.25);
            double textHeight = screenManager.api.Gui.Text.GetMultilineTextHeight(font, text, GuiElement.scaled(bodyWidth)) / RuntimeEnv.GUIScale;
            double bodyHeight = Math.Min(textHeight + 10.0, maxBodyHeight);

            ElementBounds titleBounds = ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, 0.0, bodyWidth, TitleHeight);

            // The credits screen's shape (GuiScreenCredits.cs:47-63): the body's own bounds are forked
            // into the inset that positions them, and the clip is a sibling copy taken BEFORE compose,
            // so it keeps the visible height while GuiElementRichtext grows the body's bounds to the
            // real content height. That difference is what the scrollbar is sized from.
            ElementBounds bodyBounds = ElementBounds.Fixed(0.0, 0.0, bodyWidth, bodyHeight);
            ElementBounds insetBounds = bodyBounds.ForkBoundingParent(3.0, 3.0, 3.0, 3.0).FixedUnder(titleBounds, TitleGap);
            ElementBounds clipBounds = bodyBounds.CopyOffsetedSibling();

            ElementBounds buttonBounds = ElementBounds.Fixed(0.0, 0.0, 0.0, 0.0)
                .WithFixedPadding(10.0, 2.0)
                .FixedUnder(insetBounds, ButtonGap);

            double contentHeight = TitleHeight + TitleGap + insetBounds.fixedHeight + ButtonGap + ButtonRowHeight;

            GuiComposer composer = dialogBase("mainmenu-bettermods-profilemismatch", dialogWidth, contentHeight)
                .AddStaticText(Headline(prompt), CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold), titleBounds)
                .AddInset(insetBounds)
                .AddVerticalScrollbar(OnNewScrollbarValue, ElementStdBounds.VerticalScrollbar(insetBounds), ScrollbarKey)
                .BeginClip(clipBounds)
                .AddRichtext(text, font, bodyBounds, BodyKey)
                .EndClip()
                .AddButton(Tr.T("Cancel"), OnCancel, buttonBounds, EnumButtonStyle.Normal, CancelButtonKey);

            // With nothing to switch to there are only two buttons, so Play takes the right-hand slot
            // rather than leaving a hole where Switch would have been.
            composer.AddButton(
                Tr.T("Play with {0}", Elide(active)), // tr: button, starts the world; {0} is a profile's name; up to three buttons share a row; max 14
                OnPlayWithActive,
                buttonBounds.FlatCopy().WithAlignment(canSwitch || canMigrate ? EnumDialogArea.CenterFixed : EnumDialogArea.RightFixed),
                EnumButtonStyle.Normal,
                PlayButtonKey);

            if (canSwitch)
            {
                composer.AddButton(
                    Tr.T("Switch to {0}", Elide(suggested)), // tr: button; {0} is a profile's name; up to three buttons share a row; max 14
                    OnSwitchToSuggested,
                    buttonBounds.FlatCopy().WithAlignment(EnumDialogArea.RightFixed),
                    EnumButtonStyle.Normal,
                    SwitchButtonKey);
            }
            else if (canMigrate)
            {
                composer.AddButton(
                    string.IsNullOrEmpty(prompt.RunningTag)
                        ? Tr.T("Copy and play") // tr: button, copies a profile and starts the world; up to three buttons share a row; max 24
                        : Tr.T("Copy for {0}", Sanitize(prompt.RunningTag)), // tr: button, copies a profile; {0} is a game version such as 1.22; up to three buttons share a row; max 24
                    OnMigrateBound,
                    buttonBounds.FlatCopy().WithAlignment(EnumDialogArea.RightFixed),
                    EnumButtonStyle.Normal,
                    MigrateButtonKey);
            }

            // dialogBase's own OnComposed handler (GuiScreen.Cmp_OnRecomposed) centres every menu
            // screen in the space RIGHT of the sidebar, whether or not the sidebar is shown. With it
            // hidden, that leaves the prompt off-centre - and on a narrow window still overlapping
            // the sidebar's footprint. Subscribed after it, so this has the last word on every
            // compose, including the engine's own recompose after a resize.
            composer.OnComposed += () => MenuLayout.Centre(this, composer);

            ElementComposer = composer.EndChildElements().Compose();

            // Same tail as every scrolling vanilla screen: the richtext has just published its real
            // height into bodyBounds, and the clip still holds the visible one.
            try
            {
                clipBounds.CalcWorldBounds();
                ElementComposer.GetScrollbar(ScrollbarKey)?.SetHeights((float)clipBounds.fixedHeight, (float)bodyBounds.fixedHeight);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not size the profile prompt's scrollbar: {0}", e.Message);
            }
        }

        private void OnNewScrollbarValue(float value)
        {
            try
            {
                ElementBounds bounds = ElementComposer?.GetRichtext(BodyKey)?.Bounds;
                if (bounds == null) return;

                bounds.fixedY = 0.0 - value;
                bounds.CalcWorldBounds();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not scroll the profile prompt: {0}", e.Message);
            }
        }

        // ---------------------------------------------------------------- wording

        /// <summary>
        /// The title, leading with whichever condition is worst. Missing mods beat an exact match,
        /// which beats a bare binding difference.
        /// </summary>
        private static string Headline(ProfileMismatchPrompt prompt)
        {
            int missing = prompt.Missing.Count;
            if (missing > 0) return Tr.N(missing, "{0} mod this world used is not enabled", "{0} mods this world used are not enabled"); // tr: dialog title, one line; max 50

            if (prompt.SuggestedIsExact) return Tr.T("A profile matches this world exactly"); // tr: dialog title, one line; max 50

            if (!string.IsNullOrEmpty(prompt.OtherVersionBoundName)) return Tr.T("This world's profile is for {0}", Sanitize(prompt.OtherVersionBoundLabel)); // tr: dialog title, one line; {0} is a game version such as "Vintage Story 1.22"; max 36
            if (prompt.PlayApplies) return Tr.T("The mods set now are for {0}", Sanitize(prompt.AppliedOtherVersionLabel)); // tr: dialog title, one line; {0} is a game version such as "Vintage Story 1.22"; max 36

            return Tr.T("Mod Profile Mismatch"); // tr: dialog title; the world was last played with other mods; max 50
        }

        private static string BuildText(ProfileMismatchPrompt prompt, string active, string suggested, bool canSwitch, bool canMigrate)
        {
            StringBuilder sb = new StringBuilder();
            string world = Sanitize(prompt.WorldName);
            bool named = !string.IsNullOrEmpty(world);

            if (prompt.HasRecord)
            {
                sb.Append(named
                    ? Tr.N(prompt.RecordedModCount, "The world <strong>{1}</strong> last loaded with {0} mod.", "The world <strong>{1}</strong> last loaded with {0} mods.", world)
                    : Tr.N(prompt.RecordedModCount, "This world last loaded with {0} mod.", "This world last loaded with {0} mods."));
            }
            else
            {
                sb.Append(named
                    ? Tr.T("The world <strong>{0}</strong> has no recorded mod list yet.", world)
                    : Tr.T("This world has no recorded mod list yet."));
            }

            sb.Append(' ').Append(Tr.T("The profile about to be used is <strong>{0}</strong>.", active)).Append('\n');

            if (prompt.Missing.Count > 0)
            {
                sb.Append('\n').Append(Tr.T("Not enabled by <strong>{0}</strong>:", active)).Append('\n'); // tr: before a list of mods; {0} is a profile's name
                Bullets(sb, prompt.Missing, MissingListLimit);
            }

            if (prompt.Differences.Count > 0)
            {
                sb.Append('\n').Append(Tr.T("Installed at a different version (usually fine):")).Append('\n'); // tr: before a list of mods

                List<string> lines = new List<string>();
                foreach (ModVersionDifference difference in prompt.Differences)
                {
                    lines.Add(Tr.T("{0}: {1} to {2}", difference.ModId, Blank(difference.WorldVersion), Blank(difference.ProfileVersion))); // tr: a mod, then from one version to another
                }

                Bullets(sb, lines, DifferenceListLimit);
            }

            if (canSwitch)
            {
                sb.Append('\n');
                if (prompt.SuggestedIsExact)
                {
                    sb.Append(Tr.T("The profile <strong>{0}</strong> enables exactly the mods this world last loaded with.", suggested));

                    if (prompt.ExactMatchCount > 1)
                    {
                        sb.Append(' ').Append(prompt.SuggestedIsBound
                            ? Tr.N(prompt.ExactMatchCount, "{0} profile match; this is the one the world is bound to.", "{0} profiles match; this is the one the world is bound to.")
                            : Tr.N(prompt.ExactMatchCount, "{0} profile match; this is the first one you created.", "{0} profiles match; this is the first one you created."));
                    }
                    else if (prompt.SuggestedIsBound)
                    {
                        sb.Append(' ').Append(Tr.T("It is also the profile the world is bound to."));
                    }
                }
                else
                {
                    sb.Append(Tr.T("This world is bound to the profile <strong>{0}</strong>.", suggested));
                }

                sb.Append('\n');
            }

            if (!string.IsNullOrEmpty(prompt.BoundProfileName))
            {
                sb.Append('\n').Append(Tr.T("The world is bound to <strong>{0}</strong>.", Sanitize(prompt.BoundProfileName))).Append('\n'); // tr: {0} is a profile's name
            }

            string otherBound = Sanitize(prompt.OtherVersionBoundName);
            if (!string.IsNullOrEmpty(otherBound))
            {
                // tr: {0} is a profile's name, {1} and {2} are game versions such as "Vintage Story 1.22"
                sb.Append('\n').Append(Tr.T("The world is bound to <strong>{0}</strong>, a profile made for {1}. It is not used on {2}.",
                    otherBound, Sanitize(prompt.OtherVersionBoundLabel), Sanitize(prompt.RunningLabel))).Append('\n');
            }

            string appliedOther = Sanitize(prompt.AppliedOtherVersionName);
            if (!string.IsNullOrEmpty(appliedOther))
            {
                // tr: {0} is a profile's name, {1} a game version such as "Vintage Story 1.22"
                sb.Append('\n').Append(Tr.T("The mods set right now come from <strong>{0}</strong>, a profile for {1}.", appliedOther, Sanitize(prompt.AppliedOtherVersionLabel))).Append('\n');
            }

            sb.Append('\n');
            if (canSwitch)
            {
                sb.Append(Tr.T("Switching applies {0} and then starts the world.", suggested)).Append('\n'); // tr: explains the button "Switch to {0}"; {0} is a profile's name
            }

            if (canMigrate)
            {
                // tr: explains the button "Copy for {0}"; {0} is a game version such as "Vintage Story 1.22", {1} a profile's name
                sb.Append(Tr.T("Copying makes a profile for {0} from {1} (the original is not changed), applies the copy, starts the world and binds it to the copy.",
                    Sanitize(prompt.RunningLabel), otherBound)).Append('\n');
            }

            if (prompt.PlayApplies)
            {
                // tr: explains the button "Play with {0}"; {0} is a profile's name
                sb.Append(Tr.T("Playing applies {0}, starts the world and binds it to {0}, so you will not be asked again.", active));
            }
            else
            {
                // tr: explains the button "Play with {0}"; {0} is a profile's name
                sb.Append(Tr.T("Playing starts the world as it is and binds it to {0}, so you will not be asked again.", active));
            }

            return sb.ToString();
        }

        /// <summary>
        /// One list item per line, elided past <paramref name="limit"/>. The markers are deliberately ASCII: the Cairo
        /// toy font API has no fallback, so a bullet glyph can render as a box.
        /// </summary>
        private static void Bullets(StringBuilder sb, List<string> items, int limit)
        {
            int shown = Math.Min(items.Count, limit);
            for (int i = 0; i < shown; i++)
            {
                sb.Append("  - ").Append(Sanitize(items[i])).Append('\n');
            }

            int rest = items.Count - shown;
            if (rest > 0) sb.Append("  ").Append(Tr.N(rest, "... and {0} more", "... and {0} more")).Append('\n'); // tr: last line of a list that is cut short
        }

        private static string Blank(string version) => string.IsNullOrWhiteSpace(version) ? "--" : version;

        // ---------------------------------------------------------------- choices

        /// <summary>Escape closes the prompt the same way Cancel does.</summary>
        public override bool OnBackPressed()
        {
            Answer(ProfileMismatchChoice.Cancel);
            return true;
        }

        private bool OnCancel()
        {
            Answer(ProfileMismatchChoice.Cancel);
            return true;
        }

        private bool OnPlayWithActive()
        {
            Answer(ProfileMismatchChoice.PlayWithActive);
            return true;
        }

        private bool OnSwitchToSuggested()
        {
            Answer(ProfileMismatchChoice.SwitchToSuggested);
            return true;
        }

        private bool OnMigrateBound()
        {
            Answer(ProfileMismatchChoice.MigrateBound);
            return true;
        }

        /// <summary>
        /// Reports the choice exactly once. The buttons are disabled first, the way vanilla's own
        /// confirmation screen does (GuiScreenConfirmAction.cs:37), because the handler hands control
        /// straight to <c>ConnectToSingleplayer</c> and a second click would start a second world.
        /// </summary>
        private void Answer(ProfileMismatchChoice choice)
        {
            if (answered) return;
            answered = true;

            try
            {
                Disable(CancelButtonKey);
                Disable(PlayButtonKey);
                Disable(SwitchButtonKey);
                Disable(MigrateButtonKey);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not disable the profile prompt buttons: {0}", e.Message);
            }

            try
            {
                onChoice?.Invoke(choice);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Handling the profile prompt choice failed.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        private void Disable(string key)
        {
            GuiElementTextButton button = ElementComposer?.GetButton(key);
            if (button != null) button.Enabled = false;
        }

        /// <summary>
        /// Profile names, world names and mod ids are all free text and the body is VTML, so strip the
        /// two characters that would otherwise be read as markup. Also collapses newlines, which would
        /// break the layout.
        /// </summary>
        private static string Sanitize(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";

            return name.Trim()
                .Replace("<", "(")
                .Replace(">", ")")
                .Replace("\r", " ")
                .Replace("\n", " ");
        }

        private static string Elide(string name)
        {
            if (string.IsNullOrEmpty(name)) return Tr.C("in place of a name, as in \"Play with {0}\"", "profile");
            if (name.Length <= ButtonNameLimit) return name;

            return name.Substring(0, Updates.ModUpdateRules.CutPoint(name, ButtonNameLimit - 1)).TrimEnd() + "...";
        }
    }
}
