using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BetterMods.Localization;
using BetterMods.Updates;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterMods.Profiles
{
    /// <summary>One mod of a shared profile: its id, the exact version the exporter used, and a display name.</summary>
    public sealed class SharedProfileMod
    {
        public string ModId;
        public string Version;

        /// <summary>Display only, may be empty. Cleaned (any script) and capped on read and write.</summary>
        public string Name = "";
    }

    /// <summary>
    /// A profile as exported for another player: the ENABLED mods with their selected version. The
    /// file never says anything about mods that are off - on import every installed mod the file does
    /// not list is off in the new profile.
    /// </summary>
    public sealed class SharedProfile
    {
        public string Name = "";
        public string Description = "";

        /// <summary>The game version the exporter ran. Informational.</summary>
        public string GameVersion = "";

        /// <summary><c>"BetterMods &lt;version&gt;"</c>. Informational.</summary>
        public string ExportedBy = "";

        public readonly List<SharedProfileMod> Mods = new List<SharedProfileMod>();

        /// <summary>
        /// Set by <see cref="ProfileShareFormat.Parse"/>: entries of the file's <c>mods</c> list that were
        /// dropped - malformed, an unusable id or version, a game-provided or BetterMods entry, or a
        /// second entry for a mod id already listed.
        /// </summary>
        public int SkippedEntries;
    }

    /// <summary>
    /// The shared-profile file format (<c>"format": "bettermods-profile"</c>): parsing, validation and
    /// writing. Pure - no game types, no file system, no UI - so it can be linked into the test project.
    /// <para>
    /// A file arrives from another player (a file someone sent, or the clipboard), so everything read
    /// here is treated as hostile: the text is size-capped before parsing, loaded into a
    /// <see cref="JObject"/> (LINQ to JSON - no type binding, nothing instantiated) with a depth cap,
    /// every string is bounded and cleaned (names and the description keep their script, <c>gameVersion</c>
    /// and <c>exportedBy</c> are reduced to ASCII), every mod id and version must be a plain token
    /// (<see cref="IsValidModId"/>, <see cref="IsValidVersion"/>), and the mod list has a hard cap.
    /// </para>
    /// <para>
    /// Lenient where it is safe to be: unknown fields are ignored, <c>formatVersion</c>,
    /// <c>gameVersion</c> and <c>exportedBy</c> are informational and never reject a file, and bad
    /// entries in <c>mods</c> are skipped and counted (<see cref="SharedProfile.SkippedEntries"/>)
    /// rather than failing the whole file. The <c>format</c> marker is optional, but a DIFFERENT marker
    /// is rejected - that is somebody else's file.
    /// </para>
    /// </summary>
    public static class ProfileShareFormat
    {
        /// <summary>The <c>format</c> marker every exported file carries.</summary>
        public const string FormatName = "bettermods-profile";

        /// <summary>The <c>formatVersion</c> this build writes. Never checked on read.</summary>
        public const int FormatVersion = 1;

        public const string Extension = ".json";

        /// <summary>
        /// Largest accepted text, in characters (after a byte-order mark is dropped) - the clipboard and
        /// a file alike. 1 MiB holds anything <see cref="Serialize"/> can write within
        /// <see cref="MaxMods"/>: an entry is at most ~400 characters indented (a 100-character id, a
        /// 64-character version, an 80-character name that may double when every character needs a
        /// JSON escape), so 2000 entries plus the header stay under ~800K.
        /// </summary>
        public const int MaxChars = 1024 * 1024;

        /// <summary>
        /// A file larger than this cannot hold <see cref="MaxChars"/> characters or fewer in any
        /// encoding the reader accepts (UTF-8 is at most 3 bytes per character, plus a 3-byte mark), so
        /// it is refused without being read.
        /// </summary>
        public const long MaxFileBytes = 3L * MaxChars + 3;

        public const int MaxJsonDepth = 16;

        /// <summary>A <c>mods</c> list longer than this rejects the file.</summary>
        public const int MaxMods = 2000;

        public const int MaxNameLength = 60;
        public const int MaxDescriptionLength = 200;
        public const int MaxModNameLength = 80;
        public const int MaxModIdLength = 100;
        public const int MaxVersionLength = 64;
        public const int MaxInfoLength = 60;
        public const int MaxGeneratedSlugLength = 64;

        /// <summary>The name an import gets when the file has none.</summary>
        public const string DefaultName = "Imported profile";

        /// <summary>
        /// Mod ids never written to or taken from a shared profile: the game-provided mods (always
        /// present, never downloaded) and BetterMods itself (shared by every profile, see
        /// <see cref="SharedModRule"/>).
        /// </summary>
        public static bool IsReservedModId(string modId)
        {
            return ModUpdateRules.IsBundledModId(modId) || SharedModRule.IsShared(modId);
        }

        /// <summary>
        /// A mod id the mod DB can be asked for: 1-100 of A-Z a-z 0-9 _ - . that neither starts nor
        /// ends with a dot (the spec rule, <see cref="ModUpdateRules.IsSpecModId"/>) - so <c>.</c>,
        /// <c>..</c> and the like never become a URL path segment.
        /// </summary>
        public static bool IsValidModId(string modId)
        {
            return ModUpdateRules.IsSpecModId(modId);
        }

        /// <summary>
        /// A version token: 1-64 of A-Z a-z 0-9 . - + _ and nothing else - no whitespace, no <c>@</c>,
        /// no comma, so <c>modid@version</c> stays unambiguous. Wider than the mod DB's own shape on
        /// purpose: a locally built <c>1.0</c> is still a valid entry, it just cannot be downloaded
        /// (<see cref="IsDownloadable"/>).
        /// </summary>
        public static bool IsValidVersion(string version)
        {
            if (string.IsNullOrEmpty(version) || version.Length > MaxVersionLength) return false;

            foreach (char c in version)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '+' || c == '_';
                if (!ok) return false;
            }

            return true;
        }

        /// <summary>True when the exact release can be requested from the mod DB (<see cref="ModUpdateRules.ReleaseSpec"/>).</summary>
        public static bool IsDownloadable(SharedProfileMod mod)
        {
            return mod != null && ModUpdateRules.ReleaseSpec(mod.ModId, mod.Version) != null;
        }

        // ---------------------------------------------------------------- reading

        /// <summary>
        /// Parses a shared profile. Returns null, with <paramref name="error"/> set to a short
        /// reason, when the text (a leading byte-order mark dropped first) is empty, larger than
        /// <see cref="MaxChars"/>, not a JSON object (or nested deeper than <see cref="MaxJsonDepth"/>),
        /// carries a <c>format</c> marker other than <see cref="FormatName"/>, has no <c>mods</c> array,
        /// lists more than <see cref="MaxMods"/> entries, or has entries of which not one can be read
        /// (neither usable nor a well-formed reserved entry). Otherwise returns the profile with every
        /// usable entry (first occurrence of a mod id wins, compared case-insensitively) in file order,
        /// and <see cref="SharedProfile.SkippedEntries"/> counting the rest. An empty <c>mods</c> array,
        /// or one with only reserved entries (plus any unreadable ones), is a valid profile ("nothing
        /// but the game"). Never throws.
        /// </summary>
        public static SharedProfile Parse(string json, out string error)
        {
            error = null;

            try
            {
                // A byte-order mark survives some clipboard round trips; JSON does not allow one, and
                // it is not part of the text the size cap is about.
                json = json?.TrimStart('\uFEFF');

                if (string.IsNullOrWhiteSpace(json))
                {
                    error = Tr.T("the text is empty"); // tr: why an import failed, after a colon
                    return null;
                }

                if (json.Length > MaxChars)
                {
                    error = Tr.T("it is larger than {0} KB", MaxChars / 1024);
                    return null;
                }

                JObject root;
                try
                {
                    using StringReader text = new StringReader(json);
                    using JsonTextReader reader = new JsonTextReader(text)
                    {
                        MaxDepth = MaxJsonDepth,
                        DateParseHandling = DateParseHandling.None,
                        FloatParseHandling = FloatParseHandling.Double
                    };

                    JToken token = JToken.ReadFrom(reader, new JsonLoadSettings
                    {
                        CommentHandling = CommentHandling.Ignore,
                        LineInfoHandling = LineInfoHandling.Ignore,
                        DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Replace
                    });

                    root = token as JObject;

                    // Trailing content after the object would mean this is not one profile file.
                    if (root != null && reader.Read() && reader.TokenType != JsonToken.Comment)
                    {
                        error = Tr.T("it is not a single JSON object");
                        return null;
                    }
                }
                catch (Exception e)
                {
                    error = Tr.T("it is not valid JSON ({0})", ModUpdateRules.DisplayLine(e.Message, 120));
                    return null;
                }

                if (root == null)
                {
                    error = Tr.T("it is not a JSON object");
                    return null;
                }

                JToken formatToken = root["format"];
                if (formatToken != null && formatToken.Type != JTokenType.Null)
                {
                    string format = StringOf(formatToken);
                    if (!string.Equals(format?.Trim(), FormatName, StringComparison.OrdinalIgnoreCase))
                    {
                        error = Tr.T("it is not a BetterMods profile (format \"{0}\")", ModUpdateRules.DisplayLine(format ?? formatToken.Type.ToString(), 40));
                        return null;
                    }
                }

                if (!(root["mods"] is JArray list))
                {
                    error = Tr.T("it has no \"mods\" list"); // tr: "mods" is a field name in the file, keep it
                    return null;
                }

                if (list.Count > MaxMods)
                {
                    error = Tr.N(MaxMods, "it lists more than {0} mod", "it lists more than {0} mods");
                    return null;
                }

                SharedProfile profile = new SharedProfile
                {
                    Name = ModUpdateRules.DisplayLine(StringOf(root["name"]), MaxNameLength),
                    Description = ModUpdateRules.DisplayLine(StringOf(root["description"]), MaxDescriptionLength),
                    GameVersion = ModUpdateRules.AsciiLine(StringOf(root["gameVersion"]), MaxInfoLength),
                    ExportedBy = ModUpdateRules.AsciiLine(StringOf(root["exportedBy"]), MaxInfoLength)
                };

                if (string.IsNullOrEmpty(profile.Name)) profile.Name = DefaultName;

                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int reserved = 0;
                foreach (JToken entry in list)
                {
                    SharedProfileMod mod = ReadEntry(entry);
                    if (mod != null && IsReservedModId(mod.ModId)) reserved++;

                    if (mod == null || IsReservedModId(mod.ModId) || !seen.Add(mod.ModId))
                    {
                        profile.SkippedEntries++;
                        continue;
                    }

                    profile.Mods.Add(mod);
                }

                // Only a list in which not one entry could be read is refused. A well-formed reserved
                // entry (a game mod, BetterMods) is readable - it just needs nothing - so a list of
                // reserved entries, with or without unreadable ones beside them, is a valid profile
                // with no mods, the unreadable ones counted in SkippedEntries.
                if (list.Count > 0 && profile.Mods.Count == 0 && reserved == 0)
                {
                    error = Tr.N(list.Count, "none of its {0} mod entries is usable", "none of its {0} mod entries is usable");
                    return null;
                }

                return profile;
            }
            catch (Exception e)
            {
                // Total by contract; anything unforeseen is still just "unreadable".
                error = Tr.T("it could not be read ({0})", ModUpdateRules.DisplayLine(e.Message, 120));
                return null;
            }
        }

        private static SharedProfileMod ReadEntry(JToken entry)
        {
            if (!(entry is JObject item)) return null;

            string modId = StringOf(item["modid"])?.Trim();
            string version = StringOf(item["version"])?.Trim();
            if (!IsValidModId(modId) || !IsValidVersion(version)) return null;

            return new SharedProfileMod
            {
                ModId = modId,
                Version = version,
                Name = ModUpdateRules.DisplayLine(StringOf(item["name"]), MaxModNameLength)
            };
        }

        // ---------------------------------------------------------------- writing

        /// <summary>
        /// The file text for <paramref name="profile"/>: indented JSON with <c>format</c>,
        /// <c>formatVersion</c>, <c>name</c>, <c>description</c> (only when not empty),
        /// <c>gameVersion</c>, <c>exportedBy</c> and <c>mods</c> (<c>modid</c>, <c>version</c>, and
        /// <c>name</c> when not empty). Deterministic: mods sorted by id (case-insensitive, then
        /// ordinal), every string cleaned and capped exactly as <see cref="Parse"/> would, and entries
        /// <see cref="Parse"/> would drop (invalid, reserved, a repeated id - the first in list order
        /// wins, as in <see cref="Parse"/>) left out. Within <see cref="MaxMods"/> the text always fits
        /// <see cref="MaxChars"/>, so <c>Parse(Serialize(p))</c> succeeds and round-trips; a caller
        /// with more mods than that must check (the export does, by parsing it back). Never throws
        /// for a null profile (an empty one is written).
        /// </summary>
        public static string Serialize(SharedProfile profile)
        {
            profile ??= new SharedProfile();

            string name = ModUpdateRules.DisplayLine(profile.Name, MaxNameLength);
            if (string.IsNullOrEmpty(name)) name = DefaultName;

            JObject root = new JObject
            {
                ["format"] = FormatName,
                ["formatVersion"] = FormatVersion,
                ["name"] = name
            };

            string description = ModUpdateRules.DisplayLine(profile.Description, MaxDescriptionLength);
            if (!string.IsNullOrEmpty(description)) root["description"] = description;

            root["gameVersion"] = ModUpdateRules.AsciiLine(profile.GameVersion, MaxInfoLength);
            root["exportedBy"] = ModUpdateRules.AsciiLine(profile.ExportedBy, MaxInfoLength);

            JArray mods = new JArray();

            // De-duplicated in list order BEFORE sorting, so the first usable entry of an id wins
            // (compared case-insensitively) - exactly what Parse keeps.
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IEnumerable<SharedProfileMod> ordered = (profile.Mods ?? new List<SharedProfileMod>())
                .Where(m => m != null)
                .Select(m => new SharedProfileMod { ModId = m.ModId?.Trim(), Version = m.Version?.Trim(), Name = m.Name })
                .Where(m => IsValidModId(m.ModId) && IsValidVersion(m.Version) && !IsReservedModId(m.ModId))
                .Where(m => seen.Add(m.ModId))
                .ToList()
                .OrderBy(m => m.ModId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.ModId, StringComparer.Ordinal);

            foreach (SharedProfileMod mod in ordered)
            {
                JObject item = new JObject
                {
                    ["modid"] = mod.ModId,
                    ["version"] = mod.Version
                };

                string modName = ModUpdateRules.DisplayLine(mod.Name, MaxModNameLength);
                if (!string.IsNullOrEmpty(modName)) item["name"] = modName;

                mods.Add(item);
            }

            root["mods"] = mods;
            return root.ToString(Formatting.Indented);
        }

        // ---------------------------------------------------------------- file names

        /// <summary>
        /// A file-name stem for a profile name: lower case, spaces to <c>-</c>, everything outside
        /// a-z 0-9 _ - dropped, runs of <c>-</c> collapsed, capped at
        /// <see cref="MaxGeneratedSlugLength"/>. Never empty (<c>profile</c>), never a Windows device
        /// name.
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
            if (result.Length == 0) result = "profile";
            if (ReservedDeviceNames.Contains(result)) result += "-profile";

            return result;
        }

        /// <summary>
        /// The file name for <paramref name="slug"/> that is not in <paramref name="taken"/> (compared
        /// case-insensitively): <c>slug.json</c>, else <c>slug-2.json</c>, <c>slug-3.json</c>, ...
        /// Null after <paramref name="maxAttempts"/> tries.
        /// </summary>
        public static string FreeFileName(string slug, IEnumerable<string> taken, int maxAttempts = 1000)
        {
            HashSet<string> used = new HashSet<string>(taken ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            string stem = string.IsNullOrEmpty(slug) ? "profile" : slug;

            for (int i = 1; i <= maxAttempts; i++)
            {
                string candidate = (i == 1 ? stem : stem + "-" + i) + Extension;
                if (!used.Contains(candidate)) return candidate;
            }

            return null;
        }

        private static readonly HashSet<string> ReservedDeviceNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "con", "prn", "aux", "nul",
            "com0", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9",
            "lpt0", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9"
        };

        // ---------------------------------------------------------------- helpers

        private static string StringOf(JToken token)
        {
            return token is JValue value && value.Type == JTokenType.String ? (string)value.Value : null;
        }
    }
}
