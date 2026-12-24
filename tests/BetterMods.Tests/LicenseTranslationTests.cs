using System;
using System.IO;
using System.Linq;
using System.Text;
using BetterMods.Licensing;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>Which translation of a license text is chosen, and that only the English one counts for the acceptance.</summary>
    public class LicenseTranslationTests
    {
        private static string ModInfo(string license, string agreement = null)
        {
            return "{\"modid\":\"alpha\",\"version\":\"1.2.0\",\"custom\":{\"license\":{\"type\":\"Proprietary\",\"baseLicense\":\"" + license + "\"" +
                   (agreement == null ? "" : ",\"endUserAgreement\":\"" + agreement + "\"") + "}}}";
        }

        /// <summary>The texts of a mod with these files. The text of each file is its own name, except for the English ones: "english".</summary>
        private static LicenseTexts Read(bool zip, string language, string english, params string[] others)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            (string, string)[] files = others.Select(name => (name, name)).Append(("modinfo.json", ModInfo(english))).Append((english, "english")).ToArray();

            LicenseInfo info = LicenseReader.Read(Create(temp, zip, files));
            Assert.Null(info.Problem);
            return LicenseReader.ReadTexts(info, language);
        }

        private static string Create(ConfigTempFolder temp, bool zip, params (string Name, string Text)[] files)
        {
            if (zip) return temp.Zip("alpha.zip", files);
            foreach ((string name, string text) in files) temp.Write("alpha/" + name, text);
            return temp.File("alpha");
        }

        private static void AssertEnglish(LicenseDocument document, string file, string text = "english")
        {
            Assert.Null(document.Language);
            Assert.Equal(text, document.EnglishText);
            Assert.Equal(text, document.Text);
            Assert.Equal(file, document.EnglishFile);
            Assert.Equal(file, document.File);
        }

        // ---------------------------------------------------------------- the names

        [Theory]
        [InlineData("LICENSE.txt", "de", "LICENSE.de.txt")]
        [InlineData("docs/EULA.md", "pt-br", "docs/EULA.pt-br.md")]
        [InlineData("LICENSE", "de", "LICENSE.de")]
        [InlineData("v1.0/LICENSE", "de", "v1.0/LICENSE.de")]
        [InlineData("LICENSE.v2.txt", "de", "LICENSE.v2.de.txt")]
        [InlineData("LICENSE.en.txt", "de", "LICENSE.de.txt")]
        [InlineData("LICENSE.EN.txt", "de", "LICENSE.de.txt")]
        [InlineData("LICENSE.en", "de", "LICENSE.de")]
        [InlineData("GREEN.txt", "de", "GREEN.de.txt")]
        [InlineData(".license", "de", ".license.de")]
        [InlineData(".en.txt", "de", ".en.de.txt")]
        public void PathFor_PutsTheCodeBeforeTheExtension(string english, string code, string expected)
        {
            Assert.Equal(expected, LicenseTranslationRules.PathFor(english, code));
        }

        [Theory]
        [InlineData("../de")]
        [InlineData("a\\b")]
        [InlineData("a:b")]
        public void PathFor_ACodeThatLeadsElsewhere_IsNoPath(string code)
        {
            Assert.Null(LicenseTranslationRules.PathFor("LICENSE.txt", code));
        }

        [Theory]
        [InlineData(null, "")]
        [InlineData("", "")]
        [InlineData("en", "")]
        [InlineData("EN", "")]
        [InlineData("de", "de")]
        [InlineData("pt-BR", "pt-br pt")]
        [InlineData("es-419", "es-419 es")]
        [InlineData("en-gb", "en-gb")]
        [InlineData("-", "-")]
        public void Codes_ExactThenBase_NeverEnglish(string language, string expected)
        {
            Assert.Equal(expected, string.Join(" ", LicenseTranslationRules.Codes(language)));
        }

        // ---------------------------------------------------------------- which one is chosen

        [Theory]
        [InlineData(true, "LICENSE.txt", "LICENSE.de.txt")]
        [InlineData(false, "LICENSE.txt", "LICENSE.de.txt")]
        [InlineData(true, "LICENSE.txt", "license.DE.TXT")]
        [InlineData(false, "LICENSE.txt", "license.DE.TXT")]
        [InlineData(true, "docs/EULA.md", "docs/EULA.de.md")]
        [InlineData(false, "docs/EULA.md", "docs/EULA.de.md")]
        [InlineData(true, "docs/EULA.md", "Docs/eula.de.md")]
        [InlineData(false, "docs/EULA.md", "docs/eula.De.md")]
        [InlineData(true, "LICENSE", "LICENSE.de")]
        [InlineData(false, "LICENSE", "LICENSE.de")]
        [InlineData(true, "LICENSE.en.txt", "LICENSE.de.txt")]
        [InlineData(false, "LICENSE.en.txt", "LICENSE.de.txt")]
        public void Translation_IsFound(bool zip, string english, string translation)
        {
            LicenseTexts texts = Read(zip, "de", english, translation);

            Assert.Equal("de", texts.License.Language);
            Assert.Equal(translation, texts.License.Text);
            Assert.Equal(translation, texts.License.File);
            Assert.Equal(english, texts.License.EnglishFile);
            Assert.Equal("english", texts.License.EnglishText);
            Assert.Null(texts.Agreement);
            Assert.Empty(texts.Problems);
            Assert.Null(texts.Failure);
        }

        [Theory]
        [InlineData("pt-br", "LICENSE.pt-br.txt", "pt-br")]
        [InlineData("pt-br", "LICENSE.pt.txt", "pt")]
        [InlineData("PT-BR", "LICENSE.pt.txt", "pt")]
        [InlineData("pt-br", "LICENSE.pt.txt LICENSE.pt-br.txt", "pt-br")]
        [InlineData("pt-br", "LICENSE.pt-pt.txt", null)]
        [InlineData("es-419", "LICENSE.es-es.txt", null)]
        [InlineData("es-419", "LICENSE.es-es.txt LICENSE.es.txt", "es")]
        [InlineData("de", "LICENSE.de-at.txt", null)]
        [InlineData("de", "LICENSE.fr.txt", null)]
        [InlineData("en", "LICENSE.en.txt LICENSE.de.txt", null)]
        [InlineData(null, "LICENSE.de.txt", null)]
        [InlineData("", "LICENSE.de.txt", null)]
        public void Language_ExactThenBaseThenEnglish(string language, string files, string expected)
        {
            foreach (bool zip in new[] { true, false })
            {
                LicenseTexts texts = Read(zip, language, "LICENSE.txt", files.Split(' '));

                Assert.Empty(texts.Problems);
                if (expected == null) AssertEnglish(texts.License, "LICENSE.txt");
                else
                {
                    Assert.Equal(expected, texts.License.Language);
                    Assert.Equal("LICENSE." + expected + ".txt", texts.License.Text);
                }
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void UnrelatedNames_AreNeverChosen(bool zip)
        {
            string[] others =
            {
                "LICENSE.old.txt", "LICENSE.backup.txt", "LICENSE.de.txt.bak", "LICENSE.de.md", "LICENSE.de", "LICENSE-de.txt", "LICENSE_de.txt",
                "LICENSE.txt.de", "LICENSE.old.de.txt", "de/LICENSE.txt", "docs/LICENSE.de.txt", "THIRD-LICENSE.de.txt"
            };

            foreach (string code in new[] { "ar", "be", "bg", "cs", "da", "de", "eo", "es-419", "es-es", "fi", "fr", "hu", "is", "it", "ja", "ko", "lt", "nl", "no",
                         "pl", "pt-br", "pt-pt", "ru", "sk", "sr", "sv-se", "th", "tr", "uk", "vi", "zh-cn", "zh-tw", "en" })
            {
                LicenseTexts texts = Read(zip, code, "LICENSE.txt", others);

                AssertEnglish(texts.License, "LICENSE.txt");
                Assert.Empty(texts.Problems);
            }
        }

        [Fact]
        public void TwoNamesThatDifferInCase_TheExactOneWins_ElseItIsTheAuthorsProblem()
        {
            Assert.Equal("LICENSE.de.txt", Read(true, "de", "LICENSE.txt", "license.DE.txt", "LICENSE.de.txt").License.Text);

            LicenseTexts texts = Read(true, "de", "LICENSE.txt", "license.DE.txt", "License.De.txt");
            AssertEnglish(texts.License, "LICENSE.txt");
            Assert.Contains("more than once", Assert.Single(texts.Problems));
        }

        [Fact]
        public void EachText_IsChosenOnItsOwn()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            LicenseInfo info = LicenseReader.Read(temp.Zip("a.zip",
                ("modinfo.json", ModInfo("LICENSE.txt", "legal/EULA.md")), ("LICENSE.txt", "license"), ("legal/EULA.md", "agreement"),
                ("LICENSE.de.txt", "Lizenz\r\nText"), ("legal/EULA.fr.md", "accord"), ("legal/EULA.pt.md", "acordo"), ("LICENSE.pt-br.txt", "licen\u00e7a")));

            LicenseTexts german = LicenseReader.ReadTexts(info, "de");
            Assert.Equal("Lizenz\nText", german.License.Text);
            AssertEnglish(german.Agreement, "legal/EULA.md", "agreement");

            LicenseTexts french = LicenseReader.ReadTexts(info, "fr");
            AssertEnglish(french.License, "LICENSE.txt", "license");
            Assert.Equal("accord", french.Agreement.Text);
            Assert.Equal("agreement", french.Agreement.EnglishText);

            LicenseTexts brazilian = LicenseReader.ReadTexts(info, "pt-br");
            Assert.Equal(("pt-br", "licen\u00e7a"), (brazilian.License.Language, brazilian.License.Text));
            Assert.Equal(("pt", "acordo"), (brazilian.Agreement.Language, brazilian.Agreement.Text));
        }

        // ---------------------------------------------------------------- broken ones

        [Theory]
        [InlineData("", "is empty")]
        [InlineData(" \r\n", "is empty")]
        [InlineData("a\0b", "is not a text file")]
        [InlineData(null, "is larger than 1 MB")]
        public void BrokenTranslation_ShowsEnglish_AndIsTheAuthorsProblem(string text, string expected)
        {
            foreach (bool zip in new[] { true, false })
            {
                using ConfigTempFolder temp = new ConfigTempFolder();
                LicenseInfo info = LicenseReader.Read(Create(temp, zip,
                    ("modinfo.json", ModInfo("LICENSE.txt", "EULA.txt")), ("LICENSE.txt", "license"), ("EULA.txt", "agreement"),
                    ("LICENSE.de-at.txt", text ?? new string('a', LicenseRules.MaxTextBytes + 1)), ("LICENSE.de.txt", "Lizenz"), ("EULA.de.txt", "Vertrag")));

                // Not a problem before a player needs it.
                Assert.Null(info.Problem);
                Assert.Empty(LicenseReader.ReadTexts(info, "de").Problems);

                LicenseTexts texts = LicenseReader.ReadTexts(info, "de-at");
                AssertEnglish(texts.License, "LICENSE.txt", "license");
                Assert.Equal("Vertrag", texts.Agreement.Text);
                Assert.Null(texts.Failure);

                string problem = Assert.Single(texts.Problems);
                Assert.Contains("baseLicense", problem);
                Assert.Contains("LICENSE.de-at.txt", problem);
                Assert.Contains(expected, problem);
            }
        }

        [Fact]
        public void BrokenEnglish_FailsAsWithoutTranslations()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();

            LicenseInfo missing = LicenseReader.Read(temp.Zip("a.zip", ("modinfo.json", ModInfo("LICENSE.txt")), ("LICENSE.de.txt", "Lizenz")));
            Assert.Contains("'LICENSE.txt' is not in the mod", missing.Problem);
            Assert.Null(missing.Declaration);

            LicenseInfo empty = LicenseReader.Read(temp.Zip("b.zip", ("modinfo.json", ModInfo("LICENSE.txt")), ("LICENSE.txt", ""), ("LICENSE.de.txt", "Lizenz")));
            Assert.Contains("'LICENSE.txt' is empty", empty.Problem);
            Assert.Null(empty.Declaration);
        }

        /// <summary>"License" in Russian.</summary>
        private const string Russian = "\u041b\u0438\u0446\u0435\u043d\u0437\u0438\u044f";

        /// <summary>The same in Windows-1251, and "license" in Chinese in GBK.</summary>
        private static readonly byte[] Windows1251 = { 0xCB, 0xE8, 0xF6, 0xE5, 0xED, 0xE7, 0xE8, 0xFF };
        private static readonly byte[] Gbk = { 0xD0, 0xED, 0xBF, 0xC9, 0xD6, 0xA4 };

        /// <summary>A mod, as a folder or a zip, with these bytes as one of its files.</summary>
        private static LicenseInfo WithBytes(ConfigTempFolder temp, bool zip, string name, byte[] bytes)
        {
            string folder = Create(temp, false, ("modinfo.json", ModInfo("LICENSE.txt")), ("LICENSE.txt", "english"));
            File.WriteAllBytes(Path.Combine(folder, name), bytes);
            if (!zip) return LicenseReader.Read(folder);

            System.IO.Compression.ZipFile.CreateFromDirectory(folder, folder + ".zip");
            return LicenseReader.Read(folder + ".zip");
        }

        public static TheoryData<string, byte[]> UnicodeFiles() => new TheoryData<string, byte[]>
        {
            { "UTF-8", new UTF8Encoding(false).GetBytes(Russian + "\r\n") },
            { "UTF-8 with a mark", Marked(Encoding.UTF8) },
            { "UTF-16 LE with a mark", Marked(Encoding.Unicode) },
            { "UTF-16 BE with a mark", Marked(Encoding.BigEndianUnicode) },
            { "UTF-32 LE with a mark", Marked(Encoding.UTF32) }
        };

        private static byte[] Marked(Encoding encoding) => encoding.GetPreamble().Concat(encoding.GetBytes(Russian + "\r\n")).ToArray();

        [Theory]
        [MemberData(nameof(UnicodeFiles))]
        public void UnicodeTranslation_IsRead(string encoding, byte[] bytes)
        {
            foreach (bool zip in new[] { true, false })
            {
                using ConfigTempFolder temp = new ConfigTempFolder();
                LicenseTexts texts = LicenseReader.ReadTexts(WithBytes(temp, zip, "LICENSE.ru.txt", bytes), "ru");

                Assert.True(texts.Problems.Count == 0, encoding);
                Assert.Equal(Russian + "\n", texts.License.Text);
            }
        }

        public static TheoryData<string, byte[]> OtherFiles() => new TheoryData<string, byte[]>
        {
            { "ru", Windows1251 },
            { "zh-cn", Gbk },
            { "ru", Encoding.UTF8.GetPreamble().Concat(Windows1251).ToArray() },

            // Half a character at the end of UTF-16.
            { "ru", Marked(Encoding.Unicode).SkipLast(1).ToArray() }
        };

        [Theory]
        [MemberData(nameof(OtherFiles))]
        public void TranslationInAnotherEncoding_ShowsEnglish_AndIsTheAuthorsProblem(string language, byte[] bytes)
        {
            foreach (bool zip in new[] { true, false })
            {
                using ConfigTempFolder temp = new ConfigTempFolder();
                LicenseTexts texts = LicenseReader.ReadTexts(WithBytes(temp, zip, "LICENSE." + language + ".txt", bytes), language);

                AssertEnglish(texts.License, "LICENSE.txt");
                Assert.Null(texts.Failure);
                string problem = Assert.Single(texts.Problems);
                Assert.Contains("LICENSE." + language + ".txt", problem);
                Assert.Contains("is not valid UTF-8", problem);
            }
        }

        /// <summary>Players accepted such texts with the replacement characters in them: the fingerprint must stay.</summary>
        [Fact]
        public void EnglishInAnotherEncoding_IsReadAsBefore()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            LicenseInfo info = WithBytes(temp, false, "LICENSE.txt", new byte[] { (byte)'(', 0xA9, (byte)')' });

            Assert.Null(info.Problem);
            Assert.Equal("(\uFFFD)", info.BaseText);
            Assert.Equal(LicenseRules.Fingerprint("Proprietary", "(\uFFFD)", null), info.Fingerprint);
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void ModChangedOrGoneSinceItWasRead_ShowsTheEnglishTextThatWasRead(bool zip, bool gone)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string Make(string english) => Create(temp, zip, ("modinfo.json", ModInfo("LICENSE.txt")), ("LICENSE.txt", english), ("LICENSE.de.txt", "Lizenz"));

            string path = Make("english");
            LicenseInfo info = LicenseReader.Read(path);
            Assert.Equal("Lizenz", LicenseReader.ReadTexts(info, "de").License.Text);

            if (zip) File.Delete(path);
            else Directory.Delete(path, recursive: true);
            if (!gone) Make("another license");

            LicenseTexts texts = LicenseReader.ReadTexts(info, "de");
            AssertEnglish(texts.License, "LICENSE.txt");
            Assert.NotNull(texts.Failure);
            Assert.Empty(texts.Problems);

            // What Accept records is what was on screen, and the changed mod is asked about again.
            Assert.Equal(LicenseRules.Fingerprint(info.Declaration.Type, texts.License.Text, null), info.Fingerprint);
            if (!gone) Assert.NotEqual(info.Fingerprint, LicenseReader.Read(path).Fingerprint);
        }

        // ---------------------------------------------------------------- the acceptance

        /// <summary>
        /// Worked out without this code: SHA-256 over "bettermods-license-1\n", then per field its length as a
        /// little-endian Int32 (-1: none) and its UTF-8 bytes. Another value would ask every player again.
        /// </summary>
        [Theory]
        [InlineData("Proprietary", "license\ntext", "agreement", "sha256:153ba98deed6bb0c212b9473ad67a71f936b6d31e400917e4f1924071e6ced82")]
        [InlineData("MIT", "text", null, "sha256:6e04600a12d6b26b47223b1097a73d7dc2d2e5ae7115e76a432c56aba9e83ab9")]
        public void Fingerprint_StaysWhatWasRecorded(string type, string license, string agreement, string expected)
        {
            Assert.Equal(expected, LicenseRules.Fingerprint(type, license, agreement));
        }

        [Fact]
        public void Translations_DoNotChangeTheFingerprint()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            (string, string)[] files = { ("modinfo.json", ModInfo("LICENSE.txt", "EULA.txt")), ("LICENSE.txt", "license\ntext"), ("EULA.txt", "agreement") };
            const string expected = "sha256:153ba98deed6bb0c212b9473ad67a71f936b6d31e400917e4f1924071e6ced82";

            Assert.Equal(expected, LicenseReader.Read(temp.Zip("a.zip", files)).Fingerprint);
            Assert.Equal(expected, LicenseReader.Read(temp.Zip("b.zip", files.Append(("LICENSE.de.txt", "Lizenz")).ToArray())).Fingerprint);

            LicenseInfo info = LicenseReader.Read(temp.Zip("c.zip", files.Append(("LICENSE.de.txt", "Neue Lizenz")).ToArray()));
            LicenseReader.ReadTexts(info, "de");
            Assert.Equal(expected, info.Fingerprint);
            Assert.Equal("license\ntext", info.BaseText);
        }

        [Fact]
        public void Record_KeepsTheLanguageOfEachText_AndReadsFilesWithoutIt()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            const string old = "{\"version\":1,\"acceptances\":[{\"modId\":\"old\",\"fingerprint\":\"f\",\"licenseType\":\"MIT\",\"modVersion\":\"1.0.0\",\"acceptedUtc\":\"t\"}]}";
            string path = temp.Write("a.json", old);
            LicenseRecords records = new LicenseRecords(path, () => DateTime.UnixEpoch, problem => Assert.Fail(problem));

            Assert.Equal(LicenseStatus.Accepted, records.StatusOf("old", "f"));
            Assert.True(records.Accept(new LicenseInfo { ModId = "both", Fingerprint = "f" }, out _, Shown("pt-br", "pt")));
            Assert.True(records.Accept(new LicenseInfo { ModId = "license", Fingerprint = "f" }, out _, Shown("de", null)));
            Assert.True(records.Accept(new LicenseInfo { ModId = "agreement", Fingerprint = "f" }, out _, Shown(null, "de")));
            Assert.True(records.Accept(new LicenseInfo { ModId = "one", Fingerprint = "f" }, out _, new LicenseTexts { License = new LicenseDocument { Language = "de" } }));
            Assert.True(records.Accept(new LicenseInfo { ModId = "english", Fingerprint = "f" }, out _, Shown(null, null)));

            string saved = File.ReadAllText(path);
            Assert.Equal(new[] { "old::", "both:pt-br:pt", "license:de:", "agreement::de", "one:de:", "english::" },
                LicenseRecords.Parse(saved, out bool damaged).Select(record => record.ModId + ":" + record.LicenseLanguage + ":" + record.AgreementLanguage));
            Assert.False(damaged);

            // English is not written at all.
            Assert.Equal(3, saved.Split("\"licenseLanguage\"").Length - 1);
            Assert.Equal(2, saved.Split("\"agreementLanguage\"").Length - 1);
            Assert.False(File.Exists(path + ".corrupt"));
        }

        private static LicenseTexts Shown(string license, string agreement)
        {
            return new LicenseTexts { License = new LicenseDocument { Language = license }, Agreement = new LicenseDocument { Language = agreement } };
        }
    }
}
