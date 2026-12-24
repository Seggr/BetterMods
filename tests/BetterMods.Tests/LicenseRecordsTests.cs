using System;
using System.Collections.Generic;
using System.IO;
using BetterMods.Licensing;
using BetterMods.Localization;
using Xunit;

namespace BetterMods.Tests
{
    public class LicenseRecordsTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 23, 10, 20, 30, DateTimeKind.Utc);

        private readonly List<string> log = new List<string>();

        private LicenseRecords Open(string path) => new LicenseRecords(path, () => Now, log.Add);

        private static LicenseInfo Info(string modId, string fingerprint, string version = "1.0.0")
        {
            return new LicenseInfo
            {
                ModId = modId,
                Version = version,
                Name = modId,
                Fingerprint = fingerprint,
                Declaration = new LicenseDeclaration { Type = "MIT", BaseLicense = "L.txt" }
            };
        }

        [Fact]
        public void Accept_CreatesFolderAndFile_AndIsReadBack()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.File("BetterMods/license-acceptances.json");
            LicenseRecords records = Open(path);

            Assert.Equal(LicenseStatus.NotAccepted, records.StatusOf("alpha", "f1"));
            Assert.True(records.Accept(Info("alpha", "f1", "1.2.0"), out TrMessage error));
            Assert.Null(error);
            Assert.Equal(LicenseStatus.Accepted, records.StatusOf("ALPHA", "F1"));

            Assert.Equal(LicenseStatus.Accepted, Open(path).StatusOf("alpha", "f1"));
            LicenseRecord saved = Assert.Single(LicenseRecords.Parse(File.ReadAllText(path), out bool damaged));
            Assert.False(damaged);
            Assert.Equal("alpha", saved.ModId);
            Assert.Equal("f1", saved.Fingerprint);
            Assert.Equal("MIT", saved.LicenseType);
            Assert.Equal("1.2.0", saved.ModVersion);
            Assert.Equal("2026-12-23T10:20:30Z", saved.AcceptedUtc);
            Assert.Empty(log);
        }

        [Fact]
        public void ChangedLicense_AndBackToTheFirst()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            LicenseRecords records = Open(temp.File("a.json"));
            records.Accept(Info("alpha", "f1"), out _);

            Assert.Equal(LicenseStatus.Changed, records.StatusOf("alpha", "f2"));
            Assert.Equal(LicenseStatus.NotAccepted, records.StatusOf("beta", "f1"));

            records.Accept(Info("alpha", "f2"), out _);
            Assert.Equal(LicenseStatus.Accepted, records.StatusOf("alpha", "f2"));
            Assert.Equal(LicenseStatus.Accepted, records.StatusOf("alpha", "f1"));
        }

        [Fact]
        public void SameLicenseTwice_IsOneEntry()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.File("a.json");
            LicenseRecords records = Open(path);
            records.Accept(Info("alpha", "f1", "1.0.0"), out _);
            records.Accept(Info("alpha", "f1", "1.1.0"), out _);

            Assert.Equal("1.0.0", Assert.Single(LicenseRecords.Parse(File.ReadAllText(path), out _)).ModVersion);
        }

        [Fact]
        public void TwoOpenRecords_KeepEachOthersEntries()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.File("a.json");
            LicenseRecords one = Open(path);
            LicenseRecords two = Open(path);
            one.StatusOf("x", "x");
            two.StatusOf("x", "x");

            one.Accept(Info("alpha", "f1"), out _);
            two.Accept(Info("beta", "f2"), out _);

            LicenseRecords again = Open(path);
            Assert.Equal(LicenseStatus.Accepted, again.StatusOf("alpha", "f1"));
            Assert.Equal(LicenseStatus.Accepted, again.StatusOf("beta", "f2"));
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("")]
        [InlineData("[]")]
        [InlineData("{\"acceptances\":{}}")]
        public void DamagedFile_IsKeptAside_NotOverwritten(string content)
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.Write("a.json", content);
            temp.Write("a.json.corrupt", "an earlier one");
            LicenseRecords records = Open(path);

            Assert.Equal(LicenseStatus.NotAccepted, records.StatusOf("alpha", "f1"));
            Assert.Equal(content, File.ReadAllText(path));

            Assert.True(records.Accept(Info("alpha", "f1"), out _));
            Assert.Equal("an earlier one", File.ReadAllText(path + ".corrupt"));
            Assert.Equal(content, File.ReadAllText(path + ".2.corrupt"));
            Assert.Equal(LicenseStatus.Accepted, Open(path).StatusOf("alpha", "f1"));
            Assert.NotEmpty(log);
        }

        [Fact]
        public void DamagedEntry_KeepsTheRest()
        {
            List<LicenseRecord> records = LicenseRecords.Parse(
                "{\"version\":1,\"acceptances\":[{\"modId\":\"a\",\"fingerprint\":\"f\"},{\"modId\":\"b\"},5]}", out bool damaged);

            Assert.True(damaged);
            Assert.Equal("a", Assert.Single(records).ModId);
        }

        [Fact]
        public void FailedSave_IsReported_AndHoldsForThisSession()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();

            // A folder in the file's place: nothing can be written there.
            string path = temp.File("a.json");
            Directory.CreateDirectory(path);
            LicenseRecords records = Open(path);

            Assert.False(records.Accept(Info("alpha", "f1"), out TrMessage error));
            Assert.False(string.IsNullOrEmpty(error.English));
            Assert.Equal(LicenseStatus.Accepted, records.StatusOf("alpha", "f1"));
            Assert.NotEqual(LicenseStatus.Accepted, Open(path).StatusOf("alpha", "f1"));
        }

        [Fact]
        public void LockedFile_AsksNothing_UntilItCanBeRead()
        {
            using ConfigTempFolder temp = new ConfigTempFolder();
            string path = temp.File("a.json");
            Open(path).Accept(Info("alpha", "f1"), out _);
            LicenseRecords records = Open(path);

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.Equal(LicenseStatus.Unreadable, records.StatusOf("beta", "f2"));
                Assert.False(records.Accept(Info("beta", "f2"), out _));
                Assert.Equal(LicenseStatus.Accepted, records.StatusOf("beta", "f2"));
            }

            Assert.Equal(LicenseStatus.Accepted, records.StatusOf("alpha", "f1"));
            Assert.Single(log);
        }

        [Fact]
        public void Serialize_RoundTrips()
        {
            LicenseRecord record = new LicenseRecord { ModId = "a", Fingerprint = "f", LicenseType = "<\"x\"> \u00fc", ModVersion = "1", AcceptedUtc = "t" };
            LicenseRecord read = Assert.Single(LicenseRecords.Parse(LicenseRecords.Serialize(new[] { record }), out bool damaged));

            Assert.False(damaged);
            Assert.Equal(record.LicenseType, read.LicenseType);
        }
    }
}
