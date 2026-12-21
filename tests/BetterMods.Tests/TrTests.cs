using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Localization;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// <see cref="Tr"/> is process-wide state and every other test expects English, so whatever configures it
    /// runs in this collection, alone.
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class TrCollection
    {
        public const string Name = "Tr";
    }

    [Collection(TrCollection.Name)]
    public sealed class TrTests : IDisposable
    {
        private readonly Dictionary<string, string> files = new Dictionary<string, string>();
        private readonly Dictionary<string, string> game = new Dictionary<string, string>();
        private readonly List<string> warnings = new List<string>();
        private string locale = "de";

        public TrTests()
        {
            Tr.Configure(() => locale, name => files.GetValueOrDefault(name), key => game.GetValueOrDefault(key), warnings.Add);
        }

        public void Dispose() => Tr.Reset();

        [Fact]
        public void Unconfigured_is_english()
        {
            Tr.Reset();
            Assert.Equal("Save", Tr.T("Save"));
            Assert.Equal("Could not load x", Tr.T("Could not load {0}", "x"));
            Assert.Equal("Open", Tr.C("verb", "Open"));
            Assert.Equal("1 mod", Tr.N(1, "{0} mod", "{0} mods"));
            Assert.Equal("0 mods", Tr.N(0, "{0} mod", "{0} mods"));
            Assert.Equal("2 mods in x", Tr.N(2, "{0} mod in {1}", "{0} mods in {1}", "x"));
        }

        [Fact]
        public void Without_arguments_braces_are_plain_text()
        {
            Assert.Equal("{ \"a\": {0} }", Tr.T("{ \"a\": {0} }"));
        }

        [Fact]
        public void A_null_argument_prints_nothing()
        {
            string none = null;
            Assert.Equal("a  b", Tr.T("a {0} b", none));
        }

        [Fact]
        public void Uses_the_file_and_follows_the_locale()
        {
            files["de"] = "{\"Save {0}\": \"{0} speichern\"}";
            files["fr"] = "{\"Save {0}\": \"Sauver {0}\"}";

            Assert.Equal("x speichern", Tr.T("Save {0}", "x"));
            locale = "fr";
            Assert.Equal("Sauver x", Tr.T("Save {0}", "x"));
            locale = "en";
            Assert.Equal("Save x", Tr.T("Save {0}", "x"));
            locale = null;
            Assert.Equal("Save x", Tr.T("Save {0}", "x"));
            locale = "nl";
            Assert.Equal("Save x", Tr.T("Save {0}", "x"));
            Assert.Empty(warnings);
        }

        [Fact]
        public void Context_keeps_equal_english_apart()
        {
            files["de"] = "{\"verb||Open\": \"Öffnen\", \"Open\": \"Offen\"}";
            Assert.Equal("Öffnen", Tr.C("verb", "Open"));
            Assert.Equal("Offen", Tr.T("Open"));
            Assert.Equal("Open", Tr.C("door", "Open"));
        }

        [Fact]
        public void Own_file_then_game_word_then_english()
        {
            files[Tr.GameKeysFile] = "{\"Cancel\": \"general-cancel\", \"Save\": \"general-save\"}";
            game["general-cancel"] = "Abbrechen";
            Assert.Equal("Abbrechen", Tr.T("Cancel"));
            Assert.Equal("Save", Tr.T("Save"));

            files["cs"] = "{\"Cancel\": \"Zpět\"}";
            locale = "cs";
            Assert.Equal("Zpět", Tr.T("Cancel"));

            locale = "en";
            Assert.Equal("Cancel", Tr.T("Cancel"));
        }

        [Theory]
        [InlineData("es-es", "es-419")]
        [InlineData("es-419", "es-es")]
        [InlineData("pt-pt", "pt-br")]
        public void Borrows_from_the_neighbour(string current, string neighbour)
        {
            files[neighbour] = "{\"Update\": \"U\", \"Cancel\": \"C\", \"{0} mods\": {\"one\": \"{0} m\", \"other\": \"{0} mm\"}}";
            files[Tr.GameKeysFile] = "{\"Cancel\": \"general-cancel\"}";
            game["general-cancel"] = "G";
            locale = current;

            Assert.Equal("U", Tr.T("Update"));
            Assert.Equal("G", Tr.T("Cancel"));
            game["general-cancel"] = "Cancel";
            Assert.Equal("C", Tr.T("Cancel"));
            Assert.Equal("2 mm", Tr.N(2, "{0} mod", "{0} mods"));
        }

        [Fact]
        public void Borrowed_plurals_follow_the_neighbours_rule()
        {
            // Zero is singular in Brazilian Portuguese only.
            files["pt-br"] = "{\"{0} mods\": {\"one\": \"{0} mod\", \"other\": \"{0} mods!\"}}";
            locale = "pt-pt";
            Assert.Equal("0 mod", Tr.N(0, "{0} mod", "{0} mods"));
        }

        [Fact]
        public void Plural_forms_by_count()
        {
            files["ru"] = "{\"{0} mods in {1}\": {\"one\": \"{0} мод в {1}\", \"few\": \"{0} мода в {1}\", \"many\": \"{0} модов в {1}\"}}";
            locale = "ru";
            string Mods(int n) => Tr.N(n, "{0} mod in {1}", "{0} mods in {1}", "x");
            Assert.Equal("21 мод в x", Mods(21));
            Assert.Equal("3 мода в x", Mods(3));
            Assert.Equal("11 модов в x", Mods(11));
        }

        [Fact]
        public void A_missing_plural_form_falls_back_to_english()
        {
            files["ru"] = "{\"{0} mods\": {\"one\": \"{0} мод\"}}";
            locale = "ru";
            Assert.Equal("5 mods", Tr.N(5, "{0} mod", "{0} mods"));
        }

        [Fact]
        public void Broken_placeholders_fall_back_to_english()
        {
            files["de"] = "{\"a {0}\": \"b {1}\", \"c {0}\": \"d {0\", \"e\": \"\"}";
            Assert.Equal("a x", Tr.T("a {0}", "x"));
            Assert.Equal("c x", Tr.T("c {0}", "x"));
            Assert.Equal("e", Tr.T("e"));
        }

        [Fact]
        public void A_broken_file_is_reported_once_and_is_english()
        {
            files["de"] = "{ nonsense";
            Assert.Equal("Save", Tr.T("Save"));
            Assert.Equal("Save", Tr.T("Save"));
            Assert.Single(warnings);
        }

        [Fact]
        public void Failing_delegates_are_english()
        {
            Tr.Configure(() => throw new InvalidOperationException(), _ => null, null, null);
            Assert.Equal("Save", Tr.T("Save"));

            Tr.Configure(() => "de", _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException(), _ => throw new InvalidOperationException());
            Assert.Equal("Save", Tr.T("Save"));

            files[Tr.GameKeysFile] = "{\"Save\": \"general-save\"}";
            Tr.Configure(() => "de", name => files.GetValueOrDefault(name), _ => throw new InvalidOperationException(), null);
            Assert.Equal("Save", Tr.T("Save"));
        }

        [Fact]
        public void English_scope_is_for_log_lines()
        {
            files["de"] = "{\"Save\": \"Speichern\"}";
            Assert.Equal("Save", Tr.English(() => Tr.T("Save")));
            Assert.Equal("Speichern", Tr.T("Save"));
            Assert.Throws<InvalidOperationException>(() => Tr.English(() => throw new InvalidOperationException()));
            Assert.Equal("Speichern", Tr.T("Save"));
        }

        [Fact]
        public void A_message_has_both_languages_and_nests()
        {
            files["de"] = "{\"too large\": \"zu groß\", \"failed: {0}\": \"fehlgeschlagen: {0}\"}";
            TrMessage inner = Tr.Both(() => Tr.T("too large"));
            TrMessage outer = Tr.Both(() => Tr.T("failed: {0}", inner));

            Assert.Equal("failed: too large", outer.English);
            Assert.Equal("fehlgeschlagen: zu groß", outer.Local);
            Assert.Equal("failed: too large", outer.ToString());
            Assert.Equal("fehlgeschlagen: zu groß", Tr.T("failed: {0}", inner));
            Assert.Equal("fehlgeschlagen: disk full", Tr.T("failed: {0}", TrMessage.Raw("disk full")));
        }
    }

    public class PluralRulesTests
    {
        /// <summary>The languages whose "one" is exactly 1; everything else is "other".</summary>
        private const string OnlyOne = "one:1 other:0,2,3,10,11,12,19,20,21,22,100,101,102,103,111,112";

        [Theory]
        [InlineData("ru", "one:1,21,101 few:2,4,22,104 many:0,5,11,12,14,20,111,112")]
        [InlineData("uk", "one:1,21,101 few:2,4,22,104 many:0,5,11,12,14,20,111,112")]
        [InlineData("be", "one:1,21,101 few:2,4,22,104 many:0,5,11,12,14,20,111,112")]
        [InlineData("pl", "one:1 few:2,4,22,104 many:0,5,11,12,14,21,101,112")]
        [InlineData("cs", "one:1 few:2,3,4 other:0,5,21,22")]
        [InlineData("sk", "one:1 few:2,3,4 other:0,5,21,22")]
        [InlineData("fr", "one:0,1 other:2,21")]
        [InlineData("pt-br", "one:0,1 other:2,21")]
        [InlineData("is", "one:1,21,101 other:0,2,11,111")]
        [InlineData("de", "one:1 other:0,2,21")]
        [InlineData("es-419", "one:1 other:0,2,21")]
        [InlineData("es-es", "one:1 other:0,2,21")]
        [InlineData("hu", "one:1 other:0,2,21")]
        [InlineData("it", "one:1 other:0,2,21")]
        [InlineData("tr", "one:1 other:0,2,21")]
        [InlineData("ja", "other:0,1,2")]
        [InlineData("ko", "other:0,1,2")]
        [InlineData("vi", "other:0,1,2")]
        [InlineData("zh-cn", "other:0,1,2")]
        [InlineData("zh-tw", "other:0,1,2")]
        [InlineData("th", "other:0,1,2,3,10,11,12,19,20,21,22,100,101,102,103,111,112")]
        [InlineData("bg", OnlyOne)]
        [InlineData("da", OnlyOne)]
        [InlineData("eo", OnlyOne)]
        [InlineData("fi", OnlyOne)]
        [InlineData("nl", OnlyOne)]
        [InlineData("no", OnlyOne)]
        [InlineData("pt-pt", OnlyOne)]
        [InlineData("sv-se", OnlyOne)]
        // zero 0, one 1, two 2, few n%100 = 3..10, many n%100 = 11..99, other the rest (n%100 = 0..2 from 100 up)
        [InlineData("ar", "zero:0 one:1 two:2 few:3,10,103,110 many:11,12,19,20,21,22,99,111,112 other:100,101,102,200")]
        // one n%10 = 1 except n%100 = 11..19, few n%10 = 2..9 except n%100 = 11..19, other the rest
        [InlineData("lt", "one:1,21,101 few:2,3,5,9,22,102,103 other:0,10,11,12,19,20,100,111,112")]
        // one n%10 = 1 except n%100 = 11, few n%10 = 2..4 except n%100 = 12..14, other the rest
        [InlineData("sr", "one:1,21,101 few:2,3,22,102,103 other:0,5,9,10,11,12,19,20,100,111,112")]
        public void Follows_cldr(string language, string expected)
        {
            foreach (string[] form in expected.Split(' ').Select(f => f.Split(':')))
            {
                foreach (string count in form[1].Split(',')) Assert.Equal((count, form[0]), (count, PluralRules.Category(language, long.Parse(count))));
            }

            Assert.Equal(expected.Split(' ').Select(f => f.Split(':')[0]), PluralRules.Forms(language));
        }

        [Fact]
        public void Every_count_gets_a_listed_form()
        {
            foreach (string language in TrKeys.Languages.Append("en"))
            {
                foreach (long count in Enumerable.Range(-130, 400).Select(n => (long)n).Append(long.MinValue).Append(long.MaxValue))
                {
                    Assert.Contains(PluralRules.Category(language, count), PluralRules.Forms(language));
                }
            }
        }

        [Fact]
        public void One_can_only_be_spelled_out_where_it_is_exactly_one()
        {
            Assert.Equal(new[] { "ar", "bg", "cs", "da", "de", "eo", "es-419", "es-es", "fi", "hu", "it", "nl", "no", "pl", "pt-pt", "sk", "sv-se", "tr" },
                TrKeys.Languages.Where(PluralRules.OneMeansExactlyOne));
        }

        [Theory]
        [InlineData("ar", "zero one two")]
        [InlineData("de", "one")]
        [InlineData("pt-pt", "one")]
        [InlineData("pl", "one")]
        [InlineData("lt", "")]    // one: 1, 21, 31...
        [InlineData("sr", "")]
        [InlineData("ru", "")]
        [InlineData("fr", "")]    // one: 0 and 1
        [InlineData("pt-br", "")]
        [InlineData("th", "")]
        public void Forms_for_a_single_number(string language, string expected)
        {
            Assert.Equal(expected, string.Join(" ", PluralRules.Forms(language).Where(f => PluralRules.MeansOneNumber(language, f))));
        }
    }
}
