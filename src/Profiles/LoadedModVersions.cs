using System;
using System.Collections.Generic;
using BetterMods.Localization;
using Vintagestory.API.Common;

namespace BetterMods.Profiles
{
    /// <summary>
    /// Which mod versions have had their assembly loaded into THIS PROCESS, and therefore which
    /// version swaps the player has to restart the game for.
    /// <para>
    /// <c>ModAssemblyLoader.LoadFrom</c> is <c>Assembly.UnsafeLoadFrom</c>: the same path returns the
    /// assembly already loaded, but a DIFFERENT path with the same simple name throws "Assembly with
    /// same name is already loaded", which <c>ModContainer.LoadAssembly</c> turns into
    /// <c>ModError.ChangedVersion</c> for the whole mod (ModContainer.cs:558-566). Nothing can undo
    /// that inside the running process - loading mod assemblies into a collectible
    /// AssemblyLoadContext was built, measured and abandoned as a mitigation. So the only honest
    /// thing left is to say so before the player loads a world and finds the mod missing.
    /// </para>
    /// <para>
    /// Note what this is NOT: it is not "has a world been loaded". A version swap is free for a mod
    /// whose assembly was never loaded - a cold launch, a content mod, or a mod that was switched off
    /// for every world so far - and warning about those would train the player to ignore the line.
    /// The mods recorded here are the CODE mods that a world actually loaded, taken from
    /// <c>IModLoader.Mods</c>, which is the post-disable, post-block, post-dependency set - plus
    /// BetterMods itself, which the startup hook can load before any world
    /// (<see cref="RecordRunning"/>).
    /// </para>
    /// <para>
    /// Process-lifetime state on purpose, exactly like the resident assemblies it describes: it is
    /// never cleared on world exit, and the FIRST version seen for a mod id wins, because that is the
    /// one that is resident and that no later load can displace.
    /// </para>
    /// <para>
    /// <b>Early-loaded mods</b> (<see cref="Startup.EarlyLoader"/>) are the one case where switching a
    /// mod OFF needs a restart too: their startup code (main-menu patches) ran before any world and
    /// stays in effect, which <c>!Enabled</c> at world load does not undo - unless the mod declared an
    /// <c>earlyUnload</c> that ran. That is answered here as well, so this stays the only source of
    /// the notice.
    /// </para>
    /// </summary>
    public static class LoadedModVersions
    {
        /// <summary>ModID to the version whose assembly this process is holding.</summary>
        private static readonly ResidentVersionTable Resident = new ResidentVersionTable();

        /// <summary>
        /// The tab-row form, for the main-menu screen where there is only a narrow slot.
        /// </summary>
        public static string ShortNotice => Tr.T("Restart needed - version changed"); // tr: notice in a narrow slot

        /// <summary>
        /// <see cref="ShortNotice"/> when every mod needing a restart is an early-loaded mod being
        /// switched off, not a version change.
        /// </summary>
        public static string ShortNoticeTurnedOff => Tr.T("Restart needed - mod turned off"); // tr: notice in a narrow slot

        /// <summary>What the in-game dialog says once a profile has been applied.</summary>
        public static string AppliedSuffix => " " + Tr.T("Restart the game to use the new version.");

        /// <summary><see cref="AppliedSuffix"/> when only early-loaded mods being switched off need the restart.</summary>
        public static string AppliedSuffixTurnedOff => " " + Tr.T("Restart the game to finish switching mods off.");

        /// <summary>
        /// Records the BetterMods version that is running. <c>PatchBootstrap</c> calls this before
        /// anything else it does; null (the version could not be read) records nothing.
        /// </summary>
        public static void RecordRunning(string version)
        {
            Resident.Record(SharedModRule.ModId, version);
        }

        /// <summary>
        /// Records a mod whose assembly BetterMods' early load put into the process before any world
        /// (<see cref="Startup.EarlyLoader"/>) - resident from then on, like <see cref="RecordRunning"/>.
        /// </summary>
        public static void RecordResident(string modId, string version)
        {
            Resident.Record(modId, version);
        }

        /// <summary>The version of <paramref name="modId"/> this process holds, or null when unknown.</summary>
        public static string ResidentVersion(string modId) => Resident.VersionOf(modId);

        /// <summary>
        /// Records the code mods a world has just loaded. Called from
        /// <c>BetterModsModSystem.StartClientSide</c>: by then every enabled mod's assembly is already
        /// resident (instantiating a mod system requires having loaded it), and <c>IModLoader.Mods</c>
        /// is fixed for the lifetime of the world.
        /// </summary>
        public static void Record(IModLoader loader)
        {
            try
            {
                IEnumerable<Mod> mods = loader?.Mods;
                if (mods == null) return;

                foreach (Mod mod in mods)
                {
                    ModInfo info = mod?.Info;
                    if (info == null) continue;
                    if (string.IsNullOrEmpty(info.ModID) || string.IsNullOrEmpty(info.Version)) continue;

                    // A content or theme mod has no assembly - LoadAssembly returns early for
                    // anything but Code (ModContainer.cs:515-522) - so swapping its version is free.
                    if (info.Type != EnumModType.Code) continue;

                    // First load wins; see the class remarks.
                    Resident.Record(info.ModID, info.Version);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not record which mod versions this session loaded: {0}", e.Message);
            }
        }

        /// <summary>
        /// True when applying this group would ask the game to load a version of a mod whose
        /// assembly is already resident under another version.
        /// <para>
        /// Both conditions matter. A group that is switched OFF loads nothing, and disabling a mod
        /// needs no restart at all (<c>InstantiateModSystems</c> early-returns on <c>!Enabled</c>);
        /// and picking the version that is already loaded is the no-op that
        /// <c>Assembly.UnsafeLoadFrom</c> handles by handing back the resident assembly.
        /// </para>
        /// </summary>
        public static bool NeedsRestart(ModVersionGroup group)
        {
            return group != null && NeedsRestart(group.ModId, group.Enabled, group.Selected?.Info?.Version);
        }

        /// <summary>
        /// <see cref="NeedsRestart(ModVersionGroup)"/> for a selection that is in no group yet: a
        /// version installed while the mod list could not be reloaded.
        /// </summary>
        public static bool NeedsRestart(string modId, bool enabled, string selectedVersion)
        {
            // Switched OFF is free for every mod but one BetterMods early-loaded whose early code is
            // still in effect.
            return Resident.NeedsRestart(modId, enabled, selectedVersion) || (!enabled && NeedsRestartToTurnOff(modId));
        }

        /// <summary>
        /// True when <paramref name="modId"/> was early-loaded this session and switching it off cannot
        /// take full effect without a restart: it declared no <c>earlyUnload</c>, or that call failed.
        /// A declared unload that has not run yet counts as working - it runs as soon as the change
        /// reaches the game's settings - so a profile that merely shows the mod off says nothing.
        /// </summary>
        public static bool NeedsRestartToTurnOff(string modId)
        {
            try
            {
                return Startup.EarlyLoader.TurnOffNeedsRestart(modId);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not check an early-loaded mod: {0}", e.Message);
                return false;
            }
        }

        /// <summary>
        /// True when every id in <paramref name="modIds"/> needs its restart only because it is an
        /// early-loaded mod switched off in <paramref name="groups"/> - no version changed - which picks
        /// the "switched off" wording.
        /// </summary>
        public static bool OnlyTurnedOff(IEnumerable<ModVersionGroup> groups, List<string> modIds)
        {
            if (groups == null || modIds == null || modIds.Count == 0) return false;

            foreach (ModVersionGroup group in groups)
            {
                if (group == null || !modIds.Contains(group.ModId)) continue;
                if (group.Enabled) return false;
            }

            return true;
        }

        /// <summary>The narrow-slot notice for <paramref name="modIds"/> out of <paramref name="groups"/>, or null when there are none.</summary>
        public static string ShortNoticeFor(IEnumerable<ModVersionGroup> groups, List<string> modIds)
        {
            if (modIds == null || modIds.Count == 0) return null;
            return OnlyTurnedOff(groups, modIds) ? ShortNoticeTurnedOff : ShortNotice;
        }

        /// <summary>The "Applied ..." suffix when <paramref name="modIds"/> need a restart.</summary>
        public static string AppliedSuffixFor(IEnumerable<ModVersionGroup> groups, List<string> modIds)
        {
            return OnlyTurnedOff(groups, modIds) ? AppliedSuffixTurnedOff : AppliedSuffix;
        }

        /// <summary>The mod ids in <paramref name="groups"/> that a restart is needed for, if any.</summary>
        public static List<string> ModIdsNeedingRestart(IEnumerable<ModVersionGroup> groups)
        {
            List<string> ids = new List<string>();

            try
            {
                if (groups == null) return ids;

                foreach (ModVersionGroup group in groups)
                {
                    if (NeedsRestart(group)) ids.Add(group.ModId);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not work out whether a restart is needed: {0}", e.Message);
            }

            return ids;
        }

        /// <summary>
        /// One line for a surface with room for a sentence, or null when nothing needs a restart.
        /// Mod IDs rather than names, because <c>ModInfo.ModID</c> is the normalised ASCII form.
        /// </summary>
        public static string Describe(List<string> modIds)
        {
            if (modIds == null || modIds.Count == 0) return null;

            return modIds.Count == 1
                ? Tr.T("Restart the game to use the new version of {0}.", modIds[0])
                : Tr.N(modIds.Count, "Restart the game to use the new version of {0} mod.", "Restart the game to use the new versions of {0} mods.");
        }

        /// <summary>
        /// <see cref="Describe(List{string})"/>, worded for switching off when that is all
        /// <paramref name="modIds"/> are (<see cref="OnlyTurnedOff"/>).
        /// </summary>
        public static string Describe(IEnumerable<ModVersionGroup> groups, List<string> modIds)
        {
            if (modIds == null || modIds.Count == 0) return null;
            if (!OnlyTurnedOff(groups, modIds)) return Describe(modIds);

            return modIds.Count == 1
                ? Tr.T("Restart the game to finish switching off {0} (it was loaded at startup).", modIds[0])
                : Tr.N(modIds.Count, "Restart the game to finish switching off {0} mod (it was loaded at startup).", "Restart the game to finish switching off {0} mods (they were loaded at startup).");
        }
    }
}
