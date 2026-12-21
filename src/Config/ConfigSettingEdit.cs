using System.Collections.Generic;
using BetterMods.Localization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>
    /// The editor's working copy of one setting: what its control currently shows, whether that
    /// differs from the file, and how to turn it into the value to write.
    /// <para>
    /// Pure. The UI writes into <see cref="Text"/> (number, text, list and JSON fields - whatever the player
    /// typed, valid or not) or <see cref="Value"/> (switch, slider, dropdown - always a JSON token)
    /// from its change callbacks, so a recompose can rebuild every control from here without losing
    /// an edit. Nothing is checked until <see cref="TryGetValue"/>, which Save runs on every
    /// <see cref="Changed"/> setting.
    /// </para>
    /// </summary>
    public sealed class ConfigSettingEdit
    {
        private static readonly char[] LineBreaks = { '\n', '\r' };

        public ConfigSettingEdit(ConfigDisplaySetting setting, JToken current)
        {
            Setting = setting;
            Original = current?.DeepClone();

            JTokenType type = current?.Type ?? setting?.ValueType ?? JTokenType.Null;
            bool integerField = type == JTokenType.Integer;

            Control = setting?.Control ?? ConfigControl.Json;
            if (Control == ConfigControl.Slider)
            {
                if (ConfigSliderScale.TryCreate(setting.Min, setting.Max, setting.Step, integerField, out ConfigSliderScale scale)) Slider = scale;
                else Control = ConfigControl.Number;
            }

            // A dropdown with nothing to pick is a text or number field instead.
            if (Control == ConfigControl.Dropdown && (setting.Options == null || setting.Options.Count == 0))
            {
                Control = type == JTokenType.Integer || type == JTokenType.Float ? ConfigControl.Number
                    : type == JTokenType.String ? ConfigControl.Text
                    : ConfigControl.Json;
            }

            // A single-line text box cannot hold a line break, and would silently drop it on the first
            // save. Such a string is edited as JSON text instead ("a\nb", quotes and escapes shown).
            if (Control == ConfigControl.Text && current?.Type == JTokenType.String && ((string)current).IndexOfAny(LineBreaks) >= 0)
            {
                Control = ConfigControl.Json;
            }

            // A list the comma-separated text cannot represent (or whose declared default it cannot)
            // is edited as JSON text instead.
            if (Control == ConfigControl.List)
            {
                if (ConfigListText.TryGetElementType(current, setting?.Default, out JTokenType elementType)) ListElementType = elementType;
                else Control = ConfigControl.Json;
            }

            OriginalText = IsTextControl ? TextOf(current, Control) : null;
            Text = OriginalText;
            Value = IsTextControl ? null : current?.DeepClone();
        }

        public ConfigDisplaySetting Setting { get; }

        /// <summary>
        /// The control the UI should build: the setting's own, except that a slider without a usable
        /// range is a <see cref="ConfigControl.Number"/> and a dropdown without options a plain field.
        /// </summary>
        public ConfigControl Control { get; }

        /// <summary>
        /// The item type a <see cref="ConfigControl.List"/> control parses its text into
        /// (<see cref="ConfigListText.TryGetElementType"/>); <c>None</c> for every other control.
        /// </summary>
        public JTokenType ListElementType { get; } = JTokenType.None;

        /// <summary>The slider mapping when <see cref="Control"/> is a slider, else null.</summary>
        public ConfigSliderScale Slider { get; }

        /// <summary>The value in the file when the edit started (a copy), or null when it was missing.</summary>
        public JToken Original { get; }

        /// <summary>What a text-based control showed at the start; null for the others.</summary>
        public string OriginalText { get; }

        /// <summary>True for the controls that edit text: number, text, list and raw JSON.</summary>
        public bool IsTextControl => Control == ConfigControl.Number || Control == ConfigControl.Text || Control == ConfigControl.Json
                                     || Control == ConfigControl.List;

        /// <summary>The text a number, text, list or JSON field holds; unused by the other controls.</summary>
        public string Text { get; set; }

        /// <summary>The value a switch, slider or dropdown holds; unused by the text controls.</summary>
        public JToken Value { get; set; }

        /// <summary>Why the last Save refused this setting, or null.</summary>
        public string Error { get; set; }

        /// <summary>
        /// True when the control no longer shows what the file had. A list compares the parsed items,
        /// so <c>a,b</c> is no change from <c>a, b</c>; list text that does not parse counts as changed
        /// (so Save reports it) unless it is exactly the text shown at the start.
        /// </summary>
        public bool Changed
        {
            get
            {
                if (Control == ConfigControl.List) return ListChanged();

                return IsTextControl
                    ? !string.Equals(Text ?? "", OriginalText ?? "", System.StringComparison.Ordinal)
                    : !ConfigValueRules.ValuesEqual(Value, Original);
            }
        }

        private bool ListChanged()
        {
            if (string.Equals(Text ?? "", OriginalText ?? "", System.StringComparison.Ordinal)) return false;
            if (!ConfigListText.TryParse(Text, ListElementType, out JArray parsed, out _)) return true;
            return !ConfigListText.ListsEqual(parsed, Original);
        }

        /// <summary>True when the declaration gives a default to go back to.</summary>
        public bool CanReset => Setting?.Default != null;

        /// <summary>The integer field mode for a number box: the file holds an integer that fits in an <c>int</c>.</summary>
        public bool IsIntegerNumber
        {
            get
            {
                if (Original == null || Original.Type != JTokenType.Integer) return false;
                if (!ConfigValueRules.TryParseNumber(Original.ToString(Formatting.None), out double d)) return false;
                return d >= int.MinValue && d <= int.MaxValue;
            }
        }

        /// <summary>Puts the declared default into the control (for the slider: the token itself). No-op without one.</summary>
        public void ResetToDefault()
        {
            JToken fallback = Setting?.Default;
            if (fallback == null) return;

            Error = null;
            if (IsTextControl) Text = TextOf(fallback, Control);
            else Value = fallback.DeepClone();
        }

        /// <summary>A slider moved: stores the value of <paramref name="position"/>. No-op when this is not a slider.</summary>
        public void SetSliderPosition(int position)
        {
            if (Slider == null) return;

            Error = null;
            double value = Slider.ValueAt(position);
            Value = Slider.IntegerField ? new JValue((long)value) : new JValue(value);
        }

        /// <summary>The slider position for the current value (0 when it is not a number, or this is not a slider).</summary>
        public int SliderPosition
        {
            get
            {
                if (Slider == null || Value == null) return 0;
                if (Value.Type != JTokenType.Integer && Value.Type != JTokenType.Float) return 0;
                return ConfigValueRules.TryParseNumber(Value.ToString(Formatting.None), out double d) ? Slider.PositionOf(d) : 0;
            }
        }

        /// <summary>
        /// The index of the current value among the setting's options (<see cref="ConfigValueRules.ValuesEqual"/>),
        /// or -1 when it is none of them.
        /// </summary>
        public int OptionIndex
        {
            get
            {
                IReadOnlyList<ConfigDisplayOption> options = Setting?.Options;
                if (options == null || Value == null) return -1;

                for (int i = 0; i < options.Count; i++)
                {
                    if (ConfigValueRules.ValuesEqual(options[i]?.Value, Value)) return i;
                }

                return -1;
            }
        }

        /// <summary>A dropdown pick: stores option <paramref name="index"/>'s value. Out of range is a no-op.</summary>
        public void SelectOption(int index)
        {
            IReadOnlyList<ConfigDisplayOption> options = Setting?.Options;
            if (options == null || index < 0 || index >= options.Count || options[index]?.Value == null) return;

            Error = null;
            Value = options[index].Value.DeepClone();
        }

        /// <summary>
        /// The value to write under <paramref name="existing"/> (the value in the file now), in that
        /// value's JSON type. Numbers are parsed with the invariant culture and must be inside the
        /// declared range; list text must parse item by item (<see cref="ConfigListText.TryParse"/>);
        /// raw JSON must parse and keep a list a list and an object an object. The setting's own
        /// <see cref="ConfigDisplaySetting.Check"/>, when it has one, comes last.
        /// False with a short error otherwise.
        /// </summary>
        public bool TryGetValue(JToken existing, out JToken value, out string error)
        {
            if (!TryReadControl(existing, out value, out error)) return false;
            return Setting?.Check == null || Setting.Check(value, out value, out error);
        }

        private bool TryReadControl(JToken existing, out JToken value, out string error)
        {
            value = null;
            error = null;

            switch (Control)
            {
                case ConfigControl.Number:
                    return ConfigValueRules.TryParseNumberInput(Text, existing, Setting?.Min, Setting?.Max, clamp: false, out value, out error);

                case ConfigControl.Text:
                    return ConfigValueRules.TryCoerce(existing, new JValue(Text ?? ""), out value, out error);

                case ConfigControl.List:
                {
                    if (!ConfigListText.TryParse(Text, ListElementType, out JArray list, out error)) return false;
                    return ConfigValueRules.TryCoerce(existing, list, out value, out error);
                }

                case ConfigControl.Json:
                {
                    JTokenType expected = existing != null && (existing.Type == JTokenType.Array || existing.Type == JTokenType.Object)
                        ? existing.Type
                        : JTokenType.None;

                    if (!ConfigValueRules.TryParseJsonText(Text, expected, out JToken parsed, out error)) return false;
                    return ConfigValueRules.TryCoerce(existing, parsed, out value, out error);
                }

                default:
                    if (Value == null)
                    {
                        error = Tr.T("no value");
                        return false;
                    }

                    return ConfigValueRules.TryCoerce(existing, Value, out value, out error);
            }
        }

        /// <summary>
        /// How a text-based control shows <paramref name="token"/>: a string as itself in a text field,
        /// a list as comma-separated items in a list field (<see cref="ConfigListText.Format"/>), a
        /// number in the invariant culture's shortest form, anything else as one line of JSON.
        /// Empty for null.
        /// </summary>
        public static string TextOf(JToken token, ConfigControl control)
        {
            if (token == null) return "";

            if (control == ConfigControl.List && token.Type == JTokenType.Array) return ConfigListText.Format(token);

            if (control == ConfigControl.Text && token.Type == JTokenType.String) return (string)token;

            if (control != ConfigControl.Json && (token.Type == JTokenType.Integer || token.Type == JTokenType.Float))
            {
                if (token.Type == JTokenType.Integer) return token.ToString(Formatting.None);
                if (ConfigValueRules.TryParseNumber(token.ToString(Formatting.None), out double d)) return ConfigValueRules.Format(d);
            }

            return token.ToString(Formatting.None);
        }
    }
}
