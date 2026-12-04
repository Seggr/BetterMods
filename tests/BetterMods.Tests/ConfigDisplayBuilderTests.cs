using System.Collections.Generic;
using System.Linq;
using BetterMods.Config;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    public class ConfigDisplayBuilderTests
    {
        // ---------------------------------------------------------------- helpers

        private static JObject Doc(string json)
        {
            JObject root = ConfigJson.TryReadObject(json, keepComments: true, out _, out _, out string error);
            Assert.True(root != null, "test JSON did not parse: " + error);
            return root;
        }

        private static ConfigPath P(string text)
        {
            Assert.True(ConfigPath.TryParse(text, out ConfigPath path, out string error), error);
            return path;
        }

        private static ConfigHeadingEntry H(string title) => new ConfigHeadingEntry { Title = title };

        private static ConfigSettingEntry S(string path, ConfigControl? control = null, double? min = null, double? max = null,
                                            bool hidden = false, string title = null)
        {
            return new ConfigSettingEntry { PathText = path, Path = P(path), Control = control, Min = min, Max = max, Hidden = hidden, Title = title };
        }

        private static ConfigSettingEntry WithPlainOptions(string path, params string[] labels)
        {
            return new ConfigSettingEntry
            {
                PathText = path,
                Path = P(path),
                Options = labels.Select(l => new ConfigOptionEntry { Label = l }).ToList(),
                OptionsArePlain = true
            };
        }

        private static ConfigSettingEntry WithValueOptions(string path, params (string ValueJson, string Label)[] options)
        {
            return new ConfigSettingEntry
            {
                PathText = path,
                Path = P(path),
                Options = options.Select(o => new ConfigOptionEntry { Value = JToken.Parse(o.ValueJson), Label = o.Label }).ToList(),
                OptionsArePlain = false
            };
        }

        private static ConfigDeclaration Decl(params ConfigEntry[] entries)
        {
            return new ConfigDeclaration { File = "test.json", Entries = entries.ToList() };
        }

        /// <summary>
        /// The rows as text: "# Title" for a level-0 heading, "## Title" for level 1, and
        /// "path:Control" (with a "*" when declared) for a setting.
        /// </summary>
        private static List<string> Rows(ConfigDisplayModel model)
        {
            return model.Items.Select(item => item switch
            {
                ConfigDisplayHeading h => (h.Level == 0 ? "# " : "## ") + h.Title,
                ConfigDisplaySetting s => s.Path + ":" + s.Control + (s.Declared ? "*" : ""),
                _ => "?"
            }).ToList();
        }

        private static ConfigDisplaySetting Row(ConfigDisplayModel model, string path)
        {
            return model.Items.OfType<ConfigDisplaySetting>().Single(s => s.Path.ToString() == path);
        }

        // ---------------------------------------------------------------- ordering

        private const string Mixed = "{\"top\": 1, \"loot\": {\"rate\": 2, \"chance\": 0.5}, \"name\": \"x\", \"deep\": {\"a\": {\"b\": true}, \"c\": 3}, \"list\": [1, 2]}";

        [Fact]
        public void Build_DeclaredFirstWithHeadings_ThenOtherFlattened()
        {
            List<string> warnings = new List<string>();
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("test.json", Doc(Mixed),
                Decl(H("Loot"), S("loot.rate"), H("General"), S("name")), warnings);

            Assert.Empty(warnings);
            Assert.True(model.Declared);
            Assert.Equal("test.json", model.FileName);
            Assert.Equal(new[]
            {
                "# Loot",
                "loot.rate:Number*",
                "# General",
                "name:Text*",
                "# Other",
                "top:Number",      // direct values of the root first, in file order
                "list:List",
                "## loot",         // then each nested object, headed by its path
                "loot.chance:Number",
                "## deep",
                "deep.c:Number",   // a section's direct values before its own nested objects
                "## deep.a",
                "deep.a.b:Switch"
            }, Rows(model));
        }

        [Fact]
        public void Build_NoDeclaration_HasNoOtherHeading()
        {
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("test.json", Doc(Mixed), null, null);

            Assert.False(model.Declared);
            Assert.Equal(ConfigSide.Both, model.Side);
            Assert.Equal(ConfigApplies.NextWorldLoad, model.Applies);
            Assert.Equal(new[]
            {
                "top:Number",
                "name:Text",
                "list:List",
                "## loot",
                "loot.rate:Number",
                "loot.chance:Number",
                "## deep",
                "deep.c:Number",
                "## deep.a",
                "deep.a.b:Switch"
            }, Rows(model));
            Assert.Equal("top", Row(model, "top").Title);
            Assert.False(Row(model, "top").Declared);
        }

        [Fact]
        public void Build_EverythingDeclared_HasNoOtherHeading()
        {
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"a\": 1, \"b\": true}"), Decl(S("a"), S("b")), null);
            Assert.Equal(new[] { "a:Number*", "b:Switch*" }, Rows(model));
        }

        [Fact]
        public void Build_UndeclaredEmptyObjectAndNull_AreJsonFieldsNotSections()
        {
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"empty\": {}, \"nothing\": null, \"o\": {\"x\": \"y\"}}"), null, null);
            Assert.Equal(new[] { "empty:Json", "nothing:Json", "## o", "o.x:Text" }, Rows(model));
        }

        [Fact]
        public void Build_SideAndAppliesComeFromTheDeclaration()
        {
            ConfigDeclaration decl = new ConfigDeclaration { File = "t.json", Side = ConfigSide.Client, Applies = ConfigApplies.Live, Entries = new List<ConfigEntry>() };
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"a\": 1}"), decl, null);
            Assert.True(model.Declared);
            Assert.Equal(ConfigSide.Client, model.Side);
            Assert.Equal(ConfigApplies.Live, model.Applies);
            Assert.Equal(new[] { "a:Number" }, Rows(model)); // nothing declared above, so no "Other" heading
        }

        [Fact]
        public void Build_NullRoot_IsEmpty()
        {
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", null, Decl(S("a")), null);
            Assert.Empty(model.Items);
            Assert.True(model.Declared);
        }

        // ---------------------------------------------------------------- pruning

        [Fact]
        public void Build_EmptyAndHiddenOnlyHeadings_AreRemoved()
        {
            List<string> warnings = new List<string>();
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"a\": 1, \"secret\": 2, \"b\": \"x\", \"rest\": false}"),
                Decl(H("Empty"), H("Shown"), S("a"), H("HiddenOnly"), S("secret", hidden: true), H("Missing"), S("not.there"), H("Also"), S("b"), H("Trailing")),
                warnings);

            Assert.Equal(new[] { "# Shown", "a:Number*", "# Also", "b:Text*", "# Other", "rest:Switch" }, Rows(model));
            Assert.Single(warnings); // only the missing path
        }

        [Fact]
        public void Build_OnlyEmptyHeadingsDeclared_LeavesNoOtherHeading()
        {
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"a\": 1}"), Decl(H("Nothing here")), null);
            Assert.Equal(new[] { "a:Number" }, Rows(model));
        }

        // ---------------------------------------------------------------- skipping

        [Fact]
        public void Build_DeclaredPathMissingFromTheFile_WarnsAndIsSkipped()
        {
            List<string> warnings = new List<string>();
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("my.json", Doc("{\"a\": 1, \"list\": [1]}"),
                Decl(S("missing.key"), S("list[4]"), S("a")), warnings);

            Assert.Equal(new[] { "a:Number*" }, Rows(model).Take(1));
            Assert.Equal(2, warnings.Count);
            Assert.Contains("\"missing.key\" is not in the file", warnings[0]);
            Assert.StartsWith("my.json", warnings[0]);
            Assert.Contains("\"list[4]\"", warnings[1]);
        }

        [Fact]
        public void Build_HiddenSetting_IsNotShownAnywhere()
        {
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"visible\": 1, \"secret\": 2, \"nested\": {\"key\": \"k\"}}"),
                Decl(S("visible"), S("secret", hidden: true), S("nested", hidden: true)), null);

            Assert.Equal(new[] { "visible:Number*" }, Rows(model));
        }

        [Fact]
        public void Build_PathDeclaredTwice_FirstWinsWithAWarning()
        {
            List<string> warnings = new List<string>();
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"maxStack\": 64}"),
                Decl(S("maxStack", title: "First"), S("MAXSTACK", title: "Second"), S("maxStack", title: "Third")), warnings);

            Assert.Equal(new[] { "maxStack:Number*" }, Rows(model));
            Assert.Equal("First", Row(model, "maxStack").Title);
            Assert.Equal(2, warnings.Count);
            Assert.All(warnings, w => Assert.Contains("declared twice", w));
        }

        [Fact]
        public void Build_CaseInsensitiveMatch_UsesTheFilesCasing()
        {
            List<string> warnings = new List<string>();
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"Loot\": {\"MaxStack\": 64, \"Other\": 1}}"),
                Decl(S("loot.maxstack")), warnings);

            Assert.Empty(warnings);
            ConfigDisplaySetting row = Row(model, "Loot.MaxStack");
            Assert.Equal("MaxStack", row.Title); // default title is the file's key
            Assert.True(row.Declared);
            Assert.Equal(new[] { "Loot.MaxStack:Number*", "# Other", "## Loot", "Loot.Other:Number" }, Rows(model));
        }

        [Fact]
        public void Build_DeclaredIndexPath_DefaultTitleIsThePath()
        {
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"list\": [/* c */ 5, 6]}"), Decl(S("list[1]")), null);
            ConfigDisplaySetting row = Row(model, "list[1]");
            Assert.Equal("list[1]", row.Title);
            Assert.Equal(JTokenType.Integer, row.ValueType);
        }

        [Fact]
        public void Build_DeclaredSettingCarriesItsMetadata()
        {
            ConfigSettingEntry entry = new ConfigSettingEntry
            {
                PathText = "rate",
                Path = P("rate"),
                Title = "Rate",
                Description = "How often",
                Min = 0,
                Max = 2,
                Step = 0.25,
                Default = new JValue(1.0)
            };
            ConfigDisplaySetting row = Row(ConfigDisplayBuilder.Build("t.json", Doc("{\"rate\": 0.5}"), Decl(entry), null), "rate");

            Assert.Equal("Rate", row.Title);
            Assert.Equal("How often", row.Description);
            Assert.Equal(ConfigControl.Slider, row.Control);
            Assert.Equal(0d, row.Min);
            Assert.Equal(2d, row.Max);
            Assert.Equal(0.25d, row.Step);
            Assert.Equal(1.0, row.Default.Value<double>());
            Assert.NotSame(entry.Default, row.Default);
            Assert.Equal(JTokenType.Float, row.ValueType);
            Assert.Null(row.Options);
            Assert.True(row.Declared);
        }

        // ---------------------------------------------------------------- InferControl / IsCompatible

        [Theory]
        [InlineData(JTokenType.Boolean, false, null, null, ConfigControl.Switch)]
        [InlineData(JTokenType.Boolean, true, null, null, ConfigControl.Dropdown)]
        [InlineData(JTokenType.Integer, false, 0.0, 10.0, ConfigControl.Slider)]
        [InlineData(JTokenType.Float, false, 0.0, 1.0, ConfigControl.Slider)]
        [InlineData(JTokenType.Integer, false, 0.0, null, ConfigControl.Number)]
        [InlineData(JTokenType.Integer, false, null, 10.0, ConfigControl.Number)]
        [InlineData(JTokenType.Float, false, null, null, ConfigControl.Number)]
        [InlineData(JTokenType.Integer, true, 0.0, 10.0, ConfigControl.Dropdown)]
        [InlineData(JTokenType.String, false, null, null, ConfigControl.Text)]
        [InlineData(JTokenType.String, true, null, null, ConfigControl.Dropdown)]
        [InlineData(JTokenType.Array, false, null, null, ConfigControl.Json)]
        [InlineData(JTokenType.Array, true, null, null, ConfigControl.Json)]
        [InlineData(JTokenType.Object, false, null, null, ConfigControl.Json)]
        [InlineData(JTokenType.Null, false, null, null, ConfigControl.Json)]
        [InlineData(JTokenType.Null, true, null, null, ConfigControl.Json)]
        public void InferControl(JTokenType type, bool hasOptions, double? min, double? max, ConfigControl expected)
        {
            Assert.Equal(expected, ConfigDisplayBuilder.InferControl(type, hasOptions, min, max));
        }

        [Theory]
        [InlineData(ConfigControl.Switch, JTokenType.Boolean, false, null, null, true)]
        [InlineData(ConfigControl.Switch, JTokenType.Integer, false, null, null, false)]
        [InlineData(ConfigControl.Slider, JTokenType.Integer, false, 0.0, 1.0, true)]
        [InlineData(ConfigControl.Slider, JTokenType.Float, false, 0.0, null, false)]
        [InlineData(ConfigControl.Slider, JTokenType.String, false, 0.0, 1.0, false)]
        [InlineData(ConfigControl.Number, JTokenType.Float, false, null, null, true)]
        [InlineData(ConfigControl.Number, JTokenType.Boolean, false, null, null, false)]
        [InlineData(ConfigControl.Text, JTokenType.String, false, null, null, true)]
        [InlineData(ConfigControl.Text, JTokenType.Integer, false, null, null, false)]
        [InlineData(ConfigControl.Dropdown, JTokenType.String, true, null, null, true)]
        [InlineData(ConfigControl.Dropdown, JTokenType.Boolean, true, null, null, true)]
        [InlineData(ConfigControl.Dropdown, JTokenType.String, false, null, null, false)]
        [InlineData(ConfigControl.Dropdown, JTokenType.Array, true, null, null, false)]
        [InlineData(ConfigControl.Json, JTokenType.Array, false, null, null, true)]
        [InlineData(ConfigControl.Json, JTokenType.Null, false, null, null, true)]
        [InlineData(ConfigControl.Json, JTokenType.String, false, null, null, false)]
        public void IsCompatible(ConfigControl control, JTokenType type, bool hasOptions, double? min, double? max, bool expected)
        {
            Assert.Equal(expected, ConfigDisplayBuilder.IsCompatible(control, type, hasOptions, min, max));
        }

        [Fact]
        public void Build_InfersEveryControl()
        {
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json",
                Doc("{\"b\": true, \"i\": 1, \"f\": 0.5, \"r\": 3, \"s\": \"x\", \"a\": [1], \"e\": {}, \"n\": null, \"o\": \"Off\", \"ob\": false}"),
                Decl(S("b"), S("i"), S("f"), S("r", min: 0, max: 5), S("s"), S("a"), S("e"), S("n"),
                     WithPlainOptions("o", "Off", "On"), WithValueOptions("ob", ("false", "No"), ("true", "Yes"))),
                null);

            Assert.Equal(new[]
            {
                "b:Switch*", "i:Number*", "f:Number*", "r:Slider*", "s:Text*",
                "a:List*", "e:Json*", "n:Json*", "o:Dropdown*", "ob:Dropdown*"
            }, Rows(model));
        }

        [Theory]
        [InlineData("{\"v\": true}", ConfigControl.Slider, ConfigControl.Switch, "slider")]
        [InlineData("{\"v\": 3}", ConfigControl.Slider, ConfigControl.Number, "min")] // no min/max
        [InlineData("{\"v\": 3}", ConfigControl.Switch, ConfigControl.Number, "switch")]
        [InlineData("{\"v\": \"x\"}", ConfigControl.Number, ConfigControl.Text, "number")]
        [InlineData("{\"v\": \"x\"}", ConfigControl.Dropdown, ConfigControl.Text, "options")]
        [InlineData("{\"v\": 3}", ConfigControl.Text, ConfigControl.Number, "text")]
        [InlineData("{\"v\": [1]}", ConfigControl.Text, ConfigControl.List, "text")]
        public void Build_IncompatibleDeclaredControl_FallsBackWithAWarning(string json, ConfigControl declared, ConfigControl expected, string warningMentions)
        {
            List<string> warnings = new List<string>();
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc(json), Decl(S("v", control: declared)), warnings);

            Assert.Equal(expected, Row(model, "v").Control);
            Assert.Single(warnings);
            Assert.Contains("does not fit", warnings[0]);
            Assert.Contains(warningMentions, warnings[0]);
        }

        [Fact]
        public void Build_CompatibleDeclaredControl_IsKept()
        {
            List<string> warnings = new List<string>();
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"v\": 3, \"w\": 2.5}"),
                Decl(S("v", control: ConfigControl.Number, min: 0, max: 10), S("w", control: ConfigControl.Slider, min: 0, max: 5)), warnings);

            Assert.Empty(warnings);
            Assert.Equal(ConfigControl.Number, Row(model, "v").Control); // declared number beats inferred slider
            Assert.Equal(ConfigControl.Slider, Row(model, "w").Control);
        }

        // ---------------------------------------------------------------- options

        [Fact]
        public void ResolveOptions_PlainOnText_StoresTheLabel()
        {
            List<ConfigDisplayOption> options = ConfigDisplayBuilder.ResolveOptions(WithPlainOptions("v", "Off", "Sparse", "Dense"), new JValue("Sparse"), out string problem);
            Assert.Null(problem);
            Assert.Equal(new[] { "Off", "Sparse", "Dense" }, options.Select(o => o.Label));
            Assert.All(options, o => Assert.Equal(JTokenType.String, o.Value.Type));
            Assert.Equal(new[] { "Off", "Sparse", "Dense" }, options.Select(o => o.Value.Value<string>()));
        }

        [Fact]
        public void ResolveOptions_PlainOnInteger_StoresTheLongIndex()
        {
            List<ConfigDisplayOption> options = ConfigDisplayBuilder.ResolveOptions(WithPlainOptions("v", "Off", "Sparse", "Dense"), new JValue(1L), out string problem);
            Assert.Null(problem);
            Assert.All(options, o => Assert.Equal(JTokenType.Integer, o.Value.Type));
            Assert.All(options, o => Assert.IsType<long>(((JValue)o.Value).Value));
            Assert.Equal(new[] { 0L, 1L, 2L }, options.Select(o => o.Value.Value<long>()));
        }

        [Fact]
        public void ResolveOptions_PlainOnFloat_StoresTheDoubleIndex()
        {
            List<ConfigDisplayOption> options = ConfigDisplayBuilder.ResolveOptions(WithPlainOptions("v", "Off", "On"), new JValue(1.0), out string problem);
            Assert.Null(problem);
            Assert.All(options, o => Assert.Equal(JTokenType.Float, o.Value.Type));
            Assert.Equal(new[] { 0.0, 1.0 }, options.Select(o => o.Value.Value<double>()));
        }

        [Fact]
        public void ResolveOptions_PlainOnBool_IsDropped()
        {
            List<ConfigDisplayOption> options = ConfigDisplayBuilder.ResolveOptions(WithPlainOptions("v", "No", "Yes"), new JValue(true), out string problem);
            Assert.Null(options);
            Assert.Contains("options ignored", problem);
        }

        [Fact]
        public void Build_PlainOptionsOnBool_WarnsAndUsesASwitch()
        {
            List<string> warnings = new List<string>();
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"v\": true}"), Decl(WithPlainOptions("v", "No", "Yes")), warnings);
            ConfigDisplaySetting row = Row(model, "v");
            Assert.Equal(ConfigControl.Switch, row.Control);
            Assert.Null(row.Options);
            Assert.Single(warnings);
        }

        [Fact]
        public void ResolveOptions_ValueLabel_CoercedAndUncoercibleLeftOut()
        {
            ConfigSettingEntry setting = WithValueOptions("v", ("1", "One"), ("\"x\"", "Bad"), ("2.5", null), ("true", "AlsoBad"));
            List<ConfigDisplayOption> options = ConfigDisplayBuilder.ResolveOptions(setting, new JValue(0.5), out string problem);

            Assert.Equal(new[] { "One", "2.5" }, options.Select(o => o.Label));
            Assert.All(options, o => Assert.Equal(JTokenType.Float, o.Value.Type));
            Assert.Equal(new[] { 1.0, 2.5 }, options.Select(o => o.Value.Value<double>()));
            Assert.Contains("Bad", problem);
            Assert.Contains("AlsoBad", problem);
            Assert.Contains("left out", problem);
        }

        [Fact]
        public void ResolveOptions_ValueLabel_OnInteger()
        {
            ConfigSettingEntry setting = WithValueOptions("v", ("2.0", "Two"), ("2.5", "Half"), ("3", "Three"));
            List<ConfigDisplayOption> options = ConfigDisplayBuilder.ResolveOptions(setting, new JValue(3L), out string problem);

            Assert.Equal(new[] { "Two", "Three" }, options.Select(o => o.Label));
            Assert.All(options, o => Assert.Equal(JTokenType.Integer, o.Value.Type));
            Assert.Equal(new[] { 2L, 3L }, options.Select(o => o.Value.Value<long>()));
            Assert.Contains("Half", problem);
        }

        [Fact]
        public void ResolveOptions_NoneUsable_IsNull()
        {
            ConfigSettingEntry setting = WithValueOptions("v", ("\"a\"", "A"), ("\"b\"", "B"));
            Assert.Null(ConfigDisplayBuilder.ResolveOptions(setting, new JValue(1L), out string problem));
            Assert.NotNull(problem);
        }

        [Fact]
        public void ResolveOptions_NonScalarValue_IsNull()
        {
            Assert.Null(ConfigDisplayBuilder.ResolveOptions(WithPlainOptions("v", "a"), new JArray(1), out string problem));
            Assert.Contains("a list", problem);
            Assert.Null(ConfigDisplayBuilder.ResolveOptions(WithPlainOptions("v", "a"), JValue.CreateNull(), out problem));
            Assert.NotNull(problem);
        }

        [Fact]
        public void ResolveOptions_NoOptions_IsNullWithoutProblem()
        {
            Assert.Null(ConfigDisplayBuilder.ResolveOptions(S("v"), new JValue(1L), out string problem));
            Assert.Null(problem);
            Assert.Null(ConfigDisplayBuilder.ResolveOptions(null, new JValue(1L), out problem));
            Assert.Null(problem);
        }

        [Fact]
        public void Build_DropdownRow_CarriesTheResolvedOptions()
        {
            List<string> warnings = new List<string>();
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"mode\": 2, \"label\": \"x\"}"),
                Decl(WithPlainOptions("mode", "A", "B", "C"), WithValueOptions("label", ("1", "One"))), warnings);

            ConfigDisplaySetting mode = Row(model, "mode");
            Assert.Equal(ConfigControl.Dropdown, mode.Control);
            Assert.Equal(new[] { 0L, 1L, 2L }, mode.Options.Select(o => o.Value.Value<long>()));

            // A value/label list whose only value cannot be text: no options, so a text field and a warning.
            ConfigDisplaySetting label = Row(model, "label");
            Assert.Equal(ConfigControl.Text, label.Control);
            Assert.Null(label.Options);
            Assert.Single(warnings);
        }

        [Fact]
        public void Build_OptionsWithNonDropdownControl_RowHasNoOptions()
        {
            ConfigSettingEntry setting = WithPlainOptions("mode", "A", "B");
            setting = new ConfigSettingEntry
            {
                PathText = setting.PathText,
                Path = setting.Path,
                Options = setting.Options,
                OptionsArePlain = true,
                Control = ConfigControl.Number
            };
            ConfigDisplaySetting row = Row(ConfigDisplayBuilder.Build("t.json", Doc("{\"mode\": 1}"), Decl(setting), null), "mode");
            Assert.Equal(ConfigControl.Number, row.Control);
            Assert.Null(row.Options);
        }

        // ---------------------------------------------------------------- list control

        private static ConfigSettingEntry WithDefault(string path, string defaultJson, ConfigControl? control = null)
        {
            return new ConfigSettingEntry { PathText = path, Path = P(path), Control = control, Default = JToken.Parse(defaultJson) };
        }

        [Theory]
        [InlineData("[\"hudui\",\"openhand\",\"esconfiggui\"]")]
        [InlineData("[\"a\"]")]
        [InlineData("[1, 2, 3]")]
        [InlineData("[1, 2.5]")]
        [InlineData("[true, false]")]
        [InlineData("[]")]
        public void InferControl_FromValue_ScalarListIsList(string json)
        {
            Assert.Equal(ConfigControl.List, ConfigDisplayBuilder.InferControl(JToken.Parse(json), null, false, null, null));
        }

        [Theory]
        [InlineData("[\"a,b\", \"c\"]")]   // an item with a comma
        [InlineData("[\"a\", 1]")]         // mixed
        [InlineData("[1, null]")]          // a null item
        [InlineData("[{\"a\": 1}]")]       // an object item
        [InlineData("[[1]]")]              // a nested list
        public void InferControl_FromValue_UnrepresentableListIsJson(string json)
        {
            Assert.Equal(ConfigControl.Json, ConfigDisplayBuilder.InferControl(JToken.Parse(json), null, false, null, null));
        }

        [Fact]
        public void InferControl_FromValue_ScalarsAndNullAsByType()
        {
            Assert.Equal(ConfigControl.Text, ConfigDisplayBuilder.InferControl(new JValue("x"), null, false, null, null));
            Assert.Equal(ConfigControl.Switch, ConfigDisplayBuilder.InferControl(new JValue(true), null, false, null, null));
            Assert.Equal(ConfigControl.Slider, ConfigDisplayBuilder.InferControl(new JValue(1L), null, false, 0, 2));
            Assert.Equal(ConfigControl.Dropdown, ConfigDisplayBuilder.InferControl(new JValue("x"), null, true, null, null));
            Assert.Equal(ConfigControl.Json, ConfigDisplayBuilder.InferControl(new JObject(), null, false, null, null));
            Assert.Equal(ConfigControl.Json, ConfigDisplayBuilder.InferControl(JValue.CreateNull(), null, false, null, null));
            Assert.Equal(ConfigControl.Json, ConfigDisplayBuilder.InferControl((JToken)null, null, false, null, null));
        }

        [Fact]
        public void InferControl_FromValue_DefaultTheListCannotRepresentIsJson()
        {
            JArray value = new JArray("a", "b");
            Assert.Equal(ConfigControl.List, ConfigDisplayBuilder.InferControl(value, new JArray("c"), false, null, null));
            Assert.Equal(ConfigControl.Json, ConfigDisplayBuilder.InferControl(value, new JArray("c,d"), false, null, null));
            Assert.Equal(ConfigControl.Json, ConfigDisplayBuilder.InferControl(value, new JValue("c"), false, null, null));
        }

        [Fact]
        public void Build_StringArray_InfersList()
        {
            List<string> warnings = new List<string>();
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"dialogs\": [\"hudui\",\"openhand\",\"esconfiggui\"], \"empty\": []}"), null, warnings);

            Assert.Empty(warnings);
            Assert.Equal(new[] { "dialogs:List", "empty:List" }, Rows(model));
            Assert.Equal(JTokenType.Array, Row(model, "dialogs").ValueType);
        }

        [Fact]
        public void Build_UnrepresentableArrays_StayJson()
        {
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json",
                Doc("{\"comma\": [\"a,b\"], \"mixed\": [1, \"x\"], \"nul\": [\"a\", null], \"obj\": [{\"k\": 1}]}"), null, null);

            Assert.Equal(new[] { "comma:Json", "mixed:Json", "nul:Json", "obj:Json" }, Rows(model));
        }

        [Fact]
        public void Build_DeclaredListOnScalarList_IsKept()
        {
            List<string> warnings = new List<string>();
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"v\": [\"a\", \"b\"], \"w\": [], \"n\": [1, 2.5]}"),
                Decl(S("v", control: ConfigControl.List), S("w", control: ConfigControl.List), S("n", control: ConfigControl.List)), warnings);

            Assert.Empty(warnings);
            Assert.Equal(new[] { "v:List*", "w:List*", "n:List*" }, Rows(model));
        }

        [Theory]
        [InlineData("{\"v\": 3}", ConfigControl.Number)]
        [InlineData("{\"v\": \"a, b\"}", ConfigControl.Text)]
        [InlineData("{\"v\": [\"a,b\", \"c\"]}", ConfigControl.Json)]
        [InlineData("{\"v\": [1, \"x\"]}", ConfigControl.Json)]
        public void Build_DeclaredListThatDoesNotFit_FallsBackWithAWarning(string json, ConfigControl expected)
        {
            List<string> warnings = new List<string>();
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc(json), Decl(S("v", control: ConfigControl.List)), warnings);

            Assert.Equal(expected, Row(model, "v").Control);
            Assert.Single(warnings);
            Assert.Contains("control \"list\" does not fit", warnings[0]);
            Assert.Contains("a list needs", warnings[0]);
            Assert.Contains("using \"" + expected.ToString().ToLowerInvariant() + "\"", warnings[0]);
        }

        [Fact]
        public void Build_DeclaredDefaultTheListCannotRepresent_IsJson()
        {
            List<string> warnings = new List<string>();
            ConfigDisplayModel model = ConfigDisplayBuilder.Build("t.json", Doc("{\"a\": [\"x\"], \"b\": [\"x\"], \"c\": [\"x\"], \"d\": [\"x\"]}"),
                Decl(WithDefault("a", "[\"y,z\"]"),
                     WithDefault("b", "\"y\""),
                     WithDefault("c", "[\"y,z\"]", ConfigControl.List),
                     WithDefault("d", "[\"y\", \"z\"]", ConfigControl.List)),
                warnings);

            // a and b inferred: no warning, just the raw JSON field; c declared "list": a warning
            Assert.Equal(new[] { "a:Json*", "b:Json*", "c:Json*", "d:List*" }, Rows(model));
            Assert.Single(warnings);
            Assert.Contains("\"c\"", warnings[0]);
            Assert.Contains("does not fit", warnings[0]);
            Assert.Equal("[\"y\",\"z\"]", Row(model, "d").Default.ToString(Newtonsoft.Json.Formatting.None));
        }

        [Theory]
        [InlineData(ConfigControl.List, "[\"a\", \"b\"]", null, true)]
        [InlineData(ConfigControl.List, "[]", null, true)]
        [InlineData(ConfigControl.List, "[]", "[1, 2]", true)]
        [InlineData(ConfigControl.List, "[\"a\"]", "[\"b\"]", true)]
        [InlineData(ConfigControl.List, "[\"a,b\"]", null, false)]
        [InlineData(ConfigControl.List, "[1, \"a\"]", null, false)]
        [InlineData(ConfigControl.List, "[\"a\"]", "[\"b,c\"]", false)]
        [InlineData(ConfigControl.List, "[\"a\"]", "\"b\"", false)]
        [InlineData(ConfigControl.List, "\"a\"", null, false)]
        [InlineData(ConfigControl.List, "3", null, false)]
        [InlineData(ConfigControl.List, "{}", null, false)]
        [InlineData(ConfigControl.List, "null", null, false)]
        [InlineData(ConfigControl.Text, "\"a\"", null, true)]
        [InlineData(ConfigControl.Text, "[\"a\"]", null, false)]
        [InlineData(ConfigControl.Json, "[\"a\"]", null, true)]
        [InlineData(ConfigControl.Json, "[\"a,b\"]", null, true)]
        [InlineData(ConfigControl.Number, "2.5", null, true)]
        [InlineData(ConfigControl.Switch, "true", "[1]", true)]   // the default only matters to a list
        public void IsCompatible_FromValue(ConfigControl control, string valueJson, string defaultJson, bool expected)
        {
            JToken value = JToken.Parse(valueJson);
            JToken fallback = defaultJson == null ? null : JToken.Parse(defaultJson);
            Assert.Equal(expected, ConfigDisplayBuilder.IsCompatible(control, value, fallback, false, null, null));
        }

        [Fact]
        public void IsCompatible_FromValue_NullValue()
        {
            Assert.False(ConfigDisplayBuilder.IsCompatible(ConfigControl.List, (JToken)null, null, false, null, null));
            Assert.True(ConfigDisplayBuilder.IsCompatible(ConfigControl.Json, (JToken)null, null, false, null, null));
        }

        [Theory]
        [InlineData(JTokenType.Array, true)]
        [InlineData(JTokenType.String, false)]
        [InlineData(JTokenType.Object, false)]
        public void IsCompatible_ByType_ListIsAnyArray(JTokenType type, bool expected)
        {
            Assert.Equal(expected, ConfigDisplayBuilder.IsCompatible(ConfigControl.List, type, false, null, null));
        }
    }
}
