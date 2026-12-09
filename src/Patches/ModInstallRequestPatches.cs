using System;
using BetterMods.Gui;
using HarmonyLib;
using Vintagestory.Client;

namespace BetterMods.Patches
{
    /// <summary>
    /// Queues the mod DB website's 1-click installs (<c>vintagestorymodinstall://modid[@version]</c>)
    /// instead of letting each one leave the running world and replace the screen.
    /// <para>
    /// <c>ScreenManager.InstallMod(string)</c> is the single funnel: the command line
    /// (<c>HandleArgs</c>, a cold launch) and the named-pipe hand-off from a second game process
    /// (<c>UriHandler.HandleModInstall</c>, the game already running) both end there, on the main
    /// thread. Vanilla leaves a running world first (<c>ExitOrRedirect</c>) and then loads a fresh
    /// <c>GuiScreenDownloadMods.ForInstallRequest</c>, so a second click replaces the first and no
    /// dependency is resolved.
    /// </para>
    /// <para>
    /// The prefix queues the request (<c>ModInstallQueue</c>) and returns false. Anything it does not
    /// understand - or any failure - returns true, i.e. the game's own install. The startup hook
    /// installs this patch before <c>HandleArgs</c> runs (NOTES, "Mod DB 1-click install").
    /// </para>
    /// </summary>
    [HarmonyPatch(typeof(ScreenManager), "InstallMod")]
    public static class ScreenManager_InstallMod_Patch
    {
        [HarmonyPrepare]
        public static bool Prepare() => PatchTarget.Exists(typeof(ScreenManager), "InstallMod", new[] { typeof(string) });

        [HarmonyPrefix]
        public static bool Prefix(ScreenManager __instance, string modid)
        {
            try
            {
                return !ModsScreenProfileUi.OnInstallRequest(__instance, modid);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not queue a 1-click mod install; the game handles it.");
                BetterModsModSystem.Logger?.Error(e);
                return true;
            }
        }
    }
}
