using BetterMods.Profiles;
using Xunit;

namespace BetterMods.Tests
{
    public class ProfileGameVersionRulesTests
    {
        // ---------------------------------------------------------------- Tag

        [Theory]
        [InlineData("1.22.7", "1.22")]
        [InlineData("1.22.3", "1.22")]
        [InlineData("1.23.0-pre.1", "1.23")]
        [InlineData("1.22", "1.22")]
        [InlineData("  1.22.7  ", "1.22")]
        public void Tag_IsMajorMinor(string running, string expected)
        {
            Assert.Equal(expected, ProfileGameVersionRules.Tag(running));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void Tag_UnknownVersion_IsEmpty(string running)
        {
            Assert.Equal("", ProfileGameVersionRules.Tag(running));
        }

        // ---------------------------------------------------------------- IsUnknown

        [Theory]
        [InlineData(null, true)]
        [InlineData("", true)]
        [InlineData(" \t ", true)]
        [InlineData("1.22", false)]
        [InlineData("1.23.0-pre.1", false)]
        public void IsUnknown_OnlyForBlank(string version, bool expected)
        {
            Assert.Equal(expected, ProfileGameVersionRules.IsUnknown(version));
        }

        // ---------------------------------------------------------------- AdoptedVersion

        [Theory]
        [InlineData("", "1.22.7", "1.22")]
        [InlineData(null, "1.22.7", "1.22")]
        [InlineData("   ", "1.23.0-pre.1", "1.23")]
        [InlineData("1.23", "1.22.7", "1.23")]
        [InlineData("1.22", "1.22.7", "1.22")]
        [InlineData("1.22.3", "1.22.7", "1.22.3")]
        [InlineData("", "", "")]
        [InlineData(null, null, "")]
        [InlineData("1.23", "", "1.23")]
        public void AdoptedVersion_StampsOnlyLegacyProfiles(string profile, string running, string expected)
        {
            Assert.Equal(expected, ProfileGameVersionRules.AdoptedVersion(profile, running));
        }

        [Fact]
        public void AdoptedVersion_AdoptedProfile_IsForThatClient()
        {
            string adopted = ProfileGameVersionRules.AdoptedVersion("", "1.22.7");
            Assert.False(ProfileGameVersionRules.IsUnknown(adopted));
            Assert.True(ProfileGameVersionRules.IsForClient(adopted, "1.22.3"));
            Assert.False(ProfileGameVersionRules.IsForClient(adopted, "1.23.0-pre.1"));
        }

        // ---------------------------------------------------------------- Label

        [Theory]
        [InlineData("1.23", "Vintage Story 1.23")]
        [InlineData("1.23.0-pre.1", "Vintage Story 1.23")]
        [InlineData("1.22.7", "Vintage Story 1.22")]
        public void Label_KnownVersion_IsMajorMinor(string version, string expected)
        {
            Assert.Equal(expected, ProfileGameVersionRules.Label(version));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void Label_UnknownVersion_SaysSo(string version)
        {
            Assert.Equal("an unknown game version", ProfileGameVersionRules.Label(version));
        }

        [Fact]
        public void Label_IsAsciiAndCapped()
        {
            // No dot: MajorMinor passes the whole (trimmed) string through, so the cap and ASCII mapping matter.
            string label = ProfileGameVersionRules.Label("é" + new string('x', 100));
            Assert.StartsWith("Vintage Story ", label);
            string tail = label.Substring("Vintage Story ".Length);
            Assert.True(tail.Length <= 20, "tag part capped at 20, was " + tail.Length);
            Assert.All(label, c => Assert.InRange(c, (char)0x20, (char)0x7e));
        }

        // ---------------------------------------------------------------- IsForClient

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void IsForClient_UnknownProfileVersion_IsTrue(string profile)
        {
            Assert.True(ProfileGameVersionRules.IsForClient(profile, "1.22.7"));
            Assert.True(ProfileGameVersionRules.IsForClient(profile, "1.23.0-pre.1"));
            Assert.True(ProfileGameVersionRules.IsForClient(profile, null));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void IsForClient_UnknownRunningVersion_IsTrue(string running)
        {
            Assert.True(ProfileGameVersionRules.IsForClient("1.22", running));
            Assert.True(ProfileGameVersionRules.IsForClient("1.23", running));
        }

        [Theory]
        [InlineData("1.22", "1.22.7")]
        [InlineData("1.22", "1.22.3")]
        [InlineData("1.22", "1.22")]
        [InlineData("1.22.3", "1.22.7")]
        [InlineData("1.23", "1.23.0-pre.1")]
        public void IsForClient_SameMajorMinor_IsTrue(string profile, string running)
        {
            Assert.True(ProfileGameVersionRules.IsForClient(profile, running));
        }

        [Theory]
        [InlineData("1.22", "1.23.0-pre.1")]
        [InlineData("1.23", "1.22.7")]
        [InlineData("1.21", "1.22")]
        public void IsForClient_DifferentMajorMinor_IsFalse(string profile, string running)
        {
            Assert.False(ProfileGameVersionRules.IsForClient(profile, running));
        }

        [Fact]
        public void IsForClient_IsCaseInsensitive()
        {
            Assert.True(ProfileGameVersionRules.IsForClient("V1.22", "v1.22.7"));
            Assert.True(ProfileGameVersionRules.IsForClient("v1.22", "V1.22.7"));
            Assert.False(ProfileGameVersionRules.IsForClient("V1.23", "v1.22.7"));
        }

        // ---------------------------------------------------------------- IsDifferentGameVersion

        [Theory]
        [InlineData(null, "1.22")]
        [InlineData("", "1.22")]
        [InlineData("  ", "1.23.0-pre.1")]
        [InlineData("1.22", null)]
        [InlineData("1.22", "")]
        [InlineData("1.23", "   ")]
        [InlineData(null, null)]
        [InlineData("", "")]
        public void IsDifferentGameVersion_EitherSideUnknown_IsFalse(string a, string b)
        {
            Assert.False(ProfileGameVersionRules.IsDifferentGameVersion(a, b));
        }

        [Theory]
        [InlineData("1.22", "1.23")]
        [InlineData("1.22.7", "1.23.0-pre.1")]
        [InlineData("1.23", "1.22.3")]
        [InlineData("1.21", "1.22")]
        public void IsDifferentGameVersion_MajorMinorMismatch_IsTrue(string a, string b)
        {
            Assert.True(ProfileGameVersionRules.IsDifferentGameVersion(a, b));
            Assert.True(ProfileGameVersionRules.IsDifferentGameVersion(b, a));
        }

        [Theory]
        [InlineData("1.22", "1.22")]
        [InlineData("1.22", "1.22.7")]
        [InlineData("1.22.3", "1.22.7")]
        [InlineData("1.23", "1.23.0-pre.1")]
        [InlineData("V1.22", "v1.22.7")]
        public void IsDifferentGameVersion_MajorMinorMatch_IsFalse(string a, string b)
        {
            Assert.False(ProfileGameVersionRules.IsDifferentGameVersion(a, b));
            Assert.False(ProfileGameVersionRules.IsDifferentGameVersion(b, a));
        }

        // ---------------------------------------------------------------- SchemaVersionToWrite

        [Theory]
        [InlineData(7, 6, 7)]
        [InlineData(5, 6, 6)]
        [InlineData(0, 6, 6)]
        [InlineData(6, 6, 6)]
        [InlineData(-3, 6, 6)]
        public void SchemaVersionToWrite_NeverLowersTheFileVersion(int file, int current, int expected)
        {
            Assert.Equal(expected, ProfileGameVersionRules.SchemaVersionToWrite(file, current));
        }
    }
}
