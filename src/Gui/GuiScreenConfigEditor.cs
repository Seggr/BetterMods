using System;
using BetterMods.Config;
using BetterMods.Localization;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// The main-menu host of the <see cref="ConfigEditor"/>: one mod's config files (or the "Other
    /// configs" group), opened from a card's "Settings" button or the mods screen's "Other configs".
    /// <para>
    /// Same shape and rules as <see cref="GuiScreenBetterModsConfirm"/>: sized from the window and
    /// <c>RuntimeEnv.GUIScale</c> (an explicit <c>dialogBase</c> size is not clamped, NOTES, GUI),
    /// sidebar hidden so the player cannot navigate away mid-edit (and the screen re-centres itself
    /// on the full window), <see cref="ShouldDisposePreviousScreen"/> false so the mods screen
    /// underneath survives. Escape is Cancel. Leaving runs the caller's <c>onClosed</c>, which loads
    /// the mods screen back.
    /// </para>
    /// <para>
    /// The comment question is a <see cref="GuiScreenBetterModsConfirm"/> pushed over this screen;
    /// its answer loads this screen back first. Every rebuild is deferred to the next frame
    /// (<c>ScreenManager.EnqueueMainThreadTask</c>), because the editor asks for one from inside the
    /// composer's element walk.
    /// </para>
    /// </summary>
    public class GuiScreenConfigEditor : GuiScreen
    {
        private const string ComposerName = "mainmenu-bettermods-configeditor";
        private const double TitleHeight = 34.0;
        private const double TitleGap = 8.0;
        private const double PreferredWidth = 720.0;
        private const double MinWidth = 360.0;
        private const double MaxContentHeight = 680.0;
        private const double MinContentHeight = 260.0;

        private readonly ConfigEditor editor;
        private readonly Action onClosed;
        private bool closed;
        private bool recomposeQueued;

        public override bool ShouldDisposePreviousScreen => false;

        internal GuiScreenConfigEditor(ScreenManager screenManager, GuiScreen parentScreen, ConfigFileGroup group, Action onClosed)
            : base(screenManager, parentScreen)
        {
            this.onClosed = onClosed;
            ShowMainMenu = false;

            editor = new ConfigEditor(group, new ConfigEditorHost
            {
                Recompose = RecomposeSoon,
                Close = CloseSoon,
                Confirm = Ask,
                RemoteServer = false
            });

            Compose();
        }

        private void Compose()
        {
            try
            {
                float scroll = ElementComposer != null ? editor.CaptureScroll(ElementComposer) : 0f;

                int windowWidth = ScreenManager.GamePlatform.FramebufferSize.Width;
                int windowHeight = ScreenManager.GamePlatform.FramebufferSize.Height;

                double guiScale = RuntimeEnv.GUIScale;
                if (!(guiScale > 0.01)) guiScale = 1.0;

                double maxWidth = windowWidth / guiScale - 2.0 * GuiStyle.ElementToDialogPadding - 2.0 * MenuLayout.UnscaledWindowMargin;
                double width = Math.Max(Math.Min(MinWidth, maxWidth), Math.Min(PreferredWidth, maxWidth));
                double contentHeight = Math.Clamp(Math.Max(300.0, windowHeight) / guiScale - 120.0, MinContentHeight, MaxContentHeight);

                GuiComposer composer = dialogBase(ComposerName, width, contentHeight)
                    .AddStaticText(Tr.T("Settings: {0}", editor.Title), CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold),
                        ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, 0.0, width, TitleHeight));

                editor.Compose(composer, TitleHeight + TitleGap, width, contentHeight - TitleHeight - TitleGap);

                composer.OnComposed += () => MenuLayout.Centre(this, composer);

                GuiComposer previous = ElementComposer;
                ElementComposer = composer.EndChildElements().Compose(focusFirstElement: false);
                previous?.Dispose();

                editor.AfterCompose(ElementComposer, scroll);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not compose the config editor.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        private void RecomposeSoon()
        {
            if (recomposeQueued || closed) return;
            recomposeQueued = true;

            ScreenManager.EnqueueMainThreadTask(() =>
            {
                recomposeQueued = false;
                try
                {
                    // Not while the comment question is on screen: its answer recomposes anyway.
                    if (closed || !IsOpened) return;
                    Compose();
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not rebuild the config editor.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }

        private void CloseSoon()
        {
            if (closed) return;
            closed = true;

            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    if (onClosed != null) onClosed();
                    else if (ParentScreen != null) ScreenManager.LoadScreen(ParentScreen);
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not leave the config editor.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }

        /// <summary>The menu's yes/no screen over this one, for the editor's only question (the file's comments); the answer comes back after this screen is loaded again.</summary>
        private void Ask(string title, string body, string confirmLabel, Action<bool> answer)
        {
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    if (closed)
                    {
                        answer?.Invoke(false);
                        return;
                    }

                    ScreenManager manager = ScreenManager;
                    manager.LoadScreen(new GuiScreenBetterModsConfirm(title, Vtml(body), confirmLabel, confirmed =>
                    {
                        try
                        {
                            manager.LoadScreen(this);
                        }
                        catch (Exception e)
                        {
                            BetterModsModSystem.Logger?.Error("[BetterMods] Could not return to the config editor.");
                            BetterModsModSystem.Logger?.Error(e);
                        }

                        answer?.Invoke(confirmed);
                    }, manager, this, PopupKinds.RemoveComments));
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not ask about the config file's comments.");
                    BetterModsModSystem.Logger?.Error(e);

                    try
                    {
                        answer?.Invoke(false);
                    }
                    catch (Exception inner)
                    {
                        BetterModsModSystem.Logger?.Error(inner);
                    }
                }
            });
        }

        public override void OnWindowResized(int width, int height)
        {
            RecomposeSoon();
        }

        /// <summary>Escape is Cancel.</summary>
        public override bool OnBackPressed()
        {
            CloseSoon();
            return true;
        }

        private static string Vtml(string text)
        {
            return string.IsNullOrEmpty(text) ? "" : text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
