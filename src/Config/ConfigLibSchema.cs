using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>
    /// Turns a mod's ConfigLib <c>configlib-patches.json</c> into a <see cref="ConfigDeclaration"/> of the
    /// JSON file its top-level <c>"file"</c> names, so the editor can show ConfigLib's labels, help text,
    /// ranges, allowed values and defaults. Pure; never throws (a problem is a warning and less detail).
    /// <para>
    /// The format (NOTES, "Mod config files", ConfigLib): <c>settings</c> is either grouped by type
    /// (<c>{"boolean": {"CODE": {...}}, "integer": ..., "float": ..., "string": ..., "other": ...}</c>,
    /// stable-sorted here by <c>weight</c>, negative counted as 0) or an array of
    /// <c>{"type": ..., "code": ..., ...}</c> items in file order, where <c>{"type": "separator",
    /// "title"?}</c> is a heading. A setting's place in the file is <c>name ?? code</c> split on
    /// <c>/</c> (empty parts dropped; a whole-number part indexes a list). Property names match
    /// case-insensitively.
    /// </para>
    /// <para>
    /// Left undescribed - so the value still shows under "Other", as found in the file: a setting with a
    /// <c>mapping</c> (the file holds a mapped value, not what the player picks), one whose path uses
    /// ConfigLib's wildcard/range/condition parts (<c>-</c>, <c>a-b</c>, <c>..</c>, <c>@@</c>,
    /// <c>=</c>), and anything that is not an object. Values are only described, never converted: the
    /// editor keeps each value's JSON type as it is in the file.
    /// </para>
    /// <para>
    /// Labels (<c>ingui</c>) and help (<c>comment</c>) are often lang keys. <c>translate</c> looks one up
    /// (null = no such key); an untranslated text that looks like a lang key (no white space, a
    /// <c>:</c> in it) is dropped, so the label falls back to the setting's own key.
    /// </para>
    /// </summary>
    public static class ConfigLibSchema
    {
        /// <summary>
        /// The declaration of <paramref name="fileName"/> described by <paramref name="json"/>, or null
        /// when the text is not a JSON object or describes no setting. <paramref name="source"/> names
        /// where the text came from, for warnings.
        /// </summary>
        public static ConfigDeclaration Parse(string json, string fileName, string source, Func<string, string> translate, ICollection<string> warnings)
        {
            string where = string.IsNullOrEmpty(source) ? ModDeclarationReader.ConfigLibFileName : source;

            try
            {
                if (string.IsNullOrEmpty(fileName)) return null;

                JObject root = ConfigJson.TryReadObject(json, keepComments: false, out _, out _, out _);
                if (root == null) return null;

                JToken settings = root.GetValue("settings", StringComparison.OrdinalIgnoreCase);
                List<ConfigEntry> entries = new List<ConfigEntry>();
                int skipped = 0;

                if (settings is JArray array)
                {
                    foreach (JToken item in array)
                    {
                        if (!(item is JObject obj)) continue;

                        string type = Text(obj, "type");
                        if (string.Equals(type, "separator", StringComparison.OrdinalIgnoreCase))
                        {
                            string title = Localize(Text(obj, "title"), translate);
                            if (!string.IsNullOrWhiteSpace(title)) entries.Add(new ConfigHeadingEntry { Title = title });
                            continue;
                        }

                        ConfigSettingEntry setting = Setting(obj, Text(obj, "code"), type, translate);
                        if (setting != null) entries.Add(setting);
                        else skipped++;
                    }
                }
                else if (settings is JObject grouped)
                {
                    List<(double Weight, int Order, JObject Setting, string Code, string Type)> found = new List<(double, int, JObject, string, string)>();
                    int order = 0;
                    foreach (JProperty group in grouped.Properties())
                    {
                        if (!(group.Value is JObject codes)) continue;

                        foreach (JProperty code in codes.Properties())
                        {
                            if (code.Value is JObject obj) found.Add((Weight(obj), order++, obj, code.Name, group.Name));
                        }
                    }

                    // Stable: equal weights keep the file order.
                    found.Sort((a, b) =>
                    {
                        int byWeight = a.Weight.CompareTo(b.Weight);
                        return byWeight != 0 ? byWeight : a.Order.CompareTo(b.Order);
                    });

                    foreach (var item in found)
                    {
                        ConfigSettingEntry setting = Setting(item.Setting, item.Code, item.Type, translate);
                        if (setting != null) entries.Add(setting);
                        else skipped++;
                    }
                }

                if (skipped > 0)
                {
                    warnings?.Add(where + ": " + skipped + (skipped == 1 ? " ConfigLib setting is" : " ConfigLib settings are")
                                  + " shown as found in " + fileName + " (mapped, or a path BetterMods does not edit)");
                }

                bool anySetting = false;
                foreach (ConfigEntry entry in entries) anySetting |= entry is ConfigSettingEntry;
                if (!anySetting) return null;

                return new ConfigDeclaration { File = fileName, Entries = entries };
            }
            catch (Exception e)
            {
                warnings?.Add(where + ": ConfigLib settings ignored (" + e.Message + ")");
                return null;
            }
        }

        /// <summary>
        /// The path ConfigLib uses for a setting key (<c>name ?? code</c>): split on <c>/</c>, empty
        /// parts dropped, a whole number indexing a list. Null for an empty key or one using ConfigLib's
        /// wildcard, range or condition parts.
        /// </summary>
        public static ConfigPath PathFor(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;

            List<ConfigPathSegment> segments = new List<ConfigPathSegment>();
            foreach (string part in key.Split('/'))
            {
                if (part.Length == 0) continue;
                if (IsSpecialSegment(part)) return null;

                if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int index)) segments.Add(ConfigPathSegment.ForIndex(index));
                else segments.Add(ConfigPathSegment.ForKey(part));
            }

            return segments.Count == 0 ? null : ConfigPath.FromSegments(segments);
        }

        /// <summary>
        /// A ConfigLib label or comment as shown: its translation when <paramref name="translate"/> knows
        /// it, else the text itself - unless it looks like a lang key (no white space, a <c>:</c> in it),
        /// which gives null. Null or blank gives null.
        /// </summary>
        public static string Localize(string text, Func<string, string> translate)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;

            string translated = null;
            try
            {
                translated = translate?.Invoke(text);
            }
            catch (Exception)
            {
                translated = null;
            }

            if (!string.IsNullOrWhiteSpace(translated)) return translated;
            return LooksLikeLangKey(text) ? null : text;
        }

        /// <summary>No white space and a <c>:</c> after the first character - <c>mymod:setting-radius</c>.</summary>
        public static bool LooksLikeLangKey(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (char c in text)
            {
                if (char.IsWhiteSpace(c)) return false;
            }

            return text.IndexOf(':') > 0;
        }

        private static ConfigSettingEntry Setting(JObject obj, string code, string type, Func<string, string> translate)
        {
            if (Get(obj, "mapping") is JObject mapping && mapping.Count > 0) return null;

            string key = Text(obj, "name");
            if (string.IsNullOrWhiteSpace(key)) key = code;

            ConfigPath path = PathFor(key);
            if (path == null) return null;

            bool other = string.Equals(type, "other", StringComparison.OrdinalIgnoreCase);
            bool plain = !other && !string.Equals(type, "boolean", StringComparison.OrdinalIgnoreCase);

            double? min = null, max = null, step = null;
            if (plain && Get(obj, "range") is JObject range)
            {
                min = Number(range, "min");
                max = Number(range, "max");
                step = Number(range, "step");
                if (step.HasValue && !(step.Value > 0)) step = null;
                if (min.HasValue && max.HasValue && min.Value > max.Value)
                {
                    min = null;
                    max = null;
                }
            }

            List<ConfigOptionEntry> options = null;
            if (plain && Get(obj, "values") is JArray values && values.Count > 0)
            {
                options = new List<ConfigOptionEntry>();
                foreach (JToken value in values)
                {
                    if (!(value is JValue scalar) || scalar.Type == JTokenType.Null) continue;
                    options.Add(new ConfigOptionEntry { Value = scalar.DeepClone(), Label = ConfigDeclarationParser.DisplayText(scalar) });
                }

                if (options.Count == 0) options = null;
            }

            JToken hide = Get(obj, "hide");
            JToken defaultValue = Get(obj, "default");

            return new ConfigSettingEntry
            {
                PathText = key,
                Path = path,
                Title = Localize(Text(obj, "ingui"), translate),
                Description = Localize(Text(obj, "comment"), translate),
                Min = min,
                Max = max,
                Step = step,
                Default = defaultValue?.DeepClone(),
                Options = options,
                OptionsArePlain = false,
                Hidden = hide != null && hide.Type == JTokenType.Boolean && (bool)hide
            };
        }

        /// <summary>ConfigLib's wildcard (<c>-</c>), range (<c>a-b</c>, <c>a..b</c>) and condition (<c>@@</c>, <c>=</c>) parts.</summary>
        private static bool IsSpecialSegment(string part)
        {
            if (part == "-") return true;
            if (part.Contains("..", StringComparison.Ordinal) || part.Contains("@@", StringComparison.Ordinal) || part.IndexOf('=') >= 0) return true;

            int dash = part.IndexOf('-');
            if (dash > 0 && dash < part.Length - 1)
            {
                bool digitsBefore = IsDigits(part.Substring(0, dash));
                bool digitsAfter = IsDigits(part.Substring(dash + 1));
                if (digitsBefore && digitsAfter) return true;
            }

            return false;
        }

        private static bool IsDigits(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (char c in text)
            {
                if (c < '0' || c > '9') return false;
            }

            return true;
        }

        private static double Weight(JObject obj)
        {
            double? weight = Number(obj, "weight");
            return weight.HasValue && weight.Value > 0 ? weight.Value : 0.0;
        }

        private static JToken Get(JObject obj, string name)
        {
            return obj?.GetValue(name, StringComparison.OrdinalIgnoreCase);
        }

        private static string Text(JObject obj, string name)
        {
            JToken token = Get(obj, name);
            return token != null && token.Type == JTokenType.String ? token.Value<string>() : null;
        }

        private static double? Number(JObject obj, string name)
        {
            JToken token = Get(obj, name);
            if (token == null || (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)) return null;

            double value = token.Value<double>();
            return double.IsNaN(value) || double.IsInfinity(value) ? null : value;
        }
    }
}
