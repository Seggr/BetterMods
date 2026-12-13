using System;
using BetterMods.Gui;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods.Patches
{
    /// <summary>
    /// Lays out the Settings window's mod tabs after vanilla places its own tabs and Back button.
    /// <c>GuiCompositeSettings.updateButtonBounds()</c> is private, runs first in <c>ComposerHeader</c>
    /// and again when the GUI scale slider moves (1.22.3 decompile; checked LIVE 1.22.7). Missing target
    /// or members: no mod tabs, the window stays vanilla. Acts only when the handler is exactly
    /// <c>GuiScreenSettings</c> or <c>GuiDialogEscapeMenu</c> (<c>Config\SettingsHeaderGate</c>).
    /// </summary>
    [HarmonyPatch(typeof(GuiCompositeSettings), "updateButtonBounds")]
    public static class GuiCompositeSettings_UpdateButtonBounds_Patch
    {
        [HarmonyPrepare]
        public static bool Prepare() => PatchTarget.Exists(typeof(GuiCompositeSettings), "updateButtonBounds", Type.EmptyTypes) && ModSettingsTabs.Available;

        [HarmonyPostfix]
        public static void Postfix(GuiCompositeSettings __instance)
        {
            try
            {
                ModSettingsTabs.AfterUpdateButtonBounds(__instance);
            }
            catch (Exception)
            {
                // AfterUpdateButtonBounds catches everything itself; this only guards the window.
            }
        }
    }

    /// <summary>
    /// Adds the mod tabs (and paging arrows) to the header every Settings tab is built on.
    /// <c>GuiCompositeSettings.ComposerHeader(string dialogName, string currentTab)</c> is private and
    /// returns the header composer, children still open (1.22.3 decompile; checked LIVE 1.22.7), named
    /// <c>dialogName + "main"</c> (menu) or <c>dialogName + "ingame"</c> (in game). Acts only in vanilla's
    /// own window (<c>Config\SettingsHeaderGate</c>: exact host type and that name). Missing target: no mod tabs.
    /// </summary>
    [HarmonyPatch(typeof(GuiCompositeSettings), "ComposerHeader")]
    public static class GuiCompositeSettings_ComposerHeader_Patch
    {
        [HarmonyPrepare]
        public static bool Prepare() => PatchTarget.Exists(typeof(GuiCompositeSettings), "ComposerHeader", new[] { typeof(string), typeof(string) }) && ModSettingsTabs.Available;

        [HarmonyPostfix]
        public static void Postfix(GuiCompositeSettings __instance, string dialogName, string currentTab, GuiComposer __result)
        {
            try
            {
                ModSettingsTabs.AfterComposerHeader(__instance, dialogName, currentTab, __result);
            }
            catch (Exception)
            {
                // AfterComposerHeader catches everything itself; this only guards the window.
            }
        }
    }

    /// <summary>
    /// Drops the mod tabs' unsaved edits when the Settings window opens. <c>OpenSettingsMenu()</c> is
    /// internal; the menu screen calls it from its constructor and <c>OnScreenLoaded</c>, the escape menu
    /// from its Settings button (1.22.3 decompile; checked LIVE 1.22.7). Missing target: edits a player
    /// left unsaved are still there the next time the window opens.
    /// </summary>
    [HarmonyPatch(typeof(GuiCompositeSettings), "OpenSettingsMenu")]
    public static class GuiCompositeSettings_OpenSettingsMenu_Patch
    {
        [HarmonyPrepare]
        public static bool Prepare() => PatchTarget.Exists(typeof(GuiCompositeSettings), "OpenSettingsMenu", Type.EmptyTypes);

        [HarmonyPrefix]
        public static void Prefix(GuiCompositeSettings __instance)
        {
            try
            {
                ModSettingsTabs.BeforeOpenSettingsMenu(__instance);
            }
            catch (Exception)
            {
                // BeforeOpenSettingsMenu catches everything itself.
            }
        }
    }
}
