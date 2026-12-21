using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using BetterMods.Localization;
using BetterMods.Profiles;
using Microsoft.VisualBasic.FileIO;
using Vintagestory.Client;

namespace BetterMods.Updates
{
    /// <summary>What happened to one copy "Purge unused versions" tried to remove.</summary>
    public enum PurgeOutcome
    {
        /// <summary>Sent to the Recycle Bin, or deleted for good when that was asked for.</summary>
        Removed,

        /// <summary>Already gone when its turn came.</summary>
        Missing,

        /// <summary>A file in it is open (a loaded dll is locked on Windows). Nothing was forced; a restart frees it.</summary>
        InUse,

        /// <summary>The Recycle Bin could not be used on this system. Nothing was deleted; the caller may ask about a permanent delete.</summary>
        RecycleUnavailable,

        /// <summary>Anything else (no permission, read-only, an I/O error). Logged.</summary>
        Failed
    }

    /// <summary>One copy's outcome.</summary>
    public sealed class PurgeResult
    {
        public PurgeCopy Copy;
        public PurgeOutcome Outcome;
        public TrMessage Error;
    }

    /// <summary>
    /// The deleting half of "Purge unused versions" (<see cref="VersionPurgeRules"/> decides what goes).
    /// On Windows a copy goes to the Recycle Bin (<c>Microsoft.VisualBasic.FileIO.FileSystem</c>, part
    /// of the base .NET runtime); elsewhere it is deleted for good, which the confirm text says first.
    /// <para>
    /// Never forces anything: every file of a copy is first opened for exclusive write, and a copy with
    /// a file some process holds open - a loaded mod dll is locked on Windows (NOTES, "Startup hook
    /// distribution") - is left alone and reported as in use. Runs off the main thread; the result is
    /// handed back on it. Never throws.
    /// </para>
    /// </summary>
    public static class ModFilePurger
    {
        /// <summary>Most files of one folder mod checked for an open handle before it is removed.</summary>
        private const int MaxFilesChecked = 5000;

        private static int running;

        /// <summary>A purge is under way.</summary>
        public static bool IsRunning => Volatile.Read(ref running) != 0;

        /// <summary>Removed copies go to the Recycle Bin here (Windows); elsewhere they are deleted for good.</summary>
        public static bool UsesRecycleBin => OperatingSystem.IsWindows();

        /// <summary>
        /// Removes <paramref name="copies"/> in the background - to the Recycle Bin where there is one,
        /// for good when <paramref name="permanent"/> or off Windows - and calls <paramref name="done"/>
        /// on the main thread with one result per copy. False, with nothing done, while another purge
        /// runs or when there is nothing to remove. Every line also goes to <paramref name="log"/> (in use
        /// and Recycle Bin trouble as warnings, a copy that could not be removed as an error), so the log
        /// window can show this run's lines.
        /// </summary>
        public static bool Start(IReadOnlyList<PurgeCopy> copies, bool permanent, Action<List<PurgeResult>> done, OperationLog log = null)
        {
            if (copies == null || copies.Count == 0) return false;
            if (Interlocked.CompareExchange(ref running, 1, 0) != 0) return false;

            log ??= OperationLog.None;
            List<PurgeCopy> work = new List<PurgeCopy>(copies);
            bool recycle = !permanent && UsesRecycleBin;

            try
            {
                Task.Run(() =>
                {
                    List<PurgeResult> results = new List<PurgeResult>();
                    try
                    {
                        foreach (PurgeCopy copy in work) results.Add(PurgeOne(copy, recycle, log));
                    }
                    catch (Exception e)
                    {
                        log.Error(Tr.Both(() => "[BetterMods] " + Tr.T("Purging mod files failed.")), e);
                    }

                    Finish(results, done, log);
                });
                return true;
            }
            catch (Exception e)
            {
                Interlocked.Exchange(ref running, 0);
                log.Error(Tr.Both(() => "[BetterMods] " + Tr.T("Could not start purging mod files.")), e);
                return false;
            }
        }

        private static void Finish(List<PurgeResult> results, Action<List<PurgeResult>> done, OperationLog log)
        {
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                Interlocked.Exchange(ref running, 0);
                try
                {
                    done?.Invoke(results);
                }
                catch (Exception e)
                {
                    log.Error(Tr.Both(() => "[BetterMods] " + Tr.T("Reporting a purge failed.")), e);
                }
            });
        }

        private static PurgeResult PurgeOne(PurgeCopy copy, bool recycle, OperationLog log)
        {
            PurgeResult result = new PurgeResult { Copy = copy, Outcome = PurgeOutcome.Failed };
            string path = copy?.Path;

            try
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    result.Error = Tr.Both(() => Tr.T("no path")); // tr: a file cannot be deleted: its path is missing
                    return result;
                }

                bool isFile = File.Exists(path);
                bool isFolder = !isFile && Directory.Exists(path);
                if (!isFile && !isFolder)
                {
                    result.Outcome = PurgeOutcome.Missing;
                    return result;
                }

                string busy = isFile ? OpenElsewhere(path) : FirstOpenFile(path);
                if (busy != null)
                {
                    result.Outcome = PurgeOutcome.InUse;
                    result.Error = TrMessage.Raw(busy);
                    log.Warning(Tr.Both(() => "[BetterMods] " + Tr.T("Not purging '{0}': {1} is in use. Restart the game and try again.", path, busy))); // tr: two files
                    return result;
                }

                if (recycle)
                {
                    try
                    {
                        Recycle(path, isFile);
                    }
                    catch (Exception e) when (e is PlatformNotSupportedException || e is DllNotFoundException || e is EntryPointNotFoundException || e is TypeLoadException || e is FileNotFoundException missing && (missing.FileName ?? "").Contains("Microsoft.VisualBasic", StringComparison.OrdinalIgnoreCase))
                    {
                        result.Outcome = PurgeOutcome.RecycleUnavailable;
                        result.Error = TrMessage.Raw(e.Message);
                        log.Warning(Tr.Both(() => "[BetterMods] " + Tr.T("The Recycle Bin is not available ({0}); '{1}' was not deleted.", e.GetType().Name + ": " + e.Message, path)));
                        return result;
                    }
                }
                else if (isFile)
                {
                    File.Delete(path);
                }
                else
                {
                    Directory.Delete(path, recursive: true);
                }

                result.Outcome = File.Exists(path) || Directory.Exists(path) ? PurgeOutcome.Failed : PurgeOutcome.Removed;
                if (result.Outcome == PurgeOutcome.Failed) result.Error = Tr.Both(() => Tr.T("it is still there")); // tr: a file cannot be deleted
                else log.Info(Tr.Both(() => "[BetterMods] " + (recycle ? Tr.T("Purged '{0}' to the Recycle Bin.", path) : Tr.T("Purged '{0}' (deleted).", path))));
            }
            catch (OperationCanceledException e)
            {
                result.Error = Tr.Both(() => Tr.T("cancelled: {0}", e.Message));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException)
            {
                // The shell's message for a locked file can be misleading ("The specified path is
                // invalid." for a mapped dll), so say what happened, not why.
                result.Error = TrMessage.Raw(e.Message);
            }
            catch (Exception e)
            {
                result.Error = TrMessage.Raw(e.Message);
            }

            if (result.Outcome == PurgeOutcome.Failed)
            {
                log.Error(Tr.Both(() => "[BetterMods] " + Tr.T("Could not purge '{0}': {1}", path, result.Error)));
            }

            return result;
        }

        /// <summary>
        /// Sends a file or folder to the Recycle Bin. On its own (not inlined), so a runtime without
        /// <c>Microsoft.VisualBasic.FileIO</c> fails here, inside the caller's catch, rather than when
        /// the caller is compiled. Verified on Windows / .NET 10: no shell dialog for a locked file,
        /// it throws <see cref="IOException"/> instead.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Recycle(string path, bool isFile)
        {
            if (isFile) FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            else FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        }

        /// <summary>
        /// Why <paramref name="file"/> cannot be removed without forcing it, or null when it can: it is
        /// opened here for exclusive write, which fails while any process has it open - including a
        /// loaded (mapped) dll, which a plain exclusive read does NOT detect. A read-only file is not
        /// "in use"; the delete itself reports it.
        /// </summary>
        private static string OpenElsewhere(string file)
        {
            try
            {
                if ((File.GetAttributes(file) & FileAttributes.ReadOnly) != 0) return null;

                using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                }

                return null;
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
            catch (IOException)
            {
                return Path.GetFileName(file);
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary><see cref="OpenElsewhere"/> for every file of a folder mod (the first <see cref="MaxFilesChecked"/>).</summary>
        private static string FirstOpenFile(string folder)
        {
            int checkedFiles = 0;
            foreach (string file in Directory.EnumerateFiles(folder, "*", System.IO.SearchOption.AllDirectories))
            {
                if (++checkedFiles > MaxFilesChecked) break;

                string busy = OpenElsewhere(file);
                if (busy != null) return busy;
            }

            return null;
        }
    }
}
