using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Diagnostics;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Updates;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>
    /// "Settings" on BetterMods' own card: the six options of <c>bettermods.json</c> a player may change, and
    /// nothing else in it. The config editor shows them like a mod's file, but there is no file behind it:
    /// <see cref="Group"/> reads and saves through <c>ProfileStore</c>, which holds the config in memory
    /// (<c>bettermods.json</c> itself stays out of <see cref="ConfigDiscovery"/>).
    /// <para>
    /// This is the whole list: a key not named here is never shown and never written.
    /// </para>
    /// <para>Pure.</para>
    /// </summary>
    public static class OwnSettings
    {
        private const string DiagnosticsObject = nameof(BetterModsConfig.Diagnostics);

        public const string AllowEarlyLoadKey = nameof(BetterModsConfig.AllowEarlyLoad);
        public const string TrustedLinkHostsKey = nameof(BetterModsConfig.TrustedLinkHosts);
        public const string EnabledKey = DiagnosticsObject + "." + nameof(DiagnosticsSettings.Enabled);
        public const string MaxDiskMBKey = DiagnosticsObject + "." + nameof(DiagnosticsSettings.MaxDiskMB);
        public const string SlowCallMsKey = DiagnosticsObject + "." + nameof(DiagnosticsSettings.SlowCallMs);
        public const string RecordHardwareKey = DiagnosticsObject + "." + nameof(DiagnosticsSettings.RecordHardware);

        /// <summary>
        /// What the card opens. <paramref name="read"/> gives the values (<see cref="Read"/>; null = could not
        /// be read, already logged) and <paramref name="save"/> stores the changed ones (<see cref="Apply"/>).
        /// </summary>
        public static ConfigFileGroup Group(Func<JObject> read, ConfigSaveValues save)
        {
            return new ConfigFileGroup
            {
                ModId = SharedModRule.ModId,
                Title = "BetterMods",
                Files = new[] { new ConfigFileEntry { FileName = "BetterMods' own settings" } }, // for log lines only
                Store = new ConfigValueStore
                {
                    Open = (ConfigFileEntry entry, out ConfigDocument document, out ConfigDisplayModel model, out string error) =>
                    {
                        document = null;
                        model = null;
                        error = null;

                        JObject values = read?.Invoke();
                        if (values == null) return false;

                        document = ConfigDocument.Parse(values.ToString(), out error);
                        if (document != null) model = Model();
                        return document != null;
                    },
                    Save = save,
                    SavedText = SavedText
                }
            };
        }

        /// <summary>The six values of <paramref name="config"/>, the way the rest of BetterMods reads them (null and out-of-range values resolved).</summary>
        public static JObject Read(BetterModsConfig config)
        {
            config ??= new BetterModsConfig();
            DiagnosticsSettings diagnostics = DiagnosticsSettings.Normalized(config.Diagnostics);

            return new JObject
            {
                [AllowEarlyLoadKey] = config.AllowEarlyLoad,
                [TrustedLinkHostsKey] = new JArray(config.TrustedLinkHosts ?? new List<string>()),
                [DiagnosticsObject] = new JObject
                {
                    [nameof(DiagnosticsSettings.Enabled)] = diagnostics.Enabled,
                    [nameof(DiagnosticsSettings.MaxDiskMB)] = diagnostics.MaxDiskMB,
                    [nameof(DiagnosticsSettings.SlowCallMs)] = diagnostics.SlowCallMs,
                    [nameof(DiagnosticsSettings.RecordHardware)] = diagnostics.RecordHardware
                }
            };
        }

        /// <summary>
        /// Puts the changed values into <paramref name="config"/>: only those in <paramref name="writes"/>, so a
        /// value changed elsewhere since the editor opened stays (for the site list: <see cref="MergeHosts"/>).
        /// The list and the diagnostics object are replaced, never edited in place, and nothing is assigned
        /// unless every value converts - so the caller can put the old ones back when saving fails.
        /// </summary>
        public static void Apply(BetterModsConfig config, IEnumerable<KeyValuePair<ConfigSettingEdit, JToken>> writes)
        {
            bool allowEarlyLoad = config.AllowEarlyLoad;
            List<string> hosts = config.TrustedLinkHosts;
            DiagnosticsSettings diagnostics = config.Diagnostics;

            foreach (KeyValuePair<ConfigSettingEdit, JToken> write in writes)
            {
                switch (KeyOf(write.Key))
                {
                    case AllowEarlyLoadKey:
                        allowEarlyLoad = (bool)write.Value;
                        break;
                    case TrustedLinkHostsKey:
                        hosts = MergeHosts(Texts(write.Key.Original), Texts(write.Value), hosts);
                        break;
                    case EnabledKey:
                        diagnostics = Copy(diagnostics);
                        diagnostics.Enabled = (bool)write.Value;
                        break;
                    case MaxDiskMBKey:
                        diagnostics = Copy(diagnostics);
                        diagnostics.MaxDiskMB = (int)write.Value;
                        break;
                    case SlowCallMsKey:
                        diagnostics = Copy(diagnostics);
                        diagnostics.SlowCallMs = (int)write.Value;
                        break;
                    case RecordHardwareKey:
                        diagnostics = Copy(diagnostics);
                        diagnostics.RecordHardware = (bool)write.Value;
                        break;
                }
            }

            config.AllowEarlyLoad = allowEarlyLoad;
            config.TrustedLinkHosts = hosts;
            config.Diagnostics = diagnostics;
        }

        /// <summary>
        /// The list the player saved (<paramref name="edited"/>), plus every site in <paramref name="current"/>
        /// that the editor never showed (<paramref name="shown"/>): "Always trust" added it while the editor
        /// was open.
        /// </summary>
        public static List<string> MergeHosts(IEnumerable<string> shown, IEnumerable<string> edited, IEnumerable<string> current)
        {
            List<string> merged = new List<string>(edited ?? Enumerable.Empty<string>());
            HashSet<string> known = new HashSet<string>(shown ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            foreach (string host in current ?? Enumerable.Empty<string>())
            {
                if (!known.Contains(host) && !merged.Contains(host)) merged.Add(host);
            }

            return merged;
        }

        /// <summary>
        /// The site list as it is stored: trimmed, lower case, no empty entry, no duplicate. An entry that is not
        /// a plain host name (<see cref="ModUpdateRules.IsTrustableHostName"/>, the rule "Always trust" uses)
        /// refuses the whole list with an error naming it.
        /// </summary>
        public static bool CheckHosts(JToken value, out JToken accepted, out string error)
        {
            accepted = null;
            error = null;

            List<string> hosts = new List<string>();
            foreach (string raw in Texts(value))
            {
                string host = raw?.Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(host) || hosts.Contains(host)) continue;

                if (!ModUpdateRules.IsTrustableHostName(host))
                {
                    // tr: {0} is what the player typed; mods.vintagestory.at is an example, keep it
                    error = Tr.T("\"{0}\" is not a site name like mods.vintagestory.at", ModUpdateRules.DisplayLine(raw, 40));
                    return false;
                }

                hosts.Add(host);
            }

            accepted = new JArray(hosts);
            return true;
        }

        /// <summary>The line after a save: the site list works at once, everything else is read when the game starts.</summary>
        public static string SavedText(ConfigSavePlan plan)
        {
            return plan.Writes.All(write => KeyOf(write.Key) == TrustedLinkHostsKey)
                ? Tr.T("Saved.")
                : Tr.T("Saved. Changes take effect the next time the game starts.");
        }

        /// <summary>The rows, in order. Built per opening, so the texts follow the language.</summary>
        public static ConfigDisplayModel Model()
        {
            BetterModsConfig defaults = new BetterModsConfig();

            return new ConfigDisplayModel
            {
                Declared = true,
                Side = ConfigSide.Client,
                Items = new ConfigDisplayItem[]
                {
                    new ConfigDisplayHeading { Title = Tr.T("General") }, // tr: heading over a group of settings
                    Switch(AllowEarlyLoadKey, defaults.AllowEarlyLoad,
                        Tr.T("Allow other mods to load early"), // tr: name of an on/off setting
                        Tr.T("Mods that support it start together with the game, not only when a world loads. Works when the game is started with the BetterMods shortcut. Takes effect the next time the game starts.")),
                    new ConfigDisplaySetting
                    {
                        Path = PathOf(TrustedLinkHostsKey),
                        // tr: name of a setting: web sites whose mod pages open in the browser without a question
                        Title = Tr.T("Sites opened without asking"),
                        Description = Tr.T("Mod pages on these sites open in your browser without a question. Example: mods.vintagestory.at. Takes effect at once."),
                        Control = ConfigControl.List,
                        Default = new JArray(),
                        Check = CheckHosts,
                        ValueType = JTokenType.Array,
                        Declared = true
                    },
                    new ConfigDisplayHeading { Title = Tr.T("Diagnostics") },
                    Switch(EnabledKey, defaults.Diagnostics.Enabled,
                        Tr.T("Record diagnostics"), // tr: name of an on/off setting
                        Tr.T("Records what the mods do while you play: tick times, slow calls, errors, frame rates. Nothing leaves this computer. Takes effect the next time the game starts.")),
                    Number(MaxDiskMBKey, DiagnosticsSettings.DefaultMaxDiskMB, DiagnosticsSettings.MinMaxDiskMB, DiagnosticsSettings.MaxMaxDiskMB,
                        Tr.T("Disk space limit (MB)"), // tr: name of a number setting
                        Tr.T("The most disk space the recordings may use. The oldest ones are deleted first. Takes effect the next time the game starts.")),
                    Number(SlowCallMsKey, DiagnosticsSettings.DefaultSlowCallMs, DiagnosticsSettings.MinSlowCallMs, DiagnosticsSettings.MaxSlowCallMs,
                        Tr.T("Slow call limit (ms)"), // tr: name of a number setting: from how many milliseconds a call into a mod counts as slow
                        Tr.T("A call into a mod that takes this long or longer is recorded as slow. Takes effect the next time the game starts.")),
                    Switch(RecordHardwareKey, defaults.Diagnostics.RecordHardware,
                        Tr.T("Record hardware details"), // tr: name of an on/off setting
                        Tr.T("Adds the operating system, processor, memory and graphics card to a recording. Takes effect the next time the game starts."))
                }
            };
        }

        // ---------------------------------------------------------------- helpers

        private static ConfigDisplaySetting Switch(string key, bool fallback, string title, string description)
        {
            return new ConfigDisplaySetting
            {
                Path = PathOf(key),
                Title = title,
                Description = description,
                Control = ConfigControl.Switch,
                Default = new JValue(fallback),
                ValueType = JTokenType.Boolean,
                Declared = true
            };
        }

        private static ConfigDisplaySetting Number(string key, int fallback, int min, int max, string title, string description)
        {
            return new ConfigDisplaySetting
            {
                Path = PathOf(key),
                Title = title,
                Description = description,
                Control = ConfigControl.Number,
                Min = min,
                Max = max,
                Default = new JValue(fallback),
                ValueType = JTokenType.Integer,
                Declared = true
            };
        }

        private static ConfigPath PathOf(string key)
        {
            ConfigPath path = ConfigPath.Root;
            foreach (string part in key.Split('.')) path = path.Append(part);
            return path;
        }

        private static string KeyOf(ConfigSettingEdit edit) => edit?.Setting?.Path?.ToString();

        private static IEnumerable<string> Texts(JToken list) => (list as JArray)?.Select(item => (string)item) ?? Enumerable.Empty<string>();

        private static DiagnosticsSettings Copy(DiagnosticsSettings source)
        {
            source ??= new DiagnosticsSettings();
            return new DiagnosticsSettings
            {
                Enabled = source.Enabled,
                MaxDiskMB = source.MaxDiskMB,
                SlowCallMs = source.SlowCallMs,
                RecordHardware = source.RecordHardware
            };
        }
    }
}
