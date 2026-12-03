using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace BetterMods.Hook.Tests
{
    /// <summary>The pure half of the locator: no file system, no log, no game.</summary>
    public class HookModLocatorTests
    {
        private static string Pick(params string[] versions)
        {
            List<HookModLocator.ModSource> sources = versions.Select(v => new HookModLocator.ModSource { Path = v, Version = v }).ToList();
            return HookModLocator.PickNewest(sources)?.Version;
        }

        [Theory]
        [InlineData("1.2.10", "1.2.9")]
        [InlineData("1.10.0", "1.9.9")]
        [InlineData("1.2.3", "1.2.3-rc.1")]
        [InlineData("1.2.3-rc.2", "1.2.3-rc.1")]
        [InlineData("1.2.3-rc.1", "1.2.3-pre.2")]
        [InlineData("1.2.3-pre.1", "1.2.2")]
        public void PickNewest_IgnoresOrder(string newer, string older)
        {
            Assert.Equal(newer, Pick(newer, older));
            Assert.Equal(newer, Pick(older, newer));
        }

        [Fact]
        public void PickNewest_OfThree()
        {
            Assert.Equal("1.2.10", Pick("1.2.9", "1.2.10", "1.2.2"));
        }

        [Theory]
        [InlineData("1.2.3", "1.2.3")]
        [InlineData("1.2", "1.2.0")]
        [InlineData("1.2.3", "")]
        public void PickNewest_NullForEqualOrMissingVersions(string a, string b)
        {
            Assert.Null(Pick(a, b));
            Assert.Null(Pick(b, a));
        }

        [Fact]
        public void PickNewest_FourPartHotfixIsOlderThanItsBase()
        {
            // The game's own rule (checked against the API dll in OneClickInstallTests): never ship x.y.z.w.
            Assert.Equal("1.2.2", Pick("1.2.2", "1.2.2.1"));
        }

        [Fact]
        public void TryParseModInfo_ReadsTheReleaseManifest()
        {
            Assert.True(HookModLocator.TryParseModInfo(Sandbox.ModInfo("1.2.3", "1.22.0"),
                out string modId, out string version, out string game));
            Assert.Equal("bettermods", modId);
            Assert.Equal("1.2.3", version);
            Assert.Equal("1.22.0", game);
        }
    }
}
