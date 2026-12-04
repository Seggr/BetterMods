using System.Collections.Generic;
using BetterMods.Profiles;
using Xunit;

namespace BetterMods.Tests
{
    public class ProfileFileRulesTests
    {
        private static readonly StaleArrayAction Import = StaleArrayAction.Import;
        private static readonly StaleArrayAction NewId = StaleArrayAction.ImportWithNewId;
        private static readonly StaleArrayAction Skip = StaleArrayAction.SkipHasFile;

        // ---------------------------------------------------------------- IsProfileFileName

        [Theory]
        [InlineData("a.json")]
        [InlineData("A.JSON")]
        [InlineData("survival-2.json")]
        [InlineData("a.b.json")]
        public void IsProfileFileName_True(string name)
        {
            Assert.True(ProfileFileRules.IsProfileFileName(name));
        }

        [Theory]
        [InlineData(".a.json")]
        [InlineData("a.json.tmp")]
        [InlineData("a.json.deleted")]
        [InlineData("a.json.2.deleted")]
        [InlineData(".json")]
        [InlineData("x/a.json")]
        [InlineData("x\\a.json")]
        [InlineData("a.txt")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void IsProfileFileName_False(string name)
        {
            Assert.False(ProfileFileRules.IsProfileFileName(name));
        }

        // ---------------------------------------------------------------- FileNameFor

        [Theory]
        [InlineData("Survival", "survival.json")]
        [InlineData("Profile 2", "profile-2.json")]
        [InlineData("  My  Big   Pack!  ", "my-big-pack.json")]
        [InlineData("Café & Co", "caf-co.json")]
        [InlineData("con", "con-profile.json")]
        public void FileNameFor_FollowsTheSlugRules(string name, string expected)
        {
            Assert.Equal(expected, ProfileFileRules.FileNameFor(name, null));
            Assert.Equal(ProfileShareFormat.MakeSlug(name) + ".json", ProfileFileRules.FileNameFor(name, new string[0]));
        }

        [Fact]
        public void FileNameFor_Clash_CountsUp_CaseInsensitively()
        {
            Assert.Equal("survival-2.json", ProfileFileRules.FileNameFor("Survival", new[] { "SURVIVAL.json" }));
            Assert.Equal("survival-3.json", ProfileFileRules.FileNameFor("Survival", new[] { "survival.json", "Survival-2.JSON" }));
            Assert.Equal("survival.json", ProfileFileRules.FileNameFor("Survival", new[] { "survival-2.json", "other.json" }));
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        [InlineData("!!!")]
        public void FileNameFor_EmptyName_IsProfileJson(string name)
        {
            Assert.Equal("profile.json", ProfileFileRules.FileNameFor(name, null));
            Assert.Equal("profile-2.json", ProfileFileRules.FileNameFor(name, new[] { "profile.json" }));
        }

        // ---------------------------------------------------------------- FileNameFits

        [Theory]
        [InlineData("survival.json", "Survival")]
        [InlineData("survival-2.json", "Survival")]
        [InlineData("survival-17.json", "Survival")]
        [InlineData("SURVIVAL.JSON", "Survival")]
        [InlineData("profile-2.json", "Profile 2")]
        [InlineData("profile-2-3.json", "Profile 2")]
        [InlineData("profile-2.json", "Profile")] // the clash name of "Profile": ambiguous with "Profile 2" by design
        [InlineData("profile.json", "")]
        public void FileNameFits_True(string file, string name)
        {
            Assert.True(ProfileFileRules.FileNameFits(file, name));
        }

        [Theory]
        [InlineData("survival-1.json", "Survival")]
        [InlineData("survival-0.json", "Survival")]
        [InlineData("survival-02.json", "Survival")]
        [InlineData("survival-.json", "Survival")]
        [InlineData("survival-x.json", "Survival")]
        [InlineData("survivalist.json", "Survival")]
        [InlineData("other.json", "Survival")]
        [InlineData("survival.json.deleted", "Survival")]
        [InlineData(null, "Survival")]
        [InlineData("profile-3.json", "Profile 3 Extra")]
        public void FileNameFits_False(string file, string name)
        {
            Assert.False(ProfileFileRules.FileNameFits(file, name));
        }

        [Fact]
        public void FileNameFits_CaseOnlyRename_StillFits()
        {
            string file = ProfileFileRules.FileNameFor("survival", null);
            Assert.True(ProfileFileRules.FileNameFits(file, "SURVIVAL"));
            Assert.True(ProfileFileRules.FileNameFits(file, "Survival"));
            Assert.True(ProfileFileRules.FileNameFits("survival-2.json", "SuRvIvAl"));
        }

        [Fact]
        public void FileNameFits_EveryNameFileNameForGives()
        {
            List<string> taken = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                string file = ProfileFileRules.FileNameFor("My Pack", taken);
                Assert.True(ProfileFileRules.FileNameFits(file, "My Pack"), file);
                taken.Add(file);
            }
        }

        // ---------------------------------------------------------------- DeletedFileName

        [Fact]
        public void DeletedFileName_CountsUpWhenTaken()
        {
            Assert.Equal("a.json.deleted", ProfileFileRules.DeletedFileName("a.json", null));
            Assert.Equal("a.json.2.deleted", ProfileFileRules.DeletedFileName("a.json", new[] { "a.json.deleted" }));
            Assert.Equal("a.json.3.deleted", ProfileFileRules.DeletedFileName("a.json", new[] { "A.JSON.DELETED", "a.json.2.deleted" }));
        }

        [Fact]
        public void DeletedFileName_IsNeverReadAsAProfile()
        {
            Assert.False(ProfileFileRules.IsProfileFileName(ProfileFileRules.DeletedFileName("a.json", null)));
            Assert.False(ProfileFileRules.IsProfileFileName(ProfileFileRules.DeletedFileName("a.json", new[] { "a.json.deleted" })));
        }

        [Fact]
        public void DeletedFileName_EmptyName_HasAFallback()
        {
            Assert.Equal("profile.json.deleted", ProfileFileRules.DeletedFileName(null, null));
            Assert.Equal("profile.json.deleted", ProfileFileRules.DeletedFileName("", null));
        }

        // ---------------------------------------------------------------- FormatVersionToWrite

        [Theory]
        [InlineData(0, 1)]
        [InlineData(-1, 1)]
        [InlineData(1, 1)]
        [InlineData(5, 5)]
        public void FormatVersionToWrite_NeverLowers(int file, int expected)
        {
            Assert.Equal(1, ProfileFileRules.CurrentFormatVersion);
            Assert.Equal(expected, ProfileFileRules.FormatVersionToWrite(file));
        }

        // ---------------------------------------------------------------- NeedsNewId

        [Fact]
        public void NeedsNewId_BlankOrWhitespace_IsTrue()
        {
            Assert.Equal(new[] { true, true, true, false }, ProfileFileRules.NeedsNewId(new[] { null, "", "  \t", "p1" }));
        }

        [Fact]
        public void NeedsNewId_Duplicate_SecondGetsANewId()
        {
            Assert.Equal(new[] { false, false, true, true }, ProfileFileRules.NeedsNewId(new[] { "p1", "p2", "p1", "p1" }));
        }

        [Fact]
        public void NeedsNewId_IdsAreTrimmed()
        {
            Assert.Equal(new[] { false, true }, ProfileFileRules.NeedsNewId(new[] { " p1", "p1  " }));
        }

        [Fact]
        public void NeedsNewId_IsOrdinal()
        {
            Assert.Equal(new[] { false, false }, ProfileFileRules.NeedsNewId(new[] { "P1", "p1" }));
        }

        [Fact]
        public void NeedsNewId_NullInput_IsEmpty()
        {
            Assert.Empty(ProfileFileRules.NeedsNewId(null));
            Assert.Empty(ProfileFileRules.NeedsNewId(new string[0]));
        }

        // ---------------------------------------------------------------- PlanStaleArray

        [Fact]
        public void PlanStaleArray_IdWithAFile_IsSkipped()
        {
            Assert.Equal(new[] { Skip, Import }, ProfileFileRules.PlanStaleArray(new[] { "p1" }, new[] { "p1", "p2" }));
        }

        [Fact]
        public void PlanStaleArray_FileIdsAreTrimmed()
        {
            Assert.Equal(new[] { Skip, Skip }, ProfileFileRules.PlanStaleArray(new[] { " p1 ", null, "" }, new[] { "p1", "  p1" }));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void PlanStaleArray_BlankId_ImportsWithANewId(string id)
        {
            Assert.Equal(new[] { NewId }, ProfileFileRules.PlanStaleArray(new[] { "p1" }, new[] { id }));
        }

        [Fact]
        public void PlanStaleArray_BlankFileIds_DoNotSkipBlankArrayIds()
        {
            Assert.Equal(new[] { NewId }, ProfileFileRules.PlanStaleArray(new[] { "", "  " }, new[] { " " }));
        }

        [Fact]
        public void PlanStaleArray_DuplicateInTheArray_ImportsThenNewId()
        {
            Assert.Equal(new[] { Import, NewId, NewId }, ProfileFileRules.PlanStaleArray(new string[0], new[] { "p1", "p1", " p1 " }));
        }

        [Fact]
        public void PlanStaleArray_DuplicateThatHasAFile_IsSkippedBothTimes()
        {
            Assert.Equal(new[] { Skip, Import, Skip }, ProfileFileRules.PlanStaleArray(new[] { "p1" }, new[] { "p1", "p2", "p1" }));
        }

        [Fact]
        public void PlanStaleArray_NullInputs()
        {
            Assert.Empty(ProfileFileRules.PlanStaleArray(new[] { "p1" }, null));
            Assert.Empty(ProfileFileRules.PlanStaleArray(null, null));
            Assert.Equal(new[] { Import, NewId }, ProfileFileRules.PlanStaleArray(null, new[] { "p1", "p1" }));
        }
    }
}
