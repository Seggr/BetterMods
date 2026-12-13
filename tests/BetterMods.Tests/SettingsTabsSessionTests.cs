using System.Collections.Generic;
using System.Linq;
using BetterMods.Config;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    public class SettingsTabsSessionTests
    {
        // ---------------------------------------------------------------- helpers

        private const string Plain = "{\"count\": 5, \"name\": \"x\"}";
        private const string Commented = "{\n  \"count\": 5, /* block */\n  // line\n  \"name\": \"x\"\n}";

        private static ModSettingsTab Tab(string modId, params ConfigFileEntry[] files)
        {
            return new ModSettingsTab { ModId = modId, Title = modId.ToUpperInvariant(), Files = files.ToList() };
        }

        private static (ConfigSessionFakes io, SettingsTabsSession session) Session(params (string modId, string file, string text)[] mods)
        {
            ConfigSessionFakes io = new ConfigSessionFakes();
            List<ModSettingsTab> tabs = new List<ModSettingsTab>();
            foreach ((string modId, string file, string text) in mods)
            {
                ConfigFileEntry entry = ConfigSessionFakes.Entry(file);
                if (text != null) io.Files[entry.FullPath] = text;
                tabs.Add(Tab(modId, entry));
            }

            SettingsTabsSession session = new SettingsTabsSession(io.Open, io.Save, io.Logger);
            session.SetTabs(tabs);
            return (io, session);
        }

        private static string OnDisk(ConfigSessionFakes io, string file) => io.Files[ConfigSessionFakes.Dir + file];

        // ---------------------------------------------------------------- lookups

        [Fact]
        public void Find_And_File_CaseInsensitive_UnknownGivesNull()
        {
            (ConfigSessionFakes _, SettingsTabsSession session) = Session(("alpha", "a.json", Plain));

            Assert.Equal("alpha", session.Find("ALPHA").ModId);
            Assert.Null(session.Find("beta"));
            Assert.Null(session.Find(null));
            Assert.Null(session.Find(""));

            Assert.NotNull(session.File("Alpha", 0));
            Assert.Null(session.File("alpha", 1));
            Assert.Null(session.File("alpha", -1));
            Assert.Null(session.File("beta", 0));
            Assert.Null(session.GetFile("beta", 0));
        }

        [Fact]
        public void File_OpenedOnFirstLook_ThenKept()
        {
            (ConfigSessionFakes io, SettingsTabsSession session) = Session(("alpha", "a.json", Plain));
            Assert.Equal(0, io.Opens);

            ConfigFileSession first = session.File("alpha", 0);
            Assert.Equal(1, io.Opens);
            Assert.Same(first, session.File("ALPHA", 0));
            Assert.Equal(1, io.Opens);
        }

        [Fact]
        public void GetTabs_OnePayloadPerTab_NullsSkipped()
        {
            ConfigSessionFakes io = new ConfigSessionFakes();
            SettingsTabsSession session = new SettingsTabsSession(io.Open, io.Save);
            session.SetTabs(new[] { Tab("alpha", ConfigSessionFakes.Entry("a.json")), null, Tab("beta", ConfigSessionFakes.Entry("b.json")) });

            IReadOnlyList<IReadOnlyDictionary<string, object>> tabs = session.GetTabs();
            Assert.Equal(new[] { "alpha", "beta" }, tabs.Select(t => (string)t["modId"]));
            Assert.Equal(new[] { "a.json" }, (string[])tabs[0]["files"]);
            Assert.Equal("ALPHA", tabs[0]["title"]);
        }

        [Fact]
        public void SetTabs_Null_IsAnEmptyList()
        {
            (ConfigSessionFakes _, SettingsTabsSession session) = Session(("alpha", "a.json", Plain));
            session.SetTabs(null);

            Assert.Empty(session.Tabs);
            Assert.Empty(session.GetTabs());
        }

        [Fact]
        public void GetFile_PayloadOfTheFile_AndOfAnUnreadableOne()
        {
            (ConfigSessionFakes _, SettingsTabsSession session) = Session(("alpha", "a.json", Plain), ("beta", "b.json", null));

            IReadOnlyDictionary<string, object> good = session.GetFile("alpha", 0);
            Assert.Equal("a.json", good["fileName"]);
            Assert.Null(good["error"]);
            Assert.Equal(false, good["readOnly"]);
            Assert.Equal(2, ((object[])good["entries"]).Length);

            IReadOnlyDictionary<string, object> bad = session.GetFile("beta", 0);
            Assert.Equal("file not found", bad["error"]);
            Assert.Empty((object[])bad["entries"]);
        }

        // ---------------------------------------------------------------- revision

        [Fact]
        public void Revision_BumpsOnEveryChange()
        {
            ConfigSessionFakes io = new ConfigSessionFakes();
            io.Files[ConfigSessionFakes.Dir + "a.json"] = Plain;
            SettingsTabsSession session = new SettingsTabsSession(io.Open, io.Save);
            Assert.Equal(0, session.Revision);

            session.SetTabs(new[] { Tab("alpha", ConfigSessionFakes.Entry("a.json")) });
            Assert.Equal(1, session.Revision);

            session.Begin();
            Assert.Equal(2, session.Revision);

            session.RemoteServer = true;
            Assert.Equal(3, session.Revision);
            session.RemoteServer = true;
            Assert.Equal(3, session.Revision);
            session.RemoteServer = false;
            Assert.Equal(4, session.Revision);

            // Looking does not count.
            session.GetFile("alpha", 0);
            session.GetTabs();
            Assert.Equal(4, session.Revision);

            Assert.True(session.SetValue("alpha", 0, "count", 6));
            Assert.Equal(5, session.Revision);

            // A rejected value is a change too (its error shows).
            Assert.False(session.SetValue("alpha", 0, "count", true));
            Assert.Equal(6, session.Revision);

            Assert.True(session.Save("alpha", 0, false)["ok"] is bool);
            Assert.Equal(7, session.Revision);

            session.Revert("alpha");
            Assert.Equal(8, session.Revision);
        }

        [Fact]
        public void Revision_UnknownTargetsDoNotBump()
        {
            (ConfigSessionFakes _, SettingsTabsSession session) = Session(("alpha", "a.json", Plain));
            long before = session.Revision;

            Assert.False(session.SetValue("beta", 0, "count", 6));
            Assert.False(session.SetValue("alpha", 3, "count", 6));
            Assert.False(session.SetValue("alpha", 0, "missing", 6));
            Assert.False(session.ResetToDefault("alpha", 0, "count")); // no declared default
            Assert.False((bool)session.Save("beta", 0, false)["ok"]);

            Assert.Equal(before, session.Revision);
        }

        // ---------------------------------------------------------------- SetValue

        [Fact]
        public void SetValue_Rejected_ReasonIsTheSettingsError_ClearedByAGoodValue()
        {
            (ConfigSessionFakes _, SettingsTabsSession session) = Session(("alpha", "a.json", Plain));

            Assert.False(session.SetValue("alpha", 0, "count", "abc"));
            ConfigSettingEdit count = session.File("alpha", 0).FindEdit("count");
            Assert.Equal("not a number (use a dot for decimals)", count.Error);
            Assert.Equal("abc", count.Text);

            Assert.True(session.SetValue("alpha", 0, "count", 7));
            Assert.Null(count.Error);
            Assert.True(session.File("alpha", 0).HasChanges);
        }

        // ---------------------------------------------------------------- Begin / Revert

        [Fact]
        public void Begin_DropsEveryUnsavedEdit()
        {
            (ConfigSessionFakes io, SettingsTabsSession session) = Session(("alpha", "a.json", Plain), ("beta", "b.json", Plain));
            session.SetValue("alpha", 0, "count", 6);
            session.SetValue("beta", 0, "count", 7);
            ConfigFileSession before = session.File("alpha", 0);

            session.Begin();

            ConfigFileSession after = session.File("alpha", 0);
            Assert.NotSame(before, after);
            Assert.False(after.HasChanges);
            Assert.False(session.File("beta", 0).HasChanges);
            Assert.Equal(Plain, OnDisk(io, "a.json"));
        }

        [Fact]
        public void Revert_DropsOnlyThatModsEdits_CaseInsensitive()
        {
            (ConfigSessionFakes _, SettingsTabsSession session) = Session(("alpha", "a.json", Plain), ("beta", "b.json", Plain));
            session.SetValue("alpha", 0, "count", 6);
            session.SetValue("beta", 0, "count", 7);

            session.Revert("ALPHA");

            Assert.False(session.File("alpha", 0).HasChanges);
            Assert.True(session.File("beta", 0).HasChanges);

            long before = session.Revision;
            session.Revert(null);
            Assert.Equal(before + 1, session.Revision);
            Assert.True(session.File("beta", 0).HasChanges);
        }

        // ---------------------------------------------------------------- SetTabs

        [Fact]
        public void SetTabs_ModThatLostItsTab_LosesItsEdits_OthersKept()
        {
            (ConfigSessionFakes _, SettingsTabsSession session) = Session(("alpha", "a.json", Plain), ("beta", "b.json", Plain));
            session.SetValue("alpha", 0, "count", 6);
            session.SetValue("beta", 0, "count", 7);
            ConfigFileSession alpha = session.File("alpha", 0);
            ModSettingsTab alphaTab = session.Find("alpha");
            ModSettingsTab betaTab = session.Find("beta");

            session.SetTabs(new[] { alphaTab });
            Assert.Null(session.File("beta", 0));

            session.SetTabs(new[] { alphaTab, betaTab });
            Assert.Same(alpha, session.File("alpha", 0));
            Assert.True(alpha.HasChanges);
            Assert.False(session.File("beta", 0).HasChanges);
        }

        [Fact]
        public void SetTabs_RebuiltTabWithTheSameFiles_KeepsItsEdits()
        {
            (ConfigSessionFakes _, SettingsTabsSession session) = Session(("alpha", "a.json", Plain));
            session.SetValue("alpha", 0, "count", 6);
            ConfigFileSession before = session.File("alpha", 0);

            session.SetTabs(new[] { Tab("ALPHA", ConfigSessionFakes.Entry("a.json")) });

            Assert.Same(before, session.File("alpha", 0));
            Assert.True(before.HasChanges);
        }

        [Fact]
        public void SetTabs_FilesChanged_SignatureResetsTheEdits()
        {
            (ConfigSessionFakes io, SettingsTabsSession session) = Session(("alpha", "a.json", Plain));
            io.Files[ConfigSessionFakes.Dir + "a2.json"] = Plain;
            session.SetValue("alpha", 0, "count", 6);
            ConfigFileSession before = session.File("alpha", 0);

            // Another file joined the tab.
            session.SetTabs(new[] { Tab("alpha", ConfigSessionFakes.Entry("a.json"), ConfigSessionFakes.Entry("a2.json")) });
            ConfigFileSession widened = session.File("alpha", 0);
            Assert.NotSame(before, widened);
            Assert.False(widened.HasChanges);
            Assert.NotNull(session.File("alpha", 1));

            // The same file, now described by a declaration.
            session.SetValue("alpha", 0, "count", 8);
            session.SetTabs(new[]
            {
                Tab("alpha", ConfigSessionFakes.Entry("a.json", new ConfigDeclaration { File = "a.json" }), ConfigSessionFakes.Entry("a2.json"))
            });
            ConfigFileSession declared = session.File("alpha", 0);
            Assert.NotSame(widened, declared);
            Assert.False(declared.HasChanges);
            Assert.True(declared.Model.Declared);
        }

        // ---------------------------------------------------------------- read-only

        [Fact]
        public void RemoteServer_ServerFileIsReadOnly()
        {
            ConfigSessionFakes io = new ConfigSessionFakes();
            ConfigFileEntry entry = ConfigSessionFakes.Entry("s.json", new ConfigDeclaration
            {
                File = "s.json",
                Side = ConfigSide.Server,
                Entries = new List<ConfigEntry>
                {
                    new ConfigSettingEntry { PathText = "count", Path = ConfigSessionFakes.P("count"), Default = new JValue(1L) }
                }
            });
            io.Files[entry.FullPath] = Plain;
            SettingsTabsSession session = new SettingsTabsSession(io.Open, io.Save);
            session.SetTabs(new[] { Tab("srv", entry) });
            session.RemoteServer = true;

            Assert.False(session.SetValue("srv", 0, "count", 6));
            ConfigSettingEdit count = session.File("srv", 0).FindEdit("count");
            Assert.Equal(SettingsTabsApiRules.ReadOnlyError, count.Error);
            Assert.False(count.Changed);

            Assert.False(session.ResetToDefault("srv", 0, "count"));

            IReadOnlyDictionary<string, object> save = session.Save("srv", 0, true);
            Assert.Equal(false, save["ok"]);
            Assert.Equal(SettingsTabsApiRules.ReadOnlyError + ".", save["status"]);

            Assert.Equal(true, session.GetFile("srv", 0)["readOnly"]);

            session.RemoteServer = false;
            Assert.True(session.ResetToDefault("srv", 0, "count"));
            Assert.True(count.Changed);
        }

        // ---------------------------------------------------------------- Save

        [Fact]
        public void Save_NoChanges_OkFalse_StatusSaysSo()
        {
            (ConfigSessionFakes io, SettingsTabsSession session) = Session(("alpha", "a.json", Plain));

            IReadOnlyDictionary<string, object> result = session.Save("alpha", 0, false);

            Assert.Equal(false, result["ok"]);
            Assert.Equal("No changes to save.", result["status"]);
            Assert.Equal(false, result["needsConfirm"]);
            Assert.Equal(0, result["commentsLost"]);
            Assert.Equal(0, io.Saves);
        }

        [Fact]
        public void Save_UnknownOrUnreadable_OkFalse()
        {
            (ConfigSessionFakes _, SettingsTabsSession session) = Session(("alpha", "a.json", Plain), ("beta", "b.json", null));

            Assert.Equal("Unknown mod or file.", session.Save("gamma", 0, false)["status"]);
            Assert.Equal("Unknown mod or file.", session.Save("alpha", 5, false)["status"]);

            IReadOnlyDictionary<string, object> unreadable = session.Save("beta", 0, false);
            Assert.Equal(false, unreadable["ok"]);
            Assert.Equal("Could not open this file: file not found", unreadable["status"]);
        }

        [Fact]
        public void Save_Invalid_OkFalse_StatusAndSettingError()
        {
            (ConfigSessionFakes io, SettingsTabsSession session) = Session(("alpha", "a.json", Plain));
            session.SetValue("alpha", 0, "count", "abc");

            IReadOnlyDictionary<string, object> result = session.Save("alpha", 0, true);

            Assert.Equal(false, result["ok"]);
            Assert.Equal("1 value needs fixing; nothing was saved.", result["status"]);
            Assert.NotNull(session.File("alpha", 0).FindEdit("count").Error);
            Assert.Equal(Plain, OnDisk(io, "a.json"));
        }

        [Fact]
        public void Save_Plain_Writes_AndRereads()
        {
            (ConfigSessionFakes io, SettingsTabsSession session) = Session(("alpha", "a.json", Plain));
            session.SetValue("alpha", 0, "count", 6);

            IReadOnlyDictionary<string, object> result = session.Save("alpha", 0, false);

            Assert.Equal(true, result["ok"]);
            Assert.Equal(ConfigFileSession.SavedText(ConfigApplies.NextWorldLoad), result["status"]);
            Assert.Equal(false, result["needsConfirm"]);
            Assert.Equal(6L, JObject.Parse(OnDisk(io, "a.json"))["count"].Value<long>());
            Assert.False(session.File("alpha", 0).HasChanges);
        }

        [Fact]
        public void Save_CommentLoss_NeedsConfirm_ThenAllowCommentLoss_Writes()
        {
            (ConfigSessionFakes io, SettingsTabsSession session) = Session(("alpha", "a.json", Commented));
            Assert.True(session.SetValue("alpha", 0, "count", 6));

            IReadOnlyDictionary<string, object> ask = session.Save("alpha", 0, allowCommentLoss: false);

            Assert.Equal(false, ask["ok"]);
            Assert.Equal(true, ask["needsConfirm"]);
            Assert.Equal(2, ask["commentsLost"]);
            Assert.Equal(ConfigFileSession.CommentLossQuestion(2), ask["status"]);
            Assert.Equal(Commented, OnDisk(io, "a.json"));
            Assert.Equal(0, io.Saves);
            Assert.True(session.File("alpha", 0).HasChanges);

            IReadOnlyDictionary<string, object> confirmed = session.Save("alpha", 0, allowCommentLoss: true);

            Assert.Equal(true, confirmed["ok"]);
            Assert.Equal(false, confirmed["needsConfirm"]);
            Assert.Equal(0, confirmed["commentsLost"]);
            Assert.Equal(ConfigFileSession.SavedText(ConfigApplies.NextWorldLoad), confirmed["status"]);
            Assert.Equal(1, io.Saves);
            Assert.Equal(6L, JObject.Parse(OnDisk(io, "a.json"))["count"].Value<long>());
            Assert.DoesNotContain("block", OnDisk(io, "a.json"));
            Assert.False(session.File("alpha", 0).HasChanges);
        }

        [Fact]
        public void Save_ConfirmChecksTheFileAgain()
        {
            (ConfigSessionFakes io, SettingsTabsSession session) = Session(("alpha", "a.json", Commented));
            session.SetValue("alpha", 0, "name", "y");
            Assert.Equal(true, session.Save("alpha", 0, false)["needsConfirm"]);

            // The mod dropped the setting between the question and the answer.
            io.Files[ConfigSessionFakes.Dir + "a.json"] = "{\"count\": 5}";
            IReadOnlyDictionary<string, object> confirmed = session.Save("alpha", 0, true);

            Assert.Equal(false, confirmed["ok"]);
            Assert.Equal("no longer in the file", session.File("alpha", 0).FindEdit("name").Error);
            Assert.Equal("{\"count\": 5}", OnDisk(io, "a.json"));
        }

        [Fact]
        public void Save_WriteFails_OkFalse_StatusSaysWhy()
        {
            (ConfigSessionFakes io, SettingsTabsSession session) = Session(("alpha", "a.json", Plain));
            session.SetValue("alpha", 0, "count", 6);
            io.FailSave = "disk full";

            IReadOnlyDictionary<string, object> result = session.Save("alpha", 0, false);

            Assert.Equal(false, result["ok"]);
            Assert.Equal("Could not save: disk full", result["status"]);
            Assert.True(session.File("alpha", 0).HasChanges);
        }
    }
}
