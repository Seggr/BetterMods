using System;
using BetterMods.Profiling;
using Xunit;

namespace BetterMods.Tests
{
    public class ProfilerGroupRulesTests
    {
        [Theory]
        [InlineData("game")]
        [InlineData("survival")]
        [InlineData("creative")]
        [InlineData("essentials")]
        [InlineData("Survival")]
        [InlineData("GAME")]
        public void IsBaseGameModId_BaseGameIds_AnyCase(string id)
        {
            Assert.True(ProfilerGroupRules.IsBaseGameModId(id));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("mymod")]
        [InlineData("survivalplus")]
        [InlineData(" game")]
        public void IsBaseGameModId_Others_False(string id)
        {
            Assert.False(ProfilerGroupRules.IsBaseGameModId(id));
        }

        [Theory]
        [InlineData("VintagestoryLib")]
        [InlineData("VintagestoryAPI")]
        [InlineData("Vintagestory")]
        [InlineData("VintagestoryServer")]
        [InlineData("vintagestorylib")]
        [InlineData("VINTAGESTORYAPI")]
        public void IsEngineAssembly_EngineNames_AnyCase(string name)
        {
            Assert.True(ProfilerGroupRules.IsEngineAssembly(name));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("VSSurvivalMod")]
        [InlineData("VSEssentials")]
        [InlineData("BetterMods")]
        [InlineData("0Harmony")]
        public void IsEngineAssembly_Others_False(string name)
        {
            Assert.False(ProfilerGroupRules.IsEngineAssembly(name));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void KeyForMod_Blank_IsUnknown(string id)
        {
            Assert.Equal(ProfilerGroupRules.UnknownKey, ProfilerGroupRules.KeyForMod(id, false));
            Assert.Equal(ProfilerGroupRules.UnknownKey, ProfilerGroupRules.KeyForMod(id, true));
        }

        [Theory]
        [InlineData("game")]
        [InlineData("Survival")]
        [InlineData("creative")]
        [InlineData("ESSENTIALS")]
        public void KeyForMod_BaseGameId_IsBaseGame(string id)
        {
            Assert.Equal(ProfilerGroupRules.BaseGameKey, ProfilerGroupRules.KeyForMod(id, false));
        }

        [Fact]
        public void KeyForMod_CoreModFlag_IsBaseGame()
        {
            Assert.Equal(ProfilerGroupRules.BaseGameKey, ProfilerGroupRules.KeyForMod("somecoremod", true));
        }

        [Fact]
        public void KeyForMod_OtherId_TrimmedAndLowerCased()
        {
            Assert.Equal("mymod", ProfilerGroupRules.KeyForMod("mymod", false));
            Assert.Equal("mymod", ProfilerGroupRules.KeyForMod("  MyMod ", false));
            Assert.Equal(ProfilerGroupRules.KeyForMod("MYMOD", false), ProfilerGroupRules.KeyForMod("mymod", false));
        }

        [Fact]
        public void KeyForAssembly_MappedIdWinsOverEngineAssembly()
        {
            Assert.Equal("mymod", ProfilerGroupRules.KeyForAssembly("VintagestoryLib", "MyMod", false));
            Assert.Equal(ProfilerGroupRules.BaseGameKey, ProfilerGroupRules.KeyForAssembly("VintagestoryAPI", "survival", false));
            Assert.Equal(ProfilerGroupRules.BaseGameKey, ProfilerGroupRules.KeyForAssembly("Whatever", "x", true));
        }

        [Fact]
        public void KeyForAssembly_UnmappedEngineAssembly_IsEngine()
        {
            Assert.Equal(ProfilerGroupRules.EngineKey, ProfilerGroupRules.KeyForAssembly("VintagestoryLib", null, false));
            Assert.Equal(ProfilerGroupRules.EngineKey, ProfilerGroupRules.KeyForAssembly("vintagestoryserver", "", false));
            Assert.Equal(ProfilerGroupRules.EngineKey, ProfilerGroupRules.KeyForAssembly("Vintagestory", "   ", true));
        }

        [Fact]
        public void KeyForAssembly_NullOrUnmapped_IsUnknown()
        {
            Assert.Equal(ProfilerGroupRules.UnknownKey, ProfilerGroupRules.KeyForAssembly(null, null, false));
            Assert.Equal(ProfilerGroupRules.UnknownKey, ProfilerGroupRules.KeyForAssembly("SomeModAssembly", null, false));
            Assert.Equal(ProfilerGroupRules.UnknownKey, ProfilerGroupRules.KeyForAssembly("", null, true));
        }

        [Fact]
        public void IsSpecialKey_OnlyTheThreeKeys()
        {
            Assert.True(ProfilerGroupRules.IsSpecialKey(ProfilerGroupRules.BaseGameKey));
            Assert.True(ProfilerGroupRules.IsSpecialKey(ProfilerGroupRules.EngineKey));
            Assert.True(ProfilerGroupRules.IsSpecialKey(ProfilerGroupRules.UnknownKey));

            Assert.False(ProfilerGroupRules.IsSpecialKey(null));
            Assert.False(ProfilerGroupRules.IsSpecialKey(""));
            Assert.False(ProfilerGroupRules.IsSpecialKey("base"));
            Assert.False(ProfilerGroupRules.IsSpecialKey("*BASE"));
            Assert.False(ProfilerGroupRules.IsSpecialKey("game"));
        }

        [Fact]
        public void SpecialKeys_StartWithStar_SoNoValidModIdCollides()
        {
            foreach (string key in new[] { ProfilerGroupRules.BaseGameKey, ProfilerGroupRules.EngineKey, ProfilerGroupRules.UnknownKey })
            {
                Assert.StartsWith("*", key);
            }

            // Mod ids are lowercase letters and digits: whatever such an id maps to is never a special row
            // by accident (it is either the id itself or the deliberate base-game fold).
            foreach (string id in new[] { "base", "engine", "unknown", "mymod", "abc123" })
            {
                string key = ProfilerGroupRules.KeyForMod(id, false);
                Assert.Equal(id, key);
                Assert.False(ProfilerGroupRules.IsSpecialKey(key));
            }
        }

        [Fact]
        public void Label_SpecialKeys()
        {
            Assert.Equal(ProfilerGroupRules.BaseGameLabel, ProfilerGroupRules.Label(ProfilerGroupRules.BaseGameKey, "ignored"));
            Assert.Equal(ProfilerGroupRules.EngineLabel, ProfilerGroupRules.Label(ProfilerGroupRules.EngineKey, "ignored"));
            Assert.Equal(ProfilerGroupRules.UnknownLabel, ProfilerGroupRules.Label(ProfilerGroupRules.UnknownKey, "ignored"));
        }

        [Fact]
        public void Label_NullOrEmptyKey_IsUnknown()
        {
            Assert.Equal(ProfilerGroupRules.UnknownLabel, ProfilerGroupRules.Label(null, "My Mod"));
            Assert.Equal(ProfilerGroupRules.UnknownLabel, ProfilerGroupRules.Label("", "My Mod"));
        }

        [Fact]
        public void Label_NameDiffersFromId_NameThenIdInBrackets()
        {
            Assert.Equal("My Mod (mymod)", ProfilerGroupRules.Label("mymod", "My Mod"));
            Assert.Equal("My Mod (mymod)", ProfilerGroupRules.Label("mymod", "  My Mod  "));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("mymod")]
        [InlineData("MyMod")]
        [InlineData(" MYMOD ")]
        public void Label_NoNameOrNameEqualsId_IsId(string name)
        {
            Assert.Equal("mymod", ProfilerGroupRules.Label("mymod", name));
        }
    }
}
