using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using BetterMods.Config;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    public class ConfigSettingEditTests
    {
        private static ConfigDisplaySetting S(ConfigControl control, double? min = null, double? max = null, double? step = null,
            JToken defaultValue = null, IReadOnlyList<ConfigDisplayOption> options = null, JTokenType valueType = JTokenType.Null)
        {
            return new ConfigDisplaySetting
            {
                Title = "Setting",
                Control = control,
                Min = min,
                Max = max,
                Step = step,
                Default = defaultValue,
                Options = options,
                ValueType = valueType,
                Declared = true
            };
        }

        private static List<ConfigDisplayOption> Options(params JToken[] values)
        {
            return values.Select((v, i) => new ConfigDisplayOption { Value = v, Label = "Option " + i }).ToList();
        }

        private static ConfigSettingEdit Edit(ConfigDisplaySetting setting, JToken current) => new ConfigSettingEdit(setting, current);

        private static JToken Got(ConfigSettingEdit edit, JToken existing)
        {
            Assert.True(edit.TryGetValue(existing, out JToken value, out string error), error);
            Assert.Null(error);
            Assert.NotNull(value);
            return value;
        }

        private static string Refused(ConfigSettingEdit edit, JToken existing)
        {
            Assert.False(edit.TryGetValue(existing, out JToken value, out string error));
            Assert.Null(value);
            Assert.False(string.IsNullOrEmpty(error));
            return error;
        }

        // ---------------------------------------------------------------- control fallbacks

        [Fact]
        public void Slider_WithARange_StaysASlider()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, 10), new JValue(5L));
            Assert.Equal(ConfigControl.Slider, edit.Control);
            Assert.NotNull(edit.Slider);
            Assert.True(edit.Slider.IntegerField);
            Assert.False(edit.IsTextControl);
            Assert.Null(edit.Text);
            Assert.Null(edit.OriginalText);
            Assert.Equal(5L, (long)edit.Value);
        }

        [Fact]
        public void Slider_IntegerFieldFollowsTheFileValue()
        {
            Assert.False(Edit(S(ConfigControl.Slider, 0, 10), new JValue(5.0)).Slider.IntegerField);
            // no value in the file: the type the model was built with decides
            Assert.True(Edit(S(ConfigControl.Slider, 0, 10, valueType: JTokenType.Integer), null).Slider.IntegerField);
            Assert.False(Edit(S(ConfigControl.Slider, 0, 10, valueType: JTokenType.Float), null).Slider.IntegerField);
        }

        [Fact]
        public void Slider_WithoutARange_BecomesNumber()
        {
            foreach (ConfigDisplaySetting setting in new[]
            {
                S(ConfigControl.Slider),
                S(ConfigControl.Slider, min: 0),
                S(ConfigControl.Slider, max: 10),
                S(ConfigControl.Slider, 10, 0),
                S(ConfigControl.Slider, 0.2, 0.8) // no two whole numbers for the integer value below
            })
            {
                ConfigSettingEdit edit = Edit(setting, new JValue(5L));
                Assert.Equal(ConfigControl.Number, edit.Control);
                Assert.Null(edit.Slider);
                Assert.True(edit.IsTextControl);
                Assert.Equal("5", edit.Text);
                Assert.Equal("5", edit.OriginalText);
                Assert.Null(edit.Value);
            }
        }

        [Fact]
        public void Slider_FractionalRange_IsASliderForADecimalValue()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0.2, 0.8), new JValue(0.5));
            Assert.Equal(ConfigControl.Slider, edit.Control);
        }

        public static IEnumerable<object[]> DropdownFallbacks()
        {
            yield return new object[] { new JValue(5L), ConfigControl.Number };
            yield return new object[] { new JValue(2.5), ConfigControl.Number };
            yield return new object[] { new JValue("abc"), ConfigControl.Text };
            yield return new object[] { new JValue(true), ConfigControl.Json };
            yield return new object[] { new JArray(1, 2), ConfigControl.Json };
            yield return new object[] { new JObject { ["a"] = 1 }, ConfigControl.Json };
            yield return new object[] { JValue.CreateNull(), ConfigControl.Json };
        }

        [Theory]
        [MemberData(nameof(DropdownFallbacks))]
        public void Dropdown_WithoutOptions_FallsBackByValueType(JToken current, ConfigControl expected)
        {
            Assert.Equal(expected, Edit(S(ConfigControl.Dropdown), current).Control);
            Assert.Equal(expected, Edit(S(ConfigControl.Dropdown, options: new List<ConfigDisplayOption>()), current).Control);
        }

        [Theory]
        [InlineData(JTokenType.Integer, ConfigControl.Number)]
        [InlineData(JTokenType.Float, ConfigControl.Number)]
        [InlineData(JTokenType.String, ConfigControl.Text)]
        [InlineData(JTokenType.Boolean, ConfigControl.Json)]
        [InlineData(JTokenType.Null, ConfigControl.Json)]
        public void Dropdown_WithoutOptions_UsesTheModelTypeWhenTheFileHasNoValue(JTokenType valueType, ConfigControl expected)
        {
            Assert.Equal(expected, Edit(S(ConfigControl.Dropdown, valueType: valueType), null).Control);
        }

        [Fact]
        public void Dropdown_WithOptions_StaysADropdown()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Dropdown, options: Options(new JValue("a"), new JValue("b"))), new JValue("a"));
            Assert.Equal(ConfigControl.Dropdown, edit.Control);
            Assert.False(edit.IsTextControl);
        }

        [Theory]
        [InlineData("a\nb")]
        [InlineData("a\r\nb")]
        [InlineData("a\rb")]
        [InlineData("\n")]
        public void Text_WithALineBreak_BecomesJson(string text)
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Text), new JValue(text));
            Assert.Equal(ConfigControl.Json, edit.Control);
            Assert.True(edit.IsTextControl);
            Assert.Equal(new JValue(text).ToString(Newtonsoft.Json.Formatting.None), edit.Text);
            Assert.StartsWith("\"", edit.Text);
            Assert.DoesNotContain("\n", edit.Text);
            Assert.DoesNotContain("\r", edit.Text);
        }

        [Fact]
        public void Text_WithoutALineBreak_StaysText()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Text), new JValue("a b\tc"));
            Assert.Equal(ConfigControl.Text, edit.Control);
            Assert.Equal("a b\tc", edit.Text);
        }

        [Fact]
        public void NoSetting_IsJson()
        {
            ConfigSettingEdit edit = Edit(null, new JArray(1));
            Assert.Equal(ConfigControl.Json, edit.Control);
            Assert.Equal("[1]", edit.Text);
            Assert.False(edit.CanReset);
        }

        [Fact]
        public void Original_IsACopy()
        {
            var current = new JArray(1, 2);
            ConfigSettingEdit edit = Edit(S(ConfigControl.Json), current);
            current.Add(3);
            Assert.Equal(2, ((JArray)edit.Original).Count);

            var flag = new JValue(true);
            ConfigSettingEdit switchEdit = Edit(S(ConfigControl.Switch), flag);
            Assert.NotSame(flag, switchEdit.Value);
            Assert.NotSame(switchEdit.Original, switchEdit.Value);
        }

        // ---------------------------------------------------------------- Changed

        [Fact]
        public void Changed_TextControlsCompareAgainstOriginalText()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Number), new JValue(5L));
            Assert.False(edit.Changed);
            edit.Text = "6";
            Assert.True(edit.Changed);
            edit.Text = "5.0"; // the same number, but not the same text
            Assert.True(edit.Changed);
            edit.Text = "5";
            Assert.False(edit.Changed);

            ConfigSettingEdit text = Edit(S(ConfigControl.Text), new JValue("abc"));
            Assert.False(text.Changed);
            text.Text = "abc ";
            Assert.True(text.Changed);
            text.Text = "ABC";
            Assert.True(text.Changed);
        }

        [Fact]
        public void Changed_TextControl_NullAndEmptyAreTheSame()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Text), null);
            Assert.Equal("", edit.OriginalText);
            edit.Text = null;
            Assert.False(edit.Changed);
            edit.Text = "";
            Assert.False(edit.Changed);
            edit.Text = "x";
            Assert.True(edit.Changed);
        }

        [Fact]
        public void Changed_ValueControlsCompareByValue()
        {
            ConfigSettingEdit slider = Edit(S(ConfigControl.Slider, 0, 10), new JValue(1L));
            Assert.False(slider.Changed);
            slider.Value = new JValue(1.0);
            Assert.False(slider.Changed); // 1 equals 1.0
            slider.Value = new JValue(2L);
            Assert.True(slider.Changed);

            ConfigSettingEdit dropdown = Edit(S(ConfigControl.Dropdown, options: Options(new JValue(1L), new JValue(2L))), new JValue(1.0));
            dropdown.Value = new JValue(1L);
            Assert.False(dropdown.Changed);

            ConfigSettingEdit flag = Edit(S(ConfigControl.Switch), new JValue(true));
            Assert.False(flag.Changed);
            flag.Value = new JValue(false);
            Assert.True(flag.Changed);
            flag.Value = new JValue(true);
            Assert.False(flag.Changed);
            flag.Value = null;
            Assert.True(flag.Changed);
        }

        // ---------------------------------------------------------------- ResetToDefault / CanReset

        [Fact]
        public void ResetToDefault_TextControl()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Number, defaultValue: new JValue(7L)), new JValue(5L));
            Assert.True(edit.CanReset);
            edit.Text = "abc";
            edit.Error = "not a number";

            edit.ResetToDefault();

            Assert.Equal("7", edit.Text);
            Assert.Null(edit.Error);
            Assert.True(edit.Changed);
        }

        [Fact]
        public void ResetToDefault_TextControl_ToTheFileValueIsUnchanged()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Text, defaultValue: new JValue("abc")), new JValue("abc"));
            edit.Text = "other";
            edit.ResetToDefault();
            Assert.Equal("abc", edit.Text);
            Assert.False(edit.Changed);
        }

        [Fact]
        public void ResetToDefault_JsonControl()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Json, defaultValue: new JArray(1, 2)), new JArray(3));
            edit.ResetToDefault();
            Assert.Equal("[1,2]", edit.Text);
        }

        [Fact]
        public void ResetToDefault_ValueControl()
        {
            var fallback = new JValue(true);
            ConfigSettingEdit edit = Edit(S(ConfigControl.Switch, defaultValue: fallback), new JValue(false));
            Assert.True(edit.CanReset);
            edit.Error = "bad";

            edit.ResetToDefault();

            Assert.Equal(JTokenType.Boolean, edit.Value.Type);
            Assert.True((bool)edit.Value);
            Assert.NotSame(fallback, edit.Value);
            Assert.Null(edit.Error);
            Assert.True(edit.Changed);
        }

        [Fact]
        public void ResetToDefault_Slider_StoresTheTokenItself()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, 10, defaultValue: new JValue(3L)), new JValue(8L));
            edit.ResetToDefault();
            Assert.Equal(3L, (long)edit.Value);
            Assert.Equal(3, edit.SliderPosition);
        }

        [Fact]
        public void ResetToDefault_WithoutADefault_DoesNothing()
        {
            ConfigSettingEdit text = Edit(S(ConfigControl.Number), new JValue(5L));
            Assert.False(text.CanReset);
            text.Text = "abc";
            text.Error = "not a number";
            text.ResetToDefault();
            Assert.Equal("abc", text.Text);
            Assert.Equal("not a number", text.Error);

            ConfigSettingEdit flag = Edit(S(ConfigControl.Switch), new JValue(false));
            Assert.False(flag.CanReset);
            flag.Value = new JValue(true);
            flag.Error = "bad";
            flag.ResetToDefault();
            Assert.True((bool)flag.Value);
            Assert.Equal("bad", flag.Error);
        }

        // ---------------------------------------------------------------- slider

        [Fact]
        public void SetSliderPosition_IntegerField_StoresALong()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, 10), new JValue(5L));
            edit.Error = "bad";
            edit.SetSliderPosition(3);

            Assert.Equal(JTokenType.Integer, edit.Value.Type);
            Assert.IsType<long>(((JValue)edit.Value).Value);
            Assert.Equal(3L, (long)edit.Value);
            Assert.Null(edit.Error);
            Assert.True(edit.Changed);
        }

        [Fact]
        public void SetSliderPosition_DecimalField_StoresADouble()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, 1, 0.1), new JValue(0.5));
            edit.SetSliderPosition(3);

            Assert.Equal(JTokenType.Float, edit.Value.Type);
            Assert.IsType<double>(((JValue)edit.Value).Value);
            Assert.Equal(0.3, (double)edit.Value);
        }

        [Fact]
        public void SetSliderPosition_ClampsAndNotASliderIsANoOp()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, 10), new JValue(5L));
            edit.SetSliderPosition(99);
            Assert.Equal(10L, (long)edit.Value);
            edit.SetSliderPosition(-4);
            Assert.Equal(0L, (long)edit.Value);

            ConfigSettingEdit flag = Edit(S(ConfigControl.Switch), new JValue(true));
            flag.Error = "bad";
            flag.SetSliderPosition(1);
            Assert.True((bool)flag.Value);
            Assert.Equal("bad", flag.Error);
        }

        [Fact]
        public void SliderPosition()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, 10), new JValue(4L));
            Assert.Equal(4, edit.SliderPosition);
            edit.Value = new JValue(99L);
            Assert.Equal(10, edit.SliderPosition);
            edit.Value = new JValue(-3.0);
            Assert.Equal(0, edit.SliderPosition);
            edit.Value = new JValue("7");
            Assert.Equal(0, edit.SliderPosition);
            edit.Value = null;
            Assert.Equal(0, edit.SliderPosition);

            ConfigSettingEdit decimalEdit = Edit(S(ConfigControl.Slider, 0, 1, 0.1), new JValue(0.5));
            Assert.Equal(5, decimalEdit.SliderPosition);
            decimalEdit.Value = new JValue(1L);
            Assert.Equal(10, decimalEdit.SliderPosition);
        }

        [Fact]
        public void SliderPosition_NotASliderIsZero()
        {
            Assert.Equal(0, Edit(S(ConfigControl.Slider), new JValue(5L)).SliderPosition);
            Assert.Equal(0, Edit(S(ConfigControl.Switch), new JValue(true)).SliderPosition);
        }

        // ---------------------------------------------------------------- dropdown

        [Fact]
        public void OptionIndex()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Dropdown, options: Options(new JValue(1L), new JValue(2L), new JValue(3L))), new JValue(2.0));
            Assert.Equal(1, edit.OptionIndex); // 2.0 equals 2

            edit.Value = new JValue(9L);
            Assert.Equal(-1, edit.OptionIndex);
            edit.Value = new JValue("2");
            Assert.Equal(-1, edit.OptionIndex);
            edit.Value = null;
            Assert.Equal(-1, edit.OptionIndex);
        }

        [Fact]
        public void OptionIndex_WithoutOptionsIsMinusOne()
        {
            Assert.Equal(-1, Edit(S(ConfigControl.Switch), new JValue(true)).OptionIndex);
            Assert.Equal(-1, Edit(S(ConfigControl.Dropdown, options: Options(JValue.CreateString("a"))), null).OptionIndex);
        }

        [Fact]
        public void SelectOption()
        {
            List<ConfigDisplayOption> options = Options(new JValue("a"), new JValue("b"), new JValue("c"));
            ConfigSettingEdit edit = Edit(S(ConfigControl.Dropdown, options: options), new JValue("a"));
            edit.Error = "bad";

            edit.SelectOption(2);

            Assert.Equal("c", (string)edit.Value);
            Assert.NotSame(options[2].Value, edit.Value);
            Assert.Equal(2, edit.OptionIndex);
            Assert.Null(edit.Error);
            Assert.True(edit.Changed);

            edit.SelectOption(0);
            Assert.False(edit.Changed);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(3)]
        [InlineData(int.MaxValue)]
        [InlineData(int.MinValue)]
        public void SelectOption_OutOfRangeIsANoOp(int index)
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Dropdown, options: Options(new JValue("a"), new JValue("b"), new JValue("c"))), new JValue("b"));
            edit.Error = "bad";
            edit.SelectOption(index);
            Assert.Equal("b", (string)edit.Value);
            Assert.Equal("bad", edit.Error);
        }

        [Fact]
        public void SelectOption_AnOptionWithoutAValueIsANoOp()
        {
            var options = new List<ConfigDisplayOption> { new ConfigDisplayOption { Label = "broken" }, null };
            ConfigSettingEdit edit = Edit(S(ConfigControl.Dropdown, options: options), new JValue("b"));
            edit.SelectOption(0);
            edit.SelectOption(1);
            Assert.Equal("b", (string)edit.Value);
        }

        // ---------------------------------------------------------------- IsIntegerNumber

        public static IEnumerable<object[]> IntegerNumberCases()
        {
            yield return new object[] { new JValue(5L), true };
            yield return new object[] { new JValue(0L), true };
            yield return new object[] { new JValue((long)int.MaxValue), true };
            yield return new object[] { new JValue((long)int.MinValue), true };
            yield return new object[] { new JValue((long)int.MaxValue + 1), false };
            yield return new object[] { new JValue((long)int.MinValue - 1), false };
            yield return new object[] { new JValue(long.MaxValue), false };
            yield return new object[] { new JValue(long.MinValue), false };
            yield return new object[] { new JValue(BigInteger.Parse("100000000000000000000")), false };
            yield return new object[] { new JValue(5.0), false };
            yield return new object[] { new JValue("5"), false };
            yield return new object[] { JValue.CreateNull(), false };
            yield return new object[] { null, false };
        }

        [Theory]
        [MemberData(nameof(IntegerNumberCases))]
        public void IsIntegerNumber(JToken current, bool expected)
        {
            Assert.Equal(expected, Edit(S(ConfigControl.Number), current).IsIntegerNumber);
        }

        // ---------------------------------------------------------------- TryGetValue: Number

        [Fact]
        public void TryGetValue_Number_Accepts()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Number, 0, 10), new JValue(5L));
            edit.Text = " 7 ";
            JToken value = Got(edit, new JValue(5L));
            Assert.Equal(JTokenType.Integer, value.Type);
            Assert.Equal(7L, (long)value);

            ConfigSettingEdit decimalEdit = Edit(S(ConfigControl.Number), new JValue(1.5));
            decimalEdit.Text = "2.5";
            JToken d = Got(decimalEdit, new JValue(1.5));
            Assert.Equal(JTokenType.Float, d.Type);
            Assert.Equal(2.5, (double)d);
        }

        [Theory]
        [InlineData("11")]
        [InlineData("-1")]
        [InlineData("10.0001")]
        public void TryGetValue_Number_RefusesOutOfRange(string text)
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Number, 0, 10), new JValue(5.0));
            edit.Text = text;
            Assert.Equal("must be between 0 and 10", Refused(edit, new JValue(5.0)));
        }

        [Fact]
        public void TryGetValue_Number_AcceptsTheBounds()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Number, 0, 10), new JValue(5L));
            edit.Text = "0";
            Assert.Equal(0L, (long)Got(edit, new JValue(5L)));
            edit.Text = "10";
            Assert.Equal(10L, (long)Got(edit, new JValue(5L)));
        }

        [Fact]
        public void TryGetValue_Number_RefusesAFractionForAnIntField()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Number), new JValue(5L));
            edit.Text = "2.5";
            Assert.Equal("must be a whole number", Refused(edit, new JValue(5L)));

            // a whole number written with a fraction part is fine
            edit.Text = "3.0";
            JToken value = Got(edit, new JValue(5L));
            Assert.Equal(JTokenType.Integer, value.Type);
            Assert.Equal(3L, (long)value);
        }

        [Theory]
        [InlineData("2,5")]
        [InlineData("1,000")]
        [InlineData("abc")]
        [InlineData("")]
        [InlineData(null)]
        public void TryGetValue_Number_RefusesNonNumbers(string text)
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Number), new JValue(1.5));
            edit.Text = text;
            Assert.Contains("dot", Refused(edit, new JValue(1.5)));
        }

        [Fact]
        public void TryGetValue_Number_CommaRefusedUnderACommaCulture()
        {
            CultureInfo saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                ConfigSettingEdit edit = Edit(S(ConfigControl.Number), new JValue(1.5));
                Assert.Equal("1.5", edit.Text);
                edit.Text = "2,5";
                Refused(edit, new JValue(1.5));
                edit.Text = "2.5";
                Assert.Equal(2.5, (double)Got(edit, new JValue(1.5)));
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }

        // ---------------------------------------------------------------- TryGetValue: Text

        [Fact]
        public void TryGetValue_Text()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Text), new JValue("abc"));
            edit.Text = "hello world";
            JToken value = Got(edit, new JValue("abc"));
            Assert.Equal(JTokenType.String, value.Type);
            Assert.Equal("hello world", (string)value);

            edit.Text = null;
            Assert.Equal("", (string)Got(edit, new JValue("abc")));

            // text that looks like a number stays a string
            edit.Text = "42";
            JToken number = Got(edit, new JValue("abc"));
            Assert.Equal(JTokenType.String, number.Type);
        }

        [Fact]
        public void TryGetValue_Text_RefusedForANonStringFileValue()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Text), new JValue("abc"));
            edit.Text = "x";
            Refused(edit, new JValue(5L));
        }

        // ---------------------------------------------------------------- TryGetValue: Json

        [Fact]
        public void TryGetValue_Json_AListStaysAList()
        {
            var existing = new JArray(1);
            ConfigSettingEdit edit = Edit(S(ConfigControl.Json), existing);
            Assert.Equal("[1]", edit.Text);

            edit.Text = "[1, 2, \"x\"]";
            JToken value = Got(edit, existing);
            Assert.Equal(JTokenType.Array, value.Type);
            Assert.Equal(3, ((JArray)value).Count);

            edit.Text = "{}";
            Refused(edit, existing);
            edit.Text = "5";
            Refused(edit, existing);
            edit.Text = "null";
            Refused(edit, existing);
        }

        [Fact]
        public void TryGetValue_Json_AnObjectStaysAnObject()
        {
            var existing = new JObject { ["a"] = 1 };
            ConfigSettingEdit edit = Edit(S(ConfigControl.Json), existing);
            Assert.Equal("{\"a\":1}", edit.Text);

            edit.Text = "{\"a\": 2, \"b\": [true]}";
            JToken value = Got(edit, existing);
            Assert.Equal(JTokenType.Object, value.Type);
            Assert.Equal(2L, (long)value["a"]);

            edit.Text = "[1]";
            Refused(edit, existing);
            edit.Text = "\"x\"";
            Refused(edit, existing);
        }

        [Theory]
        [InlineData("5", JTokenType.Integer)]
        [InlineData("2.5", JTokenType.Float)]
        [InlineData("\"x\"", JTokenType.String)]
        [InlineData("true", JTokenType.Boolean)]
        [InlineData("[1]", JTokenType.Array)]
        [InlineData("{}", JTokenType.Object)]
        [InlineData("null", JTokenType.Null)]
        public void TryGetValue_Json_ANullFieldAcceptsAnything(string text, JTokenType expected)
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Json), JValue.CreateNull());
            Assert.Equal("null", edit.Text);
            edit.Text = text;
            Assert.Equal(expected, Got(edit, JValue.CreateNull()).Type);
            // a missing value too
            Assert.Equal(expected, Got(edit, null).Type);
        }

        [Theory]
        [InlineData("{ bad")]
        [InlineData("[1,")]
        [InlineData("[1] [2]")]
        [InlineData("abc")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void TryGetValue_Json_RefusesInvalidJson(string text)
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Json), JValue.CreateNull());
            edit.Text = text;
            Refused(edit, JValue.CreateNull());
            Refused(edit, new JArray());
        }

        [Fact]
        public void TryGetValue_Json_AMultiLineString()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Text), new JValue("a\nb"));
            Assert.Equal(ConfigControl.Json, edit.Control);
            Assert.False(edit.Changed);

            edit.Text = "\"x\\ny\"";
            JToken value = Got(edit, new JValue("a\nb"));
            Assert.Equal(JTokenType.String, value.Type);
            Assert.Equal("x\ny", (string)value);

            // the field is a string: a number is refused
            edit.Text = "5";
            Refused(edit, new JValue("a\nb"));
        }

        // ---------------------------------------------------------------- TryGetValue: value controls

        [Fact]
        public void TryGetValue_Switch()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Switch), new JValue(true));
            edit.Value = new JValue(false);
            JToken value = Got(edit, new JValue(true));
            Assert.Equal(JTokenType.Boolean, value.Type);
            Assert.False((bool)value);
            Assert.NotSame(edit.Value, value);

            edit.Value = new JValue("yes");
            Refused(edit, new JValue(true));

            edit.Value = null;
            Assert.Equal("no value", Refused(edit, new JValue(true)));
        }

        [Fact]
        public void TryGetValue_Slider()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Slider, 0, 10), new JValue(5L));
            edit.SetSliderPosition(7);
            JToken value = Got(edit, new JValue(5L));
            Assert.Equal(JTokenType.Integer, value.Type);
            Assert.Equal(7L, (long)value);

            // a decimal file value stores the slider's number as a double
            ConfigSettingEdit decimalEdit = Edit(S(ConfigControl.Slider, 0, 10), new JValue(5.0));
            decimalEdit.Value = new JValue(4L);
            JToken d = Got(decimalEdit, new JValue(5.0));
            Assert.Equal(JTokenType.Float, d.Type);
            Assert.Equal(4.0, (double)d);

            // an integer file value refuses a fraction
            edit.Value = new JValue(2.5);
            Assert.Equal("must be a whole number", Refused(edit, new JValue(5L)));
        }

        [Fact]
        public void TryGetValue_Dropdown()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.Dropdown, options: Options(new JValue("a"), new JValue("b"))), new JValue("a"));
            edit.SelectOption(1);
            JToken value = Got(edit, new JValue("a"));
            Assert.Equal("b", (string)value);

            // the option value is given the file value's type
            ConfigSettingEdit numeric = Edit(S(ConfigControl.Dropdown, options: Options(new JValue(1L), new JValue(2L))), new JValue(1.0));
            numeric.SelectOption(1);
            JToken n = Got(numeric, new JValue(1.0));
            Assert.Equal(JTokenType.Float, n.Type);
            Assert.Equal(2.0, (double)n);

            edit.Value = new JValue(3L);
            Refused(edit, new JValue("a"));
        }

        // ---------------------------------------------------------------- TextOf

        [Fact]
        public void TextOf_String()
        {
            Assert.Equal("abc", ConfigSettingEdit.TextOf(new JValue("abc"), ConfigControl.Text));
            Assert.Equal("", ConfigSettingEdit.TextOf(new JValue(""), ConfigControl.Text));
            // anywhere but a text field a string is shown as JSON
            Assert.Equal("\"abc\"", ConfigSettingEdit.TextOf(new JValue("abc"), ConfigControl.Json));
            Assert.Equal("\"abc\"", ConfigSettingEdit.TextOf(new JValue("abc"), ConfigControl.Number));
            Assert.Equal("\"a\\nb\"", ConfigSettingEdit.TextOf(new JValue("a\nb"), ConfigControl.Json));
        }

        [Fact]
        public void TextOf_Integer()
        {
            Assert.Equal("5", ConfigSettingEdit.TextOf(new JValue(5L), ConfigControl.Number));
            Assert.Equal("-12", ConfigSettingEdit.TextOf(new JValue(-12L), ConfigControl.Number));
            Assert.Equal("9223372036854775807", ConfigSettingEdit.TextOf(new JValue(long.MaxValue), ConfigControl.Number));
            Assert.Equal("100000000000000000000", ConfigSettingEdit.TextOf(new JValue(BigInteger.Parse("100000000000000000000")), ConfigControl.Number));
            Assert.Equal("5", ConfigSettingEdit.TextOf(new JValue(5L), ConfigControl.Json));
        }

        [Theory]
        [InlineData(0.1, "0.1")]
        [InlineData(2.5, "2.5")]
        [InlineData(2.0, "2")]
        [InlineData(-0.75, "-0.75")]
        [InlineData(1.0 / 3.0, "0.3333333333333333")]
        public void TextOf_FloatIsTheShortestForm(double number, string expected)
        {
            Assert.Equal(expected, ConfigSettingEdit.TextOf(new JValue(number), ConfigControl.Number));
            Assert.Equal(expected, ConfigSettingEdit.TextOf(new JValue(number), ConfigControl.Text));
        }

        [Fact]
        public void TextOf_FloatInAJsonFieldIsJson()
        {
            Assert.Equal("2.0", ConfigSettingEdit.TextOf(new JValue(2.0), ConfigControl.Json));
        }

        [Fact]
        public void TextOf_FloatIgnoresTheCurrentCulture()
        {
            CultureInfo saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("0.5", ConfigSettingEdit.TextOf(new JValue(0.5), ConfigControl.Number));
                Assert.Equal("1234.5", ConfigSettingEdit.TextOf(new JValue(1234.5), ConfigControl.Number));
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }

        [Fact]
        public void TextOf_ArraysAndObjectsAreCompactJson()
        {
            var array = JArray.Parse("[ 1,\n  2,\n  \"x\" ]");
            Assert.Equal("[1,2,\"x\"]", ConfigSettingEdit.TextOf(array, ConfigControl.Json));
            Assert.Equal("[1,2,\"x\"]", ConfigSettingEdit.TextOf(array, ConfigControl.Number));

            var obj = JObject.Parse("{\n  \"a\": 1,\n  \"b\": [ true, null ]\n}");
            Assert.Equal("{\"a\":1,\"b\":[true,null]}", ConfigSettingEdit.TextOf(obj, ConfigControl.Json));
            Assert.Equal("{\"a\":1,\"b\":[true,null]}", ConfigSettingEdit.TextOf(obj, ConfigControl.Text));
        }

        [Fact]
        public void TextOf_NullAndOtherValues()
        {
            Assert.Equal("", ConfigSettingEdit.TextOf(null, ConfigControl.Json));
            Assert.Equal("", ConfigSettingEdit.TextOf(null, ConfigControl.Text));
            Assert.Equal("null", ConfigSettingEdit.TextOf(JValue.CreateNull(), ConfigControl.Json));
            Assert.Equal("true", ConfigSettingEdit.TextOf(new JValue(true), ConfigControl.Json));
            Assert.Equal("false", ConfigSettingEdit.TextOf(new JValue(false), ConfigControl.Number));
        }

        // ---------------------------------------------------------------- List control

        [Fact]
        public void List_TextIsCommaSeparated()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.List), new JArray("a", "b"));
            Assert.Equal(ConfigControl.List, edit.Control);
            Assert.Equal(JTokenType.String, edit.ListElementType);
            Assert.True(edit.IsTextControl);
            Assert.Equal("a, b", edit.Text);
            Assert.Equal("a, b", edit.OriginalText);
            Assert.Null(edit.Value);
            Assert.False(edit.Changed);
        }

        [Theory]
        [InlineData("a,b", false)]
        [InlineData("a , b,", false)]
        [InlineData(" a,,b ", false)]
        [InlineData("a, c", true)]
        [InlineData("b, a", true)]
        [InlineData("a", true)]
        [InlineData("", true)]
        public void List_ChangedComparesTheParsedItems(string text, bool expected)
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.List), new JArray("a", "b"));
            edit.Text = text;
            Assert.Equal(expected, edit.Changed);
        }

        [Fact]
        public void List_ChangedIsTrueForTextThatDoesNotParse()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.List), new JArray(1, 2));
            Assert.Equal(JTokenType.Integer, edit.ListElementType);
            Assert.Equal("1, 2", edit.Text);
            edit.Text = "1, x";
            Assert.True(edit.Changed);
            edit.Text = "1.0,2";   // numbers by value
            Assert.False(edit.Changed);
        }

        [Fact]
        public void List_TryGetValue_Strings()
        {
            JArray existing = new JArray("hudui", "openhand");
            ConfigSettingEdit edit = Edit(S(ConfigControl.List), existing);
            edit.Text = "hudui, openhand , esconfiggui";
            JArray value = Assert.IsType<JArray>(Got(edit, existing));
            Assert.Equal(new[] { "hudui", "openhand", "esconfiggui" }, value.Select(v => (string)v));
            Assert.All(value, v => Assert.Equal(JTokenType.String, v.Type));
        }

        [Fact]
        public void List_TryGetValue_IntegersFloatsAndBools()
        {
            JArray ints = new JArray(1, 2);
            ConfigSettingEdit intEdit = Edit(S(ConfigControl.List), ints);
            intEdit.Text = "3, 4.0, 1e2";
            JArray intValue = Assert.IsType<JArray>(Got(intEdit, ints));
            Assert.All(intValue, v => Assert.Equal(JTokenType.Integer, v.Type));
            Assert.Equal(new[] { 3L, 4L, 100L }, intValue.Select(v => (long)v));

            JArray floats = new JArray(0.5, 1.5);
            ConfigSettingEdit floatEdit = Edit(S(ConfigControl.List), floats);
            Assert.Equal(JTokenType.Float, floatEdit.ListElementType);
            floatEdit.Text = "0.25, 2";
            JArray floatValue = Assert.IsType<JArray>(Got(floatEdit, floats));
            Assert.Equal(JTokenType.Float, floatValue[0].Type);
            Assert.Equal(0.25, (double)floatValue[0]);
            Assert.Equal(JTokenType.Integer, floatValue[1].Type);

            JArray bools = new JArray(true);
            ConfigSettingEdit boolEdit = Edit(S(ConfigControl.List), bools);
            Assert.Equal(JTokenType.Boolean, boolEdit.ListElementType);
            boolEdit.Text = "False, TRUE";
            JArray boolValue = Assert.IsType<JArray>(Got(boolEdit, bools));
            Assert.Equal(new[] { false, true }, boolValue.Select(v => (bool)v));
        }

        [Fact]
        public void List_TryGetValue_RefusesABadItem()
        {
            JArray existing = new JArray(1, 2);
            ConfigSettingEdit edit = Edit(S(ConfigControl.List), existing);
            edit.Text = "1, 2.5";
            string error = Refused(edit, existing);
            Assert.Contains("2.5", error);
            Assert.Contains("whole number", error);

            edit.Text = "1, abc";
            Assert.Contains("abc", Refused(edit, existing));
        }

        [Fact]
        public void List_TryGetValue_BlankIsAnEmptyList()
        {
            JArray existing = new JArray("a");
            ConfigSettingEdit edit = Edit(S(ConfigControl.List), existing);
            edit.Text = "  ";
            Assert.Empty(Assert.IsType<JArray>(Got(edit, existing)));
            edit.Text = null;
            Assert.Empty(Assert.IsType<JArray>(Got(edit, existing)));
        }

        [Fact]
        public void List_ResetToDefault_PutsInTheDefaultsText()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.List, defaultValue: new JArray("x", "y")), new JArray("a"));
            Assert.True(edit.CanReset);
            edit.Error = "bad";

            edit.ResetToDefault();

            Assert.Equal("x, y", edit.Text);
            Assert.Null(edit.Error);
            Assert.True(edit.Changed);
        }

        [Fact]
        public void List_EmptyList_UsesTheHintsType()
        {
            ConfigSettingEdit edit = Edit(S(ConfigControl.List, defaultValue: new JArray(1, 2)), new JArray());
            Assert.Equal(ConfigControl.List, edit.Control);
            Assert.Equal(JTokenType.Integer, edit.ListElementType);
            Assert.Equal("", edit.Text);
            Assert.False(edit.Changed);

            edit.Text = "5, 6";
            JArray value = Assert.IsType<JArray>(Got(edit, new JArray()));
            Assert.All(value, v => Assert.Equal(JTokenType.Integer, v.Type));

            edit.Text = "x";
            Refused(edit, new JArray());

            // no hint: text
            Assert.Equal(JTokenType.String, Edit(S(ConfigControl.List), new JArray()).ListElementType);
        }

        [Fact]
        public void List_UnrepresentableValueOrDefault_IsJson()
        {
            ConfigSettingEdit comma = Edit(S(ConfigControl.List), new JArray("a,b", "c"));
            Assert.Equal(ConfigControl.Json, comma.Control);
            Assert.Equal(JTokenType.None, comma.ListElementType);
            Assert.Equal("[\"a,b\",\"c\"]", comma.Text);

            ConfigSettingEdit mixed = Edit(S(ConfigControl.List), new JArray(1, "x"));
            Assert.Equal(ConfigControl.Json, mixed.Control);

            ConfigSettingEdit badDefault = Edit(S(ConfigControl.List, defaultValue: new JArray("y,z")), new JArray("a"));
            Assert.Equal(ConfigControl.Json, badDefault.Control);
            Assert.Equal(JTokenType.None, badDefault.ListElementType);
            Assert.Equal("[\"a\"]", badDefault.Text);

            ConfigSettingEdit scalarDefault = Edit(S(ConfigControl.List, defaultValue: new JValue("y")), new JArray("a"));
            Assert.Equal(ConfigControl.Json, scalarDefault.Control);
        }

        [Fact]
        public void List_NullCurrentValue_IsJson()
        {
            ConfigSettingEdit jsonNull = Edit(S(ConfigControl.List), JValue.CreateNull());
            Assert.Equal(ConfigControl.Json, jsonNull.Control);
            Assert.Equal(JTokenType.None, jsonNull.ListElementType);
            Assert.Equal("null", jsonNull.Text);

            ConfigSettingEdit missing = Edit(S(ConfigControl.List, valueType: JTokenType.Array), null);
            Assert.Equal(ConfigControl.Json, missing.Control);
            Assert.Equal("", missing.Text);
        }

        [Fact]
        public void ListElementType_IsNoneForOtherControls()
        {
            Assert.Equal(JTokenType.None, Edit(S(ConfigControl.Json), new JArray("a")).ListElementType);
            Assert.Equal(JTokenType.None, Edit(S(ConfigControl.Text), new JValue("a")).ListElementType);
            Assert.Equal(JTokenType.None, Edit(S(ConfigControl.Number), new JValue(1L)).ListElementType);
            Assert.Equal(JTokenType.None, Edit(S(ConfigControl.Switch), new JValue(true)).ListElementType);
        }

        [Fact]
        public void TextOf_ListControl()
        {
            Assert.Equal("a, b", ConfigSettingEdit.TextOf(new JArray("a", "b"), ConfigControl.List));
            Assert.Equal("1, 2.5", ConfigSettingEdit.TextOf(new JArray(1, 2.5), ConfigControl.List));
            Assert.Equal("", ConfigSettingEdit.TextOf(new JArray(), ConfigControl.List));
            Assert.Equal("", ConfigSettingEdit.TextOf(null, ConfigControl.List));
            // the same list in a JSON field is JSON
            Assert.Equal("[\"a\",\"b\"]", ConfigSettingEdit.TextOf(new JArray("a", "b"), ConfigControl.Json));
        }

        // ---------------------------------------------------------------- the setting's own check

        private static ConfigDisplaySetting Checked(ConfigControl control, ConfigValueCheck check, double? max = null)
        {
            return new ConfigDisplaySetting { Title = "Setting", Control = control, Max = max, Check = check };
        }

        [Fact]
        public void Check_GetsTheTypedValue_AndGivesTheOneToWrite()
        {
            JToken seen = null;
            ConfigDisplaySetting setting = Checked(ConfigControl.Number, (JToken value, out JToken accepted, out string error) =>
            {
                seen = value;
                accepted = new JValue((long)value + 1);
                error = null;
                return true;
            });
            ConfigSettingEdit edit = Edit(setting, new JValue(5L));
            edit.Text = " 7 ";

            Assert.Equal(8L, (long)Got(edit, new JValue(5L)));
            Assert.Equal(JTokenType.Integer, seen.Type);
            Assert.Equal(7L, (long)seen);
        }

        [Fact]
        public void Check_Refuses_WithItsOwnError()
        {
            ConfigDisplaySetting setting = Checked(ConfigControl.Switch, (JToken value, out JToken accepted, out string error) =>
            {
                accepted = null;
                error = "not today";
                return false;
            });

            Assert.Equal("not today", Refused(Edit(setting, new JValue(true)), new JValue(true)));
        }

        [Fact]
        public void Check_IsNotAskedAboutAValueTheControlRefuses()
        {
            ConfigDisplaySetting setting = Checked(ConfigControl.Number,
                (JToken value, out JToken accepted, out string error) => throw new System.InvalidOperationException("asked"), max: 10);
            ConfigSettingEdit edit = Edit(setting, new JValue(5L));

            edit.Text = "11";
            Assert.Equal("must be at most 10", Refused(edit, new JValue(5L)));
            edit.Text = "x";
            Assert.Contains("not a number", Refused(edit, new JValue(5L)));
        }
    }
}
