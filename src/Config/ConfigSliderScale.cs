using System;

namespace BetterMods.Config
{
    /// <summary>
    /// Maps a setting's number range onto the vanilla slider, which only knows integers
    /// (<c>GuiElementSlider.SetValues(int current, int min, int max, int step)</c>). The slider runs
    /// over positions <c>0 .. Positions</c> in steps of one; position <c>i</c> stands for
    /// <c>Min + i * Step</c>, and the last position is always exactly <see cref="Max"/> even when the
    /// range is not a whole number of steps.
    /// <para>
    /// Pure and total. The step is the declared one when it is positive and finite, otherwise 1 for an
    /// integer field and <c>(max - min) / 100</c> for any other number. An integer field only ever
    /// produces whole numbers: its range is narrowed to the whole numbers inside it and its step is
    /// rounded to a whole number of at least 1. A range so fine that it would need more than
    /// <see cref="MaxPositions"/> positions gets a coarser step instead.
    /// </para>
    /// </summary>
    public sealed class ConfigSliderScale
    {
        /// <summary>Most positions a slider gets; finer ranges are given a larger step.</summary>
        public const int MaxPositions = 10000;

        /// <summary>Slack for "is this a whole number of steps / a whole number" checks.</summary>
        private const double Tolerance = 1e-9;

        private ConfigSliderScale(double min, double max, double step, int positions, bool integerField)
        {
            Min = min;
            Max = max;
            Step = step;
            Positions = positions;
            IntegerField = integerField;
        }

        /// <summary>The value at position 0.</summary>
        public double Min { get; }

        /// <summary>The value at the last position, <see cref="Positions"/>.</summary>
        public double Max { get; }

        /// <summary>The distance between two neighbouring positions (the last one may be shorter).</summary>
        public double Step { get; }

        /// <summary>The highest slider position; the slider runs <c>0 .. Positions</c>, at least 1.</summary>
        public int Positions { get; }

        /// <summary>True when every value is a whole number (the setting is an integer in the file).</summary>
        public bool IntegerField { get; }

        /// <summary>The step used when none (or an unusable one) is declared.</summary>
        public static double DefaultStep(double min, double max, bool integerField)
        {
            return integerField ? 1.0 : (max - min) / 100.0;
        }

        /// <summary>
        /// Builds the mapping. False (and null) when there is no usable range: either bound missing or
        /// not finite, <paramref name="max"/> not above <paramref name="min"/>, or - for an integer field -
        /// no two whole numbers inside the range. The editor then shows a number box instead.
        /// </summary>
        public static bool TryCreate(double? min, double? max, double? step, bool integerField, out ConfigSliderScale scale)
        {
            scale = null;
            if (!min.HasValue || !max.HasValue) return false;

            double lo = min.Value;
            double hi = max.Value;
            if (!IsFinite(lo) || !IsFinite(hi)) return false;

            if (integerField)
            {
                lo = Math.Ceiling(lo - Tolerance);
                hi = Math.Floor(hi + Tolerance);
            }

            // Ceiling(0 - 1e-9) is -0.0, which the invariant "R" format prints as "-0" (slider label,
            // range error, API min). Adding +0.0 turns a negative zero into +0 and leaves every other
            // value unchanged; also done for a declared -0 bound.
            lo = NoNegativeZero(lo);
            hi = NoNegativeZero(hi);

            if (!(hi > lo)) return false;

            double s = step.HasValue && IsFinite(step.Value) && step.Value > 0 ? step.Value : DefaultStep(lo, hi, integerField);
            if (integerField) s = Math.Max(1.0, Math.Round(s, MidpointRounding.AwayFromZero));

            double count = Math.Ceiling((hi - lo) / s - Tolerance);
            if (count > MaxPositions)
            {
                s = (hi - lo) / MaxPositions;
                if (integerField) s = Math.Ceiling(s);
                count = Math.Ceiling((hi - lo) / s - Tolerance);
            }

            if (!(count >= 1)) count = 1;
            if (count > MaxPositions) count = MaxPositions;

            scale = new ConfigSliderScale(lo, hi, s, (int)count, integerField);
            return true;
        }

        /// <summary>
        /// The value a slider position stands for: <c>Min + position * Step</c>, the last position
        /// exactly <see cref="Max"/>. Out-of-range positions are clamped. Rounded to ten decimals (to
        /// drop the noise a multiply leaves) and, for an integer field, to a whole number.
        /// </summary>
        public double ValueAt(int position)
        {
            if (position <= 0) return Min;
            if (position >= Positions) return Max;

            // Rounding a tiny negative (-1 + 10 * 0.1) or -0.4 gives -0.0: normalised, see TryCreate.
            double value = Math.Round(Min + position * Step, 10);
            if (IntegerField) value = Math.Round(value, MidpointRounding.AwayFromZero);
            return NoNegativeZero(Math.Min(value, Max));
        }

        /// <summary>
        /// The position nearest to <paramref name="value"/>: clamped into the range, then rounded to the
        /// nearest position (a value exactly halfway goes to the higher one). A value past the last
        /// full step rounds to <see cref="Positions"/> when it is nearer to <see cref="Max"/>. NaN gives 0.
        /// </summary>
        public int PositionOf(double value)
        {
            if (double.IsNaN(value) || value <= Min) return 0;
            if (value >= Max) return Positions;

            double steps = (value - Min) / Step;
            int lower = (int)Math.Min(Positions, Math.Floor(steps + Tolerance));
            if (lower >= Positions) return Positions;

            double below = ValueAt(lower);
            double above = ValueAt(lower + 1);
            return value - below < above - value ? lower : lower + 1;
        }

        /// <summary>The value at <paramref name="position"/> as text (invariant culture, shortest form).</summary>
        public string Format(int position)
        {
            return ConfigValueRules.Format(ValueAt(position));
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        /// <summary>-0.0 becomes +0.0 (IEEE: -0 + +0 = +0); every other value is unchanged.</summary>
        private static double NoNegativeZero(double value) => value + 0.0;
    }
}
