using System;
using BetterMods.Gui;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.Client;

namespace BetterMods.Patches
{
    /// <summary>
    /// Draws <see cref="BetterModsToast"/> over every main-menu screen. <c>ScreenManager.Render(float)</c>
    /// (internal, verified LIVE 1.22.7) is the per-frame render root: its last screen call is the current
    /// screen's <c>RenderToDefaultFramebuffer</c>, which also draws the sidebar, so a postfix draws after
    /// all of it. Missing target: no toasts are drawn (callers still set the status line).
    /// </summary>
    [HarmonyPatch(typeof(ScreenManager), "Render")]
    public static class ScreenManager_Render_ToastPatch
    {
        [HarmonyPrepare]
        public static bool Prepare() => PatchTarget.Exists(typeof(ScreenManager), "Render", new[] { typeof(float) });

        [HarmonyPostfix]
        public static void Postfix(ScreenManager __instance, float dt)
        {
            try
            {
                BetterModsToast.Render(__instance, dt);
            }
            catch (Exception)
            {
                // BetterModsToast.Render catches everything itself; this only guards the frame.
            }
        }
    }

    /// <summary>
    /// An error toast takes a mouse-down that lands on it before the current screen (and its sidebar) see
    /// it. <c>ScreenManager.OnMouseDown(MouseEvent)</c> is public and hands the event straight to
    /// <c>CurrentScreen.OnMouseDown</c>. Missing target: toasts cannot be clicked.
    /// </summary>
    [HarmonyPatch(typeof(ScreenManager), nameof(ScreenManager.OnMouseDown))]
    public static class ScreenManager_OnMouseDown_ToastPatch
    {
        [HarmonyPrepare]
        public static bool Prepare() => PatchTarget.Exists(typeof(ScreenManager), nameof(ScreenManager.OnMouseDown), new[] { typeof(MouseEvent) });

        [HarmonyPrefix]
        public static bool Prefix(ScreenManager __instance, MouseEvent e)
        {
            try
            {
                return !BetterModsToast.OnMouseDown(__instance, e);
            }
            catch (Exception)
            {
                return true;
            }
        }
    }

    /// <summary>The mouse-up of a press a toast took never reaches the screen either (the mods list reacts on mouse-up).</summary>
    [HarmonyPatch(typeof(ScreenManager), nameof(ScreenManager.OnMouseUp))]
    public static class ScreenManager_OnMouseUp_ToastPatch
    {
        [HarmonyPrepare]
        public static bool Prepare() => PatchTarget.Exists(typeof(ScreenManager), nameof(ScreenManager.OnMouseUp), new[] { typeof(MouseEvent) });

        [HarmonyPrefix]
        public static bool Prefix(ScreenManager __instance, MouseEvent e)
        {
            try
            {
                return !BetterModsToast.OnMouseUp(__instance, e);
            }
            catch (Exception)
            {
                return true;
            }
        }
    }
}
