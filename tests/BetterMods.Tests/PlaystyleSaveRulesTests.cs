using System.Linq;
using BetterMods.Playstyles;
using Xunit;

namespace BetterMods.Tests
{
    public class PlaystyleSaveRulesTests
    {
        private const string Ivan = "\u0418\u0432\u0430\u043d";
        private const string Taro = "\u592a\u90ce";

        private static PlaystyleFile File(string slug, string name, bool readOnly = false)
        {
            return new PlaystyleFile { Slug = slug, Name = name, ReadOnly = readOnly };
        }

        /// <summary>Places <paramref name="name"/> in a folder that holds exactly <paramref name="files"/>.</summary>
        private static string Place(string name, out PlaystyleFile replaces, params PlaystyleFile[] files)
        {
            return PlaystyleSaveRules.Place(name, files, files.Select(f => f.Slug + PlaystyleSaveRules.Extension), out replaces);
        }

        [Theory]
        [InlineData("Hard Winter", "hard-winter")]
        [InlineData("  a -  b_ ", "a-b")]
        [InlineData("Caf\u00e9", "caf")]
        [InlineData(Ivan, "playstyle")]
        [InlineData("", "playstyle")]
        [InlineData(null, "playstyle")]
        [InlineData("CON", "con-playstyle")]
        public void MakeSlug_IsAsciiAndSafe(string name, string expected)
        {
            Assert.Equal(expected, PlaystyleSaveRules.MakeSlug(name));
        }

        [Fact]
        public void Place_EmptyFolder_UsesTheSlug()
        {
            Assert.Equal("hard-winter", Place("Hard Winter", out PlaystyleFile replaces));
            Assert.Null(replaces);
            Assert.Equal("x", PlaystyleSaveRules.Place("x", null, null, out replaces));
            Assert.Null(replaces);
        }

        [Fact]
        public void Place_SameSlugOtherName_TakesTheNextFreeNumber()
        {
            Assert.Equal("playstyle-2", Place(Taro, out PlaystyleFile replaces, File("playstyle", Ivan)));
            Assert.Null(replaces);

            Assert.Equal("playstyle-3", Place("\u00d6", out replaces, File("playstyle", Ivan), File("playstyle-2", Taro)));
            Assert.Null(replaces);

            // What an older build saved for any such name.
            Assert.Equal("playstyle-2", Place(Ivan, out replaces, File("playstyle", "????")));
            Assert.Null(replaces);

            // Latin names collide too.
            Assert.Equal("hard-winter-2", Place("Hard Winter!", out replaces, File("hard-winter", "Hard Winter")));
            Assert.Null(replaces);
        }

        [Fact]
        public void Place_SameName_Replaces()
        {
            PlaystyleFile first = File("playstyle", Ivan);
            PlaystyleFile second = File("playstyle-2", Taro);

            Assert.Equal("playstyle", Place(Ivan, out PlaystyleFile replaces, second, first));
            Assert.Same(first, replaces);

            // Saved under a suffixed slug: found again.
            Assert.Equal("playstyle-2", Place(Taro, out replaces, first, second));
            Assert.Same(second, replaces);
        }

        [Fact]
        public void Place_SameName_IgnoresCaseAndOuterSpaces()
        {
            PlaystyleFile file = File("playstyle", Ivan);
            Assert.Equal("playstyle", Place("  " + Ivan.ToUpperInvariant() + " ", out PlaystyleFile replaces, file));
            Assert.Same(file, replaces);
        }

        [Fact]
        public void Place_SeveralOfTheName_PrefersItsOwnSlug()
        {
            PlaystyleFile own = File("hard-winter", "Hard Winter");
            Assert.Equal("hard-winter", Place("Hard Winter", out PlaystyleFile replaces, File("a", "Hard Winter"), own));
            Assert.Same(own, replaces);
        }

        [Fact]
        public void Place_ReadOnlyOrUnreadableFile_IsNeverReplaced()
        {
            Assert.Equal("hard-winter-2", Place("Hard Winter", out PlaystyleFile replaces, File("hard-winter", "Hard Winter", readOnly: true)));
            Assert.Null(replaces);

            // On disk, but not among the presets that could be read; any case.
            Assert.Equal("hard-winter-2", PlaystyleSaveRules.Place("Hard Winter", new PlaystyleFile[0], new[] { "Hard-Winter.VSPLAYSTYLE" }, out replaces));
            Assert.Null(replaces);
        }

        [Fact]
        public void Place_PresetWhoseFileIsGone_IsNotReplaced()
        {
            Assert.Equal("x", PlaystyleSaveRules.Place("X", new[] { File("x", "X") }, new string[0], out PlaystyleFile replaces));
            Assert.Null(replaces);
        }

        [Fact]
        public void Place_NoFreeName_IsNull()
        {
            string[] taken = Enumerable.Range(1, 1000).Select(n => (n == 1 ? "x" : "x-" + n) + PlaystyleSaveRules.Extension).ToArray();
            Assert.Null(PlaystyleSaveRules.Place("x", null, taken, out _));
        }
    }
}
