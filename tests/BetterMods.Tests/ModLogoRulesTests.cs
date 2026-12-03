using System.Collections.Generic;
using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    public class ModLogoRulesTests
    {
        // ---------------------------------------------------------------- IsAllowedLogoUrl

        [Theory]
        // real CDN examples - the only shape that passes.
        [InlineData("https://moddbcdn.vintagestory.at/modicon_1a2b3c.png")]
        [InlineData("https://moddbcdn.vintagestory.at/modicon_deadbeef.png")]
        [InlineData("https://moddbcdn.vintagestory.at/some/path.jpg")]
        // explicit default port is fine.
        [InlineData("https://moddbcdn.vintagestory.at:443/modicon_1.png")]
        // host match is case-insensitive.
        [InlineData("https://MODDBCDN.VintageStory.AT/modicon_1.png")]
        public void IsAllowedLogoUrl_True_ForHttpsCdn(string url)
        {
            Assert.True(ModLogoRules.IsAllowedLogoUrl(url));
        }

        [Theory]
        // http scheme refused.
        [InlineData("http://moddbcdn.vintagestory.at/modicon_1.png")]
        // other hosts refused.
        [InlineData("https://mods.vintagestory.at/modicon_1.png")]
        [InlineData("https://vintagestory.at/modicon_1.png")]
        // subdomain / suffix tricks refused.
        [InlineData("https://evil-moddbcdn.vintagestory.at/modicon_1.png")]
        [InlineData("https://moddbcdn.vintagestory.at.evil.com/modicon_1.png")]
        [InlineData("https://sub.moddbcdn.vintagestory.at/modicon_1.png")]
        // non-default port refused.
        [InlineData("https://moddbcdn.vintagestory.at:8443/modicon_1.png")]
        // user-info refused.
        [InlineData("https://user@moddbcdn.vintagestory.at/modicon_1.png")]
        [InlineData("https://user:pass@moddbcdn.vintagestory.at/modicon_1.png")]
        // relative url refused.
        [InlineData("/modicon_1.png")]
        [InlineData("modicon_1.png")]
        // junk / blank refused.
        [InlineData("not a url")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void IsAllowedLogoUrl_False_ForEverythingElse(string url)
        {
            Assert.False(ModLogoRules.IsAllowedLogoUrl(url));
        }

        // ---------------------------------------------------------------- PickEviction

        [Fact]
        public void PickEviction_UnderCapacity_ReturnsNull()
        {
            var order = new Dictionary<string, long> { ["a"] = 1, ["b"] = 2 };
            Assert.Null(ModLogoRules.PickEviction(order, 3));
        }

        [Fact]
        public void PickEviction_AtCapacity_ReturnsNull()
        {
            var order = new Dictionary<string, long> { ["a"] = 1, ["b"] = 2 };
            Assert.Null(ModLogoRules.PickEviction(order, 2));
        }

        [Fact]
        public void PickEviction_OverCapacity_PicksLowestTimestamp()
        {
            var order = new Dictionary<string, long> { ["a"] = 30, ["b"] = 10, ["c"] = 20 };
            Assert.Equal("b", ModLogoRules.PickEviction(order, 2));
        }

        [Fact]
        public void PickEviction_TieOnTimestamp_PicksOrdinallyFirstKey()
        {
            // "a" and "c" share the smallest value; ordinal order breaks the tie -> "a".
            var order = new Dictionary<string, long> { ["c"] = 10, ["b"] = 99, ["a"] = 10 };
            Assert.Equal("a", ModLogoRules.PickEviction(order, 2));
        }

        [Fact]
        public void PickEviction_NullOrder_ReturnsNull()
        {
            Assert.Null(ModLogoRules.PickEviction(null, 1));
        }

        // ---------------------------------------------------------------- DecideDecodedSize

        [Theory]
        // degenerate sizes reject.
        [InlineData(0, 10, LogoSizeDecision.Reject)]
        [InlineData(10, 0, LogoSizeDecision.Reject)]
        [InlineData(-1, 10, LogoSizeDecision.Reject)]
        [InlineData(10, -5, LogoSizeDecision.Reject)]
        // comfortably small -> Ok.
        [InlineData(64, 64, LogoSizeDecision.Ok)]
        // boundary: == preferredSide -> Ok.
        [InlineData(256, 100, LogoSizeDecision.Ok)]
        [InlineData(100, 256, LogoSizeDecision.Ok)]
        // just over preferred, within cap -> Downscale.
        [InlineData(257, 100, LogoSizeDecision.Downscale)]
        // boundary: == rejectSide -> Downscale (over preferred, not over cap).
        [InlineData(1024, 1024, LogoSizeDecision.Downscale)]
        // boundary: rejectSide + 1 -> Reject.
        [InlineData(1025, 100, LogoSizeDecision.Reject)]
        [InlineData(100, 1025, LogoSizeDecision.Reject)]
        public void DecideDecodedSize_Cases(int w, int h, LogoSizeDecision expected)
        {
            Assert.Equal(expected, ModLogoRules.DecideDecodedSize(w, h, preferredSide: 256, rejectSide: 1024));
        }
    }
}
