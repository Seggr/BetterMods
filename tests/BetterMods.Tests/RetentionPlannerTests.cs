using System;
using System.Collections.Generic;
using BetterMods.Diagnostics;
using Xunit;

namespace BetterMods.Tests
{
    public class DiagnosticsFileNamesTests
    {
        private static readonly DateTime Start = new DateTime(2026, 12, 18, 14, 41, 53, DateTimeKind.Utc);

        [Fact]
        public void NewSessionId_UtcTimePlusFourLowerHex()
        {
            Assert.Equal("20261218-144153-3fa2", DiagnosticsFileNames.NewSessionId(Start, 0x3fa2));
            Assert.Equal("20261218-144153-3fa2", DiagnosticsFileNames.NewSessionId(Start, 0x73fa2));
            Assert.Equal("20261218-144153-0000", DiagnosticsFileNames.NewSessionId(Start, 0));
            Assert.Equal("20261218-144153-ffff", DiagnosticsFileNames.NewSessionId(Start, -1));
        }

        [Fact]
        public void SessionId_RoundTripsToStartTime_AndSortsChronologically()
        {
            string id = DiagnosticsFileNames.NewSessionId(Start, 0xabcd);

            Assert.True(DiagnosticsFileNames.TryParseSessionId(id, out long ms));
            Assert.Equal(new DateTimeOffset(Start).ToUnixTimeMilliseconds(), ms);

            string later = DiagnosticsFileNames.NewSessionId(Start.AddSeconds(1), 0x0000);
            string nextYear = DiagnosticsFileNames.NewSessionId(Start.AddYears(1).AddMonths(-11), 0x0000);
            Assert.True(string.CompareOrdinal(id, later) < 0);
            Assert.True(string.CompareOrdinal(later, nextYear) < 0);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("20261218-144153-3FA2")]
        [InlineData("20261218-144153-3fa")]
        [InlineData("20261218-144153-3fa22")]
        [InlineData("20261218_144153-3fa2")]
        [InlineData("20261218-144153_3fa2")]
        [InlineData("20261340-144153-3fa2")]
        [InlineData("20261218-256153-3fa2")]
        [InlineData("2026121a-144153-3fa2")]
        [InlineData("20261218-144153-3fg2")]
        public void TryParseSessionId_RejectsMalformed(string id)
        {
            Assert.False(DiagnosticsFileNames.TryParseSessionId(id, out _));
        }

        [Fact]
        public void PartAndRollupNames()
        {
            Assert.Equal("20261218-144153-3fa2.p001.jsonl", DiagnosticsFileNames.PartFileName("20261218-144153-3fa2", 1, false));
            Assert.Equal("20261218-144153-3fa2.p012.jsonl.gz", DiagnosticsFileNames.PartFileName("20261218-144153-3fa2", 12, true));
            Assert.Equal("20261218-144153-3fa2.p1000.jsonl.gz", DiagnosticsFileNames.PartFileName("20261218-144153-3fa2", 1000, true));
            Assert.Equal("20261218-144153-3fa2.hourly.jsonl.gz", DiagnosticsFileNames.RollupFileName("20261218-144153-3fa2"));
        }

        [Theory]
        [InlineData("20261218-144153-3fa2.p001.jsonl", 1, false)]
        [InlineData("20261218-144153-3fa2.p002.jsonl.gz", 2, true)]
        [InlineData("20261218-144153-3fa2.p1000.jsonl.gz", 1000, true)]
        public void TryParsePart_Valid(string name, int part, bool compressed)
        {
            Assert.True(DiagnosticsFileNames.TryParsePart(name, out string id, out int p, out bool gz));
            Assert.Equal("20261218-144153-3fa2", id);
            Assert.Equal(part, p);
            Assert.Equal(compressed, gz);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("20261218-144153-3fa2.p01.jsonl")]
        [InlineData("20261218-144153-3fa2.p000.jsonl")]
        [InlineData("20261218-144153-3fa2.p-01.jsonl")]
        [InlineData("20261218-144153-3fa2.p+01.jsonl")]
        [InlineData("20261218-144153-3fa2.pabc.jsonl")]
        [InlineData("20261218-144153-3fa2.p001.jsonl.gz.tmp")]
        [InlineData("20261218-144153-3fa2.p001.json")]
        [InlineData("20261218-144153-3fa2.hourly.jsonl.gz")]
        [InlineData("garbage.p001.jsonl")]
        [InlineData(".p001.jsonl")]
        [InlineData("state.json")]
        public void TryParsePart_RejectsOthers(string name)
        {
            Assert.False(DiagnosticsFileNames.TryParsePart(name, out _, out _, out _));
        }

        [Fact]
        public void TryParseRollup()
        {
            Assert.True(DiagnosticsFileNames.TryParseRollup("20261218-144153-3fa2.hourly.jsonl.gz", out string id));
            Assert.Equal("20261218-144153-3fa2", id);

            Assert.False(DiagnosticsFileNames.TryParseRollup(null, out _));
            Assert.False(DiagnosticsFileNames.TryParseRollup("20261218-144153-3fa2.hourly.jsonl.gz.tmp", out _));
            Assert.False(DiagnosticsFileNames.TryParseRollup("20261218-144153-3fa2.p001.jsonl.gz", out _));
            Assert.False(DiagnosticsFileNames.TryParseRollup("bad.hourly.jsonl.gz", out _));
        }
    }

    public class RetentionPlannerTests
    {
        private const long Day = DiagnosticsFormat.DayMs;
        private const long MB = 1024 * 1024;

        private static readonly DateTime NowUtc = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
        private static readonly long Now = new DateTimeOffset(NowUtc).ToUnixTimeMilliseconds();

        private static string Id(double daysAgo, int tag) => DiagnosticsFileNames.NewSessionId(NowUtc.AddDays(-daysAgo), tag);

        private static RetentionFile Part(string id, int part, long size)
            => new RetentionFile { Path = "sessions/" + DiagnosticsFileNames.PartFileName(id, part, true), Kind = RetentionFile.KindSession, SessionId = id, Size = size };

        private static RetentionFile Rollup(string id, long size)
            => new RetentionFile { Path = "rollups/" + DiagnosticsFileNames.RollupFileName(id), Kind = RetentionFile.KindRollup, SessionId = id, Size = size };

        private static List<string> Deleted(RetentionPlan plan) => plan.Delete.ConvertAll(f => f.Path);

        private static readonly string Current = Id(0, 0xc0c0);

        [Fact]
        public void SessionParts_OlderThan7Days_DeletedOnlyWhenRolledUp()
        {
            string oldRolled = Id(8, 1);
            string oldNotRolled = Id(8, 2);
            string recentRolled = Id(6, 3);
            List<RetentionFile> files = new List<RetentionFile>
            {
                Part(oldRolled, 1, 10), Part(oldRolled, 2, 10), Rollup(oldRolled, 1),
                Part(oldNotRolled, 1, 10),
                Part(recentRolled, 1, 10), Rollup(recentRolled, 1),
            };

            RetentionPlan plan = RetentionPlanner.Plan(files, Now, 50 * MB, Current, new[] { oldRolled, recentRolled }, null);

            Assert.Equal(new[] { files[0].Path, files[1].Path }, Deleted(plan).ToArray());
            Assert.Equal(10 + 1 + 10 + 1, plan.RemainingBytes);
            Assert.False(plan.OverCap);
        }

        [Fact]
        public void SessionExpiry_IsStrictlyMoreThan7Days()
        {
            string exactly = DiagnosticsFileNames.NewSessionId(NowUtc.AddDays(-7), 1);
            string justOver = DiagnosticsFileNames.NewSessionId(NowUtc.AddDays(-7).AddSeconds(-1), 2);
            List<RetentionFile> files = new List<RetentionFile> { Part(exactly, 1, 1), Part(justOver, 1, 1) };

            RetentionPlan plan = RetentionPlanner.Plan(files, Now, MB, Current, new[] { exactly, justOver }, null);

            Assert.Equal(new[] { files[1].Path }, Deleted(plan).ToArray());
        }

        [Fact]
        public void Rollups_OlderThan365Days_Deleted_NewerKept()
        {
            string ancient = Id(366, 1);
            string old = Id(364, 2);
            List<RetentionFile> files = new List<RetentionFile> { Rollup(ancient, 5), Rollup(old, 5), Part(ancient, 1, 5) };

            RetentionPlan plan = RetentionPlanner.Plan(files, Now, MB, Current, new[] { ancient, old }, null);

            Assert.Equal(new[] { files[0].Path, files[2].Path }, Deleted(plan).ToArray());
            Assert.Equal(5, plan.RemainingBytes);
        }

        [Fact]
        public void Cap_DeletesOldestFirst_PartsBeforeRollup_PartsInOrder_StopsUnderCap()
        {
            string a = Id(3, 0xa);
            string b = Id(2, 0xb);
            string c = Id(1, 0xc);
            List<RetentionFile> files = new List<RetentionFile>
            {
                Part(c, 1, 3 * MB), Rollup(b, 1 * MB), Part(b, 1, 2 * MB),
                Rollup(a, 1 * MB), Part(a, 2, 2 * MB), Part(a, 1, 2 * MB),
                Part(Current, 1, 1 * MB),
            };

            RetentionPlan plan = RetentionPlanner.Plan(files, Now, 8 * MB, Current, new[] { a, b }, null);

            // 12 MB total, cap 8: a.p001 (10), a.p002 (8) -> under the cap; stop.
            Assert.Equal(new[] { files[5].Path, files[4].Path }, Deleted(plan).ToArray());
            Assert.Equal(8 * MB, plan.RemainingBytes);
            Assert.False(plan.OverCap);

            plan = RetentionPlanner.Plan(files, Now, 4 * MB, Current, new[] { a, b }, null);
            Assert.Equal(
                new[] { files[5].Path, files[4].Path, files[3].Path, files[2].Path, files[1].Path },
                Deleted(plan).ToArray());
            Assert.Equal(4 * MB, plan.RemainingBytes);
        }

        [Fact]
        public void Cap_PartsInNumericOrder_PastThreeDigits()
        {
            string a = Id(3, 0xa);
            List<RetentionFile> files = new List<RetentionFile> { Part(a, 1000, 1 * MB), Part(a, 999, 1 * MB) };

            RetentionPlan plan = RetentionPlanner.Plan(files, Now, 1 * MB, Current, null, null);

            Assert.Equal(new[] { files[1].Path }, Deleted(plan).ToArray());
        }

        [Fact]
        public void CurrentSession_NeverDeleted_OverCapWhenItAloneIsTooBig()
        {
            string old = Id(1, 1);
            List<RetentionFile> files = new List<RetentionFile> { Part(old, 1, 1 * MB), Part(Current, 1, 6 * MB), Part(Current, 2, 1 * MB) };

            RetentionPlan plan = RetentionPlanner.Plan(files, Now, 5 * MB, Current, null, null);

            Assert.Equal(new[] { files[0].Path }, Deleted(plan).ToArray());
            Assert.Equal(7 * MB, plan.RemainingBytes);
            Assert.True(plan.OverCap);
        }

        [Fact]
        public void CurrentSession_NeverExpired_EvenIfOldAndRolledUp()
        {
            string current = Id(400, 1);
            List<RetentionFile> files = new List<RetentionFile> { Part(current, 1, 1), Rollup(current, 1) };

            RetentionPlan plan = RetentionPlanner.Plan(files, Now, MB, current, new[] { current }, null);

            Assert.Empty(plan.Delete);
        }

        [Fact]
        public void ProtectedSessions_NeverDeleted_ByExpiryOrCap()
        {
            string other = Id(10, 1);
            string old = Id(9, 2);
            List<RetentionFile> files = new List<RetentionFile> { Part(other, 1, 2 * MB), Rollup(other, 1), Part(old, 1, 2 * MB) };

            RetentionPlan plan = RetentionPlanner.Plan(files, Now, 1 * MB, Current, new[] { other }, new[] { other });

            Assert.Equal(new[] { files[2].Path }, Deleted(plan).ToArray());
        }

        [Fact]
        public void OverCap_OnlyWhenTheCurrentSessionAloneIsTooBig_NotForAnotherGamesFiles()
        {
            // Spec: "If the current session alone exceeds the cap, recording stops for this launch."
            string other = Id(1, 1);
            List<RetentionFile> files = new List<RetentionFile> { Part(other, 1, 10 * MB), Part(Current, 1, 1 * MB) };

            RetentionPlan plan = RetentionPlanner.Plan(files, Now, 5 * MB, Current, null, new[] { other });

            Assert.Empty(plan.Delete);
            Assert.False(plan.OverCap);
        }

        [Fact]
        public void UnparsableSessionIds_IgnoredEntirely_NullsTolerated()
        {
            List<RetentionFile> files = new List<RetentionFile>
            {
                new RetentionFile { Path = "sessions/x", Kind = RetentionFile.KindSession, SessionId = "garbage", Size = 100 * MB },
                null,
                Part(Id(1, 1), 1, 1),
            };

            RetentionPlan plan = RetentionPlanner.Plan(files, Now, MB, Current, null, null);

            Assert.Empty(plan.Delete);
            Assert.Equal(1, plan.RemainingBytes);
            Assert.False(plan.OverCap);

            RetentionPlan empty = RetentionPlanner.Plan(null, Now, MB, null, null, null);
            Assert.Empty(empty.Delete);
            Assert.Equal(0, empty.RemainingBytes);
        }

        [Fact]
        public void ExpiredDeletes_CountBeforeTheCap()
        {
            string old = Id(8, 1);
            string recent = Id(1, 2);
            List<RetentionFile> files = new List<RetentionFile> { Part(old, 1, 5 * MB), Part(recent, 1, 2 * MB) };

            RetentionPlan plan = RetentionPlanner.Plan(files, Now, 3 * MB, Current, new[] { old }, null);

            Assert.Equal(new[] { files[0].Path }, Deleted(plan).ToArray());
            Assert.Equal(2 * MB, plan.RemainingBytes);
        }
    }
}
