using System;
using BetterMods.Localization;
using BetterMods.Updates;

namespace BetterMods.Profiles
{
    /// <summary>
    /// Which game version a stored profile is for, and what that means for the running client. Pure -
    /// no game types, no I/O - so it can be linked into the test project.
    /// <para>
    /// A profile records the game version it was made for at <b>major.minor</b>
    /// (<see cref="ModProfile.GameVersion"/>, e.g. <c>"1.22"</c>): 1.22.3 and 1.22.7 share profiles,
    /// 1.22 and 1.23 do not. Both installs read the same <c>bettermods.json</c> by default (one data
    /// folder), so a profile for the other version is HIDDEN here rather than deleted, and can be
    /// migrated into a copy for this version.
    /// </para>
    /// <para>
    /// An EMPTY version is a legacy profile (written before the field existed, by an older build, or
    /// dropped into the folder by hand). It is ADOPTED on load: stamped with the running client's
    /// major.minor (<see cref="AdoptedVersion"/>) and saved, so on a shared data folder whichever client
    /// loads it first claims it. <see cref="IsForClient"/> still shows an empty version everywhere, as a
    /// defensive fallback only (e.g. when the running version could not be read, nothing is stamped).
    /// </para>
    /// </summary>
    public static class ProfileGameVersionRules
    {
        /// <summary>
        /// The tag a profile made on <paramref name="runningGameVersion"/> gets: its major.minor
        /// (<c>"1.22.7"</c> -> <c>"1.22"</c>, <c>"1.23.0-pre.1"</c> -> <c>"1.23"</c>). Empty when the
        /// version is unknown, which stamps nothing.
        /// </summary>
        public static string Tag(string runningGameVersion)
        {
            return ModUpdateRules.MajorMinor(runningGameVersion);
        }

        /// <summary>True for a legacy profile: no version recorded yet (adopted on load, see <see cref="AdoptedVersion"/>).</summary>
        public static bool IsUnknown(string profileGameVersion) => string.IsNullOrWhiteSpace(profileGameVersion);

        /// <summary>
        /// The version a profile carries after loading on a client running
        /// <paramref name="runningGameVersion"/>: a legacy (empty) one is ADOPTED - it gets the running
        /// major.minor; a known one is kept exactly as it is (never re-stamped, never reduced). When the
        /// running version is unknown nothing is stamped and "" stays "". Never null.
        /// </summary>
        public static string AdoptedVersion(string profileGameVersion, string runningGameVersion)
        {
            if (!IsUnknown(profileGameVersion)) return profileGameVersion;
            return Tag(runningGameVersion) ?? "";
        }

        /// <summary>
        /// Whether a profile tagged <paramref name="profileGameVersion"/> is shown on a client running
        /// <paramref name="runningGameVersion"/> (either may be a full version or a major.minor tag).
        /// True when the profile's version is unknown (a defensive fallback: legacy profiles are adopted
        /// on load, so this only holds while the running version itself is unknown), when the running version is unknown (nothing
        /// can be told apart, so nothing is hidden), or when both have the same major.minor
        /// (case-insensitive). False only for a known, different major.minor.
        /// </summary>
        public static bool IsForClient(string profileGameVersion, string runningGameVersion)
        {
            if (IsUnknown(profileGameVersion)) return true;

            string running = Tag(runningGameVersion);
            if (string.IsNullOrEmpty(running)) return true;

            return string.Equals(Tag(profileGameVersion), running, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// True when two game versions are both known and differ at major.minor - the test for a shared
        /// profile file (its <c>gameVersion</c>) or a stored profile that needs migrating. An unknown side
        /// is never a difference.
        /// </summary>
        public static bool IsDifferentGameVersion(string a, string b)
        {
            if (IsUnknown(a) || IsUnknown(b)) return false;
            return !string.Equals(Tag(a), Tag(b), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// <c>"Vintage Story 1.23"</c> for a known version (major.minor only), <c>"an unknown game
        /// version"</c> otherwise. Capped.
        /// </summary>
        public static string Label(string gameVersion)
        {
            string tag = Tag(gameVersion);
            return string.IsNullOrEmpty(tag) ? Tr.T("an unknown game version") : "Vintage Story " + ModUpdateRules.DisplayLine(tag, 20);
        }

        /// <summary><see cref="Label"/> for a log line: English.</summary>
        public static string LogLabel(string gameVersion) => Tr.English(() => Label(gameVersion));

        /// <summary>
        /// The schema version a config file is written back with: never LOWER than what the file
        /// already says. A file written by a newer BetterMods (say v7) keeps v7 when this build (v6)
        /// saves it, so the newer build does not re-run a migration over data it already owns. Older
        /// files are raised to <paramref name="current"/>; a missing or nonsense (&lt; 1) version counts
        /// as old.
        /// </summary>
        public static int SchemaVersionToWrite(int fileVersion, int current)
        {
            return fileVersion > current ? fileVersion : current;
        }
    }
}
