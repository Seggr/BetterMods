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
    /// <summary>The answers to one <see cref="LicensePrompts.Ask"/>.</summary>
    internal sealed class LicenseOutcome
    {
        /// <summary>Closed before every license was answered. What was accepted until then is recorded.</summary>
        public bool Cancelled;

        /// <summary>The prompt never came up: something else had the screen.</summary>
        public bool NotShown;

        public readonly List<LicenseInfo> Declined = new List<LicenseInfo>();

        /// <summary>Every license was accepted, or could not be asked about.</summary>
        public bool AllAllowed => !Cancelled && Declined.Count == 0;
    }

    /// <summary>
    /// Shows the license prompts, one at a time: a window of its own in the main menu
    /// (<see cref="GuiScreenLicensePrompt"/>), a dialog in a world (<see cref="GuiDialogLicensePrompt"/>).
    /// Accepting is recorded here; what declining means is the caller's.
    /// <para>
    /// A request is a list of licenses with one callback, which always runs, exactly once, on the main
    /// thread, with the screen that was there before open again. Installs ask from their own background
    /// task and wait for it (<see cref="AskInstallAsync"/>): their prompts wait until nothing else has the
    /// player's attention, and never hold up another request. If the window disappears without an answer -
    /// another screen took its place, or the world was left - the answer is
    /// <see cref="LicenseAnswer.Closed"/>. A prompt that cannot be built is logged and lets the mod through,
    /// unrecorded.
    /// </para>
    /// <para>Main thread, except <see cref="AskInstallAsync"/>.</para>
    /// </summary>
    internal static class LicensePrompts
    {
        private const int RetryMs = 300;

        private sealed class Request
        {
            public LicensePromptKind Kind;
            public List<LicenseInfo> Items;
            public int Total;
            public bool InWorld;
            public readonly LicenseOutcome Outcome = new LicenseOutcome();
            public Action<LicenseOutcome> Done;
        }

        private static readonly List<Request> Waiting = new List<Request>();

        /// <summary>The request on screen, or null.</summary>
        private static Request current;

        /// <summary>Its open window; both null between two licenses of one request.</summary>
        private static GuiScreenLicensePrompt screen;
        private static GuiDialogLicensePrompt dialog;

        /// <summary>The menu screen to go back to.</summary>
        private static GuiScreen backTo;

        /// <summary>Installs answered since their prompts last ran out, for "2 of 5".</summary>
        private static int installsAnswered;

        private static bool pumpQueued;
        private static bool watching;

        // ---------------------------------------------------------------- asking

        /// <summary>
        /// Asks about every license of <paramref name="items"/> that needs it, from the next frame on - never
        /// inside the click that led here. The same license of the same mod is asked once.
        /// </summary>
        public static void Ask(LicensePromptKind kind, IEnumerable<LicenseInfo> items, Action<LicenseOutcome> done)
        {
            List<LicenseInfo> distinct = Distinct(items);
            Request request = new Request
            {
                Kind = kind,
                Items = distinct,
                Total = distinct.Count,
                InWorld = BetterModsModSystem.ClientApi != null,
                Done = done
            };

            // A start replaces whatever question was still open: the player has moved on from it.
            if (kind == LicensePromptKind.WorldStart || kind == LicensePromptKind.ServerJoin)
            {
                foreach (Request old in Waiting.FindAll(r => r.Kind != LicensePromptKind.Install))
                {
                    Waiting.Remove(old);
                    old.Outcome.Cancelled = true;
                    Report(old);
                }

                if (current != null) Answer(LicenseAnswer.Closed);
            }

            // Behind an install, which can wait for hours, nobody should have to queue.
            if (kind == LicensePromptKind.Install) Waiting.Add(request);
            else Waiting.Insert(Waiting.FindAll(r => r.Kind != LicensePromptKind.Install).Count, request);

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
                foreach (Request request in Waiting.FindAll(r => r.InWorld && r.Kind != LicensePromptKind.Install))
                {
                    Waiting.Remove(request);
                    request.Outcome.Cancelled = true;
                    Report(request);
                }

                if (current == null || dialog == null) return;

                if (current.Kind != LicensePromptKind.Install)
                {
                    Answer(LicenseAnswer.Closed);
                    return;
                }

                Waiting.Insert(0, current);
                current = null;
                dialog = null;
                PumpSoon();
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

                // The next license of the request on screen, whose last window is still there.
                if (current != null)
                {
                    ShowNext();
                    return;
                }

                foreach (Request request in Waiting.ToArray())
                {
                    SkipAccepted(request);
                    if (request.Items.Count > 0 && !CanShow(request, out bool never))
                    {
                        if (!never) continue;
                        request.Outcome.Cancelled = request.Outcome.NotShown = true;
                        request.Items.Clear();
                    }

                    Waiting.Remove(request);
                    if (request.Items.Count == 0)
                    {
                        Report(request);
                        continue;
                    }

                    current = request;
                    backTo = null;
                    ShowNext();
                    break;
                }

                if (Waiting.Count > 0 && current == null) PumpLater();
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
                if (current != null)
                {
                    Finish();
                    return;
                }

                // Nobody may wait for a prompt that cannot come: they all go ahead, unrecorded.
                foreach (Request request in Waiting.ToArray())
                {
                    Waiting.Remove(request);
                    Report(request);
                }
            }
        }

        /// <summary>Accepted for another mod file, or by the request before, while this one waited.</summary>
        private static void SkipAccepted(Request request)
        {
            while (request.Items.Count > 0 && !LicenseStore.MustAsk(request.Items[0])) request.Items.RemoveAt(0);
        }

        /// <summary>
        /// Whether a prompt may come up now. <paramref name="never"/>: no longer, as what it is about is gone.
        /// </summary>
        private static bool CanShow(Request request, out bool never)
        {
            never = false;

            GuiScreen now = RestartGate.CurrentScreen;
            bool inWorld = now is GuiScreenRunningGame && BetterModsModSystem.ClientApi != null;

            if (request.Kind != LicensePromptKind.Install && request.InWorld != (BetterModsModSystem.ClientApi != null))
            {
                never = true;
                return false;
            }

            if (inWorld) return true;
            if (now == null || RestartGate.IsWorld(now) || RestartGate.IsNamed(now, "GuiScreenExitingServer")
                || RestartGate.IsNamed(now, "GuiScreenLoadingGame") || RestartGate.IsNamed(now, "GuiScreenLogin"))
            {
                return false;
            }

            switch (request.Kind)
            {
                case LicensePromptKind.StartUp:
                    never = !RestartGate.IsMenuIdle;
                    return !never;

                case LicensePromptKind.Install:
                    // The player may be answering another question or typing something. Home, the mods screen,
                    // its panels and the world lists hold nothing that this would interrupt.
                    return (now is GuiScreenMainRight || now is GuiScreenMods || now is GuiScreenModInstallQueue || now is GuiScreenModDbBrowser
                            || now is GuiScreenBetterModsProgress || now is GuiScreenSingleplayer || now is GuiScreenMultiplayer)
                           && !RestartGate.IsInUse(now);

                default:
                    return true;
            }
        }

        private static void ShowNext()
        {
            SkipAccepted(current);
            if (current.Items.Count == 0)
            {
                Finish();
                return;
            }

            LicenseInfo item = current.Items[0];
            int number = current.Total - current.Items.Count + 1;
            int total = current.Total;
            if (current.Kind == LicensePromptKind.Install)
            {
                number = installsAnswered + 1;
                total = number + Waiting.FindAll(r => r.Kind == LicensePromptKind.Install).Count;
            }

            bool changed = LicenseStore.StatusOf(item) == LicenseStatus.Changed;

            try
            {
                ScreenManager manager = ClientProgram.screenManager;
                LicensePromptView view = new LicensePromptView(item, current.Kind, number, total, changed,
                    manager.GamePlatform.WindowSize.Width, manager.GamePlatform.WindowSize.Height);
                ICoreClientAPI capi = BetterModsModSystem.ClientApi;
                GuiScreen now = RestartGate.CurrentScreen;

                if (now is GuiScreenRunningGame && capi != null)
                {
                    GuiDialogLicensePrompt opened = new GuiDialogLicensePrompt(capi, view, answer => OnAnswer(view, answer));
                    dialog = opened;
                    opened.TryOpen();
                    return;
                }

                if (!(now is GuiScreenLicensePrompt)) backTo = Leaves(current.Kind) ? RestartGate.Behind(now) : now;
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
                current.Items.Remove(item);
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

                    Answer(LicenseAnswer.Closed);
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
            if (current == null || !ReferenceEquals(view, screen?.View ?? dialog?.View)) return;

            Answer(answer);
        }

        private static void Answer(LicenseAnswer answer)
        {
            screen = null;
            dialog = null;
            if (current.Kind == LicensePromptKind.Install) installsAnswered++;

            if (current.Items.Count > 0)
            {
                LicenseInfo item = current.Items[0];
                switch (answer)
                {
                    case LicenseAnswer.Accept:
                        if (!LicenseStore.Accept(item, out TrMessage error)) Tell(LicensePromptText.NotSaved(error.Local));
                        break;

                    case LicenseAnswer.Decline:
                        BetterModsModSystem.Logger?.Notification("[BetterMods] The player declined the license of {0}.", item);
                        current.Outcome.Declined.Add(item);

                        // One is enough not to join.
                        if (current.Kind == LicensePromptKind.ServerJoin) current.Outcome.Cancelled = true;
                        break;

                    default:
                        current.Outcome.Cancelled = true;
                        break;
                }

                current.Items.RemoveAt(0);
            }

            if (current.Outcome.Cancelled || current.Items.Count == 0) Finish();
            else PumpSoon();
        }

        /// <summary>Back to the screen from before, then the caller's part.</summary>
        private static void Finish()
        {
            Request request = current;
            current = null;

            bool moreInstalls = Waiting.Exists(r => r.Kind == LicensePromptKind.Install);
            if (!moreInstalls) installsAnswered = 0;

            try
            {
                if (RestartGate.CurrentScreen is GuiScreenLicensePrompt) RestartGate.GoBack(ClientProgram.screenManager, backTo);
            }
            catch (Exception e)
            {
                LicenseStore.LogFailure(e);
            }

            backTo = null;
            Report(request);
            if (Waiting.Count > 0) PumpSoon();
        }

        private static void Report(Request request)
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
