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

        public static LicenseInfo Read(string path)
        {
            LicenseInfo info = new LicenseInfo { Path = path };

            try
            {
                if (Directory.Exists(path))
                {
                    Read(info, relative =>
                    {
                        string file = Path.Combine(path, relative);
                        return File.Exists(file) ? OpenShared(file) : null;
                    });
                    return info;
                }

                string extension = Path.GetExtension(path);
                if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) || extension.Equals(".cs", StringComparison.OrdinalIgnoreCase)) return info;

                using FileStream stream = OpenShared(path);
                using ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
                Read(info, relative => FindEntry(zip, relative)?.Open());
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
            string text = ReadText(open, relativePath, LicenseRules.MaxTextBytes, out problem);
            if (problem == null && text == null) problem = "is not in the mod";
            else if (problem == null && string.IsNullOrWhiteSpace(text)) problem = "is empty";
            else if (problem == null && text.Contains('\0')) problem = "is not a text file";

            if (problem == null) return LicenseRules.NormalizeText(text);

            problem = "the " + field + " file '" + relativePath + "' " + problem;
            return null;
        }

        /// <summary>
        /// A whole text file: UTF-8, or UTF-16 with a byte-order mark. Null when there is no such file, or
        /// with <paramref name="problem"/> when it is too large. The size is counted while reading: the one a
        /// zip states need not be true.
        /// </summary>
        private static string ReadText(Opener open, string relativePath, int maxBytes, out string problem)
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

            bytes.Position = 0;
            using StreamReader reader = new StreamReader(bytes, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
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
                if (!string.Equals(entry.FullName.Replace('\\', '/'), relativePath, StringComparison.OrdinalIgnoreCase)) continue;
                if (similar != null) return null;
                similar = entry;
            }

            return similar;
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
