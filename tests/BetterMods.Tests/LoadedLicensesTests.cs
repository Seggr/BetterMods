using System.Collections.Generic;
using System.IO;
using BetterMods.Licensing;
using Xunit;

namespace BetterMods.Tests
{
    public class LoadedLicensesTests
    {
        private const string ModInfo = "{\"modid\":\"alpha\",\"version\":\"1.0.0\",\"custom\":{\"license\":{\"type\":\"MIT\",\"baseLicense\":\"L.txt\"}}}";

        /// <summary>As <c>LicenseStore.Inspect</c>: null when there is nothing at the path.</summary>
        private static LicenseInfo Inspect(string path) => File.Exists(path) || Directory.Exists(path) ? LicenseReader.Read(path) : null;

        private static LicenseInfo Capture(string path, bool cannotDeclare = false)
        {
            LoadedLicenses loaded = new LoadedLicenses(new[] { new LoadedMod { ModId = "alpha", Version = "1.0.0", Path = path, CannotDeclare = cannotDeclare } }, Inspect);
            Assert.True(loaded.TryGet("ALPHA", out LicenseInfo info));
            Assert.False(loaded.TryGet("beta", out _));
            return info;
        }

        [Fact]
        public void TheLicenseThatWasLoaded_Stays_WhateverHappensToTheFile()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string zip = temp.Zip("alpha.zip", ("modinfo.json", ModInfo), ("L.txt", "one"));
            LoadedLicenses loaded = new LoadedLicenses(new[] { new LoadedMod { ModId = "alpha", Path = zip } }, Inspect);

            File.Delete(zip);
            Assert.True(loaded.TryGet("alpha", out LicenseInfo gone));
            Assert.Equal("one", gone.BaseText);

            temp.Zip("alpha.zip", ("modinfo.json", ModInfo), ("L.txt", "two"));
            Assert.True(loaded.TryGet("alpha", out LicenseInfo replaced));
            Assert.Equal("one", replaced.BaseText);
        }

        [Fact]
        public void AMissingOrReplacedFile_IsUnreadable_NotUndeclared()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();

            LicenseInfo missing = Capture(temp.File("gone.zip"));
            Assert.Equal("alpha", missing.ModId);
            Assert.NotNull(missing.Problem);

            Assert.NotNull(Capture(temp.Zip("other.zip", ("modinfo.json", "{\"modid\":\"other\"}"))).Problem);
            Assert.Contains("modinfo.json", Capture(temp.Zip("broken.zip", ("modinfo.json", "{"))).Problem);
        }

        [Fact]
        public void ALooseFile_HasNoProblem_AndNothingDeclared()
        {
            LicenseInfo info = Capture("alpha.dll", cannotDeclare: true);

            Assert.Null(info.Problem);
            Assert.Null(info.Declaration);
        }

        [Fact]
        public void All_HasEachModOnce()
        {
            List<LoadedMod> mods = new List<LoadedMod>
            {
                new LoadedMod { ModId = "a", CannotDeclare = true }, new LoadedMod { ModId = "A", CannotDeclare = true }, new LoadedMod { ModId = null }
            };

            Assert.Single(new LoadedLicenses(mods, Inspect).All);
        }
    }
}
