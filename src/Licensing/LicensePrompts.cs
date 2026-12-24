using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BetterMods.Gui;
using BetterMods.Localization;
using BetterMods.Updates;
using Vintagestory.API.Client;
using Vintagestory.Client;

namespace BetterMods.Licensing
{
    /// <summary>
    /// Shows the license prompts, one at a time: a window of its own in the main menu
    /// (<see cref="GuiScreenLicensePrompt"/>), a dialog in a world (<see cref="GuiDialogLicensePrompt"/>).
    /// Accepting is recorded here; what declining means is the caller's.
    /// <para>
    /// A request is a list of licenses with one callback, which always runs, exactly once, on the main
    /// thread, with the screen that was there before open again. Installs ask from their own background
    /// task and wait for it (<see cref="AskInstallAsync"/>): their prompts wait until nothing else has the
    /// player's attention, and never hold up another request. If the window disappears without an answer -
    /// another screen took its place, or the world was left - an install asks again later, and any other request
    /// ends as cancelled. A prompt that cannot be built is logged and lets the mod through, unrecorded.
    /// </para>
    /// <para>Which one comes next, and what an answer means, is <see cref="LicenseQueue"/>'s.</para>
    /// <para>Main thread, except <see cref="AskInstallAsync"/>.</para>
    /// </summary>
    internal static class LicensePrompts
    {
        private const int RetryMs = 300;

        private static readonly LicenseQueue Queue = new LicenseQueue(LicenseStore.MustAsk);

        /// <summary>The open window; both null between two licenses of one request.</summary>
        private static GuiScreenLicensePrompt screen;
        private static GuiDialogLicensePrompt dialog;

        /// <summary>The menu screen to go back to.</summary>
        private static GuiScreen backTo;

        private static bool pumpQueued;
        private static bool watching;

        // ---------------------------------------------------------------- asking

        /// <summary>
        /// Asks about every license of <paramref name="items"/> that needs it, from the next frame on - never
        /// inside the click that led here. The same license of the same mod is asked once.
        /// </summary>
        /// <param name="kind">Why.</param>
        /// <param name="items">The licenses.</param>
        /// <param name="done">Gets the answers.</param>
        /// <param name="planner">What declining switches off, for the prompt to say; null where it switches nothing off.</param>
        public static void Ask(LicensePromptKind kind, IEnumerable<LicenseInfo> items, Action<LicenseOutcome> done, LicenseDeclinePlanner planner = null)
        {
            bool hadCurrent = Queue.Current != null;
            List<LicenseRequest> ended = Queue.Add(new LicenseRequest(kind, Distinct(items), BetterModsModSystem.ClientApi != null, planner, done));

            if (hadCurrent && Queue.Current == null) CloseWindow();
            ended.ForEach(Report);
            PumpSoon();
        }

        /// <summary>
        /// For the installer's background task: true when <paramref name="info"/>'s license is accepted, or
        /// could not be asked about. The task gives its download slot back first, so other downloads go on.
        /// </summary>
        public static Task<bool> AskInstallAsync(LicenseInfo info)
        {
            TaskCompletionSource<bool> answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    Ask(LicensePromptKind.Install, new[] { info }, outcome => answer.TrySetResult(outcome.AllAllowed));
                }
                catch (Exception e)
                {
                    LicenseStore.LogFailure(e);
                    answer.TrySetResult(true);
                }
            });
            return answer.Task;
        }

        /// <summary>The world is being left: its dialog goes with it. An install asks again in the main menu.</summary>
        public static void OnWorldLeave()
        {
            try
            {
                List<LicenseRequest> ended = Queue.LeaveWorld();
                if (Queue.Current != null && (dialog != null || (Queue.Current.InWorld && screen == null)))
                {
                    // The dialog itself goes with the world's other ones.
                    dialog = null;
                    ended.AddRange(Queue.PutAway());
                }

                ended.ForEach(Report);
                if (Queue.HasWaiting) PumpSoon();
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
            }
        }

        private static List<LicenseInfo> Distinct(IEnumerable<LicenseInfo> items)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<LicenseInfo> distinct = new List<LicenseInfo>();
            foreach (LicenseInfo item in items)
            {
                if (item?.Declaration != null && seen.Add(item.ModId + "\n" + item.Fingerprint)) distinct.Add(item);
            }

            return distinct;
        }

        // ---------------------------------------------------------------- one after the other

        private static void PumpSoon()
        {
            if (pumpQueued) return;
            pumpQueued = true;
            ScreenManager.EnqueueMainThreadTask(Pump);
        }

        private static void PumpLater()
        {
            if (pumpQueued) return;
            pumpQueued = true;
            ScreenManager.EnqueueCallBack(Pump, RetryMs, "bettermods-license-prompt");
        }

        private static void Pump()
        {
            pumpQueued = false;

            try
            {
                if (screen != null || dialog != null) return;

                // With one still open, this is the next license of the same request, whose last window is there.
                List<LicenseRequest> ended = Queue.Next(CanShow);
                if (Queue.Current != null) ShowNext();
                ended.ForEach(Report);
                if (Queue.HasWaiting && Queue.Current == null) PumpLater();
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
                CloseWindow();
                Queue.LetAllThrough().ForEach(Report);
            }
        }

        /// <summary>Whether the prompts of <paramref name="request"/> may come up over what is on screen.</summary>
        private static LicenseShow CanShow(LicenseRequest request)
        {
            GuiScreen now = RestartGate.CurrentScreen;
            bool inWorld = now is GuiScreenRunningGame && BetterModsModSystem.ClientApi != null;

            if (request.Kind != LicensePromptKind.Install && request.InWorld != (BetterModsModSystem.ClientApi != null))
            {
                return LicenseShow.Never;
            }

            if (inWorld) return LicenseShow.Now;
            if (now == null || RestartGate.IsWorld(now) || RestartGate.IsNamed(now, "GuiScreenExitingServer")
                || RestartGate.IsNamed(now, "GuiScreenLoadingGame") || RestartGate.IsNamed(now, "GuiScreenLogin"))
            {
                return LicenseShow.Later;
            }

            switch (request.Kind)
            {
                case LicensePromptKind.StartUp:
                    return RestartGate.IsMenuIdle ? LicenseShow.Now : LicenseShow.Never;

                case LicensePromptKind.Install:
                    // The player may be answering another question or typing something. Home, the mods screen,
                    // its panels and the world lists hold nothing that this would interrupt.
                    return (now is GuiScreenMainRight || now is GuiScreenMods || now is GuiScreenModInstallQueue || now is GuiScreenModDbBrowser
                            || now is GuiScreenBetterModsProgress { CanCancel: false } || now is GuiScreenSingleplayer || now is GuiScreenMultiplayer)
                           && !RestartGate.IsInUse(now)
                        ? LicenseShow.Now
                        : LicenseShow.Later;

                default:
                    return LicenseShow.Now;
            }
        }

        private static void ShowNext()
        {
            LicenseInfo item = Queue.NextItem();
            if (item == null)
            {
                Finish();
                return;
            }

            LicensePromptKind kind = Queue.Current.Kind;
            (int number, int total) = Queue.Position();
            bool changed = LicenseStore.StatusOf(item) == LicenseStatus.Changed;

            try
            {
                ScreenManager manager = ClientProgram.screenManager;
                LicensePromptView view = new LicensePromptView(item, LicenseStore.TextsOf(item), kind, number, total, changed,
                    Queue.Current.DependentsOfNext().ConvertAll(copy => copy.Name), manager.GamePlatform.FramebufferSize.Width, manager.GamePlatform.FramebufferSize.Height);
                ICoreClientAPI capi = BetterModsModSystem.ClientApi;
                GuiScreen now = RestartGate.CurrentScreen;

                if (now is GuiScreenRunningGame && capi != null)
                {
                    GuiDialogLicensePrompt opened = new GuiDialogLicensePrompt(capi, view, answer => OnAnswer(view, answer));
                    dialog = opened;
                    opened.TryOpen();
                    return;
                }

                if (!(now is GuiScreenLicensePrompt)) backTo = Leaves(kind) ? RestartGate.Behind(now) : now;
                screen = new GuiScreenLicensePrompt(view, answer => OnAnswer(view, answer), manager, backTo);
                manager.LoadScreen(screen);
                Watch();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] The license of {0} could not be shown. It was not recorded as accepted, and the mod is not held back.", item);
                BetterModsModSystem.Logger?.Error(e);

                screen = null;
                dialog = null;
                Queue.SkipUnshown();
                PumpSoon();
            }
        }

        /// <summary>The start that is being asked about came from a click on the current screen, or from a question over it.</summary>
        private static bool Leaves(LicensePromptKind kind) => kind == LicensePromptKind.WorldStart || kind == LicensePromptKind.ServerJoin;

        /// <summary>Notices when another screen replaced the prompt without an answer.</summary>
        private static void Watch()
        {
            if (watching) return;
            watching = true;
            ScreenManager.EnqueueCallBack(() =>
            {
                watching = false;
                try
                {
                    if (screen == null) return;

                    // One opened over it, such as the log window, leads back to it.
                    for (GuiScreen open = RestartGate.CurrentScreen; open != null; open = open.ParentScreen)
                    {
                        if (!ReferenceEquals(open, screen)) continue;
                        Watch();
                        return;
                    }

                    screen = null;
                    backTo = null;
                    Queue.PutAway().ForEach(Report);
                    if (Queue.HasWaiting) PumpSoon();
                }
                catch (Exception e)
                {
                    LicenseStore.LogFailure(e);
                }
            }, RetryMs, "bettermods-license-watch");
        }

        // ---------------------------------------------------------------- answers

        /// <summary>From a window. A late one, from a window that is no longer the open one, is ignored.</summary>
        private static void OnAnswer(LicensePromptView view, LicenseAnswer answer)
        {
            if (Queue.Current == null || !ReferenceEquals(view, screen?.View ?? dialog?.View)) return;

            screen = null;
            dialog = null;

            LicenseInfo item = Queue.Current.Items[0];
            if (answer == LicenseAnswer.Accept && !LicenseStore.Accept(item, out TrMessage error, view.Texts)) Tell(LicensePromptText.NotSaved(error.Local));
            if (answer == LicenseAnswer.Decline) BetterModsModSystem.Logger?.Notification("[BetterMods] The player declined the license of {0}.", item);

            if (Queue.Answer(answer)) Finish();
            else PumpSoon();
        }

        /// <summary>Back to the screen from before, then the caller's part.</summary>
        private static void Finish()
        {
            LicenseRequest request = Queue.Finish();
            CloseWindow();
            Report(request);
            if (Queue.HasWaiting) PumpSoon();
        }

        private static void CloseWindow()
        {
            GuiDialogLicensePrompt open = dialog;
            screen = null;
            dialog = null;

            try
            {
                open?.TryClose();
                if (RestartGate.CurrentScreen is GuiScreenLicensePrompt) RestartGate.GoBack(ClientProgram.screenManager, backTo);
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
            }

            backTo = null;
        }

        private static void Report(LicenseRequest request)
        {
            try
            {
                request.Done?.Invoke(request.Outcome);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Acting on the answer to a license prompt failed.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>A problem the player has to know about: a notice in the menu, a chat line in a world.</summary>
        public static void Tell(string text)
        {
            ICoreClientAPI capi = BetterModsModSystem.ClientApi;
            if (capi != null) capi.ShowChatMessage("[BetterMods] " + text.Replace("<", "&lt;").Replace(">", "&gt;"));
            else BetterModsToast.ShowError(text, null, null);
        }
    }
}
