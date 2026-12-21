using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Config;
using BetterMods.Diagnostics;
using BetterMods.Profiles;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// "Settings" on BetterMods' own card (<see cref="OwnSettings"/>), alone and through the
    /// <see cref="ConfigFileSession"/> the editor uses.
    /// </summary>
    public class OwnSettingsTests
    {
        // ---------------------------------------------------------------- helpers

        private const string Site = "mods.vintagestory.at";

        private static readonly string[] Keys =
        {
            "AllowEarlyLoad", "TrustedLinkHosts",
            "Diagnostics.Enabled", "Diagnostics.MaxDiskMB", "Diagnostics.SlowCallMs", "Diagnostics.RecordHardware"
        };

        /// <summary>A config as a player has it, with a key this build does not know and out-of-range raw numbers.</summary>
        private static BetterModsConfig Config()
        {
            return new BetterModsConfig
            {
                Version = 8,
                ActiveProfileId = "p1",
                SavegameBindings = { new SavegameBinding { SavegameId = "guid-1", ProfileId = "p1", ModList = new List<string> { "a@1.0.0" } } },
                LastAppliedClientDisabled = new List<string> { "b@2.0.0" },
                TrustedLinkHosts = new List<string> { Site },
                Diagnostics = new DiagnosticsSettings { MaxDiskMB = 99999, SlowCallMs = -3 },
                UnknownKeys = new Dictionary<string, JToken> { ["FutureKey"] = new JObject { ["a"] = 1 } }
            };
        }

        private static JObject Json(BetterModsConfig config) => JObject.Parse(JsonConvert.SerializeObject(config));

        private static JToken At(JObject values, string key) => ConfigSessionFakes.P(key).Resolve(values);

        private static JArray List(params string[] items) => new JArray(items.Select(item => new JValue(item)));

        private static List<ConfigDisplaySetting> Settings() => OwnSettings.Model().Items.OfType<ConfigDisplaySetting>().ToList();

        private static ConfigDisplaySetting Setting(string key) => Settings().Single(s => s.Path.ToString() == key);

        /// <summary>A checked value for <paramref name="key"/>, the editor having shown what <paramref name="config"/> holds now.</summary>
        private static KeyValuePair<ConfigSettingEdit, JToken> Write(BetterModsConfig config, string key, JToken value)
        {
            return new KeyValuePair<ConfigSettingEdit, JToken>(new ConfigSettingEdit(Setting(key), At(OwnSettings.Read(config), key)), value);
        }

        /// <summary>The group over an in-memory config, driven the way <c>Gui\ConfigEditor</c> does.</summary>
        private sealed class Editor
        {
            private readonly ConfigFileGroup group;

            public readonly BetterModsConfig Config;
            public readonly ConfigFileSession File;
            public int Saves;
            public string FailSave;
            public bool Unreadable;

            public Editor(BetterModsConfig config, bool unreadable = false)
            {
                Config = config;
                Unreadable = unreadable;
                group = OwnSettings.Group(() => Unreadable ? null : OwnSettings.Read(Config), Store);
                File = new ConfigFileSession(Assert.Single(group.Files)) { SavedLine = group.Store.SavedText };
                File.Reopen(group.Store.Open);
            }

            public ConfigSettingEdit this[string key] => File.FindEdit(key);

            /// <summary>Plan and, when that is ready, commit. Gives the plan's step; the status tells how the commit went.</summary>
            public ConfigSaveStep Save()
            {
                ConfigSavePlan plan = File.PlanSave(group.Store.Open, askAboutComments: true);
                if (plan.Step == ConfigSaveStep.Ready)
                {
                    bool saved = File.Commit(plan,
                        (ConfigFileEntry entry, ConfigDocument document, out string error) => group.Store.Save(plan.Writes, out error),
                        group.Store.Open);
                    Assert.Equal(FailSave == null, saved);
                }

                return plan.Step;
            }

            private bool Store(IReadOnlyList<KeyValuePair<ConfigSettingEdit, JToken>> writes, out string error)
            {
                Saves++;
                error = FailSave;
                if (error != null) return false;

                OwnSettings.Apply(Config, writes);
                return true;
            }
        }

        // ---------------------------------------------------------------- Read

        [Fact]
        public void Read_GivesExactlyTheSixValues()
        {
            BetterModsConfig config = Config();
            config.AllowEarlyLoad = false;
            config.Diagnostics = new DiagnosticsSettings { Enabled = true, MaxDiskMB = 200, SlowCallMs = 20, RecordHardware = false };

            JObject expected = JObject.Parse("{\"AllowEarlyLoad\": false, \"TrustedLinkHosts\": [\"" + Site + "\"], " +
                                             "\"Diagnostics\": {\"Enabled\": true, \"MaxDiskMB\": 200, \"SlowCallMs\": 20, \"RecordHardware\": false}}");
            Assert.Equal(expected.ToString(), OwnSettings.Read(config).ToString());
        }

        [Fact]
        public void Read_NullConfigListOrDiagnostics_AreTheDefaults()
        {
            string defaults = OwnSettings.Read(new BetterModsConfig()).ToString();

            Assert.Equal(defaults, OwnSettings.Read(null).ToString());
            Assert.Equal(defaults, OwnSettings.Read(new BetterModsConfig { TrustedLinkHosts = null, Diagnostics = null }).ToString());
        }

        [Theory]
        [InlineData(0, -5, 50, 50)]
        [InlineData(4, 1, 5, 1)]
        [InlineData(10241, 60001, 10240, 60000)]
        public void Read_OutOfRangeNumbers_AreWhatTheRecorderUses(int disk, int slow, int shownDisk, int shownSlow)
        {
            BetterModsConfig config = new BetterModsConfig { Diagnostics = new DiagnosticsSettings { MaxDiskMB = disk, SlowCallMs = slow } };
            JObject values = OwnSettings.Read(config);

            Assert.Equal(shownDisk, (int)At(values, OwnSettings.MaxDiskMBKey));
            Assert.Equal(shownSlow, (int)At(values, OwnSettings.SlowCallMsKey));
            Assert.Equal(disk, config.Diagnostics.MaxDiskMB); // a copy: the config itself is not tidied up
        }

        // ---------------------------------------------------------------- Apply

        [Theory]
        [InlineData("AllowEarlyLoad", "false")]
        [InlineData("TrustedLinkHosts", "[\"example.com\"]")]
        [InlineData("Diagnostics.Enabled", "true")]
        [InlineData("Diagnostics.MaxDiskMB", "120")]
        [InlineData("Diagnostics.SlowCallMs", "75")]
        [InlineData("Diagnostics.RecordHardware", "false")]
        public void Apply_OneOption_ChangesOnlyThatKeyOfTheFile(string key, string json)
        {
            BetterModsConfig config = Config();
            JToken value = JToken.Parse(json);
            JObject expected = Json(config);
            Assert.False(JToken.DeepEquals(value, At(expected, key)));
            At(expected, key).Replace(value);

            OwnSettings.Apply(config, new[] { Write(config, key, value) });

            // The whole file: version, profile, bindings, baseline, unknown keys and the raw out-of-range numbers too.
            Assert.Equal(expected.ToString(), Json(config).ToString());
        }

        [Fact]
        public void Apply_ReplacesTheListAndTheDiagnostics_SoTheOldOnesCanBePutBack()
        {
            BetterModsConfig config = Config();
            string before = Json(config).ToString();
            List<string> hosts = config.TrustedLinkHosts;
            DiagnosticsSettings diagnostics = config.Diagnostics;

            OwnSettings.Apply(config, new[]
            {
                Write(config, OwnSettings.TrustedLinkHostsKey, List("example.com")),
                Write(config, OwnSettings.EnabledKey, true),
                Write(config, OwnSettings.SlowCallMsKey, 75)
            });

            Assert.NotSame(hosts, config.TrustedLinkHosts);
            Assert.NotSame(diagnostics, config.Diagnostics);
            Assert.True(config.Diagnostics.Enabled);
            Assert.Equal(75, config.Diagnostics.SlowCallMs);

            config.TrustedLinkHosts = hosts;
            config.Diagnostics = diagnostics;
            Assert.Equal(before, Json(config).ToString());
        }

        [Fact]
        public void Apply_NullListAndDiagnostics_StartFromTheDefaults()
        {
            BetterModsConfig config = new BetterModsConfig { TrustedLinkHosts = null, Diagnostics = null };

            OwnSettings.Apply(config, new[]
            {
                Write(config, OwnSettings.TrustedLinkHostsKey, List(Site)),
                Write(config, OwnSettings.EnabledKey, true)
            });

            Assert.Equal(new[] { Site }, config.TrustedLinkHosts);
            Assert.True(config.Diagnostics.Enabled);
            Assert.Equal(DiagnosticsSettings.DefaultMaxDiskMB, config.Diagnostics.MaxDiskMB);
            Assert.True(config.Diagnostics.RecordHardware);
        }

        [Fact]
        public void Apply_OneValueDoesNotConvert_NothingIsAssigned()
        {
            BetterModsConfig config = Config();
            string before = Json(config).ToString();

            Assert.ThrowsAny<Exception>(() => OwnSettings.Apply(config, new[]
            {
                Write(config, OwnSettings.AllowEarlyLoadKey, false),
                Write(config, OwnSettings.TrustedLinkHostsKey, List("example.com")),
                Write(config, OwnSettings.EnabledKey, true),
                Write(config, OwnSettings.SlowCallMsKey, "soon")
            }));

            Assert.Equal(before, Json(config).ToString());
        }

        [Fact]
        public void Apply_ASettingThatIsNotOneOfTheSix_IsNeverWritten()
        {
            BetterModsConfig config = Config();
            string before = Json(config).ToString();
            ConfigDisplaySetting other = new ConfigDisplaySetting { Path = ConfigSessionFakes.P("ActiveProfileId"), Control = ConfigControl.Text };

            OwnSettings.Apply(config, new[] { new KeyValuePair<ConfigSettingEdit, JToken>(new ConfigSettingEdit(other, "p1"), "p2") });

            Assert.Equal(before, Json(config).ToString());
        }

        // ---------------------------------------------------------------- MergeHosts

        [Theory]
        [InlineData("a b", "a b c", "a b", "a b c")]   // added
        [InlineData("a b", "b", "a b", "b")]           // removed
        [InlineData("a b", "", "a b", "")]             // all removed
        [InlineData("a b", "a b", "a b x", "a b x")]   // "Always trust" meanwhile
        [InlineData("a b", "b c", "a b x", "b c x")]   // all three
        [InlineData("a", "a x", "a x", "a x")]         // the same one added on both sides
        [InlineData(null, null, null, "")]
        public void MergeHosts(string shown, string edited, string current, string expected)
        {
            static string[] Split(string text) => text?.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            Assert.Equal(Split(expected), OwnSettings.MergeHosts(Split(shown), Split(edited), Split(current)));
        }

        // ---------------------------------------------------------------- CheckHosts

        [Fact]
        public void CheckHosts_TrimsLowersAndDropsEmptyAndDuplicateEntries()
        {
            JArray typed = List(" Mods.VintageStory.AT ", "", "   ", null, "example.com", "MODS.vintagestory.at", "a-b.example.com");

            Assert.True(OwnSettings.CheckHosts(typed, out JToken accepted, out string error));

            Assert.Null(error);
            Assert.Equal(new[] { Site, "example.com", "a-b.example.com" }, accepted.Select(t => (string)t));
        }

        [Fact]
        public void CheckHosts_AnEmptyListIsFine()
        {
            Assert.True(OwnSettings.CheckHosts(new JArray(), out JToken accepted, out _));
            Assert.Empty(Assert.IsType<JArray>(accepted));
        }

        [Theory]
        [InlineData("https://mods.vintagestory.at")]
        [InlineData("mods.vintagestory.at/show/mod/1")]
        [InlineData("mods.vintagestory.at:443")]
        [InlineData("user@mods.vintagestory.at")]
        [InlineData("192.168.0.1")]
        [InlineData("[::1]")]
        [InlineData("*.vintagestory.at")]
        [InlineData("Localhost")]
        [InlineData("mods.vintagestory.at.")]
        [InlineData("mods vintagestory.at")]
        [InlineData("b\u00fccher.example")]
        public void CheckHosts_RefusesWhatIsNoSiteName_AndNamesIt(string entry)
        {
            Assert.False(OwnSettings.CheckHosts(List(Site, entry), out JToken accepted, out string error));

            Assert.Null(accepted);
            Assert.Equal("\"" + entry + "\" is not a site name like mods.vintagestory.at", error);
        }

        [Fact]
        public void CheckHosts_AVeryLongEntryIsCutInTheError()
        {
            Assert.False(OwnSettings.CheckHosts(List(new string('x', 5000)), out _, out string error));
            Assert.Equal("\"" + new string('x', 37) + "...\" is not a site name like mods.vintagestory.at", error);
        }

        // ---------------------------------------------------------------- SavedText

        [Theory]
        [InlineData("Saved.", "TrustedLinkHosts")]
        [InlineData("Saved. Changes take effect the next time the game starts.", "TrustedLinkHosts", "Diagnostics.Enabled")]
        [InlineData("Saved. Changes take effect the next time the game starts.", "AllowEarlyLoad", "Diagnostics.MaxDiskMB")]
        public void SavedText_OnlyTheSiteListWorksAtOnce(string expected, params string[] keys)
        {
            BetterModsConfig config = Config();
            ConfigSavePlan plan = new ConfigSavePlan { Step = ConfigSaveStep.Ready, Writes = keys.Select(key => Write(config, key, null)).ToList() };

            Assert.Equal(expected, OwnSettings.SavedText(plan));
        }

        // ---------------------------------------------------------------- Model

        [Fact]
        public void Model_SixSettingsUnderTwoHeadings_InOrder()
        {
            Assert.Equal(new[] { "# General", Keys[0], Keys[1], "# Diagnostics", Keys[2], Keys[3], Keys[4], Keys[5] },
                OwnSettings.Model().Items.Select(i => i is ConfigDisplayHeading heading ? "# " + heading.Title : ((ConfigDisplaySetting)i).Path.ToString()));
            Assert.Equal(new[] { ConfigControl.Switch, ConfigControl.List, ConfigControl.Switch, ConfigControl.Number, ConfigControl.Number, ConfigControl.Switch },
                Settings().Select(s => s.Control));

            Assert.All(Settings(), s => Assert.False(string.IsNullOrWhiteSpace(s.Title) || string.IsNullOrWhiteSpace(s.Description)));
            Assert.Equal(6, Settings().Select(s => s.Title).Distinct().Count());
            Assert.All(Settings(), s => Assert.Equal(s.Path.ToString() == OwnSettings.TrustedLinkHostsKey, s.Check != null));
        }

        /// <summary>Every key is a real one of <c>bettermods.json</c> (also after a rename) and its default the one of a new config.</summary>
        [Fact]
        public void Model_KeysAndDefaultsAreThoseOfTheConfigFile()
        {
            JObject file = Json(new BetterModsConfig());
            JObject read = OwnSettings.Read(new BetterModsConfig());

            foreach (ConfigDisplaySetting setting in Settings())
            {
                string key = setting.Path.ToString();
                JToken stored = setting.Path.Resolve(file);
                Assert.True(stored != null, key + " is not in bettermods.json");
                Assert.True(JToken.DeepEquals(stored, setting.Default), key + ": " + stored + " in a new file, default " + setting.Default);
                Assert.True(JToken.DeepEquals(stored, setting.Path.Resolve(read)), key + ": Read");
                Assert.Equal(stored.Type, setting.ValueType);
                Assert.Equal(setting.Control, new ConfigSettingEdit(setting, stored).Control); // no fallback control
            }
        }

        [Fact]
        public void Model_RangesAreTheRecorders()
        {
            ConfigDisplaySetting disk = Setting(OwnSettings.MaxDiskMBKey);
            Assert.Equal(DiagnosticsSettings.MinMaxDiskMB, disk.Min);
            Assert.Equal(DiagnosticsSettings.MaxMaxDiskMB, disk.Max);

            ConfigDisplaySetting slow = Setting(OwnSettings.SlowCallMsKey);
            Assert.Equal(DiagnosticsSettings.MinSlowCallMs, slow.Min);
            Assert.Equal(DiagnosticsSettings.MaxSlowCallMs, slow.Max);
        }

        // ---------------------------------------------------------------- Group, through the editor's session

        [Fact]
        public void Group_OpensTheSixSettings_AlsoOnAServer()
        {
            Editor editor = new Editor(Config());

            Assert.Null(editor.File.OpenError);
            Assert.Equal(Keys, editor.File.Edits.Select(e => e.Setting.Path.ToString()));
            Assert.Equal(Site, editor[OwnSettings.TrustedLinkHostsKey].Text);
            Assert.False(editor.File.HasChanges);
            Assert.False(editor.File.IsReadOnly(remoteServer: true));
        }

        [Fact]
        public void Group_NoChange_SavesNothing()
        {
            Editor editor = new Editor(Config());

            Assert.Equal(ConfigSaveStep.NoChanges, editor.Save());
            Assert.Equal(0, editor.Saves);
            Assert.Equal("No changes to save.", editor.File.Status);
        }

        [Theory]
        [InlineData("Diagnostics.MaxDiskMB", "4", "must be between 5 and 10240")]
        [InlineData("Diagnostics.MaxDiskMB", "10241", "must be between 5 and 10240")]
        [InlineData("Diagnostics.MaxDiskMB", "5.5", "must be a whole number")]
        [InlineData("Diagnostics.SlowCallMs", "0", "must be between 1 and 60000")]
        [InlineData("Diagnostics.SlowCallMs", "60001", "must be between 1 and 60000")]
        [InlineData("TrustedLinkHosts", "example.com, https://example.com", "\"https://example.com\" is not a site name like mods.vintagestory.at")]
        public void Group_OneBadValue_SavesNothing_NotEvenTheGoodOnes(string key, string text, string expected)
        {
            Editor editor = new Editor(Config());
            string before = Json(editor.Config).ToString();
            editor[OwnSettings.AllowEarlyLoadKey].Value = false;
            editor[key].Text = text;

            Assert.Equal(ConfigSaveStep.Invalid, editor.Save());

            Assert.Equal(expected, editor[key].Error);
            Assert.Equal(ConfigStatusKind.Error, editor.File.StatusKind);
            Assert.Equal(text, editor[key].Text);
            Assert.Equal(0, editor.Saves);
            Assert.Equal(before, Json(editor.Config).ToString());
        }

        [Fact]
        public void Group_Success_StoresTheTidiedValues_AndReadsThemAgain()
        {
            Editor editor = new Editor(Config());
            editor[OwnSettings.TrustedLinkHostsKey].Text = "Example.COM,, " + Site + ", example.com";
            editor[OwnSettings.MaxDiskMBKey].Text = "5";

            Assert.Equal(ConfigSaveStep.Ready, editor.Save());

            Assert.Equal(1, editor.Saves);
            Assert.Equal(new[] { "example.com", Site }, editor.Config.TrustedLinkHosts);
            Assert.Equal(5, editor.Config.Diagnostics.MaxDiskMB);
            Assert.Equal(-3, editor.Config.Diagnostics.SlowCallMs); // shown as 50, not edited: stays as it was

            Assert.Equal(ConfigStatusKind.Success, editor.File.StatusKind);
            Assert.Equal("Saved. Changes take effect the next time the game starts.", editor.File.Status);
            Assert.Equal("example.com, " + Site, editor[OwnSettings.TrustedLinkHostsKey].Text);
            Assert.False(editor.File.HasChanges);
        }

        [Fact]
        public void Group_ResetSiteList_EmptiesIt_AndSaysOnlySaved()
        {
            Editor editor = new Editor(Config());
            editor[OwnSettings.TrustedLinkHostsKey].ResetToDefault();

            Assert.Equal(ConfigSaveStep.Ready, editor.Save());

            Assert.Empty(editor.Config.TrustedLinkHosts);
            Assert.Equal("Saved.", editor.File.Status);
        }

        [Fact]
        public void Group_FailedSave_KeepsTheEdits_SaysWhy_AndCanBeRepeated()
        {
            Editor editor = new Editor(Config()) { FailSave = "disk full" };
            editor[OwnSettings.TrustedLinkHostsKey].Text = "example.com";
            editor[OwnSettings.EnabledKey].Value = true;

            Assert.Equal(ConfigSaveStep.Ready, editor.Save());

            Assert.Equal(1, editor.Saves);
            Assert.Equal(ConfigStatusKind.Error, editor.File.StatusKind);
            Assert.Equal("Could not save: disk full", editor.File.Status);
            Assert.Equal("example.com", editor[OwnSettings.TrustedLinkHostsKey].Text);
            Assert.True((bool)editor[OwnSettings.EnabledKey].Value);
            Assert.True(editor.File.HasChanges);

            editor.FailSave = null;
            Assert.Equal(ConfigSaveStep.Ready, editor.Save());
            Assert.Equal(ConfigStatusKind.Success, editor.File.StatusKind);
            Assert.Equal(new[] { "example.com" }, editor.Config.TrustedLinkHosts);
            Assert.True(editor.Config.Diagnostics.Enabled);
        }

        [Fact]
        public void Group_NothingToRead_IsAnError_WhenOpeningAndWhenSaving()
        {
            Editor closed = new Editor(Config(), unreadable: true);
            Assert.Null(closed.File.Document);
            Assert.Empty(closed.File.Edits);
            Assert.False(string.IsNullOrEmpty(closed.File.OpenError));

            Editor editor = new Editor(Config());
            editor[OwnSettings.SlowCallMsKey].Text = "75";
            editor.Unreadable = true;
            Assert.Equal(ConfigSaveStep.ReadFailed, editor.Save());
            Assert.Equal(ConfigStatusKind.Error, editor.File.StatusKind);
            Assert.Equal("75", editor[OwnSettings.SlowCallMsKey].Text);
            Assert.Equal(0, editor.Saves);
        }

        [Fact]
        public void Group_ChangesMadeElsewhereWhileOpen_Survive()
        {
            Editor editor = new Editor(Config());
            editor[OwnSettings.SlowCallMsKey].Text = "75";
            editor[OwnSettings.TrustedLinkHostsKey].Text = "example.com"; // one removed, one added

            editor.Config.Diagnostics.Enabled = true;                // the icon on the card
            editor.Config.TrustedLinkHosts.Add("elsewhere.example"); // "Always trust"
            editor.Config.ActiveProfileId = "p2";

            Assert.Equal(ConfigSaveStep.Ready, editor.Save());

            Assert.Equal(75, editor.Config.Diagnostics.SlowCallMs);
            Assert.True(editor.Config.Diagnostics.Enabled);
            Assert.Equal("p2", editor.Config.ActiveProfileId);
            Assert.Equal(new[] { "example.com", "elsewhere.example" }, editor.Config.TrustedLinkHosts);
            Assert.Equal("example.com, elsewhere.example", editor[OwnSettings.TrustedLinkHostsKey].Text);
            Assert.True((bool)editor[OwnSettings.EnabledKey].Value);
        }

        // ---------------------------------------------------------------- not a file: no tab

        /// <summary>
        /// The Settings window's tabs and the public API share <see cref="ModSettingsTabRules.Build"/> over the found
        /// files: <c>bettermods.json</c> is not among them, so BetterMods gets no tab.
        /// </summary>
        [Fact]
        public void OwnConfigFile_IsStillNotFound_AndBetterModsGetsNoTab()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write(ConfigDiscovery.OwnConfigFileName, Json(Config()).ToString());
            temp.Write("BetterMods\\hook.json", "{}");
            temp.Write("mymod.json", "{}");
            ModConfigSource[] mods =
            {
                new ModConfigSource { ModId = SharedModRule.ModId, Name = "BetterMods" },
                new ModConfigSource { ModId = "mymod", Name = "My Mod" }
            };

            List<ConfigFileGroup> groups = ConfigFileMatcher.Group(ConfigDiscovery.FindConfigFiles(temp.Path, null), mods, null);
            List<ModSettingsTab> tabs = ModSettingsTabRules.Build(groups, mods, ConfigDiscovery.FindFolderConfigFiles(temp.Path, null));

            Assert.Equal("mymod", Assert.Single(groups).ModId);
            Assert.Null(groups[0].Store); // a mod's files are read and saved as files
            Assert.Equal("mymod", Assert.Single(tabs).ModId);
        }
    }
}
