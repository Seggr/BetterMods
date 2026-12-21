using System;
using System.Collections.Generic;
using BetterMods.Localization;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>How a status line reads: plain, a success, a warning or an error.</summary>
    public enum ConfigStatusKind
    {
        Neutral,
        Success,
        Warning,
        Error
    }

    /// <summary>Reads a config file for editing (<c>ConfigCatalog.TryOpen</c> in the game). Must not throw.</summary>
    public delegate bool ConfigOpenFile(ConfigFileEntry entry, out ConfigDocument document, out ConfigDisplayModel model, out string error);

    /// <summary>Writes an edited document over its file, atomically (<c>ConfigCatalog.Save</c> in the game). Must not throw.</summary>
    public delegate bool ConfigSaveFile(ConfigFileEntry entry, ConfigDocument document, out string error);

    /// <summary>Stores only the checked values that changed, in one go. False with an error when they were not saved. Must not throw.</summary>
    public delegate bool ConfigSaveValues(IReadOnlyList<KeyValuePair<ConfigSettingEdit, JToken>> writes, out string error);

    /// <summary>Settings that live somewhere else than in a <c>ModConfig</c> file of their own (<see cref="ConfigFileGroup.Store"/>).</summary>
    public sealed class ConfigValueStore
    {
        public ConfigOpenFile Open { get; init; }

        public ConfigSaveValues Save { get; init; }

        /// <summary>The status line after a save, by what it wrote.</summary>
        public Func<ConfigSavePlan, string> SavedText { get; init; }
    }

    /// <summary>Where a Save got to before it wrote anything (<see cref="ConfigFileSession.PlanSave"/>).</summary>
    public enum ConfigSaveStep
    {
        /// <summary>Nothing changed; the status says so.</summary>
        NoChanges,

        /// <summary>The file could not be read again; nothing was saved, the status says why.</summary>
        ReadFailed,

        /// <summary>At least one changed value is not valid; each says why in its <see cref="ConfigSettingEdit.Error"/>.</summary>
        Invalid,

        /// <summary>Everything is valid, but writing drops comments: ask first (<see cref="ConfigSavePlan.CommentsLost"/>).</summary>
        NeedsConfirm,

        /// <summary>Everything is valid: <see cref="ConfigFileSession.Commit"/> may write.</summary>
        Ready
    }

    /// <summary>What <see cref="ConfigFileSession.PlanSave"/> found: the fresh document and the checked values to write into it.</summary>
    public sealed class ConfigSavePlan
    {
        public ConfigSaveStep Step { get; init; }

        /// <summary>The file as it is on disk now; null unless the step is <see cref="ConfigSaveStep.NeedsConfirm"/> or <see cref="ConfigSaveStep.Ready"/>.</summary>
        public ConfigDocument Fresh { get; init; }

        public IReadOnlyList<KeyValuePair<ConfigSettingEdit, JToken>> Writes { get; init; } = new List<KeyValuePair<ConfigSettingEdit, JToken>>();

        /// <summary>How many comments writing would drop (at least 1 when the step is <see cref="ConfigSaveStep.NeedsConfirm"/>).</summary>
        public int CommentsLost { get; init; }
    }

    /// <summary>
    /// The edit state of one config file: the document as read, its display model, one
    /// <see cref="ConfigSettingEdit"/> per setting, the status line and the paging the editor last used.
    /// Shared by every surface that edits config files - the config editor (<c>Gui\ConfigEditor</c>: the menu
    /// screen, the in-game dialog, the Settings window's mod tabs) and the public settings API
    /// (<c>Api\SettingsTabsApi</c>) - so reading, validation, the comment-loss check and the atomic write
    /// exist once.
    /// <para>
    /// Pure: the file IO comes in as <see cref="ConfigOpenFile"/> / <see cref="ConfigSaveFile"/>. Never throws.
    /// </para>
    /// </summary>
    public sealed class ConfigFileSession
    {
        public ConfigFileSession(ConfigFileEntry entry)
        {
            Entry = entry;
        }

        public ConfigFileEntry Entry { get; }

        /// <summary>Gives the status line after a save; null is <see cref="SavedText"/> (every mod's file).</summary>
        public Func<ConfigSavePlan, string> SavedLine { get; init; }

        /// <summary>The document as last read; null when it could not be opened.</summary>
        public ConfigDocument Document { get; private set; }

        public ConfigDisplayModel Model { get; private set; }

        /// <summary>Why the file could not be opened, or null.</summary>
        public string OpenError { get; private set; }

        /// <summary>One per setting of <see cref="Model"/>, in display order.</summary>
        public List<ConfigSettingEdit> Edits { get; private set; } = new List<ConfigSettingEdit>();

        public string Status { get; private set; }

        public ConfigStatusKind StatusKind { get; private set; }

        /// <summary>The editor's pages of the last composition (one page for a file that fits); null before.</summary>
        public List<ConfigPage> Pages { get; set; }

        /// <summary>The editor's page on show. Kept across recomposes and saves; clamped to <see cref="Pages"/>.</summary>
        public int PageIndex { get; set; }

        /// <summary>The "this file is paged" line went to the log already (once per file per editor).</summary>
        public bool PagingLogged { get; set; }

        /// <summary>True when any setting no longer shows what the file had.</summary>
        public bool HasChanges
        {
            get
            {
                foreach (ConfigSettingEdit edit in Edits)
                {
                    if (edit.Changed) return true;
                }

                return false;
            }
        }

        /// <summary>
        /// Server-side files are read-only in game on a multiplayer server (<paramref name="remoteServer"/>):
        /// the server reads its own copy. The side comes from the mod's declaration; an undeclared file is
        /// <see cref="ConfigSide.Both"/> and stays editable.
        /// </summary>
        public bool IsReadOnly(bool remoteServer)
        {
            return remoteServer && Model != null && Model.Side == ConfigSide.Server;
        }

        public void SetStatus(string text, ConfigStatusKind kind)
        {
            Status = text;
            StatusKind = kind;
        }

        /// <summary>The edit of the setting at <paramref name="path"/> (its canonical text, <see cref="ConfigPath.ToString"/>), or null.</summary>
        public ConfigSettingEdit FindEdit(string path)
        {
            if (path == null) return null;
            foreach (ConfigSettingEdit edit in Edits)
            {
                if (string.Equals(edit.Setting?.Path?.ToString(), path, StringComparison.Ordinal)) return edit;
            }

            return null;
        }

        /// <summary>
        /// (Re)reads the file: document, display model and a fresh edit per setting - every unsaved edit
        /// is dropped. Never throws; a failure leaves <see cref="Document"/> null and <see cref="OpenError"/> set.
        /// </summary>
        public void Reopen(ConfigOpenFile open, Action<string> log = null)
        {
            Document = null;
            Model = null;
            OpenError = null;
            Edits = new List<ConfigSettingEdit>();

            try
            {
                ConfigDocument document = null;
                ConfigDisplayModel model = null;
                string error = null;
                if (open == null || !open(Entry, out document, out model, out error) || document == null || model == null)
                {
                    OpenError = string.IsNullOrEmpty(error) ? Tr.T("unknown error") : error;
                    return;
                }

                Document = document;
                Model = model;

                foreach (ConfigDisplayItem item in model.Items)
                {
                    if (item is ConfigDisplaySetting setting) Edits.Add(new ConfigSettingEdit(setting, document.Get(setting.Path)));
                }
            }
            catch (Exception e)
            {
                Document = null;
                Model = null;
                Edits = new List<ConfigSettingEdit>();
                OpenError = e.Message;
                log?.Invoke("could not open " + (Entry?.FileName ?? "a config file") + ": " + e.Message);
            }
        }

        /// <summary>
        /// Save, first half: every changed value is checked against a fresh read of the file - the file as
        /// it is on disk now, so a change the mod made since the edit started survives. Clears the old
        /// errors; sets the status for every step but <see cref="ConfigSaveStep.NeedsConfirm"/> and
        /// <see cref="ConfigSaveStep.Ready"/>. Writes nothing. With <paramref name="askAboutComments"/> false
        /// a comment loss is no reason to stop (the step is <see cref="ConfigSaveStep.Ready"/>).
        /// The caller has checked the file is open and not read-only. Never throws.
        /// </summary>
        public ConfigSavePlan PlanSave(ConfigOpenFile open, bool askAboutComments)
        {
            try
            {
                foreach (ConfigSettingEdit edit in Edits) edit.Error = null;

                List<ConfigSettingEdit> changed = new List<ConfigSettingEdit>();
                foreach (ConfigSettingEdit edit in Edits)
                {
                    if (edit.Changed) changed.Add(edit);
                }

                if (changed.Count == 0)
                {
                    SetStatus(Tr.T("No changes to save."), ConfigStatusKind.Neutral);
                    return new ConfigSavePlan { Step = ConfigSaveStep.NoChanges };
                }

                ConfigDocument fresh = null;
                string openError = null;
                bool opened = open != null && open(Entry, out fresh, out _, out openError);
                if (!opened || fresh == null)
                {
                    SetStatus(Tr.T("Could not read the file again: {0}. Nothing was saved.", openError ?? Tr.T("unknown error")), ConfigStatusKind.Error);
                    return new ConfigSavePlan { Step = ConfigSaveStep.ReadFailed };
                }

                int invalid = 0;
                List<KeyValuePair<ConfigSettingEdit, JToken>> writes = new List<KeyValuePair<ConfigSettingEdit, JToken>>();
                foreach (ConfigSettingEdit edit in changed)
                {
                    JToken existing = fresh.Get(edit.Setting.Path);
                    if (existing == null)
                    {
                        edit.Error = Tr.T("no longer in the file"); // tr: follows the name of a setting and a colon
                        invalid++;
                        continue;
                    }

                    if (!edit.TryGetValue(existing, out JToken value, out string error))
                    {
                        edit.Error = error ?? Tr.T("not a valid value");
                        invalid++;
                        continue;
                    }

                    writes.Add(new KeyValuePair<ConfigSettingEdit, JToken>(edit, value));
                }

                if (invalid > 0)
                {
                    SetStatus(NeedsFixing(invalid), ConfigStatusKind.Error);
                    return new ConfigSavePlan { Step = ConfigSaveStep.Invalid };
                }

                if (askAboutComments && fresh.CommentsDropped)
                {
                    return new ConfigSavePlan
                    {
                        Step = ConfigSaveStep.NeedsConfirm,
                        Fresh = fresh,
                        Writes = writes,
                        CommentsLost = Math.Max(1, fresh.CommentsInText - fresh.CommentsKept)
                    };
                }

                return new ConfigSavePlan { Step = ConfigSaveStep.Ready, Fresh = fresh, Writes = writes };
            }
            catch (Exception e)
            {
                SetStatus(Tr.T("Could not save: {0}", e.Message), ConfigStatusKind.Error);
                return new ConfigSavePlan { Step = ConfigSaveStep.ReadFailed };
            }
        }

        /// <summary>
        /// Save, second half (a plan at <see cref="ConfigSaveStep.Ready"/> or <see cref="ConfigSaveStep.NeedsConfirm"/>):
        /// writes the checked values into the fresh document, saves it with <paramref name="save"/> and
        /// re-reads the file so the edits show exactly what is on disk. True when the file was written; the
        /// status says how it went either way. A value the document refuses (its error under the setting)
        /// writes nothing. Never throws.
        /// </summary>
        public bool Commit(ConfigSavePlan plan, ConfigSaveFile save, ConfigOpenFile open, Action<string> log = null)
        {
            try
            {
                if (plan?.Fresh == null || (plan.Step != ConfigSaveStep.Ready && plan.Step != ConfigSaveStep.NeedsConfirm))
                {
                    SetStatus(Tr.T("Nothing was saved."), ConfigStatusKind.Neutral);
                    return false;
                }

                int failed = 0;
                foreach (KeyValuePair<ConfigSettingEdit, JToken> write in plan.Writes)
                {
                    if (plan.Fresh.TrySet(write.Key.Setting.Path, write.Value, out string error)) continue;

                    write.Key.Error = error ?? Tr.T("could not be written");
                    failed++;
                }

                // The fresh document is thrown away: the file on disk is untouched.
                if (failed > 0)
                {
                    SetStatus(NeedsFixing(failed), ConfigStatusKind.Error);
                    return false;
                }

                string saveError = null;
                if (save == null || !save(Entry, plan.Fresh, out saveError))
                {
                    SetStatus(Tr.T("Could not save: {0}", saveError ?? Tr.T("unknown error")), ConfigStatusKind.Error);
                    return false;
                }

                ConfigApplies applies = Model?.Applies ?? ConfigApplies.NextWorldLoad;
                Reopen(open, log);
                SetStatus(SavedLine?.Invoke(plan) ?? SavedText(applies), ConfigStatusKind.Success);
                return true;
            }
            catch (Exception e)
            {
                log?.Invoke("saving failed: " + e.Message);
                SetStatus(Tr.T("Could not save: {0}", e.Message), ConfigStatusKind.Error);
                return false;
            }
        }

        /// <summary>
        /// The page (of <see cref="Pages"/>) holding the first setting with an error, or -1 when there is
        /// none or the file is not paged.
        /// </summary>
        public int FirstErrorPage()
        {
            if (Pages == null || Pages.Count < 2) return -1;

            for (int i = 0; i < Edits.Count; i++)
            {
                if (!string.IsNullOrEmpty(Edits[i].Error)) return ConfigPaging.PageOfSetting(Pages, i);
            }

            return -1;
        }

        /// <summary>
        /// The status after a save. A "live" file is one the mod itself re-reads while running (declared;
        /// BetterMods never reloads a mod), so only that case may say anything but the world-load line.
        /// </summary>
        public static string SavedText(ConfigApplies applies)
        {
            return applies == ConfigApplies.NextWorldLoad
                ? Tr.T("Saved. Changes take effect the next time a world loads.")
                : Tr.T("Saved. This mod applies the changes while it runs.");
        }

        /// <summary>The question before a save that drops <paramref name="lost"/> comments (plain text).</summary>
        public static string CommentLossQuestion(int lost)
        {
            lost = Math.Max(1, lost);
            return Tr.N(lost, "Saving will remove {0} comment from this file.", "Saving will remove {0} comments from this file.") + "\n\n" +
                   Tr.T("The game's JSON reader cannot keep a comment that sits between settings. Every value, and comments inside lists, are kept.");
        }

        private static string NeedsFixing(int count)
        {
            return Tr.N(count, "{0} value needs fixing; nothing was saved.", "{0} values need fixing; nothing was saved.");
        }
    }
}
