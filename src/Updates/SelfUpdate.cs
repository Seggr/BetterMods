using System;
using BetterMods.Profiles;

namespace BetterMods.Updates
{
    /// <summary>
    /// The "restart to use the other BetterMods version" notice, for both surfaces. Reads the shared
    /// state (<see cref="SharedModRule"/>), so it is the same whichever profile is viewed, and
    /// <see cref="LoadedModVersions.NeedsRestart(string, bool, string)"/> alone decides whether there
    /// is one: selecting the running version again clears it.
    /// </summary>
    public static class SelfUpdate
    {
        /// <summary>
        /// BetterMods installed a version of itself, or changed which one is selected, in this process.
        /// Never reset. A file or setting changed by anything else does not count: it cannot be told
        /// from one that was there before.
        /// </summary>
        public static bool Changed { get; private set; }

        /// <summary>
        /// Goes up with every choice about BetterMods' version or whether it is on, and every
        /// <see cref="NoteChange"/>. Unlike the settings, it also shows a choice made and taken back,
        /// and a version picked while BetterMods is off, which is only remembered. Main thread only.
        /// </summary>
        public static int Choices { get; private set; }

        /// <summary>See <see cref="Changed"/>.</summary>
        public static void NoteChange()
        {
            Changed = true;
            Choices++;
        }

        /// <summary>See <see cref="Choices"/>.</summary>
        public static void NoteChoice()
        {
            Choices++;
        }

        /// <summary>
        /// The notice to show, or null when no restart is needed or it cannot be told. From
        /// <see cref="NextSelfLoad"/>, as <see cref="RestartGate"/> reads it for a singleplayer world,
        /// and with nothing to fall back on, so the two agree. Never throws.
        /// </summary>
        public static SelfUpdateNotice Notice(bool inWorld)
        {
            try
            {
                if (!NextSelfLoad.TryRead(out string selected, out string _)) return null;
                if (!LoadedModVersions.NeedsRestart(SharedModRule.ModId, selected != null, selected)) return null;

                bool newer = ModUpdateRules.CompareVersions(selected, LoadedModVersions.ResidentVersion(SharedModRule.ModId)) > 0;
                return SelfUpdateRules.Notice(newer, inWorld);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not work out whether BetterMods needs a restart: {0}", e.Message);
                return null;
            }
        }
    }
}
