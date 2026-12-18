using System;
using System.Diagnostics;
using System.IO;
using BetterMods.Profiles;

namespace BetterMods.Diagnostics
{
    /// <summary>
    /// Game edge: the offline HTML viewer of the diagnostics files ("Open report" in the Mod Performance window,
    /// "Diagnostics" on the main-menu Mods screen). The viewer (<c>src\Diagnostics\Viewer\diagnostics-viewer.html</c>,
    /// built from <c>docs\DIAGNOSTICS-FORMAT.md</c>) is one self-contained page embedded in <c>BetterMods.dll</c>;
    /// <see cref="EnsureViewer"/> writes it to <c>&lt;Diagnostics&gt;\diagnostics-viewer.html</c> (only when the
    /// bytes differ) - at every recording launch and before every open. A <c>file://</c> page cannot read its
    /// neighbours, so the data comes as <c>diagnostics-data.js</c> next to it (<see cref="DiagnosticsBundle"/>),
    /// which the page loads with a plain script tag; picking or dropping the folder still works.
    /// <see cref="OpenReport"/> refreshes that bundle on a background thread and opens the browser once it is
    /// written. Never throws.
    /// </summary>
    public static class DiagnosticsReport
    {
        /// <summary>Logical name of the embedded viewer (BetterMods.csproj).</summary>
        public const string ResourceName = "BetterMods.Diagnostics.diagnostics-viewer.html";

        /// <summary>Where the viewer is written: <c>ModConfig\BetterMods\Diagnostics\diagnostics-viewer.html</c>, or null when unknown.</summary>
        public static string ViewerPath
        {
            get
            {
                string root = DiagnosticsRecorder.RootDirectory;
                return root == null ? null : Path.Combine(root, DiagnosticsFormat.ViewerFileName);
            }
        }

        /// <summary>
        /// True when there is something to report on: recording is on (this launch or by the setting, for
        /// the next one) or the Diagnostics folder exists from earlier launches. Never throws.
        /// </summary>
        public static bool IsAvailable
        {
            get
            {
                try
                {
                    if (DiagnosticsRecorder.Active) return true;
                    if (ProfileStore.DiagnosticsConfig?.Enabled == true) return true;

                    string root = DiagnosticsRecorder.RootDirectory;
                    return root != null && Directory.Exists(root);
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// The Diagnostics folder exists (data or the viewer from an earlier launch). Never throws.
        /// </summary>
        public static bool FolderExists
        {
            get
            {
                try
                {
                    string root = DiagnosticsRecorder.RootDirectory;
                    return root != null && Directory.Exists(root);
                }
                catch (Exception)
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// Writes the viewer next to the data when it is missing or differs from the embedded copy. Any thread
        /// (the recorder calls it from its writer thread at every recording launch). False (logged) when it
        /// could not. Never throws.
        /// </summary>
        public static bool EnsureViewer()
        {
            string path = null;

            try
            {
                path = ViewerPath;
                if (path == null)
                {
                    Warn("[BetterMods] Diagnostics: cannot write the report viewer, the Diagnostics folder is unknown.");
                    return false;
                }

                byte[] viewer = ReadEmbeddedViewer();
                if (viewer == null)
                {
                    Warn("[BetterMods] Diagnostics: the report viewer is missing from BetterMods.dll (" + ResourceName + ").");
                    return false;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path));
                if (!SameBytes(path, viewer)) WriteAtomically(path, viewer);
                return true;
            }
            catch (Exception e)
            {
                Warn("[BetterMods] Diagnostics: could not write the report viewer '" + (path ?? "no path") + "': " + e.GetType().Name + ": " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// Writes the viewer (when it differs), refreshes the data bundle on a background thread and opens the
        /// viewer in the default browser once the bundle is written (also when the bundle failed - the page can
        /// still read a picked folder). False (logged) when the viewer could not be written; the browser is then
        /// not opened. Never blocks on the bundle, never throws.
        /// </summary>
        public static bool OpenReport()
        {
            if (!EnsureViewer()) return false;

            string path = ViewerPath;
            DiagnosticsRecorder.RequestBundle(() => OpenInBrowserSafe(path));
            return true;
        }

        private static void OpenInBrowserSafe(string path)
        {
            try
            {
                OpenInBrowser(path);
            }
            catch (Exception e)
            {
                Warn("[BetterMods] Diagnostics: could not open the report '" + (path ?? "no path") + "' in the browser: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static byte[] ReadEmbeddedViewer()
        {
            using Stream stream = typeof(DiagnosticsReport).Assembly.GetManifestResourceStream(ResourceName);
            if (stream == null) return null;

            using MemoryStream copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }

        private static bool SameBytes(string path, byte[] bytes)
        {
            try
            {
                FileInfo info = new FileInfo(path);
                if (!info.Exists || info.Length != bytes.Length) return false;

                return File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Via a .tmp and a move, so an open browser tab never reads half a page.</summary>
        private static void WriteAtomically(string path, byte[] bytes)
        {
            string tmp = path + DiagnosticsFileNames.TempSuffix;
            try
            {
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, path, overwrite: true);
            }
            catch (Exception)
            {
                try
                {
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
                catch (Exception)
                {
                    // Leftover .tmp: harmless, the next write replaces it.
                }

                throw;
            }
        }

        /// <summary>
        /// Windows: the shell's default app for .html (<c>UseShellExecute</c>). Linux <c>xdg-open</c>, macOS
        /// <c>open</c>, the path as a single argument (no shell, no quoting).
        /// </summary>
        private static void OpenInBrowser(string path)
        {
            ProcessStartInfo start;
            if (OperatingSystem.IsWindows())
            {
                start = new ProcessStartInfo(path) { UseShellExecute = true };
            }
            else
            {
                start = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { UseShellExecute = false };
                start.ArgumentList.Add(path);
            }

            using (Process.Start(start))
            {
            }
        }

        private static void Warn(string message)
        {
            try
            {
                DiagnosticsRecorder.Warn(message);
            }
            catch (Exception)
            {
                // Never throws.
            }
        }
    }
}
