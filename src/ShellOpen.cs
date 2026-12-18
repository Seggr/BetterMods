using System;
using System.Diagnostics;

namespace BetterMods
{
    /// <summary>
    /// Opens a URL, file or folder in the system's default handler: Windows the shell
    /// (<c>UseShellExecute</c>), Linux <c>xdg-open</c>, macOS <c>open</c>, the target as a single argument
    /// (no shell, no quoting).
    /// <para>
    /// Vintage Story 1.23.0-pre.4 made <c>NetUtil.OpenUrlInBrowser</c> an error-level <c>[Obsolete]</c> and
    /// routed it through <c>IXPlatformInterface.OpenWithDefaultWebBrowser</c>, which prefixes anything not
    /// starting with <c>http://</c>/<c>https://</c> with <c>https://</c> - a folder path no longer opens.
    /// This does what the game's own platform layer does underneath, with framework types only, so it
    /// compiles and behaves the same on every 1.23 prerelease.
    /// </para>
    /// </summary>
    internal static class ShellOpen
    {
        /// <summary>Starts the default handler for <paramref name="target"/>. Throws what <c>Process.Start</c> throws.</summary>
        public static void Open(string target)
        {
            ProcessStartInfo start;
            if (OperatingSystem.IsWindows())
            {
                start = new ProcessStartInfo(target) { UseShellExecute = true };
            }
            else
            {
                start = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { UseShellExecute = false };
                start.ArgumentList.Add(target);
            }

            using (Process.Start(start))
            {
            }
        }
    }
}
