using System.Linq;
using BetterMods.Profiles;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// <c>bettermods.json</c> and the per-profile files round trip through Newtonsoft the way the store
    /// loads and saves them (<c>JsonConvert.DeserializeObject</c> / <c>SerializeObject(..., Formatting.Indented)</c>):
    /// keys written by a newer build survive at every level, the game version and the per-file format
    /// version are kept, and schema 7 keeps profiles OUT of <c>bettermods.json</c> while still reading a
    /// v6 <c>Profiles</c> array for migration.
    /// </summary>
    public class BetterModsConfigRoundTripTests
    {
        /// <summary>The v6 layout: profiles inline, plus keys a newer build might have added.</summary>
        private const string V6File = @"{
  ""Version"": 6,
  ""Profiles"": [
    {
      ""Id"": ""p1"",
      ""Name"": ""Survival+"",
      ""DisabledMods"": [ ""carryon@1.8.0"", ""jsonpatch"" ],
      ""GameVersion"": ""1.23"",
      ""FutureProfileKey"": { ""nested"": [ 1, 2, 3 ] },
      ""FutureProfileFlag"": true
    },
    {
      ""Id"": ""p2"",
      ""Name"": ""Legacy"",
      ""DisabledMods"": []
    }
  ],
  ""ActiveProfileId"": ""p1"",
  ""SavegameBindings"": [
    {
      ""SavegameId"": ""guid-1"",
      ""ProfileId"": ""p1"",
      ""SaveFilePath"": ""C:/saves/a.vcdbs"",
      ""WorldName"": ""A"",
      ""ModList"": [ ""carryon@1.9.0"" ],
      ""FutureBindingKey"": ""kept""
    }
  ],
  ""TrustedLinkHosts"": [ ""mods.vintagestory.at"" ],
  ""FutureTopKey"": 42,
  ""FutureTopObject"": { ""a"": ""b"" }
}";

        /// <summary>A file from a NEWER build (schema 8): no profiles, extra keys at the top and in a binding.</summary>
        private const string V8File = @"{
  ""Version"": 8,
  ""ActiveProfileId"": ""p1"",
  ""SavegameBindings"": [
    { ""SavegameId"": ""guid-1"", ""ProfileId"": ""p1"", ""ModList"": null, ""FutureBindingKey"": ""kept"" }
  ],
  ""FutureTopKey"": 42,
  ""FutureTopObject"": { ""a"": ""b"" }
}";

        private static T RoundTrip<T>(string json)
        {
            T loaded = JsonConvert.DeserializeObject<T>(json);
            string saved = JsonConvert.SerializeObject(loaded, Formatting.Indented);
            return JsonConvert.DeserializeObject<T>(saved);
        }

        private static JObject Saved(object value) => JObject.Parse(JsonConvert.SerializeObject(value, Formatting.Indented));

        // ---------------------------------------------------------------- bettermods.json, schema 7

        [Fact]
        public void Schema7_NullProfiles_IsNotWritten()
        {
            BetterModsConfig config = new BetterModsConfig();
            Assert.Equal(7, BetterModsConfig.CurrentVersion);
            Assert.Equal(7, config.Version);
            Assert.Null(config.Profiles);

            JObject saved = Saved(config);
            Assert.False(saved.ContainsKey("Profiles"));
            Assert.Equal(7, (int)saved["Version"]);
        }

        [Fact]
        public void NewerConfig_UnknownKeys_SurviveAtEveryLevel()
        {
            BetterModsConfig loaded = JsonConvert.DeserializeObject<BetterModsConfig>(V8File);
            JObject saved = Saved(loaded);

            Assert.Equal(8, (int)saved["Version"]);
            Assert.False(saved.ContainsKey("Profiles"));
            Assert.Equal(42, (int)saved["FutureTopKey"]);
            Assert.Equal("b", (string)saved["FutureTopObject"]["a"]);
            Assert.Equal("kept", (string)saved["SavegameBindings"][0]["FutureBindingKey"]);

            // Known keys are not duplicated into the extension data.
            Assert.False(loaded.UnknownKeys.ContainsKey("SavegameBindings"));
            Assert.False(loaded.SavegameBindings[0].UnknownKeys.ContainsKey("ModList"));

            // And the extension data survives a second trip.
            BetterModsConfig back = RoundTrip<BetterModsConfig>(V8File);
            Assert.Equal(42, (int)back.UnknownKeys["FutureTopKey"]);
            Assert.Equal("kept", (string)back.SavegameBindings[0].UnknownKeys["FutureBindingKey"]);
        }

        // ---------------------------------------------------------------- bettermods.json, v6 legacy array

        [Fact]
        public void V6File_ProfilesArray_DeserialisesIntoTheLegacyArray()
        {
            BetterModsConfig config = JsonConvert.DeserializeObject<BetterModsConfig>(V6File);

            Assert.Equal(6, config.Version);
            Assert.NotNull(config.Profiles);
            Assert.Equal(new[] { "p1", "p2" }, config.Profiles.Select(p => p.Id));
            Assert.Equal("1.23", config.Profiles[0].GameVersion);
            Assert.Equal(new[] { "carryon@1.8.0", "jsonpatch" }, config.Profiles[0].DisabledMods);
            Assert.Equal("", config.Profiles[1].GameVersion);
            Assert.True(ProfileGameVersionRules.IsUnknown(config.Profiles[1].GameVersion));

            // A known key: it must not end up in UnknownKeys as well.
            Assert.False(config.UnknownKeys.ContainsKey("Profiles"));

            Assert.Equal("p1", config.ActiveProfileId);
            Assert.Equal(new[] { "carryon@1.9.0" }, config.SavegameBindings[0].ModList);
            Assert.Equal(new[] { "mods.vintagestory.at" }, config.TrustedLinkHosts);
        }

        [Fact]
        public void V6File_UnknownKeysInsideArrayProfiles_AreKept()
        {
            BetterModsConfig config = JsonConvert.DeserializeObject<BetterModsConfig>(V6File);
            ModProfile profile = config.Profiles[0];

            Assert.Equal(new[] { 1, 2, 3 }, profile.UnknownKeys["FutureProfileKey"]["nested"].Select(t => (int)t));
            Assert.True((bool)profile.UnknownKeys["FutureProfileFlag"]);
            Assert.False(profile.UnknownKeys.ContainsKey("GameVersion"));

            // A profile carried over into its own file keeps them.
            JObject file = Saved(profile);
            Assert.True((bool)file["FutureProfileFlag"]);
            Assert.Equal("1.23", (string)file["GameVersion"]);
        }

        [Fact]
        public void V6Array_WithoutFormatVersion_GetsTheDefault()
        {
            BetterModsConfig config = JsonConvert.DeserializeObject<BetterModsConfig>(V6File);
            Assert.Equal(ProfileFileRules.CurrentFormatVersion, config.Profiles[0].FormatVersion);
        }

        // ---------------------------------------------------------------- per-profile file

        [Fact]
        public void ProfileFile_UnknownKeysAndNewerFormatVersion_Survive()
        {
            const string json = @"{
  ""FormatVersion"": 9,
  ""Id"": ""p9"",
  ""Name"": ""From the future"",
  ""DisabledMods"": [ ""a@1.0.0"" ],
  ""GameVersion"": ""1.24"",
  ""FutureKey"": { ""x"": [ ""y"" ] },
  ""FutureNumber"": 3.5
}";
            ModProfile loaded = JsonConvert.DeserializeObject<ModProfile>(json);
            JObject saved = Saved(loaded);

            Assert.Equal(9, (int)saved["FormatVersion"]);
            Assert.Equal("y", (string)saved["FutureKey"]["x"][0]);
            Assert.Equal(3.5, (double)saved["FutureNumber"]);

            ModProfile back = RoundTrip<ModProfile>(json);
            Assert.Equal(9, back.FormatVersion);
            Assert.Equal("p9", back.Id);
            Assert.Equal("1.24", back.GameVersion);
            Assert.Equal(new[] { "a@1.0.0" }, back.DisabledMods);
            Assert.False(back.UnknownKeys.ContainsKey("FormatVersion"));
            Assert.Equal(9, ProfileFileRules.FormatVersionToWrite(back.FormatVersion));
        }

        [Fact]
        public void NewProfile_GameVersionAndFormatVersion_RoundTrip()
        {
            ModProfile profile = new ModProfile("Fresh", new[] { "a@1.0.0" }, "1.22");
            ModProfile back = RoundTrip<ModProfile>(JsonConvert.SerializeObject(profile, Formatting.Indented));

            Assert.Equal(ProfileFileRules.CurrentFormatVersion, back.FormatVersion);
            Assert.Equal("Fresh", back.Name);
            Assert.Equal("1.22", back.GameVersion);
            Assert.Equal(profile.Id, back.Id);
            Assert.Equal(new[] { "a@1.0.0" }, back.DisabledMods);
        }
    }
}
