using System;
using System.Collections.Generic;

namespace BetterMods.Updates
{
    /// <summary>What to say while the selected BetterMods version is not the running one. ASCII only.</summary>
    public sealed class SelfUpdateNotice
    {
        public SelfUpdateNotice(string headline, string full, string shortText)
        {
            Headline = headline;
            Full = full;
            Short = shortText;
        }

        /// <summary>What changed and that a restart is needed - the lead of an install summary.</summary>
        public string Headline { get; }

        /// <summary><see cref="Headline"/> plus the warning not to load a world first.</summary>
        public string Full { get; }

        /// <summary>One short line, for a window with no room for <see cref="Full"/>.</summary>
        public string Short { get; }
    }

    /// <summary>
    /// The rules of updating BetterMods with BetterMods. Pure - no game types. Whether a restart is
    /// needed is NOT decided here: that is <c>LoadedModVersions.NeedsRestart</c>.
    /// </summary>
    public static class SelfUpdateRules
    {
        /// <summary>
        /// The restart text. <paramref name="newer"/> is false for an older version and for one that
        /// cannot be compared, so a rollback is never called an update.
        /// </summary>
        public static SelfUpdateNotice Notice(bool newer, bool inWorld)
        {
            string headline = (newer ? "BetterMods updated" : "BetterMods version changed") + " - restart the game to use it.";
            string world = inWorld ? "another world" : "a world";

            return new SelfUpdateNotice(
                headline,
                headline + " Don't load " + world + " first.",
                "Restart before loading " + world);
        }

        /// <summary>
        /// Why an archive with these <paramref name="dependencies"/> (id to minimum version) cannot run
        /// on <paramref name="runningGame"/>, or null when every <c>game</c> requirement is met or there
        /// is none. <paramref name="satisfies"/> (required, provided) is the game's own version test,
        /// <c>DependencyRules.Satisfies</c>.
        /// </summary>
        public static string GameRequirementProblem(
            IEnumerable<KeyValuePair<string, string>> dependencies, string runningGame, Func<string, string, bool> satisfies)
        {
            if (dependencies == null) return null;

            foreach (KeyValuePair<string, string> dependency in dependencies)
            {
                if (!string.Equals(dependency.Key?.Trim(), "game", StringComparison.OrdinalIgnoreCase)) continue;
                if (satisfies(dependency.Value, runningGame)) continue;

                return "it needs game " + dependency.Value + ", and this is " + runningGame;
            }

            return null;
        }
    }
}
