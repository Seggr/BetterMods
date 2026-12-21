using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterMods.Localization;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>The real source and language files. Missing translations are not an error; Strings.ps1 lists them.</summary>
    public class LocalizationFilesTests
    {
        private static readonly string Root = FindRoot();
        private static readonly Lazy<TrKeys> Source = new Lazy<TrKeys>(() => TrKeys.FromRepository(Root));

        public static IEnumerable<object[]> LanguageCodes => TrKeys.Languages.Select(l => new object[] { l });

        [Fact]
        public void Every_call_can_be_extracted()
        {
            Assert.Empty(Source.Value.Errors);
            Assert.NotEmpty(Source.Value.Keys);
        }

        [Fact]
        public void The_folder_holds_exactly_the_supported_languages()
        {
            Assert.Equal(TrKeys.Languages, Directory.GetFiles(Path.Combine(Root, "src", "Localization", "lang")).Select(Path.GetFileNameWithoutExtension).OrderBy(n => n, StringComparer.Ordinal));
        }

        [Theory]
        [MemberData(nameof(LanguageCodes))]
        public void Language_file_is_right(string language)
        {
            Assert.Empty(Source.Value.Check(language, File.ReadAllText(Path.Combine(Root, "src", "Localization", "lang", language + ".json"))));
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
