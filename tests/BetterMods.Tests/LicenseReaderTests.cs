using System.IO;
using System.Text;
using BetterMods.Licensing;
using Xunit;

namespace BetterMods.Tests
{
    public class LicenseReaderTests
    {
        private const string ModInfo =
            "{\"type\":\"code\",\"modid\":\"alpha\",\"name\":\"Alpha Mod\",\"version\":\"1.2.0\"," +
            "\"custom\":{\"license\":{\"type\":\"Proprietary\",\"baseLicense\":\"LICENSE.txt\",\"endUserAgreement\":\"legal/EULA.txt\"}}}";

        private static void AssertRead(LicenseInfo info)
        {
            Assert.Null(info.Problem);
            Assert.Equal("alpha", info.ModId);
            Assert.Equal("1.2.0", info.Version);
            Assert.Equal("Alpha Mod", info.Name);
            Assert.Equal("Proprietary", info.Declaration.Type);
            Assert.Equal("license\ntext", info.BaseText);
            Assert.Equal("agreement", info.AgreementText);
            Assert.Equal(LicenseRules.Fingerprint("Proprietary", "license\ntext", "agreement"), info.Fingerprint);
        }

        [Theory]
        [InlineData("alpha.zip")]
        [InlineData(".bettermods-1234.part")]
        public void Zip_IsRead_WhateverItsName(string name)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            AssertRead(LicenseReader.Read(temp.Zip(name, ("modinfo.json", ModInfo), ("LICENSE.txt", "license\r\ntext"), ("legal/EULA.txt", "agreement"))));
        }

        [Fact]
        public void Zip_FileNameInAnotherCase_IsFound_UnlessTwoMatch()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            AssertRead(LicenseReader.Read(temp.Zip("a.zip", ("modinfo.json", ModInfo), ("license.TXT", "license\ntext"), ("Legal/eula.txt", "agreement"))));

            LicenseInfo two = LicenseReader.Read(temp.Zip("b.zip",
                ("modinfo.json", ModInfo), ("license.TXT", "a"), ("License.txt", "b"), ("legal/EULA.txt", "agreement")));
            Assert.Contains("LICENSE.txt", two.Problem);
        }

        [Fact]
        public void Folder_IsRead()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("alpha/modinfo.json", ModInfo);
            temp.Write("alpha/LICENSE.txt", "license\r\ntext");
            temp.Write("alpha/legal/EULA.txt", "agreement");

            AssertRead(LicenseReader.Read(temp.File("alpha")));
        }

        [Fact]
        public void NoDeclaration_IsNoProblem()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            LicenseInfo info = LicenseReader.Read(temp.Zip("a.zip", ("modinfo.json", "{\"modid\":\"alpha\",\"version\":\"1.0.0\"}")));

            Assert.Equal("alpha", info.ModId);
            Assert.Null(info.Declaration);
            Assert.Null(info.Problem);
        }

        [Fact]
        public void LenientModInfo_IsReadAsTheGameDoes()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            AssertRead(LicenseReader.Read(temp.Zip("a.zip", ("modinfo.json", ModInfo.Replace('"', '\'')), ("LICENSE.txt", "license\ntext"), ("legal/EULA.txt", "agreement"))));
        }

        [Fact]
        public void LargeModInfo_IsRead()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string large = ModInfo.Replace("{\"type\":\"code\"", "{\"description\":\"" + new string('a', 1024 * 1024) + "\",\"type\":\"code\"");
            AssertRead(LicenseReader.Read(temp.Zip("a.zip", ("modinfo.json", large), ("LICENSE.txt", "license\ntext"), ("legal/EULA.txt", "agreement"))));
        }

        [Theory]
        [InlineData("{ \"modid\": \"alpha\", ")]
        [InlineData("[]")]
        [InlineData("{\"version\":\"1.0.0\"}")]
        [InlineData("")]
        public void UnreadableModInfo_IsAProblem(string modInfo)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            LicenseInfo info = LicenseReader.Read(temp.Zip("a.zip", ("modinfo.json", modInfo)));

            Assert.Null(info.ModId);
            Assert.Contains("modinfo.json", info.Problem);
            Assert.False(info.Transient);
        }

        [Theory]
        [InlineData("{\"modid\":\"alpha\"}", null)]
        [InlineData("{\"modid\":\"alpha\",\"side\":\"Server\"}", "Server")]
        [InlineData("{modid:'alpha',Side:1}", "1")]
        public void Side_IsReadAsWritten(string modInfo, string expected)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            Assert.Equal(expected, LicenseReader.Read(temp.Zip("a.zip", ("modinfo.json", modInfo))).Side);
        }

        [Fact]
        public void Dependencies_AreRead()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            LicenseInfo info = LicenseReader.Read(temp.Zip("a.zip", ("modinfo.json", "{modid:'alpha',dependencies:{game:'1.22.0',lib:''}}")));

            Assert.Equal(new[] { "game@1.22.0", "lib@" }, System.Linq.Enumerable.Select(info.Dependencies, d => d.Key + "@" + d.Value));
        }

        /// <summary>Expected values from the game's own ModInfo (1.22.8): dependency versions become numbers there first.</summary>
        [Theory]
        [InlineData("1.10", "1.10", "1.1")]
        [InlineData("1.0", "1.0", "1")]
        [InlineData("2", "2", "2")]
        [InlineData("1e3", "1e3", "1000")]
        [InlineData("0x10", "0x10", "16")]
        [InlineData("'1.10'", "1.10", "1.10")]
        [InlineData("null", "", "")]
        public void UnquotedVersions_AreWhatTheGameMakesOfThem(string written, string version, string dependency)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            LicenseInfo info = LicenseReader.Read(temp.Zip("a.zip",
                ("modinfo.json", "{\"modid\":\"alpha\",\"name\":7.50,\"version\":" + written + ",\"dependencies\":{\"lib\":" + written + "}}")));

            Assert.Null(info.Problem);
            Assert.Equal(version, info.Version);
            Assert.Equal("7.50", info.Name);
            Assert.Equal(dependency, System.Linq.Enumerable.Single(info.Dependencies).Value);
        }

        [Fact]
        public void UnquotedVersion_IsTheSameForTheStartupHook()
        {
            const string modInfo = "{\"modid\":\"alpha\",\"version\":1.10}";

            Assert.Equal("1.10", BetterMods.Hook.HookModLocator.ParseModInfo(modInfo).Version);
            Assert.Equal("1.10", BetterMods.Hook.HookModLocator.ParseModInfo(LicenseRules.ToStrictJson(modInfo, out _)).Version);
        }

        [Fact]
        public void DependencyVersionThatIsNoValue_IsAProblem()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            Assert.NotNull(LicenseReader.Read(temp.Zip("a.zip", ("modinfo.json", "{\"modid\":\"alpha\",\"dependencies\":{\"lib\":{}}}"))).Problem);
        }

        [Theory]
        [InlineData("mod.dll")]
        [InlineData("mod.cs")]
        public void LooseCodeFile_HasNoDeclaration(string name)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            LicenseInfo info = LicenseReader.Read(temp.Write(name, "x"));

            Assert.Null(info.ModId);
            Assert.Null(info.Problem);
        }

        [Theory]
        [InlineData("", "is empty")]
        [InlineData("a\0b", "is not a text file")]
        [InlineData(null, "is not in the mod")]
        public void UnusableText_IsTheAuthorsProblem_AndNothingToAccept(string text, string expected)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = text == null
                ? temp.Zip("a.zip", ("modinfo.json", ModInfo), ("legal/EULA.txt", "agreement"))
                : temp.Zip("a.zip", ("modinfo.json", ModInfo), ("LICENSE.txt", text), ("legal/EULA.txt", "agreement"));

            LicenseInfo info = LicenseReader.Read(zip);

            Assert.Contains(expected, info.Problem);
            Assert.False(info.Transient);
            Assert.Null(info.Declaration);
            Assert.Null(info.Fingerprint);
            Assert.Equal("alpha", info.ModId);
        }

        [Fact]
        public void MissingAgreement_IsAProblem_EvenWithALicense()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            LicenseInfo info = LicenseReader.Read(temp.Zip("a.zip", ("modinfo.json", ModInfo), ("LICENSE.txt", "text")));

            Assert.Contains("endUserAgreement", info.Problem);
            Assert.Null(info.Declaration);
        }

        [Fact]
        public void TextSize_UpToTheLimit()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string atLimit = new string('a', LicenseRules.MaxTextBytes);

            Assert.Null(LicenseReader.Read(temp.Zip("a.zip", ("modinfo.json", ModInfo), ("LICENSE.txt", atLimit), ("legal/EULA.txt", "x"))).Problem);
            Assert.Contains("larger than 1 MB",
                LicenseReader.Read(temp.Zip("b.zip", ("modinfo.json", ModInfo), ("LICENSE.txt", atLimit + "a"), ("legal/EULA.txt", "x"))).Problem);
        }

        [Fact]
        public void Utf16WithByteOrderMark_IsRead()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("alpha/modinfo.json", ModInfo);
            temp.Write("alpha/legal/EULA.txt", "agreement");
            File.WriteAllText(temp.File("alpha/LICENSE.txt"), "license\r\ntext", Encoding.Unicode);

            AssertRead(LicenseReader.Read(temp.File("alpha")));
        }

        [Fact]
        public void DamagedZip_AndMissingFile_DoNotThrow()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();

            LicenseInfo damaged = LicenseReader.Read(temp.Write("a.zip", "not a zip"));
            Assert.NotNull(damaged.Problem);
            Assert.False(damaged.Transient);

            LicenseInfo missing = LicenseReader.Read(temp.File("missing.zip"));
            Assert.NotNull(missing.Problem);
            Assert.True(missing.Transient);
        }
    }
}
