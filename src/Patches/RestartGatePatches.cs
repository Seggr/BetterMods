using System;
using System.Threading.Tasks;
using BetterMods.Licensing;
using BetterMods.Updates;
using HarmonyLib;
using Vintagestory.Client;

namespace BetterMods.Patches
{
    // The world starts RestartGate stops besides ConnectToSingleplayer, whose prefix
    // (ScreenManagerPatches) asks it first. RestartGate allows the start on any failure, and every
    // Prepare asks it whether it can block, so if it cannot even be set up the patch is skipped.

    /// <summary>
    /// Every server: the server lists, direct connect, the server dashboard, the command line, the
    /// retry after a mod download, and what <see cref="ScreenManager_AskForConnectToMultiplayer_Patch"/>
    /// let through, once confirmed. Only the address lookup the caller has started is running; nothing
    /// is connected yet.
    /// </summary>
    [HarmonyPatch(typeof(ScreenManager), "ConnectToMultiplayer")]
    public static class ScreenManager_ConnectToMultiplayer_Patch
    {
        [HarmonyPrepare]
        public static bool Prepare()
        {
            return RestartGate.CanBlock
                && PatchTarget.Exists(typeof(ScreenManager), "ConnectToMultiplayer", new[] { typeof(Task<ServerConnectData>), typeof(string) });
        }

        [HarmonyPrefix]
        public static bool Prefix(ScreenManager __instance, Task<ServerConnectData> connectionProvider, string password)
        {
            return RestartGate.AllowStart(__instance, server: true) && LicenseGate.AllowServerJoin(__instance, connectionProvider, password);
        }
    }

    /// <summary>
    /// New in 1.23: join links, a second game started with -c, and redirects, before the question and
    /// the address lookup. Without this patch they are stopped after the question instead. Licenses are
    /// asked about after it, in <c>ConnectToMultiplayer</c>, so that nobody is asked about a join they do not want.
    /// </summary>
    [HarmonyPatch(typeof(ScreenManager), "AskForConnectToMultiplayer")]
    public static class ScreenManager_AskForConnectToMultiplayer_Patch
    {
        [HarmonyPrepare]
        public static bool Prepare()
        {
            return RestartGate.CanStopRedirect
                && PatchTarget.Exists(typeof(ScreenManager), "AskForConnectToMultiplayer", new[] { typeof(string), typeof(string) });
        }

        [HarmonyPrefix]
        public static bool Prefix(ScreenManager __instance) => RestartGate.AllowStart(__instance, server: true, link: true);
    }

    /// <summary>
    /// The reload-world hotkey. The method leaves the world before it starts it again, so it is
    /// stopped as a whole.
    /// </summary>
    [HarmonyPatch(typeof(GuiScreenRunningGame), "ReloadWorld")]
    public static class GuiScreenRunningGame_ReloadWorld_Patch
    {
        [HarmonyPrepare]
        public static bool Prepare()
        {
            return RestartGate.CanBlock
                && PatchTarget.Exists(typeof(GuiScreenRunningGame), "ReloadWorld", new[] { typeof(string) });
        }

        [HarmonyPrefix]
        public static bool Prefix(GuiScreenRunningGame __instance)
        {
            return RestartGate.AllowLeaveAndStart(__instance, reconnect: false) && LicenseGate.AllowReload(__instance, reconnect: false);
        }
    }

    /// <summary>
    /// The <c>.reconnect</c> command, which also leaves the world first. Since 1.23 a redirect comes
    /// this way too, and is let through.
    /// </summary>
    [HarmonyPatch(typeof(GuiScreenRunningGame), "Reconnect")]
    public static class GuiScreenRunningGame_Reconnect_Patch
    {
        [HarmonyPrepare]
        public static bool Prepare()
        {
            return RestartGate.CanStopReconnect
                && PatchTarget.Exists(typeof(GuiScreenRunningGame), "Reconnect", Type.EmptyTypes);
        }

        [HarmonyPrefix]
        public static bool Prefix(GuiScreenRunningGame __instance)
        {
            return RestartGate.AllowLeaveAndStart(__instance, reconnect: true) && LicenseGate.AllowReload(__instance, reconnect: true);
        }
    }

    /// <summary>
    /// Home opening: at startup - where the game acts on its command line only afterwards - after a
    /// world (both in <c>StartMainMenu</c>) and from the sidebar. Blocks nothing.
    /// </summary>
    [HarmonyPatch(typeof(GuiScreenMainRight), "OnScreenLoaded")]
    public static class GuiScreenMainRight_OnScreenLoaded_Patch
    {
        [HarmonyPrepare]
        public static bool Prepare()
        {
            return RestartGate.CanBlock && PatchTarget.Exists(typeof(GuiScreenMainRight), "OnScreenLoaded", Type.EmptyTypes);
        }

        [HarmonyPostfix]
        public static void Postfix()
        {
            RestartGate.OnMainMenu();
            LicenseGate.OnMainMenu();
        }
    }
}
