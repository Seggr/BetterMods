using System;
using System.Collections.Generic;
using BetterMods.Localization;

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
            string headline = newer
                ? Tr.T("BetterMods updated - restart the game to use it.")
                : Tr.T("BetterMods version changed - restart the game to use it.");

            return new SelfUpdateNotice(
                headline,
                headline + " " + (inWorld ? Tr.T("Don't load another world first.") : Tr.T("Don't load a world first.")),
                inWorld ? Tr.T("Restart before loading another world") : Tr.T("Restart before loading a world"));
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

                return Tr.T("it needs game {0}, and this is {1}", dependency.Value, runningGame); // tr: game versions
            }

            return null;
        }
    }
}
