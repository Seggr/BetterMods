using System;
using BetterMods.Localization;
using BetterMods.Profiles;

namespace BetterMods.Diagnostics
{
    /// <summary>Which glyph BetterMods' own card shows on its diagnostics toggle.</summary>
    public enum DiagnosticsToggleIcon
    {
        /// <summary>The pulse glyph: <c>Diagnostics.Enabled</c> is on.</summary>
        Plain,

        /// <summary>The pulse glyph, muted and crossed by a diagonal slash: <c>Diagnostics.Enabled</c> is off.</summary>
        Slashed
    }

    /// <summary>
    /// Pure, test-linkable: the diagnostics on/off toggle on BetterMods' own mod card (main-menu Mods screen only) -
    /// which card gets it, which icon it shows, what its tooltip says and what a click logs.
    /// <para>
    /// The toggle flips <c>Diagnostics.Enabled</c> in <c>bettermods.json</c>. The recorder reads that setting once per
    /// process (<c>DiagnosticsRecorder.Start</c>, from <c>PatchBootstrap</c>), so a click never starts or stops recording
    /// in the running game: it takes effect at the next game launch, and the texts say so. Switching it off never
    /// deletes recorded data.
    /// </para>
    /// </summary>
    public static class DiagnosticsToggleRules
    {
        /// <summary>The button's label: never drawn (the button is an icon), but named in logs, so English in every language.</summary>
        public const string ButtonLabel = "Diagnostics on/off";

        /// <summary>Only BetterMods' own card (mod id <c>bettermods</c>, any case) gets the toggle.</summary>
        public static bool ShowsToggle(string modId)
        {
            return !string.IsNullOrWhiteSpace(modId) && string.Equals(modId.Trim(), SharedModRule.ModId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The icon for the setting as it stands: plain when on, slashed when off.</summary>
        public static DiagnosticsToggleIcon IconFor(bool enabledInSettings)
        {
            return enabledInSettings ? DiagnosticsToggleIcon.Plain : DiagnosticsToggleIcon.Slashed;
        }

        /// <summary>What a click sets the setting to.</summary>
        public static bool AfterClick(bool enabledInSettings) => !enabledInSettings;

        /// <summary>
        /// The toggle's tooltip: the setting, what a click does, and - because the recorder only reads the setting
        /// at launch - whether this launch is recording and when a change takes effect.
        /// </summary>
        /// <param name="enabledInSettings"><c>Diagnostics.Enabled</c> in <c>bettermods.json</c> right now.</param>
        /// <param name="recordingNow">Whether this launch is recording (<c>DiagnosticsRecorder.Active</c>).</param>
        public static string Tooltip(bool enabledInSettings, bool recordingNow)
        {
            if (enabledInSettings)
            {
                return recordingNow
                    ? Tr.T("Diagnostics: on - recording this launch. Click to disable: recording stops from the next game launch. Recorded data is kept.")
                    : Tr.T("Diagnostics: on - recording starts with the next game launch. Click to disable.");
            }

            return recordingNow
                ? Tr.T("Diagnostics: off - this launch keeps recording until the game is closed, then it stops. Click to enable again.")
                : Tr.T("Diagnostics: off - click to enable. Recording starts with the next game launch.");
        }

        /// <summary>The log line after a click set the setting to <paramref name="nowEnabled"/> (<paramref name="saved"/>: written to disk).</summary>
        public static string ToggleLog(bool nowEnabled, bool recordingNow, bool saved)
        {
            string text;
            if (nowEnabled)
            {
                text = recordingNow
                    ? "[BetterMods] Diagnostics recording switched on again; this launch is still recording."
                    : "[BetterMods] Diagnostics recording switched on; it starts with the next game launch.";
            }
            else
            {
                text = recordingNow
                    ? "[BetterMods] Diagnostics recording switched off; this launch keeps recording until the game is closed. Recorded data is kept."
                    : "[BetterMods] Diagnostics recording switched off. Recorded data is kept.";
            }

            return saved ? text : text + " (Not saved to bettermods.json - the change lasts for this session only.)";
        }
    }
}
