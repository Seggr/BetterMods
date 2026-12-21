using BetterMods.Localization;
using BetterMods.Profiles;

namespace BetterMods.Updates
{
    /// <summary>What to do with an attempt to load a world.</summary>
    public enum WorldStartAnswer
    {
        /// <summary>Nothing to restart for, or it could not be told.</summary>
        Allow,

        /// <summary>Another BetterMods version was selected since the game started.</summary>
        Restart,

        /// <summary>This version was already selected, and different, when the game started, so a plain restart may change nothing.</summary>
        StartedDifferent,

        /// <summary>An install has to finish first. See <see cref="RestartGateRule.WithInstalls"/>.</summary>
        Wait
    }

    /// <summary>
    /// When a world may not be loaded because another BetterMods version is selected than the one
    /// running, when to say so unasked, and the words. Pure - no game types. One instance lives as
    /// long as the process.
    /// <para>
    /// It compares no versions: every <c>needsRestart</c> is <c>LoadedModVersions.NeedsRestart</c>'s
    /// answer, and null means it could not be asked (the selection or the settings are unreadable).
    /// A blank running version is unknown too, and so is a restart needed for a blank selection. A
    /// null selection that needs no restart means BetterMods would not load at all. Nothing unknown
    /// blocks, or changes anything here. Where two selections are compared, it is with
    /// <c>NeedsRestart</c>'s own test, <see cref="ResidentVersionTable.SameVersion"/>.
    /// </para>
    /// </summary>
    public sealed class RestartGateRule
    {
        public static string Title => Tr.T("Restart the game");
        public static string QuitLabel => Tr.T("Quit game"); // tr: button
        public static string BackLabel => Tr.T("Back"); // tr: button

        public static string WaitTitle => Tr.T("Please wait");

        /// <summary>The version that was selected, and different, when the process started; otherwise null.</summary>
        private string startSelected;

        /// <summary>The selection the player was last told about, or null when there is none to tell.</summary>
        private string announced;

        /// <summary>Whether the state at the start is settled, by <see cref="RecordStart"/> or <see cref="LockStart"/>.</summary>
        public bool StartRecorded { get; private set; }

        /// <summary>
        /// The state before BetterMods changed anything. The first KNOWN one counts and holds for the
        /// whole process. A difference found here is no change the player made, so it is never
        /// announced unasked.
        /// </summary>
        public void RecordStart(string running, string selected, bool? needsRestart)
        {
            if (StartRecorded || IsUnknown(running, selected, needsRestart)) return;

            StartRecorded = true;
            if (needsRestart == true) startSelected = selected;
        }

        /// <summary>
        /// What is selected now may no longer be what was selected at the start. If that is not
        /// recorded yet it never will be, and counts as no difference.
        /// </summary>
        public void LockStart()
        {
            StartRecorded = true;
        }

        public WorldStartAnswer Decide(string running, string selected, bool? needsRestart)
        {
            if (IsUnknown(running, selected, needsRestart) || needsRestart == false) return WorldStartAnswer.Allow;

            return ResidentVersionTable.SameVersion(startSelected, selected) ? WorldStartAnswer.StartedDifferent : WorldStartAnswer.Restart;
        }

        /// <summary>
        /// <paramref name="answer"/> with the running installs taken into account. One that brings in
        /// BetterMods (<paramref name="installingSelf"/>) is always waited for. When a restart is
        /// needed, so is any other, because the popup's Quit would cut it off.
        /// </summary>
        public static WorldStartAnswer WithInstalls(WorldStartAnswer answer, bool installingSelf, bool installing)
        {
            return installingSelf || (installing && answer != WorldStartAnswer.Allow) ? WorldStartAnswer.Wait : answer;
        }

        /// <summary>
        /// Whether the player should be told now, unasked: once per change. Selecting the running
        /// version again, or turning BetterMods off, ends the change, so the next one is told again.
        /// The version selected at the start is never told, but going to it is a change like any
        /// other, so one away from it is told. An unknown state neither tells nor forgets anything.
        /// </summary>
        public bool AnnounceDue(string running, string selected, bool? needsRestart)
        {
            if (IsUnknown(running, selected, needsRestart)) return false;

            if (needsRestart == false)
            {
                announced = null;
                return false;
            }

            if (ResidentVersionTable.SameVersion(startSelected, selected)) announced = selected;

            return !ResidentVersionTable.SameVersion(announced, selected);
        }

        /// <summary>The player has been told about <paramref name="selected"/>, unasked or because a world was blocked.</summary>
        public void Announced(string selected)
        {
            announced = selected;
        }

        /// <summary>
        /// The popup's body, as VTML. <paramref name="selectedListed"/> is false when the game's mod
        /// list does not show the selected copy yet, and then the way back needs Reload Mods first.
        /// </summary>
        public static string PopupText(WorldStartAnswer answer, string running, string selected, bool selectedListed)
        {
            string from = Vtml(running);
            string to = Vtml(selected);

            string text = answer == WorldStartAnswer.StartedDifferent
                ? Tr.T("BetterMods {0} is running, but {1} is selected, and they already differed when the game started. "
                       + "Restarting on its own may not fix this.", from, to) + "\n\n"
                  + Tr.T("Either choose {0} in Mods, or quit, start the game WITHOUT the BetterMods shortcut (or its launch command), "
                         + "load a world once, quit, then use the shortcut again. The second way may not work in every case.", from)
                : Tr.T("BetterMods changed from {0} to {1}. Restart the game before loading a world. "
                       + "Quit, then start it again the way you usually do (use the BetterMods shortcut if you have one).", from, to);

            return selectedListed
                ? text
                : text + "\n\n" + Tr.T("{0} is not in the mod list yet. To go back to {1}, press Reload Mods on the Mods screen first.", to, from); // tr: BetterMods versions
        }

        /// <summary>The chat line, as VTML, when something was blocked while a world is running.</summary>
        public static string InWorldText(string running, string selected)
        {
            return "[BetterMods] " + Tr.T("{0} is running, but {1} is selected, so no world can be loaded or rejoined now. " // tr: BetterMods versions
                                          + "When you are ready, leave this world; the main menu says what to do.", Vtml(running), Vtml(selected));
        }

        /// <summary>
        /// The popup's body for <see cref="WorldStartAnswer.Wait"/>. It has to fit an update, a rollback,
        /// any other mod's install and a dependency lookup. <paramref name="restartNeeded"/> is how
        /// things are now, and may have changed by the end of the wait.
        /// </summary>
        public static string WaitText(bool restartNeeded)
        {
            string wait = Tr.T("BetterMods is still working on a mod change. Wait for it to finish, then try again.");

            return restartNeeded ? wait + " " + Tr.T("The game may need a restart after that.") : wait;
        }

        /// <summary>
        /// The chat line for <see cref="WorldStartAnswer.Wait"/> when no restart is needed yet. A lookup or
        /// download ends by itself, but a downloaded BetterMods is only installed at the menu.
        /// </summary>
        public static string InWorldWaitText =>
            "[BetterMods] " + Tr.T("Still working on a mod change. Wait for it to finish before joining a world. It may not finish until you leave this world.");

        private static bool IsUnknown(string running, string selected, bool? needsRestart)
        {
            return needsRestart == null || string.IsNullOrWhiteSpace(running)
                   || (needsRestart == true && string.IsNullOrWhiteSpace(selected));
        }

        private static string Vtml(string version)
        {
            return ModUpdateRules.DisplayLine(version, 40).Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
