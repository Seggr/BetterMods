using System;
using BetterMods.Licensing;
using Vintagestory.API.Client;
using Vintagestory.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// The main menu's window for one mod license: Decline, Accept, and Cancel or Not now where that is
    /// something else than declining. Escape closes it without an answer; it never accepts. Opened and
    /// answered through <see cref="LicensePrompts"/>, which also decides where the menu goes next.
    /// <para>
    /// Like <see cref="GuiScreenBetterModsConfirm"/> it hides the sidebar, so nothing leads away from the
    /// question, and leaves the screen under it alive.
    /// </para>
    /// </summary>
    internal sealed class GuiScreenLicensePrompt : GuiScreen
    {
        private const double TitleHeight = 40.0;

        private readonly Action<LicenseAnswer> onAnswer;
        private bool answered;

        public override bool ShouldDisposePreviousScreen => false;

        /// <summary>What the window is, for other mods (<see cref="PopupKinds"/>).</summary>
        public string PopupKind => PopupKinds.License;

        internal LicensePromptView View { get; }

        public GuiScreenLicensePrompt(LicensePromptView view, Action<LicenseAnswer> onAnswer, ScreenManager screenManager, GuiScreen parentScreen)
            : base(screenManager, parentScreen)
        {
            View = view;
            this.onAnswer = onAnswer;
            ShowMainMenu = false;
            Compose();
        }

        private void Compose()
        {
            GuiComposer composer = dialogBase("mainmenu-bettermods-license", View.Width, TitleHeight + View.Height)
                .AddStaticText(View.Title, CairoFont.WhiteSmallishText().WithWeight(Cairo.FontWeight.Bold), ElementBounds.Fixed(0.0, 0.0, View.Width, TitleHeight));

            View.AddTo(composer, TitleHeight, Answer, Recompose);
            composer.OnComposed += () => MenuLayout.Centre(this, composer);
            ElementComposer = composer.EndChildElements().Compose();
            View.AfterCompose(ElementComposer);
        }

        private void Recompose()
        {
            if (!answered && IsOpened) Compose();
        }

        public override bool OnBackPressed()
        {
            Answer(LicenseAnswer.Closed);
            return true;
        }

        /// <summary>Closes it for the player, when something else needs its place. False when it already has an answer.</summary>
        public bool Cancel()
        {
            if (answered) return false;

            Answer(LicenseAnswer.Closed);
            return true;
        }

        private void Answer(LicenseAnswer answer)
        {
            if (answered) return;
            answered = true;
            onAnswer(answer);
        }
    }
}
