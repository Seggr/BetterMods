using System;
using BetterMods.Licensing;
using BetterMods.Profiles;
using BetterMods.Updates;
using HarmonyLib;
using Vintagestory.Client;
using Vintagestory.Common;

namespace BetterMods.Patches
{
    /// <summary>
    /// Gates every singleplayer world start: first on the restart BetterMods may need
    /// (<see cref="RestartGate"/>, before anything is changed), then on the profile the savegame
    /// is bound to.
    /// <para>
    /// <c>ConnectToSingleplayer</c> is public and is the single funnel for all six start paths, so one
    /// prefix covers the normal start, the corrupt-save repair, the database upgrade, both routes out
    /// of the world-modify screen, the mod-download reconnect and the command-line auto-start.
    /// </para>
    /// <para>
    /// Returning false swallows the start and puts the mismatch prompt on screen; the prompt re-enters
    /// this same method once the player has answered. Any failure inside the gate returns true, so a
    /// broken binding degrades to vanilla rather than trapping the player in the menu.
    /// </para>
    /// </summary>
    [HarmonyPatch(typeof(ScreenManager), "ConnectToSingleplayer")]
    public static class ScreenManager_ConnectToSingleplayer_Patch
    {
        [HarmonyPrepare]
        public static bool Prepare() => PatchTarget.Exists(typeof(ScreenManager), "ConnectToSingleplayer", new[] { typeof(StartServerArgs) });

        [HarmonyPrefix]
        public static bool Prefix(ScreenManager __instance, StartServerArgs serverargs)
        {
            if (!RestartAllows(__instance)) return false;

            LicenseGate.OnWorldStart();

            // Licenses last: only then is it settled which mods the world gets. A start that comes from
            // their answers has the rest behind it.
            return LicenseGate.IsAnswered(serverargs)
                || (SavegameProfileGate.OnConnectToSingleplayer(__instance, serverargs) && LicenseGate.AllowWorldStart(__instance, serverargs));
        }

        /// <summary>
        /// <see cref="RestartGate"/> catches its own failures. This is for when it cannot even be set
        /// up, which must not cost this patch its start.
        /// </summary>
        private static bool RestartAllows(ScreenManager screenManager)
        {
            try
            {
                return RestartGate.AllowStart(screenManager);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] The restart check is not available, so it does not stop a world from loading.");
                BetterModsModSystem.Logger?.Error(e);
                return true;
            }
        }
    }
}
