using System;
using BetterMods.Diagnostics;
using BetterMods.Profiles;
using Vintagestory.API.Client;
using Vintagestory.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// The main-menu Mods screen's "Diagnostics" button: the menu entry to the diagnostics report (the in-game one
    /// is the Mod Performance window's "Open report"). Placed by each layout - the classic layout's header row, the
    /// native layout's status bar - with a hover tooltip; what it does and says is <see cref="DiagnosticsEntryRules"/>.
    /// </summary>
    public static partial class ModsScreenProfileUi
    {
        public const string DiagnosticsButtonKey = "bettermods-diagnostics";
        private const string DiagnosticsHoverKey = "bettermods-diagnostics-hover";

        /// <summary>Width of the tooltip, unscaled.</summary>
        private const int DiagnosticsHoverWidth = 420;

        /// <summary>The recording state right now (this launch, the setting, the folder). Never throws.</summary>
        private static DiagnosticsEntryState DiagnosticsState()
        {
            try
            {
                return DiagnosticsEntryRules.State(DiagnosticsRecorder.Active, ProfileStore.DiagnosticsConfig?.Enabled == true, DiagnosticsReport.FolderExists);
            }
            catch (Exception)
            {
                return DiagnosticsEntryState.Off;
            }
        }

        private static string DiagnosticsTooltip()
        {
            int cap = DiagnosticsSettings.DefaultMaxDiskMB;
            try
            {
                cap = ProfileStore.DiagnosticsConfig?.MaxDiskMB ?? cap;
            }
            catch (Exception)
            {
                // The default cap.
            }

            return DiagnosticsEntryRules.Tooltip(DiagnosticsState(), DiagnosticsRecorder.RootDirectory, cap);
        }

        /// <summary>
        /// Adds the button at <paramref name="buttonBounds"/> and its tooltip over <paramref name="hoverBounds"/> (a
        /// separate bounds object with the button's final size: the button grows its own bounds when it composes, a
        /// copy would not). Both bounds still need re-parenting by the caller. The composer must be open.
        /// </summary>
        private static void AddDiagnosticsButton(GuiScreenMods screen, GuiComposer composer, ElementBounds buttonBounds, ElementBounds hoverBounds)
        {
            GuiScreenMods target = screen;
            composer.AddSmallButton(DiagnosticsEntryRules.ButtonLabel, () => OnDiagnostics(target), buttonBounds, EnumButtonStyle.Normal, DiagnosticsButtonKey);
            composer.AddHoverText(DiagnosticsTooltip(), CairoFont.WhiteDetailText(), DiagnosticsHoverWidth, hoverBounds, DiagnosticsHoverKey);
        }

        /// <summary>
        /// The button: recording on (now or from the next launch) or data there - refresh the bundle and open the
        /// viewer in the browser (both off the main thread); otherwise ask whether to switch recording on. A button
        /// handler, so the question loads on the next frame (<see cref="ShowConfirm"/>). Never throws.
        /// </summary>
        private static bool OnDiagnostics(GuiScreenMods screen)
        {
            try
            {
                if (DiagnosticsEntryRules.ActionFor(DiagnosticsState()) == DiagnosticsEntryAction.OpenReport)
                {
                    DiagnosticsReport.OpenReport();
                    return true;
                }

                ShowConfirm(screen, DiagnosticsEntryRules.EnableTitle, Vtml(DiagnosticsEntryRules.EnableQuestion), DiagnosticsEntryRules.EnableConfirm, confirmed =>
                {
                    if (!confirmed) return;

                    if (ProfileStore.EnableDiagnostics())
                    {
                        BetterModsModSystem.Logger?.Notification("[BetterMods] Diagnostics recording switched on; it starts with the next game launch.");
                    }

                    // The tooltip says so from now on.
                    RebuildDeferred(screen);
                });
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] The Diagnostics button failed.");
                BetterModsModSystem.Logger?.Error(e);
            }

            return true;
        }

        /// <summary>
        /// BetterMods' own card's diagnostics on/off icon: flips <c>Diagnostics.Enabled</c> in <c>bettermods.json</c> and
        /// rebuilds on the next frame, so the icon, its tooltip and the Diagnostics button's tooltip show the new state. The
        /// recorder reads the setting once per launch, so this never starts or stops recording now (the texts say when it
        /// takes effect) and never touches recorded data. A card button, i.e. the row's mouse-up inside the composer's walk -
        /// hence the deferred rebuild. Never throws.
        /// </summary>
        private static void ToggleDiagnostics(GuiScreenMods screen)
        {
            try
            {
                bool enabled = ProfileStore.DiagnosticsConfig?.Enabled == true;
                bool next = DiagnosticsToggleRules.AfterClick(enabled);
                bool saved = ProfileStore.SetDiagnosticsEnabled(next);

                BetterModsModSystem.Logger?.Notification(DiagnosticsToggleRules.ToggleLog(next, DiagnosticsRecorder.Active, saved));
                screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] The diagnostics on/off toggle failed.");
                BetterModsModSystem.Logger?.Error(e);
            }

            RebuildDeferred(screen);
        }
    }
}
