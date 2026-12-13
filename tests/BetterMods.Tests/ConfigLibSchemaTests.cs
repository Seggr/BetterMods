using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Config;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    public class ConfigLibSchemaTests
    {
        // ---------------------------------------------------------------- helpers

        private const string File = "mymod.json";

        private static ConfigDeclaration Parse(string json, List<string> warnings = null, Func<string, string> translate = null)
        {
            return ConfigLibSchema.Parse(json, File, "mymod.zip!configlib-patches.json", translate, warnings);
        }

        private static List<ConfigSettingEntry> Settings(ConfigDeclaration declaration) => declaration.Entries.OfType<ConfigSettingEntry>().ToList();

        /// <summary>"path" per setting, "# title" per heading, in order.</summary>
        private static List<string> Shape(ConfigDeclaration declaration)
        {
            return declaration.Entries.Select(e => e is ConfigHeadingEntry h ? "# " + h.Title : ((ConfigSettingEntry)e).PathText).ToList();
        }

        // ---------------------------------------------------------------- grouped settings

        [Fact]
        public void Parse_Grouped_SortsByWeight_StableForEqualWeights_NegativeCountsAsZero()
        {
            string json = @"{
                ""file"": ""mymod.json"",
                ""settings"": {
                    ""boolean"": { ""Heavy"": { ""weight"": 5 }, ""First"": { }, ""Negative"": { ""weight"": -3 } },
                    ""integer"": { ""Light"": { ""weight"": 1 }, ""Second"": { ""weight"": 0 } }
                }
            }";

            ConfigDeclaration declaration = Parse(json);

            Assert.NotNull(declaration);
            Assert.Equal(File, declaration.File);
            // weight 0 (First, Negative as 0, Second) keep file order, then Light (1), then Heavy (5).
            Assert.Equal(new[] { "First", "Negative", "Second", "Light", "Heavy" }, Shape(declaration));
        }

        [Fact]
        public void Parse_Grouped_RangeValuesHideDefault()
        {
            string json = @"{
                ""settings"": {
                    ""integer"": {
                        ""Radius"": { ""ingui"": ""Search radius"", ""comment"": ""How far to look"", ""range"": { ""min"": 1, ""max"": 32, ""step"": 1 }, ""default"": 8 }
                    },
                    ""string"": {
                        ""Mode"": { ""values"": [ ""fast"", ""slow"", null, { ""x"": 1 } ], ""default"": ""fast"", ""hide"": true }
                    },
                    ""boolean"": {
                        ""Enabled"": { ""range"": { ""min"": 0, ""max"": 1 }, ""values"": [ true, false ], ""default"": true }
                    }
                }
            }";

            List<ConfigSettingEntry> settings = Settings(Parse(json));
            ConfigSettingEntry radius = settings.Single(s => s.PathText == "Radius");
            ConfigSettingEntry mode = settings.Single(s => s.PathText == "Mode");
            ConfigSettingEntry enabled = settings.Single(s => s.PathText == "Enabled");

            Assert.Equal("Search radius", radius.Title);
            Assert.Equal("How far to look", radius.Description);
            Assert.Equal(1.0, radius.Min);
            Assert.Equal(32.0, radius.Max);
            Assert.Equal(1.0, radius.Step);
            Assert.Equal(8, radius.Default.Value<int>());
            Assert.False(radius.Hidden);
            Assert.Null(radius.Options);
            Assert.False(radius.OptionsArePlain);

            Assert.True(mode.Hidden);
            Assert.Equal(new[] { "fast", "slow" }, mode.Options.Select(o => o.Value.Value<string>()));
            Assert.Equal("fast", mode.Default.Value<string>());
            Assert.Null(mode.Min);

            // A boolean gets no range and no values list.
            Assert.Null(enabled.Min);
            Assert.Null(enabled.Max);
            Assert.Null(enabled.Options);
            Assert.True(enabled.Default.Value<bool>());
        }

        [Fact]
        public void Parse_OtherType_GetsNoRangeOrValues()
        {
            string json = @"{ ""settings"": { ""other"": { ""Thing"": { ""range"": { ""min"": 0, ""max"": 5 }, ""values"": [ 1, 2 ] } } } }";
            ConfigSettingEntry thing = Settings(Parse(json)).Single();
            Assert.Null(thing.Min);
            Assert.Null(thing.Options);
        }

        [Fact]
        public void Parse_InvertedRangeAndBadStep_AreDropped()
        {
            string json = @"{ ""settings"": { ""float"": {
                ""Inverted"": { ""range"": { ""min"": 10, ""max"": 1, ""step"": 0.5 } },
                ""ZeroStep"": { ""range"": { ""min"": 0, ""max"": 1, ""step"": 0 } },
                ""TextStep"": { ""range"": { ""min"": 0, ""max"": 1, ""step"": ""big"" } }
            } } }";

            List<ConfigSettingEntry> settings = Settings(Parse(json));
            ConfigSettingEntry inverted = settings.Single(s => s.PathText == "Inverted");
            Assert.Null(inverted.Min);
            Assert.Null(inverted.Max);
            Assert.Equal(0.5, inverted.Step);

            ConfigSettingEntry zero = settings.Single(s => s.PathText == "ZeroStep");
            Assert.Equal(0.0, zero.Min);
            Assert.Equal(1.0, zero.Max);
            Assert.Null(zero.Step);

            Assert.Null(settings.Single(s => s.PathText == "TextStep").Step);
        }

        [Fact]
        public void Parse_HideMustBeABoolean()
        {
            string json = @"{ ""settings"": { ""boolean"": { ""A"": { ""hide"": ""true"" }, ""B"": { ""hide"": false }, ""C"": { ""HIDE"": true } } } }";
            List<ConfigSettingEntry> settings = Settings(Parse(json));
            Assert.False(settings.Single(s => s.PathText == "A").Hidden);
            Assert.False(settings.Single(s => s.PathText == "B").Hidden);
            Assert.True(settings.Single(s => s.PathText == "C").Hidden);
        }

        [Fact]
        public void Parse_DefaultIsACopy()
        {
            string json = @"{ ""settings"": { ""other"": { ""List"": { ""default"": [ 1, 2 ] } } } }";
            ConfigSettingEntry list = Settings(Parse(json)).Single();
            Assert.Equal(JTokenType.Array, list.Default.Type);
            Assert.Null(list.Default.Parent);
        }

        [Fact]
        public void Parse_NameOverridesCode_AndSplitsIntoAPath()
        {
            string json = @"{ ""settings"": { ""integer"": { ""CODE"": { ""name"": ""Section/Items/2/Count"" } } } }";
            ConfigSettingEntry setting = Settings(Parse(json)).Single();
            Assert.Equal("Section/Items/2/Count", setting.PathText);
            Assert.Equal("Section.Items[2].Count", setting.Path.ToString());
        }

        [Fact]
        public void Parse_PropertyNamesMatchCaseInsensitively()
        {
            string json = @"{ ""Settings"": [ { ""TYPE"": ""integer"", ""Code"": ""A"", ""Range"": { ""Min"": 1, ""Max"": 2 }, ""InGui"": ""Label"" } ] }";
            ConfigSettingEntry a = Settings(Parse(json)).Single();
            Assert.Equal("A", a.PathText);
            Assert.Equal(1.0, a.Min);
            Assert.Equal(2.0, a.Max);
            Assert.Equal("Label", a.Title);
        }

        // ---------------------------------------------------------------- array settings

        [Fact]
        public void Parse_Array_KeepsFileOrderAndSeparators()
        {
            string json = @"{ ""settings"": [
                { ""type"": ""separator"", ""title"": ""General"" },
                { ""type"": ""boolean"", ""code"": ""Zeta"", ""weight"": 99 },
                { ""type"": ""integer"", ""code"": ""Alpha"", ""weight"": 1 },
                { ""type"": ""separator"" },
                { ""type"": ""separator"", ""title"": ""   "" },
                { ""type"": ""separator"", ""title"": ""mymod:untranslated-heading"" },
                ""not an object"",
                { ""type"": ""separator"", ""title"": ""Advanced"" },
                { ""type"": ""float"", ""code"": ""Beta"" }
            ] }";

            List<string> warnings = new List<string>();
            ConfigDeclaration declaration = Parse(json, warnings);

            // Array order is file order (weight ignored); blank and untranslated lang-key headings dropped.
            Assert.Equal(new[] { "# General", "Zeta", "Alpha", "# Advanced", "Beta" }, Shape(declaration));
            Assert.Empty(warnings);
        }

        [Fact]
        public void Parse_SeparatorTitleIsTranslated()
        {
            string json = @"{ ""settings"": [ { ""type"": ""separator"", ""title"": ""mymod:general"" }, { ""type"": ""boolean"", ""code"": ""A"" } ] }";
            ConfigDeclaration declaration = Parse(json, translate: key => key == "mymod:general" ? "General" : null);
            Assert.Equal(new[] { "# General", "A" }, Shape(declaration));
        }

        // ---------------------------------------------------------------- skipped settings

        [Fact]
        public void Parse_MappingAndSpecialPaths_AreSkippedWithOneWarning()
        {
            string json = @"{ ""settings"": [
                { ""type"": ""string"", ""code"": ""Mapped"", ""mapping"": { ""Low"": 1, ""High"": 2 } },
                { ""type"": ""string"", ""code"": ""EmptyMapping"", ""mapping"": { } },
                { ""type"": ""integer"", ""code"": ""List/-/Count"" },
                { ""type"": ""integer"", ""code"": ""List/1-3/Count"" },
                { ""type"": ""integer"", ""code"": ""List/1..3/Count"" },
                { ""type"": ""integer"", ""code"": ""List/@@cond/Count"" },
                { ""type"": ""integer"", ""code"": ""List/code=x/Count"" },
                { ""type"": ""integer"", ""code"": ""Kept"" }
            ] }";

            List<string> warnings = new List<string>();
            ConfigDeclaration declaration = Parse(json, warnings);

            Assert.Equal(new[] { "EmptyMapping", "Kept" }, Shape(declaration));
            string warning = Assert.Single(warnings);
            Assert.StartsWith("mymod.zip!configlib-patches.json: 6 ConfigLib settings are shown as found in mymod.json", warning);
        }

        [Fact]
        public void Parse_OneSkippedSetting_SingularWarning_DefaultSource()
        {
            string json = @"{ ""settings"": [ { ""type"": ""integer"", ""code"": ""a/-"" }, { ""type"": ""integer"", ""code"": ""b"" } ] }";
            List<string> warnings = new List<string>();
            ConfigLibSchema.Parse(json, File, null, null, warnings);
            Assert.Equal(ModDeclarationReader.ConfigLibFileName + ": 1 ConfigLib setting is shown as found in mymod.json (mapped, or a path BetterMods does not edit)", Assert.Single(warnings));
        }

        [Fact]
        public void Parse_SettingWithoutCodeOrName_IsSkipped()
        {
            string json = @"{ ""settings"": [ { ""type"": ""integer"" }, { ""type"": ""integer"", ""code"": ""b"" } ] }";
            List<string> warnings = new List<string>();
            Assert.Equal(new[] { "b" }, Shape(Parse(json, warnings)));
            Assert.Single(warnings);
        }

        // ---------------------------------------------------------------- nothing to describe

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("not json")]
        [InlineData("[ 1, 2 ]")]
        [InlineData("{ }")]
        [InlineData("{ \"settings\": 5 }")]
        [InlineData("{ \"settings\": [ ] }")]
        [InlineData("{ \"settings\": { \"boolean\": 3 } }")]
        [InlineData("{ \"settings\": [ { \"type\": \"separator\", \"title\": \"Only a heading\" } ] }")]
        public void Parse_NothingDescribed_ReturnsNull(string json)
        {
            List<string> warnings = new List<string>();
            Assert.Null(Parse(json, warnings));
        }

        [Fact]
        public void Parse_AllSkipped_ReturnsNullButWarns()
        {
            List<string> warnings = new List<string>();
            Assert.Null(Parse(@"{ ""settings"": [ { ""type"": ""integer"", ""code"": ""a/-/b"" } ] }", warnings));
            Assert.Single(warnings);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void Parse_NoFileName_ReturnsNull(string fileName)
        {
            Assert.Null(ConfigLibSchema.Parse(@"{ ""settings"": [ { ""type"": ""integer"", ""code"": ""a"" } ] }", fileName, "src", null, null));
        }

        [Fact]
        public void Parse_ThrowingTranslate_FallsBackToTheText()
        {
            string json = @"{ ""settings"": [ { ""type"": ""integer"", ""code"": ""a"", ""ingui"": ""Plain label"" } ] }";
            ConfigSettingEntry a = Settings(Parse(json, translate: _ => throw new InvalidOperationException("boom"))).Single();
            Assert.Equal("Plain label", a.Title);
        }

        [Fact]
        public void Parse_UntranslatedLangKeyLabel_IsDropped()
        {
            string json = @"{ ""settings"": [ { ""type"": ""integer"", ""code"": ""a"", ""ingui"": ""mymod:label-a"", ""comment"": ""mymod:help-a"" } ] }";
            ConfigSettingEntry a = Settings(Parse(json, translate: _ => null)).Single();
            Assert.Null(a.Title);
            Assert.Null(a.Description);
        }

        // ---------------------------------------------------------------- PathFor

        [Theory]
        [InlineData("Radius", "Radius")]
        [InlineData("a/b/c", "a.b.c")]
        [InlineData("a/0/b", "a[0].b")]
        [InlineData("//a//b/", "a.b")]
        [InlineData("my-setting", "my-setting")]
        [InlineData("a-1", "a-1")]
        [InlineData("-1", "-1")]
        [InlineData("1-", "1-")]
        public void PathFor_Builds(string key, string expected)
        {
            ConfigPath path = ConfigLibSchema.PathFor(key);
            Assert.NotNull(path);
            Assert.Equal(expected, path.ToString());
        }

        [Fact]
        public void PathFor_WholeNumberIsAnIndex_OtherNumbersAreKeys()
        {
            Assert.True(ConfigLibSchema.PathFor("list/3").Equals(ConfigPath.FromSegments(new[] { ConfigPathSegment.ForKey("list"), ConfigPathSegment.ForIndex(3) })));
            Assert.True(ConfigLibSchema.PathFor("list/+3").Equals(ConfigPath.FromSegments(new[] { ConfigPathSegment.ForKey("list"), ConfigPathSegment.ForKey("+3") })));
            Assert.True(ConfigLibSchema.PathFor("list/1.5").Equals(ConfigPath.FromSegments(new[] { ConfigPathSegment.ForKey("list"), ConfigPathSegment.ForKey("1.5") })));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("/")]
        [InlineData("///")]
        [InlineData("-")]
        [InlineData("a/-")]
        [InlineData("a/1-3")]
        [InlineData("a/1..3")]
        [InlineData("a/..")]
        [InlineData("a/@@x")]
        [InlineData("a/k=v")]
        [InlineData("=")]
        public void PathFor_EmptyOrSpecial_IsNull(string key)
        {
            Assert.Null(ConfigLibSchema.PathFor(key));
        }

        // ---------------------------------------------------------------- Localize / LooksLikeLangKey

        [Fact]
        public void Localize_PrefersTranslation()
        {
            Assert.Equal("Radius", ConfigLibSchema.Localize("mymod:radius", k => k == "mymod:radius" ? "Radius" : null));
            Assert.Equal("Translated", ConfigLibSchema.Localize("plain text", _ => "Translated"));
        }

        [Fact]
        public void Localize_NoTranslation_KeepsTextUnlessItLooksLikeALangKey()
        {
            Assert.Equal("Plain text", ConfigLibSchema.Localize("Plain text", null));
            Assert.Equal("Plain text", ConfigLibSchema.Localize("Plain text", _ => "   "));
            Assert.Equal("Note: read this", ConfigLibSchema.Localize("Note: read this", _ => null));
            Assert.Null(ConfigLibSchema.Localize("mymod:radius", null));
            Assert.Null(ConfigLibSchema.Localize("mymod:radius", _ => ""));
            Assert.Null(ConfigLibSchema.Localize("mymod:radius", _ => throw new Exception("x")));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Localize_Blank_IsNull(string text)
        {
            Assert.Null(ConfigLibSchema.Localize(text, _ => "never"));
        }

        [Theory]
        [InlineData("mymod:setting-radius", true)]
        [InlineData("a:b", true)]
        [InlineData("game:x:y", true)]
        [InlineData(":leading", false)]
        [InlineData("no colon", false)]
        [InlineData("nocolon", false)]
        [InlineData("has space:after", false)]
        [InlineData("tab\t:x", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void LooksLikeLangKey(string text, bool expected)
        {
            Assert.Equal(expected, ConfigLibSchema.LooksLikeLangKey(text));
        }
    }
}
