using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BetterMods.Profiles;
using BetterMods.Updates;
using HarmonyLib;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;

namespace BetterMods
{
    /// <summary>
    /// The single entry point that brings BetterMods' patches up, whoever asks for it.
    /// <para>
    /// Two callers, deliberately taking the identical path:
    /// </para>
    /// <list type="bullet">
    /// <item><see cref="BetterModsModSystem.StartClientSide"/>, i.e. the first world load of the
    /// session — the only route the game itself offers, because it executes no mod code before a
    /// world loads.</item>
    /// <item>the optional <c>BetterModsHook</c> .NET startup hook, reflectively, while the game is
    /// still starting — which is what makes the main-menu tabs appear on a cold launch.</item>
    /// </list>
    /// <para>
    /// It is therefore idempotent and safe to call twice, in either order, and safe to call from a
    /// caller that has no <c>ICoreClientAPI</c>: it touches only static state.
    /// </para>
    /// <para>
    /// NOTE: there is deliberately no counterpart that unpatches. <c>ModLoader.Dispose()</c> runs on
    /// every world exit (SystemModHandler.cs:237-242), so an <c>UnpatchAll</c> there would tear the
    /// main-menu patches down again every time the player returns to the menu — the exact thing this
    /// class exists to make available. The patches are process-lifetime by design, and the startup
    /// hook makes that rule matter more, not less: with it, the patches are installed once before the
    /// first world and must survive every world after it.
    /// </para>
    /// <para>
    /// Third parties do not always keep that rule. <c>Conquest VS Edition</c>'s <c>CTMMod.dll</c>
    /// calls <c>harmony.UnpatchAll(null)</c> from its own <c>Dispose()</c>, and Harmony's owner check
    /// treats a null id as "matches everything", so that one line removes the patches of EVERY mod in
    /// the process — ours included — on every return to the main menu. <see cref="ScheduleRearm"/>
    /// exists for exactly that: BetterMods cannot stop another mod unpatching it, so it notices and
    /// puts itself back.
    /// </para>
    /// </summary>
    public static class PatchBootstrap
    {
        private static readonly object Lock = new object();

        /// <summary>The last reason logged for installing nothing, so it is not repeated on every call.</summary>
        private static string loggedOffReason;

        /// <summary>
        /// A pass over our patch classes ran to its end in this process and installed something. Never
        /// reset, and never inferred from <c>Harmony.HasAnyPatches</c>: that is true for a single patch
        /// under our id, so it cannot tell a finished pass from one that was cut short.
        /// </summary>
        private static bool patchesWereApplied;

        /// <summary>
        /// Loads the profile store if it is not loaded yet, then installs the Harmony patches if they
        /// are not installed yet. Never throws for a profile-store problem; a Harmony failure is left
        /// to propagate to the caller, both of which wrap it.
        /// <para>
        /// Does nothing at all when the player has switched BetterMods off in the mod manager. That
        /// check lives here rather than in the startup hook because this is the one place with the
        /// game's own parsed <c>ClientSettings</c> in hand: the hook would have to re-derive the data
        /// path, re-parse clientsettings.json and re-implement the id matching, and three of those
        /// four steps are things it could get subtly wrong. Here there is exactly one authority, and
        /// it covers both callers.
        /// </para>
        /// </summary>
        public static void ApplyPatches()
        {
            Apply(rearming: false);
        }

        /// <summary>
        /// The body of <see cref="ApplyPatches"/>. Deliberately not an overload of it: the startup hook
        /// looks that method up by name. <paramref name="rearming"/> only changes which switched-off
        /// check runs, and only once the patches have been in place.
        /// </summary>
        private static void Apply(bool rearming)
        {
            lock (Lock)
            {
                // First, so nothing below - or shown because of it - runs without translations. Once per process.
                Localization.TrGame.Install();

                // This assembly is resident from here on, whatever happens below. After a hooked
                // launch no world has loaded yet, so nothing else would have recorded it. Unknown
                // (null) records nothing, and a later call cannot replace the first version.
                LoadedModVersions.RecordRunning(RunningVersion());

                // Installed earlier and still there: nothing to decide, and nothing to log as "not
                // installed". Never true for the first call, which always asks whether it is off.
                if (patchesWereApplied && Harmony.HasAnyPatches(BetterModsModSystem.HarmonyId)) return;

                string offReason = OffReason(rearming && patchesWereApplied);
                if (offReason != null)
                {
                    if (offReason != loggedOffReason) BetterModsModSystem.Logger?.Notification(offReason);
                    loggedOffReason = offReason;
                    return;
                }

                EnsureProfileStore();

                // The opt-in diagnostics recorder: reads its setting now that the store is loaded and, when on,
                // starts recording - before the patches go in, so on a cold launch (the startup hook) it is
                // active before the singleplayer server's first StartPre. Once per process; never throws.
                Diagnostics.DiagnosticsRecorder.Start();

                // Registers the mod DB browser's inline-image VTML tag into the process-global
                // VtmlUtil.TagConverters, exactly once. Here (not in a surface) because this is the single
                // idempotent startup path both callers take, and the dictionary is static and persists;
                // its own guard and try/catch make it safe to call every session and crash-proof. See
                // BmImgTag.
                Gui.BmImgTag.RegisterOnce();

                // Keeps ModConfig\BetterMods\BetterModsHook.dll identical to the hook embedded in this
                // assembly - from either caller, once per session, never throwing. See
                // StartupHookInstaller for why that path and how a running hook is replaced.
                Startup.StartupHookInstaller.EnsureInstalledOnce();

                // Patches under our id that no finished pass here accounts for. Patching on top of them
                // could patch twice, and they are no proof of a full set, so they are left alone and
                // not recorded.
                if (Harmony.HasAnyPatches(BetterModsModSystem.HarmonyId)) return;

                // The Harmony instance is deliberately not kept: nothing may ever unpatch (see above).
                if (PatchEachClassSeparately(new Harmony(BetterModsModSystem.HarmonyId))) patchesWereApplied = true;
            }
        }

        /// <summary>
        /// What <c>Harmony.PatchAll(assembly)</c> does, one patch class at a time, with each class'
        /// failure caught.
        /// <para>
        /// The <c>[HarmonyPrepare]</c> guards only cover METHOD-level drift: a renamed method is
        /// looked up with <c>AccessTools</c> and the patch is skipped. They cannot cover TYPE-level
        /// drift, because BetterMods compiles against the <c>VintagestoryLib</c> types directly - a
        /// renamed or moved type throws <c>TypeLoadException</c> when Harmony reads the
        /// <c>[HarmonyPatch(typeof(...))]</c> attribute, before any <c>Prepare()</c> can run.
        /// <c>PatchAll</c> would abandon the whole set at that point, so a rename in one game type
        /// would take down the patches on every other one as well. Per-class isolation makes the
        /// blast radius one patch class, which is what the guards were supposed to buy.
        /// </para>
        /// <para>
        /// <c>Harmony.CreateClassProcessor(Type)</c>, <c>PatchClassProcessor.Patch()</c> and
        /// <c>AccessTools.GetTypesFromAssembly(Assembly)</c> are all public in the 2.4.2 that the game
        /// ships, and this is the same pair of calls <c>PatchAll</c> makes.
        /// </para>
        /// <para>
        /// Every type in the assembly is offered, unfiltered. Harmony's patch CATEGORIES are
        /// deliberately not used: <c>CreateClassProcessor</c> ignores them, and the only APIs that
        /// honour them - <c>PatchCategory</c> and <c>PatchAllUncategorized</c> - are single-call
        /// variants of <c>PatchAll</c> and would bring back exactly the all-or-nothing failure this
        /// loop exists to avoid. The patch classes therefore carry no
        /// <c>[HarmonyPatchCategory]</c>; <see cref="BetterModsModSystem.HarmonyId"/> is the OWNER
        /// id, which is what <c>Harmony.HasAnyPatches</c> and any unpatch would key on.
        /// </para>
        /// <para>
        /// True when at least one class was patched. Read off what each <c>Patch()</c> call returns, so
        /// it needs no Harmony query that could fail after the patches are in.
        /// </para>
        /// </summary>
        private static bool PatchEachClassSeparately(Harmony harmony)
        {
            bool patched = false;

            // Deliberately outside the loop's try: if the assembly's types cannot be enumerated at
            // all there is nothing to isolate, and the caller should see it.
            Type[] types = AccessTools.GetTypesFromAssembly(typeof(PatchBootstrap).Assembly);

            foreach (Type type in types)
            {
                try
                {
                    List<MethodInfo> replacements = harmony.CreateClassProcessor(type).Patch();
                    if (replacements != null && replacements.Exists(method => method != null)) patched = true;
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error(
                        "[BetterMods] Patch class " + type.FullName + " could not be applied on this game " +
                        "version; the feature it provides stays vanilla and the other patches are unaffected.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            }

            return patched;
        }

        // ---------------------------------------------------------------- re-arm

        /// <summary>
        /// Queues a "are our patches still installed?" check onto the next rendered frame.
        /// <para>
        /// Called from <see cref="BetterModsModSystem.Dispose"/>, i.e. from inside
        /// <c>ModLoader.Dispose()</c> on world exit, which is the only moment another mod's
        /// <c>Dispose()</c> can run an <c>UnpatchAll</c>. It must not do the check inline: mod systems
        /// are disposed in an order this mod does not control, so the offender may not have run yet.
        /// </para>
        /// <para>
        /// <c>ScreenManager.MainThreadTasks</c> is drained at the top of
        /// <c>ScreenManager.OnNewFrame</c>, before <c>Render(dt)</c> (ScreenManager.cs:641,672-679),
        /// and <c>OnNewFrame</c> is the root frame handler (ClientPlatformWindows.cs:487) - so it runs
        /// in the main menu, which is exactly where the check is needed and where nothing else of this
        /// mod is executing. Deferring by one frame also guarantees <c>ModLoader.Dispose()</c> has
        /// fully returned, so every other mod's <c>Dispose()</c> is already behind us regardless of
        /// order. <c>EnqueueMainThreadTask</c> is public and static, so no API object is needed.
        /// </para>
        /// </summary>
        public static void ScheduleRearm()
        {
            try
            {
                ScreenManager.EnqueueMainThreadTask(RearmIfUnpatched);
            }
            catch (Exception e)
            {
                // Worst case the player sees the pre-fix behaviour: patches gone until the next world.
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not schedule the patch check: " + e.Message);
            }
        }

        /// <summary>
        /// Runs on the game's main thread, one frame after a world was left. Nothing here may throw:
        /// <c>ScreenManager.OnNewFrame</c> invokes queued tasks with no guard of its own.
        /// </summary>
        private static void RearmIfUnpatched()
        {
            try
            {
                // A world came up again in the meantime, so StartClientSide already owns this and a
                // transpile while the world is loading is not something to do for no reason.
                if (BetterModsModSystem.ClientApi != null) return;

                if (Harmony.HasAnyPatches(BetterModsModSystem.HarmonyId)) return;

                BetterModsModSystem.Logger?.Notification(
                    "[BetterMods] Another mod removed every Harmony patch in the process (an UnpatchAll " +
                    "with no owner id, which matches all owners). Re-installing BetterMods' patches unless it is switched off.");

                Apply(rearming: true);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not re-install the patches after a world exit.");
                BetterModsModSystem.Logger?.Error(e);
            }

            try
            {
                // The main menu may have opened while the patch that asks this was gone.
                RestartGate.CheckSoon();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] The restart check is not available.");
                BetterModsModSystem.Logger?.Error(e);
            }

            // An early-loaded mod switched off while the world ran gets its earlyUnload now that no world
            // is using it. A no-op when nothing was early-loaded; never throws.
            Startup.EarlyLoader.SyncAfterWorld();
        }

        // ---------------------------------------------------------------- disabled check

        private const string SwitchedOff =
            "[BetterMods] Switched off in the mod manager; not installing any patches. " +
            "(The startup hook honours this too - it does not need to be unset.)";

        private const string OtherVersionUnknown =
            "[BetterMods] This version is disabled, and the installed mods cannot be read to tell whether another " +
            "BetterMods version is selected. Its removed patches stay off until the game restarts.";

        /// <summary>
        /// Why no patches may be installed now, as the line to log, or null when they may.
        /// <c>ClientSettings.DisabledMods</c> holds <c>"modid@version"</c> entries
        /// (ClientSettings.cs:1396-1406), and <c>ModLoader.DisableMods</c> also honours a bare
        /// <c>modid</c> (ModLoader.cs:325). Only the bare id and the running copy's own
        /// <c>bettermods@&lt;version&gt;</c> count: with two versions installed and the older one
        /// switched off, the entry for the older one must not stop the newer one patching. A re-arm of
        /// patches that were in place also looks at the other installed versions.
        /// <see cref="SelfDisableRule"/> holds both decisions.
        /// <para>
        /// The setting is read ONCE, so both decisions see the same list, and it fails open: a read
        /// that goes wrong must not silently turn the mod off - that is the failure mode this whole
        /// check exists to remove. An unreadable installed list does not: the first decision stands.
        /// </para>
        /// </summary>
        private static string OffReason(bool rearming)
        {
            List<string> disabled;
            try
            {
                disabled = ClientSettings.DisabledMods;
                if (disabled == null || disabled.Count == 0) return null;

                disabled = new List<string>(disabled);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning(
                    "[BetterMods] Could not read the disabled-mods setting, carrying on as enabled: " + e.Message);
                return null;
            }

            if (!SelfDisableRule.IsSwitchedOff(disabled, BetterModsModSystem.ModId, RunningVersion())) return null;
            if (!rearming) return SwitchedOff;

            List<string> installed = null;
            try
            {
                installed = InstalledVersions();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not list the installed BetterMods versions: " + e.Message);
            }

            if (SelfDisableRule.StaysOffOnRearm(disabled, BetterModsModSystem.ModId, RunningVersion(), installed))
            {
                // A bare id is off whatever is installed.
                return installed == null && !SelfDisableRule.IsSwitchedOff(disabled, BetterModsModSystem.ModId, null)
                    ? OtherVersionUnknown
                    : SwitchedOff;
            }

            BetterModsModSystem.Logger?.Notification(
                "[BetterMods] This version is switched off because another installed version is selected; " +
                "it keeps running until the game restarts.");
            return null;
        }
        /// <summary>
        /// The BetterMods versions on disk that the game may load, or null when the menu's mod list
        /// cannot be read. Only <c>loadMods()</c> changes that list, so it survives a world;
        /// <see cref="ProfileStore.InstalledSharedKeys"/> leaves out copies deleted since and adds
        /// those BetterMods installed.
        /// </summary>
        private static List<string> InstalledVersions()
        {
            List<string> keys = ProfileStore.InstalledSharedKeys(out bool listReadable);
            if (!listReadable) return null;

            List<string> versions = new List<string>();
            foreach (string key in keys)
            {
                WorldModList.Split(key, out string _, out string version);
                if (!ModUpdateService.IsReleaseBlocked(BetterModsModSystem.ModId, version)) versions.Add(version);
            }

            return versions;
        }
        private static bool runningVersionResolved;
        private static string runningVersion;

        /// <summary>
        /// The <c>version</c> of the running copy, from the <c>modinfo.json</c> beside this assembly,
        /// or null if it cannot be read. Resolved once per process; never throws.
        /// <para>
        /// Both load paths put that file there: the game (<c>ModAssemblyLoader.LoadFrom</c>) and the
        /// startup hook both <c>Assembly.UnsafeLoadFrom</c> the dll out of the mod's folder - the
        /// mod folder itself, or for a zip the <c>Cache\unpack\...</c> folder the zip was extracted
        /// to, which holds the archive's own <c>modinfo.json</c>. <c>Location</c> is empty only for
        /// an assembly loaded from bytes, which neither path does (only compiled <c>.cs</c> mods
        /// are); that case is handled anyway, as "unknown".
        /// </para>
        /// </summary>
        internal static string RunningVersion()
        {
            if (runningVersionResolved) return runningVersion;
            runningVersionResolved = true;

            try
            {
                string location = typeof(PatchBootstrap).Assembly.Location;
                string directory = string.IsNullOrEmpty(location) ? null : Path.GetDirectoryName(location);
                string modInfoPath = directory == null ? null : Path.Combine(directory, "modinfo.json");

                if (modInfoPath != null && File.Exists(modInfoPath))
                {
                    runningVersion = SelfDisableRule.ReadVersion(File.ReadAllText(modInfoPath));
                }

                if (runningVersion == null)
                {
                    BetterModsModSystem.Logger?.Warning(
                        "[BetterMods] Could not determine this copy's version (no readable modinfo.json beside '" +
                        location + "'); only a bare '" + BetterModsModSystem.ModId +
                        "' entry in the disabled mods will switch BetterMods off this session.");
                }
            }
            catch (Exception e)
            {
                runningVersion = null;
                BetterModsModSystem.Logger?.Warning(
                    "[BetterMods] Could not determine this copy's version (" + e.Message + "); only a bare '" +
                    BetterModsModSystem.ModId + "' entry in the disabled mods will switch BetterMods off this session.");
            }

            return runningVersion;
        }

        /// <summary>
        /// The folder the running <c>BetterMods.dll</c> was loaded from (the directory of this assembly's
        /// <c>Location</c>), or null when unknown. Both load paths load it from the mod's own folder - a
        /// folder install itself, or for a zip the game's <c>Cache\unpack\&lt;zip name&gt;_&lt;hex&gt;</c>
        /// folder (see <see cref="RunningVersion"/>) - so this identifies the copy this process runs from
        /// (<c>Profiles.SelfPurgeRules.IsRunningSource</c>). Never throws.
        /// </summary>
        internal static string RunningDirectory()
        {
            try
            {
                string location = typeof(PatchBootstrap).Assembly.Location;
                return string.IsNullOrEmpty(location) ? null : Path.GetDirectoryName(location);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void EnsureProfileStore()
        {
            try
            {
                ProfileStore.EnsureLoaded();
            }
            catch (Exception e)
            {
                // ProfileStore already swallows its own failures; this is belt-and-braces so a store
                // problem can never stop the patches from being installed.
                BetterModsModSystem.Logger?.Error("[BetterMods] Failed to load the profile store.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }
    }
}
