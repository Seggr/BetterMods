using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using BetterMods.Localization;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>
    /// What the editor accepts as a new value, and in what JSON type it is stored.
    /// <para>
    /// Pure and total. The rule that matters most is <see cref="TryCoerce"/>: an edit keeps the JSON
    /// type already in the file. The mod deserialises into a typed field, so a whole number written
    /// as <c>5.0</c> into an <c>int</c> field, or a number written as text, can make the mod's own
    /// config load fail - an int stays an int, a float stays a float, text stays text.
    /// </para>
    /// </summary>
    public static class ConfigValueRules
    {
        /// <summary>How far from a whole number a double may be and still be written to an integer field.</summary>
        public const double WholeNumberTolerance = 1e-9;

        /// <summary>
        /// Parses number input with the invariant culture (a dot is the decimal separator whatever
        /// the player's locale; thousands separators are refused). Rejects NaN and infinities.
        /// </summary>
        public static bool TryParseNumber(string text, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;

            if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)) return false;
            if (double.IsNaN(parsed) || double.IsInfinity(parsed)) return false;

            value = parsed;
            return true;
        }

        public static bool IsInRange(double value, double? min, double? max)
        {
            if (min.HasValue && value < min.Value) return false;
            if (max.HasValue && value > max.Value) return false;
            return true;
        }

        public static double Clamp(double value, double? min, double? max)
        {
            if (min.HasValue && value < min.Value) value = min.Value;
            if (max.HasValue && value > max.Value) value = max.Value;
            return value;
        }

        /// <summary>
        /// Rounds <paramref name="value"/> to the nearest multiple of <paramref name="step"/> counted
        /// from <paramref name="min"/> (or from 0 without one), then clamps. No step, or a step that
        /// is not positive, only clamps. For sliders; typed input is not snapped.
        /// </summary>
        public static double SnapToStep(double value, double? min, double? max, double? step)
        {
            if (step.HasValue && step.Value > 0)
            {
                double origin = min ?? 0;
                double steps = Math.Round((value - origin) / step.Value, MidpointRounding.AwayFromZero);
                value = origin + steps * step.Value;

                // Kill the binary noise a multiply leaves (0.1 * 3 = 0.30000000000000004).
                value = Math.Round(value, 10);
            }

            return NoNegativeZero(Clamp(value, min, max));
        }

        /// <summary>
        /// Turns number input into the value to store under <paramref name="existing"/>: parsed with
        /// the invariant culture, range-checked (clamped when <paramref name="clamp"/>, otherwise
        /// refused), then given the existing value's JSON type. Integer fields refuse a fractional
        /// number rather than round it silently.
        /// </summary>
        public static bool TryParseNumberInput(string text, JToken existing, double? min, double? max, bool clamp, out JToken value, out string error)
        {
            value = null;
            error = null;

            if (!TryParseNumber(text, out double number))
            {
                error = Tr.T("not a number (use a dot for decimals)");
                return false;
            }

            if (!IsInRange(number, min, max))
            {
                if (!clamp)
                {
                    error = RangeText(min, max);
                    return false;
                }

                number = Clamp(number, min, max);
            }

            return TryCoerce(existing, new JValue(NoNegativeZero(number)), out value, out error);
        }

        /// <summary>
        /// Gives <paramref name="input"/> the JSON type of <paramref name="existing"/>. Rules:
        /// no existing value or a JSON null accepts anything; booleans, strings, arrays and objects
        /// need the same type; an integer accepts an integer, or a float within
        /// <see cref="WholeNumberTolerance"/> of a whole number that fits in a long; a float accepts
        /// any finite integer or float and is stored as a double. The result is always a new token.
        /// </summary>
        public static bool TryCoerce(JToken existing, JToken input, out JToken value, out string error)
        {
            value = null;
            error = null;

            if (input == null)
            {
                error = Tr.T("no value");
                return false;
            }

            JTokenType target = existing?.Type ?? JTokenType.Null;
            if (target == JTokenType.Null || target == JTokenType.Undefined || target == JTokenType.None)
            {
                value = input.DeepClone();
                return true;
            }

            switch (target)
            {
                case JTokenType.Boolean:
                case JTokenType.String:
                case JTokenType.Array:
                case JTokenType.Object:
                    if (input.Type == target)
                    {
                        value = input.DeepClone();
                        return true;
                    }

                    break;

                case JTokenType.Integer:
                    if (input.Type == JTokenType.Integer)
                    {
                        value = input.DeepClone();
                        return true;
                    }

                    if (input.Type == JTokenType.Float)
                    {
                        double d = input.Value<double>();
                        double rounded = Math.Round(d);
                        // 2^63 is the first double past long.MaxValue; a cast at or beyond it overflows.
                        if (Math.Abs(d - rounded) <= WholeNumberTolerance && rounded >= -9.2233720368547758E18 && rounded < 9.2233720368547758E18)
                        {
                            value = new JValue((long)rounded);
                            return true;
                        }

                        error = Tr.T("must be a whole number");
                        return false;
                    }

                    break;

                case JTokenType.Float:
                    if (input.Type == JTokenType.Integer || input.Type == JTokenType.Float)
                    {
                        double d = ToDouble(input);
                        if (double.IsNaN(d) || double.IsInfinity(d))
                        {
                            error = Tr.T("not a finite number");
                            return false;
                        }

                        value = new JValue(d);
                        return true;
                    }

                    break;
            }

            // tr: {0} is the kind of value needed and {1} the kind given: "a list", "text", "true/false"...
            error = Tr.T("must be {0}, not {1}", ConfigJson.Describe(target), ConfigJson.Describe(input.Type));
            return false;
        }

        /// <summary>
        /// Validates raw JSON text for a list/object field before it is saved. Comments are kept
        /// where the tree can hold them (between list items). <paramref name="expected"/> is
        /// <c>Array</c> or <c>Object</c> to require that type, or <c>None</c> to accept any value.
        /// </summary>
        public static bool TryParseJsonText(string text, JTokenType expected, out JToken value, out string error)
        {
            value = null;
            if (!ConfigJson.TryRead(text, keepComments: true, out JToken token, out _, out _, out error)) return false;

            if (expected != JTokenType.None && token.Type != expected)
            {
                error = Tr.T("must be {0}, not {1}", ConfigJson.Describe(expected), ConfigJson.Describe(token.Type));
                return false;
            }

            value = token;
            return true;
        }

        /// <summary>
        /// JSON equality that treats numbers by value, so an option declared as <c>1</c> matches a
        /// file value <c>1.0</c> (Newtonsoft's <c>DeepEquals</c> says they differ).
        /// </summary>
        public static bool ValuesEqual(JToken a, JToken b)
        {
            if (a == null || b == null) return a == null && b == null;

            if (IsNumber(a) && IsNumber(b))
            {
                if (a.Type == JTokenType.Integer && b.Type == JTokenType.Integer) return ToBigInteger(a) == ToBigInteger(b);
                return ToDouble(a).Equals(ToDouble(b));
            }

            return JToken.DeepEquals(a, b);
        }

        /// <summary>The index of the first candidate equal to <paramref name="current"/> (<see cref="ValuesEqual"/>), or -1.</summary>
        public static int IndexOfValue(IEnumerable<JToken> candidates, JToken current)
        {
            if (candidates == null || current == null) return -1;

            int i = 0;
            foreach (JToken candidate in candidates)
            {
                if (ValuesEqual(candidate, current)) return i;
                i++;
            }

            return -1;
        }

        /// <summary>"must be between 1 and 10" / "must be at least 1" / "must be at most 10".</summary>
        public static string RangeText(double? min, double? max)
        {
            if (min.HasValue && max.HasValue) return Tr.T("must be between {0} and {1}", Format(min.Value), Format(max.Value));
            if (min.HasValue) return Tr.T("must be at least {0}", Format(min.Value));
            if (max.HasValue) return Tr.T("must be at most {0}", Format(max.Value));
            return "";
        }

        /// <summary>A number as the invariant culture writes it, shortest round-trip form.</summary>
        public static string Format(double value) => NoNegativeZero(value).ToString("R", CultureInfo.InvariantCulture);

        /// <summary>-0.0 becomes +0.0 (IEEE: -0 + +0 = +0) so it never shows or saves as "-0"; every other value is unchanged.</summary>
        private static double NoNegativeZero(double value) => value + 0.0;

        private static bool IsNumber(JToken token) => token.Type == JTokenType.Integer || token.Type == JTokenType.Float;

        private static double ToDouble(JToken token)
        {
            object raw = (token as JValue)?.Value;
            switch (raw)
            {
                case BigInteger big: return (double)big;
                case decimal dec: return (double)dec;
                case null: return double.NaN;
                default: return Convert.ToDouble(raw, CultureInfo.InvariantCulture);
            }
        }

        private static BigInteger ToBigInteger(JToken token)
        {
            object raw = (token as JValue)?.Value;
            switch (raw)
            {
                case BigInteger big: return big;
                case ulong u: return new BigInteger(u);
                default: return new BigInteger(Convert.ToInt64(raw, CultureInfo.InvariantCulture));
            }
        }
    }
}
