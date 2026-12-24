using System;
using System.Collections.Generic;

namespace BetterMods.Licensing
{
    /// <summary>One text of a license: the English one, which is what gets accepted, and the one for the player's language.</summary>
    public sealed class LicenseDocument
    {
        /// <summary>The file the mod declares.</summary>
        public string EnglishFile;

        public string EnglishText;

        /// <summary>The file of <see cref="Text"/>; <see cref="EnglishFile"/> when there is no translation.</summary>
        public string File;

        /// <summary>The translation, line endings normalised; <see cref="EnglishText"/> when there is none.</summary>
        public string Text;

        /// <summary>
        /// The code in the translation's file name, lower case: <c>pt</c> can stand in for <c>pt-br</c>. Null when
        /// <see cref="Text"/> is the English one.
        /// </summary>
        public string Language;

        public static LicenseDocument English(string file, string text)
        {
            return new LicenseDocument { EnglishFile = file, EnglishText = text, File = file, Text = text };
        }
    }

    /// <summary>The texts of one license for one language, each with a translation or without. See <see cref="LicenseReader.ReadTexts"/>.</summary>
    public sealed class LicenseTexts
    {
        public LicenseDocument License;

        /// <summary>The end user agreement, or null when the mod has none.</summary>
        public LicenseDocument Agreement;

        /// <summary>Translations that are there but cannot be used, for the mod's author (English, for the log).</summary>
        public readonly List<string> Problems = new List<string>();

        /// <summary>Why a translation could not be looked for, which is not the author's doing (English, for the log), or null.</summary>
        public string Failure;

        /// <summary>The English texts of <paramref name="info"/>, which has a declaration.</summary>
        public static LicenseTexts English(LicenseInfo info)
        {
            return new LicenseTexts
            {
                License = LicenseDocument.English(info.Declaration.BaseLicense, info.BaseText),
                Agreement = info.AgreementText == null ? null : LicenseDocument.English(info.Declaration.EndUserAgreement, info.AgreementText)
            };
        }
    }

    /// <summary>
    /// Which file of a mod is the translation of a license text: the one next to the English file with the
    /// game's language code before the extension. Nothing declares it. Pure.
    /// </summary>
    public static class LicenseTranslationRules
    {
        private const string EnglishCode = "en";

        /// <summary>
        /// The codes to look for, best first: the player's language, then for a regional code its base language
        /// (<c>pt-br</c>, <c>pt</c>), never another region. Empty for English.
        /// </summary>
        /// <param name="language">The game's language code; null or empty counts as English.</param>
        public static List<string> Codes(string language)
        {
            List<string> codes = new List<string>();
            string code = (language ?? "").Trim().ToLowerInvariant();

            while (code.Length > 0 && code != EnglishCode)
            {
                codes.Add(code);
                code = code.Substring(0, Math.Max(0, code.LastIndexOf('-')));
            }

            return codes;
        }

        /// <summary>
        /// The path of a translation: <c>docs/EULA.md</c> to <c>docs/EULA.de.md</c>, <c>LICENSE</c> to
        /// <c>LICENSE.de</c>, and <c>LICENSE.en.txt</c> to <c>LICENSE.de.txt</c>. Null when that is no usable path.
        /// </summary>
        /// <param name="englishPath">The declared file, a checked path.</param>
        /// <param name="code">One of <see cref="Codes"/>.</param>
        public static string PathFor(string englishPath, string code)
        {
            int start = englishPath.LastIndexOf('/') + 1;
            string stem = englishPath.Substring(start);
            string extension = "";

            // A dot in front is part of the name. "LICENSE.en" has no extension, but a code.
            int dot = stem.LastIndexOf('.');
            if (dot > 0 && !IsEnglish(stem.Substring(dot)))
            {
                extension = stem.Substring(dot);
                stem = stem.Substring(0, dot);
                dot = stem.LastIndexOf('.');
            }

            if (dot > 0 && IsEnglish(stem.Substring(dot))) stem = stem.Substring(0, dot);
            return LicenseRules.ValidatePath(englishPath.Substring(0, start) + stem + "." + code + extension, out _);
        }

        private static bool IsEnglish(string suffix) => suffix.Equals("." + EnglishCode, StringComparison.OrdinalIgnoreCase);
    }
}
