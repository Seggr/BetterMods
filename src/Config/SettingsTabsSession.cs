using System;
using System.Collections.Generic;
using BetterMods.Localization;

namespace BetterMods.Config
{
    /// <summary>
    /// The editing session behind the public settings API (<c>Api\SettingsTabsApi</c>): the tab list, one
    /// set of <see cref="ConfigFileSession"/>s per mod (opened on first look, kept until a Save re-reads
    /// them, <see cref="Revert"/> or <see cref="Begin"/>), and the <see cref="Revision"/> the caller polls.
    /// Separate from the Settings window's own editors; the files, validation, comment-loss check and
    /// atomic write are the shared <see cref="ConfigFileSession"/>'s.
    /// <para>
    /// Pure: file IO through <see cref="ConfigOpenFile"/> / <see cref="ConfigSaveFile"/>. Main thread only.
    /// Unknown mods, file indices and paths give null / false; nothing here throws on bad input.
    /// </para>
    /// </summary>
    public sealed class SettingsTabsSession
    {
        private sealed class ModEdits
        {
            public string Signature;
            public readonly Dictionary<int, ConfigFileSession> Files = new Dictionary<int, ConfigFileSession>();
        }

        private readonly ConfigOpenFile open;
        private readonly ConfigSaveFile save;
        private readonly Action<string> log;
        private readonly Dictionary<string, ModEdits> mods = new Dictionary<string, ModEdits>(StringComparer.OrdinalIgnoreCase);
        private IReadOnlyList<ModSettingsTab> tabs = new List<ModSettingsTab>();
        private bool remoteServer;

        public SettingsTabsSession(ConfigOpenFile open, ConfigSaveFile save, Action<string> log = null)
        {
            this.open = open;
            this.save = save;
            this.log = log;
        }

        /// <summary>Goes up on every tab list change, edit, reset, save, revert and new session.</summary>
        public long Revision { get; private set; }

        public IReadOnlyList<ModSettingsTab> Tabs => tabs;

        /// <summary>
        /// In game on a multiplayer server: server-side files are read-only (<see cref="ConfigFileSession.IsReadOnly"/>).
        /// A change counts as a revision.
        /// </summary>
        public bool RemoteServer
        {
            get => remoteServer;
            set
            {
                if (remoteServer == value) return;
                remoteServer = value;
                Revision++;
            }
        }

        /// <summary>A new session: every unsaved edit is dropped (the files are read again on next look).</summary>
        public void Begin()
        {
            mods.Clear();
            Revision++;
        }

        /// <summary>
        /// Replaces the tab list (a rebuilt one). A mod that lost its tab loses its edits; one whose files
        /// changed (<see cref="ModSettingsTabRules.Signature"/>) gets fresh ones on next look.
        /// </summary>
        public void SetTabs(IReadOnlyList<ModSettingsTab> list)
        {
            tabs = list ?? new List<ModSettingsTab>();

            List<string> gone = new List<string>();
            foreach (string modId in mods.Keys)
            {
                if (Find(modId) == null) gone.Add(modId);
            }

            foreach (string modId in gone) mods.Remove(modId);
            Revision++;
        }

        /// <summary>The tab of <paramref name="modId"/> (case-insensitive), or null.</summary>
        public ModSettingsTab Find(string modId)
        {
            if (string.IsNullOrEmpty(modId)) return null;
            foreach (ModSettingsTab tab in tabs)
            {
                if (tab != null && string.Equals(tab.ModId, modId, StringComparison.OrdinalIgnoreCase)) return tab;
            }

            return null;
        }

        /// <summary>The edit state of a tab's file, opened on first look; null when the mod or index is unknown.</summary>
        public ConfigFileSession File(string modId, int fileIndex)
        {
            ModSettingsTab tab = Find(modId);
            if (tab?.Files == null || fileIndex < 0 || fileIndex >= tab.Files.Count) return null;

            string signature = ModSettingsTabRules.Signature(tab);
            if (!mods.TryGetValue(tab.ModId, out ModEdits edits) || edits.Signature != signature)
            {
                edits = new ModEdits { Signature = signature };
                mods[tab.ModId] = edits;
            }

            if (edits.Files.TryGetValue(fileIndex, out ConfigFileSession file)) return file;

            file = new ConfigFileSession(tab.Files[fileIndex]);
            file.Reopen(open, log);
            edits.Files[fileIndex] = file;
            return file;
        }

        public IReadOnlyList<IReadOnlyDictionary<string, object>> GetTabs()
        {
            List<IReadOnlyDictionary<string, object>> list = new List<IReadOnlyDictionary<string, object>>(tabs.Count);
            foreach (ModSettingsTab tab in tabs)
            {
                if (tab != null) list.Add(SettingsTabsApiRules.TabInfo(tab));
            }

            return list;
        }

        /// <summary>The file's payload (<see cref="SettingsTabsApiRules.FileInfo"/>), or null when the mod or index is unknown.</summary>
        public IReadOnlyDictionary<string, object> GetFile(string modId, int fileIndex)
        {
            ConfigFileSession file = File(modId, fileIndex);
            return file == null ? null : SettingsTabsApiRules.FileInfo(file, file.IsReadOnly(remoteServer));
        }

        /// <summary>
        /// Sets one setting (<see cref="SettingsTabsApiRules.TrySetValue"/>). False when the mod, file or path
        /// is unknown, or the value was rejected - the reason then is the setting's error.
        /// </summary>
        public bool SetValue(string modId, int fileIndex, string path, object value)
        {
            ConfigFileSession file = File(modId, fileIndex);
            ConfigSettingEdit edit = file?.FindEdit(path);
            if (edit == null) return false;

            bool ok;
            if (file.IsReadOnly(remoteServer))
            {
                edit.Error = SettingsTabsApiRules.ReadOnlyError;
                ok = false;
            }
            else
            {
                ok = SettingsTabsApiRules.TrySetValue(edit, value, out string error);
                edit.Error = ok ? null : error;
            }

            Revision++;
            return ok;
        }

        /// <summary>Puts a setting back to its declared default. False when it has none, is read-only, or is unknown.</summary>
        public bool ResetToDefault(string modId, int fileIndex, string path)
        {
            ConfigFileSession file = File(modId, fileIndex);
            ConfigSettingEdit edit = file?.FindEdit(path);
            if (edit == null || !edit.CanReset || file.IsReadOnly(remoteServer)) return false;

            edit.ResetToDefault();
            Revision++;
            return true;
        }

        /// <summary>
        /// Saves one file (<see cref="ConfigFileSession.PlanSave"/> + <see cref="ConfigFileSession.Commit"/>).
        /// Without <paramref name="allowCommentLoss"/> a save that would drop comments writes nothing and
        /// answers <c>needsConfirm</c>; the caller asks and calls again with it set (the file is checked again then).
        /// </summary>
        public IReadOnlyDictionary<string, object> Save(string modId, int fileIndex, bool allowCommentLoss)
        {
            ConfigFileSession file = File(modId, fileIndex);
            if (file == null) return SettingsTabsApiRules.SaveResult(false, Tr.T("Unknown mod or file."), false, 0);
            if (file.Document == null) return SettingsTabsApiRules.SaveResult(false, Tr.T("Could not open this file: {0}", file.OpenError ?? Tr.T("unknown error")), false, 0);
            if (file.IsReadOnly(remoteServer)) return SettingsTabsApiRules.SaveResult(false, Tr.T("Server setting: edit it on the server."), false, 0);

            try
            {
                ConfigSavePlan plan = file.PlanSave(open, askAboutComments: !allowCommentLoss);
                switch (plan.Step)
                {
                    case ConfigSaveStep.NeedsConfirm:
                        return SettingsTabsApiRules.SaveResult(false, ConfigFileSession.CommentLossQuestion(plan.CommentsLost), true, plan.CommentsLost);

                    case ConfigSaveStep.Ready:
                    {
                        bool ok = file.Commit(plan, save, open, log);
                        return SettingsTabsApiRules.SaveResult(ok, file.Status, false, 0);
                    }

                    default:
                        return SettingsTabsApiRules.SaveResult(false, file.Status, false, 0);
                }
            }
            finally
            {
                Revision++;
            }
        }

        /// <summary>Drops every unsaved edit of the mod (all its files); they are read again on next look.</summary>
        public void Revert(string modId)
        {
            if (!string.IsNullOrEmpty(modId)) mods.Remove(modId);
            Revision++;
        }
    }
}
