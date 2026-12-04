using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterMods.Profiles
{
    /// <summary>What happens to one entry of a <c>Profiles</c> array found in <c>bettermods.json</c>.</summary>
    public enum StaleArrayAction
    {
        /// <summary>No file has this Id yet: import it under its own Id.</summary>
        Import,

        /// <summary>Import it, but under a NEW Id - its Id is blank, or an earlier array entry already took it.</summary>
        ImportWithNewId,

        /// <summary>A profile file already has this Id: the file wins and the array entry is left alone.</summary>
        SkipHasFile
    }

    /// <summary>
    /// The pure rules of the one-file-per-profile store (<c>&lt;ModConfig&gt;\BetterMods\Profiles\</c>):
    /// file names, the format version, Id repair and the merge of a <c>Profiles</c> array that an older
    /// build wrote back into <c>bettermods.json</c>. No game types, no I/O - linkable into the test
    /// project (depends only on <see cref="ProfileShareFormat"/>'s slug helpers).
    /// </summary>
    public static class ProfileFileRules
    {
        /// <summary>The per-file format version this build writes (<see cref="ModProfile.FormatVersion"/>).</summary>
        public const int CurrentFormatVersion = 1;

        /// <summary>The only extension the loader reads.</summary>
        public const string Extension = ".json";

        /// <summary>What a deleted profile's file is renamed to end with - never read again.</summary>
        public const string DeletedSuffix = ".deleted";

        /// <summary>
        /// True for a file the loader reads as a profile: ends in <c>.json</c> (case-insensitive), has a
        /// non-empty stem, does not start with <c>.</c>, and has no directory part. Temp files
        /// (<c>x.json.tmp</c>), deleted ones (<c>x.json.deleted</c>) and anything else are ignored.
        /// </summary>
        public static bool IsProfileFileName(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return false;
            if (fileName.IndexOfAny(new[] { '/', '\\' }) >= 0) return false;
            if (fileName.StartsWith(".", StringComparison.Ordinal)) return false;
            if (!fileName.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) return false;

            return fileName.Length > Extension.Length;
        }

        /// <summary>
        /// The file name for a profile called <paramref name="profileName"/> that is not in
        /// <paramref name="taken"/> (case-insensitive): <c>&lt;slug&gt;.json</c>, else
        /// <c>&lt;slug&gt;-2.json</c>, <c>-3</c>, ... - the export's slug and clash rules
        /// (<see cref="ProfileShareFormat.MakeSlug"/>, <see cref="ProfileShareFormat.FreeFileName"/>).
        /// Null only after 1000 clashes.
        /// </summary>
        public static string FileNameFor(string profileName, IEnumerable<string> taken)
        {
            return ProfileShareFormat.FreeFileName(ProfileShareFormat.MakeSlug(profileName), taken);
        }

        /// <summary>
        /// True when <paramref name="fileName"/> is a name <see cref="FileNameFor"/> could have given
        /// <paramref name="profileName"/>: <c>&lt;slug&gt;.json</c> or <c>&lt;slug&gt;-N.json</c> with N &gt;= 2
        /// (case-insensitive). False means the profile was renamed and its file should move.
        /// </summary>
        public static bool FileNameFits(string fileName, string profileName)
        {
            if (!IsProfileFileName(fileName)) return false;

            string stem = fileName.Substring(0, fileName.Length - Extension.Length);
            string slug = ProfileShareFormat.MakeSlug(profileName);

            if (string.Equals(stem, slug, StringComparison.OrdinalIgnoreCase)) return true;
            if (!stem.StartsWith(slug + "-", StringComparison.OrdinalIgnoreCase)) return false;

            string suffix = stem.Substring(slug.Length + 1);
            return suffix.Length > 0 && suffix.Length <= 9 && suffix.All(c => c >= '0' && c <= '9') &&
                   int.TryParse(suffix, out int n) && n >= 2 && suffix[0] != '0';
        }

        /// <summary>
        /// What a deleted profile's file <paramref name="fileName"/> is renamed to:
        /// <c>&lt;file&gt;.deleted</c>, else <c>&lt;file&gt;.2.deleted</c>, <c>.3</c>, ... - the first not in
        /// <paramref name="taken"/> (case-insensitive). Never ends in <c>.json</c>, so the loader skips it.
        /// </summary>
        public static string DeletedFileName(string fileName, IEnumerable<string> taken)
        {
            HashSet<string> used = new HashSet<string>(taken ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            string stem = string.IsNullOrEmpty(fileName) ? "profile" + Extension : fileName;

            string candidate = stem + DeletedSuffix;
            for (int i = 2; used.Contains(candidate); i++) candidate = stem + "." + i + DeletedSuffix;
            return candidate;
        }

        /// <summary>
        /// The format version a profile file is written with: never LOWER than the file's own (a file
        /// from a newer build keeps its number); older or missing (&lt; 1) ones are raised to
        /// <see cref="CurrentFormatVersion"/>.
        /// </summary>
        public static int FormatVersionToWrite(int fileVersion)
        {
            return fileVersion > CurrentFormatVersion ? fileVersion : CurrentFormatVersion;
        }

        /// <summary>
        /// For profiles read from files IN LOAD ORDER (file name order), which need a new Id: a blank
        /// one, or one an EARLIER file already has (the later file gets the new Id). Ids compare
        /// ordinally after trimming. Same length as <paramref name="ids"/>; null input gives an empty array.
        /// </summary>
        public static bool[] NeedsNewId(IList<string> ids)
        {
            if (ids == null) return new bool[0];

            bool[] result = new bool[ids.Count];
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i]?.Trim();
                result[i] = string.IsNullOrEmpty(id) || !seen.Add(id);
            }

            return result;
        }

        /// <summary>
        /// The merge rule for a <c>Profiles</c> array found in <c>bettermods.json</c> - the v6 layout, or
        /// an older build that only knows the array and wrote it back. Per array entry, in order:
        /// <list type="bullet">
        /// <item>an Id a profile FILE already has: <see cref="StaleArrayAction.SkipHasFile"/> - the file
        /// wins, nothing is overwritten;</item>
        /// <item>a blank Id, or one an earlier array entry already imported:
        /// <see cref="StaleArrayAction.ImportWithNewId"/> - never dropped;</item>
        /// <item>otherwise <see cref="StaleArrayAction.Import"/>.</item>
        /// </list>
        /// Ids compare ordinally after trimming. Same length as <paramref name="arrayIds"/>.
        /// </summary>
        public static StaleArrayAction[] PlanStaleArray(IEnumerable<string> fileIds, IList<string> arrayIds)
        {
            if (arrayIds == null) return new StaleArrayAction[0];

            HashSet<string> files = new HashSet<string>(
                (fileIds ?? Enumerable.Empty<string>()).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()),
                StringComparer.Ordinal);
            HashSet<string> imported = new HashSet<string>(StringComparer.Ordinal);

            StaleArrayAction[] result = new StaleArrayAction[arrayIds.Count];
            for (int i = 0; i < arrayIds.Count; i++)
            {
                string id = arrayIds[i]?.Trim();

                if (string.IsNullOrEmpty(id)) result[i] = StaleArrayAction.ImportWithNewId;
                else if (files.Contains(id)) result[i] = StaleArrayAction.SkipHasFile;
                else if (!imported.Add(id)) result[i] = StaleArrayAction.ImportWithNewId;
                else result[i] = StaleArrayAction.Import;
            }

            return result;
        }
    }
}
