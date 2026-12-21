using System;
using System.Collections.Generic;
using BetterMods.Localization;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>
    /// Reads a mod's <c>bettermods-config.json</c> (format v1) into a <see cref="ConfigDeclarationFile"/>.
    /// <para>
    /// Pure and total: every problem is a line added to the caller's warnings list, never an
    /// exception. A declaration that cannot be read at all (malformed JSON, not an object, missing
    /// or unsupported <c>"format"</c>, no <c>"configs"</c> list) returns null and is ignored as a
    /// whole. Below that, damage stays local: a bad config entry is skipped, a bad setting is
    /// skipped, a bad optional field is dropped and the editor infers it. Unknown fields are
    /// ignored without a word, so later formats can add fields that v1 readers skip.
    /// </para>
    /// </summary>
    public static class ConfigDeclarationParser
    {
        /// <summary>
        /// Parses declaration text. <paramref name="source"/> names it in warnings (e.g.
        /// <c>mymod.zip!bettermods-config.json</c>). <paramref name="warnings"/> may be null.
        /// </summary>
        public static ConfigDeclarationFile Parse(string json, string source, ICollection<string> warnings)
        {
            string where = string.IsNullOrEmpty(source) ? "bettermods-config.json" : source;

            JObject root = null;
            string error = Tr.English(() => // for the log
            {
                root = ConfigJson.TryReadObject(json, keepComments: false, out _, out _, out string reason);
                return reason;
            });
            if (root == null)
            {
                Warn(warnings, where + ": ignored, not valid JSON (" + error + ")");
                return null;
            }

            JToken format = root["format"];
            if (format == null)
            {
                Warn(warnings, where + ": ignored, it has no \"format\" (this BetterMods reads format " + ConfigDeclarationFile.SupportedFormat + ")");
                return null;
            }

            if (format.Type != JTokenType.Integer || format.Value<long>() != ConfigDeclarationFile.SupportedFormat)
            {
                Warn(warnings, where + ": ignored, \"format\" is " + format.ToString(Newtonsoft.Json.Formatting.None)
                               + " and this BetterMods reads format " + ConfigDeclarationFile.SupportedFormat);
                return null;
            }

            if (root["configs"] is not JArray configs)
            {
                Warn(warnings, where + ": ignored, \"configs\" must be a list");
                return null;
            }

            List<ConfigDeclaration> result = new List<ConfigDeclaration>();
            HashSet<string> files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < configs.Count; i++)
            {
                string at = where + ": configs[" + i + "]";
                if (configs[i] is not JObject entry)
                {
                    Warn(warnings, at + " skipped, it is not an object");
                    continue;
                }

                ConfigDeclaration declaration = ParseConfig(entry, at, warnings);
                if (declaration == null) continue;

                if (!files.Add(declaration.File))
                {
                    Warn(warnings, at + " skipped, \"" + declaration.File + "\" is already declared above");
                    continue;
                }

                result.Add(declaration);
            }

            return new ConfigDeclarationFile
            {
                Format = ConfigDeclarationFile.SupportedFormat,
                Source = where,
                Configs = result
            };
        }

        /// <summary>
        /// The file name a declaration's <c>"file"</c> stands for: trimmed, with <c>.json</c> added
        /// when it has no extension. Null for an empty value or one with a directory part (slice 1
        /// edits only files directly in <c>ModConfig</c>).
        /// </summary>
        public static string NormalizeFileName(string file)
        {
            if (string.IsNullOrWhiteSpace(file)) return null;

            string trimmed = file.Trim();
            if (trimmed.IndexOf('/') >= 0 || trimmed.IndexOf('\\') >= 0 || trimmed == "." || trimmed == "..") return null;

            return System.IO.Path.HasExtension(trimmed) ? trimmed : trimmed + ".json";
        }

        private static ConfigDeclaration ParseConfig(JObject entry, string at, ICollection<string> warnings)
        {
            JToken fileToken = entry["file"];
            if (fileToken == null || fileToken.Type != JTokenType.String)
            {
                Warn(warnings, at + " skipped, it needs a \"file\" name");
                return null;
            }

            string file = NormalizeFileName(fileToken.Value<string>());
            if (file == null)
            {
                Warn(warnings, at + " skipped, \"file\" must be a file name in ModConfig, without folders");
                return null;
            }

            ConfigSide side = ConfigSide.Both;
            JToken sideToken = entry["side"];
            if (sideToken != null)
            {
                string text = sideToken.Type == JTokenType.String ? sideToken.Value<string>() : null;
                if (string.Equals(text, "client", StringComparison.OrdinalIgnoreCase)) side = ConfigSide.Client;
                else if (string.Equals(text, "server", StringComparison.OrdinalIgnoreCase)) side = ConfigSide.Server;
                else if (string.Equals(text, "both", StringComparison.OrdinalIgnoreCase)) side = ConfigSide.Both;
                else Warn(warnings, at + ": unknown \"side\" " + sideToken.ToString(Newtonsoft.Json.Formatting.None) + ", using \"both\"");
            }

            ConfigApplies applies = ConfigApplies.NextWorldLoad;
            JToken appliesToken = entry["applies"];
            if (appliesToken != null)
            {
                string text = appliesToken.Type == JTokenType.String ? appliesToken.Value<string>() : null;
                if (string.Equals(text, "live", StringComparison.OrdinalIgnoreCase)) applies = ConfigApplies.Live;
                else if (string.Equals(text, "nextWorldLoad", StringComparison.OrdinalIgnoreCase)) applies = ConfigApplies.NextWorldLoad;
                else Warn(warnings, at + ": unknown \"applies\" " + appliesToken.ToString(Newtonsoft.Json.Formatting.None) + ", using \"nextWorldLoad\"");
            }

            List<ConfigEntry> entries = new List<ConfigEntry>();
            JToken settingsToken = entry["settings"];
            if (settingsToken != null && settingsToken is not JArray)
            {
                Warn(warnings, at + ": \"settings\" must be a list; no settings declared");
            }
            else if (settingsToken is JArray settings)
            {
                for (int i = 0; i < settings.Count; i++)
                {
                    ConfigEntry parsed = ParseEntry(settings[i], at + ".settings[" + i + "]", warnings);
                    if (parsed != null) entries.Add(parsed);
                }
            }

            return new ConfigDeclaration
            {
                File = file,
                Side = side,
                Applies = applies,
                Entries = entries
            };
        }

        private static ConfigEntry ParseEntry(JToken token, string at, ICollection<string> warnings)
        {
            if (token is not JObject entry)
            {
                Warn(warnings, at + " skipped, it is not an object");
                return null;
            }

            JToken heading = entry["heading"];
            if (heading != null)
            {
                if (heading.Type != JTokenType.String || string.IsNullOrWhiteSpace(heading.Value<string>()))
                {
                    Warn(warnings, at + " skipped, \"heading\" must be non-empty text");
                    return null;
                }

                if (entry["path"] != null) Warn(warnings, at + ": has both \"heading\" and \"path\"; read as a heading");
                return new ConfigHeadingEntry { Title = heading.Value<string>() };
            }

            JToken pathToken = entry["path"];
            if (pathToken == null || pathToken.Type != JTokenType.String)
            {
                Warn(warnings, at + " skipped, a setting needs a \"path\" (or use \"heading\")");
                return null;
            }

            string pathText = pathToken.Value<string>();
            if (!ConfigPath.TryParse(pathText, out ConfigPath path, out string pathError))
            {
                Warn(warnings, at + " skipped, bad \"path\" \"" + pathText + "\": " + pathError);
                return null;
            }

            string label = "\"" + pathText + "\"";
            double? min = Number(entry, "min", at, label, warnings);
            double? max = Number(entry, "max", at, label, warnings);
            double? step = Number(entry, "step", at, label, warnings);

            if (min.HasValue && max.HasValue && min.Value > max.Value)
            {
                Warn(warnings, at + " " + label + ": \"min\" is above \"max\"; both ignored");
                min = null;
                max = null;
            }

            if (step.HasValue && !(step.Value > 0))
            {
                Warn(warnings, at + " " + label + ": \"step\" must be above 0; ignored");
                step = null;
            }

            List<ConfigOptionEntry> options = ParseOptions(entry["options"], at, label, warnings, out bool plain);

            ConfigControl? control = null;
            JToken controlToken = entry["control"];
            if (controlToken != null)
            {
                control = ParseControl(controlToken);
                if (control == null)
                {
                    Warn(warnings, at + " " + label + ": unknown \"control\" " + controlToken.ToString(Newtonsoft.Json.Formatting.None)
                                   + " (switch, slider, number, text, dropdown or list); inferring one");
                }
            }

            bool hidden = false;
            JToken hiddenToken = entry["hidden"];
            if (hiddenToken != null)
            {
                if (hiddenToken.Type == JTokenType.Boolean) hidden = hiddenToken.Value<bool>();
                else Warn(warnings, at + " " + label + ": \"hidden\" must be true or false; ignored");
            }

            return new ConfigSettingEntry
            {
                PathText = pathText,
                Path = path,
                Title = Text(entry, "title", at, label, warnings),
                Description = Text(entry, "description", at, label, warnings),
                Min = min,
                Max = max,
                Step = step,
                Default = entry["default"]?.DeepClone(),
                Options = options,
                OptionsArePlain = plain,
                Control = control,
                Hidden = hidden
            };
        }

        /// <summary>A declarable control name (case-insensitive), or null.</summary>
        public static ConfigControl? ParseControl(JToken token)
        {
            if (token == null || token.Type != JTokenType.String) return null;

            switch (token.Value<string>()?.Trim().ToLowerInvariant())
            {
                case "switch": return ConfigControl.Switch;
                case "slider": return ConfigControl.Slider;
                case "number": return ConfigControl.Number;
                case "text": return ConfigControl.Text;
                case "dropdown": return ConfigControl.Dropdown;
                case "list": return ConfigControl.List;
                default: return null;
            }
        }

        private static List<ConfigOptionEntry> ParseOptions(JToken token, string at, string label, ICollection<string> warnings, out bool plain)
        {
            plain = false;
            if (token == null) return null;

            if (token is not JArray array || array.Count == 0)
            {
                Warn(warnings, at + " " + label + ": \"options\" must be a non-empty list; ignored");
                return null;
            }

            bool allStrings = true;
            bool allObjects = true;
            foreach (JToken item in array)
            {
                if (item.Type != JTokenType.String) allStrings = false;
                if (item is not JObject obj || obj["value"] == null) allObjects = false;
            }

            List<ConfigOptionEntry> result = new List<ConfigOptionEntry>();

            if (allStrings)
            {
                plain = true;
                foreach (JToken item in array) result.Add(new ConfigOptionEntry { Label = item.Value<string>() });
                return result;
            }

            if (allObjects)
            {
                foreach (JToken item in array)
                {
                    JObject obj = (JObject)item;
                    JToken value = obj["value"].DeepClone();
                    JToken labelToken = obj["label"];
                    string text = labelToken != null && labelToken.Type == JTokenType.String
                        ? labelToken.Value<string>()
                        : DisplayText(value);
                    result.Add(new ConfigOptionEntry { Value = value, Label = text });
                }

                return result;
            }

            Warn(warnings, at + " " + label + ": \"options\" must be all text, or all {\"value\", \"label\"} objects; ignored");
            return null;
        }

        /// <summary>A value as an option label: a string unquoted, anything else as compact JSON.</summary>
        public static string DisplayText(JToken value)
        {
            if (value == null) return "";
            return value.Type == JTokenType.String ? value.Value<string>() : value.ToString(Newtonsoft.Json.Formatting.None);
        }

        private static double? Number(JObject entry, string name, string at, string label, ICollection<string> warnings)
        {
            JToken token = entry[name];
            if (token == null) return null;

            if (token.Type == JTokenType.Integer || token.Type == JTokenType.Float)
            {
                double value = token.Value<double>();
                if (!double.IsNaN(value) && !double.IsInfinity(value)) return value;
            }

            Warn(warnings, at + " " + label + ": \"" + name + "\" must be a number; ignored");
            return null;
        }

        private static string Text(JObject entry, string name, string at, string label, ICollection<string> warnings)
        {
            JToken token = entry[name];
            if (token == null) return null;
            if (token.Type == JTokenType.String) return token.Value<string>();

            Warn(warnings, at + " " + label + ": \"" + name + "\" must be text; ignored");
            return null;
        }

        private static void Warn(ICollection<string> warnings, string line)
        {
            warnings?.Add(line);
        }
    }
}
