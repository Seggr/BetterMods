using System.Collections.Generic;
using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// <see cref="ModInstallQueueRules"/>: reading 1-click requests, keeping one queue entry per mod id,
    /// the specs and release an install run settles on, tick selection, where a request routes, and the player texts.
    /// </summary>
    public class ModInstallQueueRulesTests
    {
        private static QueueEntry Entry(string modId, string version = null, string name = null)
        {
            return new QueueEntry { ModId = modId, Version = version, Name = name };
        }

        // ---------------------------------------------------------------- TryParseRequest

        [Theory]
        [InlineData("carryon", "carryon", null)]
        [InlineData("carryon@1.8.0", "carryon", "1.8.0")]
        [InlineData("vintagestorymodinstall://carryon@1.8.0", "carryon", "1.8.0")]
        [InlineData("VintageStoryModInstall://carryon@1.8.0", "carryon", "1.8.0")]
        [InlineData("VINTAGESTORYMODINSTALL://carryon", "carryon", null)]
        [InlineData("carryon@1.8.0/", "carryon", "1.8.0")]
        [InlineData("vintagestorymodinstall://carryon@1.8.0//", "carryon", "1.8.0")]
        [InlineData("carryon/", "carryon", null)]
        [InlineData("carryon%401.8.0", "carryon", "1.8.0")]
        [InlineData("vintagestorymodinstall://carryon%401.8.0/", "carryon", "1.8.0")]
        [InlineData("  carryon@1.8.0  ", "carryon", "1.8.0")]
        [InlineData("  vintagestorymodinstall://carryon  ", "carryon", null)]
        [InlineData("carryon@1.8.0-rc.2", "carryon", "1.8.0-rc.2")]
        [InlineData("carryon@1.8.0-pre.1", "carryon", "1.8.0-pre.1")]
        [InlineData("carryon@1.8.0-dev.3", "carryon", "1.8.0-dev.3")]
        [InlineData("Carry_On-2.x", "Carry_On-2.x", null)]
        public void TryParseRequest_Accepts(string raw, string expectedId, string expectedVersion)
        {
            Assert.True(ModInstallQueueRules.TryParseRequest(raw, out string modId, out string version));
            Assert.Equal(expectedId, modId);
            Assert.Equal(expectedVersion, version);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("vintagestorymodinstall://")]
        [InlineData("vintagestorymodinstall:///")]
        [InlineData("/")]
        [InlineData("a@b@c")]
        [InlineData("carryon@1.8.0@1.9.0")]
        [InlineData("carryon%401.8.0@1.9.0")]
        [InlineData("carryon@")]
        [InlineData("carryon@/")]
        [InlineData("@1.8.0")]
        [InlineData("carryon@1.0")]
        [InlineData("carryon@1")]
        [InlineData("carryon@1.0.0.0")]
        [InlineData("carryon@v1.0.0")]
        [InlineData("carryon@1.0.0-beta.1")]
        [InlineData("game")]
        [InlineData("creative")]
        [InlineData("survival")]
        [InlineData("Game")]
        [InlineData("SURVIVAL@1.22.0")]
        [InlineData("carry,on")]
        [InlineData("carryon,other")]
        [InlineData("carry on")]
        [InlineData("carry%20on")]
        [InlineData(".carryon")]
        [InlineData("carryon.")]
        [InlineData("..")]
        [InlineData("café")]
        [InlineData("carry/on")]
        public void TryParseRequest_Rejects(string raw)
        {
            Assert.False(ModInstallQueueRules.TryParseRequest(raw, out string modId, out string version));
            Assert.Null(modId);
            Assert.Null(version);
        }

        [Fact]
        public void TryParseRequest_RejectsRawLongerThan200_EvenIfTrimmedIdIsValid()
        {
            string padded = "carryon" + new string(' ', 194); // 201 chars, trims to a valid id
            Assert.Equal(201, padded.Length);
            Assert.False(ModInstallQueueRules.TryParseRequest(padded, out string modId, out string version));
            Assert.Null(modId);
            Assert.Null(version);

            string atCap = "carryon" + new string(' ', 193); // exactly 200
            Assert.True(ModInstallQueueRules.TryParseRequest(atCap, out modId, out version));
            Assert.Equal("carryon", modId);
            Assert.Null(version);
        }

        [Fact]
        public void TryParseRequest_RejectsLongIds()
        {
            Assert.False(ModInstallQueueRules.TryParseRequest(new string('a', 201), out _, out _));
            Assert.False(ModInstallQueueRules.TryParseRequest(new string('a', 150), out _, out _));
        }

        // ---------------------------------------------------------------- IsQueueable

        [Theory]
        [InlineData("carryon", null, true)]
        [InlineData("carryon", "1.8.0", true)]
        [InlineData("carryon", "1.8.0-rc.2", true)]
        [InlineData("foo.bar", null, true)]
        [InlineData("carryon", "1.0", false)]
        [InlineData("carryon", "", false)]
        [InlineData("carryon", "latest", false)]
        [InlineData("game", null, false)]
        [InlineData("Creative", "1.0.0", false)]
        [InlineData("survival", null, false)]
        [InlineData(".foo", null, false)]
        [InlineData("carry on", null, false)]
        [InlineData("carry,on", null, false)]
        [InlineData("", null, false)]
        [InlineData(null, null, false)]
        public void IsQueueable_Shape(string modId, string version, bool expected)
        {
            Assert.Equal(expected, ModInstallQueueRules.IsQueueable(modId, version));
        }

        // ---------------------------------------------------------------- Upsert / Remove / Find

        [Fact]
        public void Upsert_AppendsNewId()
        {
            QueueEntry a = Entry("a");
            QueueEntry b = Entry("b");

            List<QueueEntry> result = ModInstallQueueRules.Upsert(new List<QueueEntry> { a }, b);

            Assert.Equal(new[] { a, b }, result);
        }

        [Fact]
        public void Upsert_SameIdDifferentCase_ReplacesAndMovesToEnd()
        {
            QueueEntry carry = Entry("carryon", "1.7.0");
            QueueEntry other = Entry("other");
            QueueEntry third = Entry("third");
            QueueEntry incoming = Entry("CarryOn", "1.8.0");

            List<QueueEntry> result = ModInstallQueueRules.Upsert(new List<QueueEntry> { carry, other, third }, incoming);

            Assert.Equal(new[] { other, third, incoming }, result);
            Assert.DoesNotContain(carry, result);
        }

        [Fact]
        public void Upsert_DoesNotMutateInput()
        {
            QueueEntry carry = Entry("carryon");
            QueueEntry other = Entry("other");
            List<QueueEntry> input = new List<QueueEntry> { carry, other };

            List<QueueEntry> result = ModInstallQueueRules.Upsert(input, Entry("carryon", "1.8.0"));

            Assert.NotSame(input, result);
            Assert.Equal(new[] { carry, other }, input);
        }

        [Fact]
        public void Upsert_NullIncoming_ReturnsCopyUnchanged()
        {
            QueueEntry a = Entry("a");
            QueueEntry b = Entry("b");
            List<QueueEntry> input = new List<QueueEntry> { a, b };

            List<QueueEntry> result = ModInstallQueueRules.Upsert(input, null);

            Assert.NotSame(input, result);
            Assert.Equal(new[] { a, b }, result);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void Upsert_IncomingWithoutId_ReturnsCopyUnchanged(string incomingId)
        {
            QueueEntry a = Entry("a");
            List<QueueEntry> result = ModInstallQueueRules.Upsert(new List<QueueEntry> { a }, Entry(incomingId));

            Assert.Equal(new[] { a }, result);
        }

        [Fact]
        public void Upsert_NullList_StartsNewList()
        {
            QueueEntry a = Entry("a");
            Assert.Equal(new[] { a }, ModInstallQueueRules.Upsert(null, a));
            Assert.Empty(ModInstallQueueRules.Upsert(null, null));
        }

        [Fact]
        public void Upsert_DropsNullEntries()
        {
            QueueEntry a = Entry("a");
            QueueEntry b = Entry("b");

            List<QueueEntry> result = ModInstallQueueRules.Upsert(new List<QueueEntry> { null, a, null }, b);

            Assert.Equal(new[] { a, b }, result);
        }

        [Fact]
        public void Remove_CaseInsensitive_KeepsOrderAndDoesNotMutate()
        {
            QueueEntry a = Entry("a");
            QueueEntry carry = Entry("carryon");
            QueueEntry b = Entry("b");
            List<QueueEntry> input = new List<QueueEntry> { a, carry, b };

            List<QueueEntry> result = ModInstallQueueRules.Remove(input, "CARRYON");

            Assert.Equal(new[] { a, b }, result);
            Assert.Equal(new[] { a, carry, b }, input);
            Assert.NotSame(input, result);
        }

        [Fact]
        public void Remove_MissingOrNullId_KeepsAll()
        {
            QueueEntry a = Entry("a");
            QueueEntry b = Entry("b");
            List<QueueEntry> input = new List<QueueEntry> { a, b };

            Assert.Equal(new[] { a, b }, ModInstallQueueRules.Remove(input, "zzz"));
            Assert.Equal(new[] { a, b }, ModInstallQueueRules.Remove(input, null));
            Assert.Equal(new[] { a, b }, ModInstallQueueRules.Remove(input, ""));
        }

        [Fact]
        public void Remove_NullList_IsEmpty_AndNullEntriesDropped()
        {
            Assert.Empty(ModInstallQueueRules.Remove(null, "a"));

            QueueEntry a = Entry("a");
            Assert.Equal(new[] { a }, ModInstallQueueRules.Remove(new List<QueueEntry> { null, a }, "b"));
        }

        [Fact]
        public void Find_CaseInsensitive()
        {
            QueueEntry carry = Entry("CarryOn");
            List<QueueEntry> list = new List<QueueEntry> { null, Entry("a"), carry };

            Assert.Same(carry, ModInstallQueueRules.Find(list, "carryon"));
            Assert.Null(ModInstallQueueRules.Find(list, "missing"));
            Assert.Null(ModInstallQueueRules.Find(list, null));
            Assert.Null(ModInstallQueueRules.Find(list, ""));
            Assert.Null(ModInstallQueueRules.Find(null, "carryon"));
        }

        [Fact]
        public void Find_IgnoresEntriesWithoutId()
        {
            List<QueueEntry> list = new List<QueueEntry> { Entry(null), Entry("") };
            Assert.Null(ModInstallQueueRules.Find(list, "x"));
        }

        // ---------------------------------------------------------------- Spec / SpecModId / ResolveSpecs

        [Fact]
        public void Spec_BareAndVersioned()
        {
            Assert.Equal("carryon", ModInstallQueueRules.Spec(Entry("carryon")));
            Assert.Equal("carryon@1.8.0", ModInstallQueueRules.Spec(Entry("carryon", "1.8.0")));
            Assert.Equal("carryon@1.8.0-rc.2", ModInstallQueueRules.Spec(Entry("carryon", "1.8.0-rc.2")));
        }

        [Fact]
        public void Spec_InvalidHalves_AreNull()
        {
            Assert.Null(ModInstallQueueRules.Spec(null));
            Assert.Null(ModInstallQueueRules.Spec(Entry(null)));
            Assert.Null(ModInstallQueueRules.Spec(Entry("")));
            Assert.Null(ModInstallQueueRules.Spec(Entry(".foo")));
            Assert.Null(ModInstallQueueRules.Spec(Entry("carry,on")));
            Assert.Null(ModInstallQueueRules.Spec(Entry("carryon", "1.0")));
            Assert.Null(ModInstallQueueRules.Spec(Entry("carryon", "")));
        }

        [Theory]
        [InlineData("carryon@1.8.0", "carryon")]
        [InlineData("carryon", "carryon")]
        [InlineData("foo.bar@1.0.0-rc.1", "foo.bar")]
        [InlineData("", "")]
        [InlineData(null, null)]
        public void SpecModId_TakesIdPart(string spec, string expected)
        {
            Assert.Equal(expected, ModInstallQueueRules.SpecModId(spec));
        }

        [Fact]
        public void SpecModId_RoundTripsSpec()
        {
            QueueEntry e = Entry("carryon", "1.8.0");
            Assert.Equal("carryon", ModInstallQueueRules.SpecModId(ModInstallQueueRules.Spec(e)));
        }

        [Fact]
        public void ResolveSpecs_OnePerId_FirstWins_InvalidSkipped()
        {
            List<QueueEntry> entries = new List<QueueEntry>
            {
                Entry("carryon", "1.8.0"),
                null,
                Entry(".bad"),
                Entry("other"),
                Entry("CarryOn"),
                Entry("broken", "1.0"),
                Entry("third", "2.0.0-pre.1")
            };

            Assert.Equal(new[] { "carryon@1.8.0", "other", "third@2.0.0-pre.1" }, ModInstallQueueRules.ResolveSpecs(entries));
        }

        [Fact]
        public void ResolveSpecs_InvalidFirstEntry_DoesNotBlockLaterValidOneForSameId()
        {
            List<QueueEntry> entries = new List<QueueEntry>
            {
                Entry("carryon", "nope"),
                Entry("carryon", "1.8.0")
            };

            Assert.Equal(new[] { "carryon@1.8.0" }, ModInstallQueueRules.ResolveSpecs(entries));
        }

        [Fact]
        public void ResolveSpecs_NullOrEmpty_IsEmpty()
        {
            Assert.Empty(ModInstallQueueRules.ResolveSpecs(null));
            Assert.Empty(ModInstallQueueRules.ResolveSpecs(new List<QueueEntry>()));
        }

        // ---------------------------------------------------------------- ResolveVersion

        [Theory]
        [InlineData("1.8.0")]
        [InlineData(null)]
        public void ResolveVersion_NullAnswer(string requested)
        {
            Assert.Null(ModInstallQueueRules.ResolveVersion(requested, null, "1.22.7", out string error));
            Assert.Equal("the mod DB did not answer for it", error);
        }

        [Theory]
        [InlineData(4101)]
        [InlineData(4102)]
        public void ResolveVersion_Retracted_Versioned_WithHtmlReason(int code)
        {
            ModDbEntry answer = new ModDbEntry { ErrorCode = code, RetractionReason = "<p>Crashes on load &amp; corrupts saves</p>", RecommendedUpgrade = "1.9.0" };

            Assert.Null(ModInstallQueueRules.ResolveVersion("1.8.0", answer, "1.22.7", out string error));
            Assert.Equal("release 1.8.0 was retracted on the mod DB (Crashes on load & corrupts saves)", error);
        }

        [Theory]
        [InlineData(4101)]
        [InlineData(4102)]
        public void ResolveVersion_Retracted_Bare_WithMultilineHtmlReason(int code)
        {
            ModDbEntry answer = new ModDbEntry { ErrorCode = code, RetractionReason = "<p>Broken</p><p>Use 2.0</p>", RecommendedUpgrade = "1.9.0" };

            Assert.Null(ModInstallQueueRules.ResolveVersion(null, answer, "1.22.7", out string error));
            Assert.Equal("it was retracted on the mod DB (Broken Use 2.0)", error);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("<p></p>")]
        [InlineData("   ")]
        public void ResolveVersion_Retracted_NoReason_HasNoParentheses(string reason)
        {
            ModDbEntry answer = new ModDbEntry { ErrorCode = 4101, RetractionReason = reason };

            Assert.Null(ModInstallQueueRules.ResolveVersion("1.8.0", answer, "1.22.7", out string error));
            Assert.Equal("release 1.8.0 was retracted on the mod DB", error);
        }

        [Fact]
        public void ResolveVersion_NotFound_Versioned()
        {
            ModDbEntry answer = new ModDbEntry { ErrorCode = 4041 };

            Assert.Null(ModInstallQueueRules.ResolveVersion("1.8.0", answer, "1.22.7", out string error));
            Assert.Equal("the mod DB has no release 1.8.0 of it", error);
        }

        [Fact]
        public void ResolveVersion_NotFound_Bare_NamesGameVersion()
        {
            ModDbEntry answer = new ModDbEntry { ErrorCode = 4041 };

            Assert.Null(ModInstallQueueRules.ResolveVersion(null, answer, "1.22.7", out string error));
            Assert.Equal("nothing on the mod DB is tagged for 1.22.7 (or the mod is not on the mod DB) - pick a release on its mod page", error);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void ResolveVersion_NotFound_Bare_NoGameVersion(string gameVersion)
        {
            ModDbEntry answer = new ModDbEntry { ErrorCode = 4041 };

            Assert.Null(ModInstallQueueRules.ResolveVersion(null, answer, gameVersion, out string error));
            Assert.Equal("nothing on the mod DB is tagged for this game version (or the mod is not on the mod DB) - pick a release on its mod page", error);
        }

        [Theory]
        [InlineData("1.8.0")]
        [InlineData(null)]
        public void ResolveVersion_ParseFailed(string requested)
        {
            ModDbEntry answer = new ModDbEntry { ErrorCode = 4001 };

            Assert.Null(ModInstallQueueRules.ResolveVersion(requested, answer, "1.22.7", out string error));
            Assert.Equal("the mod DB could not read the request", error);
        }

        [Theory]
        [InlineData(500, "1.8.0")]
        [InlineData(4000, null)]
        [InlineData(-1, null)]
        public void ResolveVersion_OtherErrorCode(int code, string requested)
        {
            ModDbEntry answer = new ModDbEntry { ErrorCode = code, RecommendedUpgrade = "1.9.0" };

            Assert.Null(ModInstallQueueRules.ResolveVersion(requested, answer, "1.22.7", out string error));
            Assert.Equal("the mod DB answered error " + code, error);
        }

        [Fact]
        public void ResolveVersion_Versioned_Ok_ReturnsRequestedNotRecommended()
        {
            ModDbEntry answer = new ModDbEntry { ErrorCode = 0, RecommendedUpgrade = "1.9.0" };

            Assert.Equal("1.8.0", ModInstallQueueRules.ResolveVersion("1.8.0", answer, "1.22.7", out string error));
            Assert.Null(error);
        }

        [Theory]
        [InlineData("1.9.0", "1.9.0")]
        [InlineData("  1.9.0  ", "1.9.0")]
        [InlineData("2.0.0-rc.1", "2.0.0-rc.1")]
        public void ResolveVersion_Bare_ValidRecommended(string recommended, string expected)
        {
            ModDbEntry answer = new ModDbEntry { ErrorCode = 0, RecommendedUpgrade = recommended };

            Assert.Equal(expected, ModInstallQueueRules.ResolveVersion(null, answer, "1.22.7", out string error));
            Assert.Null(error);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("1.9")]
        [InlineData("latest")]
        [InlineData("1.9.0@x")]
        public void ResolveVersion_Bare_MissingOrMalformedRecommended(string recommended)
        {
            ModDbEntry answer = new ModDbEntry { ErrorCode = 0, RecommendedUpgrade = recommended };

            Assert.Null(ModInstallQueueRules.ResolveVersion(null, answer, "1.22.7", out string error));
            Assert.Equal("the mod DB named no release tagged for 1.22.7", error);
        }

        [Fact]
        public void ResolveVersion_Bare_MissingRecommended_NoGameVersion()
        {
            ModDbEntry answer = new ModDbEntry { ErrorCode = 0 };

            Assert.Null(ModInstallQueueRules.ResolveVersion(null, answer, null, out string error));
            Assert.Equal("the mod DB named no release tagged for this game version", error);
        }

        // ---------------------------------------------------------------- IsInstalled

        [Fact]
        public void IsInstalled_MatchesIdAtVersion_CaseInsensitive()
        {
            List<string> keys = new List<string> { "other@1.0.0", "CarryOn@1.8.0" };

            Assert.True(ModInstallQueueRules.IsInstalled(keys, "carryon", "1.8.0"));
            Assert.False(ModInstallQueueRules.IsInstalled(keys, "carryon", "1.7.0"));
            Assert.False(ModInstallQueueRules.IsInstalled(keys, "missing", "1.8.0"));
        }

        [Fact]
        public void IsInstalled_NullOrEmptyInputs_AreFalse()
        {
            List<string> keys = new List<string> { "carryon@1.8.0", null };

            Assert.False(ModInstallQueueRules.IsInstalled(null, "carryon", "1.8.0"));
            Assert.False(ModInstallQueueRules.IsInstalled(keys, null, "1.8.0"));
            Assert.False(ModInstallQueueRules.IsInstalled(keys, "", "1.8.0"));
            Assert.False(ModInstallQueueRules.IsInstalled(keys, "carryon", null));
            Assert.False(ModInstallQueueRules.IsInstalled(keys, "carryon", ""));
            Assert.False(ModInstallQueueRules.IsInstalled(new List<string>(), "carryon", "1.8.0"));
        }

        // ---------------------------------------------------------------- Route

        [Fact]
        public void Route_InWorld_AlwaysNotifies()
        {
            bool[] both = { false, true };
            foreach (bool panelOpen in both)
            foreach (bool modsScreenOpen in both)
            foreach (bool modsScreenBusy in both)
            foreach (bool idleMenuScreen in both)
            {
                Assert.Equal(QueueRequestRoute.NotifyInWorld,
                    ModInstallQueueRules.Route(true, panelOpen, modsScreenOpen, modsScreenBusy, idleMenuScreen));
            }
        }

        [Theory]
        // panel open wins over everything but a world
        [InlineData(true, false, false, false, QueueRequestRoute.RefreshPanel)]
        [InlineData(true, false, false, true, QueueRequestRoute.RefreshPanel)]
        [InlineData(true, false, true, false, QueueRequestRoute.RefreshPanel)]
        [InlineData(true, false, true, true, QueueRequestRoute.RefreshPanel)]
        [InlineData(true, true, false, false, QueueRequestRoute.RefreshPanel)]
        [InlineData(true, true, false, true, QueueRequestRoute.RefreshPanel)]
        [InlineData(true, true, true, false, QueueRequestRoute.RefreshPanel)]
        [InlineData(true, true, true, true, QueueRequestRoute.RefreshPanel)]
        // mods screen open: idle opens the panel over it, busy only queues
        [InlineData(false, true, false, false, QueueRequestRoute.OpenPanelOverModsScreen)]
        [InlineData(false, true, false, true, QueueRequestRoute.OpenPanelOverModsScreen)]
        [InlineData(false, true, true, false, QueueRequestRoute.QueueOnly)]
        [InlineData(false, true, true, true, QueueRequestRoute.QueueOnly)]
        // no mods screen: an idle menu screen opens it, anything else only queues
        [InlineData(false, false, false, true, QueueRequestRoute.OpenModsScreenThenPanel)]
        [InlineData(false, false, true, true, QueueRequestRoute.OpenModsScreenThenPanel)]
        [InlineData(false, false, false, false, QueueRequestRoute.QueueOnly)]
        [InlineData(false, false, true, false, QueueRequestRoute.QueueOnly)]
        public void Route_NotInWorld_TruthTable(bool panelOpen, bool modsScreenOpen, bool modsScreenBusy, bool idleMenuScreen, QueueRequestRoute expected)
        {
            Assert.Equal(expected, ModInstallQueueRules.Route(false, panelOpen, modsScreenOpen, modsScreenBusy, idleMenuScreen));
        }

        // ---------------------------------------------------------------- DisplayName / VersionLabel

        [Fact]
        public void DisplayName_PrefersName_FallsBackToId()
        {
            Assert.Equal("Carry On", ModInstallQueueRules.DisplayName(Entry("carryon", name: "Carry On")));
            Assert.Equal("carryon", ModInstallQueueRules.DisplayName(Entry("carryon")));
            Assert.Equal("carryon", ModInstallQueueRules.DisplayName(Entry("carryon", name: "   ")));
            Assert.Equal("", ModInstallQueueRules.DisplayName(null));
            Assert.Equal("", ModInstallQueueRules.DisplayName(Entry(null)));
        }

        [Fact]
        public void DisplayName_KeepsUnicode_AndIsCappedAt60()
        {
            Assert.Equal("Café Mod", ModInstallQueueRules.DisplayName(Entry("cafe", name: "Café\tMod")));
            // A name of nothing but invisible characters is no name.
            Assert.Equal("cafe", ModInstallQueueRules.DisplayName(Entry("cafe", name: "\u200b\u2060")));

            string capped = ModInstallQueueRules.DisplayName(Entry("x", name: new string('n', 80)));
            Assert.Equal(60, capped.Length);
            Assert.EndsWith("...", capped);
        }

        [Fact]
        public void VersionLabel_Branches()
        {
            Assert.Equal("1.8.0", ModInstallQueueRules.VersionLabel(new QueueEntry { ModId = "a", Version = "1.8.0", ResolvedVersion = "1.9.0" }, "1.22.7"));
            Assert.Equal("1.9.0", ModInstallQueueRules.VersionLabel(new QueueEntry { ModId = "a", ResolvedVersion = "1.9.0" }, "1.22.7"));
            Assert.Equal("newest for 1.22.7", ModInstallQueueRules.VersionLabel(Entry("a"), "1.22.7"));
            Assert.Equal("newest for this game version", ModInstallQueueRules.VersionLabel(Entry("a"), null));
            Assert.Equal("newest for this game version", ModInstallQueueRules.VersionLabel(Entry("a"), "  "));
            Assert.Equal("", ModInstallQueueRules.VersionLabel(null, "1.22.7"));
        }

        // ---------------------------------------------------------------- QueuedNotice

        [Fact]
        public void QueuedNotice_Singular()
        {
            Assert.Equal("Queued carryon 1.8.0 for install (1 pending) - install it from the mod manager in the main menu.",
                ModInstallQueueRules.QueuedNotice("carryon", "1.8.0", 1));
        }

        [Fact]
        public void QueuedNotice_Plural()
        {
            Assert.Equal("Queued Carry On 1.8.0 for install (2 pending) - install them from the mod manager in the main menu.",
                ModInstallQueueRules.QueuedNotice("Carry On", "1.8.0", 2));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-3)]
        public void QueuedNotice_PendingFlooredAtOne(int pending)
        {
            Assert.Equal("Queued carryon for install (1 pending) - install it from the mod manager in the main menu.",
                ModInstallQueueRules.QueuedNotice("carryon", null, pending));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void QueuedNotice_NoName_SaysTheMod(string name)
        {
            Assert.Equal("Queued the mod 1.8.0 for install (3 pending) - install them from the mod manager in the main menu.",
                ModInstallQueueRules.QueuedNotice(name, "1.8.0", 3));
        }

        // ---------------------------------------------------------------- ClosePanelAfterRun

        [Theory]
        [InlineData(0, 0, true)]   // everything installed or skipped
        [InlineData(1, 1, false)]  // a failure stays queued: the panel stays open with its reason
        [InlineData(2, 3, false)]
        [InlineData(0, 1, false)]  // a request that arrived during the run waits on the panel
        public void ClosePanelAfterRun_OnlyWhenNothingIsLeft(int failed, int stillQueued, bool expected)
        {
            Assert.Equal(expected, ModInstallQueueRules.ClosePanelAfterRun(failed, stillQueued));
        }

        // ---------------------------------------------------------------- RunSummary

        [Fact]
        public void RunSummary_Empty()
        {
            Assert.Equal("Queue: nothing was installed", ModInstallQueueRules.RunSummary(null, null, 0, 0, out bool isError));
            Assert.False(isError);

            Assert.Equal("Queue: nothing was installed", ModInstallQueueRules.RunSummary(new List<string>(), new List<string>(), 0, 0, out isError));
            Assert.False(isError);
        }

        [Fact]
        public void RunSummary_InstalledOnly()
        {
            Assert.Equal("Queue: installed carryon 1.8.0, other 2.0.0",
                ModInstallQueueRules.RunSummary(new List<string> { "carryon 1.8.0", "other 2.0.0" }, null, 0, 0, out bool isError));
            Assert.False(isError);
        }

        [Fact]
        public void RunSummary_SkippedOnly()
        {
            Assert.Equal("Queue: skipped carryon 1.8.0 (already installed)",
                ModInstallQueueRules.RunSummary(null, new List<string> { "carryon 1.8.0" }, 0, 0, out bool isError));
            Assert.False(isError);
        }

        [Fact]
        public void RunSummary_FailedOnly_IsError()
        {
            Assert.Equal("Queue: 2 failed and stay queued", ModInstallQueueRules.RunSummary(null, null, 2, 0, out bool isError));
            Assert.True(isError);
        }

        [Fact]
        public void RunSummary_DependencyProblems_SingularAndPlural_AreErrors()
        {
            Assert.Equal("Queue: 1 mod has unmet dependencies (see its card)", ModInstallQueueRules.RunSummary(null, null, 0, 1, out bool isError));
            Assert.True(isError);

            Assert.Equal("Queue: 3 mods have unmet dependencies (see their cards)", ModInstallQueueRules.RunSummary(null, null, 0, 3, out isError));
            Assert.True(isError);
        }

        [Fact]
        public void RunSummary_AllParts_InOrder()
        {
            string line = ModInstallQueueRules.RunSummary(
                new List<string> { "a 1.0.0" }, new List<string> { "b 2.0.0" }, 1, 2, out bool isError);

            Assert.Equal("Queue: installed a 1.0.0; skipped b 2.0.0 (already installed); 1 failed and stay queued; 2 mods have unmet dependencies (see their cards)", line);
            Assert.True(isError);
        }

        [Fact]
        public void RunSummary_Declined_IsListed_AndNoError()
        {
            Assert.Equal("Queue: installed other 2.0.0; carryon 1.8.0 (you did not accept its license)",
                ModInstallQueueRules.RunSummary(new List<string> { "other 2.0.0" }, null, 0, 0, out bool isError, new List<string> { "carryon 1.8.0" }));
            Assert.False(isError);
        }

        [Fact]
        public void CardStatus_Declined_IsNoError()
        {
            QueueEntry e = new QueueEntry { ModId = "carryon", State = QueueEntryState.Declined, ResolvedVersion = "1.8.0" };
            Assert.Equal("Could not install 1.8.0: you did not accept its license", ModInstallQueueRules.CardStatus(e, out bool isError));
            Assert.False(isError);
        }

        [Fact]
        public void RunSummary_ThreeItems_ListedInFull()
        {
            Assert.Equal("Queue: installed a 1.0.0, b 1.0.0, c 1.0.0",
                ModInstallQueueRules.RunSummary(new List<string> { "a 1.0.0", "b 1.0.0", "c 1.0.0" }, null, 0, 0, out _));
        }

        [Fact]
        public void RunSummary_PastThree_SaysAndNMore()
        {
            Assert.Equal("Queue: installed a 1.0.0, b 1.0.0 and 2 more; skipped c 1.0.0, d 1.0.0 and 3 more (already installed)",
                ModInstallQueueRules.RunSummary(
                    new List<string> { "a 1.0.0", "b 1.0.0", "x", "y" },
                    new List<string> { "c 1.0.0", "d 1.0.0", "p", "q", "r" }, 0, 0, out bool isError));
            Assert.False(isError);
        }

        // ---------------------------------------------------------------- selection

        [Fact]
        public void NewEntry_IsSelected_ByDefault()
        {
            Assert.True(new QueueEntry().Selected);
        }

        [Fact]
        public void Upsert_RequeueingAnUntickedMod_TicksItAgain()
        {
            QueueEntry old = Entry("carryon", "1.7.0");
            old.Selected = false;
            QueueEntry incoming = Entry("carryon", "1.8.0");

            List<QueueEntry> result = ModInstallQueueRules.Upsert(new List<QueueEntry> { old }, incoming);

            Assert.Same(incoming, Assert.Single(result));
            Assert.True(result[0].Selected);
            Assert.False(old.Selected);
        }

        [Fact]
        public void Upsert_IncomingWithoutNameOrLogo_InheritsThemFromReplacedEntry()
        {
            QueueEntry old = Entry("carryon", "1.7.0", "Carry On");
            old.LogoUrl = "https://moddbcdn.vintagestory.at/old.png";
            QueueEntry incoming = Entry("CARRYON");

            List<QueueEntry> result = ModInstallQueueRules.Upsert(new List<QueueEntry> { old }, incoming);

            Assert.Same(incoming, Assert.Single(result));
            Assert.Equal("Carry On", incoming.Name);
            Assert.Equal("https://moddbcdn.vintagestory.at/old.png", incoming.LogoUrl);
            Assert.Null(incoming.Version);
        }

        [Fact]
        public void Upsert_IncomingWithOwnNameAndLogo_KeepsThem()
        {
            QueueEntry old = Entry("carryon", null, "Old name");
            old.LogoUrl = "https://moddbcdn.vintagestory.at/old.png";
            QueueEntry incoming = Entry("carryon", null, "New name");
            incoming.LogoUrl = "https://moddbcdn.vintagestory.at/new.png";

            ModInstallQueueRules.Upsert(new List<QueueEntry> { old }, incoming);

            Assert.Equal("New name", incoming.Name);
            Assert.Equal("https://moddbcdn.vintagestory.at/new.png", incoming.LogoUrl);
            Assert.Equal("Old name", old.Name);
            Assert.Equal("https://moddbcdn.vintagestory.at/old.png", old.LogoUrl);
        }

        [Fact]
        public void Upsert_DifferentId_DoesNotLendNameOrLogo()
        {
            QueueEntry other = Entry("other", null, "Other");
            other.LogoUrl = "https://moddbcdn.vintagestory.at/other.png";
            QueueEntry incoming = Entry("carryon");

            ModInstallQueueRules.Upsert(new List<QueueEntry> { other }, incoming);

            Assert.Null(incoming.Name);
            Assert.Null(incoming.LogoUrl);
        }

        [Fact]
        public void SelectedCount_CountsTickedOnly_IgnoresNulls()
        {
            QueueEntry a = Entry("a");
            QueueEntry b = Entry("b");
            b.Selected = false;
            QueueEntry c = Entry("c");

            Assert.Equal(2, ModInstallQueueRules.SelectedCount(new List<QueueEntry> { a, null, b, c }));
            Assert.Equal(0, ModInstallQueueRules.SelectedCount(new List<QueueEntry> { b }));
            Assert.Equal(0, ModInstallQueueRules.SelectedCount(null));
        }

        [Fact]
        public void SelectedOnly_DropsUnticked_KeepsOrder_DoesNotMutate()
        {
            QueueEntry a = Entry("a");
            QueueEntry b = Entry("b");
            b.Selected = false;
            QueueEntry c = Entry("c");
            List<QueueEntry> input = new List<QueueEntry> { a, b, null, c };

            List<QueueEntry> result = ModInstallQueueRules.SelectedOnly(input);

            Assert.Equal(new[] { a, c }, result);
            Assert.Equal(4, input.Count);
            Assert.NotSame(input, result);
        }

        [Fact]
        public void SelectedOnly_NoneTickedOrNull_IsEmpty()
        {
            QueueEntry a = Entry("a");
            a.Selected = false;

            Assert.Empty(ModInstallQueueRules.SelectedOnly(new List<QueueEntry> { a }));
            Assert.Empty(ModInstallQueueRules.SelectedOnly(null));
        }

        // ---------------------------------------------------------------- card texts

        [Fact]
        public void CardSubline_VersionOrNewest_PlusUntaggedHint()
        {
            Assert.Equal("1.8.0", ModInstallQueueRules.CardSubline(Entry("carryon", "1.8.0"), "1.22.7"));
            Assert.Equal("newest for 1.22.7", ModInstallQueueRules.CardSubline(Entry("carryon"), "1.22.7"));

            QueueEntry untagged = Entry("carryon", "1.8.0");
            untagged.Compatible = false;
            Assert.Equal("1.8.0 - not tagged for 1.22.7", ModInstallQueueRules.CardSubline(untagged, "1.22.7"));
            Assert.Equal("1.8.0 - not tagged for this game version", ModInstallQueueRules.CardSubline(untagged, null));

            QueueEntry tagged = Entry("carryon", "1.8.0");
            tagged.Compatible = true;
            Assert.Equal("1.8.0", ModInstallQueueRules.CardSubline(tagged, "1.22.7"));

            Assert.Equal("", ModInstallQueueRules.CardSubline(null, "1.22.7"));
        }

        [Fact]
        public void CardStatus_EachState()
        {
            QueueEntry e = new QueueEntry { ModId = "carryon", Source = "mod DB link" };
            Assert.Equal("Waiting - from the mod DB link", ModInstallQueueRules.CardStatus(e, out bool err));
            Assert.False(err);

            e.Selected = false;
            Assert.Equal("Not selected - leaves the queue when you install", ModInstallQueueRules.CardStatus(e, out err));
            Assert.False(err);

            e.Selected = true;
            e.Source = null;
            Assert.Equal("Waiting", ModInstallQueueRules.CardStatus(e, out _));

            e.State = QueueEntryState.Resolving;
            Assert.Equal("Looking up on the mod DB...", ModInstallQueueRules.CardStatus(e, out _));

            e.State = QueueEntryState.Installing;
            Assert.Equal("Installing...", ModInstallQueueRules.CardStatus(e, out _));
            e.ResolvedVersion = "1.8.0";
            Assert.Equal("Installing 1.8.0...", ModInstallQueueRules.CardStatus(e, out _));

            e.State = QueueEntryState.Installed;
            Assert.Equal("Installed 1.8.0", ModInstallQueueRules.CardStatus(e, out err));
            Assert.False(err);

            e.State = QueueEntryState.Skipped;
            Assert.Equal("Skipped - 1.8.0 is already installed", ModInstallQueueRules.CardStatus(e, out err));
            Assert.False(err);
            e.ResolvedVersion = null;
            Assert.Equal("Skipped - it is already installed", ModInstallQueueRules.CardStatus(e, out _));

            e.State = QueueEntryState.Failed;
            e.Error = "the mod DB did not answer for it";
            Assert.Equal("Failed: the mod DB did not answer for it", ModInstallQueueRules.CardStatus(e, out err));
            Assert.True(err);
            e.Error = null;
            Assert.Equal("Failed: unexpected error", ModInstallQueueRules.CardStatus(e, out err));
            Assert.True(err);

            Assert.Equal("", ModInstallQueueRules.CardStatus(null, out err));
            Assert.False(err);
        }

        [Fact]
        public void CardStatus_FailedUnticked_StillShowsTheFailure()
        {
            QueueEntry e = new QueueEntry { ModId = "carryon", State = QueueEntryState.Failed, Error = "boom", Selected = false };
            Assert.Equal("Failed: boom", ModInstallQueueRules.CardStatus(e, out bool err));
            Assert.True(err);
        }

        [Theory]
        [InlineData(0, "Install selected (0)")]
        [InlineData(3, "Install selected (3)")]
        [InlineData(-1, "Install selected (0)")]
        public void InstallButtonLabel_ShowsCount(int selected, string expected)
        {
            Assert.Equal(expected, ModInstallQueueRules.InstallButtonLabel(selected));
        }
    }
}
