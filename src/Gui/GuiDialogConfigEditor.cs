using System;
using BetterMods.Config;
using BetterMods.Localization;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace BetterMods.Gui
{
    /// <summary>
    /// The in-game host of the <see cref="ConfigEditor"/>, opened over the Mod Profiles dialog from a
    /// card's "Settings" button or its "Other configs" button. One at a time: opening another closes
    /// the first.
    /// <para>
    /// On a multiplayer server (<c>ICoreClientAPI.IsSinglePlayer</c> false - public API,
    /// <c>VintagestoryAPI\Vintagestory.API.Client\ICoreClientAPI.cs:61</c> in 1.22.3; final before any
    /// mod starts, NOTES "Singleplayer vs multiplayer, from inside the world") a file the mod declares
    /// as server-side is shown read-only: the server reads its own copy.
    /// </para>
    /// <para>
    /// Draw order 0.3: above Mod Profiles (0.25), level with the in-game mod browser, below
    /// <c>GuiDialogConfirm</c> (2.0) - the comment question it opens. Every rebuild is deferred
    /// (<c>Event.EnqueueMainThreadTask</c>): the editor asks for one from inside the composer's walk.
    /// </para>
    /// </summary>
    public class GuiDialogConfigEditor : GuiDialog
    {
        private const string ComposerName = "bettermods-configeditor";
        private const double PreferredWidth = 640.0;
        private const double MinWidth = 340.0;
        private const double TitleBarHeight = 30.0;

        private static GuiDialogConfigEditor openEditor;

        private readonly ConfigEditor editor;
        private bool recomposeQueued;

        public override string ToggleKeyCombinationCode => null;

        public override bool PrefersUngrabbedMouse => true;

        public override double DrawOrder => 0.3;

        /// <summary>Same depth budget as Mod Profiles: a dropdown popup draws well in front of its dialog.</summary>
        public override float ZSize => 400f;

        private GuiDialogConfigEditor(ICoreClientAPI capi, ConfigFileGroup group)
            : base(capi)
        {
            bool remote = false;
            try
            {
                remote = !capi.IsSinglePlayer;
            }
            catch (Exception e)
            {
                // Unknown: treat as a server, the cautious side (server files read-only).
                remote = true;
                BetterModsModSystem.Logger?.Warning("[BetterMods] Config editor: could not tell single player from multiplayer: {0}", e.Message);
            }

            editor = new ConfigEditor(group, new ConfigEditorHost
            {
                Recompose = RecomposeSoon,
                Close = () => capi.Event.EnqueueMainThreadTask(() => TryClose(), "bettermods-configeditor-close"),
                Confirm = Ask,
                RemoteServer = remote
            });
        }

        /// <summary>
        /// Opens the editor for <paramref name="group"/> on the next frame (callers run from a mouse
        /// handler), closing any editor already open. Never throws.
        /// </summary>
        public static void Open(ICoreClientAPI capi, ConfigFileGroup group)
        {
            if (capi == null || group == null || group.Files.Count == 0) return;

            capi.Event.EnqueueMainThreadTask(() =>
            {
                try
                {
                    if (openEditor != null && openEditor.IsOpened()) openEditor.TryClose();

                    openEditor = new GuiDialogConfigEditor(capi, group);
                    openEditor.TryOpen();
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not open the config editor.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            }, "bettermods-configeditor-open");
        }

        public override void OnGuiOpened()
        {
            try
            {
                capi.Gui.SetDialogPosition(ComposerName, null);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not reset the config editor position: {0}", e.Message);
            }

            Compose();
            base.OnGuiOpened();
        }

        public override void OnGuiClosed()
        {
            if (openEditor == this) openEditor = null;
            base.OnGuiClosed();
        }

        private void Compose()
        {
            try
            {
                float scroll = SingleComposer != null ? editor.CaptureScroll(SingleComposer) : 0f;

                double guiScale = RuntimeEnv.GUIScale;
                if (!(guiScale > 0.01)) guiScale = 1.0;

                double width = Math.Clamp(
                    (double)capi.Render.FrameWidth / guiScale - 2.0 * GuiStyle.ElementToDialogPadding - 40.0,
                    MinWidth,
                    PreferredWidth);
                double height = Math.Clamp((double)capi.Render.FrameHeight / guiScale - 200.0, 260.0, 600.0);

                ElementBounds bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
                bgBounds.BothSizing = ElementSizing.FitToChildren;

                GuiComposer composer = capi.Gui.CreateCompo(ComposerName, ElementStdBounds.AutosizedMainDialog)
                    .AddShadedDialogBG(bgBounds)
                    .AddDialogTitleBar(Tr.T("Settings: {0}", editor.Title), OnTitleBarClose)
                    .BeginChildElements(bgBounds);

                editor.Compose(composer, TitleBarHeight, width, height);

                GuiComposer previous = SingleComposer;
                SingleComposer = composer.EndChildElements().Compose(focusFirstElement: false);
                if (previous != null && previous != SingleComposer) previous.Dispose();

                editor.AfterCompose(SingleComposer, scroll);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not compose the config editor.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        private void RecomposeSoon()
        {
            if (recomposeQueued) return;
            recomposeQueued = true;

            capi.Event.EnqueueMainThreadTask(() =>
            {
                recomposeQueued = false;
                try
                {
                    if (IsOpened()) Compose();
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not rebuild the config editor.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            }, "bettermods-configeditor-recompose");
        }

        /// <summary>Vanilla's public in-game confirmation (NOTES, Mods screen), opened off the mouse handler.</summary>
        private void Ask(string title, string body, string confirmLabel, Action<bool> answer)
        {
            capi.Event.EnqueueMainThreadTask(() =>
            {
                try
                {
                    new GuiDialogConfirm(capi, body, confirmed =>
                    {
                        try
                        {
                            answer?.Invoke(confirmed && IsOpened());
                        }
                        catch (Exception e)
                        {
                            BetterModsModSystem.Logger?.Error(e);
                        }
                    }).TryOpen();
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
            }, "bettermods-configeditor-ask");
        }

        private void OnTitleBarClose()
        {
            TryClose();
        }
    }
}
