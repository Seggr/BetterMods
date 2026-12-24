using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using BetterMods.Config;
using BetterMods.Localization;

namespace BetterMods.Licensing
{
    /// <summary>One license the player accepted.</summary>
    public sealed class LicenseRecord
    {
        public string ModId;

        /// <summary><see cref="LicenseRules.Fingerprint"/> of what was accepted.</summary>
        public string Fingerprint;

        public string LicenseType;

        /// <summary>The version it was shown for. Only information: another version with the same license is covered.</summary>
        public string ModVersion;

        /// <summary>UTC, ISO 8601.</summary>
        public string AcceptedUtc;

        /// <summary>
        /// The language code of the translation of the license that was shown; null for the English text. Only
        /// information: the English texts are what was accepted.
        /// </summary>
        public string LicenseLanguage;

        /// <summary>The same for the end user agreement. Null as well when there is none.</summary>
        public string AgreementLanguage;
    }

    /// <summary>
    /// The accepted licenses, <c>license-acceptances.json</c>. Every license a mod was accepted with is kept,
    /// not only the last, so going back to an older version does not ask again.
    /// <para>
    /// The file is read again whenever it changed, and right before it is written, so two running games do
    /// not undo each other's entries. A file that is not (wholly) usable is copied aside before it is
    /// replaced; one that cannot be read at all is not written either. An acceptance that
    /// could not be saved still counts until the game is closed, and is written with the next one.
    /// </para>
    /// <para>Free of game types. Any thread. Never throws.</para>
    /// </summary>
    public sealed class LicenseRecords
    {
        private const int FormatVersion = 1;

        private readonly object sync = new object();
        private readonly string path;
        private readonly Func<DateTime> utcNow;
        private readonly Action<string> log;
        private readonly Func<string, string, TrMessage> write;

        private List<LicenseRecord> saved = new List<LicenseRecord>();
        private readonly List<LicenseRecord> unsaved = new List<LicenseRecord>();

        private (DateTime Written, long Length)? readStamp;
        private bool loaded;
        private bool unreadable;
        private bool damaged;

        /// <summary>The damaged file that a copy was made of already, so a write that fails again and again makes only one.</summary>
        private (DateTime Written, long Length)? preserved;

        /// <param name="path">The file. Its folder is created when something is saved.</param>
        /// <param name="utcNow">The clock.</param>
        /// <param name="log">Takes each problem with the file, in English, once.</param>
        /// <param name="write">Replaces the file by a text; null, or what went wrong. Without it, atomically on disk.</param>
        public LicenseRecords(string path, Func<DateTime> utcNow, Action<string> log, Func<string, string, TrMessage> write = null)
        {
            this.write = write ?? ((file, text) => ConfigFileIo.WriteAtomically(file, text, out TrMessage problem) ? null : problem);
            this.path = path;
            this.utcNow = utcNow;
            this.log = log;
        }

        /// <summary>
        /// <see cref="LicenseStatus.Accepted"/>, <see cref="LicenseStatus.Changed"/> or
        /// <see cref="LicenseStatus.NotAccepted"/> - or <see cref="LicenseStatus.Unreadable"/> when the file is
        /// there but cannot be read, unless this license was accepted since the game started.
        /// </summary>
        public LicenseStatus StatusOf(string modId, string fingerprint)
        {
            lock (sync)
            {
                Refresh(force: false);

                bool known = false;
                foreach (List<LicenseRecord> records in new[] { unsaved, saved })
                {
                    foreach (LicenseRecord record in records)
                    {
                        if (!SameMod(record.ModId, modId)) continue;
                        if (string.Equals(record.Fingerprint, fingerprint, StringComparison.OrdinalIgnoreCase)) return LicenseStatus.Accepted;
                        known = true;
                    }
                }

                if (unreadable) return LicenseStatus.Unreadable;
                return known ? LicenseStatus.Changed : LicenseStatus.NotAccepted;
            }
        }

        /// <summary>
        /// Records that the player accepted <paramref name="info"/>'s license. False, with
        /// <paramref name="error"/>, when it could not be saved: it then holds only until the game is closed.
        /// </summary>
        /// <param name="info">The license.</param>
        /// <param name="error">Why it could not be saved.</param>
        /// <param name="shown">The texts the player was shown; null for the English ones.</param>
        public bool Accept(LicenseInfo info, out TrMessage error, LicenseTexts shown = null)
        {
            error = null;

            lock (sync)
            {
                unsaved.Add(new LicenseRecord
                {
                    ModId = info.ModId,
                    Fingerprint = info.Fingerprint,
                    LicenseType = info.Declaration?.Type,
                    ModVersion = info.Version,
                    AcceptedUtc = utcNow().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                    LicenseLanguage = shown?.License.Language,
                    AgreementLanguage = shown?.Agreement?.Language
                });

                Refresh(force: true);
                if (unreadable)
                {
                    error = Tr.Both(() => Tr.T("the record of accepted licenses cannot be read"));
                    return false;
                }

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
                    if (damaged) PreserveDamaged();
                }
                catch (Exception e)
                {
                    error = TrMessage.Raw(e.Message);
                    return false;
                }

                List<LicenseRecord> all = new List<LicenseRecord>(saved);
                foreach (LicenseRecord record in unsaved)
                {
                    if (!all.Exists(r => SameMod(r.ModId, record.ModId) && string.Equals(r.Fingerprint, record.Fingerprint, StringComparison.OrdinalIgnoreCase)))
                    {
                        all.Add(record);
                    }
                }

                error = write(path, Serialize(all));
                if (error != null) return false;

                saved = all;
                unsaved.Clear();
                damaged = false;
                readStamp = Stamp();
                return true;
            }
        }

        // ---------------------------------------------------------------- the file

        private void Refresh(bool force)
        {
            (DateTime, long)? stamp = Stamp();
            if (loaded && !force && !unreadable && stamp.Equals(readStamp)) return;

            string text;
            try
            {
                text = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
            }
            catch (Exception e)
            {
                // What was read before stays: it is the best that is known.
                if (!unreadable) log?.Invoke("The record of accepted licenses, " + path + ", cannot be read, so no license is asked for until it can: " + e.Message);
                unreadable = true;
                loaded = true;
                return;
            }

            bool wasDamaged = damaged;
            saved = text == null ? new List<LicenseRecord>() : Parse(text, out damaged);
            if (text == null) damaged = false;
            unreadable = false;
            loaded = true;
            readStamp = stamp;

            if (damaged && !wasDamaged)
            {
                log?.Invoke("The record of accepted licenses, " + path + ", is damaged; " + saved.Count +
                            " entries could be read. It is kept under another name when the next license is accepted.");
            }
        }

        private (DateTime, long)? Stamp()
        {
            try
            {
                FileInfo file = new FileInfo(path);
                return file.Exists ? (file.LastWriteTimeUtc, file.Length) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Copies the damaged file aside. The original stays until the new file replaces it: should that fail, its
        /// usable entries still count. The first copy keeps the plain name: it is the closest to whatever went wrong.
        /// </summary>
        private void PreserveDamaged()
        {
            (DateTime, long)? stamp = Stamp();
            if (stamp == null || stamp.Equals(preserved)) return;

            string target = path + ".corrupt";
            for (int i = 2; File.Exists(target); i++) target = path + "." + i.ToString(CultureInfo.InvariantCulture) + ".corrupt";

            File.Copy(path, target);
            preserved = stamp;
            log?.Invoke("The damaged record of accepted licenses was kept as " + target + ".");
        }

        // ---------------------------------------------------------------- the format

        /// <summary>
        /// Every usable entry of the file. <paramref name="damaged"/>: something in it was not usable, so
        /// writing the result back would lose it.
        /// </summary>
        public static List<LicenseRecord> Parse(string json, out bool damaged)
        {
            List<LicenseRecord> records = new List<LicenseRecord>();
            damaged = true;

            try
            {
                using JsonDocument document = JsonDocument.Parse(
                    (json ?? "").TrimStart('\uFEFF'),
                    new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });

                if (document.RootElement.ValueKind != JsonValueKind.Object ||
                    !document.RootElement.TryGetProperty("acceptances", out JsonElement list) || list.ValueKind != JsonValueKind.Array)
                {
                    return records;
                }

                damaged = false;
                foreach (JsonElement item in list.EnumerateArray())
                {
                    bool unusable = false;
                    LicenseRecord record = item.ValueKind != JsonValueKind.Object ? null : new LicenseRecord
                    {
                        ModId = Text(item, "modId", ref unusable),
                        Fingerprint = Text(item, "fingerprint", ref unusable),
                        LicenseType = Text(item, "licenseType", ref unusable),
                        ModVersion = Text(item, "modVersion", ref unusable),
                        AcceptedUtc = Text(item, "acceptedUtc", ref unusable),
                        LicenseLanguage = Text(item, "licenseLanguage", ref unusable),
                        AgreementLanguage = Text(item, "agreementLanguage", ref unusable)
                    };

                    if (string.IsNullOrWhiteSpace(record?.ModId) || string.IsNullOrWhiteSpace(record.Fingerprint)) unusable = true;
                    else records.Add(record);

                    damaged |= unusable;
                }
            }
            catch (Exception e) when (e is JsonException || e is ArgumentException || e is InvalidOperationException)
            {
                damaged = true;
            }

            return records;
        }

        public static string Serialize(IReadOnlyList<LicenseRecord> records)
        {
            using MemoryStream stream = new MemoryStream();
            using (Utf8JsonWriter json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                json.WriteStartObject();
                json.WriteNumber("version", FormatVersion);
                json.WriteStartArray("acceptances");
                foreach (LicenseRecord record in records)
                {
                    json.WriteStartObject();
                    json.WriteString("modId", record.ModId);
                    json.WriteString("fingerprint", record.Fingerprint);
                    json.WriteString("licenseType", record.LicenseType);
                    json.WriteString("modVersion", record.ModVersion);
                    json.WriteString("acceptedUtc", record.AcceptedUtc);
                    if (record.LicenseLanguage != null) json.WriteString("licenseLanguage", record.LicenseLanguage);
                    if (record.AgreementLanguage != null) json.WriteString("agreementLanguage", record.AgreementLanguage);
                    json.WriteEndObject();
                }

                json.WriteEndArray();
                json.WriteEndObject();
            }

            return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
        }

        private static string Text(JsonElement item, string name, ref bool unusable)
        {
            try
            {
                return item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            }
            catch (InvalidOperationException)
            {
                // Valid JSON, but not a text: half of a surrogate pair, written as an escape.
                unusable = true;
                return null;
            }
        }

        private static bool SameMod(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
