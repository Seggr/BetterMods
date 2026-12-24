using System;
using System.IO;
using System.Reflection;
using BetterMods.Localization;
using BetterMods.Profiles;
using Vintagestory.API.Client;
using Vintagestory.Common;

namespace BetterMods.Startup
{
    /// <summary>
    /// The "Add Shortcut" button on BetterMods' own mod card, on both surfaces: whether it is enabled,
    /// what its tooltip says, what a click does, and the one-line hint for players who have not set
    /// the startup hook up.
    /// <para>
    /// The rule is purely "our shortcut exists on the desktop -> disabled, else enabled" (Windows),
    /// whether or not this process was hook-launched. On Linux/macOS there is no shortcut: the button is
    /// shown disabled and its tooltip carries the exact launch command, which is also logged once.
    /// </para>
    /// <para>
    /// Also "Copy Steam launch options", for starting the game from a non-Steam game entry
    /// (<see cref="CopySteamOptions"/>). Windows only: it hands out the shortcut's cmd.exe arguments.
    /// </para>
    /// </summary>
    public static class StartupOffer
    {
        // tr: button on the BetterMods card, cut at 160 px and dropped when the row is full; max 20
        public static string ButtonLabel => Tr.T("Add Shortcut");

        public static string SteamButtonLabel => Tr.T("Copy Steam launch options"); // tr: menu entry on the BetterMods row; launch options are Steam's: use the words Steam uses in your language

        // tr: the same as "Copy Steam launch options", as a button on the BetterMods card, cut at 160 px and dropped when the row is full; max 22
        public static string SteamCardLabel => Tr.T("Copy Steam options");

        /// <summary>The in-game dialog's lowest-priority notice; shown only while it is true and useful (<see cref="ShowHint"/>).</summary>
        public static string HintWindows => Tr.T("Use Add Shortcut on the BetterMods card to have profiles on the main menu from startup."); // tr: one line in a dialog, a second one overlaps the buttons; Add Shortcut is the button's name; max 100

        public static string HintOther => Tr.T("Hover the BetterMods card for how to have profiles on the main menu from startup."); // tr: one line in a dialog, a second one overlaps the buttons; max 100

        private const string HookAssemblyName = "BetterModsHook";

        private static bool? hookLaunched;
        private static bool commandLogged;
        private static TrMessage lastFailure;

        /// <summary>From the last <see cref="Refresh"/>: our shortcut is on the desktop.</summary>
        public static bool ShortcutExists { get; private set; }

        /// <summary>From the last <see cref="Refresh"/>: where it was found, or null.</summary>
        public static string ShortcutFound { get; private set; }

        /// <summary>The last click's failure, for the surfaces' notice slots; null after a success.</summary>
        public static string LastError => lastFailure == null ? null : Updates.ModUpdateRules.DisplayLine(lastFailure.Local, 160);

        /// <summary>The last click succeeded (the in-game dialog says so once).</summary>
        public static bool LastSucceeded { get; private set; }

        /// <summary>
        /// True when this process was started with BetterMods' startup hook.
        /// <para>
        /// Detected by the hook ASSEMBLY being loaded, not by a flag the hook sets on its way into
        /// <c>PatchBootstrap.ApplyPatches</c>, and not by reading <c>DOTNET_STARTUP_HOOKS</c>. The .NET
        /// host loads every startup hook into the default context before <c>Main</c>; nothing else ever
        /// loads <c>BetterModsHook</c> - BetterMods only copies its embedded bytes to disk, it never
        /// loads them. So the assembly being present is proof the hook ran in this process, whatever
        /// path it was given. The flag would be false on a hook launch that found no BetterMods.dll to
        /// load (a zip install's first launch, before the game has unpacked it) - the player already
        /// launches through the hook there and must not be nagged. The variable would be fooled by a
        /// differently named hook file and says nothing about whether it actually loaded.
        /// </para>
        /// </summary>
        public static bool HookLaunched
        {
            get
            {
                if (hookLaunched.HasValue) return hookLaunched.Value;

                bool found = false;
                try
                {
                    foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (string.Equals(assembly.GetName().Name, HookAssemblyName, StringComparison.OrdinalIgnoreCase))
                        {
                            found = true;
                            break;
                        }
                    }
                }
                catch (Exception)
                {
                    // Unknown counts as "not launched through it": the worst case is one hint line.
                }

                hookLaunched = found;
                return found;
            }
        }

        /// <summary>True for BetterMods' own row - the only card that gets the button.</summary>
        public static bool IsOwnMod(ModContainer mod)
        {
            return string.Equals(mod?.Info?.ModID, BetterModsModSystem.ModId, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Re-reads the desktop. Called once per card rebuild (from dressing BetterMods' row), never per
        /// frame - the surfaces read <see cref="ShortcutExists"/> afterwards. Never throws.
        /// </summary>
        public static void Refresh()
        {
            if (!DesktopShortcut.IsSupported)
            {
                ShortcutExists = false;
                ShortcutFound = null;
                LogCommandOnce();
                return;
            }

            ShortcutExists = DesktopShortcut.Exists(HookPathOrNull(), out string found);
            ShortcutFound = found;
        }

        /// <summary>The button is live: Windows, and no shortcut of ours on the desktop yet.</summary>
        public static bool CanAdd => DesktopShortcut.IsSupported && !ShortcutExists;

        /// <summary>
        /// "Copy Steam launch options" is offered: Windows, whether or not the desktop shortcut exists.
        /// Elsewhere Steam would have to start a script (README, "Starting from Steam").
        /// </summary>
        public static bool CanCopySteamOptions => DesktopShortcut.IsSupported;

        /// <summary>
        /// The one-line hint is worth showing: not hook-launched, and (on Windows) no shortcut yet.
        /// Every surface ranks it below all of its own notices.
        /// </summary>
        public static bool ShowHint => !HookLaunched && !ShortcutExists;

        public static string Hint => DesktopShortcut.IsSupported ? HintWindows : HintOther;

        /// <summary>
        /// The button's tooltip paragraph, in VTML (already escaped). Says what a click does, or why the
        /// button is disabled.
        /// </summary>
        public static string TooltipLine()
        {
            string why = Tr.T("Without the startup hook BetterMods only runs once a world has loaded, so a fresh launch shows the vanilla mods screen.");

            if (!DesktopShortcut.IsSupported)
            {
                string command = DesktopShortcut.ShellCommand(HookPathOrNull());
                return Dim(why) + "\n" + (command == null
                    ? Tr.T("Launch the game with DOTNET_STARTUP_HOOKS set to {0}.", Escape(HookPathOrNull() ?? Tr.T("BetterModsHook.dll in ModConfig/BetterMods")))
                    : Tr.T("To have profiles on the main menu from startup, launch the game from a shell with (the client log has it to copy):") + "\n" + Escape(command));
            }

            string line;
            if (!ShortcutExists)
            {
                // tr: Add Shortcut is the button's name; {0} is the shortcut's
                line = Tr.T("Add Shortcut puts \"{0}\" on your desktop. Starting the game from it loads BetterMods at startup, so the profiles are on the main-menu mods screen from the first screen.", DesktopShortcut.ShortcutName);
            }
            else if (ShortcutFound != null)
            {
                line = Tr.T("Desktop shortcut already exists: {0}. Start the game from it to have profiles on the main menu from startup.", Escape(Path.GetFileNameWithoutExtension(ShortcutFound)));
            }
            else
            {
                line = Tr.T("Desktop shortcut already exists. Start the game from it to have profiles on the main menu from startup.");
            }

            if (LastError != null) line += "\n<font color=\"#ff8080\">" + Tr.T("Last attempt failed: {0}", Escape(LastError)) + "</font>";

            return Dim(why) + "\n" + line + "\n" + SteamTooltipLine();
        }

        /// <summary>The Steam steps, in VTML. The path is this Windows' own cmd.exe.</summary>
        private static string SteamTooltipLine()
        {
            // tr: Target, Start In and Launch Options are fields in Steam's window for a non-Steam game: use the words Steam uses in your language; {0} is a file path
            return Tr.T("To start the game from Steam: add Vintagestory.exe as a non-Steam game, open its Properties and set Target to {0}. Leave Start In on the game folder. Then use Copy Steam launch options and paste into Launch Options. The README has every step.",
                Escape(Path.Combine(Environment.SystemDirectory, "cmd.exe")));
        }

        /// <summary>
        /// The click. Installs or updates the hook file, then writes the shortcut. Records the result in
        /// <see cref="LastError"/> / <see cref="LastSucceeded"/> and refreshes <see cref="ShortcutExists"/>
        /// - the caller rebuilds (deferred) so the button turns disabled. Never throws.
        /// </summary>
        public static void AddShortcut()
        {
            LastSucceeded = false;

            try
            {
                if (!CanAdd) return;

                HookInstallOutcome outcome = StartupHookInstaller.Ensure(out TrMessage installError);
                if (outcome == HookInstallOutcome.Failed)
                {
                    Fail(Tr.Both(() => Tr.T("could not install the startup hook: {0}", installError)));
                    return;
                }

                string hookPath = StartupHookInstaller.HookPath;
                if (!DesktopShortcut.TryCreate(hookPath, out string created, out TrMessage error))
                {
                    Fail(error);
                    return;
                }

                lastFailure = null;
                LastSucceeded = true;
                StartupLog.Notification("[BetterMods] Created the desktop shortcut '" + created + "' (startup hook '" + hookPath + "').");
            }
            catch (Exception e)
            {
                Fail(TrMessage.Raw(e.Message));
            }
            finally
            {
                Refresh();
            }
        }

        /// <summary>
        /// The click on "Copy Steam launch options". Installs or updates the hook file, then puts the
        /// arguments the desktop shortcut would run (<see cref="DesktopShortcut.CmdArguments"/>) on the
        /// clipboard. True when they are there. <paramref name="headline"/> is the one line to show either
        /// way; <paramref name="reason"/> is why it failed, uncut (null after a success), and
        /// <see cref="SteamFailureText"/> puts the two in one text. The result is only returned, never kept:
        /// <see cref="LastError"/> and <see cref="LastSucceeded"/> are Add Shortcut's.
        /// <paramref name="capi"/> in a world, null in the main menu. Never throws.
        /// </summary>
        public static bool CopySteamOptions(ICoreClientAPI capi, out string headline, out string reason)
        {
            TrMessage error;
            reason = null;

            try
            {
                if (TryCopySteamOptions(capi, out error))
                {
                    // tr: one line in a dialog, a second one overlaps the buttons; Target and Launch Options are fields in Steam: use the words Steam uses in your language; max 100
                    headline = Tr.T("Copied. In Steam: set Target to cmd.exe, paste into Launch Options. All steps: BetterMods README.");
                    return true;
                }
            }
            catch (Exception e)
            {
                error = TrMessage.Raw(e.Message);
            }

            if (string.IsNullOrWhiteSpace(error?.English)) error = Tr.Both(() => Tr.T("unknown error"));
            StartupLog.Warning("[BetterMods] Copy Steam launch options failed: " + error.English);
            headline = Tr.T("Could not copy the Steam launch options");
            reason = error.Local;
            return false;
        }

        /// <summary>A failed <see cref="CopySteamOptions"/> with its reason, for where both go in one text.</summary>
        public static string SteamFailureText(string reason) => Tr.T("Could not copy the Steam launch options: {0}", reason); // tr: {0} is the reason

        private static bool TryCopySteamOptions(ICoreClientAPI capi, out TrMessage error)
        {
            if (StartupHookInstaller.Ensure(out TrMessage installError) == HookInstallOutcome.Failed)
            {
                error = Tr.Both(() => Tr.T("could not install the startup hook: {0}", installError));
                return false;
            }

            string gameExe = DesktopShortcut.GameExecutable();
            if (gameExe == null)
            {
                error = Tr.Both(() => Tr.T("could not find Vintagestory.exe"));
                return false;
            }

            string arguments = DesktopShortcut.CmdArguments(StartupHookInstaller.HookPath, gameExe, DesktopShortcut.DataPathArgument(), out error);
            if (arguments == null) return false;

            if (!ProfileExports.TrySetClipboard(arguments, capi))
            {
                error = Tr.Both(() => Tr.T("the clipboard could not be set"));
                return false;
            }

            StartupLog.Notification("[BetterMods] Copied the Steam launch options: " + arguments);
            return true;
        }

        private static void Fail(TrMessage reason)
        {
            lastFailure = string.IsNullOrWhiteSpace(reason?.English) ? Tr.Both(() => Tr.T("unknown error")) : reason;
            StartupLog.Warning("[BetterMods] Add Shortcut failed: " + reason?.English);
        }

        /// <summary>Linux/macOS: the command goes in the log once, where it can be copied (a tooltip cannot).</summary>
        private static void LogCommandOnce()
        {
            if (commandLogged || HookLaunched) return;
            commandLogged = true;

            string command = DesktopShortcut.ShellCommand(HookPathOrNull());
            if (command == null) return;

            StartupLog.Notification(
                "[BetterMods] To have profiles on the main menu from startup, launch the game with: " + command);
        }

        private static string HookPathOrNull()
        {
            try
            {
                return StartupHookInstaller.HookPath;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string Dim(string vtml) => "<font opacity=\"0.6\">" + vtml + "</font>";

        private static string Escape(string text)
        {
            return string.IsNullOrEmpty(text) ? "" : text.Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
