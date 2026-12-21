using System.Collections.Generic;
using BetterMods.Localization;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>
    /// Merges a config file's JSON with its (optional) declaration into the rows the editor shows.
    /// <para>
    /// Order: the declared settings first, in declaration order, with their headings; then every
    /// value the declaration did not mention under an <see cref="OtherHeading"/> heading (only when
    /// something was declared above it). Undeclared values are flattened: an object's direct values
    /// come first, then each nested object as a section headed by its path. Lists, empty objects and
    /// nulls are not flattened: a list of plain values becomes one comma-separated field
    /// (<see cref="ConfigControl.List"/>, when <see cref="ConfigListText"/> can represent it), and
    /// anything else one raw JSON field (<see cref="ConfigControl.Json"/>).
    /// </para>
    /// <para>
    /// Per setting, the declaration wins and inference fills the gaps. A declared path that is not
    /// in the file, a declared control that does not fit the value, or options that cannot be
    /// stored in the value's type each add a warning and fall back; nothing here throws. A
    /// <c>hidden</c> setting is not shown, and its value is not offered again under "Other".
    /// </para>
    /// <para>Pure.</para>
    /// </summary>
    public static class ConfigDisplayBuilder
    {
        public static string OtherHeading => Tr.C("settings heading", "Other"); // tr: over the settings a mod does not describe

        public static ConfigDisplayModel Build(string fileName, JObject root, ConfigDeclaration declaration, ICollection<string> warnings)
        {
            List<ConfigDisplayItem> items = new List<ConfigDisplayItem>();
            if (root == null)
            {
                return new ConfigDisplayModel { FileName = fileName, Declared = declaration != null, Items = items };
            }

            HashSet<JToken> covered = new HashSet<JToken>(ReferenceEqualityComparer.Instance);
            string where = string.IsNullOrEmpty(fileName) ? "config" : fileName;

            if (declaration != null)
            {
                foreach (ConfigEntry entry in declaration.Entries)
                {
                    if (entry is ConfigHeadingEntry heading)
                    {
                        items.Add(new ConfigDisplayHeading { Title = heading.Title, Level = 0 });
                        continue;
                    }

                    if (entry is ConfigSettingEntry setting)
                    {
                        ConfigDisplaySetting row = Declared(root, setting, covered, where, warnings);
                        if (row != null) items.Add(row);
                    }
                }

                PruneEmptyHeadings(items);
            }

            List<ConfigDisplayItem> other = new List<ConfigDisplayItem>();
            Walk(root, ConfigPath.Root, covered, other);

            if (other.Count > 0)
            {
                if (items.Count > 0) items.Add(new ConfigDisplayHeading { Title = OtherHeading, Level = 0 });
                items.AddRange(other);
            }

            return new ConfigDisplayModel
            {
                FileName = fileName,
                Declared = declaration != null,
                Side = declaration?.Side ?? ConfigSide.Both,
                Applies = declaration?.Applies ?? ConfigApplies.NextWorldLoad,
                Items = items
            };
        }

        // ---------------------------------------------------------------- declared settings

        private static ConfigDisplaySetting Declared(JObject root, ConfigSettingEntry setting, HashSet<JToken> covered, string where, ICollection<string> warnings)
        {
            JToken token = setting.Path?.Resolve(root);
            if (token == null || token.Type == JTokenType.Comment)
            {
                Warn(warnings, where + ": declared setting \"" + setting.PathText + "\" is not in the file; skipped");
                return null;
            }

            if (!covered.Add(token))
            {
                Warn(warnings, where + ": \"" + setting.PathText + "\" is declared twice; the first one is used");
                return null;
            }

            if (setting.Hidden) return null;

            ConfigPath path = ConfigPath.FromToken(token, root) ?? setting.Path;
            JTokenType type = token.Type;

            IReadOnlyList<ConfigDisplayOption> options = null;
            if (setting.Options != null)
            {
                options = ResolveOptions(setting, token, out string problem);
                if (problem != null) Warn(warnings, where + " \"" + setting.PathText + "\": " + problem);
            }

            bool hasOptions = options != null && options.Count > 0;
            ConfigControl control;

            if (setting.Control.HasValue && IsCompatible(setting.Control.Value, token, setting.Default, hasOptions, setting.Min, setting.Max))
            {
                control = setting.Control.Value;
            }
            else
            {
                control = InferControl(token, setting.Default, hasOptions, setting.Min, setting.Max);
                if (setting.Control.HasValue)
                {
                    Warn(warnings, where + " \"" + setting.PathText + "\": control \"" + setting.Control.Value.ToString().ToLowerInvariant()
                                   + "\" does not fit " + TypeName(type) + Requirement(setting.Control.Value)
                                   + "; using \"" + control.ToString().ToLowerInvariant() + "\"");
                }
            }

            return new ConfigDisplaySetting
            {
                Path = path,
                Title = string.IsNullOrWhiteSpace(setting.Title) ? DefaultTitle(path) : setting.Title,
                Description = setting.Description,
                Control = control,
                Min = setting.Min,
                Max = setting.Max,
                Step = setting.Step,
                Default = setting.Default?.DeepClone(),
                Options = control == ConfigControl.Dropdown ? options : null,
                ValueType = type,
                Declared = true
            };
        }

        /// <summary>For the warnings: they are log lines, so English.</summary>
        private static string TypeName(JTokenType type) => Tr.English(() => ConfigJson.Describe(type));

        private static string Requirement(ConfigControl control)
        {
            switch (control)
            {
                case ConfigControl.Slider: return " (a slider needs a number with \"min\" and \"max\")";
                case ConfigControl.Dropdown: return " (a dropdown needs usable \"options\")";
                case ConfigControl.List: return " (a list needs a list of plain text, numbers or true/false values, with no comma inside a text item, and a default of the same kind)";
                default: return "";
            }
        }

        /// <summary>Drops a level-0 heading with no setting between it and the next level-0 heading (or the end).</summary>
        private static void PruneEmptyHeadings(List<ConfigDisplayItem> items)
        {
            for (int i = items.Count - 1; i >= 0; i--)
            {
                if (items[i] is not ConfigDisplayHeading heading || heading.Level != 0) continue;

                bool hasSetting = false;
                for (int j = i + 1; j < items.Count; j++)
                {
                    if (items[j] is ConfigDisplayHeading next && next.Level == 0) break;
                    if (items[j] is ConfigDisplaySetting)
                    {
                        hasSetting = true;
                        break;
                    }
                }

                if (!hasSetting) items.RemoveAt(i);
            }
        }

        // ---------------------------------------------------------------- undeclared values

        private static void Walk(JObject obj, ConfigPath path, HashSet<JToken> covered, List<ConfigDisplayItem> output)
        {
            bool headed = path.IsRoot;
            List<JProperty> nested = new List<JProperty>();

            foreach (JProperty property in obj.Properties())
            {
                JToken value = property.Value;
                if (value == null || covered.Contains(value) || value.Type == JTokenType.Comment) continue;

                if (value is JObject child && child.Count > 0)
                {
                    nested.Add(property);
                    continue;
                }

                if (!headed)
                {
                    output.Add(new ConfigDisplayHeading { Title = path.ToString(), Level = 1 });
                    headed = true;
                }

                ConfigPath valuePath = path.Append(property.Name);
                output.Add(new ConfigDisplaySetting
                {
                    Path = valuePath,
                    Title = property.Name,
                    Control = InferControl(value, null, false, null, null),
                    ValueType = value.Type,
                    Declared = false
                });
            }

            foreach (JProperty property in nested)
            {
                Walk((JObject)property.Value, path.Append(property.Name), covered, output);
            }
        }

        // ---------------------------------------------------------------- rules

        /// <summary>
        /// The control a value gets when none (or an unusable one) was declared: options give a
        /// dropdown (they are the author's explicit wish, so they win over a switch for a boolean);
        /// a boolean a switch; a number with both <c>min</c> and <c>max</c> a slider, any other
        /// number a number field; text a text field; a list, object or null a raw JSON field. The type
        /// alone cannot tell a list of plain values: the overload that takes the value infers
        /// <see cref="ConfigControl.List"/> for those.
        /// </summary>
        public static ConfigControl InferControl(JTokenType type, bool hasOptions, double? min, double? max)
        {
            if (hasOptions && IsScalar(type)) return ConfigControl.Dropdown;

            switch (type)
            {
                case JTokenType.Boolean: return ConfigControl.Switch;
                case JTokenType.Integer:
                case JTokenType.Float:
                    return min.HasValue && max.HasValue ? ConfigControl.Slider : ConfigControl.Number;
                case JTokenType.String: return ConfigControl.Text;
                default: return ConfigControl.Json;
            }
        }

        /// <summary>
        /// <see cref="InferControl(JTokenType, bool, double?, double?)"/> for the value itself, which can
        /// also infer <see cref="ConfigControl.List"/>: a list that <see cref="ConfigListText"/> can
        /// represent, with <paramref name="defaultValue"/> (the declared default, or null) as its
        /// element-type hint and a default it can represent too. Anything else is inferred from the
        /// value's type alone.
        /// </summary>
        public static ConfigControl InferControl(JToken value, JToken defaultValue, bool hasOptions, double? min, double? max)
        {
            JTokenType type = value?.Type ?? JTokenType.Null;
            if (type == JTokenType.Array && ConfigListText.TryGetElementType(value, defaultValue, out _)) return ConfigControl.List;
            return InferControl(type, hasOptions, min, max);
        }

        /// <summary>
        /// <see cref="IsCompatible(ConfigControl, JTokenType, bool, double?, double?)"/> for the value
        /// itself: a <see cref="ConfigControl.List"/> also needs a list <see cref="ConfigListText"/>
        /// can represent (and a <paramref name="defaultValue"/> it can represent, when one is declared).
        /// </summary>
        public static bool IsCompatible(ConfigControl control, JToken value, JToken defaultValue, bool hasOptions, double? min, double? max)
        {
            if (control == ConfigControl.List) return ConfigListText.TryGetElementType(value, defaultValue, out _);
            return IsCompatible(control, value?.Type ?? JTokenType.Null, hasOptions, min, max);
        }

        /// <summary>
        /// Whether a declared control can edit a value of this type. For <see cref="ConfigControl.List"/>
        /// that is any list; whether its items fit is up to the overload that takes the value.
        /// </summary>
        public static bool IsCompatible(ConfigControl control, JTokenType type, bool hasOptions, double? min, double? max)
        {
            bool number = type == JTokenType.Integer || type == JTokenType.Float;

            switch (control)
            {
                case ConfigControl.List: return type == JTokenType.Array;
                case ConfigControl.Switch: return type == JTokenType.Boolean;
                case ConfigControl.Slider: return number && min.HasValue && max.HasValue;
                case ConfigControl.Number: return number;
                case ConfigControl.Text: return type == JTokenType.String;
                case ConfigControl.Dropdown: return hasOptions && IsScalar(type);
                case ConfigControl.Json: return !IsScalar(type);
                default: return false;
            }
        }

        /// <summary>
        /// The dropdown entries with the values that would be STORED, given the value now in the
        /// file. A plain list stores the label for text and the 0-based index for a number (as a
        /// whole number or a float, whichever the file has); it cannot describe a boolean. A
        /// value/label list keeps each value converted to the file's type, dropping (and naming in
        /// <paramref name="problem"/>) any that cannot be. Null when no option is usable.
        /// </summary>
        public static List<ConfigDisplayOption> ResolveOptions(ConfigSettingEntry setting, JToken current, out string problem)
        {
            problem = null;
            if (setting?.Options == null || setting.Options.Count == 0) return null;

            JTokenType type = current?.Type ?? JTokenType.Null;
            if (!IsScalar(type))
            {
                problem = "options need a text, number or true/false value, not " + TypeName(type) + "; options ignored";
                return null;
            }

            List<ConfigDisplayOption> result = new List<ConfigDisplayOption>();

            if (setting.OptionsArePlain)
            {
                for (int i = 0; i < setting.Options.Count; i++)
                {
                    string label = setting.Options[i].Label ?? "";
                    JToken value;
                    switch (type)
                    {
                        case JTokenType.String: value = new JValue(label); break;
                        case JTokenType.Integer: value = new JValue((long)i); break;
                        case JTokenType.Float: value = new JValue((double)i); break;
                        default:
                            problem = "a list of names needs a text or number value, not " + TypeName(type) + "; options ignored";
                            return null;
                    }

                    result.Add(new ConfigDisplayOption { Value = value, Label = label });
                }

                return result;
            }

            List<string> dropped = new List<string>();
            foreach (ConfigOptionEntry option in setting.Options)
            {
                if (option?.Value != null && ConfigValueRules.TryCoerce(current, option.Value, out JToken stored, out _))
                {
                    result.Add(new ConfigDisplayOption { Value = stored, Label = option.Label ?? ConfigDeclarationParser.DisplayText(stored) });
                }
                else
                {
                    dropped.Add(option?.Label ?? "?");
                }
            }

            if (dropped.Count > 0)
            {
                problem = "option(s) " + string.Join(", ", dropped) + " cannot be stored as " + TypeName(type) + "; left out";
            }

            return result.Count > 0 ? result : null;
        }

        private static bool IsScalar(JTokenType type)
        {
            return type == JTokenType.String || type == JTokenType.Integer || type == JTokenType.Float || type == JTokenType.Boolean;
        }

        private static string DefaultTitle(ConfigPath path)
        {
            ConfigPathSegment last = path?.Last;
            if (last == null) return "";
            return last.IsIndex ? path.ToString() : last.Key;
        }

        private static void Warn(ICollection<string> warnings, string line)
        {
            warnings?.Add(line);
        }
    }
}
