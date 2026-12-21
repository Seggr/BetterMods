using System.Collections.Generic;
using System.Linq;
using BetterMods.Config;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    public class ConfigFileSessionTests
    {
        // ---------------------------------------------------------------- helpers

        private const string Plain = "{\"count\": 5, \"name\": \"x\", \"on\": true}";

        // Two comments between object members: the reader drops both.
        private const string Commented = "{\n  \"count\": 5, /* block */\n  // line\n  \"name\": \"x\"\n}";

        private static (ConfigSessionFakes io, ConfigFileSession file) Opened(string text, ConfigDeclaration declaration = null, string name = "a.json")
        {
            ConfigSessionFakes io = new ConfigSessionFakes();
            ConfigFileEntry entry = ConfigSessionFakes.Entry(name, declaration);
            io.Files[entry.FullPath] = text;

            ConfigFileSession file = new ConfigFileSession(entry);
            file.Reopen(io.Open, io.Logger);
            Assert.NotNull(file.Document);
            return (io, file);
        }

        private static ConfigDeclaration Declaration(ConfigApplies applies = ConfigApplies.NextWorldLoad, ConfigSide side = ConfigSide.Both, params ConfigEntry[] entries)
        {
            return new ConfigDeclaration { File = "a.json", Applies = applies, Side = side, Entries = entries.ToList() };
        }

        private static ConfigSettingEntry Ranged(string path, double min, double max)
        {
            return new ConfigSettingEntry { PathText = path, Path = ConfigSessionFakes.P(path), Min = min, Max = max, Control = ConfigControl.Number };
        }

        private static List<ConfigPage> TwoPages(int firstCount, int secondCount)
        {
            return new List<ConfigPage>
            {
                new ConfigPage { Title = "1", FirstSetting = 0, SettingCount = firstCount },
                new ConfigPage { Title = "2", FirstSetting = firstCount, SettingCount = secondCount }
            };
        }

        // ---------------------------------------------------------------- Reopen

        [Fact]
        public void Reopen_Success_ReadsDocumentModelAndOneEditPerSetting()
        {
            (ConfigSessionFakes _, ConfigFileSession file) = Opened(Plain);

            Assert.Null(file.OpenError);
            Assert.NotNull(file.Model);
            Assert.Equal(3, file.Edits.Count);
            Assert.Equal(new[] { "count", "name", "on" }, file.Edits.Select(e => e.Setting.Path.ToString()));
            Assert.Equal(5L, file.Edits[0].Original.Value<long>());
            Assert.False(file.HasChanges);
            Assert.Same(file.Edits[1], file.FindEdit("name"));
            Assert.Null(file.FindEdit("missing"));
            Assert.Null(file.FindEdit(null));
        }

        [Fact]
        public void Reopen_DropsUnsavedEdits_AndReadsTheFileAsItIsNow()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);
            file.FindEdit("count").Text = "9";
            Assert.True(file.HasChanges);

            io.Files[file.Entry.FullPath] = "{\"count\": 7}";
            file.Reopen(io.Open);

            Assert.False(file.HasChanges);
            Assert.Single(file.Edits);
            Assert.Equal("7", file.FindEdit("count").Text);
        }

        [Fact]
        public void Reopen_OpenFails_LeavesDocumentNullAndOpenErrorSet()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);
            io.FailNextOpen = "access denied";

            file.Reopen(io.Open);

            Assert.Null(file.Document);
            Assert.Null(file.Model);
            Assert.Empty(file.Edits);
            Assert.Equal("access denied", file.OpenError);
        }

        [Fact]
        public void Reopen_NoErrorText_OrNullOpener_SaysUnknownError()
        {
            ConfigFileSession file = new ConfigFileSession(ConfigSessionFakes.Entry("a.json"));

            file.Reopen(null);
            Assert.Equal("unknown error", file.OpenError);

            file.Reopen((ConfigFileEntry e, out ConfigDocument d, out ConfigDisplayModel m, out string err) =>
            {
                d = null;
                m = null;
                err = "";
                return false;
            });
            Assert.Equal("unknown error", file.OpenError);

            // An opener that claims success but hands back no document is a failure too.
            file.Reopen((ConfigFileEntry e, out ConfigDocument d, out ConfigDisplayModel m, out string err) =>
            {
                d = null;
                m = new ConfigDisplayModel();
                err = null;
                return true;
            });
            Assert.Null(file.Document);
            Assert.Equal("unknown error", file.OpenError);
        }

        [Fact]
        public void Reopen_OpenerThrows_CaughtAndLogged()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);
            io.ThrowOnOpen = true;

            file.Reopen(io.Open, io.Logger);

            Assert.Null(file.Document);
            Assert.Empty(file.Edits);
            Assert.Equal("open boom", file.OpenError);
            Assert.Contains(io.Log, l => l == "could not open a.json: open boom");
        }

        // ---------------------------------------------------------------- PlanSave

        [Fact]
        public void PlanSave_NothingChanged_NoChanges_AndClearsOldErrors()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);
            file.Edits[0].Error = "old";
            int opens = io.Opens;

            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: true);

            Assert.Equal(ConfigSaveStep.NoChanges, plan.Step);
            Assert.Null(plan.Fresh);
            Assert.Null(file.Edits[0].Error);
            Assert.Equal("No changes to save.", file.Status);
            Assert.Equal(ConfigStatusKind.Neutral, file.StatusKind);
            Assert.Equal(opens, io.Opens);
        }

        [Fact]
        public void PlanSave_ReadAgainFails_ReadFailed_WithTheReason()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);
            file.FindEdit("count").Text = "6";
            io.FailNextOpen = "locked";

            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: true);

            Assert.Equal(ConfigSaveStep.ReadFailed, plan.Step);
            Assert.Equal("Could not read the file again: locked. Nothing was saved.", file.Status);
            Assert.Equal(ConfigStatusKind.Error, file.StatusKind);
        }

        [Fact]
        public void PlanSave_NullOpener_ReadFailed_UnknownError()
        {
            (ConfigSessionFakes _, ConfigFileSession file) = Opened(Plain);
            file.FindEdit("count").Text = "6";

            ConfigSavePlan plan = file.PlanSave(null, askAboutComments: true);

            Assert.Equal(ConfigSaveStep.ReadFailed, plan.Step);
            Assert.Equal("Could not read the file again: unknown error. Nothing was saved.", file.Status);
        }

        [Fact]
        public void PlanSave_OpenerThrows_ReadFailed_NeverThrows()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);
            file.FindEdit("count").Text = "6";
            io.ThrowOnOpen = true;

            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: true);

            Assert.Equal(ConfigSaveStep.ReadFailed, plan.Step);
            Assert.Equal("Could not save: open boom", file.Status);
            Assert.Equal(ConfigStatusKind.Error, file.StatusKind);
        }

        [Fact]
        public void PlanSave_InvalidValue_Invalid_ErrorUnderTheSetting()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);
            file.FindEdit("count").Text = "abc";

            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: true);

            Assert.Equal(ConfigSaveStep.Invalid, plan.Step);
            Assert.Null(plan.Fresh);
            Assert.False(string.IsNullOrEmpty(file.FindEdit("count").Error));
            Assert.Equal("1 value needs fixing; nothing was saved.", file.Status);
            Assert.Equal(ConfigStatusKind.Error, file.StatusKind);
        }

        [Fact]
        public void PlanSave_OutOfDeclaredRange_RefusedNotClamped()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain, Declaration(ConfigApplies.NextWorldLoad, ConfigSide.Both, Ranged("count", 0, 10)));
            file.FindEdit("count").Text = "11";

            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: true);

            Assert.Equal(ConfigSaveStep.Invalid, plan.Step);
            Assert.Equal("must be between 0 and 10", file.FindEdit("count").Error);
        }

        [Fact]
        public void PlanSave_SettingGoneFromTheFile_Invalid_CountsEveryBadValue()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);
            file.FindEdit("count").Text = "abc";
            file.FindEdit("name").Text = "renamed";
            io.Files[file.Entry.FullPath] = "{\"count\": 5, \"on\": true}";

            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: true);

            Assert.Equal(ConfigSaveStep.Invalid, plan.Step);
            Assert.Equal("no longer in the file", file.FindEdit("name").Error);
            Assert.Equal("2 values need fixing; nothing was saved.", file.Status);
        }

        [Fact]
        public void PlanSave_CommentsWouldBeLost_NeedsConfirm_WithCountAndWrites_StatusUntouched()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Commented);
            file.SetStatus("before", ConfigStatusKind.Warning);
            file.FindEdit("count").Text = "6";

            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: true);

            Assert.Equal(ConfigSaveStep.NeedsConfirm, plan.Step);
            Assert.NotNull(plan.Fresh);
            Assert.Equal(2, plan.CommentsLost);
            Assert.Single(plan.Writes);
            Assert.Same(file.FindEdit("count"), plan.Writes[0].Key);
            Assert.Equal(6L, plan.Writes[0].Value.Value<long>());
            Assert.Equal("before", file.Status);
            Assert.Equal(ConfigStatusKind.Warning, file.StatusKind);
        }

        [Fact]
        public void PlanSave_CommentsWouldBeLost_NotAsked_Ready()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Commented);
            file.FindEdit("count").Text = "6";

            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: false);

            Assert.Equal(ConfigSaveStep.Ready, plan.Step);
            Assert.Equal(0, plan.CommentsLost);
        }

        [Fact]
        public void PlanSave_Valid_Ready_AgainstTheFreshFile_WritesNothing()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);
            file.FindEdit("count").Text = "6";
            string onDisk = "{\"count\": 5, \"name\": \"changed by the mod\", \"on\": true}";
            io.Files[file.Entry.FullPath] = onDisk;

            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: true);

            Assert.Equal(ConfigSaveStep.Ready, plan.Step);
            Assert.Equal("changed by the mod", (string)plan.Fresh.Root["name"]);
            Assert.Single(plan.Writes);
            Assert.Equal(onDisk, io.Files[file.Entry.FullPath]);
            Assert.Equal(0, io.Saves);
        }

        // ---------------------------------------------------------------- Commit

        [Fact]
        public void Commit_NoUsablePlan_NothingSaved()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);

            Assert.False(file.Commit(null, io.Save, io.Open));
            Assert.Equal("Nothing was saved.", file.Status);
            Assert.Equal(ConfigStatusKind.Neutral, file.StatusKind);

            Assert.False(file.Commit(new ConfigSavePlan { Step = ConfigSaveStep.Invalid, Fresh = file.Document }, io.Save, io.Open));
            Assert.False(file.Commit(new ConfigSavePlan { Step = ConfigSaveStep.Ready, Fresh = null }, io.Save, io.Open));
            Assert.Equal(0, io.Saves);
        }

        [Fact]
        public void Commit_DocumentRefusesAWrite_NothingWritten_ErrorUnderTheSetting()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);
            ConfigSettingEdit count = file.FindEdit("count");
            ConfigDocument fresh = ConfigDocument.Parse(Plain, out _);
            ConfigSavePlan plan = new ConfigSavePlan
            {
                Step = ConfigSaveStep.Ready,
                Fresh = fresh,
                Writes = new List<KeyValuePair<ConfigSettingEdit, JToken>> { new KeyValuePair<ConfigSettingEdit, JToken>(count, new JValue("text")) }
            };

            Assert.False(file.Commit(plan, io.Save, io.Open));

            Assert.False(string.IsNullOrEmpty(count.Error));
            Assert.Equal("1 value needs fixing; nothing was saved.", file.Status);
            Assert.Equal(ConfigStatusKind.Error, file.StatusKind);
            Assert.Equal(0, io.Saves);
            Assert.Equal(Plain, io.Files[file.Entry.FullPath]);
        }

        [Fact]
        public void Commit_SaveFails_StatusSaysWhy_EditsKept()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);
            file.FindEdit("count").Text = "6";
            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: true);
            io.FailSave = "disk full";

            Assert.False(file.Commit(plan, io.Save, io.Open));

            Assert.Equal("Could not save: disk full", file.Status);
            Assert.Equal(ConfigStatusKind.Error, file.StatusKind);
            Assert.True(file.HasChanges);
            Assert.Equal(Plain, io.Files[file.Entry.FullPath]);
        }

        [Fact]
        public void Commit_NullSaver_UnknownError()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);
            file.FindEdit("count").Text = "6";
            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: true);

            Assert.False(file.Commit(plan, null, io.Open));
            Assert.Equal("Could not save: unknown error", file.Status);
        }

        [Fact]
        public void Commit_SaverThrows_CaughtAndLogged()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);
            file.FindEdit("count").Text = "6";
            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: true);
            io.ThrowOnSave = true;

            Assert.False(file.Commit(plan, io.Save, io.Open, io.Logger));
            Assert.Equal("Could not save: save boom", file.Status);
            Assert.Contains(io.Log, l => l == "saving failed: save boom");
        }

        [Fact]
        public void Commit_Success_WritesKeepsTheModsChange_RereadsAndSaysWhenItApplies()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain);
            file.FindEdit("count").Text = "6";
            io.Files[file.Entry.FullPath] = "{\"count\": 5, \"name\": \"changed by the mod\", \"on\": true}";
            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: true);
            ConfigDocument before = file.Document;

            Assert.True(file.Commit(plan, io.Save, io.Open));

            Assert.Equal(1, io.Saves);
            JObject written = JObject.Parse(io.Files[file.Entry.FullPath]);
            Assert.Equal(6L, written["count"].Value<long>());
            Assert.Equal("changed by the mod", (string)written["name"]);

            Assert.NotSame(before, file.Document);
            Assert.False(file.HasChanges);
            Assert.Equal("6", file.FindEdit("count").Text);
            Assert.Equal("changed by the mod", file.FindEdit("name").Text);
            Assert.Equal(ConfigFileSession.SavedText(ConfigApplies.NextWorldLoad), file.Status);
            Assert.Equal(ConfigStatusKind.Success, file.StatusKind);
        }

        [Fact]
        public void Commit_Success_LiveFile_SaysTheModAppliesIt()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Plain, Declaration(ConfigApplies.Live));
            file.FindEdit("on").Value = new JValue(false);
            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: true);

            Assert.True(file.Commit(plan, io.Save, io.Open));
            Assert.Equal("Saved. This mod applies the changes while it runs.", file.Status);
        }

        [Fact]
        public void Commit_AfterNeedsConfirm_Writes()
        {
            (ConfigSessionFakes io, ConfigFileSession file) = Opened(Commented);
            file.FindEdit("count").Text = "6";
            ConfigSavePlan plan = file.PlanSave(io.Open, askAboutComments: true);
            Assert.Equal(ConfigSaveStep.NeedsConfirm, plan.Step);

            Assert.True(file.Commit(plan, io.Save, io.Open));
            Assert.Equal(6L, JObject.Parse(io.Files[file.Entry.FullPath])["count"].Value<long>());
        }

        [Fact]
        public void Commit_SavedLine_GetsThePlan_AndNullIsTheUsualLine()
        {
            const string Usual = "Saved. Changes take effect the next time a world loads.";
            (ConfigSessionFakes io, ConfigFileSession mod) = Opened(Plain);
            Assert.Null(mod.SavedLine);
            Assert.All(mod.Edits, e => Assert.Null(e.Setting.Check));

            ConfigFileSession own = new ConfigFileSession(mod.Entry) { SavedLine = plan => plan.Writes.Count + " saved" };
            ConfigFileSession silent = new ConfigFileSession(mod.Entry) { SavedLine = _ => null };

            foreach ((ConfigFileSession file, string count, string expected) in new[] { (mod, "6", Usual), (own, "7", "1 saved"), (silent, "8", Usual) })
            {
                file.Reopen(io.Open);
                file.FindEdit("count").Text = count;
                Assert.True(file.Commit(file.PlanSave(io.Open, askAboutComments: true), io.Save, io.Open));
                Assert.Equal(expected, file.Status);
                Assert.Equal(ConfigStatusKind.Success, file.StatusKind);
            }

            // Not used when nothing was saved.
            io.FailSave = "disk full";
            own.FindEdit("count").Text = "9";
            Assert.False(own.Commit(own.PlanSave(io.Open, askAboutComments: true), io.Save, io.Open));
            Assert.Equal("Could not save: disk full", own.Status);
        }

        [Fact]
        public void SavedText_BothLines()
        {
            Assert.Equal("Saved. Changes take effect the next time a world loads.", ConfigFileSession.SavedText(ConfigApplies.NextWorldLoad));
            Assert.Equal("Saved. This mod applies the changes while it runs.", ConfigFileSession.SavedText(ConfigApplies.Live));
        }

        // ---------------------------------------------------------------- read-only

        [Fact]
        public void IsReadOnly_OnlyServerFilesOnARemoteServer()
        {
            (ConfigSessionFakes _, ConfigFileSession server) = Opened(Plain, Declaration(side: ConfigSide.Server));
            (ConfigSessionFakes _, ConfigFileSession both) = Opened(Plain);

            Assert.True(server.IsReadOnly(true));
            Assert.False(server.IsReadOnly(false));
            Assert.False(both.IsReadOnly(true));
            Assert.False(new ConfigFileSession(ConfigSessionFakes.Entry("x.json")).IsReadOnly(true));
        }

        // ---------------------------------------------------------------- FirstErrorPage

        [Fact]
        public void FirstErrorPage_NotPaged_MinusOne()
        {
            (ConfigSessionFakes _, ConfigFileSession file) = Opened(Plain);
            file.Edits[2].Error = "bad";

            file.Pages = null;
            Assert.Equal(-1, file.FirstErrorPage());

            file.Pages = new List<ConfigPage> { new ConfigPage { FirstSetting = 0, SettingCount = 3 } };
            Assert.Equal(-1, file.FirstErrorPage());
        }

        [Fact]
        public void FirstErrorPage_PageOfTheFirstSettingWithAnError()
        {
            (ConfigSessionFakes _, ConfigFileSession file) = Opened(Plain);
            file.Pages = TwoPages(2, 1);

            Assert.Equal(-1, file.FirstErrorPage());

            file.Edits[2].Error = "bad";
            Assert.Equal(1, file.FirstErrorPage());

            file.Edits[1].Error = "also bad";
            Assert.Equal(0, file.FirstErrorPage());

            file.Edits[1].Error = "";
            Assert.Equal(1, file.FirstErrorPage());
        }

        // ---------------------------------------------------------------- CommentLossQuestion

        [Fact]
        public void CommentLossQuestion_SingularPluralAndAtLeastOne()
        {
            Assert.StartsWith("Saving will remove 1 comment from this file.\n\n", ConfigFileSession.CommentLossQuestion(1));
            Assert.StartsWith("Saving will remove 3 comments from this file.\n\n", ConfigFileSession.CommentLossQuestion(3));
            Assert.StartsWith("Saving will remove 1 comment from this file.", ConfigFileSession.CommentLossQuestion(0));
            Assert.StartsWith("Saving will remove 1 comment from this file.", ConfigFileSession.CommentLossQuestion(-4));
            Assert.EndsWith("Every value, and comments inside lists, are kept.", ConfigFileSession.CommentLossQuestion(2));
            Assert.All(ConfigFileSession.CommentLossQuestion(5), c => Assert.True(c < 128));
        }
    }
}
