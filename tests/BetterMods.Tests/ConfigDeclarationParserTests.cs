using System.Collections.Generic;
using System.Linq;
using BetterMods.Config;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    public class ConfigDeclarationParserTests
    {
        // ---------------------------------------------------------------- helpers

        private static ConfigDeclarationFile ParseOk(string json, List<string> warnings = null)
        {
            ConfigDeclarationFile file = ConfigDeclarationParser.Parse(json, "test.zip!bettermods-config.json", warnings);
            Assert.True(file != null, "expected a declaration; warnings: " + string.Join(" | ", warnings ?? new List<string>()));
            return file;
        }

        /// <summary>A v1 declaration with one config "mymod.json" holding the given raw settings.</summary>
        private static string WithSettings(params string[] rawSettings)
        {
            return "{\"format\":1,\"configs\":[{\"file\":\"mymod\",\"settings\":[" + string.Join(",", rawSettings) + "]}]}";
        }

        private static List<ConfigEntry> Entries(string json, List<string> warnings)
        {
            ConfigDeclarationFile file = ParseOk(json, warnings);
            Assert.Single(file.Configs);
            return file.Configs[0].Entries.ToList();
        }

        private static ConfigSettingEntry OneSetting(string rawSetting, List<string> warnings)
        {
            List<ConfigEntry> entries = Entries(WithSettings(rawSetting), warnings);
            Assert.Single(entries);
            return Assert.IsType<ConfigSettingEntry>(entries[0]);
        }

        // ---------------------------------------------------------------- a valid file

        [Fact]
        public void Parse_ValidV1File()
        {
            const string json = @"{
  ""$schema"": ""https://example.invalid/bettermods-config.schema.json"",
  // a line comment
  ""format"": 1,
  /* a block comment */
  ""configs"": [
    {
      ""file"": ""mymod"",
      ""side"": ""server"",
      ""applies"": ""live"",
      ""settings"": [
        { ""heading"": ""Loot"" },
        { ""path"": ""loot.rate"", ""title"": ""Rate"", ""description"": ""How often"", ""min"": 0, ""max"": 10, ""step"": 0.5, ""default"": 1, ""control"": ""slider"" },
        { ""path"": ""mode"", ""options"": [""Off"", ""On""] },
        { ""path"": ""level"", ""options"": [{ ""value"": 1, ""label"": ""Low"" }, { ""value"": 2 }], ""control"": ""dropdown"" },
        { ""path"": ""secret"", ""hidden"": true }
      ]
    },
    { ""file"": ""other.json"" }
  ]
}";
            List<string> warnings = new List<string>();
            ConfigDeclarationFile file = ParseOk(json, warnings);

            Assert.Empty(warnings);
            Assert.Equal(1, file.Format);
            Assert.Equal("test.zip!bettermods-config.json", file.Source);
            Assert.Equal(2, file.Configs.Count);

            ConfigDeclaration first = file.Configs[0];
            Assert.Equal("mymod.json", first.File);
            Assert.Equal(ConfigSide.Server, first.Side);
            Assert.Equal(ConfigApplies.Live, first.Applies);
            Assert.Equal(5, first.Entries.Count);

            Assert.Equal("Loot", Assert.IsType<ConfigHeadingEntry>(first.Entries[0]).Title);

            ConfigSettingEntry rate = Assert.IsType<ConfigSettingEntry>(first.Entries[1]);
            Assert.Equal("loot.rate", rate.PathText);
            Assert.Equal("loot.rate", rate.Path.ToString());
            Assert.Equal("Rate", rate.Title);
            Assert.Equal("How often", rate.Description);
            Assert.Equal(0d, rate.Min);
            Assert.Equal(10d, rate.Max);
            Assert.Equal(0.5d, rate.Step);
            Assert.Equal(1L, rate.Default.Value<long>());
            Assert.Equal(ConfigControl.Slider, rate.Control);
            Assert.False(rate.Hidden);
            Assert.Null(rate.Options);

            ConfigSettingEntry mode = Assert.IsType<ConfigSettingEntry>(first.Entries[2]);
            Assert.True(mode.OptionsArePlain);
            Assert.Equal(new[] { "Off", "On" }, mode.Options.Select(o => o.Label));
            Assert.All(mode.Options, o => Assert.Null(o.Value));
            Assert.Null(mode.Control);
            Assert.Null(mode.Title);
            Assert.Null(mode.Min);

            ConfigSettingEntry level = Assert.IsType<ConfigSettingEntry>(first.Entries[3]);
            Assert.False(level.OptionsArePlain);
            Assert.Equal(ConfigControl.Dropdown, level.Control);

            Assert.True(Assert.IsType<ConfigSettingEntry>(first.Entries[4]).Hidden);

            ConfigDeclaration second = file.Configs[1];
            Assert.Equal("other.json", second.File);
            Assert.Equal(ConfigSide.Both, second.Side);
            Assert.Equal(ConfigApplies.NextWorldLoad, second.Applies);
            Assert.Empty(second.Entries);
        }

        [Fact]
        public void Parse_NullSourceAndNullWarnings_AreFine()
        {
            Assert.NotNull(ConfigDeclarationParser.Parse("{\"format\":1,\"configs\":[{\"file\":5}]}", null, null));
            Assert.Null(ConfigDeclarationParser.Parse("nope", null, null));
        }

        // ---------------------------------------------------------------- whole-file rejections

        [Theory]
        [InlineData("{\"format\":1,\"configs\":[")]       // invalid JSON
        [InlineData("not json at all")]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("[]")]                                 // root is an array
        [InlineData("[{\"format\":1,\"configs\":[]}]")]
        [InlineData("{\"configs\":[]}")]                   // missing format
        [InlineData("{\"format\":2,\"configs\":[]}")]
        [InlineData("{\"format\":0,\"configs\":[]}")]
        [InlineData("{\"format\":\"1\",\"configs\":[]}")]
        [InlineData("{\"format\":1.0,\"configs\":[]}")]
        [InlineData("{\"format\":null,\"configs\":[]}")]
        [InlineData("{\"format\":true,\"configs\":[]}")]
        [InlineData("{\"format\":1}")]                     // configs missing
        [InlineData("{\"format\":1,\"configs\":{}}")]      // configs not a list
        [InlineData("{\"format\":1,\"configs\":\"a.json\"}")]
        [InlineData("{\"format\":1,\"configs\":null}")]
        public void Parse_UnreadableDeclaration_IsNullWithAWarning(string json)
        {
            List<string> warnings = new List<string>();
            Assert.Null(ConfigDeclarationParser.Parse(json, "x.zip!bettermods-config.json", warnings));
            Assert.Single(warnings);
            Assert.StartsWith("x.zip!bettermods-config.json", warnings[0]);
        }

        [Fact]
        public void Parse_EmptyConfigsList_IsValid()
        {
            List<string> warnings = new List<string>();
            ConfigDeclarationFile file = ParseOk("{\"format\":1,\"configs\":[]}", warnings);
            Assert.Empty(file.Configs);
            Assert.Empty(warnings);
        }

        // ---------------------------------------------------------------- config entries

        [Theory]
        [InlineData("{}")]
        [InlineData("{\"file\":5}")]
        [InlineData("{\"file\":\"\"}")]
        [InlineData("{\"file\":\"   \"}")]
        [InlineData("{\"file\":\"sub/x.json\"}")]
        [InlineData("{\"file\":\"sub\\\\x\"}")]
        [InlineData("{\"file\":\"..\"}")]
        [InlineData("\"x.json\"")]
        public void Parse_BadConfigEntry_IsSkippedWithAWarning(string rawEntry)
        {
            List<string> warnings = new List<string>();
            ConfigDeclarationFile file = ParseOk("{\"format\":1,\"configs\":[" + rawEntry + ",{\"file\":\"good\"}]}", warnings);

            Assert.Single(file.Configs);
            Assert.Equal("good.json", file.Configs[0].File);
            Assert.Single(warnings);
            Assert.Contains("configs[0]", warnings[0]);
        }

        [Theory]
        [InlineData("mymod", "mymod.json")]
        [InlineData("mymod.json", "mymod.json")]
        [InlineData("  spaced  ", "spaced.json")]
        [InlineData("my.mod", "my.mod")] // has an extension already
        public void Parse_FileName_GetsJsonAdded(string declared, string expected)
        {
            ConfigDeclarationFile file = ParseOk("{\"format\":1,\"configs\":[{\"file\":\"" + declared + "\"}]}");
            Assert.Equal(expected, file.Configs[0].File);
        }

        [Fact]
        public void Parse_DuplicateFile_FirstWins()
        {
            List<string> warnings = new List<string>();
            ConfigDeclarationFile file = ParseOk(
                "{\"format\":1,\"configs\":[{\"file\":\"a\",\"side\":\"client\"},{\"file\":\"A.json\",\"side\":\"server\"},{\"file\":\"a.json\"}]}",
                warnings);

            Assert.Single(file.Configs);
            Assert.Equal("a.json", file.Configs[0].File);
            Assert.Equal(ConfigSide.Client, file.Configs[0].Side);
            Assert.Equal(2, warnings.Count);
            Assert.All(warnings, w => Assert.Contains("already declared", w));
        }

        // ---------------------------------------------------------------- side / applies

        [Theory]
        [InlineData("\"client\"", ConfigSide.Client, false)]
        [InlineData("\"CLIENT\"", ConfigSide.Client, false)]
        [InlineData("\"Server\"", ConfigSide.Server, false)]
        [InlineData("\"BOTH\"", ConfigSide.Both, false)]
        [InlineData("\"everywhere\"", ConfigSide.Both, true)]
        [InlineData("\" client\"", ConfigSide.Both, true)]
        [InlineData("1", ConfigSide.Both, true)]
        [InlineData("null", ConfigSide.Both, true)]
        public void Parse_Side(string raw, ConfigSide expected, bool warns)
        {
            List<string> warnings = new List<string>();
            ConfigDeclarationFile file = ParseOk("{\"format\":1,\"configs\":[{\"file\":\"a\",\"side\":" + raw + "}]}", warnings);
            Assert.Equal(expected, file.Configs[0].Side);
            Assert.Equal(warns ? 1 : 0, warnings.Count);
        }

        [Theory]
        [InlineData("\"live\"", ConfigApplies.Live, false)]
        [InlineData("\"LIVE\"", ConfigApplies.Live, false)]
        [InlineData("\"nextWorldLoad\"", ConfigApplies.NextWorldLoad, false)]
        [InlineData("\"NEXTWORLDLOAD\"", ConfigApplies.NextWorldLoad, false)]
        [InlineData("\"restart\"", ConfigApplies.NextWorldLoad, true)]
        [InlineData("true", ConfigApplies.NextWorldLoad, true)]
        public void Parse_Applies(string raw, ConfigApplies expected, bool warns)
        {
            List<string> warnings = new List<string>();
            ConfigDeclarationFile file = ParseOk("{\"format\":1,\"configs\":[{\"file\":\"a\",\"applies\":" + raw + "}]}", warnings);
            Assert.Equal(expected, file.Configs[0].Applies);
            Assert.Equal(warns ? 1 : 0, warnings.Count);
        }

        [Fact]
        public void Parse_SettingsNotAList_KeepsTheConfigWithoutSettings()
        {
            List<string> warnings = new List<string>();
            ConfigDeclarationFile file = ParseOk("{\"format\":1,\"configs\":[{\"file\":\"a\",\"settings\":{}}]}", warnings);
            Assert.Single(file.Configs);
            Assert.Empty(file.Configs[0].Entries);
            Assert.Single(warnings);
        }

        // ---------------------------------------------------------------- settings

        [Fact]
        public void Parse_HeadingVsPath()
        {
            List<string> warnings = new List<string>();
            List<ConfigEntry> entries = Entries(WithSettings("{\"heading\":\"General\"}", "{\"path\":\"a.b\"}"), warnings);
            Assert.Empty(warnings);
            Assert.Equal("General", Assert.IsType<ConfigHeadingEntry>(entries[0]).Title);
            Assert.Equal("a.b", Assert.IsType<ConfigSettingEntry>(entries[1]).Path.ToString());
        }

        [Fact]
        public void Parse_HeadingAndPath_IsReadAsAHeadingWithAWarning()
        {
            List<string> warnings = new List<string>();
            List<ConfigEntry> entries = Entries(WithSettings("{\"heading\":\"H\",\"path\":\"a\"}"), warnings);
            Assert.Single(entries);
            Assert.Equal("H", Assert.IsType<ConfigHeadingEntry>(entries[0]).Title);
            Assert.Single(warnings);
            Assert.Contains("read as a heading", warnings[0]);
        }

        [Theory]
        [InlineData("{\"path\":\"a..b\"}")]
        [InlineData("{\"path\":\"\"}")]
        [InlineData("{\"path\":\"a[x]\"}")]
        [InlineData("{\"path\":5}")]
        [InlineData("{\"title\":\"no path\"}")]
        [InlineData("{\"heading\":\"\"}")]
        [InlineData("{\"heading\":\"  \"}")]
        [InlineData("{\"heading\":3}")]
        [InlineData("\"a.b\"")]
        [InlineData("[]")]
        public void Parse_BadSetting_IsSkippedWithAWarning(string raw)
        {
            List<string> warnings = new List<string>();
            List<ConfigEntry> entries = Entries(WithSettings(raw, "{\"path\":\"ok\"}"), warnings);
            Assert.Single(entries);
            Assert.Equal("ok", Assert.IsType<ConfigSettingEntry>(entries[0]).PathText);
            Assert.Single(warnings);
            Assert.Contains("settings[0]", warnings[0]);
        }

        [Theory]
        [InlineData("min")]
        [InlineData("max")]
        [InlineData("step")]
        public void Parse_NonNumberMinMaxStep_IsDropped(string field)
        {
            foreach (string bad in new[] { "\"1\"", "true", "null", "[1]", "{}" })
            {
                List<string> warnings = new List<string>();
                ConfigSettingEntry setting = OneSetting("{\"path\":\"a\",\"" + field + "\":" + bad + "}", warnings);
                Assert.Null(setting.Min);
                Assert.Null(setting.Max);
                Assert.Null(setting.Step);
                Assert.Single(warnings);
                Assert.Contains("\"" + field + "\" must be a number", warnings[0]);
            }
        }

        [Fact]
        public void Parse_MinAboveMax_DropsBoth()
        {
            List<string> warnings = new List<string>();
            ConfigSettingEntry setting = OneSetting("{\"path\":\"a\",\"min\":10,\"max\":1,\"step\":1}", warnings);
            Assert.Null(setting.Min);
            Assert.Null(setting.Max);
            Assert.Equal(1d, setting.Step);
            Assert.Single(warnings);
        }

        [Fact]
        public void Parse_MinEqualsMax_IsKept_AndOneSidedRangesAreKept()
        {
            ConfigSettingEntry equal = OneSetting("{\"path\":\"a\",\"min\":3,\"max\":3}", null);
            Assert.Equal(3d, equal.Min);
            Assert.Equal(3d, equal.Max);

            ConfigSettingEntry minOnly = OneSetting("{\"path\":\"a\",\"min\":-2.5}", null);
            Assert.Equal(-2.5d, minOnly.Min);
            Assert.Null(minOnly.Max);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-1")]
        [InlineData("-0.5")]
        public void Parse_StepNotAboveZero_IsDropped(string step)
        {
            List<string> warnings = new List<string>();
            ConfigSettingEntry setting = OneSetting("{\"path\":\"a\",\"step\":" + step + "}", warnings);
            Assert.Null(setting.Step);
            Assert.Single(warnings);
        }

        [Fact]
        public void Parse_TitleAndDescriptionMustBeText()
        {
            List<string> warnings = new List<string>();
            ConfigSettingEntry setting = OneSetting("{\"path\":\"a\",\"title\":5,\"description\":[]}", warnings);
            Assert.Null(setting.Title);
            Assert.Null(setting.Description);
            Assert.Equal(2, warnings.Count);
        }

        [Fact]
        public void Parse_Default_IsCopied_AndANullDefaultIsAJsonNull()
        {
            ConfigSettingEntry setting = OneSetting("{\"path\":\"a\",\"default\":{\"x\":[1,2]}}", null);
            Assert.True(JToken.DeepEquals(JToken.Parse("{\"x\":[1,2]}"), setting.Default));
            Assert.Null(setting.Default.Parent);

            ConfigSettingEntry nullDefault = OneSetting("{\"path\":\"a\",\"default\":null}", null);
            Assert.NotNull(nullDefault.Default);
            Assert.Equal(JTokenType.Null, nullDefault.Default.Type);

            Assert.Null(OneSetting("{\"path\":\"a\"}", null).Default);
        }

        // ---------------------------------------------------------------- options

        [Fact]
        public void Parse_PlainStringOptions()
        {
            List<string> warnings = new List<string>();
            ConfigSettingEntry setting = OneSetting("{\"path\":\"a\",\"options\":[\"Off\",\"Sparse\",\"Dense\"]}", warnings);
            Assert.Empty(warnings);
            Assert.True(setting.OptionsArePlain);
            Assert.Equal(new[] { "Off", "Sparse", "Dense" }, setting.Options.Select(o => o.Label));
            Assert.All(setting.Options, o => Assert.Null(o.Value));
        }

        [Fact]
        public void Parse_ValueLabelOptions_LabelDefaultsToTheValue()
        {
            List<string> warnings = new List<string>();
            ConfigSettingEntry setting = OneSetting(
                "{\"path\":\"a\",\"options\":[{\"value\":1,\"label\":\"One\"},{\"value\":2.5},{\"value\":\"txt\"},{\"value\":true,\"label\":7},{\"value\":null}]}",
                warnings);

            Assert.Empty(warnings);
            Assert.False(setting.OptionsArePlain);
            Assert.Equal(5, setting.Options.Count);
            Assert.Equal(new[] { "One", "2.5", "txt", "true", "null" }, setting.Options.Select(o => o.Label));
            Assert.Equal(JTokenType.Integer, setting.Options[0].Value.Type);
            Assert.Equal(JTokenType.Float, setting.Options[1].Value.Type);
            Assert.Equal(JTokenType.Null, setting.Options[4].Value.Type);
        }

        [Theory]
        [InlineData("[\"a\",{\"value\":1}]")]  // mixed
        [InlineData("[\"a\",1]")]
        [InlineData("[{\"label\":\"no value\"}]")]
        [InlineData("[1,2]")]
        [InlineData("[]")]                     // empty
        [InlineData("\"a\"")]                  // not a list
        [InlineData("{}")]
        public void Parse_UnusableOptions_AreIgnoredWithAWarning(string raw)
        {
            List<string> warnings = new List<string>();
            ConfigSettingEntry setting = OneSetting("{\"path\":\"a\",\"options\":" + raw + "}", warnings);
            Assert.Null(setting.Options);
            Assert.False(setting.OptionsArePlain);
            Assert.Single(warnings);
            Assert.Contains("\"options\"", warnings[0]);
        }

        // ---------------------------------------------------------------- control / hidden / unknowns

        [Fact]
        public void Parse_UnknownControl_IsNullWithAWarning()
        {
            List<string> warnings = new List<string>();
            ConfigSettingEntry setting = OneSetting("{\"path\":\"a\",\"control\":\"knob\"}", warnings);
            Assert.Null(setting.Control);
            Assert.Single(warnings);
            Assert.Contains("knob", warnings[0]);
        }

        [Fact]
        public void Parse_ControlJsonIsNotDeclarable()
        {
            List<string> warnings = new List<string>();
            Assert.Null(OneSetting("{\"path\":\"a\",\"control\":\"json\"}", warnings).Control);
            Assert.Single(warnings);
        }

        [Theory]
        [InlineData("\"yes\"")]
        [InlineData("1")]
        [InlineData("null")]
        public void Parse_NonBoolHidden_IsIgnored(string raw)
        {
            List<string> warnings = new List<string>();
            ConfigSettingEntry setting = OneSetting("{\"path\":\"a\",\"hidden\":" + raw + "}", warnings);
            Assert.False(setting.Hidden);
            Assert.Single(warnings);
        }

        [Fact]
        public void Parse_UnknownFieldsAndSchema_AreIgnoredSilently()
        {
            List<string> warnings = new List<string>();
            ConfigDeclarationFile file = ParseOk(
                "{\"$schema\":\"x\",\"format\":1,\"future\":{\"a\":1},\"configs\":[{\"file\":\"a\",\"colour\":\"red\",\"settings\":[{\"path\":\"p\",\"tooltip\":\"t\",\"unit\":\"%\"},{\"heading\":\"H\",\"icon\":\"x\"}]}]}",
                warnings);
            Assert.Empty(warnings);
            Assert.Equal(2, file.Configs[0].Entries.Count);
        }

        [Fact]
        public void Parse_CommentsInsideTheDeclaration_AreTolerated()
        {
            const string json = "/* lead */ {\"format\": /* inline */ 1, // eol\n \"configs\": [ /* in list */ {\"file\": \"a\", \"settings\": [ // x\n {\"path\": \"p\"} /* after */ ]} ]} // trail";
            List<string> warnings = new List<string>();
            ConfigDeclarationFile file = ParseOk(json, warnings);
            Assert.Empty(warnings);
            Assert.Single(file.Configs);
            Assert.Single(file.Configs[0].Entries);
        }

        // ---------------------------------------------------------------- NormalizeFileName / ParseControl

        [Theory]
        [InlineData("mymod", "mymod.json")]
        [InlineData("mymod.json", "mymod.json")]
        [InlineData("MyMod.JSON", "MyMod.JSON")]
        [InlineData(" mymod ", "mymod.json")]
        [InlineData("settings.cfg", "settings.cfg")]
        [InlineData(null, null)]
        [InlineData("", null)]
        [InlineData("   ", null)]
        [InlineData("a/b.json", null)]
        [InlineData("a\\b", null)]
        [InlineData("/abs.json", null)]
        [InlineData(".", null)]
        [InlineData("..", null)]
        public void NormalizeFileName(string input, string expected)
        {
            Assert.Equal(expected, ConfigDeclarationParser.NormalizeFileName(input));
        }

        [Theory]
        [InlineData("switch", ConfigControl.Switch)]
        [InlineData("SLIDER", ConfigControl.Slider)]
        [InlineData(" Number ", ConfigControl.Number)]
        [InlineData("text", ConfigControl.Text)]
        [InlineData("DropDown", ConfigControl.Dropdown)]
        public void ParseControl_KnownNames(string name, ConfigControl expected)
        {
            Assert.Equal(expected, ConfigDeclarationParser.ParseControl(new JValue(name)));
        }

        [Theory]
        [InlineData("list")]
        [InlineData(" LIST ")]
        public void ParseControl_List(string name)
        {
            Assert.Equal(ConfigControl.List, ConfigDeclarationParser.ParseControl(new JValue(name)));
        }

        [Fact]
        public void Parse_ControlList_IsDeclarable()
        {
            List<string> warnings = new List<string>();
            Assert.Equal(ConfigControl.List, OneSetting("{\"path\":\"a\",\"control\":\"list\"}", warnings).Control);
            Assert.Empty(warnings);
        }

        [Fact]
        public void Parse_UnknownControl_WarningNamesList()
        {
            List<string> warnings = new List<string>();
            OneSetting("{\"path\":\"a\",\"control\":\"knob\"}", warnings);
            Assert.Single(warnings);
            Assert.Contains("or list", warnings[0]);
        }

        [Fact]
        public void ParseControl_UnknownOrNotText_IsNull()
        {
            Assert.Null(ConfigDeclarationParser.ParseControl(new JValue("json")));
            Assert.Null(ConfigDeclarationParser.ParseControl(new JValue("toggle")));
            Assert.Null(ConfigDeclarationParser.ParseControl(new JValue("")));
            Assert.Null(ConfigDeclarationParser.ParseControl(new JValue(1)));
            Assert.Null(ConfigDeclarationParser.ParseControl(JValue.CreateNull()));
            Assert.Null(ConfigDeclarationParser.ParseControl(new JArray("switch")));
            Assert.Null(ConfigDeclarationParser.ParseControl(null));
        }
    }
}
