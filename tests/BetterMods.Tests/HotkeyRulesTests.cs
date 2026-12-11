using Xunit;

namespace BetterMods.Tests
{
    public class HotkeyRulesTests
    {
        [Fact]
        public void UnboundKeyCode_FollowsTheEnvironment()
        {
            Assert.Equal(511, HotkeyRules.UnboundKeyCode(true));
            Assert.Equal(-1, HotkeyRules.UnboundKeyCode(false));
            Assert.Equal(HotkeyRules.KometUnbound, HotkeyRules.UnboundKeyCode(true));
            Assert.Equal(HotkeyRules.VanillaUnbound, HotkeyRules.UnboundKeyCode(false));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(-5)]
        public void MigratedKeyCode_WithKomet_NegativeSentinel_BecomesKometUnbound(int saved)
        {
            Assert.Equal(511, HotkeyRules.MigratedKeyCode(saved, true));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(83)]
        [InlineData(240)]
        [InlineData(510)]
        [InlineData(511)]
        public void MigratedKeyCode_WithKomet_RealKeyOrKometSentinel_IsLeftAlone(int saved)
        {
            Assert.Null(HotkeyRules.MigratedKeyCode(saved, true));
        }

        [Fact]
        public void MigratedKeyCode_WithoutKomet_KometSentinel_BecomesVanillaUnbound()
        {
            Assert.Equal(-1, HotkeyRules.MigratedKeyCode(511, false));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(0)]
        [InlineData(83)]
        [InlineData(240)]
        [InlineData(510)]
        public void MigratedKeyCode_WithoutKomet_RealKeyOrVanillaSentinel_IsLeftAlone(int saved)
        {
            Assert.Null(HotkeyRules.MigratedKeyCode(saved, false));
        }
    }
}
