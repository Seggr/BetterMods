using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using BetterMods.Hook;

namespace BetterMods.Licensing
{
    /// <summary>The license of one copy of a mod, as read from its zip or folder.</summary>
    public sealed class LicenseInfo
    {
        /// <summary>The zip or folder.</summary>
        public string Path;

        /// <summary>Null when the <c>modinfo.json</c> could not be read.</summary>
        public string ModId;

        public string Version = "";

        /// <summary>The mod's display name; its id when it has none.</summary>
        public string Name;

        /// <summary>The <c>side</c> of its <c>modinfo.json</c> as written, or null when it has none.</summary>
        public string Side;

        /// <summary>Null when there is no license to ask about: nothing declared, or <see cref="Problem"/>.</summary>
        public LicenseDeclaration Declaration;

        /// <summary>The license text, line endings normalised. Null without a <see cref="Declaration"/>.</summary>
        public string BaseText;

        /// <summary>The end user agreement, or null when the mod has none.</summary>
        public string AgreementText;

        /// <summary><see cref="LicenseRules.Fingerprint"/>; null without a <see cref="Declaration"/>.</summary>
        public string Fingerprint;

        /// <summary>The <c>dependencies</c> of its <c>modinfo.json</c>, mod id to requested version.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Dependencies = Array.Empty<KeyValuePair<string, string>>();

        /// <summary>Why a license, or the <c>modinfo.json</c>, could not be read (English, for the log), or null.</summary>
        public string Problem;

        /// <summary>The problem is the file access, not the mod: it may be gone the next time.</summary>
        public bool Transient;

        public override string ToString() => (ModId ?? Path) + (string.IsNullOrEmpty(Version) ? "" : " " + Version);
    }

    /// <summary>
    /// Reads a mod's license declaration and its texts from its zip or folder. No game types, and never
    /// throws. The archive is opened shared, as the game may have it open, and nothing is unpacked.
    /// Loose <c>.dll</c> / <c>.cs</c> mods have no <c>modinfo.json</c>, hence no declaration.
    /// </summary>
    public static class LicenseReader
    {
        private const string ModInfoFileName = "modinfo.json";

        /// <summary>One file of the mod by its relative path; null when it is not there.</summary>
        private delegate Stream Opener(string relativePath);

        /// <summary>
        /// Every file of the mod with this relative path when upper and lower case do not count: its real path,
        /// and what opens it.
        /// </summary>
        private delegate List<(string Path, Func<Stream> Open)> Finder(string relativePath);

        public static LicenseInfo Read(string path)
        {
            LicenseInfo info = new LicenseInfo { Path = path };

            try
            {
                string extension = Path.GetExtension(path);
                bool isLooseCode = extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) || extension.Equals(".cs", StringComparison.OrdinalIgnoreCase);
                if (isLooseCode && !Directory.Exists(path)) return info;

                OpenMod(path, (open, _) => Read(info, open));
            }
            catch (InvalidDataException e)
            {
                Fail(info, "the zip cannot be read (" + e.Message + ")", transient: false);
            }
            catch (Exception e)
            {
                Fail(info, "the mod's files cannot be read (" + e.Message + ")", transient: true);
            }

            return info;
        }

        /// <summary>
        /// The texts of <paramref name="info"/>, which has a declaration, for a player of
        /// <paramref name="language"/> (a code of the game). Each text is looked for on its own, and no other
        /// translation is read. Where there is no usable one it is the English text. Never throws.
        /// <para>
        /// The mod may have been updated since <paramref name="info"/> was read. A translation only counts while the
        /// English file next to it still has the text of <paramref name="info"/>, as that is what gets accepted.
        /// </para>
        /// </summary>
        public static LicenseTexts ReadTexts(LicenseInfo info, string language)
        {
            LicenseTexts texts = LicenseTexts.English(info);
            List<string> codes = LicenseTranslationRules.Codes(language);
            if (codes.Count == 0) return texts;

            try
            {
                OpenMod(info.Path, (open, find) =>
                {
                    Translate(texts, texts.License, "baseLicense", codes, open, find);
                    if (texts.Agreement != null) Translate(texts, texts.Agreement, "endUserAgreement", codes, open, find);
                });
            }
            catch (Exception e)
            {
                texts.Failure = "the mod's files cannot be read (" + e.Message + ")";
            }

            return texts;
        }

        /// <summary>Puts the best translation into <paramref name="document"/>. When that one is broken, English stays.</summary>
        private static void Translate(LicenseTexts texts, LicenseDocument document, string field, List<string> codes, Opener open, Finder find)
        {
            foreach (string code in codes)
            {
                string wanted = LicenseTranslationRules.PathFor(document.EnglishFile, code);
                List<(string Path, Func<Stream> Open)> files = wanted == null ? null : find(wanted);
                if (files == null || files.Count == 0) continue;

                if (ReadLicense(open, document.EnglishFile, out _) != document.EnglishText)
                {
                    texts.Failure = "the mod was changed after its license was read";
                    return;
                }

                int chosen = files.Count == 1 ? 0 : files.FindIndex(file => file.Path == wanted);
                string path = chosen < 0 ? wanted : files[chosen].Path;
                string problem = "is there more than once, differing only in upper and lower case";
                string text = chosen < 0 ? null : ReadTranslation(files[chosen].Open, out problem);

                if (problem != null)
                {
                    texts.Problems.Add("the " + field + " translation '" + path + "' " + problem);
                    return;
                }

                document.File = path;
                document.Text = text;
                document.Language = code;
                return;
            }
        }

        private static string ReadTranslation(Func<Stream> open, out string problem)
        {
            try
            {
                return ReadLicense(_ => open(), "", out problem, strict: true);
            }
            catch (InvalidDataException e)
            {
                // Only this entry of the zip: the English one could be read.
                problem = "cannot be unpacked (" + e.Message + ")";
                return null;
            }
        }

        /// <summary>Gives <paramref name="read"/> access to the files of a zip or folder mod. Throws when that is not possible.</summary>
        private static void OpenMod(string path, Action<Opener, Finder> read)
        {
            if (Directory.Exists(path))
            {
                read(relative =>
                {
                    string file = Path.Combine(path, relative);
                    return File.Exists(file) ? OpenShared(file) : null;
                }, relative => FindFiles(path, relative));
                return;
            }

            using FileStream stream = OpenShared(path);
            using ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            read(relative => FindEntry(zip, relative)?.Open(), relative => FindEntries(zip, relative));
        }

        private static void Read(LicenseInfo info, Opener open)
        {
            // The game reads exactly this name, too.
            string modInfo = ReadText(open, ModInfoFileName, LicenseRules.MaxModInfoBytes, out string problem);
            if (problem != null)
            {
                info.Problem = "modinfo.json " + problem;
                return;
            }

            // Not a mod.
            if (modInfo == null) return;

            string strict = LicenseRules.ToStrictJson(modInfo, out problem);
            HookModLocator.ModSource source = strict == null ? null : HookModLocator.ParseModInfo(strict);
            if (source == null)
            {
                info.Problem = problem ?? "modinfo.json has no usable mod id";
                return;
            }

            info.ModId = source.ModId;
            info.Version = source.Version ?? "";
            info.Name = DisplayName(strict) ?? source.ModId;
            info.Side = source.Side;
            info.Dependencies = source.Dependencies;

            LicenseDeclaration declaration = LicenseRules.ParseDeclaration(strict, out problem);
            if (declaration == null)
            {
                info.Problem = problem;
                return;
            }

            string baseText = ReadLicense(open, "baseLicense", declaration.BaseLicense, out problem);
            string agreement = null;
            if (problem == null && declaration.EndUserAgreement != null)
            {
                agreement = ReadLicense(open, "endUserAgreement", declaration.EndUserAgreement, out problem);
            }

            if (problem != null)
            {
                info.Problem = problem;
                return;
            }

            info.Declaration = declaration;
            info.BaseText = baseText;
            info.AgreementText = agreement;
            info.Fingerprint = LicenseRules.Fingerprint(declaration.Type, baseText, agreement);
        }

        private static string ReadLicense(Opener open, string field, string relativePath, out string problem)
        {
            string text = ReadLicense(open, relativePath, out problem);
            if (problem != null) problem = "the " + field + " file '" + relativePath + "' " + problem;
            return text;
        }

        /// <summary>A usable text, line endings normalised; or null, and what is wrong with the file.</summary>
        private static string ReadLicense(Opener open, string relativePath, out string problem, bool strict = false)
        {
            string text = ReadText(open, relativePath, LicenseRules.MaxTextBytes, out problem, strict);
            if (problem == null && text == null) problem = "is not in the mod";
            else if (problem == null && string.IsNullOrWhiteSpace(text)) problem = "is empty";
            else if (problem == null && text.Contains('\0')) problem = "is not a text file";

            return problem == null ? LicenseRules.NormalizeText(text) : null;
        }

        /// <summary>
        /// A whole text file: UTF-8, or UTF-16 with a byte-order mark. Null when there is no such file, or
        /// with <paramref name="problem"/> when it is too large. The size is counted while reading: the one a
        /// zip states need not be true.
        /// <para>
        /// <paramref name="strict"/>: also a problem when the bytes are not in that encoding. Only for translations.
        /// In an English file such bytes become U+FFFD, and that has to stay: it is in the fingerprints players accepted.
        /// </para>
        /// </summary>
        private static string ReadText(Opener open, string relativePath, int maxBytes, out string problem, bool strict = false)
        {
            problem = null;

            using Stream stream = open(relativePath);
            if (stream == null) return null;

            using MemoryStream bytes = new MemoryStream();
            byte[] buffer = new byte[16 * 1024];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (bytes.Length + read > maxBytes)
                {
                    problem = "is larger than " + maxBytes / (1024 * 1024) + " MB";
                    return null;
                }

                bytes.Write(buffer, 0, read);
            }

            if (strict) return Decode(bytes.GetBuffer(), (int)bytes.Length, out problem);

            bytes.Position = 0;
            using StreamReader reader = new StreamReader(bytes, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }

        /// <summary>As <see cref="StreamReader"/> does it, which does not stay strict once it finds a byte-order mark.</summary>
        private static string Decode(byte[] bytes, int length, out string problem)
        {
            problem = null;
            Encoding[] marked =
            {
                // UTF-32 first: its little-endian mark starts with the one of UTF-16.
                new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true),
                new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true),
                new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
                new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true)
            };

            ReadOnlySpan<byte> all = bytes.AsSpan(0, length);
            try
            {
                foreach (Encoding encoding in marked)
                {
                    if (all.StartsWith(encoding.Preamble)) return encoding.GetString(all.Slice(encoding.Preamble.Length));
                }

                return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(all);
            }
            catch (DecoderFallbackException)
            {
                problem = "is not valid UTF-8, so it has to be saved again as UTF-8";
                return null;
            }
        }

        /// <summary>
        /// The entry with exactly this name, or the only one that differs just in upper and lower case, so a
        /// declaration that works from a folder on Windows also works from the zip made of it.
        /// </summary>
        private static ZipArchiveEntry FindEntry(ZipArchive zip, string relativePath)
        {
            ZipArchiveEntry exact = zip.GetEntry(relativePath);
            if (exact != null || relativePath == ModInfoFileName) return exact;

            ZipArchiveEntry similar = null;
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                if (!IsNamed(entry, relativePath)) continue;
                if (similar != null) return null;
                similar = entry;
            }

            return similar;
        }

        private static List<(string Path, Func<Stream> Open)> FindEntries(ZipArchive zip, string relativePath)
        {
            List<(string, Func<Stream>)> found = new List<(string, Func<Stream>)>();
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                if (IsNamed(entry, relativePath)) found.Add((entry.FullName.Replace('\\', '/'), entry.Open));
            }

            return found;
        }

        private static bool IsNamed(ZipArchiveEntry entry, string relativePath)
        {
            return string.Equals(entry.FullName.Replace('\\', '/'), relativePath, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Compares the names itself, folders included: not every file system ignores case.</summary>
        private static List<(string Path, Func<Stream> Open)> FindFiles(string root, string relativePath)
        {
            List<string> found = new List<string> { "" };
            string[] names = relativePath.Split('/');

            for (int i = 0; i < names.Length; i++)
            {
                List<string> next = new List<string>();
                foreach (string parent in found)
                {
                    string folder = Path.Combine(root, parent);
                    foreach (string entry in i < names.Length - 1 ? Directory.EnumerateDirectories(folder) : Directory.EnumerateFiles(folder))
                    {
                        string name = Path.GetFileName(entry);
                        if (name.Equals(names[i], StringComparison.OrdinalIgnoreCase)) next.Add(parent.Length == 0 ? name : parent + "/" + name);
                    }
                }

                found = next;
            }

            return found.ConvertAll<(string, Func<Stream>)>(file => (file, () => OpenShared(Path.Combine(root, file))));
        }

        private static string DisplayName(string strictJson)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(strictJson);

                string name = null;
                foreach (JsonProperty property in document.RootElement.EnumerateObject())
                {
                    if (property.Name.Equals("name", StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String)
                    {
                        name = property.Value.GetString();
                    }
                }

                return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static void Fail(LicenseInfo info, string problem, bool transient)
        {
            info.Declaration = null;
            info.Problem = problem;
            info.Transient = transient;
        }

        private static FileStream OpenShared(string file)
        {
            return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
    }
}
