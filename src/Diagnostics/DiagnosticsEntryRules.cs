using System.Globalization;

namespace BetterMods.Diagnostics
{
    /// <summary>What the main-menu Mods screen's "Diagnostics" button does when clicked.</summary>
    public enum DiagnosticsEntryAction
    {
        /// <summary>Refresh the data bundle and open the viewer in the browser.</summary>
        OpenReport,

        /// <summary>Recording is off and there is nothing to show: ask whether to switch it on (next launch).</summary>
        AskToEnable
    }

    /// <summary>Where diagnostics recording stands, for the button's tooltip.</summary>
    public enum DiagnosticsEntryState
    {
        /// <summary>Recording this launch.</summary>
        Recording,

        /// <summary>Switched on in the settings, starts with the next launch.</summary>
        NextLaunch,

        /// <summary>Off, but data (or the viewer) of earlier launches is there.</summary>
        OffWithData,

        /// <summary>Off and nothing recorded.</summary>
        Off
    }

    /// <summary>
    /// Pure, test-linkable: the main-menu Mods screen's Diagnostics button - which action a click takes and
    /// what its tooltip says. ASCII only (the game's toy font API does no glyph fallback).
    /// </summary>
    public static class DiagnosticsEntryRules
    {
        public const string ButtonLabel = "Diagnostics";

        public const string EnableTitle = "Diagnostics recording";

        public const string EnableQuestion = "Diagnostics recording is off. Turn it on? It starts with the next game launch.";

        public const string EnableConfirm = "Turn on";

        public static DiagnosticsEntryState State(bool recording, bool enabledInSettings, bool folderExists)
        {
            if (recording) return DiagnosticsEntryState.Recording;
            if (enabledInSettings) return DiagnosticsEntryState.NextLaunch;
            return folderExists ? DiagnosticsEntryState.OffWithData : DiagnosticsEntryState.Off;
        }

        /// <summary>Open the report whenever recording is on (now or from the next launch) or there is data; otherwise ask.</summary>
        public static DiagnosticsEntryAction ActionFor(DiagnosticsEntryState state)
        {
            return state == DiagnosticsEntryState.Off ? DiagnosticsEntryAction.AskToEnable : DiagnosticsEntryAction.OpenReport;
        }

        /// <summary>
        /// The tooltip: the state, what a click does, where the data lives (<paramref name="folder"/>; omitted when
        /// unknown) and the size cap (<paramref name="maxDiskMB"/>, the <c>MaxDiskMB</c> setting).
        /// </summary>
        public static string Tooltip(DiagnosticsEntryState state, string folder, int maxDiskMB)
        {
            string first;
            switch (state)
            {
                case DiagnosticsEntryState.Recording:
                    first = "Diagnostics recording is ON for this launch. Click to open the report in your browser.";
                    break;
                case DiagnosticsEntryState.NextLaunch:
                    first = "Diagnostics recording starts with the next game launch. Click to open the report of what is recorded so far.";
                    break;
                case DiagnosticsEntryState.OffWithData:
                    first = "Diagnostics recording is off. Click to open the report of earlier recordings.";
                    break;
                default:
                    first = "Diagnostics recording is off. Click to turn it on (it starts with the next game launch).";
                    break;
            }

            string text = first +
                          "\n\nThe report shows per-mod tick times, slow calls, errors, frame rates, world joins and the game log, " +
                          "to find what slows the game down or breaks it. Nothing leaves this computer.";

            if (!string.IsNullOrEmpty(folder)) text += "\n\nData folder: " + folder;

            text += "\nUp to " + maxDiskMB.ToString(CultureInfo.InvariantCulture) + " MB on disk, oldest first out " +
                    "(Diagnostics.MaxDiskMB in ModConfig\\bettermods.json, " +
                    DiagnosticsSettings.MinMaxDiskMB.ToString(CultureInfo.InvariantCulture) + " to " +
                    DiagnosticsSettings.MaxMaxDiskMB.ToString(CultureInfo.InvariantCulture) + ").";

            return text;
        }
    }
}
