using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterMods.Profiles
{
    /// <summary>
    /// The copies of one mod installed this session that the game's mod list does not hold yet, and
    /// the full set of copies on disk that follows from it. It says what is INSTALLED, never what is
    /// selected. Pure - paths are only compared, and the caller says which exist.
    /// <para>
    /// Every copy is tracked, by path: two installs in one world leave two files the list does not
    /// know, and a choice made then has to cover both.
    /// </para>
    /// </summary>
    public sealed class UnlistedCopies
    {
        /// <summary>Path to <c>modid@version</c>, in install order.</summary>
        private readonly List<KeyValuePair<string, string>> copies = new List<KeyValuePair<string, string>>();

        /// <summary>A file was just installed. The same path again replaces the earlier copy. Blanks are ignored.</summary>
        public void Add(string key, string path)
        {
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(path)) return;

            copies.RemoveAll(copy => SamePath(copy.Key, path));
            copies.Add(new KeyValuePair<string, string>(path, key));
        }

        /// <summary>
        /// The key of every copy on disk, once each: those in <paramref name="listed"/> (path to key,
        /// what the game's mod list holds now), then the unlisted ones. <paramref name="exceptPath"/> is
        /// left out - the file just installed, when the question is what was there before it.
        /// <para>
        /// Forgets an unlisted copy once its OWN file is listed under its key, or is gone, and for no
        /// other reason: a reload that missed it, or an empty <paramref name="listed"/> because the
        /// list cannot be read, keeps it.
        /// </para>
        /// </summary>
        public List<string> InstalledKeys(
            IEnumerable<KeyValuePair<string, string>> listed, Func<string, bool> exists, string exceptPath = null)
        {
            List<KeyValuePair<string, string>> known = (listed ?? Enumerable.Empty<KeyValuePair<string, string>>())
                .Where(copy => !string.IsNullOrWhiteSpace(copy.Key) && !string.IsNullOrWhiteSpace(copy.Value))
                .ToList();

            copies.RemoveAll(copy => !exists(copy.Key) || known.Any(other =>
                SamePath(other.Key, copy.Key) && string.Equals(other.Value, copy.Value, StringComparison.Ordinal)));

            // A listed path that was installed over since is the newer, unlisted copy.
            return known
                .Where(copy => exists(copy.Key) && !copies.Any(newer => SamePath(newer.Key, copy.Key)))
                .Concat(copies)
                .Where(copy => !SamePath(copy.Key, exceptPath))
                .Select(copy => copy.Value)
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }

        private static bool SamePath(string a, string b)
        {
            return a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
