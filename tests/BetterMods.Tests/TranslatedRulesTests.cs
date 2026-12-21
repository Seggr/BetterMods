using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using BetterMods.Compat;
using BetterMods.Config;
using BetterMods.Gui;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Updates;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// The linked rules in a language other than English: what is shown follows it, what is logged, saved or
    /// exported does not. The languages are made up here, never the real files.
    /// </summary>
    [Collection(TrCollection.Name)]
    public sealed class TranslatedRulesTests : IDisposable
    {
        /// <summary>Every text the source asks for, as "~text~": anything that should be English and is not shows a "~".</summary>
        private static readonly Lazy<string> Everything = new Lazy<string>(() =>
        {
            Dictionary<string, object> file = new Dictionary<string, object>();
            foreach (TrKey key in TrKeys.FromRepository(LocalizationFilesTests.FindRoot()).Keys)
            {
                string text = "~" + key.English + "~";
                file[key.Key] = key.Counted ? Forms(("one", text), ("other", text)) : text;
            }

            return JsonSerializer.Serialize(file);
        });

        private readonly Dictionary<string, string> files = new Dictionary<string, string>();
        private readonly List<string> warnings = new List<string>();
        private string locale = "en";

        public TranslatedRulesTests()
        {
            Tr.Configure(() => locale, name => files.GetValueOrDefault(name), null, warnings.Add);
        }

        public void Dispose() => Tr.Reset();

        // ---------------------------------------------------------------- helpers

        /// <summary>Switches to <paramref name="language"/> with these texts; a value is a text or the plural forms. Once per language.</summary>
        private void Use(string language, params (string Key, object Value)[] texts)
        {
            files.Add(language, JsonSerializer.Serialize(texts.ToDictionary(t => t.Key, t => t.Value)));
            locale = language;
        }

        private static Dictionary<string, string> Forms(params (string Form, string Text)[] forms) => forms.ToDictionary(f => f.Form, f => f.Text);

        private void UseEverything()
        {
            files["de"] = Everything.Value;
            locale = "de";
            Assert.Equal("~Other configs~", Tr.T("Other configs"));
        }

        /// <summary><paramref name="build"/> gives the same text in English and with every text translated.</summary>
        private string SameInBoth(Func<string> build)
        {
            locale = "en";
            string english = build();
            UseEverything();
            Assert.Equal(english, build());
            Assert.Empty(warnings);
            return english;
        }

        private static ConfigSettingEntry Setting(string path, ConfigControl? control = null, params string[] options)
        {
            return new ConfigSettingEntry
            {
                PathText = path,
                Path = ConfigSessionFakes.P(path),
                Control = control,
                Options = options.Length == 0 ? null : options.Select(o => new ConfigOptionEntry { Label = o }).ToList(),
                OptionsArePlain = true
            };
        }

        private static ModListItem Item(string author, string summary = null, int downloads = 0)
        {
            return new ModListItem { Name = "x", Author = author, Summary = summary, Downloads = downloads };
        }

        // ---------------------------------------------------------------- config files

        [Fact]
        public void Load_MissingFile_EnglishForTheLog_TranslatedForTheScreen()
        {
            using ConfigTempFolder folder = new ConfigTempFolder();
            Use("de", ("the file does not exist", "die Datei fehlt"));

            Assert.Null(ConfigFileIo.Load(folder.File("none.json"), out TrMessage message));
            Assert.Equal("the file does not exist", message.English);
            Assert.Equal("die Datei fehlt", message.Local);

            Assert.Null(ConfigFileIo.Load(folder.File("none.json"), out string shown));
            Assert.Equal("die Datei fehlt", shown);
        }

        [Fact]
        public void Load_NotAnObject_EnglishForTheLog_TranslatedForTheScreen()
        {
            using ConfigTempFolder folder = new ConfigTempFolder();
            string path = folder.Write("list.json", "[1]");
            Use("de", ("the top level is {0}, not an object", "oben steht {0}, kein Objekt"), ("a list", "eine Liste"));

            Assert.Null(ConfigFileIo.Load(path, out TrMessage message));
            Assert.Equal("the top level is a list, not an object", message.English);
            Assert.Equal("oben steht eine Liste, kein Objekt", message.Local);
        }

        [Fact]
        public void Load_BrokenJson_TheParsersOwnTextInBoth()
        {
            using ConfigTempFolder folder = new ConfigTempFolder();
            string path = folder.Write("broken.json", "{ \"a\": ");
            UseEverything();

            Assert.Null(ConfigFileIo.Load(path, out TrMessage message));
            Assert.False(string.IsNullOrEmpty(message.English));
            Assert.Equal(message.English, message.Local);
        }

        [Fact]
        public void Save_WritesTheSameText()
        {
            using ConfigTempFolder folder = new ConfigTempFolder();

            SameInBoth(() =>
            {
                string path = folder.Write("a.json", "{ \"mode\": \"slow\", \"list\": [1, 2], \"on\": true }");
                ConfigDocument document = ConfigFileIo.Load(path, out string loadError);
                Assert.Null(loadError);
                Assert.True(document.TrySet(ConfigSessionFakes.P("mode"), new JValue("fast"), out string setError), setError);
                Assert.True(ConfigFileIo.Save(document, path, out string saveError), saveError);
                return System.IO.File.ReadAllText(path);
            });
        }

        [Fact]
        public void DisplayBuilder_WarningsStayEnglish_TheHeadingDoesNot()
        {
            JObject root = JObject.Parse("{ \"name\": \"x\", \"list\": [1], \"flag\": true, \"count\": 3, \"rest\": 1 }");
            ConfigSettingEntry count = new ConfigSettingEntry
            {
                PathText = "count",
                Path = ConfigSessionFakes.P("count"),
                Options = new List<ConfigOptionEntry>
                {
                    new ConfigOptionEntry { Label = "Three", Value = 3 },
                    new ConfigOptionEntry { Label = "Word", Value = "abc" }
                }
            };

            ConfigDeclaration declaration = new ConfigDeclaration
            {
                File = "test.json",
                Entries = new List<ConfigEntry>
                {
                    Setting("missing"),
                    Setting("name", ConfigControl.Switch),
                    Setting("name"),
                    Setting("list", null, "a", "b"),
                    Setting("flag", ConfigControl.Slider, "a", "b"),
                    count
                }
            };

            ConfigDisplayModel model = null;
            string lines = SameInBoth(() =>
            {
                List<string> found = new List<string>();
                model = ConfigDisplayBuilder.Build("test.json", root, declaration, found);
                return string.Join("\n", found);
            });

            // The kinds of value come from a method that is translated elsewhere.
            Assert.Contains("does not fit text", lines);
            Assert.Contains("not a list", lines);
            Assert.Contains("not true/false", lines);
            Assert.Contains("cannot be stored as a whole number", lines);
            Assert.Contains(model.Items.OfType<ConfigDisplayHeading>(), h => h.Title == "~Other~");
        }

        [Theory]
        [InlineData("")]
        [InlineData("[1]")]
        [InlineData("{} {}")]
        [InlineData("// nothing")]
        [InlineData("{ \"format\": 9 }")]
        [InlineData("{ \"format\": 1, \"configs\": [ 5, { \"file\": \"a/b\" }, { \"file\": \"a\", \"side\": \"x\", \"applies\": 1, \"settings\": [ 1, { \"path\": \"a..b\" }, { \"path\": \"p\", \"min\": \"x\", \"title\": 1, \"options\": [], \"control\": \"knob\", \"hidden\": 1 } ] } ] }")]
        public void DeclarationParser_WarningsStayEnglish(string json)
        {
            string lines = SameInBoth(() =>
            {
                List<string> found = new List<string>();
                ConfigDeclarationParser.Parse(json, "mymod.zip", found);
                return string.Join("\n", found);
            });
            Assert.NotEqual("", lines);
        }

        [Theory]
        [InlineData("[1]")]
        [InlineData("{ \"file\": [1] }")]
        [InlineData("{ \"file\": \"a/b.json\" }")]
        public void ConfigLibFileName_WarningsStayEnglish(string json)
        {
            string lines = SameInBoth(() =>
            {
                List<string> found = new List<string>();
                Assert.Null(ModDeclarationReader.ParseConfigLibFileName(json, "mymod.zip", found));
                return string.Join("\n", found);
            });
            Assert.NotEqual("", lines);
        }

        [Fact]
        public void OtherConfigsTitle_FollowsTheLanguage_AModsNameDoesNot()
        {
            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(new[] { "mymod.json", "stray.json" },
                new[] { new ModConfigSource { ModId = "mymod", Name = "Other configs" } }, null);

            Assert.Equal(new[] { "Other configs", "Other configs" }, groups.Select(g => g.Title));
            Use("de", ("Other configs", "Andere"));
            Assert.Equal(new[] { "Other configs", "Andere" }, groups.Select(g => g.Title));
            Use("fr", ("Other configs", "Autres"));
            Assert.Equal(new[] { "Other configs", "Autres" }, groups.Select(g => g.Title));
            locale = "en";
            Assert.Equal(new[] { "Other configs", "Other configs" }, groups.Select(g => g.Title));
        }

        [Fact]
        public void Dropdown_UnlistedValue_KeepsItsIndexInAnyLanguage()
        {
            ConfigSettingEdit edit = new ConfigSettingEdit(new ConfigDisplaySetting
            {
                Path = ConfigSessionFakes.P("mode"),
                Control = ConfigControl.Dropdown,
                Options = new[] { "a", "b" }.Select(v => new ConfigDisplayOption { Value = v, Label = v }).ToList()
            }, new JValue(7L));

            Assert.Equal(2, SettingsTabsApiRules.ValueOf(edit));
            Use("de", ("(not a listed choice)", "(nicht in der Liste)"));
            Assert.Equal(new[] { "a", "b", "7 (nicht in der Liste)" }, SettingsTabsApiRules.DropdownLabels(edit, out _));
            Assert.Equal(2, SettingsTabsApiRules.ValueOf(edit));

            Assert.True(SettingsTabsApiRules.TrySetValue(edit, 0, out _));
            Assert.Equal(0, SettingsTabsApiRules.ValueOf(edit));
            Use("fr", ("(not a listed choice)", "(hors liste)"));
            Assert.True(SettingsTabsApiRules.TrySetValue(edit, 2, out _));
            Assert.Equal(2, SettingsTabsApiRules.ValueOf(edit));
            Assert.False(edit.Changed);
        }

        // ---------------------------------------------------------------- mod browser

        [Theory]
        [InlineData("{0} tarafından", null, "", " tarafından")]
        [InlineData("{0} tarafından", "Handy", "", " tarafından - Handy")]
        [InlineData("a {0} műve", null, "a ", " műve")]
        [InlineData("a {0} műve", "Handy", "a ", " műve - Handy")]
        [InlineData("von {0}", "Handy", "von ", " - Handy")]
        [InlineData("{0}", "Handy", "", " - Handy")]
        public void RowSublineSpans_FollowTheTranslationsWordOrder(string translation, string summary, string before, string after)
        {
            Use("de", ("by {0}", translation));

            Assert.True(ModDbBrowserUi.RowSublineSpans(Item("Bob", summary), out string prefix, out string author, out string rest));
            Assert.Equal((before, "Bob", after), (prefix, author, rest));
            Assert.Equal(ModDbBrowserUi.RowSubline(Item("Bob", summary)), prefix + author + rest);
        }

        [Fact]
        public void SortOptionLabel_EveryOptionHasItsOwnTranslatedLabel()
        {
            string[] Labels() => ModDbBrowserUi.SortOptions.Select(o => ModDbBrowserUi.SortOptionLabel(o.Sort)).ToArray();

            string[] english = Labels();
            Assert.Equal(new[] { "Downloads (most)", "Follows (most)", "Trending", "Updated (newest)", "Comments (most)", "Name A-Z" }, english);

            UseEverything();
            Assert.Equal(english.Select(label => "~" + label + "~"), Labels());
        }

        [Theory]
        [InlineData("ru", 1, "1 one")]
        [InlineData("ru", 21, "21 one")]
        [InlineData("ru", 2, "2 few")]
        [InlineData("ru", 999, "999 many")]
        [InlineData("ru", 1001, "1k many")]
        [InlineData("pl", 1, "1 one")]
        [InlineData("pl", 999, "999 many")]
        [InlineData("pl", 1001, "1k many")]
        [InlineData("cs", 1, "1 one")]
        [InlineData("cs", 999, "999 other")]
        [InlineData("cs", 1001, "1k other")]
        public void RowMeta_PluralFormFitsTheNumberShown(string language, int downloads, string expected)
        {
            Use(language, ("{1} downloads", PluralRules.Forms(language).ToDictionary(form => form, form => "{1} " + form)));
            Assert.Equal(expected, ModDbBrowserUi.RowMeta(Item(null, downloads: downloads)));
        }

        // ---------------------------------------------------------------- mod manager

        [Fact]
        public void StatusText_CountsTheTotalNotTheEnabled()
        {
            Assert.Equal("1 of 1 mods on", ModManagerLayoutRules.StatusText(1, 1, 0, null));
            Assert.Equal("0 of 1 mods on", ModManagerLayoutRules.StatusText(0, 1, 0, null));

            Use("de",
                ("{1} of {0} mods on", Forms(("one", "{1} von {0} Mod an"), ("other", "{1} von {0} Mods an"))),
                ("{0} updates available", Forms(("one", "{0} Update"), ("other", "{0} Updates"))),
                ("{0} applied", "aktiv: {0}"));
            Assert.Equal("0 von 1 Mod an", ModManagerLayoutRules.StatusText(0, 1, 0, null));
            Assert.Equal("1 von 1 Mod an · 1 Update · aktiv: Main", ModManagerLayoutRules.StatusText(1, 1, 1, "Main"));
            Assert.Equal("1 von 2 Mods an · 2 Updates", ModManagerLayoutRules.StatusText(1, 2, 2, null));
        }

        [Fact]
        public void ViewingHint_Translated()
        {
            Use("de",
                ("Viewing the applied profile: changes apply at once.", "Aktiv."),
                ("Viewing this profile: changes apply on Apply Profile.", "Dieses."),
                ("Viewing {0}: changes apply on Apply Profile.", "Anwenden gilt für {0}."));

            Assert.Equal("Aktiv.", ModManagerLayoutRules.ViewingHint(true, "Pack"));
            Assert.Equal("Dieses.", ModManagerLayoutRules.ViewingHint(false, " "));
            Assert.Equal("Anwenden gilt für Pack {0}.", ModManagerLayoutRules.ViewingHint(false, " Pack {0} "));
        }

        [Theory]
        [InlineData(0, 0, "none")]
        [InlineData(1, 0, "1 e-one")]
        [InlineData(3, 0, "3 e-few")]
        [InlineData(11, 0, "11 e-many")]
        [InlineData(0, 2, "2 w-few")]
        [InlineData(21, 5, "21 e-one, 5 w-many")]
        public void CountsText_PluralFormsOfBothParts(int errors, int problems, string expected)
        {
            Use("ru",
                ("No errors", "none"),
                ("{0} errors", Forms(("one", "{0} e-one"), ("few", "{0} e-few"), ("many", "{0} e-many"))),
                ("{0} warnings", Forms(("one", "{0} w-one"), ("few", "{0} w-few"), ("many", "{0} w-many"))));
            Assert.Equal(expected, OperationLogRules.CountsText(errors, problems));
        }

        // ---------------------------------------------------------------- what leaves the game

        [Fact]
        public void ErrorReport_StaysEnglish_TheWindowDoesNot()
        {
            OperationLogLine[] lines = new[] { OperationLogLevel.Info, OperationLogLevel.Info, OperationLogLevel.Warning, OperationLogLevel.Error }
                .Select((level, i) => new OperationLogLine { Time = new DateTime(2026, 1, 2, 3, 4, i), Level = level, Text = "line " + i }).ToArray();

            string report = SameInBoth(() => OperationLogRules.ErrorReport(null, lines, contextBefore: 1));
            Assert.Equal("BetterMods - operation log\n...\n03:04:01       line 1\n03:04:02 WARN  line 2\n03:04:03 ERROR line 3\n", report);

            Assert.Equal("BetterMods - Purge\n(nothing was logged)\n", SameInBoth(() => OperationLogRules.ErrorReport("Purge", null)));
            Assert.Equal("~(nothing was logged)~", OperationLogRules.ToVtml(null, null, null));
        }

        [Fact]
        public void LogLines_StayEnglish()
        {
            Assert.Equal("an unknown game version", SameInBoth(() => ProfileGameVersionRules.LogLabel(null)));
            Assert.Equal("~an unknown game version~", ProfileGameVersionRules.Label(null));

            TimeSpan window = TimeSpan.FromMinutes(10);
            foreach (CompatWorkaround workaround in CompatWorkarounds.All)
            {
                SameInBoth(() => workaround.HackUsedMessage("1.0.0", window) + "\n" + workaround.TheirMistakeMessage("1.0.0", window));
            }

            // Built from several counted parts, and logged through Tr.Both.
            PurgeKeyCleanup cleanup = new PurgeKeyCleanup { LiveRemoved = 1, BareIdsReplaced = 2, ProfilesChanged = 3, OtherVersionProfilesChanged = 1 };
            SameInBoth(() => Tr.Both(() => VersionPurgeRules.StaleCleanupLogText("mymod", cleanup)).English);
        }

        [Fact]
        public void ProfileExport_IsByteIdentical()
        {
            SharedProfile profile = new SharedProfile { Name = "Größe", Description = "Déjà vu", GameVersion = "1.22.7", ExportedBy = "BetterMods 1.2.0" };
            profile.Mods.Add(new SharedProfileMod { ModId = "carryon", Version = "1.8.0", Name = "Carry On" });
            profile.Mods.Add(new SharedProfileMod { ModId = "alpha", Version = "2.0.0" });

            byte[] english = Encoding.UTF8.GetBytes(ProfileShareFormat.Serialize(profile));
            UseEverything();
            Assert.Equal(english, Encoding.UTF8.GetBytes(ProfileShareFormat.Serialize(profile)));
        }

        [Fact]
        public void ProfileWithoutAName_GetsTheEnglishDefault()
        {
            Assert.Contains("\"name\": \"Imported profile\"", SameInBoth(() => ProfileShareFormat.Serialize(new SharedProfile())));
            Assert.Equal("Imported profile", SameInBoth(() => ProfileShareFormat.Parse("{ \"mods\": [] }", out _).Name));
        }
    }
}
