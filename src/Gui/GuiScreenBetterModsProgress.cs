using System;
using BetterMods.Localization;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// A main-menu "please wait" window for work that cannot be cancelled once it runs (today: restoring
    /// a world's missing mods before it starts). A title and a status line that follows
    /// <c>status</c> every frame; no buttons, and Escape does nothing - whatever opened it replaces it
    /// when the work is done.
    /// <para>
    /// Same layout rules as <see cref="GuiScreenBetterModsConfirm"/>: sized from the window and
    /// <c>RuntimeEnv.GUIScale</c>, sidebar hidden so it cannot navigate away mid-run, re-centred on the
    /// full window, <see cref="ShouldDisposePreviousScreen"/> false so the screen underneath survives.
    /// </para>
    /// <para>Our own wording is ASCII (Cairo's toy font API does no glyph fallback); text from outside goes through <c>ModUpdateRules.DisplayLine</c>.</para>
    /// </summary>
    public class GuiScreenBetterModsProgress : GuiScreen
    {
        private const string StatusKey = "bettermods-progress-status";

        private const double TitleHeight = 34.0;
        private const double TitleGap = 10.0;
        private const double StatusHeight = 90.0;
        private const double PreferredDialogWidth = 560.0;
        private const double MinDialogWidth = 240.0;

        private readonly string title;
        private readonly Func<string> status;
        private string shown;

        public override bool ShouldDisposePreviousScreen => false;

        public GuiScreenBetterModsProgress(string title, Func<string> status, ScreenManager screenManager, GuiScreen parentScreen)
            : base(screenManager, parentScreen)
        {
            this.title = Updates.ModUpdateRules.DisplayLine(string.IsNullOrWhiteSpace(title) ? Tr.T("Please wait") : title, 80);
            this.status = status;

            // A modal wait: see GuiScreenProfileMismatch for why the sidebar is hidden.
            ShowMainMenu = false;
            Compose();
        }

        public override void OnWindowResized(int width, int height)
        {
            Compose();
        }

        public override void RenderToDefaultFramebuffer(float dt)
        {
            try
            {
                string now = CurrentStatus();
                if (!string.Equals(now, shown, StringComparison.Ordinal))
                {
                    shown = now;
                    ElementComposer?.GetDynamicText(StatusKey)?.SetNewText(now);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not update the progress window: {0}", e.Message);
            }

            base.RenderToDefaultFramebuffer(dt);
        }

        /// <summary>Nothing to go back to while the work runs.</summary>
        public override bool OnBackPressed() => true;

        private string CurrentStatus()
        {
            try
            {
                return Updates.ModUpdateRules.DisplayLine(status?.Invoke() ?? "", 400);
            }
            catch (Exception)
            {
                return "";
            }
        }

        private void Compose()
        {
            int windowWidth = ScreenManager.GamePlatform.FramebufferSize.Width;

            double guiScale = RuntimeEnv.GUIScale;
            if (!(guiScale > 0.01)) guiScale = 1.0;

            double maxDialogWidth = windowWidth / guiScale
                - 2.0 * GuiStyle.ElementToDialogPadding
                - 2.0 * MenuLayout.UnscaledWindowMargin;
            double dialogWidth = Math.Max(MinDialogWidth, Math.Min(PreferredDialogWidth, maxDialogWidth));

            ElementBounds titleBounds = ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, 0.0, dialogWidth, TitleHeight);
            ElementBounds statusBounds = ElementBounds.Fixed(0.0, 0.0, dialogWidth, StatusHeight).FixedUnder(titleBounds, TitleGap);

            shown = CurrentStatus();

            GuiComposer composer = dialogBase("mainmenu-bettermods-progress", dialogWidth, TitleHeight + TitleGap + StatusHeight)
                .AddStaticText(title, CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold), titleBounds)
                .AddDynamicText(shown, CairoFont.WhiteSmallText().WithFontSize(17f).WithLineHeightMultiplier(1.25), statusBounds, StatusKey);

            composer.OnComposed += () => MenuLayout.Centre(this, composer);
            ElementComposer = composer.EndChildElements().Compose();
        }
    }
}
