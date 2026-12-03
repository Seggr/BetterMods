using System;
using System.Collections.Generic;

namespace BetterMods.Updates
{
    /// <summary>One mod install the player asked for in a world, waiting for the main menu.</summary>
    public sealed class PendingInstall
    {
        /// <summary>The install id (<c>modidstrs[0]</c>), as <see cref="ModUpdateService.StartDependencyInstall"/> keys on.</summary>
        public string ModId;

        /// <summary>The exact release version to install.</summary>
        public string Version;

        /// <summary>The mod's display name, for the prompt. Falls back to the id when unknown.</summary>
        public string Name;

        /// <summary>Whether the release is tagged for the running game version (informational, for the prompt).</summary>
        public bool Compatible;
    }

    /// <summary>
    /// The session-scoped queue of mod installs requested from the in-game browser.
    /// <para>
    /// Installing refuses while a world is open - the menu's mod list cannot be refreshed there, and a
    /// version swap of a loaded assembly cannot take effect until a restart anyway
    /// (<see cref="ModUpdateService.StartDependencyInstall"/>). So the in-game browser QUEUES the
    /// request here instead; the main-menu mods screen (<c>ModsScreenProfileUi</c>) notices a non-empty
    /// queue and offers to run the queued installs there, where install works.
    /// </para>
    /// <para>
    /// Session-only, not persisted (DES-0026 section 4: persisting across restarts is a later nicety).
    /// Main-thread only, like the catalogs. One entry per mod id - re-queuing a mod replaces its pending
    /// version. Never throws.
    /// </para>
    /// </summary>
    public static class PendingInstalls
    {
        private static readonly List<PendingInstall> queue = new List<PendingInstall>();

        /// <summary>Changes whenever the queue changes, so an open view can poll it.</summary>
        public static int Stamp { get; private set; }

        /// <summary>How many installs are queued right now.</summary>
        public static int Count => queue.Count;

        /// <summary>The queued installs, in the order they were added. Never null.</summary>
        public static IReadOnlyList<PendingInstall> Items => queue;

        /// <summary>
        /// Queues an install, replacing any already queued for the same mod id. Returns false for a
        /// blank id/version. Main thread only. Never throws.
        /// </summary>
        public static bool Add(string modId, string version, string name, bool compatible)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(modId) || string.IsNullOrWhiteSpace(version)) return false;

                string id = modId.Trim();
                queue.RemoveAll(p => p != null && string.Equals(p.ModId, id, StringComparison.OrdinalIgnoreCase));
                queue.Add(new PendingInstall
                {
                    ModId = id,
                    Version = version.Trim(),
                    Name = string.IsNullOrWhiteSpace(name) ? id : name.Trim(),
                    Compatible = compatible
                });

                Stamp++;
                return true;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not queue an install: " + e.Message);
                return false;
            }
        }

        /// <summary>Whether <paramref name="modId"/> already has a queued install.</summary>
        public static bool Contains(string modId)
        {
            if (string.IsNullOrWhiteSpace(modId)) return false;
            return queue.Exists(p => p != null && string.Equals(p.ModId, modId.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>A snapshot of the queued installs. Never null.</summary>
        public static List<PendingInstall> Snapshot()
        {
            return new List<PendingInstall>(queue);
        }

        /// <summary>Empties the queue (after it has been handed to the installer, or abandoned). Main thread.</summary>
        public static void Clear()
        {
            if (queue.Count == 0) return;
            queue.Clear();
            Stamp++;
        }
    }
}
