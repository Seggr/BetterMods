using System.Collections.Generic;
using System.Linq;
using BetterMods.Licensing;
using Xunit;

namespace BetterMods.Tests
{
    public class LicenseRulesTests
    {
        private static LicenseDeclaration Parse(string json, out string problem) => LicenseRules.ParseDeclaration(json, out problem);

        private static string Custom(string license) => "{\"modid\":\"a\",\"custom\":{\"license\":" + license + "}}";

        // ---------------------------------------------------------------- the declaration

        [Fact]
        public void Declaration_AllFields()
        {
            LicenseDeclaration d = Parse(Custom("{\"type\":\" Proprietary \",\"baseLicense\":\"LICENSE.txt\",\"endUserAgreement\":\"legal/EULA.txt\"}"), out string problem);

            Assert.Null(problem);
            Assert.Equal("Proprietary", d.Type);
            Assert.Equal("LICENSE.txt", d.BaseLicense);
            Assert.Equal("legal/EULA.txt", d.EndUserAgreement);
        }

        [Theory]
        [InlineData("{\"type\":\"MIT\",\"baseLicense\":\"L.txt\"}")]
        [InlineData("{\"type\":\"MIT\",\"baseLicense\":\"L.txt\",\"endUserAgreement\":null}")]
        [InlineData("{\"type\":\"MIT\",\"baseLicense\":\"L.txt\",\"endUserAgreement\":\" \"}")]
        [InlineData("{\"TYPE\":\"MIT\",\"BaseLicense\":\"L.txt\"}")]
        public void Declaration_AgreementIsOptional_AndCaseDoesNotCount(string license)
        {
            LicenseDeclaration d = Parse(Custom(license), out string problem);

            Assert.Null(problem);
            Assert.Equal("L.txt", d.BaseLicense);
            Assert.Null(d.EndUserAgreement);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("{\"modid\":\"a\"}")]
        [InlineData("{\"custom\":null}")]
        [InlineData("{\"custom\":{\"other\":1}}")]
        [InlineData("{\"license\":\"MIT\"}")]
        [InlineData("{\"custom\":{\"license\":null}}")]
        public void Declaration_Absent_IsNoProblem(string json)
        {
            Assert.Null(Parse(json, out string problem));
            Assert.Null(problem);
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("[]")]
        [InlineData("{\"custom\":")]
        [InlineData("{\"modid\":\"a\"} trailing")]
        public void Declaration_InAnUnreadableFile_IsAProblem(string json)
        {
            Assert.Null(Parse(json, out string problem));
            Assert.Contains("modinfo.json", problem);
        }

        [Theory]
        [InlineData("{'custom':{'license':{'type':'MIT','baseLicense':'L.txt'}}}")]
        [InlineData("{custom:{license:{type:\"MIT\",baseLicense:\"L.txt\"}}}")]
        [InlineData("// note\n{\"custom\":{\"license\":{\"type\":\"MIT\",\"baseLicense\":\"L.txt\",}, /* x */ },}")]
        [InlineData("{\"description\":\"\\uD800\",\"custom\":{\"license\":{\"type\":\"MIT\",\"baseLicense\":\"L.txt\"}}}")]
        public void Declaration_WhateverTheGameReads_IsRead(string json)
        {
            LicenseDeclaration declaration = Parse(json, out string problem);

            Assert.Null(problem);
            Assert.Equal("MIT", declaration.Type);
            Assert.Equal("L.txt", declaration.BaseLicense);
        }

        [Fact]
        public void Declaration_DatesStayTexts()
        {
            Assert.Equal("2026-01-02T03:04:05Z", Parse(Custom("{\"type\":\"2026-01-02T03:04:05Z\",\"baseLicense\":\"L.txt\"}"), out _).Type);
        }

        [Fact]
        public void Declaration_LegacyRootBlock_IsRead_CustomWins()
        {
            const string root = "\"license\":{\"type\":\"Root\",\"baseLicense\":\"R.txt\"}";

            Assert.Equal("Root", Parse("{" + root + "}", out _).Type);
            Assert.Equal("Custom", Parse("{" + root + ",\"Custom\":{\"License\":{\"type\":\"Custom\",\"baseLicense\":\"C.txt\"}}}", out _).Type);

            // A broken custom block is the author's mistake to see, not a reason to use the other one.
            Assert.Null(Parse("{" + root + ",\"custom\":{\"license\":{\"type\":\"Custom\"}}}", out string problem));
            Assert.Contains("custom.license.baseLicense", problem);
        }

        [Theory]
        [InlineData("\"MIT\"", "not an object")]
        [InlineData("{\"baseLicense\":\"L.txt\"}", "type is missing")]
        [InlineData("{\"type\":\"  \",\"baseLicense\":\"L.txt\"}", "type is missing")]
        [InlineData("{\"type\":1,\"baseLicense\":\"L.txt\"}", "type is not a text")]
        [InlineData("{\"type\":\"MIT\"}", "baseLicense is missing")]
        [InlineData("{\"type\":\"MIT\",\"baseLicense\":\"../L.txt\"}", "baseLicense")]
        [InlineData("{\"type\":\"MIT\",\"baseLicense\":\"L.txt\",\"endUserAgreement\":\"C:/x.txt\"}", "endUserAgreement")]
        public void Declaration_Broken_SaysWhy(string license, string expected)
        {
            Assert.Null(Parse(Custom(license), out string problem));
            Assert.Contains(expected, problem);
        }

        [Theory]
        [InlineData("LICENSE")]
        [InlineData("LICENSE.txt")]
        [InlineData("legal/en/EULA 1.txt")]
        public void Path_Usable(string path)
        {
            Assert.Equal(path, LicenseRules.ValidatePath(path, out _));
        }

        [Theory]
        [InlineData("/etc/passwd")]
        [InlineData("C:/x.txt")]
        [InlineData("C:x.txt")]
        [InlineData("..")]
        [InlineData("../x.txt")]
        [InlineData("a/../../x.txt")]
        [InlineData("a\\x.txt")]
        [InlineData("\\\\server\\share\\x.txt")]
        [InlineData("L.txt:stream")]
        [InlineData("NUL")]
        [InlineData("legal/con.txt")]
        [InlineData("legal/")]
        public void Path_Refused(string path)
        {
            Assert.Null(LicenseRules.ValidatePath(path, out string reason));
            Assert.False(string.IsNullOrEmpty(reason));
        }

        // ---------------------------------------------------------------- the fingerprint

        [Fact]
        public void Fingerprint_IgnoresLineEndingsAndByteOrderMark()
        {
            string expected = LicenseRules.Fingerprint("MIT", "a\nb\n", "c\nd");

            Assert.StartsWith("sha256:", expected);
            Assert.Equal(expected, LicenseRules.Fingerprint("MIT", "a\r\nb\r\n", "c\rd"));
            Assert.Equal(expected, LicenseRules.Fingerprint(" MIT ", "\uFEFFa\nb\n", "\uFEFFc\nd"));
        }

        [Fact]
        public void Fingerprint_DiffersForEveryField_AndHasNoAmbiguousBorders()
        {
            string[] all =
            {
                LicenseRules.Fingerprint("MIT", "text", null),
                LicenseRules.Fingerprint("MIT", "text", ""),
                LicenseRules.Fingerprint("MIT", "text ", null),
                LicenseRules.Fingerprint("MIT", "text", "eula"),
                LicenseRules.Fingerprint("MIT", "texteula", null),
                LicenseRules.Fingerprint("MIT", "texteul", "a"),
                LicenseRules.Fingerprint("MITtext", "", "eula"),
                LicenseRules.Fingerprint("mit", "text", null)
            };

            Assert.Equal(all.Length, all.Distinct().Count());
        }

        // ---------------------------------------------------------------- decisions

        [Theory]
        [InlineData(LicenseStatus.NotDeclared, false)]
        [InlineData(LicenseStatus.Accepted, false)]
        [InlineData(LicenseStatus.Unreadable, false)]
        [InlineData(LicenseStatus.NotAccepted, true)]
        [InlineData(LicenseStatus.Changed, true)]
        public void MustAsk_OnlyForAnOpenLicense(LicenseStatus status, bool expected)
        {
            Assert.Equal(expected, LicenseRules.MustAsk(status));
        }

        private static List<string> WillLoad(string[] disabled, params string[] keys)
        {
            return LicenseRules.WillLoad(keys, disabled, key => key.Split('@')[0], key => key.Split('@')[1]);
        }

        [Fact]
        public void WillLoad_TakesTheNewestEnabledCopyOfEachMod()
        {
            Assert.Equal(new[] { "a@1.10.0", "b@1.0.0" }, WillLoad(new string[0], "a@1.9.0", "a@1.10.0", "b@1.0.0"));
            Assert.Equal(new[] { "a@1.9.0" }, WillLoad(new[] { "a@1.10.0", "b" }, "a@1.9.0", "a@1.10.0", "b@1.0.0"));
            Assert.Empty(WillLoad(new[] { "a@1.0.0" }, "a@1.0.0"));
        }

        [Fact]
        public void WillLoad_TwoNewestCopies_ReturnsBoth()
        {
            List<string[]> copies = new List<string[]> { new[] { "a", "1.0.0", "x" }, new[] { "a", "1.0.0", "y" } };

            Assert.Equal(2, LicenseRules.WillLoad(copies, new List<string>(), c => c[0], c => c[1]).Count);
        }

        private static LicenseInfo Copy(string version, string side) => new LicenseInfo { ModId = "a", Version = version, Side = side };

        [Theory]
        [InlineData("server", false)]
        [InlineData("Server", false)]
        [InlineData("1", false)]
        [InlineData("universal", true)]
        [InlineData("client", true)]
        [InlineData("Server, Client", true)]
        [InlineData(null, true)]
        [InlineData("everywhere", true)]
        public void WillLoad_OnAServer_LeavesOutServerSideMods_SingleplayerDoesNot(string side, bool onServer)
        {
            LicenseInfo[] copies = { Copy("1.0.0", side) };

            Assert.Equal(onServer ? copies : new LicenseInfo[0], LicenseRules.WillLoad(copies, new List<string>(), onServer: true));
            Assert.Equal(copies, LicenseRules.WillLoad(copies, new List<string>(), onServer: false));
        }

        [Fact]
        public void WillLoad_OnAServer_NewestIsServerSide_NoOlderCopyTakesItsPlace()
        {
            LicenseInfo older = Copy("1.0.0", "universal");
            LicenseInfo newest = Copy("2.0.0", "server");

            Assert.Empty(LicenseRules.WillLoad(new[] { older, newest }, new List<string>(), onServer: true));
            Assert.Equal(new[] { older }, LicenseRules.WillLoad(new[] { older, newest }, new List<string> { "a@2.0.0" }, onServer: true));
        }
    }
}
