using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using BetterMods.Hook;
using BetterMods.Profiles;
using BetterMods.Updates;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.ModDb;

namespace BetterMods.Startup
{
    /// <summary>
    /// Early load for third-party mods: on a hooked launch, right after BetterMods' own patches, runs
    /// the <c>earlyLoad</c> entry point of every mod that declares one in its <c>modinfo.json</c> and
    /// passes <see cref="EarlyLoadRules.Plan"/> - so that mod's main-menu patches are in place on the
    /// first menu of a cold launch, exactly like BetterMods' own. See <c>docs\EARLY-LOAD.md</c>.
    /// <para>
    /// <b>Only on the hook path.</b> <see cref="RunFromStartupHook"/> is called by BetterModsHook alone
    /// (by reflection, on the game's main thread, before the mod list is even read). It is never
    /// called from <c>StartClientSide</c>: by world load the game loads those mods itself, and its
    /// loader is the one that must decide. It also refuses to run when the hook is not loaded, once a
    /// world is up, and more than once.
    /// </para>
    /// <para>
    /// <b>Same path or nothing.</b> The dll is loaded with <c>Assembly.UnsafeLoadFrom</c> - what
    /// <c>ModAssemblyLoader.LoadFrom</c> does - from the path the game will itself load at world load:
    /// the folder mod's root, or for a zip the game's own unpack-cache folder, unpacked (if needed) by
    /// the same <c>HookZipUnpacker</c> that does it for BetterMods. The game's later load of that path
    /// returns the same assembly; any other path would be <c>ModError.ChangedVersion</c>.
    /// </para>
    /// <para>
    /// <b>Afterwards.</b> Each success is recorded here (<see cref="WasEarlyLoaded"/>), published as
    /// <c>AppContext</c> data <c>BetterMods.EarlyLoaded.&lt;modid&gt;</c> = <c>true</c>, and its version
    /// recorded as resident in <see cref="LoadedModVersions"/>, which alone decides the restart notice:
    /// a version swap always needs one; switching the mod off needs one unless its <c>earlyUnload</c>
    /// ran (<see cref="Sync"/>). Another mod's <c>UnpatchAll(null)</c> removing these mods' patches is
    /// not repaired here (v1): their own <c>StartClientSide</c> re-entry handles that at the next world.
    /// </para>
    /// </summary>
    public static class EarlyLoader
    {
        /// <summary>Folder mods with more files than this are not listed in full (and so not early-loaded).</summary>
        private const int MaxListedFiles = 20000;

        private static readonly object Lock = new object();
        private static readonly List<Record> Records = new List<Record>();

        private static int ran;
        private static int syncPending;

        private sealed class Record
        {
            public string ModId;
            public string Version;
            public string DllPath;
            public MethodInfo Load;
            public MethodInfo Unload;
            public EarlyLoadState State;
            public bool ReloadFailed;
        }

        // ---------------------------------------------------------------- queries

        /// <summary>True when BetterMods ran <paramref name="modId"/>'s <c>earlyLoad</c> in this process.</summary>
        public static bool WasEarlyLoaded(string modId)
        {
            lock (Lock)
            {
                return Find(modId) != null;
            }
        }

        /// <summary>The mods whose <c>earlyLoad</c> ran in this process, in the order they ran.</summary>
        public static List<string> EarlyLoadedModIds()
        {
            lock (Lock)
            {
                return Records.ConvertAll(record => record.ModId);
            }
        }

        /// <summary>
        /// Whether switching <paramref name="modId"/> off needs a restart because its early code is still
        /// in effect (<see cref="EarlyLoadRules.TurnOffNeedsRestart"/>). False for any mod not early-loaded.
        /// Only <see cref="LoadedModVersions"/> asks; it is the one place that raises the notice.
        /// </summary>
        internal static bool TurnOffNeedsRestart(string modId)
        {
            lock (Lock)
            {
                Record record = Find(modId);
                return record != null && EarlyLoadRules.TurnOffNeedsRestart(record.Unload != null, record.State);
            }
        }

        private static Record Find(string modId)
        {
            if (string.IsNullOrWhiteSpace(modId)) return null;
            return Records.Find(record => string.Equals(record.ModId, modId.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        // ---------------------------------------------------------------- the startup run

        /// <summary>
        /// The entry point BetterModsHook calls by reflection, once, after <c>PatchBootstrap.ApplyPatches</c>.
        /// Never throws: every mod's load and call is wrapped, and a failure only means that mod loads
        /// normally at world load.
        /// </summary>
        public static void RunFromStartupHook()
        {
            if (Interlocked.Exchange(ref ran, 1) != 0) return;

            try
            {
                Run();
            }
            catch (Exception e)
            {
                Warn("Stopped early: " + EarlyLoadRules.Describe(e) + ". Mods not yet early-loaded load normally at world load.");
                StartupLog.Error(e);
            }
        }

        private static void Run()
        {
            if (!StartupOffer.HookLaunched || BetterModsModSystem.ClientApi != null)
            {
                Warn("Not run: only the startup hook may start it, before any world has loaded.");
                return;
            }

            List<string> disabled = ReadDisabledMods();
            if (disabled == null) return;

            if (SelfDisableRule.IsSwitchedOff(disabled, BetterModsModSystem.ModId, PatchBootstrap.RunningVersion()))
            {
                Info("Not run: BetterMods is switched off in the mod manager.");
                return;
            }

            EarlyLoadInputs inputs = new EarlyLoadInputs
            {
                DisabledMods = disabled,
                GameVersion = ModUpdateService.GameVersionChecked,
                SelfModId = BetterModsModSystem.ModId,
                Satisfies = DependencyRules.Satisfies
            };

            List<string> roots = HookPaths.ModSearchPaths();
            foreach (HookModLocator.ModSource source in HookModLocator.FindAll(roots, null, includeDotNames: true))
            {
                EarlyLoadCopy copy = ToCopy(source);
                if (copy != null) inputs.Installed.Add(copy);
            }

            // Where the block sits is the author's concern whatever happens next: once per copy, before any early return.
            foreach (EarlyLoadCopy copy in inputs.Installed)
            {
                if (copy.DeclarationNote != null) Info(copy + " " + copy.DeclarationNote + ".");
            }

            // Nothing declares anything: the common case, and it says nothing.
            if (!inputs.Installed.Exists(copy => copy.Declaration != null || copy.DeclarationProblem != null)) return;

            if (!ProfileStore.AllowEarlyLoad)
            {
                Info("Not run: \"Allow other mods to load early\" is off (AllowEarlyLoad in ModConfig\\bettermods.json).");
                return;
            }

            inputs.LooseAssemblyNames = LooseAssemblyNames(roots);

            EarlyLoadPlan plan = EarlyLoadRules.Plan(inputs);
            foreach (EarlyLoadSkip skip in plan.Skipped)
            {
                Info("Skipped " + skip.ModId + (skip.Copy != null ? " " + skip.Copy.Version : "") + ": " + skip.Reason +
                     ". It loads normally at world load.");
            }

            HashSet<string> loaded = new HashSet<string>(StringComparer.Ordinal);
            foreach (EarlyLoadCopy copy in plan.Order)
            {
                string missing = plan.CodeDependencies[copy.ModId].Find(dependency => !loaded.Contains(dependency));
                if (missing != null)
                {
                    Info("Skipped " + copy.ModId + " " + copy.Version + ": its dependency " + missing +
                         " did not early-load. It loads normally at world load.");
                    continue;
                }

                if (LoadOne(copy, plan.RootDll[copy.ModId])) loaded.Add(copy.ModId);
            }
        }

        /// <summary>The game's own <c>ClientSettings.DisabledMods</c> (copied), or null - logged - when it cannot be read.</summary>
        private static List<string> ReadDisabledMods()
        {
            try
            {
                List<string> live = ClientSettings.DisabledMods;
                return live != null ? new List<string>(live) : new List<string>();
            }
            catch (Exception e)
            {
                Warn("Could not read the disabled mods (" + EarlyLoadRules.Describe(e) + "); early-loading nothing.");
                return null;
            }
        }

        private static EarlyLoadCopy ToCopy(HookModLocator.ModSource source)
        {
            try
            {
                EarlyLoadCopy copy = new EarlyLoadCopy
                {
                    ModId = source.ModId,
                    Version = source.Version ?? "",
                    ModType = source.ModType,
                    Side = source.Side,
                    Dependencies = source.Dependencies ?? new List<KeyValuePair<string, string>>(),
                    Path = source.Path,
                    IsZip = source.IsZip,
                    DotName = source.DotName,
                    Blocked = IsBlocked(source.ModId, source.Version)
                };

                if (!EarlyLoadRules.TryParseDeclaration(source.ModInfoJson, out copy.Declaration, out copy.DeclarationProblem,
                                                        out EarlyLoadDeclarationLocation location))
                {
                    copy.Declaration = null;
                }

                copy.DeclarationNote = EarlyLoadRules.DeclarationNote(location);

                if (source.IsZip)
                {
                    copy.Files = source.ZipFiles ?? new List<string>();
                    copy.FilesComplete = source.ZipFiles != null;
                }
                else if (copy.Declaration != null)
                {
                    copy.FilesComplete = ListFolder(source.Path, copy.Files);
                }
                else
                {
                    foreach (string file in Directory.GetFiles(source.Path)) copy.Files.Add(Path.GetFileName(file));
                }

                return copy;
            }
            catch (Exception)
            {
                // Somebody else's unreadable mod: it is simply not considered (and not a dependency anyone can count on).
                return null;
            }
        }

        /// <summary>
        /// Every file under <paramref name="folder"/>, relative, as <c>ModContainer.EnumerateModFiles</c>
        /// walks it (every subfolder but ones named <c>.git</c>). False when there are too many to list.
        /// </summary>
        private static bool ListFolder(string folder, List<string> files)
        {
            string root = Path.GetFullPath(folder);
            Stack<string> pending = new Stack<string>();
            pending.Push(root);

            while (pending.Count > 0)
            {
                string directory = pending.Pop();
                foreach (string file in Directory.EnumerateFiles(directory))
                {
                    if (files.Count >= MaxListedFiles) return false;
                    files.Add(Path.GetRelativePath(root, file));
                }

                foreach (string sub in Directory.EnumerateDirectories(directory))
                {
                    if (Path.GetFileName(sub) != ".git") pending.Push(sub);
                }
            }

            return true;
        }

        /// <summary>Simple names (and file names) of the loose dlls directly in the mod search paths.</summary>
        private static List<string> LooseAssemblyNames(List<string> roots)
        {
            List<string> names = new List<string>();

            foreach (string root in roots)
            {
                string[] files;
                try
                {
                    if (!Directory.Exists(root)) continue;
                    files = Directory.GetFiles(root, "*.dll");
                }
                catch (Exception)
                {
                    continue;
                }

                foreach (string file in files)
                {
                    names.Add(Path.GetFileNameWithoutExtension(file));

                    try
                    {
                        string simple = AssemblyName.GetAssemblyName(file).Name;
                        if (!string.IsNullOrEmpty(simple)) names.Add(simple);
                    }
                    catch (Exception)
                    {
                        // Not a managed assembly: the game fails it as a mod, nothing to clash with.
                    }
                }
            }

            return names;
        }

        /// <summary>Only once the game's blocklist has loaded; until then it answers "blocked" for everything.</summary>
        private static bool IsBlocked(string modId, string version)
        {
            try
            {
                return ModDbUtil.ModBlockList != null && ModDbUtil.IsModBlocked(modId, version, out _);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Loads one planned mod's dll from the game's own path and runs its <c>earlyLoad</c>. True on success.</summary>
        private static bool LoadOne(EarlyLoadCopy copy, string dllName)
        {
            string who = copy.ModId + " " + copy.Version;

            try
            {
                string dllPath;
                string folder;
                if (copy.IsZip)
                {
                    // The game's own cache folder for this exact zip; unpacked now if the game has not yet.
                    // Every refusal is logged to bettermods-hook.log inside.
                    dllPath = HookZipUnpacker.Resolve(copy.Path, HookPaths.UnpackCachePath, allowUnpack: true, dllName);
                    if (dllPath == null)
                    {
                        Info("Skipped " + who + ": the game's unpack folder for '" + copy.Path + "' could not be used " +
                             "(see bettermods-hook.log). It loads normally at world load.");
                        return false;
                    }

                    folder = Path.GetDirectoryName(dllPath);
                }
                else
                {
                    folder = Path.GetFullPath(copy.Path);
                    dllPath = Path.Combine(folder, dllName);
                }

                // What the game will list from the folder on disk, not just what the archive or the scan said.
                List<string> rootFiles = new List<string>();
                foreach (string file in Directory.GetFiles(folder)) rootFiles.Add(Path.GetFileName(file));
                EarlyLoadRules.FileLayout layout = EarlyLoadRules.ClassifyFiles(rootFiles);
                if (layout.HasIgnoreFile || layout.RootDlls.Count != 1 ||
                    !string.Equals(layout.RootDlls[0], dllName, StringComparison.OrdinalIgnoreCase))
                {
                    Info("Skipped " + who + ": '" + folder + "' does not hold exactly the one root dll " + dllName +
                         ". It loads normally at world load.");
                    return false;
                }

                string assemblyName = AssemblyName.GetAssemblyName(dllPath).Name;
                string resident = ResidentElsewhere(assemblyName, dllPath);
                if (resident != null)
                {
                    Info("Skipped " + who + ": an assembly named " + assemblyName + " is already loaded from '" + resident +
                         "'. It loads normally at world load.");
                    return false;
                }

                Assembly assembly = Assembly.UnsafeLoadFrom(dllPath);

                // Resident from here on, whatever the call below does: a version swap now needs a restart.
                LoadedModVersions.RecordResident(copy.ModId, copy.Version);

                MethodInfo load = FindEntryPoint(assembly, copy.Declaration.EarlyLoad, out string problem);
                if (load == null)
                {
                    Warn("Skipped " + who + ": earlyLoad " + copy.Declaration.EarlyLoad + " - " + problem + ".");
                    return false;
                }

                MethodInfo unload = null;
                if (copy.Declaration.EarlyUnload != null)
                {
                    unload = FindEntryPoint(assembly, copy.Declaration.EarlyUnload, out problem);
                    if (unload == null)
                    {
                        Warn(who + ": earlyUnload " + copy.Declaration.EarlyUnload + " - " + problem +
                             "; switching it off this session will need a restart.");
                    }
                }

                if (!Invoke(load, who, "earlyLoad")) return false;

                lock (Lock)
                {
                    Records.Add(new Record
                    {
                        ModId = copy.ModId,
                        Version = copy.Version,
                        DllPath = dllPath,
                        Load = load,
                        Unload = unload,
                        State = EarlyLoadState.Loaded
                    });
                }

                try
                {
                    AppContext.SetData(EarlyLoadRules.AppContextKey(copy.ModId), true);
                }
                catch (Exception e)
                {
                    Warn("Could not publish " + EarlyLoadRules.AppContextKey(copy.ModId) + ": " + EarlyLoadRules.Describe(e));
                }

                Info("Early-loaded " + who + " from '" + dllPath + "' (" + copy.Declaration.EarlyLoad + ").");
                return true;
            }
            catch (Exception e)
            {
                Warn("Could not early-load " + who + ": " + EarlyLoadRules.Describe(e) + ". It loads normally at world load.");
                return false;
            }
        }

        /// <summary>Where an assembly with this simple name is already loaded from, if that is not <paramref name="path"/>; else null.</summary>
        private static string ResidentElsewhere(string simpleName, string path)
        {
            StringComparison pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            string full = Path.GetFullPath(path);

            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (!string.Equals(assembly.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase)) continue;

                    string location = assembly.IsDynamic ? "" : assembly.Location;
                    if (!string.IsNullOrEmpty(location) && string.Equals(Path.GetFullPath(location), full, pathComparison)) continue;

                    return string.IsNullOrEmpty(location) ? "<memory>" : location;
                }
                catch (Exception)
                {
                    // An assembly that cannot say what it is cannot be the one we are about to load.
                }
            }

            return null;
        }

        /// <summary>The public static parameterless non-generic method an entry point names, or null and why not.</summary>
        private static MethodInfo FindEntryPoint(Assembly assembly, EarlyLoadEntryPoint entryPoint, out string problem)
        {
            problem = null;

            Type type;
            try
            {
                type = assembly.GetType(entryPoint.TypeName, throwOnError: false, ignoreCase: false);
            }
            catch (Exception e)
            {
                problem = "type " + entryPoint.TypeName + " could not be loaded (" + EarlyLoadRules.Describe(e) + ")";
                return null;
            }

            if (type == null)
            {
                problem = "no type " + entryPoint.TypeName + " in the dll";
                return null;
            }

            if (type.ContainsGenericParameters)
            {
                problem = "type " + entryPoint.TypeName + " is generic";
                return null;
            }

            MethodInfo method = type.GetMethod(entryPoint.MethodName, BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (method == null || method.ContainsGenericParameters)
            {
                problem = "no public static parameterless method " + entryPoint.MethodName + "()";
                return null;
            }

            return method;
        }

        /// <summary>Calls a mod's entry point; false (logged) when it throws.</summary>
        private static bool Invoke(MethodInfo method, string who, string what)
        {
            try
            {
                method.Invoke(null, null);
                return true;
            }
            catch (TargetInvocationException e)
            {
                Warn(who + ": its " + what + " threw " + EarlyLoadRules.Describe(e.InnerException ?? e) + ".");
                StartupLog.Error(e.InnerException ?? e);
                return false;
            }
            catch (Exception e)
            {
                Warn(who + ": its " + what + " could not be called: " + EarlyLoadRules.Describe(e) + ".");
                return false;
            }
        }

        // ---------------------------------------------------------------- later in the session

        /// <summary>
        /// Queues <see cref="Sync"/> for the next frame: the live disabled-mods set changed (BetterMods
        /// wrote it, or found that something else did). Free when nothing was early-loaded. Deferred so
        /// a mod's own code never runs inside BetterMods' profile-store lock or mid-rebuild.
        /// </summary>
        public static void ScheduleSync()
        {
            lock (Lock)
            {
                if (Records.Count == 0) return;
            }

            if (Interlocked.Exchange(ref syncPending, 1) == 1) return;

            try
            {
                ScreenManager.EnqueueMainThreadTask(Sync);
            }
            catch (Exception e)
            {
                Volatile.Write(ref syncPending, 0);
                Warn("Could not schedule the early-load check: " + EarlyLoadRules.Describe(e));
            }
        }

        /// <summary>Frames <see cref="SyncAfterWorld"/> keeps waiting for a world to be fully left (about 10 s at 60 fps).</summary>
        private const int AfterWorldRetryFrames = 600;

        /// <summary>
        /// Brings each early-loaded mod in line with the live <c>ClientSettings.DisabledMods</c>: its
        /// loaded version switched off (bare id or <c>id@version</c>, which is also how another version
        /// gets selected) and an <c>earlyUnload</c> declared -> call it; switched on again after that ->
        /// call <c>earlyLoad</c> again. Only while no world is loaded, running or being left, because a
        /// world may be running that mod's code: the world-exit re-arm calls <see cref="SyncAfterWorld"/>,
        /// and every later settings change or visit to the mods screen calls this again. Main thread
        /// only; never throws.
        /// </summary>
        public static void Sync()
        {
            Volatile.Write(ref syncPending, 0);
            SyncCore(0);
        }

        /// <summary>
        /// <see cref="Sync"/> from the world-exit re-arm: if the world is still being left (the
        /// singleplayer server shutting down), and something is waiting, it tries again next frame, for a
        /// bounded number of frames.
        /// </summary>
        public static void SyncAfterWorld()
        {
            SyncCore(AfterWorldRetryFrames);
        }

        private static void SyncCore(int retriesLeft)
        {
            try
            {
                List<Record> records;
                lock (Lock)
                {
                    if (Records.Count == 0) return;
                    records = new List<Record>(Records);
                }

                List<string> live;
                try
                {
                    live = ClientSettings.DisabledMods;
                }
                catch (Exception)
                {
                    // Unreadable is not "nothing is disabled".
                    return;
                }

                HashSet<string> disabled = new HashSet<string>(live ?? new List<string>(), StringComparer.Ordinal);

                List<KeyValuePair<Record, EarlyLoadAction>> due = new List<KeyValuePair<Record, EarlyLoadAction>>();
                foreach (Record record in records)
                {
                    bool selected = !EarlyLoadRules.IsDisabled(disabled, record.ModId, record.Version);
                    EarlyLoadAction action;
                    lock (Lock)
                    {
                        action = EarlyLoadRules.NextAction(selected, record.Unload != null, record.State);
                        if (action == EarlyLoadAction.Reload && record.ReloadFailed) action = EarlyLoadAction.None;
                    }

                    if (action != EarlyLoadAction.None) due.Add(new KeyValuePair<Record, EarlyLoadAction>(record, action));
                }

                if (due.Count == 0) return;

                if (RestartGate.WorldActive() != false)
                {
                    if (retriesLeft > 0) ScreenManager.EnqueueMainThreadTask(() => SyncCore(retriesLeft - 1));
                    return;
                }

                foreach (KeyValuePair<Record, EarlyLoadAction> item in due)
                {
                    Record record = item.Key;
                    string who = record.ModId + " " + record.Version;

                    if (item.Value == EarlyLoadAction.Unload)
                    {
                        bool ok = Invoke(record.Unload, who, "earlyUnload");
                        lock (Lock)
                        {
                            record.State = ok ? EarlyLoadState.Unloaded : EarlyLoadState.UnloadFailed;
                        }

                        if (ok) Info("Switched off " + who + ": its earlyUnload ran, so no restart is needed for that.");
                        else Warn("Switched off " + who + ", but its earlyUnload failed: restart the game for it to take effect.");
                    }
                    else
                    {
                        bool ok = Invoke(record.Load, who, "earlyLoad");
                        lock (Lock)
                        {
                            if (ok) record.State = EarlyLoadState.Loaded;
                            else record.ReloadFailed = true;
                        }

                        if (ok) Info("Switched " + who + " back on: its earlyLoad ran again.");
                    }
                }
            }
            catch (Exception e)
            {
                Warn("The early-load check failed: " + EarlyLoadRules.Describe(e));
            }
        }

        // ---------------------------------------------------------------- logging

        /// <summary>
        /// To the game's log and to bettermods-hook.log, which is where a player looking into a hooked
        /// launch already looks. The game's log treats every line as a format string, so braces are doubled.
        /// </summary>
        private static void Info(string message)
        {
            StartupLog.Notification("[BetterMods] Early load: " + EscapeBraces(message));
            HookLog.Write("Early load: " + message);
        }

        private static void Warn(string message)
        {
            StartupLog.Warning("[BetterMods] Early load: " + EscapeBraces(message));
            HookLog.Write("Early load: " + message);
        }

        private static string EscapeBraces(string text) => text?.Replace("{", "{{").Replace("}", "}}");
    }
}
