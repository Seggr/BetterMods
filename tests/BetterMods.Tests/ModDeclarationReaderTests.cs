using System;
using System.Collections.Generic;
using System.IO;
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
    }
}
