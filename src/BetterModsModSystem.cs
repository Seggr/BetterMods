using System;
using BetterMods.Gui;
using BetterMods.Localization;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.Client;

namespace BetterMods
{
    /// <summary>
    /// Client-only entry point. Brings the patches up via <see cref="PatchBootstrap"/> and registers
    /// the in-game profile dialog.
    /// <para>
    /// This is the game's own route in, and it only runs when a world loads. The optional
    /// <c>BetterModsHook</c> startup hook calls the same <see cref="PatchBootstrap.ApplyPatches"/>
    /// earlier, during game startup, which is what gets the profile tabs onto the main-menu mods
    /// screen on a cold launch.
    /// </para>
    /// </summary>
    public class BetterModsModSystem : ModSystem
    {
        public const string HarmonyId = "bettermods";

        /// <summary>
        /// The mod id from modinfo.json. Same string as <see cref="HarmonyId"/>, but a different
        /// thing: this one is what <c>ClientSettings.DisabledMods</c> entries are keyed by.
        /// </summary>
        public const string ModId = Profiles.SharedModRule.ModId;

        /// <summary>Set once the client side starts. Null while the player is in the main menu.</summary>
        public static ICoreClientAPI ClientApi { get; private set; }

        /// <summary>The mods of the world being loaded or played, some phases before <see cref="ClientApi"/>. Null in the main menu.</summary>
        internal static IModLoader LoadedMods { get; private set; }

        /// <summary>
        /// A logger that works everywhere. Prefers the client API's logger, and falls back to the
        /// platform logger, which is the only one available in main-menu context (there is no
        /// ICoreClientAPI there — the menu's API is a MainMenuAPI whose config methods throw).
        /// May be null very early during startup; all call sites use <c>?.</c>.
        /// </summary>
        public static ILogger Logger
        {
            get
            {
                ICoreClientAPI api = ClientApi;
                if (api?.Logger != null) return api.Logger;

                try
                {
                    return ScreenManager.Platform?.Logger;
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

        public override void StartPre(ICoreAPI api) => LoadedMods = api.ModLoader;

        public override void StartClientSide(ICoreClientAPI api)
        {
            ClientApi = api;

            // Same call the optional BetterModsHook startup hook makes, so a hooked and an unhooked
            // launch take an identical path; whichever gets there first wins and the other is a no-op.
            // ApplyPatches leaves a Harmony failure to its caller on purpose (the type enumeration
            // sits outside its per-class try), and an escape from here would take the world load with
            // it - so this is where that contract is honoured.
            try
            {
                PatchBootstrap.ApplyPatches();
            }
            catch (Exception e)
            {
                Logger?.Error("[BetterMods] Could not install the Harmony patches; the mod manager stays vanilla.");
                Logger?.Error(e);
            }

            try
            {
                Updates.RestartGate.OnWorldLoaded();
            }
            catch (Exception e)
            {
                Logger?.Error("[BetterMods] The restart check is not available.");
                Logger?.Error(e);
            }

            RegisterProfileDialog(api);
            RegisterPerformanceDialog(api);

            // Opt-in diagnostics (a no-op unless recording this launch): client log watch, frame sampler,
            // world-join completion. Never throws.
            Diagnostics.DiagnosticsRecorder.OnWorldStarted(api);

            // Which code mods this process is now holding an assembly for. That is what decides
            // whether a version swap in a profile needs a game restart to take effect.
            Profiles.LoadedModVersions.Record(api.ModLoader);

            // Second of the two savegame-binding recorders. The menu-side one (the
            // ConnectToSingleplayer prefix) covers every start where a patch was already installed;
            // this one covers the first world of a cold launch, where no third-party code had run yet.
            Profiles.SavegameProfileGate.OnWorldStarted(api);

            // Loaded mods whose license the player has not accepted, once the world is up.
            Licensing.LicenseGate.OnWorldStarted(api);
        }

        /// <summary>
        /// Registers the in-game profile manager and its hotkey.
        /// <para>
        /// The hotkey is registered with NO default key: it is listed under Settings &gt; Controls as
        /// "Mod Profiles" and does nothing until the player binds it there. The "no key" code is -1
        /// (vanilla renders it "?") or, with Komet loaded, 511 (Komet's own "not bound") - see
        /// <see cref="HotkeyRules"/>; the 511 is compat workaround
        /// <see cref="Compat.CompatWorkarounds.KometUnboundHotkey"/> (found in Komet 3.2.0). Never <c>GlKeys.Unknown</c> (0): an unmapped physical key
        /// converts to 0, so it would open the dialog on some stray key. A binding the player saves
        /// under Settings &gt; Controls overrides the default (<c>HotkeyManager.RegisterHotKey</c>
        /// reads <c>ClientSettings.KeyMapping</c>).
        /// </para>
        /// <para>
        /// <see cref="GuiDialog.OnBlockTexturesLoaded"/> would wire the handler by itself from
        /// <c>ToggleKeyCombinationCode</c>; setting it here as well is harmless (both routes end in
        /// <c>Toggle()</c>) and keeps the whole binding visible in one place.
        /// </para>
        /// </summary>
        private void RegisterProfileDialog(ICoreClientAPI api)
        {
            try
            {
                GuiDialogModProfiles dialog = new GuiDialogModProfiles(api);

                // Compat workaround for Komet 3.2.0 (CompatWorkarounds.KometUnboundHotkey): 511 instead of
                // vanilla's -1, only while Komet is loaded. Remove once Komet treats a negative code as unbound.
                bool kometPresent = Compat.ModCompat.IsActive(Compat.CompatWorkarounds.KometUnboundHotkey);
                MigrateSavedUnboundKey(GuiDialogModProfiles.HotkeyCode, "Mod Profiles", kometPresent);

                api.Input.RegisterHotKey(GuiDialogModProfiles.HotkeyCode, Tr.T("Mod Profiles"),
                    (GlKeys)HotkeyRules.UnboundKeyCode(kometPresent), HotkeyType.GUIOrOtherControls);
                if (kometPresent) Compat.ModCompat.Used(Compat.CompatWorkarounds.KometUnboundHotkey);
                api.Input.SetHotKeyHandler(GuiDialogModProfiles.HotkeyCode, _ =>
                {
                    dialog.Toggle();
                    return true;
                });

                api.Gui.RegisterDialog(dialog);
            }
            catch (Exception e)
            {
                Logger?.Error("[BetterMods] Could not register the in-game profile dialog.");
                Logger?.Error(e);
            }
        }

        /// <summary>
        /// Registers the in-game "Mod Performance" window and its hotkey, exactly like
        /// <see cref="RegisterProfileDialog"/>: no default key (bound under Settings &gt; Controls), the
        /// same Komet sentinel handling and saved-mapping migration.
        /// </summary>
        private void RegisterPerformanceDialog(ICoreClientAPI api)
        {
            try
            {
                GuiDialogModPerformance dialog = new GuiDialogModPerformance(api);

                // Compat workaround for Komet 3.2.0 (CompatWorkarounds.KometUnboundHotkey), as for Mod Profiles.
                bool kometPresent = Compat.ModCompat.IsActive(Compat.CompatWorkarounds.KometUnboundHotkey);
                MigrateSavedUnboundKey(GuiDialogModPerformance.HotkeyCode, "Mod Performance", kometPresent);

                api.Input.RegisterHotKey(GuiDialogModPerformance.HotkeyCode, Tr.T("Mod Performance"),
                    (GlKeys)HotkeyRules.UnboundKeyCode(kometPresent), HotkeyType.GUIOrOtherControls);
                if (kometPresent) Compat.ModCompat.Used(Compat.CompatWorkarounds.KometUnboundHotkey);
                api.Input.SetHotKeyHandler(GuiDialogModPerformance.HotkeyCode, _ =>
                {
                    dialog.Toggle();
                    return true;
                });

                api.Gui.RegisterDialog(dialog);
            }
            catch (Exception e)
            {
                Logger?.Error("[BetterMods] Could not register the in-game performance window.");
                Logger?.Error(e);
            }
        }

        /// <summary>
        /// Rewrites a BetterMods hotkey's SAVED mapping when it holds the other environment's
        /// "no key" code (an older BetterMods saved -1 and Komet is now installed, or Komet's unbind
        /// saved 511 and Komet is gone), so the Controls screen in use shows it as unbound. Touches
        /// only this mod's own entry and only a sentinel value - a real binding is never changed.
        /// Must run before <c>RegisterHotKey</c>, which copies the saved mapping onto the hotkey.
        /// </summary>
        private void MigrateSavedUnboundKey(string hotkeyCode, string hotkeyName, bool kometPresent)
        {
            try
            {
                var saved = Vintagestory.Client.NoObf.ClientSettings.KeyMapping;
                if (saved == null
                    || !saved.TryGetValue(hotkeyCode, out KeyCombination mapping)
                    || mapping == null)
                {
                    return;
                }

                int? migrated = HotkeyRules.MigratedKeyCode(mapping.KeyCode, kometPresent);
                if (migrated == null) return;

                // A fresh object rather than an in-place edit: the saved instance may already be
                // some registered HotKey's CurrentMapping (RegisterHotKey assigns it by reference).
                KeyCombination rewritten = mapping.Clone();
                rewritten.KeyCode = migrated.Value;
                Vintagestory.Client.NoObf.ClientSettings.Inst.SetKeyMapping(hotkeyCode, rewritten);

                Logger?.Notification("[BetterMods] {0} hotkey: saved unbound key code {1} rewritten to {2} ({3}).",
                    hotkeyName, mapping.KeyCode, migrated.Value, kometPresent ? "Komet" : "vanilla");
            }
            catch (Exception e)
            {
                Logger?.Warning("[BetterMods] Could not migrate the saved {0} hotkey; leaving it as is: {1}", hotkeyName, e.Message);
            }
        }

        /// <summary>
        /// World exit. Runs from <c>ModLoader.Dispose()</c> (SystemModHandler.cs:237-242), i.e. every
        /// time the player returns to the main menu.
        /// <para>
        /// NOTE: deliberately no UnpatchAll here. Unpatching would tear down the main-menu patches,
        /// and without the startup hook they would never be reinstalled, because StartClientSide only
        /// runs when a world loads. The patches are process-lifetime by design - see PatchBootstrap.
        /// </para>
        /// <para>
        /// This is however the one moment at which ANOTHER mod can unpatch them, because its
        /// <c>Dispose()</c> runs from the same loop - and at least one shipping mod
        /// (<c>Conquest VS Edition</c>) calls <c>UnpatchAll(null)</c>, which takes every owner's
        /// patches with it. Mod systems are disposed in an order this mod does not control, so the
        /// check cannot happen inline; <see cref="PatchBootstrap.ScheduleRearm"/> defers it to the
        /// next frame, by which time the whole dispose loop has finished.
        /// </para>
        /// </summary>
        public override void Dispose()
        {
            ClientApi = null;
            LoadedMods = null;
            // An open license dialog goes with the world.
            Licensing.LicensePrompts.OnWorldLeave();
            // Tick timing belongs to the window of the world being left; the figures stay readable.
            Profiling.ModProfiler.Stop();
            // Diagnostics keep recording across worlds; this only marks the leave (a no-op when not recording).
            Diagnostics.DiagnosticsRecorder.OnWorldLeave();
            // "Is mod X loaded?" is per world (Komet removes its hooks with the world it was loaded in).
            Compat.ModCompat.Forget();
            PatchBootstrap.ScheduleRearm();

            // A check started from the in-game dialog is abandoned with the world; the mods screen
            // starts a fresh one. Installs only ever start from the menu and are left alone.
            Updates.ModUpdateService.CancelCheck();
            base.Dispose();
        }
    }
}
