using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using BetterMods.Localization;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>
    /// The <see cref="ConfigControl.List"/> control's text: a JSON list of plain values shown as
    /// comma-separated items without brackets or quotes (<c>hudui, openhand, esconfiggui</c>), and
    /// parsed back into a list of the right element type.
    /// <para>
    /// Only a list whose items are all text, all whole numbers, all numbers (whole numbers allowed
    /// among fractions) or all true/false can be shown this way, and only when the text round-trips:
    /// a text item that holds a comma or a line break, is empty, or starts or ends with a space
    /// cannot be told apart from the separators and the trimming, so such a list (and a nested,
    /// mixed, null- or comment-holding one) keeps the raw JSON field.
    /// </para>
    /// <para>Pure.</para>
    /// </summary>
    public static class ConfigListText
    {
        /// <summary>What separates the items in the text.</summary>
        public const char Separator = ',';

        private static readonly char[] LineBreaks = { '\n', '\r' };

        /// <summary>
        /// The element type the list control edits <paramref name="value"/> with:
        /// <see cref="JTokenType.String"/>, <see cref="JTokenType.Integer"/>,
        /// <see cref="JTokenType.Float"/> or <see cref="JTokenType.Boolean"/>. A non-empty list gives
        /// its own items' type (whole numbers among fractions make <c>Float</c>). An empty list has
        /// none, so it takes the type of <paramref name="hint"/> (the declared default) when that is
        /// a non-empty list, else <c>String</c>.
        /// <para>
        /// False (and <c>None</c>) when <paramref name="value"/> is not a list, or not one this text
        /// can represent (see the class remarks), or when <paramref name="hint"/> is given but is not
        /// a list this text can represent - a default that cannot be shown here cannot be reset to here.
        /// </para>
        /// </summary>
        public static bool TryGetElementType(JToken value, JToken hint, out JTokenType elementType)
        {
            elementType = JTokenType.None;
            if (!(value is JArray list)) return false;

            JTokenType hintType = JTokenType.None;
            if (hint != null)
            {
                if (!(hint is JArray hintList) || !TryGetItemsType(hintList, out hintType)) return false;
            }

            if (!TryGetItemsType(list, out JTokenType own)) return false;

            if (own != JTokenType.None) elementType = own;
            else if (hintType != JTokenType.None) elementType = hintType;
            else elementType = JTokenType.String;

            return true;
        }

        /// <summary>
        /// The items of <paramref name="value"/> as one line, joined by <c>", "</c>: text as itself,
        /// whole numbers as written, other numbers in the invariant culture's shortest round-trip
        /// form, booleans as <c>true</c>/<c>false</c>. Empty for null or an empty list. Anything that
        /// is not a list is shown as one line of JSON.
        /// </summary>
        public static string Format(JToken value)
        {
            if (value == null) return "";
            if (!(value is JArray list)) return value.ToString(Newtonsoft.Json.Formatting.None);

            List<string> items = new List<string>(list.Count);
            foreach (JToken item in list)
            {
                items.Add(ItemText(item));
            }

            return string.Join(Separator + " ", items);
        }

        /// <summary>
        /// Parses comma-separated <paramref name="text"/> into a list of <paramref name="elementType"/>
        /// items. Items are trimmed and empty items dropped, so blank text is an empty list. Numbers
        /// use the invariant culture; a whole-number list refuses a fraction, and a number list keeps
        /// an item written without a fraction or exponent as a whole number. Booleans accept
        /// <c>true</c> and <c>false</c> in any case. False with an error naming the first bad item.
        /// </summary>
        public static bool TryParse(string text, JTokenType elementType, out JArray value, out string error)
        {
            value = null;
            error = null;

            if (elementType != JTokenType.String && elementType != JTokenType.Integer
                && elementType != JTokenType.Float && elementType != JTokenType.Boolean)
            {
                error = Tr.T("this list cannot be edited as comma-separated text");
                return false;
            }

            JArray result = new JArray();
            foreach (string raw in (text ?? "").Split(Separator))
            {
                string item = raw.Trim();
                if (item.Length == 0) continue;

                if (!TryParseItem(item, elementType, out JToken token, out error)) return false;
                result.Add(token);
            }

            value = result;
            return true;
        }

        /// <summary>
        /// True when both are lists of the same length whose items are equal by
        /// <see cref="ConfigValueRules.ValuesEqual"/> (numbers by value, so <c>1</c> equals <c>1.0</c>).
        /// Two nulls are equal; a list and a non-list are not.
        /// </summary>
        public static bool ListsEqual(JToken a, JToken b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (!(a is JArray left) || !(b is JArray right)) return false;
            if (left.Count != right.Count) return false;

            for (int i = 0; i < left.Count; i++)
            {
                if (!ConfigValueRules.ValuesEqual(left[i], right[i])) return false;
            }

            return true;
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>The common type of a list's items; <c>None</c> for an empty list. False when the text cannot represent them.</summary>
        private static bool TryGetItemsType(JArray list, out JTokenType type)
        {
            type = JTokenType.None;
            bool sawFloat = false;

            foreach (JToken item in list)
            {
                if (item == null) return false;

                switch (item.Type)
                {
                    case JTokenType.String:
                        if (!IsRepresentableText((string)item)) return false;
                        if (!Merge(ref type, JTokenType.String)) return false;
                        break;

                    case JTokenType.Boolean:
                        if (!Merge(ref type, JTokenType.Boolean)) return false;
                        break;

                    case JTokenType.Integer:
                        // Only whole numbers a long can hold: TryParse reads them back as one.
                        if ((item as JValue)?.Value is BigInteger) return false;
                        if (!Merge(ref type, JTokenType.Integer)) return false;
                        break;

                    case JTokenType.Float:
                        if (!ConfigValueRules.TryParseNumber(item.ToString(Newtonsoft.Json.Formatting.None), out _)) return false;
                        sawFloat = true;
                        if (!Merge(ref type, JTokenType.Integer)) return false;
                        break;

                    default:
                        // Null, a nested list or object, a comment between items, anything else.
                        return false;
                }
            }

            if (type == JTokenType.Integer && sawFloat) type = JTokenType.Float;
            return true;
        }

        /// <summary>Numbers share one slot (<c>Integer</c>) while scanning; any other mix fails.</summary>
        private static bool Merge(ref JTokenType current, JTokenType next)
        {
            if (current == JTokenType.None)
            {
                current = next;
                return true;
            }

            return current == next;
        }

        private static bool IsRepresentableText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            if (text.IndexOf(Separator) >= 0 || text.IndexOfAny(LineBreaks) >= 0) return false;
            return text.Trim().Length == text.Length;
        }

        private static string ItemText(JToken item)
        {
            if (item == null) return "";

            switch (item.Type)
            {
                case JTokenType.String:
                    return (string)item;
                case JTokenType.Boolean:
                    return (bool)item ? "true" : "false";
                case JTokenType.Integer:
                    return item.ToString(Newtonsoft.Json.Formatting.None);
                case JTokenType.Float:
                    return ConfigValueRules.TryParseNumber(item.ToString(Newtonsoft.Json.Formatting.None), out double d)
                        ? ConfigValueRules.Format(d)
                        : item.ToString(Newtonsoft.Json.Formatting.None);
                default:
                    return item.ToString(Newtonsoft.Json.Formatting.None);
            }
        }

        private static bool TryParseItem(string item, JTokenType elementType, out JToken token, out string error)
        {
            token = null;
            error = null;

            switch (elementType)
            {
                case JTokenType.String:
                    token = new JValue(item);
                    return true;

                case JTokenType.Boolean:
                    if (string.Equals(item, "true", System.StringComparison.OrdinalIgnoreCase)) token = new JValue(true);
                    else if (string.Equals(item, "false", System.StringComparison.OrdinalIgnoreCase)) token = new JValue(false);
                    else
                    {
                        error = Tr.T("\"{0}\" is not true or false", item); // tr: true and false are typed exactly so, keep them
                        return false;
                    }

                    return true;

                case JTokenType.Integer:
                    if (long.TryParse(item, NumberStyles.Integer, CultureInfo.InvariantCulture, out long whole))
                    {
                        token = new JValue(whole);
                        return true;
                    }

                    if (ConfigValueRules.TryParseNumber(item, out double number))
                    {
                        // "2.0" or "1e3" is still a whole number; "2.5" is not.
                        // 2^63 is the first double past long.MaxValue; a cast at or beyond it overflows.
                        if (number == System.Math.Floor(number) && number >= -9.2233720368547758E18 && number < 9.2233720368547758E18)
                        {
                            token = new JValue((long)number);
                            return true;
                        }

                        error = number == System.Math.Floor(number)
                            ? Tr.T("\"{0}\" is too large", item)
                            : Tr.T("\"{0}\" is not a whole number", item);
                        return false;
                    }

                    error = Tr.T("\"{0}\" is not a number", item);
                    return false;

                case JTokenType.Float:
                    if (long.TryParse(item, NumberStyles.Integer, CultureInfo.InvariantCulture, out long integer))
                    {
                        token = new JValue(integer);
                        return true;
                    }

                    if (ConfigValueRules.TryParseNumber(item, out double value))
                    {
                        token = new JValue(value);
                        return true;
                    }

                    error = Tr.T("\"{0}\" is not a number", item);
                    return false;

                default:
                    error = Tr.T("this list cannot be edited as comma-separated text");
                    return false;
            }
        }
    }
}
