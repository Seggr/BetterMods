using BetterMods.Profiles;
using Xunit;

namespace BetterMods.Tests
{
    public class ResidentVersionTableTests
    {
        private const string Id = "bettermods";

        private static ResidentVersionTable Running(string version)
        {
            ResidentVersionTable table = new ResidentVersionTable();
            Assert.True(table.Record(Id, version));
            return table;
        }

        [Theory]
        [InlineData("1.3.0", "1.3.0", true)]
        [InlineData("1.3.0", " 1.3.0\t", true)]
        [InlineData("1.3.0-rc.1", "1.3.0-RC.1", true)]
        [InlineData(" 1.3.0-PRE.i ", "1.3.0-pre.I\r\n", true)]
        [InlineData("1.3.0", "1.3.0-rc.1", false)]
        [InlineData("1.3.0-rc.1", "1.3.0-rc.2", false)]
        [InlineData("1.3.0-rc.1", "1.3.0-rc.10", false)]
        [InlineData("1.3.0-rc.1", "1.3.0-pre.1", false)]
        [InlineData("1.3.0-rc.1", "1.3.0- rc.1", false)]
        [InlineData("1.3.0", "1.3", false)]
        [InlineData("1.3.0", "v1.3.0", false)]
        public void SameVersion_IgnoresOnlyCaseAndOuterSpaces_AndNeedsRestartAgrees(string a, string b, bool same)
        {
            Assert.Equal(same, ResidentVersionTable.SameVersion(a, b));
            Assert.Equal(same, ResidentVersionTable.SameVersion(b, a));
            Assert.Equal(!same, Running(a).NeedsRestart(Id, true, b));
            Assert.Equal(!same, Running(b).NeedsRestart(Id, true, a));
        }

        /// <summary>
        /// Null is never the same, not even as null. Blank values differ only in outer spaces, so
        /// they are the same as each other, but never as a version.
        /// </summary>
        [Theory]
        [InlineData(null, null, false)]
        [InlineData(null, "", false)]
        [InlineData(null, "  ", false)]
        [InlineData(null, "1.3.0", false)]
        [InlineData("", "1.3.0", false)]
        [InlineData(" \t", "1.3.0", false)]
        [InlineData("", "", true)]
        [InlineData("", "  ", true)]
        public void SameVersion_NullAndBlank(string a, string b, bool same)
        {
            Assert.Equal(same, ResidentVersionTable.SameVersion(a, b));
            Assert.Equal(same, ResidentVersionTable.SameVersion(b, a));
        }

        [Fact]
        public void Record_FirstVersionWins()
        {
            ResidentVersionTable table = Running("1.0.0");

            Assert.False(table.Record(Id, "2.0.0"));
            Assert.False(table.Record("BetterMods", "3.0.0"));
            Assert.Equal("1.0.0", table.VersionOf(Id));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Record_BlankVersion_IsIgnored_AndDoesNotBlockTheRealOne(string blank)
        {
            ResidentVersionTable table = new ResidentVersionTable();

            Assert.False(table.Record(Id, blank));
            Assert.Null(table.VersionOf(Id));
            Assert.False(table.NeedsRestart(Id, true, "2.0.0"));

            Assert.True(table.Record(Id, "1.0.0"));
            Assert.False(table.Record(Id, blank));
            Assert.Equal("1.0.0", table.VersionOf(Id));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void BlankId_IsIgnored(string blank)
        {
            ResidentVersionTable table = new ResidentVersionTable();

            Assert.False(table.Record(blank, "1.0.0"));
            Assert.Null(table.VersionOf(blank));
            Assert.False(table.NeedsRestart(blank, true, "2.0.0"));
        }

        [Fact]
        public void NeedsRestart_UpdateAndRollback_AndClearsOnTheRunningVersion()
        {
            ResidentVersionTable table = Running("2.0.0");

            Assert.False(table.NeedsRestart(Id, true, "2.0.0"));
            Assert.True(table.NeedsRestart(Id, true, "3.0.0"));
            Assert.True(table.NeedsRestart(Id, true, "1.0.0"));
            Assert.False(table.NeedsRestart(Id, true, "2.0.0"));
        }

        [Fact]
        public void NeedsRestart_IsFalseWhileOff_AndReturnsWithTheOtherVersion()
        {
            // The rule documented in LoadedModVersions: a mod that is off loads nothing.
            ResidentVersionTable table = Running("1.0.0");

            Assert.False(table.NeedsRestart(Id, false, "2.0.0"));
            Assert.False(table.NeedsRestart(Id, false, null));
            Assert.True(table.NeedsRestart(Id, true, "2.0.0"));
        }

        [Fact]
        public void NeedsRestart_PrereleaseAndReleaseDiffer()
        {
            Assert.True(Running("2.0.0-rc.1").NeedsRestart(Id, true, "2.0.0"));
            Assert.True(Running("2.0.0-rc.1").NeedsRestart(Id, true, "2.0.0-rc.2"));
        }

        [Fact]
        public void NeedsRestart_IgnoresIdCaseAndPadding()
        {
            ResidentVersionTable table = new ResidentVersionTable();
            table.Record(" BetterMods ", " 1.0.0 ");

            Assert.Equal("1.0.0", table.VersionOf(Id));
            Assert.False(table.NeedsRestart(Id, true, " 1.0.0 "));
            Assert.True(table.NeedsRestart("BETTERMODS", true, "2.0.0"));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void NeedsRestart_UnknownSelection_IsFalse(string selected)
        {
            Assert.False(Running("1.0.0").NeedsRestart(Id, true, selected));
        }

        [Fact]
        public void NeedsRestart_OtherAndSimilarIds_AreSeparate()
        {
            ResidentVersionTable table = Running("1.0.0");

            Assert.False(table.NeedsRestart("bettermodsx", true, "2.0.0"));
            Assert.True(table.Record("bettermodsx", "5.0.0"));
            Assert.Equal("1.0.0", table.VersionOf(Id));
        }
    }
}
