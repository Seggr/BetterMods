using System.Collections.Generic;
using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// <see cref="ModUpdateRules.IsSpecModId"/> and the spec builders that use it: a mod id becomes a
    /// URL path segment, so one starting or ending with a dot is never sent.
    /// </summary>
    public class ModUpdateRulesSpecTests
    {
        [Theory]
        [InlineData("carryon", true)]
        [InlineData("Carry_On-2", true)]
        [InlineData("foo.bar", true)]
        [InlineData("a.b.c", true)]
        [InlineData("a..b", true)]
        [InlineData("a", true)]
        [InlineData("_", true)]
        [InlineData("-", true)]
        [InlineData(".", false)]
        [InlineData("..", false)]
        [InlineData("...", false)]
        [InlineData(".foo", false)]
        [InlineData("foo.", false)]
        [InlineData(".foo.", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        [InlineData(" carryon", false)]
        [InlineData("carry on", false)]
        [InlineData("carry@on", false)]
        [InlineData("carry,on", false)]
        [InlineData("carry/on", false)]
        [InlineData("café", false)]
        public void IsSpecModId_Shape(string modId, bool expected)
        {
            Assert.Equal(expected, ModUpdateRules.IsSpecModId(modId));
        }

        [Fact]
        public void IsSpecModId_LengthCapIs100()
        {
            Assert.True(ModUpdateRules.IsSpecModId(new string('a', 100)));
            Assert.False(ModUpdateRules.IsSpecModId(new string('a', 101)));
            Assert.False(ModUpdateRules.IsSpecModId(new string('a', 99) + "."));
        }

        [Theory]
        [InlineData(".")]
        [InlineData("..")]
        [InlineData(".foo")]
        [InlineData("foo.")]
        public void ReleaseSpec_DotEdgedId_IsNull(string modId)
        {
            Assert.Null(ModUpdateRules.ReleaseSpec(modId, "1.0.0"));
        }

        [Fact]
        public void ReleaseSpec_DottedInsideId_IsKept()
        {
            Assert.Equal("foo.bar@1.0.0", ModUpdateRules.ReleaseSpec("foo.bar", "1.0.0"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void BuildSpecs_SkipsDotEdgedIds(bool versioned)
        {
            List<InstalledModSnapshot> mods = new List<InstalledModSnapshot>
            {
                new InstalledModSnapshot("..", "1.0.0"),
                new InstalledModSnapshot(".", "1.0.0"),
                new InstalledModSnapshot(".hidden", "1.0.0"),
                new InstalledModSnapshot("trailing.", "1.0.0"),
                new InstalledModSnapshot("foo.bar", "1.0.0"),
                new InstalledModSnapshot("carryon", "1.8.0")
            };

            List<string> specs = ModUpdateRules.BuildSpecs(mods, versioned);

            Assert.Equal(versioned ? new[] { "foo.bar@1.0.0", "carryon@1.8.0" } : new[] { "foo.bar", "carryon" }, specs);
        }
    }
}
