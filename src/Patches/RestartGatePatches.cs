using System;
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
    /// Every server: the server lists, direct connect, the server dashboard, join links (also one
    /// handed to a running game), the command line, a redirect and the retry after a mod download. A
    /// link is stopped before vanilla asks about it. Nothing is connected yet.
    /// </summary>
    [HarmonyPatch(typeof(ScreenManager), "ConnectToMultiplayer")]
    public static class ScreenManager_ConnectToMultiplayer_Patch
    {
        [HarmonyPrepare]
        public static bool Prepare()
        {
            return RestartGate.CanBlock
                && PatchTarget.Exists(typeof(ScreenManager), "ConnectToMultiplayer", new[] { typeof(string), typeof(string) });
        }

        [HarmonyPrefix]
        public static bool Prefix(ScreenManager __instance, string host, string password)
        {
            return RestartGate.AllowStart(__instance, host ?? "") && LicenseGate.AllowServerJoin(__instance, host, password);
        }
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

    /// <summary>The <c>.reconnect</c> command, which also leaves the world first.</summary>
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
