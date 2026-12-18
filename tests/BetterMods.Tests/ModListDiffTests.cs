using System.Collections.Generic;
using System.Text.Json;
using BetterMods.Diagnostics;
using Xunit;

namespace BetterMods.Tests
{
    public class ModListDiffTests
    {
        private static RecorderState State(string profileId, string profileName, params (string Id, string Ver)[] mods)
        {
            RecorderState state = new RecorderState { ProfileId = profileId, ProfileName = profileName };
            foreach ((string id, string ver) in mods) state.Mods[id] = ver;
            return state;
        }

        // ------------------------------------------------------------ ModListDiff

        [Fact]
        public void NoPrevious_FirstJoinEver_NoEvents()
        {
            Assert.Empty(ModListDiff.Compare(null, State("a", "A", ("x", "1")), 5));
            Assert.Empty(ModListDiff.Compare(State("a", "A"), null, 5));
        }

        [Fact]
        public void Unchanged_NoEvents()
        {
            Assert.Empty(ModListDiff.Compare(State("p", "P", ("x", "1"), ("y", "")), State("p", "Renamed", ("y", ""), ("x", "1")), 5));
        }

        [Fact]
        public void ProfileSwitch_First_ThenEnabledDisabledChanged_EachSortedById_AllStampedT()
        {
            RecorderState previous = State("a", "Creative", ("carryon", "1.10.2"), ("oldmod", "2.0.0"), ("zeta", "1"), ("alpha", "1"));
            RecorderState current = State("b", "Survival", ("carryon", "1.10.3"), ("newmod", "0.1.0"), ("betamod", ""), ("alpha", "2"));

            List<EventRecord> events = ModListDiff.Compare(previous, current, 1797604895000);

            Assert.Equal(
                new[] { "profile_switch", "mod_enabled", "mod_enabled", "mod_disabled", "mod_disabled", "mod_version_changed", "mod_version_changed" },
                events.ConvertAll(e => e.Name).ToArray());
            Assert.All(events, e => Assert.Equal(1797604895000, e.T));

            Assert.Equal("a", events[0].FromProfile.Id);
            Assert.Equal("Creative", events[0].FromProfile.Name);
            Assert.Equal("b", events[0].ToProfile.Id);

            Assert.Equal("betamod", events[1].ModId);
            Assert.Null(events[1].Ver);                   // "" = unknown, omitted
            Assert.Equal("newmod", events[2].ModId);
            Assert.Equal("0.1.0", events[2].Ver);
            Assert.Equal("oldmod", events[3].ModId);
            Assert.Equal("2.0.0", events[3].Ver);
            Assert.Equal("zeta", events[4].ModId);
            Assert.Equal("alpha", events[5].ModId);
            Assert.Equal("carryon", events[6].ModId);
            Assert.Equal("1.10.2", events[6].FromVer);
            Assert.Equal("1.10.3", events[6].ToVer);

            Assert.Equal(
                "{\"type\":\"event\",\"t\":1797604895000,\"name\":\"mod_disabled\",\"mod\":\"oldmod\",\"ver\":\"2.0.0\"}",
                DiagnosticsLineSerializer.ToLine(events[3]));
        }

        [Fact]
        public void ProfileSwitch_ComparesIdOnly_NullAndEmptyAreTheSame()
        {
            Assert.Empty(ModListDiff.Compare(State(null, null), State("", "x"), 1));

            List<EventRecord> events = ModListDiff.Compare(State(null, null), State("id", "Name"), 1);
            EventRecord e = Assert.Single(events);
            Assert.Equal(EventRecord.ProfileSwitch, e.Name);
            Assert.DoesNotContain("null", DiagnosticsLineSerializer.ToLine(e));
            Assert.Contains("\"from\":{}", DiagnosticsLineSerializer.ToLine(e));
        }

        // ------------------------------------------------------------ RecorderState

        [Fact]
        public void State_RoundTrip_SortedIds_Profile_Format()
        {
            RecorderState state = State("3b0c", "Survival \"main\" <é>", ("zeta", "1.0"), ("alpha", ""), ("carryon", "1.10.3"));

            string json = state.Serialize();
            RecorderState back = RecorderState.Parse(json);

            Assert.NotNull(back);
            Assert.Equal("3b0c", back.ProfileId);
            Assert.Equal("Survival \"main\" <é>", back.ProfileName);
            Assert.Equal(3, back.Mods.Count);
            Assert.Equal("1.10.3", back.Mods["carryon"]);
            Assert.Equal("", back.Mods["alpha"]);
            Assert.Equal(json, back.Serialize());

            using JsonDocument doc = JsonDocument.Parse(json);
            Assert.Equal(1, doc.RootElement.GetProperty("format").GetInt32());
            List<string> keys = new List<string>();
            foreach (JsonProperty p in doc.RootElement.GetProperty("mods").EnumerateObject()) keys.Add(p.Name);
            Assert.Equal(new[] { "alpha", "carryon", "zeta" }, keys.ToArray());
        }

        [Fact]
        public void State_NoProfile_NotWritten_ParsesAsNull()
        {
            string json = State(null, null, ("a", "1")).Serialize();

            Assert.DoesNotContain("profile", json);
            RecorderState back = RecorderState.Parse(json);
            Assert.Null(back.ProfileId);
            Assert.Null(back.ProfileName);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("not json")]
        [InlineData("[1,2]")]
        [InlineData("42")]
        [InlineData("\"text\"")]
        [InlineData("{\"mods\":{\"a\":\"1\"")]
        [InlineData("{\"mods\":")]
        public void Parse_Garbage_IsNull(string json)
        {
            Assert.Null(RecorderState.Parse(json));
        }

        [Fact]
        public void Parse_ToleratesOddShapes()
        {
            RecorderState empty = RecorderState.Parse("{}");
            Assert.NotNull(empty);
            Assert.Empty(empty.Mods);

            RecorderState odd = RecorderState.Parse("{\"mods\":[1,2],\"profile\":\"x\"}");
            Assert.NotNull(odd);
            Assert.Empty(odd.Mods);
            Assert.Null(odd.ProfileId);

            RecorderState mixed = RecorderState.Parse("{\"mods\":{\" CarryOn \":\"1.0\",\"\":\"x\",\"  \":\"y\",\"num\":5,\"nul\":null},\"profile\":{\"id\":7,\"name\":\"N\"}}");
            Assert.Equal(3, mixed.Mods.Count);
            Assert.Equal("1.0", mixed.Mods["carryon"]);
            Assert.Equal("", mixed.Mods["num"]);
            Assert.Equal("", mixed.Mods["nul"]);
            Assert.Null(mixed.ProfileId);
            Assert.Equal("N", mixed.ProfileName);
        }

        [Fact]
        public void FromJoin_NormalizesIds_SkipsNullAndBlank_NullVersionIsEmpty()
        {
            RecorderState state = RecorderState.FromJoin(new List<ModEntry>
            {
                new ModEntry { Id = " CarryOn ", Ver = "1.10.3", Side = "both" },
                null,
                new ModEntry { Id = "  ", Ver = "1" },
                new ModEntry { Id = "Game", Ver = null }
            }, new ProfileRef { Id = "p", Name = "P" });

            Assert.Equal(2, state.Mods.Count);
            Assert.Equal("1.10.3", state.Mods["carryon"]);
            Assert.Equal("", state.Mods["game"]);
            Assert.Equal("p", state.ProfileId);
            Assert.Equal("P", state.ProfileName);

            RecorderState none = RecorderState.FromJoin(null, null);
            Assert.Empty(none.Mods);
            Assert.Null(none.ProfileId);
        }
    }
}
