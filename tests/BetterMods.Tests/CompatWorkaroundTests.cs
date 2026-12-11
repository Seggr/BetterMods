using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Compat;
using Xunit;

namespace BetterMods.Tests
{
    public class CompatWorkaroundTests
    {
        private const string Id = "demo-fix";
        private const string ModId = "demomod";
        private const string FoundIn = "1.4.0";
        private const string Mistake = "It writes the config on every tick";
        private const string Workaround = "skipped the redundant write";

        private static CompatWorkaround Sample(string mistake = Mistake, string workaround = Workaround)
            => new CompatWorkaround(Id, ModId, FoundIn, mistake, workaround);

        // ---------------------------------------------------------------- IsWellFormed

        [Fact]
        public void IsWellFormed_AllFieldsSet_IsTrue()
        {
            Assert.True(Sample().IsWellFormed);
        }

        public static IEnumerable<object[]> BlankFieldCases()
        {
            foreach (int field in Enumerable.Range(0, 5))
            {
                foreach (string blank in new[] { null, "", "   " })
                {
                    yield return new object[] { field, blank };
                }
            }
        }

        [Theory]
        [MemberData(nameof(BlankFieldCases))]
        public void IsWellFormed_AnyFieldBlank_IsFalse(int field, string blank)
        {
            string[] values = { Id, ModId, FoundIn, Mistake, Workaround };
            values[field] = blank;

            CompatWorkaround w = new CompatWorkaround(values[0], values[1], values[2], values[3], values[4]);

            Assert.False(w.IsWellFormed);
        }

        // ---------------------------------------------------------------- the two log lines

        [Fact]
        public void HackUsedMessage_NamesEverything()
        {
            string m = Sample().HackUsedMessage("1.5.2", TimeSpan.FromMinutes(10));

            Assert.StartsWith("[BetterMods]", m);
            Assert.Contains("\"" + Id + "\"", m);
            Assert.Contains(ModId + " 1.5.2", m);
            Assert.Contains(ModId + " " + FoundIn, m);
            Assert.Contains(Workaround, m);
            Assert.Contains("10 minutes", m);
        }

        [Fact]
        public void TheirMistakeMessage_NamesEverything()
        {
            string m = Sample().TheirMistakeMessage("1.5.2", TimeSpan.FromMinutes(10));

            Assert.StartsWith("[BetterMods]", m);
            Assert.Contains("\"" + Id + "\"", m);
            Assert.Contains(ModId + " 1.5.2", m);
            Assert.Contains(ModId + " " + FoundIn, m);
            Assert.Contains(Mistake, m);
            Assert.Contains("please fix it in " + ModId, m);
            Assert.Contains("10 minutes", m);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void BlankLoadedVersion_ReadsVersionUnknown(string version)
        {
            CompatWorkaround w = Sample();

            Assert.Contains(ModId + " (version unknown)", w.HackUsedMessage(version, TimeSpan.FromMinutes(10)));
            Assert.Contains(ModId + " (version unknown)", w.TheirMistakeMessage(version, TimeSpan.FromMinutes(10)));

            // the found-in version is still named
            Assert.Contains(ModId + " " + FoundIn, w.HackUsedMessage(version, TimeSpan.FromMinutes(10)));
        }

        [Fact]
        public void ModLabel_TrimsVersion_AndFallsBackForBlanks()
        {
            Assert.Equal("komet 3.2.0", CompatWorkaround.ModLabel("komet", " 3.2.0 "));
            Assert.Equal("komet (version unknown)", CompatWorkaround.ModLabel("komet", null));
            Assert.Equal("(unknown mod) 1.0", CompatWorkaround.ModLabel("  ", "1.0"));
        }

        [Fact]
        public void Punctuation_IsAddedWhenMissing()
        {
            CompatWorkaround w = Sample("It writes too often", "skipped it");

            Assert.Contains("It writes too often. BetterMods works around it", w.TheirMistakeMessage("1", TimeSpan.FromMinutes(10)));
            Assert.Contains(": skipped it. (Workaround added for", w.HackUsedMessage("1", TimeSpan.FromMinutes(10)));
        }

        [Theory]
        [InlineData("It writes too often.")]
        [InlineData("It writes too often!")]
        [InlineData("Does it write too often?")]
        public void Punctuation_IsNotDoubled(string mistake)
        {
            string m = Sample(mistake, mistake).TheirMistakeMessage("1", TimeSpan.FromMinutes(10));
            string h = Sample(mistake, mistake).HackUsedMessage("1", TimeSpan.FromMinutes(10));

            Assert.Contains(mistake + " BetterMods works around it", m);
            Assert.Contains(": " + mistake + " (Workaround added for", h);
            Assert.DoesNotContain(mistake + ".", m);
            Assert.DoesNotContain(mistake + ".", h);
        }

        [Fact]
        public void Punctuation_TrailingWhitespace_IsTrimmedBeforeTheCheck()
        {
            string m = Sample("It writes too often.   ", "x").TheirMistakeMessage("1", TimeSpan.FromMinutes(10));

            Assert.Contains("It writes too often. BetterMods works around it", m);
            Assert.DoesNotContain("..", m);
        }

        [Fact]
        public void Messages_CarryTheGivenWindow()
        {
            CompatWorkaround w = Sample();

            Assert.Contains("logged at most once every 1 minute.", w.HackUsedMessage("1", TimeSpan.FromMinutes(1)));
            Assert.Contains("Logged at most once every 90 seconds.", w.TheirMistakeMessage("1", TimeSpan.FromSeconds(90)));
        }

        // ---------------------------------------------------------------- WindowText

        [Theory]
        [InlineData(600, "10 minutes")]
        [InlineData(60, "1 minute")]
        [InlineData(90, "90 seconds")]
        [InlineData(1, "1 second")]
        [InlineData(0, "0 seconds")]
        [InlineData(-30, "0 seconds")]
        [InlineData(-600, "0 seconds")]
        public void WindowText_Words(int seconds, string expected)
        {
            Assert.Equal(expected, CompatWorkaround.WindowText(TimeSpan.FromSeconds(seconds)));
        }

        [Fact]
        public void WindowText_DefaultWindow_IsTenMinutes()
        {
            Assert.Equal("10 minutes", CompatWorkaround.WindowText(CompatLogLimiter.DefaultWindow));
        }

        // ---------------------------------------------------------------- the registry

        [Fact]
        public void Registry_IsNotEmpty_AndHoldsNoNulls()
        {
            Assert.NotEmpty(CompatWorkarounds.All);
            Assert.All(CompatWorkarounds.All, Assert.NotNull);
        }

        [Fact]
        public void Registry_EveryEntry_IsWellFormed()
        {
            Assert.All(CompatWorkarounds.All, w => Assert.True(w.IsWellFormed, "not well-formed: " + w.Id));
        }

        [Fact]
        public void Registry_Ids_AreUnique()
        {
            List<string> ids = CompatWorkarounds.All.Select(w => w.Id).ToList();

            Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }

        [Fact]
        public void Registry_FoundInVersion_IsNeverBlank()
        {
            Assert.All(CompatWorkarounds.All, w => Assert.False(string.IsNullOrWhiteSpace(w.FoundInVersion), w.Id + " has no FoundInVersion"));
        }

        [Fact]
        public void Registry_OffendingModId_IsLowercaseAndTrimmed()
        {
            Assert.All(CompatWorkarounds.All, w =>
            {
                Assert.Equal(w.OffendingModId.Trim().ToLowerInvariant(), w.OffendingModId);
            });
        }

        [Fact]
        public void Registry_KnownEntries_AreRegistered()
        {
            Assert.Contains(CompatWorkarounds.KometStaleTexture, CompatWorkarounds.All);
            Assert.Contains(CompatWorkarounds.KometUnboundHotkey, CompatWorkarounds.All);
            Assert.Equal(CompatWorkarounds.KometModId, CompatWorkarounds.KometStaleTexture.OffendingModId);
            Assert.Equal(CompatWorkarounds.KometModId, CompatWorkarounds.KometUnboundHotkey.OffendingModId);
        }
    }
}
