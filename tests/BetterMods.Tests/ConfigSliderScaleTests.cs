using System;
using System.Collections.Generic;
using System.Globalization;
using BetterMods.Config;
using Xunit;

namespace BetterMods.Tests
{
    public class ConfigSliderScaleTests
    {
        private static ConfigSliderScale Ok(double? min, double? max, double? step = null, bool integerField = false)
        {
            Assert.True(ConfigSliderScale.TryCreate(min, max, step, integerField, out ConfigSliderScale scale));
            Assert.NotNull(scale);
            return scale;
        }

        private static void Fails(double? min, double? max, double? step = null, bool integerField = false)
        {
            Assert.False(ConfigSliderScale.TryCreate(min, max, step, integerField, out ConfigSliderScale scale));
            Assert.Null(scale);
        }

        private static List<double> AllValues(ConfigSliderScale scale)
        {
            var values = new List<double>();
            for (int i = 0; i <= scale.Positions; i++) values.Add(scale.ValueAt(i));
            return values;
        }

        // ---------------------------------------------------------------- TryCreate: no usable range

        [Fact]
        public void TryCreate_FailsWithoutBothBounds()
        {
            Fails(null, 10);
            Fails(0, null);
            Fails(null, null);
            Fails(null, 10, integerField: true);
        }

        [Theory]
        [InlineData(double.NaN, 10.0)]
        [InlineData(0.0, double.NaN)]
        [InlineData(double.NegativeInfinity, 10.0)]
        [InlineData(0.0, double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity, double.PositiveInfinity)]
        public void TryCreate_FailsForNonFiniteBounds(double min, double max)
        {
            Fails(min, max);
            Fails(min, max, integerField: true);
        }

        [Theory]
        [InlineData(5.0, 5.0)]
        [InlineData(10.0, 0.0)]
        [InlineData(-1.0, -2.0)]
        public void TryCreate_FailsWhenMaxIsNotAboveMin(double min, double max)
        {
            Fails(min, max);
            Fails(min, max, integerField: true);
        }

        [Theory]
        [InlineData(0.2, 0.8)]   // no whole number at all
        [InlineData(0.5, 1.5)]   // just one (1)
        [InlineData(-0.9, -0.1)]
        public void TryCreate_FailsForAnIntegerFieldWithoutTwoWholeNumbers(double min, double max)
        {
            Fails(min, max, integerField: true);
            // the same range is fine for a decimal field
            Ok(min, max);
        }

        // ---------------------------------------------------------------- TryCreate: step

        [Fact]
        public void TryCreate_DefaultStep_IsOneForAnIntegerField()
        {
            ConfigSliderScale scale = Ok(0, 10, integerField: true);
            Assert.Equal(1.0, scale.Step);
            Assert.Equal(10, scale.Positions);
            Assert.True(scale.IntegerField);
        }

        [Fact]
        public void TryCreate_DefaultStep_IsAHundredthOfTheRangeOtherwise()
        {
            ConfigSliderScale scale = Ok(0, 50);
            Assert.Equal(0.5, scale.Step);
            Assert.Equal(100, scale.Positions);
            Assert.False(scale.IntegerField);

            Assert.Equal(1.0, ConfigSliderScale.DefaultStep(0, 10, integerField: true));
            Assert.Equal(0.5, ConfigSliderScale.DefaultStep(0, 50, integerField: false));
            Assert.Equal(0.2, ConfigSliderScale.DefaultStep(-10, 10, integerField: false));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(-1.0)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void TryCreate_IgnoresAnUnusableStep(double step)
        {
            ConfigSliderScale decimalScale = Ok(0, 50, step);
            Assert.Equal(0.5, decimalScale.Step);
            Assert.Equal(100, decimalScale.Positions);

            ConfigSliderScale integerScale = Ok(0, 10, step, integerField: true);
            Assert.Equal(1.0, integerScale.Step);
            Assert.Equal(10, integerScale.Positions);
        }

        [Fact]
        public void TryCreate_UsesTheDeclaredStep()
        {
            ConfigSliderScale scale = Ok(0, 1, 0.25);
            Assert.Equal(0.25, scale.Step);
            Assert.Equal(4, scale.Positions);
        }

        [Theory]
        [InlineData(0.5, 1.0, 10)]
        [InlineData(0.4, 1.0, 10)]   // at least 1
        [InlineData(1.0, 1.0, 10)]
        [InlineData(2.6, 3.0, 4)]    // 0, 3, 6, 9, 10
        [InlineData(2.4, 2.0, 5)]
        [InlineData(2.5, 3.0, 4)]    // halfway rounds away from zero
        public void TryCreate_RoundsAnIntegerFieldsStepToAWholeNumber(double step, double expectedStep, int expectedPositions)
        {
            ConfigSliderScale scale = Ok(0, 10, step, integerField: true);
            Assert.Equal(expectedStep, scale.Step);
            Assert.Equal(expectedPositions, scale.Positions);
        }

        [Fact]
        public void TryCreate_KeepsAFractionalStepForADecimalField()
        {
            ConfigSliderScale scale = Ok(0, 10, 0.5);
            Assert.Equal(0.5, scale.Step);
            Assert.Equal(20, scale.Positions);
        }

        // ---------------------------------------------------------------- TryCreate: range

        [Fact]
        public void TryCreate_NarrowsAnIntegerFieldsRangeToWholeNumbers()
        {
            ConfigSliderScale scale = Ok(0.5, 10.5, integerField: true);
            Assert.Equal(1.0, scale.Min);
            Assert.Equal(10.0, scale.Max);
            Assert.Equal(9, scale.Positions);
        }

        [Fact]
        public void TryCreate_NarrowsANegativeIntegerRange()
        {
            ConfigSliderScale scale = Ok(-3.7, 2.2, integerField: true);
            Assert.Equal(-3.0, scale.Min);
            Assert.Equal(2.0, scale.Max);
            Assert.Equal(5, scale.Positions);
        }

        [Fact]
        public void TryCreate_KeepsADecimalFieldsRange()
        {
            ConfigSliderScale scale = Ok(0.5, 10.5);
            Assert.Equal(0.5, scale.Min);
            Assert.Equal(10.5, scale.Max);
        }

        [Fact]
        public void TryCreate_CapsAVeryFineDecimalRange()
        {
            ConfigSliderScale scale = Ok(0, 1, 0.000001);
            Assert.Equal(ConfigSliderScale.MaxPositions, scale.Positions);
            Assert.Equal(0.0001, scale.Step, 12);
            Assert.Equal(1.0, scale.ValueAt(scale.Positions));
        }

        [Fact]
        public void TryCreate_CapsAVeryFineIntegerRange()
        {
            ConfigSliderScale scale = Ok(0, 1000000, 1, integerField: true);
            Assert.Equal(ConfigSliderScale.MaxPositions, scale.Positions);
            Assert.Equal(100.0, scale.Step);
        }

        [Fact]
        public void TryCreate_CappedIntegerStepStaysWhole()
        {
            // 20001 / 10000 = 2.0001, rounded up to 3 so every value stays a whole number
            ConfigSliderScale scale = Ok(0, 20001, integerField: true);
            Assert.Equal(3.0, scale.Step);
            Assert.True(scale.Positions <= ConfigSliderScale.MaxPositions);
            Assert.Equal(6667, scale.Positions);
            Assert.Equal(20001.0, scale.ValueAt(scale.Positions));
        }

        [Fact]
        public void TryCreate_AStepLargerThanTheRangeGivesOnePosition()
        {
            ConfigSliderScale scale = Ok(0, 1, 5);
            Assert.Equal(1, scale.Positions);
            Assert.Equal(new List<double> { 0, 1 }, AllValues(scale));
        }

        // ---------------------------------------------------------------- ValueAt

        [Fact]
        public void ValueAt_ClampsOutOfRangePositions()
        {
            ConfigSliderScale scale = Ok(2, 12, 1);
            Assert.Equal(2.0, scale.ValueAt(-1));
            Assert.Equal(2.0, scale.ValueAt(int.MinValue));
            Assert.Equal(12.0, scale.ValueAt(scale.Positions + 1));
            Assert.Equal(12.0, scale.ValueAt(int.MaxValue));
        }

        [Fact]
        public void ValueAt_LastPositionIsExactlyMax()
        {
            ConfigSliderScale scale = Ok(0, 10, 3);
            Assert.Equal(4, scale.Positions);
            Assert.Equal(new List<double> { 0, 3, 6, 9, 10 }, AllValues(scale));

            ConfigSliderScale integerScale = Ok(0, 10, 3, integerField: true);
            Assert.Equal(new List<double> { 0, 3, 6, 9, 10 }, AllValues(integerScale));
        }

        [Fact]
        public void ValueAt_HasNoBinaryNoise()
        {
            ConfigSliderScale scale = Ok(0, 1, 0.1);
            Assert.Equal(10, scale.Positions);
            Assert.Equal(0.3, scale.ValueAt(3));
            Assert.Equal(0.7, scale.ValueAt(7));
            Assert.Equal(new List<double> { 0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 1.0 }, AllValues(scale));
        }

        [Fact]
        public void ValueAt_GivesWholeNumbersForAnIntegerField()
        {
            ConfigSliderScale scale = Ok(0.5, 100.5, 7.3, integerField: true);
            Assert.Equal(1.0, scale.Min);
            Assert.Equal(100.0, scale.Max);
            Assert.Equal(7.0, scale.Step);

            foreach (double value in AllValues(scale))
            {
                Assert.Equal(Math.Floor(value), value);
                Assert.InRange(value, 1.0, 100.0);
            }
        }

        [Fact]
        public void ValueAt_IsIncreasing()
        {
            ConfigSliderScale scale = Ok(-5, 5, 0.3);
            List<double> values = AllValues(scale);
            for (int i = 1; i < values.Count; i++) Assert.True(values[i] > values[i - 1], "position " + i);
        }

        // ---------------------------------------------------------------- PositionOf

        [Fact]
        public void PositionOf_Clamps()
        {
            ConfigSliderScale scale = Ok(0, 10, 2);
            Assert.Equal(0, scale.PositionOf(-1));
            Assert.Equal(0, scale.PositionOf(double.NegativeInfinity));
            Assert.Equal(5, scale.PositionOf(11));
            Assert.Equal(5, scale.PositionOf(double.PositiveInfinity));
        }

        [Fact]
        public void PositionOf_NaNGivesZero()
        {
            Assert.Equal(0, Ok(0, 10, 2).PositionOf(double.NaN));
            Assert.Equal(0, Ok(-10, 10, 2).PositionOf(double.NaN));
        }

        [Theory]
        [InlineData(2.9, 1)]
        [InlineData(3.0, 2)]   // exactly halfway goes up
        [InlineData(3.1, 2)]
        [InlineData(4.0, 2)]
        [InlineData(0.9, 0)]
        [InlineData(1.0, 1)]   // halfway between 0 and 2
        [InlineData(9.0, 5)]   // halfway between 8 and 10
        [InlineData(8.9, 4)]
        public void PositionOf_RoundsToTheNearestPosition(double value, int expected)
        {
            ConfigSliderScale scale = Ok(0, 10, 2);
            Assert.Equal(expected, scale.PositionOf(value));
        }

        [Theory]
        [InlineData(9.0, 3)]
        [InlineData(9.4, 3)]
        [InlineData(9.5, 4)]   // halfway between 9 and 10
        [InlineData(9.6, 4)]
        [InlineData(10.0, 4)]
        [InlineData(7.4, 2)]
        [InlineData(7.5, 3)]
        public void PositionOf_HandlesThePartialLastStep(double value, int expected)
        {
            ConfigSliderScale scale = Ok(0, 10, 3);
            Assert.Equal(expected, scale.PositionOf(value));
        }

        public static IEnumerable<object[]> RoundTripScales()
        {
            yield return new object[] { 0.0, 1.0, 0.1, false };
            yield return new object[] { 0.0, 10.0, 3.0, false };
            yield return new object[] { 0.0, 10.0, 3.0, true };
            yield return new object[] { 0.5, 10.5, 2.6, true };
            yield return new object[] { -5.0, 5.0, 0.25, false };
            yield return new object[] { -5.0, 5.0, 0.3, false };
            yield return new object[] { 0.0, 1.0, 0.000001, false };
            yield return new object[] { 0.0, 20001.0, 1.0, true };
            yield return new object[] { 1.0, 2.0, null, false };
        }

        [Theory]
        [MemberData(nameof(RoundTripScales))]
        public void PositionOf_RoundTripsWithValueAt(double min, double max, double? step, bool integerField)
        {
            ConfigSliderScale scale = Ok(min, max, step, integerField);
            for (int i = 0; i <= scale.Positions; i++)
            {
                Assert.Equal(i, scale.PositionOf(scale.ValueAt(i)));
            }
        }

        // ---------------------------------------------------------------- Format

        [Fact]
        public void Format_UsesTheInvariantCulture()
        {
            CultureInfo saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                ConfigSliderScale scale = Ok(0, 1, 0.1);
                Assert.Equal("0.5", scale.Format(5));
                Assert.Equal("0.3", scale.Format(3));
                Assert.Equal("0", scale.Format(0));
                Assert.Equal("1", scale.Format(10));
                Assert.Equal("1", scale.Format(99));

                ConfigSliderScale integerScale = Ok(-1000, 1000, 500, integerField: true);
                Assert.Equal("-1000", integerScale.Format(0));
                Assert.Equal("1000", integerScale.Format(integerScale.Positions));
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }
    
        // ---------------------------------------------------------------- negative zero

        private static bool IsPositiveZero(double value) => System.BitConverter.DoubleToInt64Bits(value) == 0;

        [Fact]
        public void TryCreate_IntegerFromZero_MinIsPositiveZero()
        {
            // Math.Ceiling(0 - 1e-9) is -0.0.
            ConfigSliderScale scale = Ok(0, 10, null, integerField: true);

            Assert.True(IsPositiveZero(scale.Min));
            Assert.True(IsPositiveZero(scale.ValueAt(0)));
            Assert.Equal("0", scale.Format(0));
            Assert.Equal("must be between 0 and 10", ConfigValueRules.RangeText(scale.Min, scale.Max));
        }

        [Fact]
        public void TryCreate_DeclaredNegativeZeroMin_NonInteger_MinIsPositiveZero()
        {
            ConfigSliderScale scale = Ok(-0.0, 5, null, integerField: false);

            Assert.True(IsPositiveZero(scale.Min));
            Assert.Equal("0", scale.Format(0));
            Assert.Equal("must be between 0 and 5", ConfigValueRules.RangeText(scale.Min, scale.Max));
        }

        [Fact]
        public void TryCreate_DeclaredNegativeZeroMax_MaxIsPositiveZero()
        {
            ConfigSliderScale scale = Ok(-5, -0.0, 1, integerField: false);

            Assert.True(IsPositiveZero(scale.Max));
            Assert.Equal("0", scale.Format(scale.Positions));
            Assert.Equal("must be between -5 and 0", ConfigValueRules.RangeText(scale.Min, scale.Max));
        }

        [Fact]
        public void ValueAt_NonIntegerLandingOnZero_IsPositiveZero()
        {
            ConfigSliderScale scale = Ok(-1, 1, 0.1, integerField: false);

            Assert.True(IsPositiveZero(scale.ValueAt(10)));
            Assert.Equal("0", scale.Format(10));
        }

        [Fact]
        public void ValueAt_TinyNegativeRoundedToZero_IsPositiveZero()
        {
            // -0.9 + 3 * 0.3 = -1.1102230246251565E-16, which Math.Round(.., 10) turns into -0.0.
            ConfigSliderScale scale = Ok(-0.9, 0.9, 0.3, integerField: false);

            Assert.True(IsPositiveZero(scale.ValueAt(3)));
            Assert.Equal("0", scale.Format(3));
        }

        [Fact]
        public void ValueAt_IntegerFieldRoundingNegativeFractionToZero_IsPositiveZero()
        {
            // Every position of an integer scale from a negative bound through zero.
            ConfigSliderScale scale = Ok(-3, 3, 1, integerField: true);

            for (int i = 0; i <= scale.Positions; i++)
            {
                Assert.NotEqual("-0", scale.Format(i));
            }

            Assert.True(IsPositiveZero(scale.ValueAt(3)));
        }
}
}
