using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace BetterMods.Localization
{
    /// <summary>
    /// BetterMods' own translations. The English text is the key, so the source reads as English and English
    /// needs no file. The rules for using it are in <c>src\Localization\README.md</c>.
    /// <para>
    /// Pure: the locale, the embedded files and the game's own translations come in through
    /// <see cref="Configure"/> (<c>TrGame</c> is the only production caller). Until then, and in the tests,
    /// everything is English. No lookup throws, whatever a language file holds: a missing or broken
    /// translation falls back to English. Any thread.
    /// </para>
    /// <para>
    /// Mod lang files cannot do this: at the main menu the game has only its own <c>assets\game\lang</c> loaded.
    /// The locale is asked for on every call, because it can change during a session - so never keep a
    /// translated text in a static or a const.
    /// </para>
    /// </summary>
    public static class Tr
    {
        /// <summary>Between context and text in a language file's key: <c>"verb||Open"</c>.</summary>
        public const string ContextSeparator = "||";

        /// <summary>The embedded map of English text to the game's lang key, read like a language file.</summary>
        public const string GameKeysFile = "game-keys";

        private const string EnglishLocale = "en";

        private static volatile Source source;

        [ThreadStatic]
        private static int englishDepth;

        /// <summary>
        /// Sets where translations come from. <paramref name="locale"/>: the current locale code.
        /// <paramref name="readFile"/>: a file's JSON by name (a locale code or <see cref="GameKeysFile"/>), null
        /// when there is none. <paramref name="gameText"/>: the game's text for a lang key in the CURRENT locale,
        /// null when it has none. <paramref name="warn"/>: a file that cannot be used, once each.
        /// </summary>
        public static void Configure(Func<string> locale, Func<string, string> readFile, Func<string, string> gameText, Action<string> warn)
        {
            source = locale == null || readFile == null ? null : new Source(locale, readFile, gameText, warn);
        }

        /// <summary>Back to plain English.</summary>
        public static void Reset() => source = null;

        /// <summary>
        /// A text. <paramref name="english"/> has to be a literal. With <paramref name="args"/> it is a format
        /// string using only <c>{0}</c>, <c>{1}</c>...; without, it is taken as it is, braces included.
        /// </summary>
        public static string T(string english, params object[] args)
        {
            return Format(Find(english), english, args);
        }

        /// <summary>
        /// A text whose English is ambiguous on its own. <paramref name="context"/> tells the translators which
        /// one it is and never shows.
        /// </summary>
        public static string C(string context, string english, params object[] args)
        {
            return Format(Find(context + ContextSeparator + english), english, args);
        }

        /// <summary>
        /// A counted text: <c>Tr.N(n, "{0} mod", "{0} mods")</c>. <c>{0}</c> is the count, <paramref name="args"/>
        /// start at <c>{1}</c>. The key is <paramref name="other"/>.
        /// </summary>
        public static string N(long count, string one, string other, params object[] args)
        {
            object[] all = new object[1 + (args?.Length ?? 0)];
            all[0] = count;
            args?.CopyTo(all, 1);

            return Format(FindPlural(other, count), count == 1 ? one : other, all);
        }

        /// <summary>Builds a text in English whatever the player's language, for a log line or a file.</summary>
        public static string English(Func<string> build)
        {
            englishDepth++;
            try
            {
                return build();
            }
            finally
            {
                englishDepth--;
            }
        }

        /// <summary>
        /// Builds a message that is both logged and shown: once in English, once in the player's language.
        /// <paramref name="build"/> can run twice, so it may only build text. Another <see cref="TrMessage"/>
        /// passed as an argument inside it comes out in the matching language.
        /// </summary>
        public static TrMessage Both(Func<string> build)
        {
            string english = English(build);
            return new TrMessage(english, Locale() == null ? english : build());
        }

        internal static bool IsEnglishScope => englishDepth > 0;

        // ---------------------------------------------------------------- lookup

        /// <summary>The locale to translate into, or null for English.</summary>
        private static string Locale()
        {
            Source from = source;
            if (from == null || englishDepth > 0) return null;

            try
            {
                string locale = from.Locale();
                return string.IsNullOrEmpty(locale) || locale == EnglishLocale ? null : locale;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The closest language to borrow a missing text from, or null.</summary>
        public static string Neighbour(string locale)
        {
            switch (locale)
            {
                case "es-es": return "es-419";
                case "es-419": return "es-es";
                case "pt-pt": return "pt-br";
                default: return null;
            }
        }

        /// <summary>The translation of <paramref name="key"/>, or null: own file, the game's word, the neighbour's file.</summary>
        private static string Find(string key)
        {
            string locale = Locale();
            Source from = source;
            if (locale == null || from == null || key == null) return null;

            if (from.File(locale).Texts.TryGetValue(key, out string text)) return text;

            text = from.GameWord(key);
            if (text != null) return text;

            string neighbour = Neighbour(locale);
            return neighbour != null && from.File(neighbour).Texts.TryGetValue(key, out text) ? text : null;
        }

        private static string FindPlural(string key, long count)
        {
            string locale = Locale();
            Source from = source;
            if (locale == null || from == null || key == null) return null;

            string text = Form(from.File(locale), locale, key, count);
            if (text != null) return text;

            string neighbour = Neighbour(locale);
            return neighbour != null ? Form(from.File(neighbour), neighbour, key, count) : null;
        }

        private static string Form(TrCatalog file, string language, string key, long count)
        {
            if (!file.Plurals.TryGetValue(key, out Dictionary<string, string> forms)) return null;
            return forms.TryGetValue(PluralRules.Category(language, count), out string text) ? text : null;
        }

        // ---------------------------------------------------------------- formatting

        private static string Format(string translated, string english, object[] args)
        {
            if (args == null || args.Length == 0) return translated ?? english;

            args = Array.ConvertAll(args, arg => arg is TrMessage message ? message.Current : arg);

            if (translated != null)
            {
                try
                {
                    return string.Format(translated, args);
                }
                catch (Exception)
                {
                    // A translation asking for an argument that is not there: English has it right.
                }
            }

            try
            {
                return string.Format(english, args);
            }
            catch (Exception)
            {
                return english;
            }
        }

        // ---------------------------------------------------------------- files

        private sealed class Source
        {
            public readonly Func<string> Locale;

            private readonly Func<string, string> readFile;
            private readonly Func<string, string> gameText;
            private readonly Action<string> warn;
            private readonly ConcurrentDictionary<string, TrCatalog> files = new ConcurrentDictionary<string, TrCatalog>(StringComparer.Ordinal);

            public Source(Func<string> locale, Func<string, string> readFile, Func<string, string> gameText, Action<string> warn)
            {
                Locale = locale;
                this.readFile = readFile;
                this.gameText = gameText;
                this.warn = warn;
            }

            /// <summary>A file, parsed once. Empty when there is none or it is broken.</summary>
            public TrCatalog File(string name) => files.GetOrAdd(name, Load);

            /// <summary>What the game calls it in the current locale, or null.</summary>
            public string GameWord(string key)
            {
                if (gameText == null || !File(GameKeysFile).Texts.TryGetValue(key, out string gameKey)) return null;

                try
                {
                    string text = gameText(gameKey);
                    // Still in English there: the neighbour's file may have it.
                    return string.IsNullOrEmpty(text) || text == key ? null : text;
                }
                catch (Exception)
                {
                    return null;
                }
            }

            private TrCatalog Load(string name)
            {
                try
                {
                    string json = readFile(name);
                    return json == null ? TrCatalog.Empty : TrCatalog.Parse(json);
                }
                catch (Exception e)
                {
                    try
                    {
                        warn?.Invoke("The language file " + name + ".json cannot be used: " + e.Message);
                    }
                    catch (Exception)
                    {
                        // Only a report.
                    }

                    return TrCatalog.Empty;
                }
            }
        }
    }
}
