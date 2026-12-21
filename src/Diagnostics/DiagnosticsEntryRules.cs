using System.Globalization;
using BetterMods.Localization;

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
    /// what its tooltip says.
    /// </summary>
    public static class DiagnosticsEntryRules
    {
        public static string ButtonLabel => Tr.T("Diagnostics"); // tr: button; opens the report of what was recorded

        public static string EnableTitle => Tr.T("Diagnostics recording"); // tr: window title

        public static string EnableQuestion => Tr.T("Diagnostics recording is off. Turn it on? It starts with the next game launch.");

        public static string EnableConfirm => Tr.T("Turn on"); // tr: button; answers "Turn it on?"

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
                    first = Tr.T("Diagnostics recording is ON for this launch. Click to open the report in your browser.");
                    break;
                case DiagnosticsEntryState.NextLaunch:
                    first = Tr.T("Diagnostics recording starts with the next game launch. Click to open the report of what is recorded so far.");
                    break;
                case DiagnosticsEntryState.OffWithData:
                    first = Tr.T("Diagnostics recording is off. Click to open the report of earlier recordings.");
                    break;
                default:
                    first = Tr.T("Diagnostics recording is off. Click to turn it on (it starts with the next game launch).");
                    break;
            }

            string text = first + "\n\n" +
                          Tr.T("The report shows per-mod tick times, slow calls, errors, frame rates, world joins and the game log, " +
                               "to find what slows the game down or breaks it. Nothing leaves this computer.");

            if (!string.IsNullOrEmpty(folder)) text += "\n\n" + Tr.T("Data folder: {0}", folder);

            // tr: "oldest first out": the oldest recordings are deleted first. Diagnostics.MaxDiskMB is a setting's name; {1} to {2} is its range.
            text += "\n" + Tr.T("Up to {0} MB on disk, oldest first out (Diagnostics.MaxDiskMB in ModConfig\\bettermods.json, {1} to {2}).",
                maxDiskMB.ToString(CultureInfo.InvariantCulture),
                DiagnosticsSettings.MinMaxDiskMB.ToString(CultureInfo.InvariantCulture),
                DiagnosticsSettings.MaxMaxDiskMB.ToString(CultureInfo.InvariantCulture));

            return text;
        }
    }
}
