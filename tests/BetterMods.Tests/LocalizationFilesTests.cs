using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterMods.Localization;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// The real source and language files: every language a player can choose in the game has a file, and every
    /// file is right and complete. Strings.ps1 lists and fills in what is missing.
    /// </summary>
    public class LocalizationFilesTests
    {
        private static readonly string Root = FindRoot();
        private static readonly Lazy<TrKeys> Source = new Lazy<TrKeys>(() => TrKeys.FromRepository(Root));

        private static readonly string LangFolder = Path.Combine(Root, "src", "Localization", "lang");

        /// <summary>
        /// The game's language selector (assets\game\lang\languages.json) of every supported game version together,
        /// without English. Written out here on purpose, not taken from <see cref="TrKeys.Languages"/>, so that a
        /// language cannot be dropped there unnoticed. When a game version adds a language, add it here and follow
        /// "Adding a language" in src\Localization\README.md.
        /// </summary>
        private static readonly string[] SelectorLanguages =
        {
            "ar",     // Arabic
            "be",     // Belarusian
            "bg",     // Bulgarian; 1.22 only, 1.23 dropped it
            "cs",     // Czech
            "da",     // Danish
            "de",     // German
            "eo",     // Esperanto
            "es-419", // Spanish (Latin America)
            "es-es",  // Spanish (Spain)
            "fi",     // Finnish
            "fr",     // French
            "hu",     // Hungarian
            "is",     // Icelandic
            "it",     // Italian
            "ja",     // Japanese
            "ko",     // Korean
            "lt",     // Lithuanian
            "nl",     // Dutch
            "no",     // Norwegian
            "pl",     // Polish
            "pt-br",  // Portuguese (Brazil)
            "pt-pt",  // Portuguese (Portugal)
            "ru",     // Russian
            "sk",     // Slovak
            "sr",     // Serbian
            "sv-se",  // Swedish
            "th",     // Thai
            "tr",     // Turkish
            "uk",     // Ukrainian
            "vi",     // Vietnamese
            "zh-cn",  // Chinese (Simplified)
            "zh-tw"   // Chinese (Traditional)
        };

        /// <summary>The files that exist. Languages without one are reported once, by <see cref="Every_selector_language_has_a_file"/>.</summary>
        public static IEnumerable<object[]> LanguageFiles => FileNames().Select(f => new object[] { Path.GetFileNameWithoutExtension(f) });

        private static IEnumerable<string> FileNames() => Directory.GetFiles(LangFolder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal);

        private static string ReadLanguage(string language) => File.ReadAllText(Path.Combine(LangFolder, language + ".json"));

        [Fact]
        public void Every_call_can_be_extracted()
        {
            Assert.Empty(Source.Value.Errors);
            Assert.NotEmpty(Source.Value.Keys);
        }

        [Fact]
        public void The_supported_languages_are_the_games()
        {
            Assert.Equal(SelectorLanguages, TrKeys.Languages);
        }

        [Fact]
        public void Every_selector_language_has_a_file()
        {
            string[] missing = SelectorLanguages.Select(l => l + ".json").Except(FileNames()).Select(Path.GetFileNameWithoutExtension).ToArray();
            Assert.True(missing.Length == 0,
                missing.Length + " language(s) of the game's language selector have no src\\Localization\\lang\\<code>.json: " + string.Join(" ", missing)
                + ". For each, run tools\\Localization\\Strings.ps1 -Language <code>, translate the file it writes and put it in with -Merge.");
        }

        [Fact]
        public void The_folder_holds_no_file_for_an_unsupported_language()
        {
            Assert.Empty(FileNames().Except(TrKeys.Languages.Select(l => l + ".json")));
        }

        [Theory]
        [MemberData(nameof(LanguageFiles))]
        public void Language_file_is_right(string language)
        {
            Assert.Empty(Source.Value.Check(language, ReadLanguage(language)));
        }

        /// <summary>Texts the game has a word for (game-keys.json) may be left out; Strings.ps1 checks that it has one in that language.</summary>
        [Theory]
        [MemberData(nameof(LanguageFiles))]
        public void Language_file_is_complete(string language)
        {
            Dictionary<string, string> gameWords = TrCatalog.Parse(File.ReadAllText(Path.Combine(Root, "src", "Localization", "game-keys.json"))).Texts;
            string[] missing = Source.Value.Missing(ReadLanguage(language)).Select(k => k.Key).Where(k => !gameWords.ContainsKey(k)).ToArray();
            Assert.True(missing.Length == 0,
                language + ".json lacks " + missing.Length + " text(s): " + string.Join(", ", missing.Take(5).Select(k => "\"" + k + "\"")) + (missing.Length > 5 ? ", ..." : "")
                + ". Run tools\\Localization\\Strings.ps1 -Language " + language + ", translate the file it writes and put it in with -Merge.");
        }

        /// <summary>The player changes the site list under "Settings" on the BetterMods card; no text sends anyone to the key in bettermods.json.</summary>
        [Fact]
        public void No_text_names_the_TrustedLinkHosts_key()
        {
            const string Key = nameof(Profiles.BetterModsConfig.TrustedLinkHosts);
            Assert.DoesNotContain(Source.Value.Keys, k => k.Key.Contains(Key) || k.One?.Contains(Key) == true);
            Assert.DoesNotContain(FileNames(), f => File.ReadAllText(Path.Combine(LangFolder, f)).Contains(Key));
        }

        [Fact]
        public void Game_words_are_plain_texts()
        {
            TrCatalog map = TrCatalog.Parse(File.ReadAllText(Path.Combine(Root, "src", "Localization", "game-keys.json")));
            Assert.NotEmpty(map.Texts);
            Assert.Empty(map.Plurals);
            Assert.Empty(map.Duplicates);
            Assert.DoesNotContain(map.Texts.Keys, key => key.Contains('{'));
        }

        internal static string FindRoot()
        {
            for (DirectoryInfo folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
            {
                if (File.Exists(Path.Combine(folder.FullName, "BetterMods.sln"))) return folder.FullName;
            }

            throw new DirectoryNotFoundException("BetterMods.sln not found above " + AppContext.BaseDirectory);
        }
    }

    /// <summary>The tool itself, on made-up source and files.</summary>
    public class TrKeysTests
    {
        private static TrKeys Scan(string statements)
        {
            TrKeys keys = new TrKeys();
            keys.AddFile("a.cs", "class A { void M(int n, string x) {\n" + statements + "\n} }");
            return keys;
        }

        [Fact]
        public void Finds_texts_contexts_and_plurals()
        {
            TrKeys keys = Scan("Tr.T(\"Save\");\nLocalization.Tr.T(\"a \" + \"{0}\", x);\nTr.C(\"verb\", \"Open\"); // tr: button; max 9\n// tr: a count\nTr.N(n, \"{0} mod\", \"{0} mods\");\nTr.T(\"Save\");");
            Assert.Empty(keys.Errors);
            Assert.Equal(new[] { "Save", "a {0}", "verb||Open", "{0} mods" }, keys.Keys.Select(k => k.Key));
            Assert.Equal(new[] { "a.cs:2", "a.cs:7" }, keys.Find("Save").Used);
            Assert.Equal(9, keys.Find("verb||Open").Max);
            Assert.Equal("a count", keys.Find("{0} mods").Note);
            Assert.Equal("{0} mod", keys.Find("{0} mods").One);
        }

        [Theory]
        [InlineData("Tr.T(x);")]
        [InlineData("Tr.T($\"a {n}\");")]
        [InlineData("Tr.T(n > 1 ? \"a\" : \"b\");")]
        [InlineData("Tr.C(x, \"a\");")]
        [InlineData("Tr.N(n, \"a\", x);")]
        [InlineData("Use(Tr.T);")]
        [InlineData("Tr.T(\"a {0}\");")]
        [InlineData("Tr.T(\"a\", x);")]
        [InlineData("Tr.T(\"a {1}\", x);")]
        [InlineData("Tr.T(\"a {0:N0}\", x);")]
        [InlineData("Tr.T(\"a || b\");")]
        [InlineData("Tr.T(\"\");")]
        [InlineData("Tr.N(n, \"{0} mod\", \"{0} mods\", x);")]
        [InlineData("Tr.T(\"{0} mods\", x); Tr.N(n, \"{0} mod\", \"{0} mods\");")]
        [InlineData("Tr.N(n, \"a mod\", \"{0} mods\"); Tr.N(n, \"{0} mod\", \"{0} mods\");")]
        public void Refuses_what_it_cannot_extract(string statement)
        {
            Assert.Single(Scan(statement).Errors);
        }

        [Theory]
        [InlineData("de", "{\"Hi {0}\": \"Hallo {0}\", \"<b>a</b> \": \"<b>ä</b> \", \"{0} mods\": {\"one\": \"ein Mod\", \"other\": \"{0} Mods\"}}", 0)]
        [InlineData("de", "{", 1)]
        [InlineData("de", "[]", 1)]
        [InlineData("de", "{\"nope\": \"x\"}", 1)]
        [InlineData("de", "{\"Hi {0}\": \"Hallo\"}", 1)]
        [InlineData("de", "{\"Hi {0}\": \"Hallo {1}\"}", 1)]
        [InlineData("de", "{\"Hi {0}\": \"Hallo {0:N0}\"}", 2)]
        [InlineData("de", "{\"Hi {0}\": \"Hallo {0} & <3\"}", 2)]
        [InlineData("de", "{\"Hi {0}\": \"Hallo {0} \\ud83d\\ude00\"}", 1)]
        [InlineData("de", "{\"<b>a</b> \": \"<i>a</i> \"}", 1)]
        [InlineData("de", "{\"<b>a</b> \": \"<b>a</b>\"}", 1)]
        [InlineData("de", "{\"Hi {0}\": \"{0}\", \"Hi {0}\": \"{0}!\"}", 1)]
        [InlineData("de", "{\"{0} mods\": \"{0} Mods\"}", 1)]
        [InlineData("de", "{\"Hi {0}\": {\"other\": \"{0}\"}}", 1)]
        [InlineData("ru", "{\"{0} mods\": {\"one\": \"{0} а\", \"few\": \"{0} б\", \"many\": \"{0} в\"}}", 0)]
        [InlineData("ru", "{\"{0} mods\": {\"one\": \"один\", \"few\": \"{0} б\", \"many\": \"{0} в\"}}", 1)]
        [InlineData("ru", "{\"{0} mods\": {\"one\": \"{0} а\", \"other\": \"{0} б\"}}", 1)]
        [InlineData("de", "{\"Hi {0}\": \"\"}", 0)]
        public void Checks_a_language_file(string language, string json, int problems)
        {
            TrKeys keys = Scan("Tr.T(\"Hi {0}\", x); Tr.T(\"<b>a</b> \"); Tr.N(n, \"{0} mod\", \"{0} mods\");");
            Assert.Equal(problems, keys.Check(language, json).Count);
        }

        /// <summary>Invisible characters and Arabic presentation forms; the character stands inside the text, so nothing else is wrong.</summary>
        [Theory]
        [InlineData("200B")] // zero width space
        [InlineData("200F")] // right-to-left mark
        [InlineData("202B")] // right-to-left embedding
        [InlineData("2067")] // right-to-left isolate
        [InlineData("FEFF")] // byte order mark
        [InlineData("00AD")] // soft hyphen
        [InlineData("FB50")] // Arabic presentation forms A, first and last
        [InlineData("FDFF")]
        [InlineData("FE8D")] // Arabic presentation forms B: alef, lam-alef
        [InlineData("FEFC")]
        public void Refuses_a_character_the_game_cannot_show(string code)
        {
            TrKeys keys = Scan("Tr.T(\"Hi {0}\", x);");
            Assert.Contains("U+" + code, Assert.Single(keys.Check("ar", "{\"Hi {0}\": \"\\u0645\\u" + code + "\\u0631 {0}\"}")));
        }

        [Fact]
        public void Accepts_plain_arabic_letters()
        {
            // Letters, a vowel mark, the lengthening stroke, an Arabic digit, comma and question mark.
            TrKeys keys = Scan("Tr.T(\"Hi {0}\", x);");
            Assert.Empty(keys.Check("ar", "{\"Hi {0}\": \"\\u0645\\u064E\\u0631\\u0640\\u062D\\u0628\\u0627\\u060C {0} \\u0663\\u061F\"}"));
        }

        [Theory]
        [InlineData("ar", "zero one two few many other", "", 0)]
        [InlineData("ar", "zero one two few many other", "zero", 0)]
        [InlineData("ar", "zero one two few many other", "one", 0)]
        [InlineData("ar", "zero one two few many other", "two", 0)]
        [InlineData("ar", "zero one two few many other", "few", 1)]
        [InlineData("ar", "zero one two few many other", "many", 1)]
        [InlineData("ar", "zero one two few many other", "other", 1)]
        [InlineData("ar", "one two few many other", "", 1)]
        [InlineData("ar", "zero two few many other", "", 1)]
        [InlineData("ar", "zero one few many other", "", 1)]
        [InlineData("ar", "zero one two many other", "", 1)]
        [InlineData("ar", "zero one two few other", "", 1)]
        [InlineData("ar", "zero one two few many", "", 1)]
        [InlineData("lt", "one few other", "", 0)]
        [InlineData("lt", "one few other", "one", 1)] // also 21, 31...
        [InlineData("sr", "one few other", "one", 1)]
        [InlineData("th", "other", "", 0)]
        [InlineData("th", "one other", "", 1)]
        public void Checks_the_plural_forms(string language, string forms, string withoutTheNumber, int problems)
        {
            string json = "{\"{0} mods\": {" + string.Join(", ", forms.Split(' ').Select(f => "\"" + f + "\": \"" + (f == withoutTheNumber ? "x" : "{0} x") + "\"")) + "}}";
            Assert.Equal(problems, Scan("Tr.N(n, \"{0} mod\", \"{0} mods\");").Check(language, json).Count);
        }

        [Fact]
        public void Blank_gives_the_arabic_forms_in_order()
        {
            string blank = TrKeys.Blank("ar", Scan("Tr.N(n, \"{0} mod\", \"{0} mods\");").Keys);
            Assert.Equal("{\n  \"{0} mods\": {\n    \"zero\": \"\",\n    \"one\": \"\",\n    \"two\": \"\",\n    \"few\": \"\",\n    \"many\": \"\",\n    \"other\": \"\"\n  }\n}\n", blank);
        }

        [Theory]
        [InlineData("\\u0E17\\u0E35\\u0E48\\u0E19\\u0E35\\u0E48\\u0E01", 0)]       // 3 letters, 4 marks (U+0E35, U+0E48)
        [InlineData("\\u0E17\\u0E35\\u0E48\\u0E19\\u0E35\\u0E48\\u0E01\\u0E01", 1)] // 4 letters
        [InlineData("abc", 0)]
        [InlineData("abcd", 1)]
        public void Marks_above_a_letter_take_no_room(string text, int tooLong)
        {
            Assert.Equal(tooLong, Scan("Tr.T(\"b\"); // tr: max 3").TooLong("{\"b\": \"" + text + "\"}").Count);
        }

        [Theory]
        [InlineData("composer.AddSmallButton(\"Save it\", x);", "AddSmallButton")]
        [InlineData("x?.SetNewText(\"Done\");", "SetNewText")]
        [InlineData("composer.AddStaticText(b ? \"On now\" : Tr.T(\"Off\"), x);", "AddStaticText")]
        [InlineData("composer.AddStaticText(x ?? (\"None yet\"));", "AddStaticText")]
        [InlineData("composer.AddStaticText(\"Text: \" + name, x);", "AddStaticText")]
        [InlineData("composer.AddStaticText($\"Page {n}\", x);", "AddStaticText")]
        [InlineData("composer.AddStaticText(\"<b>All mods</b>\", x);", "AddStaticText")]
        [InlineData("Use(new ModCardButton(\"Go\"));", "ModCardButton")]
        [InlineData("button.Tooltip = \"Help\";", "Tooltip")]
        [InlineData("Use(new Row { Tooltip = \"Help\" });", "Tooltip")]
        public void Finds_a_text_shown_without_Tr(string statement, string call)
        {
            string error = Assert.Single(Scan(statement).Errors);
            Assert.StartsWith("a.cs:2: " + call + " shows ", error);
            Assert.EndsWith(" without Tr", error);
        }

        [Theory]
        [InlineData("composer.AddSmallButton(Tr.T(\"Save it\"), x);")]
        [InlineData("composer.AddStaticText(b ? Tr.T(\"On now\") : Tr.C(\"switch\", \"Off\"), x);")]
        [InlineData("composer.AddStaticText(Tr.N(n, \"{0} Mod\", \"{0} Mods\"), x);")]
        [InlineData("composer.AddSmallButton(x, y, \"my-button-key\");")]
        [InlineData("composer.AddDialogTitleBar(\"BetterMods\", x);")]
        [InlineData("api.ShowChatMessage(\"[BetterMods] \" + text);")]
        [InlineData("composer.AddRichtext(\"<font color=\\\"#ff0000\\\">\" + text + \"</font>\", x);")]
        [InlineData("composer.AddStaticText(\"\", x);")]
        [InlineData("composer.AddStaticText(\"...\", x);")]
        [InlineData("api.Logger.Warning(\"Some text\");")]
        [InlineData("string text = \"Some text\";")]
        public void Leaves_alone_what_is_no_untranslated_text(string statement)
        {
            Assert.Empty(Scan(statement).Errors);
        }

        [Fact]
        public void Missing_blank_and_merge_fit_together()
        {
            TrKeys keys = Scan("Tr.T(\"b\"); // tr: max 3\nTr.N(n, \"{0} mod\", \"{0} mods\");\nTr.T(\"a\");");
            const string Json = "{\"a\": \"A\", \"old\": \"x\"}";

            List<TrKey> missing = keys.Missing(Json);
            Assert.Equal(new[] { "b", "{0} mods" }, missing.Select(k => k.Key));

            string blank = TrKeys.Blank("cs", missing);
            Assert.Equal(TrCatalog.Parse(Json).Texts.Count, TrCatalog.Parse(keys.Merge(Json, blank)).Texts.Count);

            string merged = keys.Merge(Json, blank.Replace("\"b\": \"\"", "\"b\": \"Bé&é\""));
            Assert.Equal("{\n  \"b\": \"Bé&é\",\n  \"a\": \"A\",\n  \"old\": \"x\"\n}\n", merged);
            Assert.Single(keys.TooLong(merged));
        }
    }
}
