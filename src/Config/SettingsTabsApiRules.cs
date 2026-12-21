using System;
using System.Collections.Generic;
using BetterMods.Localization;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>
    /// How the public settings API (<c>Api\SettingsTabsApi</c>, contract v1) describes tabs, files and
    /// settings in BCL-only payloads, and how a value from the caller becomes an edit. Pure; never throws
    /// on null input. Every payload is a <see cref="Dictionary{TKey,TValue}"/> of <c>string</c> to
    /// <c>object</c> whose values are <c>string</c>, <c>bool</c>, <c>int</c>, <c>double</c>, <c>string[]</c>,
    /// <c>object[]</c> or null - never a BetterMods, Newtonsoft or game type.
    /// </summary>
    public static class SettingsTabsApiRules
    {
        /// <summary>A setting's error when it is shown read-only (a server file on a multiplayer server).</summary>
        public static string ReadOnlyError => Tr.T("Server setting: edit it on the server");

        /// <summary>The label added after a dropdown's choices for a file value that is none of them.</summary>
        public static string StrayChoiceSuffix => " " + Tr.T("(not a listed choice)"); // tr: after the value in a dropdown

        // ---------------------------------------------------------------- payloads

        /// <summary><c>{ modId, title, guessed, guessNote, files }</c> for one tab.</summary>
        public static Dictionary<string, object> TabInfo(ModSettingsTab tab)
        {
            string[] files = new string[tab?.Files?.Count ?? 0];
            for (int i = 0; i < files.Length; i++) files[i] = tab.Files[i]?.FileName ?? "";

            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["modId"] = tab?.ModId ?? "",
                ["title"] = string.IsNullOrWhiteSpace(tab?.Title) ? tab?.ModId ?? "" : tab.Title,
                ["guessed"] = tab?.Guessed ?? false,
                ["guessNote"] = ModSettingsTabRules.GuessNote(tab),
                ["files"] = files
            };
        }

        /// <summary>
        /// <c>{ fileName, declared, readOnly, applies, error, status, statusKind, hasChanges, entries }</c> for
        /// one file. <paramref name="readOnly"/> is <see cref="ConfigFileSession.IsReadOnly"/> for the
        /// caller's side. Every setting of the file is listed (no paging).
        /// </summary>
        public static Dictionary<string, object> FileInfo(ConfigFileSession file, bool readOnly)
        {
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["fileName"] = file?.Entry?.FileName ?? "",
                ["declared"] = file?.Model?.Declared ?? false,
                ["readOnly"] = readOnly,
                ["applies"] = AppliesName(file?.Model?.Applies ?? ConfigApplies.NextWorldLoad),
                ["error"] = file == null ? Tr.T("no file") : file.Document == null ? file.OpenError ?? Tr.T("the file is missing") : null,
                ["status"] = string.IsNullOrEmpty(file?.Status) ? null : file.Status,
                ["statusKind"] = StatusKindName(file?.StatusKind ?? ConfigStatusKind.Neutral),
                ["hasChanges"] = file?.HasChanges ?? false,
                ["entries"] = Entries(file, readOnly)
            };
        }

        /// <summary>The file's rows in display order: a heading entry per heading, a setting entry per setting.</summary>
        public static object[] Entries(ConfigFileSession file, bool readOnly)
        {
            if (file?.Document == null || file.Model == null) return Array.Empty<object>();

            List<object> entries = new List<object>();
            int editIndex = 0;
            foreach (ConfigDisplayItem item in file.Model.Items)
            {
                if (item is ConfigDisplayHeading heading)
                {
                    entries.Add(HeadingEntry(heading));
                    continue;
                }

                if (!(item is ConfigDisplaySetting) || editIndex >= file.Edits.Count) continue;
                entries.Add(SettingEntry(file.Edits[editIndex++], readOnly));
            }

            return entries.ToArray();
        }

        /// <summary><c>{ kind: "heading", title, level }</c>.</summary>
        public static Dictionary<string, object> HeadingEntry(ConfigDisplayHeading heading)
        {
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["kind"] = "heading",
                ["title"] = heading?.Title ?? "",
                ["level"] = heading?.Level ?? 0
            };
        }

        /// <summary>
        /// <c>{ kind, path, title, description, min, max, step, integer, options, value, defaultText, canReset,
        /// changed, error }</c> for one setting. <c>kind</c> is the control the editor builds
        /// (<see cref="ConfigSettingEdit.Control"/>: a slider without a usable range is a number, a dropdown
        /// without options a plain field). A slider's range and step are its scale's.
        /// </summary>
        public static Dictionary<string, object> SettingEntry(ConfigSettingEdit edit, bool readOnly)
        {
            ConfigDisplaySetting setting = edit?.Setting;
            ConfigControl control = edit?.Control ?? ConfigControl.Json;

            object min = null;
            object max = null;
            object step = null;
            bool integer = false;
            string[] options = null;

            switch (control)
            {
                case ConfigControl.Slider when edit.Slider != null:
                    min = edit.Slider.Min;
                    max = edit.Slider.Max;
                    step = edit.Slider.Step;
                    integer = edit.Slider.IntegerField;
                    break;

                case ConfigControl.Number:
                    min = setting?.Min;
                    max = setting?.Max;
                    step = setting?.Step;
                    integer = (edit.Original?.Type ?? setting?.ValueType) == JTokenType.Integer;
                    break;

                case ConfigControl.Dropdown:
                    options = DropdownLabels(edit, out _);
                    break;
            }

            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["kind"] = ControlName(control),
                ["path"] = setting?.Path?.ToString() ?? "",
                ["title"] = setting?.Title ?? "",
                ["description"] = string.IsNullOrWhiteSpace(setting?.Description) ? null : setting.Description,
                ["min"] = min,
                ["max"] = max,
                ["step"] = step,
                ["integer"] = integer,
                ["options"] = options,
                ["value"] = ValueOf(edit),
                ["defaultText"] = DefaultText(edit),
                ["canReset"] = !readOnly && (edit?.CanReset ?? false),
                ["changed"] = edit?.Changed ?? false,
                ["error"] = string.IsNullOrEmpty(edit?.Error) ? null : edit.Error
            };
        }

        /// <summary><c>{ ok, status, needsConfirm, commentsLost }</c>: the answer to a Save.</summary>
        public static Dictionary<string, object> SaveResult(bool ok, string status, bool needsConfirm, int commentsLost)
        {
            return new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["ok"] = ok,
                ["status"] = status ?? "",
                ["needsConfirm"] = needsConfirm,
                ["commentsLost"] = Math.Max(0, commentsLost)
            };
        }

        /// <summary>The <c>kind</c> of a setting entry: switch, slider, number, text, dropdown, list or json.</summary>
        public static string ControlName(ConfigControl control)
        {
            switch (control)
            {
                case ConfigControl.Switch: return "switch";
                case ConfigControl.Slider: return "slider";
                case ConfigControl.Number: return "number";
                case ConfigControl.Text: return "text";
                case ConfigControl.Dropdown: return "dropdown";
                case ConfigControl.List: return "list";
                default: return "json";
            }
        }

        /// <summary>info, ok, warning or error.</summary>
        public static string StatusKindName(ConfigStatusKind kind)
        {
            switch (kind)
            {
                case ConfigStatusKind.Success: return "ok";
                case ConfigStatusKind.Warning: return "warning";
                case ConfigStatusKind.Error: return "error";
                default: return "info";
            }
        }

        /// <summary>nextWorldLoad or live.</summary>
        public static string AppliesName(ConfigApplies applies) => applies == ConfigApplies.Live ? "live" : "nextWorldLoad";

        // ---------------------------------------------------------------- values

        /// <summary>
        /// The entry's <c>value</c>: a <c>bool</c> for a switch, a <c>double</c> for a slider or number, the
        /// option index (<c>int</c>) for a dropdown, the text for text, list and JSON. A number whose text is
        /// not a number gives 0; a dropdown whose value is none of its labels gives -1.
        /// </summary>
        public static object ValueOf(ConfigSettingEdit edit)
        {
            if (edit == null) return "";

            switch (edit.Control)
            {
                case ConfigControl.Switch:
                    return edit.Value != null && edit.Value.Type == JTokenType.Boolean && (bool)edit.Value;

                case ConfigControl.Slider:
                {
                    if (edit.Value != null && (edit.Value.Type == JTokenType.Integer || edit.Value.Type == JTokenType.Float)
                        && ConfigValueRules.TryParseNumber(edit.Value.ToString(Newtonsoft.Json.Formatting.None), out double current)) return current;
                    return edit.Slider != null ? edit.Slider.ValueAt(edit.SliderPosition) : 0.0;
                }

                case ConfigControl.Number:
                    return ConfigValueRules.TryParseNumber(edit.Text, out double number) ? number : 0.0;

                case ConfigControl.Dropdown:
                {
                    int index = edit.OptionIndex;
                    if (index >= 0) return index;

                    string[] labels = DropdownLabels(edit, out JToken stray);
                    return stray != null && ConfigValueRules.ValuesEqual(edit.Value, stray) ? labels.Length - 1 : -1;
                }

                default:
                    return edit.Text ?? "";
            }
        }

        /// <summary>
        /// A dropdown's labels: the setting's options, plus one for the value the file had when it is none of
        /// them (<paramref name="stray"/>, else null) - so picking another choice can be taken back, and
        /// opening the file never changes it.
        /// </summary>
        public static string[] DropdownLabels(ConfigSettingEdit edit, out JToken stray)
        {
            stray = null;
            IReadOnlyList<ConfigDisplayOption> options = edit?.Setting?.Options;
            int count = options?.Count ?? 0;

            JToken original = edit?.Original;
            if (original != null && original.Type != JTokenType.Null)
            {
                bool listed = false;
                for (int i = 0; i < count && !listed; i++) listed = ConfigValueRules.ValuesEqual(options[i]?.Value, original);
                if (!listed) stray = original;
            }

            string[] labels = new string[count + (stray != null ? 1 : 0)];
            for (int i = 0; i < count; i++) labels[i] = options[i]?.Label ?? "";
            if (stray != null) labels[count] = ConfigSettingEdit.TextOf(stray, ConfigControl.Json) + StrayChoiceSuffix;
            return labels;
        }

        /// <summary>The declared default as the control would show it, or null without one.</summary>
        public static string DefaultText(ConfigSettingEdit edit)
        {
            JToken fallback = edit?.Setting?.Default;
            if (fallback == null) return null;

            ConfigControl shownAs = edit.Control == ConfigControl.Text || edit.Control == ConfigControl.List ? edit.Control : ConfigControl.Json;
            return ConfigSettingEdit.TextOf(fallback, shownAs);
        }

        /// <summary>
        /// Puts the caller's <paramref name="value"/> into <paramref name="edit"/>, typed as the entry's
        /// <c>value</c>: a <c>bool</c> for a switch, a number for a slider or number, an option index for a
        /// dropdown (the stray choice included), a string for text, list and JSON (a number field takes a
        /// string too). Checked now with the rules Save uses (against the value the file had when it was read;
        /// Save checks again against the file as it is then).
        /// <para>
        /// A switch, slider or dropdown value of the wrong type or out of range is NOT stored. Text (number,
        /// text, list, JSON) IS stored even when invalid - what was typed stays, as in the window - and Save
        /// refuses it until fixed. False with <paramref name="error"/> in both cases; the edit's
        /// <see cref="ConfigSettingEdit.Error"/> is left to the caller.
        /// </para>
        /// </summary>
        public static bool TrySetValue(ConfigSettingEdit edit, object value, out string error)
        {
            error = null;
            if (edit == null)
            {
                error = Tr.T("no such setting");
                return false;
            }

            switch (edit.Control)
            {
                case ConfigControl.Switch:
                    if (!(value is bool on))
                    {
                        error = Tr.T("expected true or false");
                        return false;
                    }

                    edit.Value = new JValue(on);
                    return true;

                case ConfigControl.Slider:
                {
                    if (edit.Slider == null || !TryNumber(value, out double number))
                    {
                        error = Tr.T("not a number");
                        return false;
                    }

                    if (!ConfigValueRules.IsInRange(number, edit.Slider.Min, edit.Slider.Max))
                    {
                        error = ConfigValueRules.RangeText(edit.Slider.Min, edit.Slider.Max);
                        return false;
                    }

                    edit.SetSliderPosition(edit.Slider.PositionOf(number));
                    return true;
                }

                case ConfigControl.Dropdown:
                {
                    if (!TryIndex(value, out int index))
                    {
                        error = Tr.T("expected the index of a choice");
                        return false;
                    }

                    int count = edit.Setting?.Options?.Count ?? 0;
                    if (index >= 0 && index < count && edit.Setting.Options[index]?.Value != null)
                    {
                        edit.SelectOption(index);
                        return true;
                    }

                    DropdownLabels(edit, out JToken stray);
                    if (stray != null && index == count)
                    {
                        edit.Value = stray.DeepClone();
                        return true;
                    }

                    error = Tr.T("not one of the choices");
                    return false;
                }

                default:
                {
                    string text;
                    if (value is string s) text = s;
                    else if (edit.Control == ConfigControl.Number && TryNumber(value, out double number)) text = ConfigValueRules.Format(number);
                    else
                    {
                        error = edit.Control == ConfigControl.Number ? Tr.T("not a number") : Tr.T("expected text");
                        return false;
                    }

                    edit.Text = text;
                    if (edit.TryGetValue(edit.Original, out _, out error)) return true;

                    error = error ?? Tr.T("not a valid value");
                    return false;
                }
            }
        }

        /// <summary>A finite number from any boxed numeric type (not bool, char or string).</summary>
        public static bool TryNumber(object value, out double number)
        {
            number = 0.0;
            switch (value)
            {
                case double d: number = d; break;
                case float f: number = f; break;
                case int i: number = i; break;
                case long l: number = l; break;
                case short sh: number = sh; break;
                case byte b: number = b; break;
                case sbyte sb: number = sb; break;
                case ushort us: number = us; break;
                case uint ui: number = ui; break;
                case ulong ul: number = ul; break;
                case decimal m: number = (double)m; break;
                default: return false;
            }

            return !double.IsNaN(number) && !double.IsInfinity(number);
        }

        /// <summary>A whole number that fits an <c>int</c>, from any boxed numeric type.</summary>
        public static bool TryIndex(object value, out int index)
        {
            index = -1;
            if (!TryNumber(value, out double number) || number != Math.Floor(number) || number < int.MinValue || number > int.MaxValue) return false;

            index = (int)number;
            return true;
        }
    }
}
