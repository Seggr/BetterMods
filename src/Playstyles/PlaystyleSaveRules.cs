using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace BetterMods.Playstyles
{
    /// <summary>
    /// Which file a saved playstyle goes into. Pure - no game types, no file system - so it can be
    /// linked into the test project.
    /// <para>
    /// The file name is only a derived, ASCII form of the playstyle's name, and many names share one:
    /// every name without a Latin letter or digit gives <c>playstyle</c>. So a file name in use never
    /// means "the same playstyle" - only an equal stored NAME does (<see cref="Place"/>).
    /// </para>
    /// </summary>
    public static class PlaystyleSaveRules
    {
        public const string Extension = ".vsplaystyle";

        public const int MaxGeneratedSlugLength = 64;

        private const int MaxAttempts = 1000;

        private static readonly string[] ReservedDeviceNames =
        {
            "con", "prn", "aux", "nul",
            "com0", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
            "lpt0", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"
        };

        public static bool IsReservedDeviceName(string slug)
        {
            return slug != null && ReservedDeviceNames.Contains(slug.ToLowerInvariant());
        }

        /// <summary>
        /// The file-name stem for a display name: lower case, spaces to <c>-</c>, everything outside
        /// A-Z a-z 0-9 _ - dropped, runs of <c>-</c> collapsed, capped at 64. Never empty, never a
        /// device name. NOT unique: see <see cref="Place"/>.
        /// </summary>
        public static string MakeSlug(string name)
        {
            StringBuilder slug = new StringBuilder();
            foreach (char raw in name ?? "")
            {
                char c = char.ToLowerInvariant(raw);
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_')
                {
                    slug.Append(c);
                }
                else if ((c == '-' || char.IsWhiteSpace(c)) && slug.Length > 0 && slug[slug.Length - 1] != '-')
                {
                    slug.Append('-');
                }
            }

            string result = slug.ToString().Trim('-', '_');
            if (result.Length > MaxGeneratedSlugLength) result = result.Substring(0, MaxGeneratedSlugLength).Trim('-', '_');
            if (result.Length == 0) result = "playstyle";
            if (IsReservedDeviceName(result)) result += "-playstyle";

            return result;
        }

        /// <summary>True when the two names are the same playstyle to the player: equal trimmed, any case.</summary>
        public static bool SameName(string a, string b)
        {
            return string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The file-name stem to save <paramref name="name"/> under, and the preset that replaces, if any.
        /// A writable preset with the same stored name is replaced, whatever its file is called (its own
        /// slug first, then the shortest). Otherwise the name's slug is used, or its first free
        /// <c>-2</c>, <c>-3</c>, ... - a file that is read-only, unreadable or another playstyle's is
        /// never touched. Null when there is no free name.
        /// </summary>
        /// <param name="files">The presets read from the folder.</param>
        /// <param name="taken">Every file name in the folder.</param>
        public static string Place(string name, IEnumerable<PlaystyleFile> files, IEnumerable<string> taken, out PlaystyleFile replaces)
        {
            HashSet<string> used = new HashSet<string>(taken ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            string slug = MakeSlug(name);

            replaces = (files ?? Enumerable.Empty<PlaystyleFile>())
                .Where(f => f?.Slug != null && !f.ReadOnly && SameName(f.Name, name) && used.Contains(f.Slug + Extension))
                .OrderByDescending(f => string.Equals(f.Slug, slug, StringComparison.OrdinalIgnoreCase))
                .ThenBy(f => f.Slug.Length)
                .ThenBy(f => f.Slug, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (replaces != null) return replaces.Slug;

            for (int n = 1; n < MaxAttempts; n++)
            {
                string candidate = n == 1 ? slug : slug + "-" + n;
                if (!used.Contains(candidate + Extension)) return candidate;
            }

            return null;
        }
    }
}
