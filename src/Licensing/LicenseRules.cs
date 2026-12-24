using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BetterMods.Hook;
using BetterMods.Startup;
using Newtonsoft.Json.Linq;

namespace BetterMods.Licensing
{
    /// <summary>A mod's <c>license</c> block, usable: a type, and paths inside the mod (<c>/</c> separated).</summary>
    public sealed class LicenseDeclaration
    {
        public string Type;
        public string BaseLicense;

        /// <summary>Null when the mod has none.</summary>
        public string EndUserAgreement;
    }

    /// <summary>What BetterMods knows about the license of one copy of a mod.</summary>
    public enum LicenseStatus
    {
        /// <summary>The mod declares no license to accept.</summary>
        NotDeclared,

        /// <summary>The player accepted exactly this license.</summary>
        Accepted,

        /// <summary>The player never accepted a license of this mod.</summary>
        NotAccepted,

        /// <summary>The player accepted another license of this mod, not this one.</summary>
        Changed,

        /// <summary>The declaration, its texts or the acceptance records cannot be read. Nothing is asked.</summary>
        Unreadable
    }

    /// <summary>
    /// The rules of the mod license prompts: which block of a <c>modinfo.json</c> declares a license, the
    /// fingerprint that decides whether it changed, and which installed copies the game would load. Pure;
    /// the files are read by <see cref="LicenseReader"/>. The author's side is in <c>docs\LICENSE-PROMPTS.md</c>.
    /// </summary>
    public static class LicenseRules
    {
        /// <summary>Largest license or agreement text that is read, in bytes.</summary>
        public const int MaxTextBytes = 1024 * 1024;

        /// <summary>Largest <c>modinfo.json</c> that is read, in bytes. The game has no limit; this only stops a broken or hostile file.</summary>
        public const int MaxModInfoBytes = 16 * 1024 * 1024;

        // ---------------------------------------------------------------- the declaration

        /// <summary>
        /// A <c>modinfo.json</c> as the game reads it, rewritten as strict JSON. The game uses Newtonsoft, which
        /// also takes single quotes and unquoted names: such a mod loads, so its license counts. Null, with
        /// <paramref name="problem"/>, when Newtonsoft cannot read it either. Never throws.
        /// <para>
        /// Id, name and version become the text that is in the file, and dependency versions what the game makes
        /// of them: an unquoted 1.10 is version "1.10", but as a dependency "1.1".
        /// </para>
        /// <para>
        /// The startup hook reads strict JSON only (it has no Newtonsoft yet), and does not early-load a mod it
        /// cannot read. So nothing it does load is read differently here.
        /// </para>
        /// </summary>
        public static string ToStrictJson(string modInfoJson, out string problem)
        {
            problem = null;
            try
            {
                string text = (modInfoJson ?? "").TrimStart('\uFEFF');
                using Newtonsoft.Json.JsonTextReader reader = new Newtonsoft.Json.JsonTextReader(new StringReader(text))
                {
                    DateParseHandling = Newtonsoft.Json.DateParseHandling.None
                };
                JObject root = JObject.Load(reader);

                // As in the game, only comments may follow.
                while (reader.Read())
                {
                }

                KeepTexts(root, Newtonsoft.Json.JsonConvert.DeserializeObject<ModInfoTexts>(text));

                // Half a surrogate pair is fine for Newtonsoft and not for System.Text.Json.
                return Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(root.ToString(Newtonsoft.Json.Formatting.None)));
            }
            catch (Newtonsoft.Json.JsonException e)
            {
                problem = "modinfo.json cannot be read (" + e.Message + ")";
                return null;
            }
            catch (ArgumentException e)
            {
                // A dependency version that is no plain value. The game does not load the mod either.
                problem = "modinfo.json cannot be read (" + e.Message + ")";
                return null;
            }
        }

        /// <summary>The members that <c>ModInfo</c> has as strings: Newtonsoft fills those with a number as it is written.</summary>
        private sealed class ModInfoTexts
        {
            public string ModID { get; set; }

            public string Name { get; set; }

            public string Version { get; set; }
        }

        /// <summary>A <see cref="JObject"/> holds numbers, so 1.10 has become 1.1 in <paramref name="root"/>.</summary>
        private static void KeepTexts(JObject root, ModInfoTexts texts)
        {
            foreach (JProperty property in root.Properties())
            {
                if (IsNamed(property, nameof(ModInfoTexts.ModID))) property.Value = JValue.CreateString(texts.ModID);
                else if (IsNamed(property, nameof(ModInfoTexts.Name))) property.Value = JValue.CreateString(texts.Name);
                else if (IsNamed(property, nameof(ModInfoTexts.Version))) property.Value = JValue.CreateString(texts.Version);
                else if (IsNamed(property, "dependencies") && property.Value is JObject dependencies)
                {
                    // ModInfo.DependenciesConverter goes through a JObject as well (1.22.8).
                    foreach (JProperty dependency in dependencies.Properties()) dependency.Value = JValue.CreateString((string)dependency.Value);
                }
            }
        }

        private static bool IsNamed(JProperty property, string name) => property.Name.Equals(name, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Reads the license block of a <c>modinfo.json</c>: <c>custom.license</c>, or the legacy top-level
        /// <c>license</c> when there is none. Property names in any case, the last match wins, as Newtonsoft
        /// reads the rest of the file. A <c>custom.license</c> that is there wins even when it is broken.
        /// <para>
        /// Null with a null <paramref name="problem"/>: nothing declared. Null with one: declared, unusable,
        /// and why (English, for the author, in the log), or the file cannot be read at all. A top-level <c>license</c> that is not an object is
        /// not a declaration: that key never meant anything to the game, and a mod may well put a name in it.
        /// Never throws.
        /// </para>
        /// </summary>
        public static LicenseDeclaration ParseDeclaration(string modInfoJson, out string problem)
        {
            problem = null;
            if (string.IsNullOrWhiteSpace(modInfoJson)) return null;

            string strict = ToStrictJson(modInfoJson, out problem);
            if (strict == null) return null;

            try
            {
                using JsonDocument document = JsonDocument.Parse(strict);
                JsonElement root = document.RootElement;

                if (Find(root, "custom") is { ValueKind: JsonValueKind.Object } custom && Find(custom, "license") is { } block)
                {
                    if (block.ValueKind == JsonValueKind.Object) return Read(block, "custom.license", out problem);

                    problem = "custom.license is not an object";
                    return null;
                }

                if (Find(root, "license") is { ValueKind: JsonValueKind.Object } legacy) return Read(legacy, "license", out problem);
                return null;
            }
            catch (JsonException e)
            {
                // JavaScript that is not JSON at all, such as "undefined".
                problem = "modinfo.json cannot be read (" + e.Message + ")";
                return null;
            }
        }

        private static LicenseDeclaration Read(JsonElement block, string where, out string problem)
        {
            LicenseDeclaration declaration = new LicenseDeclaration();

            if (!ReadText(block, "type", where, out declaration.Type, out problem)) return null;
            if (declaration.Type == null)
            {
                problem = where + ".type is missing";
                return null;
            }

            if (!ReadPath(block, "baseLicense", where, out declaration.BaseLicense, out problem)) return null;
            if (declaration.BaseLicense == null)
            {
                problem = where + ".baseLicense is missing";
                return null;
            }

            return ReadPath(block, "endUserAgreement", where, out declaration.EndUserAgreement, out problem) ? declaration : null;
        }

        /// <summary>A trimmed text, null when it is absent, null or blank. False when it is not a text at all.</summary>
        private static bool ReadText(JsonElement block, string name, string where, out string value, out string problem)
        {
            value = null;
            problem = null;

            if (Find(block, name) is not { } element) return true;
            if (element.ValueKind != JsonValueKind.String)
            {
                problem = where + "." + name + " is not a text";
                return false;
            }

            string text = element.GetString();
            value = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
            return true;
        }

        private static bool ReadPath(JsonElement block, string name, string where, out string path, out string problem)
        {
            path = null;
            if (!ReadText(block, name, where, out string text, out problem)) return false;
            if (text == null) return true;

            path = ValidatePath(text, out string reason);
            if (path != null) return true;

            problem = where + "." + name + " " + reason;
            return false;
        }

        /// <summary>
        /// A path from a mod author, checked before anything is opened with it: relative, inside the mod,
        /// with <c>/</c> between folders, and every part a plain file name on every platform (the same test
        /// as for the entries of BetterMods' own archive). Null and why when it is not.
        /// </summary>
        public static string ValidatePath(string path, out string reason)
        {
            if (HookZipUnpacker.ValidateName(path, out bool isDirectory, out reason) == null) return null;
            if (!isDirectory) return path;

            reason = "is a folder";
            return null;
        }

        /// <summary>The last property called <paramref name="name"/> in any case, or null when there is none or it is null.</summary>
        private static JsonElement? Find(JsonElement parent, string name)
        {
            JsonElement? found = null;
            foreach (JsonProperty property in parent.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) found = property.Value;
            }

            return found is { ValueKind: JsonValueKind.Null } ? null : found;
        }

        // ---------------------------------------------------------------- the fingerprint

        /// <summary>
        /// What the player accepts, as one value: the type and both texts, not the mod's version or the file
        /// names, so an update that keeps its license is not asked about again. Line endings and a leading
        /// byte-order mark do not count. Every field is written with its length, so no two different
        /// licenses can add up to the same input.
        /// </summary>
        public static string Fingerprint(string type, string baseText, string agreementText)
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(Encoding.ASCII.GetBytes("bettermods-license-1\n"));

            foreach (string field in new[] { type?.Trim(), baseText, agreementText })
            {
                // -1: no such field, which is not the same as an empty one.
                byte[] bytes = field == null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(NormalizeText(field));
                byte[] length = new byte[4];
                BinaryPrimitives.WriteInt32LittleEndian(length, field == null ? -1 : bytes.Length);

                hash.AppendData(length);
                hash.AppendData(bytes);
            }

            return "sha256:" + Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }

        /// <summary>The text without a byte-order mark and with <c>\n</c> line endings.</summary>
        public static string NormalizeText(string text)
        {
            return (text ?? "").TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n');
        }

        // ---------------------------------------------------------------- decisions

        /// <summary>Whether the player has to be asked before a copy with this status is used.</summary>
        public static bool MustAsk(LicenseStatus status) => status == LicenseStatus.NotAccepted || status == LicenseStatus.Changed;

        /// <summary>
        /// The copies the game would load, one per mod id, chosen as it chooses: the newest one that is not
        /// switched off (<c>modid@version</c> or the bare id in <paramref name="disabled"/>). Where no
        /// enabled copy is newer than all others it is not known which one the game takes, so all of them
        /// are returned.
        /// </summary>
        public static List<T> WillLoad<T>(IEnumerable<T> copies, ICollection<string> disabled, Func<T, string> modIdOf, Func<T, string> versionOf)
            where T : class
        {
            Dictionary<string, List<T>> enabled = new Dictionary<string, List<T>>(StringComparer.OrdinalIgnoreCase);
            List<string> order = new List<string>();

            foreach (T copy in copies ?? new List<T>())
            {
                string modId = copy == null ? null : modIdOf(copy);
                if (string.IsNullOrEmpty(modId) || HookModLocator.IsDisabled(disabled, modId, versionOf(copy))) continue;

                if (!enabled.TryGetValue(modId, out List<T> same))
                {
                    enabled[modId] = same = new List<T>();
                    order.Add(modId);
                }

                same.Add(copy);
            }

            List<T> result = new List<T>();
            foreach (string modId in order)
            {
                T newest = HookModLocator.PickNewest(enabled[modId], versionOf);
                if (newest != null) result.Add(newest);
                else result.AddRange(enabled[modId]);
            }

            return result;
        }

        /// <summary>
        /// The copies this client would load, as far as is known before a join. New in 1.23
        /// (<c>ModLoader.LoadMods</c>): on someone else's server (<paramref name="onServer"/>) a mod whose <c>side</c>
        /// does not include the client is switched off. In singleplayer such a mod counts, as the game's own server
        /// loads it. So does one whose side cannot be read.
        /// <para>
        /// The side is checked on the newest copy only. The game first switches off copies of another version than
        /// the server's (<c>SystemModHandler</c>), so an older one can load after all. The server's list is not known
        /// yet here: <c>LicenseGate.OnWorldStarted</c> asks about that copy, once it is loaded.
        /// </para>
        /// </summary>
        public static List<LicenseInfo> WillLoad(IEnumerable<LicenseInfo> copies, ICollection<string> disabled, bool onServer)
        {
            List<LicenseInfo> loading = WillLoad(copies, disabled, copy => copy.ModId, copy => copy.Version);
            return onServer ? loading.FindAll(copy => EarlyLoadRules.IncludesClient(copy.Side) != false) : loading;
        }
    }
}
