using System;

namespace BetterMods.Localization
{
    /// <summary>
    /// The CLDR cardinal plural rules of the languages BetterMods ships, for whole numbers only (BetterMods
    /// only ever counts things). Pure. A language not listed uses the English rule.
    /// </summary>
    public static class PluralRules
    {
        public const string Zero = "zero";
        public const string One = "one";
        public const string Two = "two";
        public const string Few = "few";
        public const string Many = "many";
        public const string Other = "other";

        private static readonly string[] OtherOnly = { Other };
        private static readonly string[] OneOther = { One, Other };
        private static readonly string[] OneFewOther = { One, Few, Other };
        private static readonly string[] OneFewMany = { One, Few, Many };
        private static readonly string[] AllForms = { Zero, One, Two, Few, Many, Other };

        /// <summary>
        /// The forms a language file gives for each counted text. CLDR's extra forms that whole numbers
        /// never reach (Slavic fractions) or only from a million up (Romance "many") are left out on purpose.
        /// </summary>
        public static string[] Forms(string language)
        {
            switch (language)
            {
                case "ja":
                case "ko":
                case "th":
                case "vi":
                case "zh-cn":
                case "zh-tw":
                    return OtherOnly;

                case "cs":
                case "lt":
                case "sk":
                case "sr":
                    return OneFewOther;

                case "be":
                case "pl":
                case "ru":
                case "uk":
                    return OneFewMany;

                case "ar":
                    return AllForms;

                default:
                    return OneOther;
            }
        }

        /// <summary>The form for <paramref name="count"/>; always one of <see cref="Forms"/>.</summary>
        public static string Category(string language, long count)
        {
            // Through ulong, so long.MinValue has an absolute value too.
            ulong n = count < 0 ? (ulong)(-(count + 1)) + 1 : (ulong)count;
            ulong ten = n % 10;
            ulong hundred = n % 100;
            bool few = ten >= 2 && ten <= 4 && !(hundred >= 12 && hundred <= 14);

            switch (language)
            {
                case "ja":
                case "ko":
                case "th":
                case "vi":
                case "zh-cn":
                case "zh-tw":
                    return Other;

                case "cs":
                case "sk":
                    return n == 1 ? One : n >= 2 && n <= 4 ? Few : Other;

                case "pl":
                    return n == 1 ? One : few ? Few : Many;

                case "be":
                case "ru":
                case "uk":
                    return ten == 1 && hundred != 11 ? One : few ? Few : Many;

                case "sr":
                    return ten == 1 && hundred != 11 ? One : few ? Few : Other;

                case "lt":
                    if (ten == 0 || (hundred >= 11 && hundred <= 19)) return Other;
                    return ten == 1 ? One : Few;

                case "ar":
                    if (n <= 2) return n == 0 ? Zero : n == 1 ? One : Two;
                    return hundred >= 11 ? Many : hundred >= 3 ? Few : Other;

                case "fr":
                case "pt-br":
                    return n <= 1 ? One : Other;

                case "is":
                    return ten == 1 && hundred != 11 ? One : Other;

                default:
                    return n == 1 ? One : Other;
            }
        }

        /// <summary>
        /// The language uses "one" for the number 1 and nothing else, so that form may spell the number out
        /// ("a mod"). Elsewhere it also covers 0 (French) or 21, 31... (Russian) and has to print it.
        /// </summary>
        public static bool OneMeansExactlyOne(string language)
        {
            return Array.IndexOf(Forms(language), One) >= 0 && Category(language, 0) != One && Category(language, 21) != One;
        }

        /// <summary>
        /// The form is used for a single number, so its text may leave the number out: "zero" and "two" always
        /// are, "one" in most languages.
        /// </summary>
        public static bool MeansOneNumber(string language, string form)
        {
            return form == Zero || form == Two || (form == One && OneMeansExactlyOne(language));
        }
    }
}
