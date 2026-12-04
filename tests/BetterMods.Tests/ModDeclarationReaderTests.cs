using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BetterMods.Config;
using Xunit;

namespace BetterMods.Tests
{
    public class ModDeclarationReaderTests
    {
        private const string Root = ModDeclarationReader.FileName;

        // ---------------------------------------------------------------- zips: which entry

        [Fact]
        public void Zip_RootEntryBeatsTheAssetEntry()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("mymod.zip",
                ("modinfo.json", "{}"),
                ("assets/mymod/config/" + Root, "asset"),
                (Root, "root"));

            List<string> warnings = new List<string>();
            string text = ModDeclarationReader.ReadFromZip(zip, "mymod", out string foundAt, warnings);

            Assert.Equal("root", text);
            Assert.Equal("mymod.zip!" + Root, foundAt);
            Assert.Empty(warnings);
        }

        [Fact]
        public void Zip_AssetEntryIsTheFallback()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("mymod.zip", ("assets/mymod/config/" + Root, "asset"));

            string text = ModDeclarationReader.ReadFromZip(zip, "mymod", out string foundAt, null);

            Assert.Equal("asset", text);
            Assert.Equal("mymod.zip!assets/mymod/config/" + Root, foundAt);
        }

        [Fact]
        public void Zip_OtherModsAssetOrNestedCopy_IsNotFound()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("mymod.zip",
                ("assets/othermod/config/" + Root, "other"),
                ("sub/" + Root, "nested"),
                ("assets/mymod/" + Root, "wrong folder"));

            List<string> warnings = new List<string>();
            Assert.Null(ModDeclarationReader.ReadFromZip(zip, "mymod", out string foundAt, warnings));
            Assert.Null(foundAt);
            Assert.Empty(warnings);
        }

        [Theory]
        [InlineData("BetterMods-Config.JSON")]
        [InlineData("./bettermods-config.json")]
        [InlineData("/bettermods-config.json")]
        [InlineData(".\\bettermods-config.json")]
        public void Zip_RootEntryName_MatchesRegardlessOfCaseAndSlashes(string entryName)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("m.zip", (entryName, "found"));

            string text = ModDeclarationReader.ReadFromZip(zip, "mymod", out string foundAt, null);

            Assert.Equal("found", text);
            Assert.StartsWith("m.zip!", foundAt);
            Assert.DoesNotContain("\\", foundAt);
            Assert.DoesNotContain("./", foundAt);
        }

        [Theory]
        [InlineData("assets\\mymod\\config\\bettermods-config.json")]
        [InlineData("Assets/MyMod/Config/BetterMods-Config.json")]
        [InlineData("./assets/mymod/config/bettermods-config.json")]
        public void Zip_AssetEntryName_MatchesRegardlessOfCaseAndSlashes(string entryName)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("m.zip", (entryName, "found"));

            string text = ModDeclarationReader.ReadFromZip(zip, "mymod", out string foundAt, null);

            Assert.Equal("found", text);
            Assert.Equal("m.zip!" + ModDeclarationReader.NormalizeEntryName(entryName), foundAt);
            Assert.DoesNotContain("\\", foundAt);
        }

        [Fact]
        public void Zip_Utf8BomIsStripped()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("m.zip", (Root, "﻿{\"format\":1}"));
            Assert.Equal("{\"format\":1}", ModDeclarationReader.ReadFromZip(zip, "m", out _, null));
        }

        // ---------------------------------------------------------------- zips: limits and damage

        [Fact]
        public void Zip_SizeCap()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string atCap = temp.Zip("at.zip", (Root, new string('a', (int)ModDeclarationReader.MaxBytes)));
            string overCap = temp.Zip("over.zip", (Root, new string('a', (int)ModDeclarationReader.MaxBytes + 1)));

            List<string> warnings = new List<string>();
            string text = ModDeclarationReader.ReadFromZip(atCap, "m", out _, warnings);
            Assert.Equal((int)ModDeclarationReader.MaxBytes, text.Length);
            Assert.Empty(warnings);

            Assert.Null(ModDeclarationReader.ReadFromZip(overCap, "m", out string foundAt, warnings));
            Assert.Null(foundAt);
            Assert.Single(warnings);
            Assert.Contains("larger than 1024 KB", warnings[0]);
            Assert.StartsWith("over.zip!" + Root, warnings[0]);
        }

        [Fact]
        public void Zip_Corrupt_WarnsAndReturnsNull()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string bad = temp.Write("bad.zip", "this is not a zip file at all");

            List<string> warnings = new List<string>();
            Assert.Null(ModDeclarationReader.ReadFromZip(bad, "m", out string foundAt, warnings));
            Assert.Null(foundAt);
            Assert.Single(warnings);
            Assert.StartsWith("bad.zip", warnings[0]);
        }

        [Fact]
        public void Zip_Missing_WarnsAndReturnsNull()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            List<string> warnings = new List<string>();
            Assert.Null(ModDeclarationReader.ReadFromZip(temp.File("gone.zip"), "m", out _, warnings));
            Assert.Single(warnings);

            Assert.Null(ModDeclarationReader.ReadFromZip(null, "m", out _, warnings));
            Assert.Null(ModDeclarationReader.ReadFromZip("", "m", out _, warnings));
            Assert.Single(warnings);
        }

        [Theory]
        [InlineData("..")]
        [InlineData(".")]
        [InlineData("a/b")]
        [InlineData("a\\b")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        [InlineData("bad|id")]
        public void UnsafeModId_SkipsTheAssetLookup(string modId)
        {
            Assert.Null(ModDeclarationReader.AssetEntry(modId));

            using ConfigTempFolder temp = new ConfigTempFolder();
            string entry = "assets/" + modId + "/config/" + Root;
            string zip = temp.Zip("m.zip", (entry, "should not be read"), ("assets/../config/" + Root, "nor this"));

            List<string> warnings = new List<string>();
            Assert.Null(ModDeclarationReader.ReadFromZip(zip, modId, out _, warnings));
            Assert.Empty(warnings);
        }

        [Fact]
        public void AssetEntry_SafeModId()
        {
            Assert.Equal("assets/mymod/config/bettermods-config.json", ModDeclarationReader.AssetEntry("mymod"));
            Assert.Equal("assets/My.Mod/config/bettermods-config.json", ModDeclarationReader.AssetEntry("My.Mod"));
        }

        [Fact]
        public void Zip_OpensWhileAnotherHandleHoldsIt()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("held.zip", (Root, "ok"));

            using (FileStream holder = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                List<string> warnings = new List<string>();
                Assert.Equal("ok", ModDeclarationReader.ReadFromZip(zip, "m", out _, warnings));
                Assert.Empty(warnings);
            }

            using (FileStream writer = new FileStream(zip, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            {
                List<string> warnings = new List<string>();
                Assert.Equal("ok", ModDeclarationReader.ReadFromZip(zip, "m", out _, warnings));
                Assert.Empty(warnings);
            }
        }

        [Fact]
        public void ReadText_DispatchesOnIsZip()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("m.zip", (Root, "from zip"));
            temp.Write("folder\\" + Root, "from folder");

            Assert.Equal("from zip", ModDeclarationReader.ReadText(zip, true, "m", out _, null));
            Assert.Equal("from folder", ModDeclarationReader.ReadText(temp.File("folder"), false, "m", out _, null));
        }

        // ---------------------------------------------------------------- folders

        [Fact]
        public void Folder_RootBeatsAsset()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("mymod\\" + Root, "root");
            temp.Write("mymod\\assets\\mymod\\config\\" + Root, "asset");

            List<string> warnings = new List<string>();
            Assert.Equal("root", ModDeclarationReader.ReadFromFolder(temp.File("mymod"), "mymod", out string foundAt, warnings));
            Assert.Equal("mymod/" + Root, foundAt);
            Assert.Empty(warnings);
        }

        [Fact]
        public void Folder_AssetFallback_WithForwardSlashFoundAt()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("modfolder\\assets\\mymod\\config\\" + Root, "asset");

            Assert.Equal("asset", ModDeclarationReader.ReadFromFolder(temp.File("modfolder") + "\\", "mymod", out string foundAt, null));
            Assert.Equal("modfolder/assets/mymod/config/" + Root, foundAt);
        }

        [Fact]
        public void Folder_FallsBackToTheLowercaseModId()
        {
            // Asset folders are conventionally lower case while the declared mod id may not be.
            // On a case-insensitive file system (Windows) the exact-case candidate already finds the
            // file, so this asserts only that a mixed-case id finds the lower-case folder; the
            // dedicated lower-case candidate only changes the outcome on a case-sensitive one.
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("modfolder\\assets\\mymod\\config\\" + Root, "asset");

            Assert.Equal("asset", ModDeclarationReader.ReadFromFolder(temp.File("modfolder"), "MyMod", out string foundAt, null));
            Assert.EndsWith("/config/" + Root, foundAt);
            Assert.StartsWith("modfolder/assets/", foundAt);
        }

        [Fact]
        public void Folder_SizeCap()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("big\\" + Root, new string('a', (int)ModDeclarationReader.MaxBytes + 1));

            List<string> warnings = new List<string>();
            Assert.Null(ModDeclarationReader.ReadFromFolder(temp.File("big"), "big", out string foundAt, warnings));
            Assert.Null(foundAt);
            Assert.Single(warnings);
            Assert.Contains("larger than 1024 KB", warnings[0]);
        }

        [Fact]
        public void Folder_NothingThere_IsNullWithoutWarnings()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            Directory.CreateDirectory(temp.File("empty"));

            List<string> warnings = new List<string>();
            Assert.Null(ModDeclarationReader.ReadFromFolder(temp.File("empty"), "empty", out _, warnings));
            Assert.Null(ModDeclarationReader.ReadFromFolder(temp.File("missing"), "missing", out _, warnings));
            Assert.Null(ModDeclarationReader.ReadFromFolder(null, "x", out _, warnings));
            Assert.Empty(warnings);
        }

        [Fact]
        public void Folder_UnsafeModId_SkipsTheAssetLookup()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("modfolder\\assets\\x\\config\\" + Root, "asset");
            temp.Write("modfolder\\config\\" + Root, "escaped");

            List<string> warnings = new List<string>();
            Assert.Null(ModDeclarationReader.ReadFromFolder(temp.File("modfolder"), "..", out _, warnings));
            Assert.Null(ModDeclarationReader.ReadFromFolder(temp.File("modfolder"), "x/../x", out _, warnings));
            Assert.Empty(warnings);
        }

        // ---------------------------------------------------------------- NormalizeEntryName

        [Theory]
        [InlineData("a/b.json", "a/b.json")]
        [InlineData("a\\b.json", "a/b.json")]
        [InlineData("./a.json", "a.json")]
        [InlineData("././a.json", "a.json")]
        [InlineData(".\\a.json", "a.json")]
        [InlineData("/a.json", "a.json")]
        [InlineData("//a.json", "a.json")]
        [InlineData("", "")]
        [InlineData(null, "")]
        public void NormalizeEntryName(string input, string expected)
        {
            Assert.Equal(expected, ModDeclarationReader.NormalizeEntryName(input));
        }

        // ---------------------------------------------------------------- ReadAll: declaration + ConfigLib

        private const string ConfigLib = ModDeclarationReader.ConfigLibFileName;
        private const string AssetDeclaration = "assets/mymod/config/" + Root;
        private const string AssetConfigLib = "assets/mymod/config/" + ConfigLib;

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void ReadAll_Zip_FindsEachPartOnItsOwn(bool withDeclaration, bool withConfigLib)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            List<(string, string)> entries = new List<(string, string)> { ("modinfo.json", "{}") };
            if (withDeclaration) entries.Add((AssetDeclaration, "decl"));
            if (withConfigLib) entries.Add((AssetConfigLib, "cfglib"));
            string zip = temp.Zip("mymod.zip", entries.ToArray());

            List<string> warnings = new List<string>();
            ModDeclarationTexts texts = ModDeclarationReader.ReadAll(zip, true, "mymod", warnings);

            Assert.NotNull(texts);
            Assert.Empty(warnings);
            Assert.Equal(withDeclaration ? "decl" : null, texts.DeclarationText);
            Assert.Equal(withDeclaration ? "mymod.zip!" + AssetDeclaration : null, texts.DeclarationFoundAt);
            Assert.Equal(withConfigLib ? "cfglib" : null, texts.ConfigLibText);
            Assert.Equal(withConfigLib ? "mymod.zip!" + AssetConfigLib : null, texts.ConfigLibFoundAt);
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void ReadAll_Folder_FindsEachPartOnItsOwn(bool withDeclaration, bool withConfigLib)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("mymod\\modinfo.json", "{}");
            if (withDeclaration) temp.Write("mymod\\assets\\mymod\\config\\" + Root, "decl");
            if (withConfigLib) temp.Write("mymod\\assets\\mymod\\config\\" + ConfigLib, "cfglib");

            List<string> warnings = new List<string>();
            ModDeclarationTexts texts = ModDeclarationReader.ReadAll(temp.File("mymod"), false, "mymod", warnings);

            Assert.NotNull(texts);
            Assert.Empty(warnings);
            Assert.Equal(withDeclaration ? "decl" : null, texts.DeclarationText);
            Assert.Equal(withDeclaration ? "mymod/" + AssetDeclaration : null, texts.DeclarationFoundAt);
            Assert.Equal(withConfigLib ? "cfglib" : null, texts.ConfigLibText);
            Assert.Equal(withConfigLib ? "mymod/" + AssetConfigLib : null, texts.ConfigLibFoundAt);
        }

        [Fact]
        public void ReadAll_Zip_RootDeclarationAndConfigLib_BothRead()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("mymod.zip", (Root, "root"), (AssetDeclaration, "asset"), (AssetConfigLib, "cfglib"));

            ModDeclarationTexts texts = ModDeclarationReader.ReadAll(zip, true, "mymod", null);

            Assert.Equal("root", texts.DeclarationText);
            Assert.Equal("mymod.zip!" + Root, texts.DeclarationFoundAt);
            Assert.Equal("cfglib", texts.ConfigLibText);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ReadAll_Zip_ModIdDomainBeatsAnotherDomain_InEitherOrder(bool modIdFirst)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            (string, string) other = ("assets/other/config/" + ConfigLib, "other");
            (string, string) own = (AssetConfigLib, "own");
            string zip = modIdFirst ? temp.Zip("mymod.zip", own, other) : temp.Zip("mymod.zip", other, own);

            List<string> warnings = new List<string>();
            ModDeclarationTexts texts = ModDeclarationReader.ReadAll(zip, true, "mymod", warnings);

            Assert.Equal("own", texts.ConfigLibText);
            Assert.Equal("mymod.zip!" + AssetConfigLib, texts.ConfigLibFoundAt);
            Assert.Empty(warnings);
        }

        [Fact]
        public void ReadAll_Folder_ModIdDomainBeatsAnotherDomain()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("mymod\\assets\\aaa\\config\\" + ConfigLib, "aaa");
            temp.Write("mymod\\assets\\other\\config\\" + ConfigLib, "other");
            temp.Write("mymod\\assets\\mymod\\config\\" + ConfigLib, "own");

            List<string> warnings = new List<string>();
            ModDeclarationTexts texts = ModDeclarationReader.ReadAll(temp.File("mymod"), false, "mymod", warnings);

            Assert.Equal("own", texts.ConfigLibText);
            Assert.Equal("mymod/" + AssetConfigLib, texts.ConfigLibFoundAt);
            Assert.Empty(warnings);
        }

        [Fact]
        public void ReadAll_Zip_OnlyOtherDomains_FirstByNameWins()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("mymod.zip",
                ("assets/zeta/config/" + ConfigLib, "zeta"),
                ("assets/Beta/config/" + ConfigLib, "beta"),
                ("assets/alpha/config/" + ConfigLib, "alpha"));

            ModDeclarationTexts texts = ModDeclarationReader.ReadAll(zip, true, "mymod", null);

            Assert.Equal("alpha", texts.ConfigLibText);
            Assert.Equal("mymod.zip!assets/alpha/config/" + ConfigLib, texts.ConfigLibFoundAt);
        }

        [Theory]
        [InlineData("Assets\\MyMod\\Config\\ConfigLib-Patches.JSON")]
        [InlineData("./assets/mymod/config/configlib-patches.json")]
        [InlineData("/assets/mymod/config/configlib-patches.json")]
        public void ReadAll_Zip_ConfigLibEntryName_MatchesRegardlessOfCaseAndSlashes(string entryName)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("m.zip", (entryName, "found"));

            ModDeclarationTexts texts = ModDeclarationReader.ReadAll(zip, true, "mymod", null);

            Assert.Equal("found", texts.ConfigLibText);
            Assert.Equal("m.zip!" + ModDeclarationReader.NormalizeEntryName(entryName), texts.ConfigLibFoundAt);
            Assert.DoesNotContain("\\", texts.ConfigLibFoundAt);
        }

        [Theory]
        [InlineData("assets/mymod/config/sub/configlib-patches.json")]
        [InlineData("assets/mymod/configlib-patches.json")]
        [InlineData("configlib-patches.json")]
        [InlineData("assets/../config/configlib-patches.json")]
        public void ReadAll_Zip_ConfigLibInTheWrongPlace_IsNotFound(string entryName)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("m.zip", (entryName, "nope"));

            List<string> warnings = new List<string>();
            ModDeclarationTexts texts = ModDeclarationReader.ReadAll(zip, true, "mymod", warnings);

            Assert.Null(texts.ConfigLibText);
            Assert.Null(texts.ConfigLibFoundAt);
            Assert.Empty(warnings);
        }

        [Fact]
        public void ReadAll_Zip_OversizedConfigLib_WarnsAndIsNull_DeclarationStillRead()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("mymod.zip",
                (AssetDeclaration, "decl"),
                (AssetConfigLib, new string('a', (int)ModDeclarationReader.MaxBytes + 1)));

            List<string> warnings = new List<string>();
            ModDeclarationTexts texts = ModDeclarationReader.ReadAll(zip, true, "mymod", warnings);

            Assert.Equal("decl", texts.DeclarationText);
            Assert.Equal("mymod.zip!" + AssetDeclaration, texts.DeclarationFoundAt);
            Assert.Null(texts.ConfigLibText);
            Assert.Null(texts.ConfigLibFoundAt);
            Assert.Single(warnings);
            Assert.StartsWith("mymod.zip!" + AssetConfigLib, warnings[0]);
            Assert.Contains("larger than 1024 KB", warnings[0]);
        }

        [Fact]
        public void ReadAll_Folder_OversizedConfigLib_WarnsAndIsNull_DeclarationStillRead()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("mymod\\" + Root, "decl");
            temp.Write("mymod\\assets\\mymod\\config\\" + ConfigLib, new string('a', (int)ModDeclarationReader.MaxBytes + 1));

            List<string> warnings = new List<string>();
            ModDeclarationTexts texts = ModDeclarationReader.ReadAll(temp.File("mymod"), false, "mymod", warnings);

            Assert.Equal("decl", texts.DeclarationText);
            Assert.Equal("mymod/" + Root, texts.DeclarationFoundAt);
            Assert.Null(texts.ConfigLibText);
            Assert.Null(texts.ConfigLibFoundAt);
            Assert.Single(warnings);
            Assert.StartsWith("mymod/" + AssetConfigLib, warnings[0]);
            Assert.Contains("larger than 1024 KB", warnings[0]);
        }

        [Fact]
        public void ReadAll_ConfigLibAtTheCap_IsRead()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("mymod.zip", (AssetConfigLib, new string('a', (int)ModDeclarationReader.MaxBytes)));

            List<string> warnings = new List<string>();
            ModDeclarationTexts texts = ModDeclarationReader.ReadAll(zip, true, "mymod", warnings);

            Assert.Equal((int)ModDeclarationReader.MaxBytes, texts.ConfigLibText.Length);
            Assert.Empty(warnings);
        }

        [Fact]
        public void ReadAll_NothingToRead_IsNeverNull()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            List<string> warnings = new List<string>();

            foreach (ModDeclarationTexts texts in new[]
            {
                ModDeclarationReader.ReadAll(null, true, "m", warnings),
                ModDeclarationReader.ReadAll("", true, "m", warnings),
                ModDeclarationReader.ReadAll(null, false, "m", warnings),
                ModDeclarationReader.ReadAll(temp.File("missing"), false, "m", warnings)
            })
            {
                Assert.NotNull(texts);
                Assert.Null(texts.DeclarationText);
                Assert.Null(texts.ConfigLibText);
            }

            Assert.Empty(warnings);
        }

        [Fact]
        public void ReadAll_CorruptZip_WarnsOnce_BothNull()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string bad = temp.Write("bad.zip", "this is not a zip file at all");

            List<string> warnings = new List<string>();
            ModDeclarationTexts texts = ModDeclarationReader.ReadAll(bad, true, "m", warnings);

            Assert.NotNull(texts);
            Assert.Null(texts.DeclarationText);
            Assert.Null(texts.DeclarationFoundAt);
            Assert.Null(texts.ConfigLibText);
            Assert.Null(texts.ConfigLibFoundAt);
            Assert.Single(warnings);
            Assert.StartsWith("bad.zip", warnings[0]);
        }

        // ---------------------------------------------------------------- the old read methods ignore ConfigLib

        [Fact]
        public void ReadFromZip_NeverReadsConfigLib()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string onlyConfigLib = temp.Zip("only.zip", (AssetConfigLib, "cfglib"));
            string oversized = temp.Zip("big.zip", (AssetConfigLib, new string('a', (int)ModDeclarationReader.MaxBytes + 1)));
            string both = temp.Zip("both.zip", (AssetDeclaration, "decl"), (AssetConfigLib, "cfglib"));

            List<string> warnings = new List<string>();
            Assert.Null(ModDeclarationReader.ReadFromZip(onlyConfigLib, "mymod", out string foundAt, warnings));
            Assert.Null(foundAt);
            // Not even looked at, so an oversized one is not warned about either.
            Assert.Null(ModDeclarationReader.ReadFromZip(oversized, "mymod", out _, warnings));
            Assert.Equal("decl", ModDeclarationReader.ReadFromZip(both, "mymod", out foundAt, warnings));
            Assert.Equal("both.zip!" + AssetDeclaration, foundAt);
            Assert.Null(ModDeclarationReader.ReadText(onlyConfigLib, true, "mymod", out _, warnings));
            Assert.Empty(warnings);
        }

        [Fact]
        public void ReadFromFolder_NeverReadsConfigLib()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            temp.Write("only\\assets\\mymod\\config\\" + ConfigLib, "cfglib");
            temp.Write("big\\assets\\mymod\\config\\" + ConfigLib, new string('a', (int)ModDeclarationReader.MaxBytes + 1));
            temp.Write("both\\assets\\mymod\\config\\" + Root, "decl");
            temp.Write("both\\assets\\mymod\\config\\" + ConfigLib, "cfglib");

            List<string> warnings = new List<string>();
            Assert.Null(ModDeclarationReader.ReadFromFolder(temp.File("only"), "mymod", out string foundAt, warnings));
            Assert.Null(foundAt);
            Assert.Null(ModDeclarationReader.ReadFromFolder(temp.File("big"), "mymod", out _, warnings));
            Assert.Equal("decl", ModDeclarationReader.ReadFromFolder(temp.File("both"), "mymod", out foundAt, warnings));
            Assert.Equal("both/" + AssetDeclaration, foundAt);
            Assert.Null(ModDeclarationReader.ReadText(temp.File("only"), false, "mymod", out _, warnings));
            Assert.Empty(warnings);
        }

        // ---------------------------------------------------------------- ConfigLibDomain

        [Theory]
        [InlineData("assets/mymod/config/configlib-patches.json", "mymod")]
        [InlineData("Assets\\MyMod\\Config\\ConfigLib-Patches.JSON", "MyMod")]
        [InlineData("./assets/x/config/configlib-patches.json", "x")]
        [InlineData("/assets/my.mod/config/configlib-patches.json", "my.mod")]
        public void ConfigLibDomain_ValidEntry(string entryName, string expected)
        {
            Assert.Equal(expected, ModDeclarationReader.ConfigLibDomain(entryName));
        }

        [Theory]
        [InlineData("assets/x/config/sub/configlib-patches.json")]
        [InlineData("assets/x/configlib-patches.json")]
        [InlineData("assets/config/configlib-patches.json")]
        [InlineData("configlib-patches.json")]
        [InlineData("mods/x/config/configlib-patches.json")]
        [InlineData("assets/x/settings/configlib-patches.json")]
        [InlineData("assets/x/config/bettermods-config.json")]
        [InlineData("assets/x/config/configlib-patches.json.bak")]
        [InlineData("assets/../config/configlib-patches.json")]
        [InlineData("assets/./config/configlib-patches.json")]
        [InlineData("assets//config/configlib-patches.json")]
        [InlineData("assets/ /config/configlib-patches.json")]
        [InlineData("")]
        [InlineData(null)]
        public void ConfigLibDomain_AnythingElse_IsNull(string entryName)
        {
            Assert.Null(ModDeclarationReader.ConfigLibDomain(entryName));
        }

        // ---------------------------------------------------------------- ChooseConfigLibEntry

        [Fact]
        public void ChooseConfigLibEntry_ModIdWins_WhereverItIs_Normalized()
        {
            string[] names =
            {
                "assets/aaa/config/" + ConfigLib,
                "assets\\mymod\\config\\" + ConfigLib,
                "assets/zzz/config/" + ConfigLib
            };

            Assert.Equal(AssetConfigLib, ModDeclarationReader.ChooseConfigLibEntry(names, "mymod"));
            Assert.Equal(AssetConfigLib, ModDeclarationReader.ChooseConfigLibEntry(names.Reverse().ToArray(), "mymod"));
        }

        [Fact]
        public void ChooseConfigLibEntry_ModIdMatchesCaseInsensitively()
        {
            string[] names = { "assets/aaa/config/" + ConfigLib, "assets/MyMod/config/" + ConfigLib };
            Assert.Equal("assets/MyMod/config/" + ConfigLib, ModDeclarationReader.ChooseConfigLibEntry(names, "mymod"));
        }

        [Theory]
        [InlineData("mymod")]
        [InlineData("")]
        [InlineData(null)]
        public void ChooseConfigLibEntry_NoModIdEntry_FirstByName_IndependentOfOrder(string modId)
        {
            string[] names =
            {
                "assets/zeta/config/" + ConfigLib,
                "assets/Beta/config/" + ConfigLib,
                "assets/alpha/config/" + ConfigLib
            };

            Assert.Equal("assets/alpha/config/" + ConfigLib, ModDeclarationReader.ChooseConfigLibEntry(names, modId));
            Assert.Equal("assets/alpha/config/" + ConfigLib, ModDeclarationReader.ChooseConfigLibEntry(names.Reverse().ToArray(), modId));
        }

        [Fact]
        public void ChooseConfigLibEntry_NothingUsable_IsNull()
        {
            Assert.Null(ModDeclarationReader.ChooseConfigLibEntry(null, "mymod"));
            Assert.Null(ModDeclarationReader.ChooseConfigLibEntry(new string[0], "mymod"));
            Assert.Null(ModDeclarationReader.ChooseConfigLibEntry(
                new[] { null, "", "modinfo.json", AssetDeclaration, "assets/mymod/" + ConfigLib }, "mymod"));
        }

        // ---------------------------------------------------------------- ParseConfigLibFileName

        [Theory]
        [InlineData("{\"file\":\"primitivesurvival5.json\"}", "primitivesurvival5.json")]
        [InlineData("{\"FILE\":\"primitivesurvival5.json\"}", "primitivesurvival5.json")]
        [InlineData("{\"File\":\"X.JSON\",\"settings\":[{\"code\":\"a\"}]}", "X.JSON")]
        [InlineData("// ConfigLib patches\n{ \"file\": \"my mod.json\" /* trailing */ }", "my mod.json")]
        public void ParseConfigLibFileName_ReturnsTheFile(string json, string expected)
        {
            List<string> warnings = new List<string>();
            Assert.Equal(expected, ModDeclarationReader.ParseConfigLibFileName(json, "m.zip!" + AssetConfigLib, warnings));
            Assert.Empty(warnings);
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("{\"settings\":[]}")]
        [InlineData("{\"file\":null}")]
        [InlineData("{\"files\":\"x.json\"}")]
        public void ParseConfigLibFileName_NoFile_IsNullWithoutWarning(string json)
        {
            List<string> warnings = new List<string>();
            Assert.Null(ModDeclarationReader.ParseConfigLibFileName(json, "src", warnings));
            Assert.Empty(warnings);
        }

        [Theory]
        [InlineData("{\"file\":5}")]
        [InlineData("{\"file\":true}")]
        [InlineData("{\"file\":{}}")]
        [InlineData("{\"file\":[\"x.json\"]}")]
        [InlineData("{\"file\":\"../x.json\"}")]
        [InlineData("{\"file\":\"..\\\\x.json\"}")]
        [InlineData("{\"file\":\"a/b.json\"}")]
        [InlineData("{\"file\":\"a\\\\b.json\"}")]
        [InlineData("{\"file\":\"C:x.json\"}")]
        [InlineData("{\"file\":\"x.yaml\"}")]
        [InlineData("{\"file\":\".json\"}")]
        [InlineData("{\"file\":\" x.json\"}")]
        [InlineData("{\"file\":\"x.json \"}")]
        [InlineData("{\"file\":")]
        [InlineData("not json")]
        [InlineData("[\"x.json\"]")]
        [InlineData("\"x.json\"")]
        [InlineData("")]
        [InlineData(null)]
        public void ParseConfigLibFileName_Unusable_IsNullWithAWarning(string json)
        {
            List<string> warnings = new List<string>();
            Assert.Null(ModDeclarationReader.ParseConfigLibFileName(json, "m.zip!" + AssetConfigLib, warnings));
            Assert.Single(warnings);
            Assert.StartsWith("m.zip!" + AssetConfigLib + ": ", warnings[0]);
            Assert.Contains("ignored", warnings[0]);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void ParseConfigLibFileName_NoSource_NamesTheFileInTheWarning(string source)
        {
            List<string> warnings = new List<string>();
            Assert.Null(ModDeclarationReader.ParseConfigLibFileName("{\"file\":5}", source, warnings));
            Assert.Single(warnings);
            Assert.StartsWith(ConfigLib + ": ", warnings[0]);
        }

        [Fact]
        public void ParseConfigLibFileName_NullWarnings_DoesNotThrow()
        {
            Assert.Null(ModDeclarationReader.ParseConfigLibFileName("{\"file\":5}", "src", null));
            Assert.Null(ModDeclarationReader.ParseConfigLibFileName("{", "src", null));
            Assert.Equal("x.json", ModDeclarationReader.ParseConfigLibFileName("{\"file\":\"x.json\"}", "src", null));
        }

        // ---------------------------------------------------------------- IsPlainJsonFileName

        [Theory]
        [InlineData("x.json")]
        [InlineData("X.JSON")]
        [InlineData("primitivesurvival5.json")]
        [InlineData("my mod.json")]
        [InlineData("my.mod.v2.json")]
        public void IsPlainJsonFileName_True(string name)
        {
            Assert.True(ModDeclarationReader.IsPlainJsonFileName(name));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(".json")]
        [InlineData(" x.json")]
        [InlineData("x.json ")]
        [InlineData("\tx.json")]
        [InlineData("a/b.json")]
        [InlineData("a\\b.json")]
        [InlineData("/x.json")]
        [InlineData("C:x.json")]
        [InlineData("../x.json")]
        [InlineData("x..json")]
        [InlineData("x.yaml")]
        [InlineData("x.json.bak")]
        [InlineData("xjson")]
        [InlineData("x\0.json")]
        public void IsPlainJsonFileName_False(string name)
        {
            Assert.False(ModDeclarationReader.IsPlainJsonFileName(name));
        }
    }
}
