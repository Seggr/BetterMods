using System;
using BetterMods.Licensing;
using Vintagestory.API.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// <see cref="GuiScreenLicensePrompt"/> for a player who is in a world: the same content, as a dialog
    /// above the Mod Profiles window. Escape and the title bar's close button close it without an answer.
    /// </summary>
    internal sealed class GuiDialogLicensePrompt : GuiDialog
    {
        private readonly Action<LicenseAnswer> onAnswer;
        private bool answered;

        public override double DrawOrder => 2.0;

        public override string ToggleKeyCombinationCode => null;

        public override bool PrefersUngrabbedMouse => true;

        internal LicensePromptView View { get; }

        public GuiDialogLicensePrompt(ICoreClientAPI capi, LicensePromptView view, Action<LicenseAnswer> onAnswer)
            : base(capi)
        {
            View = view;
            this.onAnswer = onAnswer;

            // Here and not when it opens, so that a failure leaves no half-open dialog behind.
            Compose();
        }

        private void Compose()
        {
            // A fixed size: the text inside the clip must not stretch the window.
            ElementBounds background = ElementBounds.Fixed(0.0, 0.0, View.Width, GuiStyle.TitleBarHeight + View.Height)
                .WithFixedPadding(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding);

            GuiComposer composer = capi.Gui.CreateCompo("bettermods-license", ElementStdBounds.AutosizedMainDialog)
                .AddShadedDialogBG(background)
                .AddDialogTitleBar(View.Title, () => TryClose())
                .BeginChildElements(background);

            View.AddTo(composer, GuiStyle.TitleBarHeight, Answer, Recompose);
            SingleComposer = composer.EndChildElements().Compose();
            View.AfterCompose(SingleComposer);
        }

        private void Recompose()
        {
            if (!answered && IsOpened()) Compose();
        }

        public override void OnGuiClosed()
        {
            base.OnGuiClosed();
            Answer(LicenseAnswer.Closed);
        }

        /// <summary>Exactly once; the dialog closes first, which must not count as an answer of its own.</summary>
        private void Answer(LicenseAnswer answer)
        {
            if (answered) return;
            answered = true;

            TryClose();
            onAnswer(answer);
        }
    }
}
