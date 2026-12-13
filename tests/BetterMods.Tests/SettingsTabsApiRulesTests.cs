using System.Collections.Generic;
using System.Linq;
using BetterMods.Config;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    public class SettingsTabsApiRulesTests
    {
        // ---------------------------------------------------------------- helpers

        private static ConfigDisplaySetting S(ConfigControl control, double? min = null, double? max = null, double? step = null,
            JToken defaultValue = null, IReadOnlyList<ConfigDisplayOption> options = null, string path = "setting", string description = null)
        {
            return new ConfigDisplaySetting
            {
                Path = ConfigSessionFakes.P(path),
                Title = "Setting",
                Description = description,
                Control = control,
                Min = min,
                Max = max,
                Step = step,
                Default = defaultValue,
                Options = options,
                Declared = true
            };
        }

        private static List<ConfigDisplayOption> Options(params JToken[] values)
        {
            return values.Select((v, i) => new ConfigDisplayOption { Value = v, Label = "Option " + i }).ToList();
        }

        private static ConfigSettingEdit Edit(ConfigDisplaySetting setting, JToken current) => new ConfigSettingEdit(setting, current);

        private static string Rejected(ConfigSettingEdit edit, object value)
        {
            Assert.False(SettingsTabsApiRules.TrySetValue(edit, value, out string error));
            Assert.False(string.IsNullOrEmpty(error));
            Assert.Null(edit.Error); // left to the caller
            return error;
        }

        private static void Accepted(ConfigSettingEdit edit, object value)
        {
            Assert.True(SettingsTabsApiRules.TrySetValue(edit, value, out string error), error);
            Assert.Null(error);
        }

        private static ConfigSettingEdit Dropdown(JToken original) => Edit(S(ConfigControl.Dropdown, options: Options("a", "b", "c")), original);

        // ---------------------------------------------------------------- null

        [Fact]
        public void NullEdit_NoSuchSetting_ValueEmpty()
        {
            Assert.False(SettingsTabsApiRules.TrySetValue(null, true, out string error));
            Assert.Equal("no such setting", error);
            Assert.Equal("", SettingsTabsApiRules.ValueOf(null));
        }

        // ---------------------------------------------------------------- switch

        [Fact]
        public void Switch_Bool_Stored_ValueIsBool()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Switch), new JValue(false));
            Assert.Equal(false, SettingsTabsApiRules.ValueOf(edit));

            Accepted(edit, true);

            Assert.Equal(true, SettingsTabsApiRules.ValueOf(edit));
            Assert.True(edit.Changed);
        }

        [Theory]
        [InlineData("true")]
        [InlineData(1)]
        [InlineData(null)]
        public void Switch_NotABool_RejectedAndNotStored(object value)
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Switch), new JValue(true));

            Assert.Equal("expected true or false", Rejected(edit, value));
            Assert.Equal(true, SettingsTabsApiRules.ValueOf(edit));
            Assert.False(edit.Changed);
        }

        // ---------------------------------------------------------------- slider

        [Fact]
        public void Slider_InRange_Stored_ValueIsDouble()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, 10, 1), new JValue(5L));
            Assert.Equal(ConfigControl.Slider, edit.Control);
            Assert.Equal(5.0, SettingsTabsApiRules.ValueOf(edit));

            Accepted(edit, 7);
            Assert.Equal(7.0, SettingsTabsApiRules.ValueOf(edit));
            Assert.Equal(JTokenType.Integer, edit.Value.Type);

            Accepted(edit, 10.0);
            Assert.Equal(10.0, SettingsTabsApiRules.ValueOf(edit));

            Accepted(edit, 0L);
            Assert.Equal(0.0, SettingsTabsApiRules.ValueOf(edit));
        }

        [Fact]
        public void Slider_Float_SnapsToTheNearestStep()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, 1, 0.1), new JValue(0.5));

            Accepted(edit, 0.3);
            Assert.Equal(0.3, (double)SettingsTabsApiRules.ValueOf(edit), 10);

            Accepted(edit, 0.33f);
            Assert.Equal(0.3, (double)SettingsTabsApiRules.ValueOf(edit), 10);
        }

        [Theory]
        [InlineData(11)]
        [InlineData(-1)]
        [InlineData(10.5)]
        public void Slider_OutOfRange_RejectedNotClamped(object value)
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, 10, 1), new JValue(5L));

            Assert.Equal("must be between 0 and 10", Rejected(edit, value));
            Assert.Equal(5.0, SettingsTabsApiRules.ValueOf(edit));
            Assert.False(edit.Changed);
        }

        [Fact]
        public void Slider_IntegerFromZero_MinimumIsPlainZero()
        {
            // The integer scale rounds the range inward with Math.Ceiling(min - tolerance): for min 0 that is -0.0,
            // which the invariant "R" format writes as "-0".
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, 10, 1), new JValue(5L));

            Assert.Equal("0", edit.Slider.Format(0));
            Assert.Equal("0", ConfigValueRules.Format(edit.Slider.Min));
        }

        [Fact]
        public void Slider_Float_OutOfRange_RejectedNotClamped()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, 1, 0.1), new JValue(0.5));

            Assert.Equal("must be between 0 and 1", Rejected(edit, 1.5));
            Assert.Equal(0.5, SettingsTabsApiRules.ValueOf(edit));
        }

        [Theory]
        [InlineData("5")]
        [InlineData(true)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(null)]
        public void Slider_NotANumber_RejectedNotStored(object value)
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, 10, 1), new JValue(5L));

            Assert.Equal("not a number", Rejected(edit, value));
            Assert.Equal(5.0, SettingsTabsApiRules.ValueOf(edit));
        }

        [Fact]
        public void Slider_ValueNotANumber_ShowsTheSliderMinimum()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 2, 10, 1), null);
            Assert.Equal(ConfigControl.Slider, edit.Control);
            Assert.Equal(2.0, SettingsTabsApiRules.ValueOf(edit));
        }

        [Fact]
        public void Slider_WithoutAUsableRange_IsANumber()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, null), new JValue(5L));
            Assert.Equal(ConfigControl.Number, edit.Control);

            Accepted(edit, 50);
            Assert.Equal("50", edit.Text);
            Assert.Equal(50.0, SettingsTabsApiRules.ValueOf(edit));
        }

        // ---------------------------------------------------------------- dropdown

        [Fact]
        public void Dropdown_Index_SelectsTheChoice_ValueIsIndex()
        {
            ConfigSettingEdit edit = Dropdown(new JValue("b"));
            Assert.Equal(1, SettingsTabsApiRules.ValueOf(edit));

            Accepted(edit, 2);
            Assert.Equal("c", (string)edit.Value);
            Assert.Equal(2, SettingsTabsApiRules.ValueOf(edit));

            Accepted(edit, 0L);
            Assert.Equal(0, SettingsTabsApiRules.ValueOf(edit));

            Accepted(edit, 1.0);
            Assert.Equal(1, SettingsTabsApiRules.ValueOf(edit));
        }

        [Theory]
        [InlineData(3)]
        [InlineData(-1)]
        [InlineData(100)]
        public void Dropdown_IndexOutOfRange_NotOneOfTheChoices(object value)
        {
            ConfigSettingEdit edit = Dropdown(new JValue("b"));

            Assert.Equal("not one of the choices", Rejected(edit, value));
            Assert.Equal("b", (string)edit.Value);
        }

        [Theory]
        [InlineData(1.5)]
        [InlineData("1")]
        [InlineData(true)]
        [InlineData(null)]
        public void Dropdown_NotAnIndex_RejectedNotStored(object value)
        {
            ConfigSettingEdit edit = Dropdown(new JValue("b"));

            Assert.Equal("expected the index of a choice", Rejected(edit, value));
            Assert.Equal("b", (string)edit.Value);
        }

        [Fact]
        public void DropdownLabels_ListedOriginal_JustTheOptions()
        {
            string[] labels = SettingsTabsApiRules.DropdownLabels(Dropdown(new JValue("b")), out JToken stray);

            Assert.Null(stray);
            Assert.Equal(new[] { "Option 0", "Option 1", "Option 2" }, labels);
        }

        [Fact]
        public void DropdownLabels_NullOrMissingOriginal_NoStray()
        {
            Assert.Equal(3, SettingsTabsApiRules.DropdownLabels(Dropdown(null), out JToken stray).Length);
            Assert.Null(stray);

            Assert.Equal(3, SettingsTabsApiRules.DropdownLabels(Dropdown(JValue.CreateNull()), out stray).Length);
            Assert.Null(stray);

            Assert.Empty(SettingsTabsApiRules.DropdownLabels(null, out stray));
        }

        [Fact]
        public void DropdownLabels_StrayNumber_AddedAsTheLastChoice()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Dropdown, options: Options(1L, 2L)), new JValue(7L));

            string[] labels = SettingsTabsApiRules.DropdownLabels(edit, out JToken stray);

            Assert.Equal(7L, stray.Value<long>());
            Assert.Equal(new[] { "Option 0", "Option 1", "7 (not a listed choice)" }, labels);
            Assert.Equal(2, SettingsTabsApiRules.ValueOf(edit));
        }

        [Fact]
        public void DropdownLabels_StrayString_ShownAsJson()
        {
            // The stray label is the value as one line of JSON, so a string keeps its quotes.
            string[] labels = SettingsTabsApiRules.DropdownLabels(Dropdown(new JValue("zzz")), out JToken stray);

            Assert.Equal("zzz", (string)stray);
            Assert.Equal("\"zzz\"" + SettingsTabsApiRules.StrayChoiceSuffix, labels[3]);
            Assert.Equal(" (not a listed choice)", SettingsTabsApiRules.StrayChoiceSuffix);
        }

        [Fact]
        public void Dropdown_Stray_CanBePickedAgainByItsIndex()
        {
            ConfigSettingEdit edit = Dropdown(new JValue("zzz"));
            Assert.Equal(3, SettingsTabsApiRules.ValueOf(edit));

            Accepted(edit, 0);
            Assert.Equal(0, SettingsTabsApiRules.ValueOf(edit));
            Assert.True(edit.Changed);

            Accepted(edit, 3);
            Assert.Equal("zzz", (string)edit.Value);
            Assert.Equal(3, SettingsTabsApiRules.ValueOf(edit));
            Assert.False(edit.Changed);

            Assert.Equal("not one of the choices", Rejected(edit, 4));
        }

        [Fact]
        public void Dropdown_ValueMatchesNoLabel_MinusOne()
        {
            ConfigSettingEdit listed = Dropdown(new JValue("b"));
            listed.Value = new JValue("elsewhere");
            Assert.Equal(-1, SettingsTabsApiRules.ValueOf(listed));

            ConfigSettingEdit stray = Dropdown(new JValue("zzz"));
            stray.Value = new JValue("elsewhere");
            Assert.Equal(-1, SettingsTabsApiRules.ValueOf(stray));

            ConfigSettingEdit missing = Dropdown(null);
            Assert.Equal(-1, SettingsTabsApiRules.ValueOf(missing));
        }

        // ---------------------------------------------------------------- number

        [Fact]
        public void Number_NumberOrString_StoredAsText_ValueIsDouble()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Number, 0, 100), new JValue(5L));

            Accepted(edit, 42);
            Assert.Equal("42", edit.Text);
            Assert.Equal(42.0, SettingsTabsApiRules.ValueOf(edit));

            Accepted(edit, "17");
            Assert.Equal("17", edit.Text);
            Assert.Equal(17.0, SettingsTabsApiRules.ValueOf(edit));

            Accepted(edit, 3.0m);
            Assert.Equal("3", edit.Text);
        }

        [Fact]
        public void Number_Float_KeepsFractions()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Number), new JValue(1.5));

            Accepted(edit, 2.25);
            Assert.Equal("2.25", edit.Text);
            Assert.Equal(2.25, SettingsTabsApiRules.ValueOf(edit));
        }

        [Fact]
        public void Number_NotANumberString_StoredWithError_ValueZero()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Number, 0, 100), new JValue(5L));

            Assert.Equal("not a number (use a dot for decimals)", Rejected(edit, "abc"));
            Assert.Equal("abc", edit.Text);
            Assert.Equal(0.0, SettingsTabsApiRules.ValueOf(edit));
            Assert.True(edit.Changed);
        }

        [Fact]
        public void Number_OutOfRange_StoredWithError_NotClamped()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Number, 0, 100), new JValue(5L));

            Assert.Equal("must be between 0 and 100", Rejected(edit, 500));
            Assert.Equal("500", edit.Text);
            Assert.Equal(500.0, SettingsTabsApiRules.ValueOf(edit));
        }

        [Fact]
        public void Number_FractionForAnIntegerField_StoredWithError()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Number), new JValue(5L));

            Assert.Equal("must be a whole number", Rejected(edit, 2.5));
            Assert.Equal("2.5", edit.Text);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(null)]
        [InlineData(double.NaN)]
        public void Number_NeitherNumberNorString_RejectedNotStored(object value)
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Number), new JValue(5L));

            Assert.Equal("not a number", Rejected(edit, value));
            Assert.Equal("5", edit.Text);
            Assert.False(edit.Changed);
        }

        // ---------------------------------------------------------------- text

        [Fact]
        public void Text_String_Stored_ValueIsText()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Text), new JValue("hi"));
            Assert.Equal("hi", SettingsTabsApiRules.ValueOf(edit));

            Accepted(edit, "yo");
            Assert.Equal("yo", SettingsTabsApiRules.ValueOf(edit));

            Accepted(edit, "");
            Assert.Equal("", SettingsTabsApiRules.ValueOf(edit));
        }

        [Theory]
        [InlineData(5)]
        [InlineData(true)]
        [InlineData(null)]
        public void Text_NotAString_RejectedNotStored(object value)
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Text), new JValue("hi"));

            Assert.Equal("expected text", Rejected(edit, value));
            Assert.Equal("hi", edit.Text);
        }

        [Fact]
        public void Text_InvalidForTheFile_StoredWithError()
        {
            // A text control over an integer in the file: the text is kept, Save would refuse it.
            ConfigSettingEdit edit = Edit(S(ConfigControl.Text), new JValue(5L));
            Assert.Equal(ConfigControl.Text, edit.Control);

            Rejected(edit, "abc");
            Assert.Equal("abc", edit.Text);
            Assert.Equal("abc", SettingsTabsApiRules.ValueOf(edit));
        }

        // ---------------------------------------------------------------- list

        [Fact]
        public void List_Text_Stored_ValueIsText()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.List), new JArray(1L, 2L));
            Assert.Equal(ConfigControl.List, edit.Control);
            Assert.Equal("1, 2", SettingsTabsApiRules.ValueOf(edit));

            Accepted(edit, "3, 4");
            Assert.Equal("3, 4", SettingsTabsApiRules.ValueOf(edit));
            Assert.True(edit.Changed);
        }

        [Fact]
        public void List_BadItem_StoredWithError()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.List), new JArray(1L, 2L));

            Rejected(edit, "3, x");
            Assert.Equal("3, x", edit.Text);
        }

        [Fact]
        public void List_NotAString_RejectedNotStored()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.List), new JArray(1L, 2L));

            Assert.Equal("expected text", Rejected(edit, new[] { 3, 4 }));
            Assert.Equal("1, 2", edit.Text);
        }

        // ---------------------------------------------------------------- json

        [Fact]
        public void Json_Text_Stored_ValueIsText()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Json), new JObject { ["a"] = 1 });
            Assert.Equal("{\"a\":1}", SettingsTabsApiRules.ValueOf(edit));

            Accepted(edit, "{\"a\": 2}");
            Assert.Equal("{\"a\": 2}", SettingsTabsApiRules.ValueOf(edit));
        }

        [Theory]
        [InlineData("[1]")]
        [InlineData("{bad")]
        public void Json_Invalid_StoredWithError(string text)
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Json), new JObject { ["a"] = 1 });

            Rejected(edit, text);
            Assert.Equal(text, edit.Text);
        }

        [Fact]
        public void Json_NotAString_RejectedNotStored()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Json), new JObject { ["a"] = 1 });

            Assert.Equal("expected text", Rejected(edit, 1));
            Assert.Equal("{\"a\":1}", edit.Text);
        }

        // ---------------------------------------------------------------- SettingEntry

        [Fact]
        public void SettingEntry_Slider_RangeIsTheScales()
        {
            // An integer field rounds the declared range inward: 0.5..10.5 becomes 1..10, step 1.
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0.5, 10.5, null, path: "a.b"), new JValue(3L));
            Dictionary<string, object> entry = SettingsTabsApiRules.SettingEntry(edit, false);

            Assert.Equal("slider", entry["kind"]);
            Assert.Equal("a.b", entry["path"]);
            Assert.Equal(1.0, entry["min"]);
            Assert.Equal(10.0, entry["max"]);
            Assert.Equal(1.0, entry["step"]);
            Assert.Equal(true, entry["integer"]);
            Assert.Null(entry["options"]);
            Assert.Equal(3.0, entry["value"]);
        }

        [Fact]
        public void SettingEntry_FloatSlider_DefaultStep()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, 2), new JValue(1.0));
            Dictionary<string, object> entry = SettingsTabsApiRules.SettingEntry(edit, false);

            Assert.Equal(0.0, entry["min"]);
            Assert.Equal(2.0, entry["max"]);
            Assert.Equal(0.02, (double)entry["step"], 12);
            Assert.Equal(false, entry["integer"]);
        }

        [Fact]
        public void SettingEntry_Number_RangeIsTheSettings_IntegerFromTheFile()
        {
            Dictionary<string, object> integer = SettingsTabsApiRules.SettingEntry(Edit(S(ConfigControl.Number, 0, 100, 5), new JValue(5L)), false);
            Assert.Equal("number", integer["kind"]);
            Assert.Equal(0.0, integer["min"]);
            Assert.Equal(100.0, integer["max"]);
            Assert.Equal(5.0, integer["step"]);
            Assert.Equal(true, integer["integer"]);

            Dictionary<string, object> fraction = SettingsTabsApiRules.SettingEntry(Edit(S(ConfigControl.Number, 0, null), new JValue(1.5)), false);
            Assert.Equal(0.0, fraction["min"]);
            Assert.Null(fraction["max"]);
            Assert.Null(fraction["step"]);
            Assert.Equal(false, fraction["integer"]);
        }

        [Fact]
        public void SettingEntry_SliderWithoutRange_ListedAsANumber()
        {
            Dictionary<string, object> entry = SettingsTabsApiRules.SettingEntry(Edit(S(ConfigControl.Slider, null, 10), new JValue(5L)), false);

            Assert.Equal("number", entry["kind"]);
            Assert.Null(entry["min"]);
            Assert.Equal(10.0, entry["max"]);
        }

        [Fact]
        public void SettingEntry_Dropdown_OptionsNoRange()
        {
            Dictionary<string, object> entry = SettingsTabsApiRules.SettingEntry(Dropdown(new JValue("zzz")), false);

            Assert.Equal("dropdown", entry["kind"]);
            Assert.Equal(4, ((string[])entry["options"]).Length);
            Assert.Null(entry["min"]);
            Assert.Null(entry["max"]);
            Assert.Null(entry["step"]);
            Assert.Equal(false, entry["integer"]);
            Assert.Equal(3, entry["value"]);
        }

        [Fact]
        public void SettingEntry_Text_NoRangeNoOptions_DefaultAndReset()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Text, defaultValue: new JValue("dflt"), description: "  "), new JValue("hi"));
            edit.Error = "bad";

            Dictionary<string, object> entry = SettingsTabsApiRules.SettingEntry(edit, false);
            Assert.Equal("text", entry["kind"]);
            Assert.Null(entry["min"]);
            Assert.Null(entry["options"]);
            Assert.Null(entry["description"]);
            Assert.Equal("Setting", entry["title"]);
            Assert.Equal("dflt", entry["defaultText"]);
            Assert.Equal(true, entry["canReset"]);
            Assert.Equal(false, entry["changed"]);
            Assert.Equal("bad", entry["error"]);

            Assert.Equal(false, SettingsTabsApiRules.SettingEntry(edit, true)["canReset"]);
        }

        [Fact]
        public void SettingEntry_NoDefault_NullDefaultText_CannotReset()
        {
            Dictionary<string, object> entry = SettingsTabsApiRules.SettingEntry(Edit(S(ConfigControl.Switch, description: "Says what"), new JValue(true)), false);

            Assert.Equal("switch", entry["kind"]);
            Assert.Equal("Says what", entry["description"]);
            Assert.Null(entry["defaultText"]);
            Assert.Equal(false, entry["canReset"]);
            Assert.Null(entry["error"]);
        }

        [Fact]
        public void ControlName_EveryControl()
        {
            Assert.Equal("switch", SettingsTabsApiRules.ControlName(ConfigControl.Switch));
            Assert.Equal("slider", SettingsTabsApiRules.ControlName(ConfigControl.Slider));
            Assert.Equal("number", SettingsTabsApiRules.ControlName(ConfigControl.Number));
            Assert.Equal("text", SettingsTabsApiRules.ControlName(ConfigControl.Text));
            Assert.Equal("dropdown", SettingsTabsApiRules.ControlName(ConfigControl.Dropdown));
            Assert.Equal("list", SettingsTabsApiRules.ControlName(ConfigControl.List));
            Assert.Equal("json", SettingsTabsApiRules.ControlName(ConfigControl.Json));
        }

        // ---------------------------------------------------------------- TryNumber / TryIndex

        public static IEnumerable<object[]> Numbers()
        {
            yield return new object[] { 2.5, 2.5 };
            yield return new object[] { 2.5f, 2.5 };
            yield return new object[] { 3, 3.0 };
            yield return new object[] { 3L, 3.0 };
            yield return new object[] { (short)3, 3.0 };
            yield return new object[] { (byte)3, 3.0 };
            yield return new object[] { (sbyte)-3, -3.0 };
            yield return new object[] { (ushort)3, 3.0 };
            yield return new object[] { 3u, 3.0 };
            yield return new object[] { 3ul, 3.0 };
            yield return new object[] { 2.5m, 2.5 };
        }

        [Theory]
        [MemberData(nameof(Numbers))]
        public void TryNumber_EveryNumericType(object value, double expected)
        {
            Assert.True(SettingsTabsApiRules.TryNumber(value, out double number));
            Assert.Equal(expected, number);
        }

        public static IEnumerable<object[]> NotNumbers()
        {
            yield return new object[] { null };
            yield return new object[] { "3" };
            yield return new object[] { true };
            yield return new object[] { 'x' };
            yield return new object[] { double.NaN };
            yield return new object[] { double.PositiveInfinity };
            yield return new object[] { float.NegativeInfinity };
            yield return new object[] { new JValue(3) };
        }

        [Theory]
        [MemberData(nameof(NotNumbers))]
        public void TryNumber_NotANumber_False(object value)
        {
            Assert.False(SettingsTabsApiRules.TryNumber(value, out _));
        }

        [Fact]
        public void TryIndex_WholeNumbersThatFitAnInt()
        {
            Assert.True(SettingsTabsApiRules.TryIndex(3, out int index));
            Assert.Equal(3, index);

            Assert.True(SettingsTabsApiRules.TryIndex(3.0, out index));
            Assert.Equal(3, index);

            Assert.True(SettingsTabsApiRules.TryIndex(-1L, out index));
            Assert.Equal(-1, index);

            Assert.True(SettingsTabsApiRules.TryIndex(int.MaxValue, out index));
            Assert.Equal(int.MaxValue, index);

            Assert.True(SettingsTabsApiRules.TryIndex((long)int.MinValue, out index));
            Assert.Equal(int.MinValue, index);
        }

        [Fact]
        public void TryIndex_FractionOverflowOrNotANumber_False()
        {
            Assert.False(SettingsTabsApiRules.TryIndex(3.5, out int index));
            Assert.Equal(-1, index);
            Assert.False(SettingsTabsApiRules.TryIndex((long)int.MaxValue + 1, out _));
            Assert.False(SettingsTabsApiRules.TryIndex((long)int.MinValue - 1, out _));
            Assert.False(SettingsTabsApiRules.TryIndex(double.NaN, out _));
            Assert.False(SettingsTabsApiRules.TryIndex("3", out _));
            Assert.False(SettingsTabsApiRules.TryIndex(null, out _));
        }
    }
}
