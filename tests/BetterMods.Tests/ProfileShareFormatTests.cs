using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BetterMods.Profiles;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    public class ProfileShareFormatTests
    {
        // ---------------------------------------------------------------- helpers

        private static string Entry(string modId, string version, string name = null)
        {
            JObject item = new JObject { ["modid"] = modId, ["version"] = version };
            if (name != null) item["name"] = name;
            return item.ToString(Newtonsoft.Json.Formatting.None);
        }

        /// <summary>A file with the marker and the given raw <c>mods</c> entries.</summary>
        private static string File(params string[] rawEntries)
        {
            return "{\"format\":\"bettermods-profile\",\"formatVersion\":1,\"name\":\"Test\",\"mods\":[" + string.Join(",", rawEntries) + "]}";
        }

        private static SharedProfile ParseOk(string json)
        {
            SharedProfile profile = ProfileShareFormat.Parse(json, out string error);
            Assert.True(profile != null, "expected a profile, got error: " + error);
            Assert.Null(error);
            return profile;
        }

        private static string ParseFails(string json)
        {
            SharedProfile profile = ProfileShareFormat.Parse(json, out string error);
            Assert.Null(profile);
            Assert.False(string.IsNullOrEmpty(error));
            return error;
        }

        private static SharedProfileMod Mod(string modId, string version, string name = "")
        {
            return new SharedProfileMod { ModId = modId, Version = version, Name = name };
        }

        private static string Ids(SharedProfile profile) => string.Join(",", profile.Mods.Select(m => m.ModId + "@" + m.Version));

        // ---------------------------------------------------------------- constants

        [Fact]
        public void Constants_AreTheDocumentedOnes()
        {
            Assert.Equal("bettermods-profile", ProfileShareFormat.FormatName);
            Assert.Equal(1, ProfileShareFormat.FormatVersion);
            Assert.Equal(1048576, ProfileShareFormat.MaxChars);
            Assert.Equal(3L * 1048576 + 3, ProfileShareFormat.MaxFileBytes);
            Assert.Equal(16, ProfileShareFormat.MaxJsonDepth);
            Assert.Equal(2000, ProfileShareFormat.MaxMods);
            Assert.Equal(60, ProfileShareFormat.MaxNameLength);
            Assert.Equal(200, ProfileShareFormat.MaxDescriptionLength);
            Assert.Equal(80, ProfileShareFormat.MaxModNameLength);
            Assert.Equal(64, ProfileShareFormat.MaxVersionLength);
            Assert.Equal("Imported profile", ProfileShareFormat.DefaultName);
        }

        // ---------------------------------------------------------------- Parse: happy path

        [Fact]
        public void Parse_FullFile_ReadsEveryField()
        {
            string json = "{\"format\":\"bettermods-profile\",\"formatVersion\":1,\"name\":\"My Pack\",\"description\":\"Cozy\","
                + "\"gameVersion\":\"1.22.7\",\"exportedBy\":\"BetterMods 1.2.0\",\"mods\":["
                + Entry("carryon", "1.8.0", "Carry On") + "," + Entry("primitivesurvival", "3.7.6") + "]}";

            SharedProfile p = ParseOk(json);

            Assert.Equal("My Pack", p.Name);
            Assert.Equal("Cozy", p.Description);
            Assert.Equal("1.22.7", p.GameVersion);
            Assert.Equal("BetterMods 1.2.0", p.ExportedBy);
            Assert.Equal(0, p.SkippedEntries);
            Assert.Equal("carryon@1.8.0,primitivesurvival@3.7.6", Ids(p));
            Assert.Equal("Carry On", p.Mods[0].Name);
            Assert.Equal("", p.Mods[1].Name);
        }

        [Fact]
        public void Parse_KeepsFileOrder()
        {
            SharedProfile p = ParseOk(File(Entry("zeta", "1.0.0"), Entry("alpha", "1.0.0"), Entry("mid", "1.0.0")));
            Assert.Equal("zeta@1.0.0,alpha@1.0.0,mid@1.0.0", Ids(p));
        }

        [Fact]
        public void Parse_MissingFormatMarker_IsAccepted()
        {
            SharedProfile p = ParseOk("{\"mods\":[" + Entry("carryon", "1.8.0") + "]}");
            Assert.Equal("carryon@1.8.0", Ids(p));
        }

        [Fact]
        public void Parse_NullFormatMarker_CountsAsMissing()
        {
            ParseOk("{\"format\":null,\"mods\":[]}");
        }

        [Fact]
        public void Parse_FormatMarker_IsTrimmedAndCaseInsensitive()
        {
            ParseOk("{\"format\":\"  BetterMods-Profile \",\"mods\":[]}");
        }

        [Fact]
        public void Parse_UnknownFieldsAndFutureFormatVersion_AreIgnored()
        {
            string json = "{\"format\":\"bettermods-profile\",\"formatVersion\":99,\"whatever\":{\"a\":[1,2,3]},\"mods\":["
                + "{\"modid\":\"carryon\",\"version\":\"1.8.0\",\"extra\":true}]}";
            SharedProfile p = ParseOk(json);
            Assert.Equal("carryon@1.8.0", Ids(p));
        }

        [Fact]
        public void Parse_NonNumericFormatVersion_IsIgnored()
        {
            ParseOk("{\"formatVersion\":\"two\",\"mods\":[]}");
        }

        [Fact]
        public void Parse_EmptyModsList_IsAValidProfile()
        {
            SharedProfile p = ParseOk(File());
            Assert.Empty(p.Mods);
            Assert.Equal(0, p.SkippedEntries);
        }

        [Theory]
        [InlineData("{\"mods\":[]}")]
        [InlineData("{\"name\":\"\",\"mods\":[]}")]
        [InlineData("{\"name\":\"   \",\"mods\":[]}")]
        [InlineData("{\"name\":null,\"mods\":[]}")]
        [InlineData("{\"name\":42,\"mods\":[]}")]
        [InlineData("{\"name\":{\"a\":1},\"mods\":[]}")]
        public void Parse_MissingBlankOrNonStringName_GetsTheDefaultName(string json)
        {
            Assert.Equal(ProfileShareFormat.DefaultName, ParseOk(json).Name);
        }

        [Fact]
        public void Parse_InformationalFields_MayBeMissing()
        {
            SharedProfile p = ParseOk("{\"mods\":[]}");
            Assert.Equal("", p.Description);
            Assert.Equal("", p.GameVersion);
            Assert.Equal("", p.ExportedBy);
        }

        [Fact]
        public void Parse_LeadingByteOrderMark_IsStripped()
        {
            SharedProfile p = ParseOk("\uFEFF" + File(Entry("carryon", "1.8.0")));
            Assert.Equal("carryon@1.8.0", Ids(p));
        }

        [Fact]
        public void Parse_SurroundingWhitespaceAndComments_AreAccepted()
        {
            ParseOk("\r\n  // shared by a friend\r\n" + File() + "  /* end */ \r\n");
        }

        [Fact]
        public void Parse_EntryIdAndVersion_AreTrimmed()
        {
            SharedProfile p = ParseOk(File(Entry("  carryon ", " 1.8.0  ")));
            Assert.Equal("carryon@1.8.0", Ids(p));
        }

        [Fact]
        public void Parse_DuplicateRootProperty_LastWins()
        {
            SharedProfile p = ParseOk("{\"name\":\"First\",\"name\":\"Second\",\"mods\":[]}");
            Assert.Equal("Second", p.Name);
        }

        // ---------------------------------------------------------------- Parse: rejections

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("\r\n\t")]
        public void Parse_EmptyText_IsRejected(string json)
        {
            ParseFails(json);
        }

        [Fact]
        public void Parse_OnlyAByteOrderMark_IsRejected()
        {
            string error = ParseFails("\uFEFF");
            Assert.Contains("empty", error);
        }

        [Theory]
        [InlineData("not json at all")]
        [InlineData("{\"mods\":[")]
        [InlineData("{\"mods\":[]")]
        [InlineData("{mods:[]] }")]
        [InlineData("{\"mods\":[]} trailing")]
        public void Parse_InvalidJson_IsRejected(string json)
        {
            ParseFails(json);
        }

        [Theory]
        [InlineData("[]")]
        [InlineData("[{\"mods\":[]}]")]
        [InlineData("\"bettermods-profile\"")]
        [InlineData("42")]
        [InlineData("null")]
        [InlineData("true")]
        public void Parse_NotAJsonObject_IsRejected(string json)
        {
            ParseFails(json);
        }

        [Theory]
        [InlineData("{\"mods\":[]} {\"mods\":[]}")]
        [InlineData("{\"mods\":[]} []")]
        [InlineData("{\"mods\":[]} 1")]
        public void Parse_TrailingContentAfterTheObject_IsRejected(string json)
        {
            ParseFails(json);
        }

        [Theory]
        [InlineData("{\"format\":\"somebody-else\",\"mods\":[]}")]
        [InlineData("{\"format\":\"bettermods-profile-v2\",\"mods\":[]}")]
        [InlineData("{\"format\":\"\",\"mods\":[]}")]
        [InlineData("{\"format\":1,\"mods\":[]}")]
        [InlineData("{\"format\":true,\"mods\":[]}")]
        [InlineData("{\"format\":[\"bettermods-profile\"],\"mods\":[]}")]
        [InlineData("{\"format\":{},\"mods\":[]}")]
        public void Parse_ForeignFormatMarker_IsRejected(string json)
        {
            string error = ParseFails(json);
            Assert.Contains("not a BetterMods profile", error);
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("{\"format\":\"bettermods-profile\",\"name\":\"x\"}")]
        [InlineData("{\"mods\":null}")]
        [InlineData("{\"mods\":{}}")]
        [InlineData("{\"mods\":\"carryon@1.8.0\"}")]
        [InlineData("{\"mods\":5}")]
        [InlineData("{\"Mods\":[]}")]
        public void Parse_NoModsArray_IsRejected(string json)
        {
            string error = ParseFails(json);
            Assert.Contains("mods", error);
        }

        [Theory]
        [InlineData("[1]")]
        [InlineData("[\"carryon@1.8.0\"]")]
        [InlineData("[null]")]
        [InlineData("[{\"modid\":\"bad id\",\"version\":\"1.0.0\"}]")]
        [InlineData("[{\"modid\":\"carryon\"}, {\"version\":\"1.0.0\"}, []]")]
        [InlineData("[{\"modid\":\"..\",\"version\":\"1.0.0\"}, {\"modid\":\".\",\"version\":\"1.0.0\"}]")]
        [InlineData("[{\"modid\":\"carryon\",\"version\":\"1 0\"}, {\"modid\":\"carryon\",\"version\":\"1@0\"}]")]
        public void Parse_EntriesButNoneUsable_IsRejected(string mods)
        {
            string error = ParseFails("{\"mods\":" + mods + "}");
            Assert.Contains("usable", error);
        }

        [Fact]
        public void Parse_ErrorMessages_AreShortAndClean()
        {
            string[] inputs =
            {
                "", "nope", "[]", "{\"format\":\"x\\u00e9\\u0001\",\"mods\":[]}", "{}",
                "{\"mods\":[1]}", new string(' ', ProfileShareFormat.MaxChars + 1)
            };

            foreach (string input in inputs)
            {
                ProfileShareFormat.Parse(input, out string error);
                Assert.NotNull(error);
                Assert.True(error.Length <= 200, error);
                Assert.True(error.All(c => !char.IsControl(c)), error);
            }
        }

        [Fact]
        public void Parse_ForeignMarker_IsCappedInTheError()
        {
            string error = ParseFails("{\"format\":\"" + new string('x', 5000) + "\",\"mods\":[]}");
            Assert.True(error.Length < 120, error);
        }

        // ---------------------------------------------------------------- Parse: size and depth caps

        /// <summary>A valid empty profile padded with trailing whitespace to exactly <paramref name="length"/> chars.</summary>
        private static string PaddedTo(int length)
        {
            string body = "{\"mods\":[]}";
            return body + new string(' ', length - body.Length);
        }

        [Fact]
        public void Parse_ExactlyMaxChars_IsAccepted()
        {
            string json = PaddedTo(ProfileShareFormat.MaxChars);
            Assert.Equal(ProfileShareFormat.MaxChars, json.Length);
            ParseOk(json);
        }

        [Fact]
        public void Parse_ByteOrderMarkPlusExactlyMaxChars_IsAccepted()
        {
            // The mark is dropped before the size check, so it does not count against MaxChars.
            string json = "\uFEFF" + PaddedTo(ProfileShareFormat.MaxChars);
            Assert.Equal(ProfileShareFormat.MaxChars + 1, json.Length);
            ParseOk(json);
        }

        [Fact]
        public void Parse_ByteOrderMarkPlusOneOverMaxChars_IsRejected()
        {
            string error = ParseFails("\uFEFF" + PaddedTo(ProfileShareFormat.MaxChars + 1));
            Assert.Contains("larger", error);
        }

        [Theory]
        [InlineData("\uFEFF   ")]
        [InlineData("\uFEFF\r\n\t")]
        public void Parse_ByteOrderMarkThenWhitespace_IsEmpty(string json)
        {
            string error = ParseFails(json);
            Assert.Contains("empty", error);
        }

        [Fact]
        public void Parse_OneOverMaxChars_IsRejected()
        {
            string error = ParseFails(PaddedTo(ProfileShareFormat.MaxChars + 1));
            Assert.Contains("larger", error);
        }

        [Fact]
        public void Parse_HugeInput_IsRejectedBeforeParsing()
        {
            ParseFails("{\"mods\":[], \"pad\":\"" + new string('a', 4 * 1024 * 1024) + "\"}");
        }

        /// <summary><paramref name="totalLevels"/> nested containers: the root object, then arrays in an unknown field.</summary>
        private static string NestedTo(int totalLevels)
        {
            int arrays = totalLevels - 1;
            return "{\"mods\":[],\"x\":" + new string('[', arrays) + new string(']', arrays) + "}";
        }

        [Fact]
        public void Parse_NestingAtTheDepthCap_IsAccepted()
        {
            ParseOk(NestedTo(ProfileShareFormat.MaxJsonDepth));
        }

        [Theory]
        [InlineData(ProfileShareFormat.MaxJsonDepth + 1)]
        [InlineData(100)]
        [InlineData(10000)]
        public void Parse_NestingOverTheDepthCap_IsRejected(int levels)
        {
            ParseFails(NestedTo(levels));
        }

        [Fact]
        public void Parse_DeepNestingInsideAModEntry_IsRejected()
        {
            ParseFails("{\"mods\":[{\"modid\":\"a\",\"version\":\"1.0.0\",\"x\":" + new string('[', 40) + new string(']', 40) + "}]}");
        }

        private static string ManyMods(int count)
        {
            return File(Enumerable.Range(0, count).Select(i => Entry("mod" + i, "1.0.0")).ToArray());
        }

        [Fact]
        public void Parse_ExactlyMaxMods_IsAccepted()
        {
            SharedProfile p = ParseOk(ManyMods(ProfileShareFormat.MaxMods));
            Assert.Equal(ProfileShareFormat.MaxMods, p.Mods.Count);
        }

        [Fact]
        public void Parse_OneOverMaxMods_IsRejected()
        {
            string error = ParseFails(ManyMods(ProfileShareFormat.MaxMods + 1));
            Assert.Contains(ProfileShareFormat.MaxMods.ToString(), error);
        }

        [Fact]
        public void Parse_MaxModsCap_CountsSkippedEntriesToo()
        {
            string[] entries = Enumerable.Range(0, ProfileShareFormat.MaxMods).Select(i => "1").Concat(new[] { Entry("carryon", "1.8.0") }).ToArray();
            ParseFails(File(entries));
        }

        // ---------------------------------------------------------------- Parse: skipping and dedupe

        [Theory]
        [InlineData("1")]
        [InlineData("null")]
        [InlineData("\"carryon@1.8.0\"")]
        [InlineData("[]")]
        [InlineData("{}")]
        [InlineData("{\"modid\":\"carryon\"}")]
        [InlineData("{\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":null,\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":\"\",\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":\"   \",\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":42,\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":\"carry on\",\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":\"carry@on\",\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":\"carry,on\",\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":\"carry/on\",\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":\"caf\\u00e9\",\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":\".\",\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":\"..\",\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":\".foo\",\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":\"foo.\",\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":\" .. \",\"version\":\"1.0.0\"}")]
        [InlineData("{\"modid\":\"x\",\"version\":\"\"}")]
        [InlineData("{\"modid\":\"x\",\"version\":\"  \"}")]
        [InlineData("{\"modid\":\"x\",\"version\":1.0}")]
        [InlineData("{\"modid\":\"x\",\"version\":null}")]
        [InlineData("{\"modid\":\"x\",\"version\":\"1.0 beta\"}")]
        [InlineData("{\"modid\":\"x\",\"version\":\"1.0@2\"}")]
        [InlineData("{\"modid\":\"x\",\"version\":\"1,0\"}")]
        [InlineData("{\"modid\":\"x\",\"version\":\"1.0/../..\"}")]
        public void Parse_InvalidEntry_IsSkippedAndCounted(string bad)
        {
            SharedProfile p = ParseOk(File(Entry("carryon", "1.8.0"), bad));
            Assert.Equal("carryon@1.8.0", Ids(p));
            Assert.Equal(1, p.SkippedEntries);
        }

        [Theory]
        [InlineData("game")]
        [InlineData("creative")]
        [InlineData("survival")]
        [InlineData("bettermods")]
        [InlineData("Game")]
        [InlineData("SURVIVAL")]
        [InlineData("BetterMods")]
        public void Parse_ReservedId_IsSkippedAndCounted(string modId)
        {
            SharedProfile p = ParseOk(File(Entry(modId, "1.22.7"), Entry("carryon", "1.8.0")));
            Assert.Equal("carryon@1.8.0", Ids(p));
            Assert.Equal(1, p.SkippedEntries);
        }

        [Fact]
        public void Parse_OnlyReservedEntries_IsAValidEmptyProfile()
        {
            SharedProfile p = ParseOk(File(Entry("game", "1.22.7"), Entry("survival", "1.22.7"), Entry("creative", "1.22.7"), Entry("bettermods", "1.2.0")));
            Assert.Empty(p.Mods);
            Assert.Equal(4, p.SkippedEntries);
        }

        [Fact]
        public void Parse_ReservedAndInvalidEntriesOnly_IsAValidEmptyProfile()
        {
            // A well-formed reserved entry is readable, so "none usable" does not apply; the
            // unreadable entry beside it is counted.
            SharedProfile p = ParseOk(File(Entry("game", "1.22.7"), "42"));
            Assert.Empty(p.Mods);
            Assert.Equal(2, p.SkippedEntries);
        }

        [Fact]
        public void Parse_OneReservedAmongManyInvalid_IsAValidEmptyProfile()
        {
            SharedProfile p = ParseOk(File("1", "null", Entry("bad id", "1.0.0"), Entry("..", "1.0.0"), Entry("BetterMods", "1.2.0"), Entry("x", "1 0")));
            Assert.Empty(p.Mods);
            Assert.Equal(6, p.SkippedEntries);
        }

        [Theory]
        [InlineData("GAME")]
        [InlineData("Survival")]
        [InlineData("bettermods")]
        public void Parse_SingleReservedEntry_IsAValidEmptyProfile(string modId)
        {
            SharedProfile p = ParseOk(File(Entry(modId, "1.22.7")));
            Assert.Empty(p.Mods);
            Assert.Equal(1, p.SkippedEntries);
        }

        [Fact]
        public void Parse_RepeatedReservedEntriesOnly_IsAValidEmptyProfile()
        {
            SharedProfile p = ParseOk(File(Entry("game", "1.22.7"), Entry("Game", "1.22.6"), Entry("game", "1.22.7")));
            Assert.Empty(p.Mods);
            Assert.Equal(3, p.SkippedEntries);
        }

        [Fact]
        public void Parse_UsableReservedAndInvalid_KeepsOnlyTheUsable()
        {
            SharedProfile p = ParseOk(File("42", Entry("game", "1.22.7"), Entry("carryon", "1.8.0"), Entry(".x", "1.0.0")));
            Assert.Equal("carryon@1.8.0", Ids(p));
            Assert.Equal(3, p.SkippedEntries);
        }

        [Fact]
        public void Parse_AllInvalidNoReserved_ErrorCountsTheEntries()
        {
            string error = ParseFails(File("1", "2", Entry("bad id", "1.0.0")));
            Assert.Contains("3", error);
            Assert.Contains("usable", error);
        }

        [Fact]
        public void Parse_DuplicateIds_FirstWins_CaseInsensitively()
        {
            SharedProfile p = ParseOk(File(Entry("CarryOn", "1.8.0"), Entry("carryon", "1.7.0"), Entry("CARRYON", "1.9.0"), Entry("other", "2.0.0")));
            Assert.Equal("CarryOn@1.8.0,other@2.0.0", Ids(p));
            Assert.Equal(2, p.SkippedEntries);
        }

        [Fact]
        public void Parse_InvalidFirstEntry_DoesNotClaimTheId()
        {
            SharedProfile p = ParseOk(File(Entry("carryon", "1 8"), Entry("carryon", "1.8.0")));
            Assert.Equal("carryon@1.8.0", Ids(p));
            Assert.Equal(1, p.SkippedEntries);
        }

        [Fact]
        public void Parse_SkippedCount_AddsUpWithMods()
        {
            SharedProfile p = ParseOk(File(Entry("a", "1.0.0"), "1", Entry("game", "1.0.0"), Entry("A", "2.0.0"), Entry("b", "bad version"), Entry("c", "1.0")));
            Assert.Equal("a@1.0.0,c@1.0", Ids(p));
            Assert.Equal(4, p.SkippedEntries);
        }

        // ---------------------------------------------------------------- Parse: string bounds

        [Theory]
        [InlineData(1)]
        [InlineData(99)]
        [InlineData(100)]
        public void Parse_ModIdUpTo100Chars_IsKept(int length)
        {
            string id = new string('m', length);
            Assert.Equal(id, ParseOk(File(Entry(id, "1.0.0"))).Mods.Single().ModId);
        }

        [Fact]
        public void Parse_ModIdOver100Chars_IsSkipped()
        {
            SharedProfile p = ParseOk(File(Entry(new string('m', 101), "1.0.0"), Entry("ok", "1.0.0")));
            Assert.Equal("ok@1.0.0", Ids(p));
            Assert.Equal(1, p.SkippedEntries);
        }

        [Fact]
        public void Parse_VersionAt64Chars_IsKept_At65IsSkipped()
        {
            string v64 = "1." + new string('0', 62);
            string v65 = "1." + new string('0', 63);
            SharedProfile p = ParseOk(File(Entry("a", v64), Entry("b", v65)));
            Assert.Equal("a@" + v64, Ids(p));
            Assert.Equal(1, p.SkippedEntries);
        }

        [Fact]
        public void Parse_LongName_IsCappedAtMaxNameLength()
        {
            string json = "{\"name\":\"" + new string('n', 500) + "\",\"mods\":[]}";
            string name = ParseOk(json).Name;
            Assert.Equal(ProfileShareFormat.MaxNameLength, name.Length);
            Assert.EndsWith("...", name);
        }

        [Fact]
        public void Parse_NameAtExactlyTheCap_IsUntouched()
        {
            string exact = new string('n', ProfileShareFormat.MaxNameLength);
            Assert.Equal(exact, ParseOk("{\"name\":\"" + exact + "\",\"mods\":[]}").Name);
        }

        [Fact]
        public void Parse_LongDescription_IsCapped()
        {
            string json = "{\"description\":\"" + new string('d', 5000) + "\",\"mods\":[]}";
            Assert.Equal(ProfileShareFormat.MaxDescriptionLength, ParseOk(json).Description.Length);
        }

        [Fact]
        public void Parse_LongModName_IsCapped()
        {
            SharedProfile p = ParseOk(File(Entry("a", "1.0.0", new string('x', 1000))));
            Assert.Equal(ProfileShareFormat.MaxModNameLength, p.Mods[0].Name.Length);
        }

        [Fact]
        public void Parse_LongInformationalFields_AreCapped()
        {
            string json = "{\"gameVersion\":\"" + new string('g', 1000) + "\",\"exportedBy\":\"" + new string('e', 1000) + "\",\"mods\":[]}";
            SharedProfile p = ParseOk(json);
            Assert.True(p.GameVersion.Length <= 60);
            Assert.True(p.ExportedBy.Length <= 60);
        }

        [Fact]
        public void Parse_Strings_AreCleanedToOneLine_KeepingTheirScript()
        {
            string json = "{\"name\":\"Caf\\u00e9\\r\\nPack\\t\\u0000x\",\"description\":\"line1\\nline2\",\"mods\":["
                + "{\"modid\":\"a\",\"version\":\"1.0.0\",\"name\":\"\\u2603 Snow\\u001b[31m\"}]}";
            SharedProfile p = ParseOk(json);

            foreach (string s in new[] { p.Name, p.Description, p.Mods[0].Name })
            {
                Assert.True(s.All(c => !char.IsControl(c)), s);
                Assert.DoesNotContain("\n", s);
            }

            Assert.Equal("Caf\u00e9 Pack x", p.Name);
            Assert.Equal("\u2603 Snow [31m", p.Mods[0].Name);
            Assert.Equal("line1 line2", p.Description);
        }

        [Fact]
        public void Parse_NonStringModName_IsEmpty()
        {
            SharedProfile p = ParseOk(File("{\"modid\":\"a\",\"version\":\"1.0.0\",\"name\":{\"x\":1}}"));
            Assert.Equal("", p.Mods[0].Name);
        }

        [Fact]
        public void Parse_NeverThrows_OnHostileInputs()
        {
            string[] inputs =
            {
                "{\"mods\":[{\"modid\":\"a\",\"version\":\"1.0.0\"}],\"name\":\"\\ud800\"}",
                "{\"mods\":[1e999999]}",
                "{\"mods\":[123456789012345678901234567890]}",
                "{\"mods\":[\"\\u0000\"]}",
                "{\"mods\":[], \"d\":\"2020-01-01T00:00:00Z\"}",
                "{\"$type\":\"System.IO.FileInfo, System.IO\",\"mods\":[]}",
                "{\"mods\":[{\"$type\":\"System.Object\",\"modid\":\"a\",\"version\":\"1.0.0\"}]}",
                "\0\0\0",
                "{" + new string('{', 50000)
            };

            foreach (string input in inputs)
            {
                Exception thrown = Record.Exception(() => ProfileShareFormat.Parse(input, out _));
                Assert.Null(thrown);
            }
        }

        // ---------------------------------------------------------------- validators

        [Theory]
        [InlineData("game", true)]
        [InlineData("creative", true)]
        [InlineData("survival", true)]
        [InlineData("bettermods", true)]
        [InlineData("GAME", true)]
        [InlineData("BetterMods", true)]
        [InlineData(" bettermods ", true)]
        [InlineData("carryon", false)]
        [InlineData("gamex", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsReservedModId_IsTheGameModsAndBetterMods(string modId, bool expected)
        {
            Assert.Equal(expected, ProfileShareFormat.IsReservedModId(modId));
        }

        [Theory]
        [InlineData("carryon", true)]
        [InlineData("Carry_On-2.x", true)]
        [InlineData("a", true)]
        [InlineData("", false)]
        [InlineData(null, false)]
        [InlineData("carry on", false)]
        [InlineData("carry@on", false)]
        [InlineData("carry,on", false)]
        [InlineData("caf\u00e9", false)]
        [InlineData(".", false)]
        [InlineData("..", false)]
        [InlineData("...", false)]
        [InlineData(".foo", false)]
        [InlineData("foo.", false)]
        [InlineData(".foo.", false)]
        [InlineData("foo.bar", true)]
        [InlineData("a.b.c", true)]
        [InlineData("a..b", true)]
        [InlineData("-a-", true)]
        [InlineData("_", true)]
        public void IsValidModId_IsTheSpecRule(string modId, bool expected)
        {
            Assert.Equal(expected, ProfileShareFormat.IsValidModId(modId));
        }

        [Theory]
        [InlineData(".")]
        [InlineData("..")]
        [InlineData(".foo")]
        [InlineData("foo.")]
        [InlineData("foo.bar")]
        [InlineData("carryon")]
        [InlineData("")]
        [InlineData(null)]
        public void IsValidModId_AgreesWithModUpdateRules(string modId)
        {
            Assert.Equal(BetterMods.Updates.ModUpdateRules.IsSpecModId(modId), ProfileShareFormat.IsValidModId(modId));
        }

        [Fact]
        public void IsValidModId_LengthCapIs100_DotsIncluded()
        {
            Assert.True(ProfileShareFormat.IsValidModId("a" + new string('.', 98) + "b"));
            Assert.False(ProfileShareFormat.IsValidModId(new string('a', 99) + "."));
        }

        [Fact]
        public void IsValidModId_LengthCapIs100()
        {
            Assert.True(ProfileShareFormat.IsValidModId(new string('a', 100)));
            Assert.False(ProfileShareFormat.IsValidModId(new string('a', 101)));
        }

        [Theory]
        [InlineData("1.0.0", true)]
        [InlineData("1.0", true)]
        [InlineData("1.0.0-rc.2", true)]
        [InlineData("1.0.0+build_7", true)]
        [InlineData("v2", true)]
        [InlineData("", false)]
        [InlineData(null, false)]
        [InlineData("1.0 ", false)]
        [InlineData("1.0@x", false)]
        [InlineData("1,0", false)]
        [InlineData("1/0", false)]
        [InlineData("1.0\u00e9", false)]
        public void IsValidVersion_IsAPlainToken(string version, bool expected)
        {
            Assert.Equal(expected, ProfileShareFormat.IsValidVersion(version));
        }

        [Fact]
        public void IsValidVersion_LengthCapIs64()
        {
            Assert.True(ProfileShareFormat.IsValidVersion(new string('1', 64)));
            Assert.False(ProfileShareFormat.IsValidVersion(new string('1', 65)));
        }

        [Theory]
        [InlineData("carryon", "1.8.0", true)]
        [InlineData("carryon", "1.8.0-rc.1", true)]
        [InlineData("carryon", "1.8.0-pre.3", true)]
        [InlineData("carryon", "1.8.0-dev.1", true)]
        [InlineData("carryon", "1.8", false)]
        [InlineData("carryon", "1.8.0.1", false)]
        [InlineData("carryon", "1.8.0+local", false)]
        [InlineData("carryon", "v1.8.0", false)]
        [InlineData("carry on", "1.8.0", false)]
        [InlineData(null, "1.8.0", false)]
        [InlineData("carryon", null, false)]
        public void IsDownloadable_IsTheDbSpecShape(string modId, string version, bool expected)
        {
            Assert.Equal(expected, ProfileShareFormat.IsDownloadable(Mod(modId, version)));
        }

        [Fact]
        public void IsDownloadable_Null_IsFalse()
        {
            Assert.False(ProfileShareFormat.IsDownloadable(null));
        }

        // ---------------------------------------------------------------- Serialize

        [Fact]
        public void Serialize_WritesTheDocumentedShape()
        {
            SharedProfile profile = new SharedProfile { Name = "Pack", Description = "Desc", GameVersion = "1.22.7", ExportedBy = "BetterMods 1.2.0" };
            profile.Mods.Add(Mod("carryon", "1.8.0", "Carry On"));
            profile.Mods.Add(Mod("plain", "2.0.0"));

            JObject root = JObject.Parse(ProfileShareFormat.Serialize(profile));

            Assert.Equal("bettermods-profile", (string)root["format"]);
            Assert.Equal(1, (int)root["formatVersion"]);
            Assert.Equal("Pack", (string)root["name"]);
            Assert.Equal("Desc", (string)root["description"]);
            Assert.Equal("1.22.7", (string)root["gameVersion"]);
            Assert.Equal("BetterMods 1.2.0", (string)root["exportedBy"]);

            JArray mods = (JArray)root["mods"];
            Assert.Equal(2, mods.Count);
            Assert.Equal("carryon", (string)mods[0]["modid"]);
            Assert.Equal("1.8.0", (string)mods[0]["version"]);
            Assert.Equal("Carry On", (string)mods[0]["name"]);
            Assert.Null(mods[1]["name"]);
        }

        [Fact]
        public void Serialize_OmitsAnEmptyDescription()
        {
            JObject root = JObject.Parse(ProfileShareFormat.Serialize(new SharedProfile { Name = "x" }));
            Assert.Null(root["description"]);
        }

        [Fact]
        public void Serialize_BlankName_WritesTheDefaultName()
        {
            JObject root = JObject.Parse(ProfileShareFormat.Serialize(new SharedProfile { Name = "  " }));
            Assert.Equal(ProfileShareFormat.DefaultName, (string)root["name"]);
        }

        [Fact]
        public void Serialize_Null_WritesAnEmptyProfile()
        {
            string json = ProfileShareFormat.Serialize(null);
            SharedProfile back = ParseOk(json);
            Assert.Empty(back.Mods);
            Assert.Equal(ProfileShareFormat.DefaultName, back.Name);
        }

        [Fact]
        public void Serialize_SortsByIdCaseInsensitively()
        {
            SharedProfile profile = new SharedProfile();
            profile.Mods.Add(Mod("zeta", "1.0.0"));
            profile.Mods.Add(Mod("Beta", "1.0.0"));
            profile.Mods.Add(Mod("alpha", "1.0.0"));

            Assert.Equal("alpha@1.0.0,Beta@1.0.0,zeta@1.0.0", Ids(ParseOk(ProfileShareFormat.Serialize(profile))));
        }

        [Fact]
        public void Serialize_IsDeterministic_RegardlessOfInputOrder()
        {
            SharedProfile a = new SharedProfile { Name = "P" };
            SharedProfile b = new SharedProfile { Name = "P" };
            string[] ids = { "c", "a", "b", "e", "d" };
            foreach (string id in ids) a.Mods.Add(Mod(id, "1.0.0", id.ToUpperInvariant()));
            foreach (string id in ids.Reverse()) b.Mods.Add(Mod(id, "1.0.0", id.ToUpperInvariant()));

            Assert.Equal(ProfileShareFormat.Serialize(a), ProfileShareFormat.Serialize(b));
            Assert.Equal(ProfileShareFormat.Serialize(a), ProfileShareFormat.Serialize(a));
        }

        [Fact]
        public void Serialize_DropsInvalidReservedNullAndDuplicateEntries()
        {
            SharedProfile profile = new SharedProfile();
            profile.Mods.Add(Mod("good", "1.0.0"));
            profile.Mods.Add(null);
            profile.Mods.Add(Mod("bad id", "1.0.0"));
            profile.Mods.Add(Mod("noversion", ""));
            profile.Mods.Add(Mod("spaced", "1 0"));
            profile.Mods.Add(Mod(null, "1.0.0"));
            profile.Mods.Add(Mod("game", "1.22.7"));
            profile.Mods.Add(Mod("BetterMods", "1.2.0"));
            profile.Mods.Add(Mod("GOOD", "1.0.0"));

            profile.Mods.Add(Mod("..", "1.0.0"));
            profile.Mods.Add(Mod(".hidden", "1.0.0"));
            profile.Mods.Add(Mod("trailing.", "1.0.0"));

            SharedProfile back = ParseOk(ProfileShareFormat.Serialize(profile));
            Assert.Single(back.Mods);
            Assert.Equal("good", back.Mods[0].ModId);
            Assert.Equal(0, back.SkippedEntries);
        }

        [Fact]
        public void Serialize_TrimsIdAndVersion()
        {
            SharedProfile profile = new SharedProfile();
            profile.Mods.Add(Mod(" carryon ", " 1.8.0 "));
            Assert.Equal("carryon@1.8.0", Ids(ParseOk(ProfileShareFormat.Serialize(profile))));
        }

        [Fact]
        public void Serialize_CapsAndCleansStrings()
        {
            SharedProfile profile = new SharedProfile
            {
                Name = new string('n', 300) + "\u00e9",
                Description = "a\r\nb" + new string('d', 1000),
                GameVersion = new string('g', 300),
                ExportedBy = "Better\u0000Mods"
            };
            profile.Mods.Add(Mod("a", "1.0.0", "\u2603" + new string('x', 300)));

            JObject root = JObject.Parse(ProfileShareFormat.Serialize(profile));
            Assert.Equal(ProfileShareFormat.MaxNameLength, ((string)root["name"]).Length);
            Assert.Equal(ProfileShareFormat.MaxDescriptionLength, ((string)root["description"]).Length);
            Assert.True(((string)root["gameVersion"]).Length <= 60);
            Assert.Equal("Better Mods", (string)root["exportedBy"]);
            Assert.Equal(ProfileShareFormat.MaxModNameLength, ((string)root["mods"][0]["name"]).Length);
            Assert.StartsWith("\u2603x", (string)root["mods"][0]["name"]);
        }

        [Theory]
        [InlineData("\u0418\u0432\u0430\u043d")]                         // Cyrillic
        [InlineData("\u592a\u90ce\u306e\u30e2\u30c3\u30c9")]             // Japanese
        [InlineData("\u0645\u0644\u0641")]                               // Arabic
        [InlineData("J\u00fcrgen & \"Co\" <x>")]
        public void NonLatinNames_RoundTrip_AsUtf8(string name)
        {
            SharedProfile profile = new SharedProfile { Name = name, Description = name + " 2", GameVersion = "1.22.7", ExportedBy = "BetterMods 1.2.0" };
            profile.Mods.Add(Mod("a", "1.0.0", name));

            // What the export file holds.
            byte[] file = new System.Text.UTF8Encoding(false).GetBytes(ProfileShareFormat.Serialize(profile));
            SharedProfile back = ParseOk(System.Text.Encoding.UTF8.GetString(file));

            Assert.Equal(name, back.Name);
            Assert.Equal(name + " 2", back.Description);
            Assert.Equal(name, back.Mods[0].Name);
        }

        [Fact]
        public void Parse_OlderExport_WithQuestionMarkName_StillImports()
        {
            SharedProfile p = ParseOk("{\"format\":\"bettermods-profile\",\"formatVersion\":1,\"name\":\"????\",\"gameVersion\":\"1.22.7\",\"mods\":[]}");
            Assert.Equal("????", p.Name);
        }

        [Fact]
        public void MachineFields_StayAscii()
        {
            SharedProfile p = ParseOk("{\"gameVersion\":\"1.22\\u00e9\",\"exportedBy\":\"\\u202eB\",\"mods\":[]}");
            Assert.Equal("1.22?", p.GameVersion);
            Assert.Equal("?B", p.ExportedBy);
        }

        [Fact]
        public void Serialize_ThenParse_RoundTrips()
        {
            SharedProfile profile = new SharedProfile
            {
                Name = "Round Trip " + new string('r', 100),
                Description = "Caf\u00e9\nnight " + new string('d', 400),
                GameVersion = "1.22.7",
                ExportedBy = "BetterMods 1.2.0"
            };
            profile.Mods.Add(Mod("primitivesurvival", "3.7.6", "Primitive Survival"));
            profile.Mods.Add(Mod("carryon", "1.8.0-rc.1", ""));
            profile.Mods.Add(Mod("local", "1.0+dev_build", new string('z', 200)));
            profile.Mods.Add(Mod("game", "1.22.7"));
            profile.Mods.Add(Mod("bad id", "1.0.0"));

            string first = ProfileShareFormat.Serialize(profile);
            SharedProfile back = ParseOk(first);

            Assert.Equal(0, back.SkippedEntries);
            Assert.Equal("carryon@1.8.0-rc.1,local@1.0+dev_build,primitivesurvival@3.7.6", Ids(back));
            Assert.Equal("Primitive Survival", back.Mods.Single(m => m.ModId == "primitivesurvival").Name);
            Assert.Equal("", back.Mods.Single(m => m.ModId == "carryon").Name);
            Assert.Equal("1.22.7", back.GameVersion);
            Assert.Equal("BetterMods 1.2.0", back.ExportedBy);

            // A second round is a fixed point: the capped, cleaned strings survive unchanged.
            Assert.Equal(first, ProfileShareFormat.Serialize(back));
        }

        [Fact]
        public void Serialize_MaxModsProfile_RoundTrips()
        {
            SharedProfile profile = new SharedProfile { Name = "Big" };
            for (int i = 0; i < ProfileShareFormat.MaxMods; i++)
            {
                profile.Mods.Add(Mod("mod" + i.ToString("D4") + new string('x', 60), "10.20.30-rc.40", new string('N', 80)));
            }

            string json = ProfileShareFormat.Serialize(profile);
            Assert.True(json.Length <= ProfileShareFormat.MaxChars, "A MaxMods export is " + json.Length + " chars, over MaxChars");
            Assert.Equal(ProfileShareFormat.MaxMods, ParseOk(json).Mods.Count);
        }

        [Fact]
        public void Serialize_WorstCaseMaxModsProfile_FitsAndRoundTrips()
        {
            // Every field at its cap, every name character needing a JSON escape.
            SharedProfile profile = new SharedProfile
            {
                Name = new string('"', 300),
                Description = new string('\\', 1000),
                GameVersion = new string('"', 300),
                ExportedBy = new string('\\', 300)
            };
            string version = "1." + new string('0', ProfileShareFormat.MaxVersionLength - 2);
            for (int i = 0; i < ProfileShareFormat.MaxMods; i++)
            {
                string id = "m" + i.ToString("D4") + new string('x', ProfileShareFormat.MaxModIdLength - 5);
                profile.Mods.Add(Mod(id, version, new string(i % 2 == 0 ? '"' : '\\', 200)));
            }

            string json = ProfileShareFormat.Serialize(profile);
            Assert.True(json.Length <= ProfileShareFormat.MaxChars, "A worst-case export is " + json.Length + " chars, over MaxChars");

            SharedProfile back = ParseOk(json);
            Assert.Equal(ProfileShareFormat.MaxMods, back.Mods.Count);
            Assert.Equal(0, back.SkippedEntries);
            Assert.Equal(json, ProfileShareFormat.Serialize(back));
        }

        [Fact]
        public void Serialize_WorstCaseMaxModsProfile_WithAByteOrderMark_StillParses()
        {
            SharedProfile profile = new SharedProfile();
            for (int i = 0; i < ProfileShareFormat.MaxMods; i++)
            {
                profile.Mods.Add(Mod("m" + i.ToString("D4") + new string('x', 95), "1." + new string('0', 62), new string('"', 80)));
            }

            ParseOk("\uFEFF" + ProfileShareFormat.Serialize(profile));
        }

        [Fact]
        public void Serialize_DuplicateIds_KeepOnlyOneEntry()
        {
            SharedProfile profile = new SharedProfile();
            profile.Mods.Add(Mod("carryon", "1.8.0"));
            profile.Mods.Add(Mod("CarryOn", "1.9.0"));

            SharedProfile back = ParseOk(ProfileShareFormat.Serialize(profile));
            Assert.Equal("carryon@1.8.0", Ids(back));
        }

        [Fact]
        public void Serialize_DuplicateIds_FirstInListOrderWins_ThenSorted()
        {
            // The winner is the first in LIST order (as in Parse), not whichever sorts first.
            SharedProfile profile = new SharedProfile();
            profile.Mods.Add(Mod("zeta", "1.0.0", "Zeta"));
            profile.Mods.Add(Mod("CarryOn", "1.9.0", "First"));
            profile.Mods.Add(Mod("carryon", "1.8.0", "Second"));
            profile.Mods.Add(Mod("CARRYON", "1.7.0", "Third"));
            profile.Mods.Add(Mod("alpha", "2.0.0"));
            profile.Mods.Add(Mod("Zeta", "9.9.9"));

            SharedProfile back = ParseOk(ProfileShareFormat.Serialize(profile));
            Assert.Equal("alpha@2.0.0,CarryOn@1.9.0,zeta@1.0.0", Ids(back));
            Assert.Equal("First", back.Mods[1].Name);
            Assert.Equal("Zeta", back.Mods[2].Name);
        }

        [Fact]
        public void Serialize_InvalidFirstEntry_DoesNotClaimTheId()
        {
            SharedProfile profile = new SharedProfile();
            profile.Mods.Add(Mod("carryon", "1 8"));
            profile.Mods.Add(Mod("carryon", ""));
            profile.Mods.Add(Mod(" CARRYON ", " 1.8.0 "));
            profile.Mods.Add(Mod("carryon", "1.9.0"));

            Assert.Equal("CARRYON@1.8.0", Ids(ParseOk(ProfileShareFormat.Serialize(profile))));
        }

        [Fact]
        public void Serialize_TrimmedIdsCollide_FirstWins()
        {
            SharedProfile profile = new SharedProfile();
            profile.Mods.Add(Mod(" carryon", "1.8.0"));
            profile.Mods.Add(Mod("carryon ", "1.9.0"));

            Assert.Equal("carryon@1.8.0", Ids(ParseOk(ProfileShareFormat.Serialize(profile))));
        }

        [Fact]
        public void Serialize_KeepsExactlyWhatParseKeeps()
        {
            // The same list through Parse and through Serialize keeps the same id@version per
            // mod id; Serialize only reorders.
            SharedProfileMod[] list =
            {
                Mod("b", "1.0.0"), Mod("B", "2.0.0"), Mod("a", "1 0"), Mod("A", "3.0.0"),
                Mod("game", "1.22.7"), Mod("..", "1.0.0"), Mod("c.d", "1.0+x"), Mod("a", "4.0.0")
            };

            SharedProfile parsed = ParseOk(File(list.Select(m => Entry(m.ModId, m.Version)).ToArray()));
            SharedProfile viaSerialize = new SharedProfile();
            viaSerialize.Mods.AddRange(list);
            SharedProfile written = ParseOk(ProfileShareFormat.Serialize(viaSerialize));

            Assert.Equal(
                parsed.Mods.Select(m => m.ModId + "@" + m.Version).OrderBy(x => x, StringComparer.Ordinal),
                written.Mods.Select(m => m.ModId + "@" + m.Version).OrderBy(x => x, StringComparer.Ordinal));
            Assert.Equal("A@3.0.0,b@1.0.0,c.d@1.0+x", Ids(written));
        }

        // ---------------------------------------------------------------- MakeSlug

        [Theory]
        [InlineData("My Profile", "my-profile")]
        [InlineData("  Spaces   Everywhere  ", "spaces-everywhere")]
        [InlineData("a--b - c", "a-b-c")]
        [InlineData("Under_score", "under_score")]
        [InlineData("Caf\u00e9 & Bar!", "caf-bar")]
        [InlineData("1.22 Vanilla+", "122-vanilla")]
        [InlineData("../../etc/passwd", "etcpasswd")]
        [InlineData("C:\\Windows\\x", "cwindowsx")]
        [InlineData("-_-leading and trailing-_-", "leading-and-trailing")]
        [InlineData("tab\there", "tab-here")]
        public void MakeSlug_LowersAndKeepsOnlySafeChars(string name, string expected)
        {
            Assert.Equal(expected, ProfileShareFormat.MakeSlug(name));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("!!!")]
        [InlineData("---")]
        [InlineData("___")]
        [InlineData("\u00e9\u00e8\u2603")]
        public void MakeSlug_NeverEmpty(string name)
        {
            Assert.Equal("profile", ProfileShareFormat.MakeSlug(name));
        }

        [Theory]
        [InlineData("CON")]
        [InlineData("con")]
        [InlineData("Prn")]
        [InlineData("AUX")]
        [InlineData("nul")]
        [InlineData("COM1")]
        [InlineData("com9")]
        [InlineData("com0")]
        [InlineData("LPT1")]
        [InlineData("lpt9")]
        [InlineData(" con ")]
        [InlineData("-con-")]
        [InlineData("con.")]
        [InlineData("C.O.N")]
        public void MakeSlug_AvoidsWindowsDeviceNames(string name)
        {
            string slug = ProfileShareFormat.MakeSlug(name);
            string[] devices = { "con", "prn", "aux", "nul" };
            Assert.DoesNotContain(slug, devices);
            Assert.False(System.Text.RegularExpressions.Regex.IsMatch(slug, "^(com|lpt)[0-9]$"), slug);
            Assert.EndsWith("-profile", slug);
        }

        [Theory]
        [InlineData("console", "console")]
        [InlineData("com10", "com10")]
        [InlineData("nul-mods", "nul-mods")]
        [InlineData("auxiliary", "auxiliary")]
        public void MakeSlug_DeviceNamePrefixes_AreLeftAlone(string name, string expected)
        {
            Assert.Equal(expected, ProfileShareFormat.MakeSlug(name));
        }

        [Fact]
        public void MakeSlug_IsCapped_WithoutATrailingSeparator()
        {
            string slug = ProfileShareFormat.MakeSlug(new string('a', 63) + " b" + new string('c', 100));
            Assert.True(slug.Length <= 64, slug);
            Assert.False(slug.EndsWith("-") || slug.EndsWith("_"), slug);
            Assert.Equal(new string('a', 63), slug);

            Assert.Equal(64, ProfileShareFormat.MakeSlug(new string('Z', 500)).Length);
        }

        [Fact]
        public void MakeSlug_OnlyEverProducesSafeFileNameChars()
        {
            Random random = new Random(1234);
            for (int i = 0; i < 500; i++)
            {
                StringBuilder name = new StringBuilder();
                int length = random.Next(0, 100);
                for (int j = 0; j < length; j++) name.Append((char)random.Next(0, 0x3000));

                string slug = ProfileShareFormat.MakeSlug(name.ToString());
                Assert.False(string.IsNullOrEmpty(slug));
                Assert.True(slug.All(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_'), slug);
            }
        }

        // ---------------------------------------------------------------- FreeFileName

        [Fact]
        public void FreeFileName_NothingTaken_IsSlugJson()
        {
            Assert.Equal("pack.json", ProfileShareFormat.FreeFileName("pack", new string[0]));
            Assert.Equal("pack.json", ProfileShareFormat.FreeFileName("pack", null));
        }

        [Fact]
        public void FreeFileName_Collisions_CountUpFromTwo()
        {
            Assert.Equal("pack-2.json", ProfileShareFormat.FreeFileName("pack", new[] { "pack.json" }));
            Assert.Equal("pack-3.json", ProfileShareFormat.FreeFileName("pack", new[] { "pack.json", "pack-2.json" }));
        }

        [Fact]
        public void FreeFileName_TakesTheFirstGap()
        {
            Assert.Equal("pack-2.json", ProfileShareFormat.FreeFileName("pack", new[] { "pack.json", "pack-3.json", "pack-4.json" }));
            Assert.Equal("pack.json", ProfileShareFormat.FreeFileName("pack", new[] { "pack-2.json", "other.json" }));
        }

        [Fact]
        public void FreeFileName_ComparesCaseInsensitively()
        {
            Assert.Equal("pack-2.json", ProfileShareFormat.FreeFileName("pack", new[] { "PACK.JSON" }));
        }

        [Fact]
        public void FreeFileName_EmptySlug_UsesProfile()
        {
            Assert.Equal("profile.json", ProfileShareFormat.FreeFileName("", null));
            Assert.Equal("profile-2.json", ProfileShareFormat.FreeFileName(null, new[] { "profile.json" }));
        }

        [Fact]
        public void FreeFileName_AllAttemptsTaken_IsNull()
        {
            List<string> taken = new List<string> { "pack.json" };
            for (int i = 2; i <= 1000; i++) taken.Add("pack-" + i + ".json");

            Assert.Null(ProfileShareFormat.FreeFileName("pack", taken));
            Assert.Equal("pack-1001.json", ProfileShareFormat.FreeFileName("pack", taken, 1001));
        }

        [Fact]
        public void FreeFileName_MaxAttempts_IsHonoured()
        {
            Assert.Null(ProfileShareFormat.FreeFileName("pack", new[] { "pack.json", "pack-2.json" }, 2));
            Assert.Equal("pack-3.json", ProfileShareFormat.FreeFileName("pack", new[] { "pack.json", "pack-2.json" }, 3));
            Assert.Null(ProfileShareFormat.FreeFileName("pack", null, 0));
        }
    }
}
