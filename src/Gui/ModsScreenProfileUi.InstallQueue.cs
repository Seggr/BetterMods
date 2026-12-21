using System;
using System.Collections.Generic;
using BetterMods.Updates;
using HarmonyLib;
using Vintagestory.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// The mods screen's side of the install queue (<see cref="ModInstallQueue"/>): what a 1-click
    /// install request does with the screen the player is on, opening the queue panel
    /// (<see cref="GuiScreenModInstallQueue"/>), and what the panel's "Install selected" borrows from this
    /// screen - the same groups, <c>ClientSettings</c> mirroring and status line as "Fix dependencies".
    /// </summary>
    public static partial class ModsScreenProfileUi
    {
        private const string QueueRoutingMissing = "1-click installs are queued but do not open the queue panel by themselves";

        /// <summary><c>ScreenManager.CurrentScreen</c> (internal).</summary>
        private static readonly AccessTools.FieldRef<ScreenManager, GuiScreen> QueueCurrentScreenRef =
            GameFields.Ref<ScreenManager, GuiScreen>("CurrentScreen", QueueRoutingMissing);

        /// <summary><c>ScreenManager.CachedScreens</c> (private): the sidebar's screens, which <c>LoadAndCacheScreen</c> never disposes.</summary>
        private static readonly AccessTools.FieldRef<ScreenManager, Dictionary<GuiScreen, Type>> QueueCachedScreensRef =
            GameFields.Ref<ScreenManager, Dictionary<GuiScreen, Type>>("CachedScreens", "1-click installs only open the queue panel from the home screen or the mods screen");

        /// <summary>
        /// A 1-click install request reached <c>ScreenManager.InstallMod</c> (the prefix calls this).
        /// True when BetterMods took it - it is in the queue, whatever happens to the screen after; false
        /// when it is not a request BetterMods understands, which the game then handles itself.
        /// Main thread (both callers of <c>InstallMod</c> enqueue it there).
        /// </summary>
        internal static bool OnInstallRequest(ScreenManager manager, string raw)
        {
            if (!ModInstallQueue.AddRequest(raw, out QueueEntry entry))
            {
                BetterModsModSystem.Logger?.Notification("[BetterMods] Mod install request '" + ModUpdateRules.DisplayLine(raw, 120) +
                    "' is not one BetterMods can queue; leaving it to the game.");
                return false;
            }

            try
            {
                RouteInstallRequest(manager, entry);
            }
            catch (Exception e)
            {
                // Queued either way; the mods screen shows it the next time it opens.
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not show the queued install.");
                BetterModsModSystem.Logger?.Error(e);
            }

            return true;
        }

        private static void RouteInstallRequest(ScreenManager manager, QueueEntry entry)
        {
            GuiScreen current = manager != null ? QueueCurrentScreenRef?.Invoke(manager) : null;

            // GuiScreenConnectingToServer is internal: a world that is still loading counts as a world.
            bool inWorld = BetterModsModSystem.ClientApi != null
                           || current is GuiScreenRunningGame
                           || current?.GetType().Name == "GuiScreenConnectingToServer";

            GuiScreenMods mods = current as GuiScreenMods;
            bool idle = current is GuiScreenMainRight || (current != null && mods == null && IsCachedScreen(manager, current));

            QueueRequestRoute route = ModInstallQueueRules.Route(
                inWorld,
                current is GuiScreenModInstallQueue,
                mods != null,
                mods != null && PopupOpen(mods),
                idle);

            string notice = ModInstallQueueRules.QueuedNotice(ModInstallQueueRules.DisplayName(entry), entry.Version, ModInstallQueue.Count);

            switch (route)
            {
                case QueueRequestRoute.NotifyInWorld:
                    BetterModsModSystem.ClientApi?.ShowChatMessage("[BetterMods] " + Vtml(notice));
                    break;

                case QueueRequestRoute.RefreshPanel:
                    // The panel polls the queue's stamp.
                    break;

                case QueueRequestRoute.OpenPanelOverModsScreen:
                    OpenInstallQueue(mods);
                    break;

                case QueueRequestRoute.OpenModsScreenThenPanel:
                    manager.LoadAndCacheScreen(typeof(GuiScreenMods));
                    if (QueueCurrentScreenRef?.Invoke(manager) is GuiScreenMods opened) OpenInstallQueue(opened);
                    break;

                default:
                    // Something half done is on screen. The status line (and the header button) of the
                    // mods screen carry it from here.
                    ModUpdateService.ReportSummary(notice, isError: false);
                    break;
            }
        }

        private static bool IsCachedScreen(ScreenManager manager, GuiScreen screen)
        {
            try
            {
                Dictionary<GuiScreen, Type> cached = manager != null ? QueueCachedScreensRef?.Invoke(manager) : null;
                return cached != null && cached.ContainsKey(screen);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Opens the queue panel over <paramref name="screen"/> on the next frame (callers include button
        /// handlers, which run inside the composer walk). Does nothing when the mods screen is no longer
        /// the one on screen. Never throws.
        /// </summary>
        internal static void OpenInstallQueue(GuiScreenMods screen)
        {
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    if (screen == null || !screen.IsOpened) return;

                    ScreenManager manager = screen.ScreenManager;
                    manager.LoadScreen(new GuiScreenModInstallQueue(manager, screen, InstallQueueSurface, () => ViewedProfileId));
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not open the install queue.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }

        /// <summary>What "Install selected" borrows from this screen - exactly what a card's "Fix dependencies" does.</summary>
        private static DependencyFixSurface InstallQueueSurface()
        {
            return new DependencyFixSurface
            {
                Groups = MenuGroupsFor,
                AfterProfileEdit = MirrorToClientSettingsIfActive,
                CanDownload = true,
                Confirm = ConfirmForInstallQueue,
                Report = (text, isError) => ModUpdateService.ReportSummary(text.Local, isError)
            };
        }

        /// <summary>
        /// A question the dependency fixer asks during "Install selected": over the queue panel while it is up
        /// (and back to it), else over the mods screen like any other fix; declined when neither is open.
        /// </summary>
        private static void ConfirmForInstallQueue(string title, string body, string confirmLabel, Action<bool> answer)
        {
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    GuiScreenModInstallQueue panel = GuiScreenModInstallQueue.Current;
                    if (panel == null || !panel.IsOpened)
                    {
                        ShowConfirm(currentScreen, title, body, confirmLabel, answer, PopupKinds.InstallOtherGameVersion);
                        return;
                    }

                    ScreenManager manager = panel.ScreenManager;
                    manager.LoadScreen(new GuiScreenBetterModsConfirm(title, body, confirmLabel, confirmed =>
                    {
                        try
                        {
                            manager.LoadScreen(panel);
                        }
                        catch (Exception e)
                        {
                            BetterModsModSystem.Logger?.Error("[BetterMods] Could not return to the install queue.");
                            BetterModsModSystem.Logger?.Error(e);
                        }

                        answer?.Invoke(confirmed);
                    }, manager, panel, PopupKinds.InstallOtherGameVersion));
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not show a confirmation over the install queue.");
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
    }
}
