using System.Globalization;
using System.Numerics;
using BetterMods.Config;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    public class ConfigValueRulesTests
    {
        // ---------------------------------------------------------------- TryParseNumber

        [Theory]
        [InlineData("3.5", 3.5)]
        [InlineData(" 2.5 ", 2.5)]
        [InlineData("-7", -7.0)]
        [InlineData("1e3", 1000.0)]
        [InlineData("1E-2", 0.01)]
        [InlineData(".5", 0.5)]
        public void TryParseNumber_Accepts(string text, double expected)
        {
            Assert.True(ConfigValueRules.TryParseNumber(text, out double value));
            Assert.Equal(expected, value);
        }

        [Theory]
        [InlineData("3,5")]
        [InlineData("1,000")]
        [InlineData("NaN")]
        [InlineData("Infinity")]
        [InlineData("-Infinity")]
        [InlineData("∞")] // the infinity sign
        [InlineData("1e999")]
        [InlineData("-1e999")]
        [InlineData("abc")]
        [InlineData("0x10")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void TryParseNumber_Refuses(string text)
        {
            Assert.False(ConfigValueRules.TryParseNumber(text, out double value));
            Assert.Equal(0, value);
        }

        [Fact]
        public void TryParseNumber_IgnoresTheCurrentCulture()
        {
            CultureInfo saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Assert.False(ConfigValueRules.TryParseNumber("3,5", out _));
                Assert.True(ConfigValueRules.TryParseNumber("3.5", out double value));
                Assert.Equal(3.5, value);
                Assert.Equal("2.5", ConfigValueRules.Format(2.5));
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }

        // ---------------------------------------------------------------- range

        [Theory]
        [InlineData(5.0, 7.0, null, 7.0)]
        [InlineData(9.0, 7.0, null, 9.0)]
        [InlineData(5.0, null, 3.0, 3.0)]
        [InlineData(1.0, null, 3.0, 1.0)]
        [InlineData(5.0, null, null, 5.0)]
        [InlineData(-5.0, 0.0, 10.0, 0.0)]
        [InlineData(15.0, 0.0, 10.0, 10.0)]
        public void Clamp(double value, double? min, double? max, double expected)
        {
            Assert.Equal(expected, ConfigValueRules.Clamp(value, min, max));
        }

        [Theory]
        [InlineData(5.0, 7.0, null, false)]
        [InlineData(7.0, 7.0, null, true)]
        [InlineData(5.0, null, 3.0, false)]
        [InlineData(3.0, null, 3.0, true)]
        [InlineData(-1e300, null, 3.0, true)]
        [InlineData(1e300, 1.0, null, true)]
        [InlineData(5.0, null, null, true)]
        public void IsInRange(double value, double? min, double? max, bool expected)
        {
            Assert.Equal(expected, ConfigValueRules.IsInRange(value, min, max));
        }

        [Fact]
        public void RangeText()
        {
            Assert.Equal("must be between 1 and 10.5", ConfigValueRules.RangeText(1, 10.5));
            Assert.Equal("must be at least 1", ConfigValueRules.RangeText(1, null));
            Assert.Equal("must be at most 10", ConfigValueRules.RangeText(null, 10));
            Assert.Equal("", ConfigValueRules.RangeText(null, null));
        }

        // ---------------------------------------------------------------- SnapToStep

        [Fact]
        public void SnapToStep_RemovesFloatingPointNoise()
        {
            Assert.Equal(0.3, ConfigValueRules.SnapToStep(0.29, 0, 1, 0.1));
            Assert.Equal(0.7, ConfigValueRules.SnapToStep(0.71, 0, 1, 0.1));
            Assert.Equal(1.1, ConfigValueRules.SnapToStep(1.12, null, null, 0.1));
        }

        [Fact]
        public void SnapToStep_CountsFromMin()
        {
            // steps of 2 from 1: 1, 3, 5, 7 ...
            Assert.Equal(5.0, ConfigValueRules.SnapToStep(4, 1, 100, 2));   // 1.5 steps rounds away from zero
            Assert.Equal(3.0, ConfigValueRules.SnapToStep(3.9, 1, 100, 2));
            Assert.Equal(1.0, ConfigValueRules.SnapToStep(1.4, 1, 100, 2));
            // without a min the origin is 0
            Assert.Equal(5.0, ConfigValueRules.SnapToStep(7, null, null, 5));
            Assert.Equal(-5.0, ConfigValueRules.SnapToStep(-7, null, null, 5));
        }

        [Fact]
        public void SnapToStep_Clamps()
        {
            Assert.Equal(10.0, ConfigValueRules.SnapToStep(100, 0, 10, 3));
            Assert.Equal(0.0, ConfigValueRules.SnapToStep(-100, 0, 10, 3));
        }

        [Theory]
        [InlineData(null)]
        [InlineData(0.0)]
        [InlineData(-1.0)]
        public void SnapToStep_NoUsableStep_OnlyClamps(double? step)
        {
            Assert.Equal(3.33, ConfigValueRules.SnapToStep(3.33, 0, 10, step));
            Assert.Equal(10.0, ConfigValueRules.SnapToStep(12.5, 0, 10, step));
        }

        // ---------------------------------------------------------------- TryParseNumberInput

        [Fact]
        public void TryParseNumberInput_ClampVsReject()
        {
            JValue existing = new JValue(3L);

            Assert.True(ConfigValueRules.TryParseNumberInput("12", existing, 0, 10, clamp: true, out JToken clamped, out string error), error);
            Assert.Equal(JTokenType.Integer, clamped.Type);
            Assert.Equal(10L, clamped.Value<long>());

            Assert.False(ConfigValueRules.TryParseNumberInput("12", existing, 0, 10, clamp: false, out JToken refused, out error));
            Assert.Null(refused);
            Assert.Equal("must be between 0 and 10", error);

            Assert.True(ConfigValueRules.TryParseNumberInput("7", existing, 0, 10, clamp: false, out JToken inRange, out error), error);
            Assert.Equal(7L, inRange.Value<long>());
        }

        [Fact]
        public void TryParseNumberInput_IntFieldRefusesAFraction()
        {
            Assert.False(ConfigValueRules.TryParseNumberInput("2.5", new JValue(3L), null, null, clamp: true, out JToken value, out string error));
            Assert.Null(value);
            Assert.Contains("whole number", error);

            Assert.True(ConfigValueRules.TryParseNumberInput("2.0", new JValue(3L), null, null, clamp: true, out value, out error), error);
            Assert.Equal(JTokenType.Integer, value.Type);
        }

        [Fact]
        public void TryParseNumberInput_FloatFieldStaysFloat()
        {
            Assert.True(ConfigValueRules.TryParseNumberInput("2", new JValue(1.5), null, null, clamp: false, out JToken value, out string error), error);
            Assert.Equal(JTokenType.Float, value.Type);
            Assert.Equal(2.0, value.Value<double>());
        }

        [Theory]
        [InlineData("abc")]
        [InlineData("3,5")]
        [InlineData("")]
        public void TryParseNumberInput_NotANumber(string text)
        {
            Assert.False(ConfigValueRules.TryParseNumberInput(text, new JValue(1.5), null, null, clamp: true, out JToken value, out string error));
            Assert.Null(value);
            Assert.Contains("not a number", error);
        }

        [Fact]
        public void TryParseNumberInput_TextFieldIsRefused()
        {
            Assert.False(ConfigValueRules.TryParseNumberInput("5", new JValue("x"), null, null, clamp: true, out _, out string error));
            Assert.False(string.IsNullOrEmpty(error));
        }

        // ---------------------------------------------------------------- TryCoerce

        private static JToken Coerced(JToken existing, JToken input)
        {
            Assert.True(ConfigValueRules.TryCoerce(existing, input, out JToken value, out string error), error);
            Assert.Null(error);
            Assert.NotNull(value);
            return value;
        }

        private static string Refused(JToken existing, JToken input)
        {
            Assert.False(ConfigValueRules.TryCoerce(existing, input, out JToken value, out string error));
            Assert.Null(value);
            Assert.False(string.IsNullOrEmpty(error));
            return error;
        }

        [Theory]
        // existing, input, ok, expected type of the result
        [InlineData("true", "false", true, JTokenType.Boolean)]
        [InlineData("true", "1", false, null)]
        [InlineData("true", "\"true\"", false, null)]
        [InlineData("\"a\"", "\"b\"", true, JTokenType.String)]
        [InlineData("\"a\"", "5", false, null)]
        [InlineData("\"a\"", "null", false, null)]
        [InlineData("[1]", "[2, 3]", true, JTokenType.Array)]
        [InlineData("[1]", "{}", false, null)]
        [InlineData("[1]", "1", false, null)]
        [InlineData("{}", "{\"a\": 1}", true, JTokenType.Object)]
        [InlineData("{}", "[]", false, null)]
        [InlineData("3", "4", true, JTokenType.Integer)]
        [InlineData("3", "4.0", true, JTokenType.Integer)]
        [InlineData("3", "4.5", false, null)]
        [InlineData("3", "\"4\"", false, null)]
        [InlineData("3", "true", false, null)]
        [InlineData("1.5", "2", true, JTokenType.Float)]
        [InlineData("1.5", "2.5", true, JTokenType.Float)]
        [InlineData("1.5", "\"2.5\"", false, null)]
        [InlineData("1.5", "false", false, null)]
        [InlineData("null", "\"x\"", true, JTokenType.String)]
        [InlineData("null", "[1]", true, JTokenType.Array)]
        [InlineData("null", "4.5", true, JTokenType.Float)]
        public void TryCoerce_TypeMatrix(string existingJson, string inputJson, bool ok, JTokenType? resultType)
        {
            JToken existing = JToken.Parse(existingJson);
            JToken input = JToken.Parse(inputJson);

            if (ok)
            {
                JToken value = Coerced(existing, input);
                Assert.Equal(resultType, value.Type);
                Assert.NotSame(input, value);
            }
            else
            {
                Refused(existing, input);
            }
        }

        [Fact]
        public void TryCoerce_NoExistingValue_AcceptsAnything()
        {
            JToken value = Coerced(null, new JValue(true));
            Assert.Equal(JTokenType.Boolean, value.Type);
        }

        [Fact]
        public void TryCoerce_NoInput_IsRefused()
        {
            Assert.Equal("no value", Refused(new JValue(1L), null));
            Refused(null, null);
        }

        [Fact]
        public void TryCoerce_IntegerFromNearlyWholeFloat()
        {
            JToken value = Coerced(new JValue(1L), new JValue(5.0000000001));
            Assert.Equal(JTokenType.Integer, value.Type);
            Assert.Equal(5L, value.Value<long>());

            Refused(new JValue(1L), new JValue(5.001));
        }

        [Fact]
        public void TryCoerce_FloatFromInteger_IsADouble()
        {
            JToken value = Coerced(new JValue(1.5), new JValue(5L));
            Assert.Equal(JTokenType.Float, value.Type);
            Assert.IsType<double>(((JValue)value).Value);
            Assert.Equal("5.0", value.ToString(Newtonsoft.Json.Formatting.None));
        }

        [Fact]
        public void TryCoerce_FloatRefusesNaNAndInfinity()
        {
            Assert.Contains("finite", Refused(new JValue(1.5), new JValue(double.NaN)));
            Refused(new JValue(1.5), new JValue(double.PositiveInfinity));
            Refused(new JValue(1L), new JValue(double.NaN));
            Refused(new JValue(1L), new JValue(double.NegativeInfinity));
        }

        [Fact]
        public void TryCoerce_LongBoundary()
        {
            JValue intField = new JValue(1L);

            // 2^63 does not fit in a long.
            Refused(intField, new JValue(9.2233720368547758E18));
            Refused(intField, new JValue(1e19));
            Refused(intField, new JValue(-1e19));

            // -2^63 does.
            JToken min = Coerced(intField, new JValue(-9.2233720368547758E18));
            Assert.Equal(long.MinValue, min.Value<long>());

            // The largest double below 2^63.
            JToken big = Coerced(intField, new JValue(9.2233720368547748E18));
            Assert.Equal(9223372036854774784L, big.Value<long>());

            // An integer input passes straight through.
            Assert.Equal(long.MaxValue, Coerced(intField, new JValue(long.MaxValue)).Value<long>());
        }

        [Fact]
        public void TryCoerce_BigInteger()
        {
            BigInteger huge = BigInteger.Pow(2, 70);
            JValue hugeValue = new JValue(huge);
            Assert.Equal(JTokenType.Integer, hugeValue.Type);

            // Integer to integer keeps the BigInteger.
            JToken kept = Coerced(new JValue(1L), hugeValue);
            Assert.Equal(huge, (BigInteger)((JValue)kept).Value);

            // Into a float field it becomes a double.
            JToken asFloat = Coerced(new JValue(1.5), hugeValue);
            Assert.Equal(JTokenType.Float, asFloat.Type);
            Assert.Equal((double)huge, asFloat.Value<double>());

            // A BigInteger already in the file is an integer field.
            JObject root = JObject.Parse("{\"x\": 99999999999999999999}");
            Assert.IsType<BigInteger>(((JValue)root["x"]).Value);
            Assert.Equal(1L, Coerced(root["x"], new JValue(1.0)).Value<long>());
        }

        // ---------------------------------------------------------------- TryParseJsonText

        [Fact]
        public void TryParseJsonText_ChecksTheExpectedType()
        {
            Assert.True(ConfigValueRules.TryParseJsonText("[1, 2]", JTokenType.Array, out JToken list, out string error), error);
            Assert.IsType<JArray>(list);

            Assert.True(ConfigValueRules.TryParseJsonText("{\"a\": 1}", JTokenType.Object, out JToken obj, out error), error);
            Assert.IsType<JObject>(obj);

            Assert.False(ConfigValueRules.TryParseJsonText("{}", JTokenType.Array, out JToken wrong, out error));
            Assert.Null(wrong);
            Assert.Equal("must be a list, not an object", error);

            Assert.False(ConfigValueRules.TryParseJsonText("[]", JTokenType.Object, out _, out error));
            Assert.Equal("must be an object, not a list", error);

            Assert.True(ConfigValueRules.TryParseJsonText("5", JTokenType.None, out JToken any, out error), error);
            Assert.Equal(5L, any.Value<long>());
        }

        [Fact]
        public void TryParseJsonText_KeepsListComments_AndRefusesBadText()
        {
            Assert.True(ConfigValueRules.TryParseJsonText("[1, /* c */ 2]", JTokenType.Array, out JToken list, out string error), error);
            Assert.Contains(list, t => t.Type == JTokenType.Comment);

            Assert.False(ConfigValueRules.TryParseJsonText("[1, 2", JTokenType.Array, out JToken bad, out error));
            Assert.Null(bad);
            Assert.False(string.IsNullOrEmpty(error));

            Assert.False(ConfigValueRules.TryParseJsonText("[1] [2]", JTokenType.Array, out _, out error));
            Assert.False(ConfigValueRules.TryParseJsonText("", JTokenType.None, out _, out error));
        }

        // ---------------------------------------------------------------- ValuesEqual / IndexOfValue

        [Fact]
        public void ValuesEqual()
        {
            Assert.True(ConfigValueRules.ValuesEqual(new JValue(1L), new JValue(1.0)));
            Assert.True(ConfigValueRules.ValuesEqual(new JValue(1.0), new JValue(1L)));
            Assert.True(ConfigValueRules.ValuesEqual(new JValue(1L), new JValue(1)));
            Assert.False(ConfigValueRules.ValuesEqual(new JValue(1L), new JValue(2L)));
            Assert.False(ConfigValueRules.ValuesEqual(new JValue(1L), new JValue(1.5)));
            Assert.False(ConfigValueRules.ValuesEqual(new JValue("1"), new JValue(1L)));
            Assert.True(ConfigValueRules.ValuesEqual(new JValue("a"), new JValue("a")));
            Assert.False(ConfigValueRules.ValuesEqual(new JValue("a"), new JValue("A")));
            Assert.True(ConfigValueRules.ValuesEqual(JToken.Parse("[1, {\"a\": true}]"), JToken.Parse("[1, {\"a\": true}]")));
            Assert.True(ConfigValueRules.ValuesEqual(null, null));
            Assert.False(ConfigValueRules.ValuesEqual(null, new JValue(1L)));
            Assert.False(ConfigValueRules.ValuesEqual(new JValue(1L), null));
        }

        [Fact]
        public void ValuesEqual_BigInteger()
        {
            BigInteger huge = BigInteger.Pow(2, 70);
            Assert.True(ConfigValueRules.ValuesEqual(new JValue(huge), new JValue(BigInteger.Pow(2, 70))));
            Assert.False(ConfigValueRules.ValuesEqual(new JValue(huge), new JValue(huge + 1)));
            Assert.True(ConfigValueRules.ValuesEqual(new JValue(new BigInteger(5)), new JValue(5L)));
            Assert.True(ConfigValueRules.ValuesEqual(new JValue(huge), new JValue((double)huge)));

            JObject root = JObject.Parse("{\"x\": 99999999999999999999, \"y\": 99999999999999999999}");
            Assert.True(ConfigValueRules.ValuesEqual(root["x"], root["y"]));
        }

        [Fact]
        public void IndexOfValue()
        {
            JToken[] candidates = { new JValue("a"), new JValue(1.0), new JValue(true), new JValue(1L) };
            Assert.Equal(1, ConfigValueRules.IndexOfValue(candidates, new JValue(1L)));
            Assert.Equal(2, ConfigValueRules.IndexOfValue(candidates, new JValue(true)));
            Assert.Equal(-1, ConfigValueRules.IndexOfValue(candidates, new JValue("b")));
            Assert.Equal(-1, ConfigValueRules.IndexOfValue(candidates, null));
            Assert.Equal(-1, ConfigValueRules.IndexOfValue(null, new JValue(1L)));
        }
    
        // ---------------------------------------------------------------- negative zero (probe)

        private static bool IsPositiveZero(double value) => System.BitConverter.DoubleToInt64Bits(value) == 0;

        [Fact]
        public void Format_NegativeZero_IsPlainZero()
        {
            Assert.Equal("0", ConfigValueRules.Format(-0.0));
        }

        [Fact]
        public void RangeText_NegativeZeroBound_IsPlainZero()
        {
            Assert.Equal("must be between 0 and 10", ConfigValueRules.RangeText(-0.0, 10));
            Assert.Equal("must be at least 0", ConfigValueRules.RangeText(-0.0, null));
            Assert.Equal("must be at most 0", ConfigValueRules.RangeText(null, -0.0));
        }

        [Fact]
        public void SnapToStep_TinyNegativeSnappedToZero_IsPositiveZero()
        {
            // origin -0.9, step 0.3: Round(0.9 / 0.3) = 3 steps, -0.9 + 3 * 0.3 = -1.1102230246251565E-16,
            // then Math.Round(-1.11e-16, 10) = -0.0.
            double snapped = ConfigValueRules.SnapToStep(0, -0.9, 0.9, 0.3);

            Assert.Equal(0.0, snapped);
            Assert.True(IsPositiveZero(snapped), "SnapToStep(0, -0.9, 0.9, 0.3) returned negative zero");
            Assert.Equal("0", ConfigValueRules.Format(snapped));
        }

        [Fact]
        public void SnapToStep_FineStepTinyNegative_IsPositiveZero()
        {
            // origin -0.9, step 0.03: 30 steps, same -1.11e-16 residue.
            double snapped = ConfigValueRules.SnapToStep(0.001, -0.9, 0.9, 0.03);

            Assert.True(IsPositiveZero(snapped), "SnapToStep(0.001, -0.9, 0.9, 0.03) returned negative zero");
            Assert.Equal("0", ConfigValueRules.Format(snapped));
        }

        [Theory]
        [InlineData(-0.4, 1.0)]
        [InlineData(-0.04, 0.1)]
        [InlineData(-1e-12, 1.0)]
        public void SnapToStep_NegativeSnappedToZeroFromOrigin_IsPositiveZero(double value, double step)
        {
            double snapped = ConfigValueRules.SnapToStep(value, null, null, step);

            Assert.True(IsPositiveZero(snapped), $"SnapToStep({value}, null, null, {step}) returned negative zero");
            Assert.Equal("0", ConfigValueRules.Format(snapped));
        }

        [Fact]
        public void SnapToStep_NegativeZeroWithoutStep_IsPositiveZero()
        {
            double snapped = ConfigValueRules.SnapToStep(-0.0, -5, 5, null);

            Assert.True(IsPositiveZero(snapped), "SnapToStep(-0.0, -5, 5, null) returned negative zero");
            Assert.Equal("0", ConfigValueRules.Format(snapped));
        }

        // ---------------------------------------------------------------- negative zero (normalised)

        private static void AssertSnapNonNegativeZero(double value, double? min, double? max, double? step)
        {
            double snapped = ConfigValueRules.SnapToStep(value, min, max, step);
            string input = $"SnapToStep({value.ToString("R", CultureInfo.InvariantCulture)}, {min?.ToString("R", CultureInfo.InvariantCulture) ?? "null"}, {max?.ToString("R", CultureInfo.InvariantCulture) ?? "null"}, {step?.ToString("R", CultureInfo.InvariantCulture) ?? "null"})";

            Assert.True(snapped == 0.0, input + " returned " + snapped.ToString("R", CultureInfo.InvariantCulture));
            Assert.False(double.IsNegative(snapped), input + " returned negative zero");
        }

        [Fact]
        public void SnapToStep_NegativeZeroInputs_ReturnNonNegativeZero()
        {
            // Facts, not InlineData, so the -0.0 literals reach the method with their sign bit intact.
            AssertSnapNonNegativeZero(-0.0, null, null, null);
            AssertSnapNonNegativeZero(-0.0, null, null, 1.0);
            AssertSnapNonNegativeZero(-0.04, null, null, 0.1);
            AssertSnapNonNegativeZero(-1.0, -0.0, 5, null); // clamped up to the -0.0 minimum
        }

        [Fact]
        public void TryParseNumberInput_MinusZeroIntoFloatField_StoresPositiveZero()
        {
            Assert.True(ConfigValueRules.TryParseNumberInput("-0", new JValue(1.5), null, null, clamp: false, out JToken value, out string error), error);

            Assert.Equal(JTokenType.Float, value.Type);
            double stored = value.Value<double>();
            Assert.Equal(0.0, stored);
            Assert.False(double.IsNegative(stored), "TryParseNumberInput(\"-0\", 1.5) stored negative zero");
            string json = value.ToString(Newtonsoft.Json.Formatting.None);
            Assert.DoesNotContain("-", json);
        }

        [Fact]
        public void TryParseNumberInput_MinusZeroIntoIntegerField_GivesZero()
        {
            Assert.True(ConfigValueRules.TryParseNumberInput("-0", new JValue(3L), null, null, clamp: false, out JToken value, out string error), error);

            Assert.Equal(JTokenType.Integer, value.Type);
            Assert.Equal(0L, value.Value<long>());
            Assert.Equal("0", value.ToString(Newtonsoft.Json.Formatting.None));
        }

        [Fact]
        public void Format_And_RangeText_NegativeZero_ShowPlainZero()
        {
            Assert.Equal("0", ConfigValueRules.Format(-0.0));
            Assert.Equal("must be between 0 and 5", ConfigValueRules.RangeText(-0.0, 5));
        }
}
}
