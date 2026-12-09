using System;
using BetterMods.Gui;
using HarmonyLib;
using Vintagestory.API.Client;

namespace BetterMods.Patches
{
    /// <summary>
    /// An open BetterMods popup gets a mouse-down that lands on it before any element added to the
    /// composer earlier - see <see cref="PopupMouseRouting"/>. Covers both surfaces (the mods screen and
    /// the in-game dialog), since both dispatch through <c>GuiComposer.OnMouseDown(MouseEvent)</c>
    /// (unchanged in 1.23, NOTES "GUI"). Missing target: the patch is skipped, and a popup drawn over a
    /// button loses the click to it as before.
    /// </summary>
    [HarmonyPatch(typeof(GuiComposer), nameof(GuiComposer.OnMouseDown))]
    public static class GuiComposer_OnMouseDown_Patch
    {
        [HarmonyPrepare]
        public static bool Prepare() => PatchTarget.Exists(typeof(GuiComposer), nameof(GuiComposer.OnMouseDown), new[] { typeof(MouseEvent) });

        [HarmonyPrefix]
        public static bool Prefix(GuiComposer __instance, MouseEvent mouseArgs)
        {
            try
            {
                return !PopupMouseRouting.OfferFirst(__instance, mouseArgs);
            }
            catch (Exception)
            {
                return true;
            }
        }
    }
}
