using System;
using System.Collections.Generic;
using BetterMods.Config;
using BetterMods.Localization;
using Vintagestory.API.Client;

namespace BetterMods.Api
{
    /// <summary>
    /// BetterMods' per-mod settings tabs for another settings window (contract v1, agreed with BetterUIX):
    /// the same tabs, files, settings, validation, comment-loss check and atomic write as the tabs BetterMods
    /// adds to the stock Settings window, for a caller that draws them itself. Found by reflection only
    /// (<c>Type.GetType("BetterMods.Api.SettingsTabsApi, BetterMods")</c>); a caller must check
    /// <see cref="Version"/>.
    /// <para>
    /// BCL types only in signatures and payloads (<c>string</c>, <c>bool</c>, <c>int</c>, <c>long</c>,
    /// <c>double</c>, <c>string[]</c>, <c>object[]</c>, <c>IReadOnlyList</c>, <c>IReadOnlyDictionary&lt;string, object&gt;</c>).
    /// Main thread only. The tab list is valid once mods are loaded (main menu: after the menu loaded its
    /// mods; in game: once the client API is up); a config file appears only after its mod wrote it.
    /// </para>
    /// <para>
    /// One static editing session, separate from the Settings window's own: edits stay pending until
    /// <see cref="Save"/>, <see cref="Revert"/> drops them, <see cref="BeginSession"/> drops all of them.
    /// <see cref="Revision"/> goes up on every list rebuild, edit, reset, save or revert - poll it; there
    /// are no events. Never throws: a failure is logged and comes back as false, null, an empty list or a
    /// status / error field.
    /// </para>
    /// </summary>
    public static class SettingsTabsApi
    {
        public const int Version = 1;

        private static readonly SettingsTabsSession Session = new SettingsTabsSession(ConfigCatalog.TryOpen, ConfigCatalog.Save, Log);
        private static readonly ModSettingsTabSource Source = new ModSettingsTabSource();
        private static readonly HashSet<string> LoggedFailures = new HashSet<string>(StringComparer.Ordinal);
        private static bool listed;

        /// <summary>Goes up on every tab list rebuild, edit, reset, save or revert.</summary>
        public static long Revision
        {
            get
            {
                try
                {
                    return Session.Revision;
                }
                catch (Exception e)
                {
                    Failed(nameof(Revision), e);
                    return 0L;
                }
            }
        }

        /// <summary>Starts a session (a settings window opening): every unsaved edit is dropped and the tab list rebuilt.</summary>
        public static void BeginSession()
        {
            try
            {
                Session.Begin();
                Refresh(force: true);
            }
            catch (Exception e)
            {
                Failed(nameof(BeginSession), e);
            }
        }

        /// <summary>
        /// The tabs, sorted the way BetterMods sorts its own (title, then mod id, ignoring case). Each:
        /// <c>{ "modId": string, "title": string, "guessed": bool, "guessNote": string or null, "files": string[] }</c>
        /// (the file names, never empty). Empty on failure.
        /// </summary>
        public static IReadOnlyList<IReadOnlyDictionary<string, object>> GetTabs()
        {
            try
            {
                Refresh(force: false);
                return Session.GetTabs();
            }
            catch (Exception e)
            {
                Failed(nameof(GetTabs), e);
                return Array.Empty<IReadOnlyDictionary<string, object>>();
            }
        }

        /// <summary>
        /// One file of a tab: <c>{ "fileName", "declared", "readOnly", "applies" ("nextWorldLoad" | "live"),
        /// "error", "status", "statusKind" ("info" | "ok" | "warning" | "error"), "hasChanges", "entries" }</c>,
        /// the entries headings and settings in display order (see the contract). Null when the mod or
        /// file index is unknown.
        /// </summary>
        public static IReadOnlyDictionary<string, object> GetFile(string modId, int fileIndex)
        {
            try
            {
                EnsureListed();
                return Session.GetFile(modId, fileIndex);
            }
            catch (Exception e)
            {
                Failed(nameof(GetFile), e);
                return null;
            }
        }

        /// <summary>
        /// Sets a setting (pending until <see cref="Save"/>): <c>bool</c> for a switch, <c>double</c> for a
        /// slider or number, the option index (<c>int</c>) for a dropdown, the text for text, list and JSON.
        /// False when rejected; the reason is in that entry's <c>"error"</c>.
        /// </summary>
        public static bool SetValue(string modId, int fileIndex, string path, object value)
        {
            try
            {
                EnsureListed();
                return Session.SetValue(modId, fileIndex, path, value);
            }
            catch (Exception e)
            {
                Failed(nameof(SetValue), e);
                return false;
            }
        }

        /// <summary>Puts a setting back to its declared default (pending until <see cref="Save"/>). False when it has none.</summary>
        public static bool ResetToDefault(string modId, int fileIndex, string path)
        {
            try
            {
                EnsureListed();
                return Session.ResetToDefault(modId, fileIndex, path);
            }
            catch (Exception e)
            {
                Failed(nameof(ResetToDefault), e);
                return false;
            }
        }

        /// <summary>
        /// Writes one file's pending edits: <c>{ "ok": bool, "status": string, "needsConfirm": bool, "commentsLost": int }</c>.
        /// <c>needsConfirm</c> true means nothing was written: ask the user (<c>status</c> is the question),
        /// then call again with <paramref name="allowCommentLoss"/> true.
        /// </summary>
        public static IReadOnlyDictionary<string, object> Save(string modId, int fileIndex, bool allowCommentLoss = false)
        {
            try
            {
                EnsureListed();
                return Session.Save(modId, fileIndex, allowCommentLoss);
            }
            catch (Exception e)
            {
                Failed(nameof(Save), e);
                return SettingsTabsApiRules.SaveResult(false, Tr.T("Could not save: {0}", e.Message), false, 0);
            }
        }

        /// <summary>Drops all pending edits for the mod (every file).</summary>
        public static void Revert(string modId)
        {
            try
            {
                Session.Revert(modId);
            }
            catch (Exception e)
            {
                Failed(nameof(Revert), e);
            }
        }

        // ---------------------------------------------------------------- game edge

        private static void EnsureListed()
        {
            if (!listed) Refresh(force: true);
        }

        /// <summary>Rebuilds the tab list when the catalog or the ModConfig sub-folders changed (or <paramref name="force"/>).</summary>
        private static void Refresh(bool force)
        {
            ICoreClientAPI api = BetterModsModSystem.ClientApi;
            Session.RemoteServer = IsRemote(api);

            bool rebuilt = Source.Refresh(ModSettingsTabSource.InstalledMods(api), Log);
            if (rebuilt || force || !listed)
            {
                Session.SetTabs(Source.Tabs);
                listed = true;
            }
        }

        /// <summary>In game on a multiplayer server. Unknown counts as yes (server files read-only), as in the window.</summary>
        private static bool IsRemote(ICoreClientAPI api)
        {
            if (api == null) return false;
            try
            {
                return !api.IsSinglePlayer;
            }
            catch (Exception)
            {
                return true;
            }
        }

        /// <summary>A failure goes to the log once per member and message (a polling caller would repeat it every frame).</summary>
        private static void Failed(string member, Exception e)
        {
            try
            {
                string line = member + ": " + e.Message;
                if (LoggedFailures.Count < 200 && LoggedFailures.Add(line)) Log(line);
            }
            catch (Exception)
            {
                // Never throw to the caller, not even from the log.
            }
        }

        /// <summary>Braces doubled: the game's logger formats even one-argument lines (NOTES, "Log lines are format strings").</summary>
        private static void Log(string line)
        {
            BetterModsModSystem.Logger?.Warning(("[BetterMods] Settings API: " + line).Replace("{", "{{").Replace("}", "}}"));
        }
    }
}
