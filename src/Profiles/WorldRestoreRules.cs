using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BetterMods.Localization;
using BetterMods.Updates;

namespace BetterMods.Profiles
{
    /// <summary>One mod a world loaded with that is no longer installed, and can be fetched again.</summary>
    public sealed class RestoreMod
    {
        public string ModId;
        public string Version;

        /// <summary>A display name (an installed copy's, else null: the mod id is shown).</summary>
        public string Name;

        /// <summary><c>modid@version</c>, as the world recorded it.</summary>
        public string Key => ModId + "@" + Version;
    }

    /// <summary>
    /// The pure half of the world-start offer to restore missing mods (<c>Updates.WorldModRestore</c>):
    /// which of a world's recorded mods are missing, and what the prompts say. No game types and no
    /// I/O, so every rule here is unit tested.
    /// <para>
    /// "Purge unused versions" no longer keeps a version just because a world's recorded mod list names
    /// it (<see cref="VersionPurgeRules"/>): this offer is what brings it back when that world is played.
    /// </para>
    /// <para>Text from outside goes through <c>ModUpdateRules.DisplayLine</c>.</para>
    /// </summary>
    public static class WorldRestoreRules
    {
        /// <summary>How many mods the prompts list before the rest are summarised.</summary>
        public const int ListLimit = 12;

        /// <summary>The second line of the error toast.</summary>
        public static string ToastDetail => Tr.T("Click for details");

        /// <summary>What the progress screen and the log window are titled.</summary>
        public static string OperationTitle => Tr.T("Restoring mods for a world");

        /// <summary>
        /// Splits one recorded entry. True only for <c>modid@version</c> that the mod DB can be asked for
        /// exactly (<see cref="ModUpdateRules.ReleaseSpec"/>): a bare id, a blank version, an id that
        /// cannot go into a spec or a version the DB does not accept is "unparsable" and never offered.
        /// Both halves trimmed.
        /// </summary>
        public static bool TryParseEntry(string entry, out string modId, out string version)
        {
            modId = null;
            version = null;
            if (string.IsNullOrWhiteSpace(entry)) return false;

            string trimmed = entry.Trim();
            int at = trimmed.IndexOf('@');
            if (at <= 0 || at == trimmed.Length - 1) return false;

            string id = trimmed.Substring(0, at).Trim();
            string ver = trimmed.Substring(at + 1).Trim();
            if (ModUpdateRules.ReleaseSpec(id, ver) == null) return false;

            modId = id;
            version = ver;
            return true;
        }

        /// <summary>
        /// Never offered: the mods bundled with the game (<c>game</c>, <c>creative</c>, <c>survival</c>),
        /// BetterMods itself (<see cref="SharedModRule"/>, it manages its own versions), and any id in
        /// <paramref name="excludedModIds"/> (the caller passes the installed core mods). Case-insensitive.
        /// </summary>
        public static bool IsExcluded(string modId, IEnumerable<string> excludedModIds = null)
        {
            if (string.IsNullOrWhiteSpace(modId)) return true;

            string id = modId.Trim();
            if (ModUpdateRules.IsBundledModId(id) || SharedModRule.IsShared(id)) return true;

            return excludedModIds != null && excludedModIds.Any(x => string.Equals(x?.Trim(), id, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Whether <paramref name="installedVersion"/> is the same release as <paramref name="recordedVersion"/>:
        /// the same text (case-insensitive, trimmed), or equal by <see cref="ModUpdateRules.CompareVersions"/>
        /// (<c>1.0</c> and <c>1.0.0</c>).
        /// </summary>
        public static bool SameVersion(string installedVersion, string recordedVersion)
        {
            if (installedVersion == null || recordedVersion == null) return false;
            if (string.Equals(installedVersion.Trim(), recordedVersion.Trim(), StringComparison.OrdinalIgnoreCase)) return true;

            return ModUpdateRules.CompareVersions(installedVersion.Trim(), recordedVersion.Trim()) == 0;
        }

        /// <summary>
        /// Whether an installed <paramref name="installedVersion"/> supersedes the recorded one: strictly
        /// newer by <see cref="ModUpdateRules.CompareVersions"/>. A version either side cannot compare
        /// supersedes nothing - never a guess.
        /// </summary>
        public static bool Supersedes(string installedVersion, string recordedVersion)
        {
            if (installedVersion == null || recordedVersion == null) return false;

            int? order = ModUpdateRules.CompareVersions(installedVersion.Trim(), recordedVersion.Trim());
            return order.HasValue && order.Value > 0;
        }

        /// <summary>
        /// The mods to offer for a world whose recorded list is <paramref name="worldList"/>
        /// (<c>modid@version</c>), given every installed key <paramref name="installedKeys"/> (any location,
        /// any on/off state). An entry is offered unless:
        /// <list type="bullet">
        /// <item>it is not <c>modid@version</c> the mod DB can be asked for (<see cref="TryParseEntry"/>);</item>
        /// <item>its mod id is excluded (<see cref="IsExcluded"/>);</item>
        /// <item>a copy of exactly that version is installed (<see cref="SameVersion"/>);</item>
        /// <item>it is superseded: a copy of the same mod id with a HIGHER version is installed
        /// (<see cref="Supersedes"/>).</item>
        /// </list>
        /// One per mod id (the first entry wins), sorted by mod id. Mod ids match case-insensitively.
        /// Never null.
        /// </summary>
        public static List<RestoreMod> MissingMods(
            IEnumerable<string> worldList, IEnumerable<string> installedKeys, IEnumerable<string> excludedModIds = null)
        {
            List<RestoreMod> result = new List<RestoreMod>();
            if (worldList == null) return result;

            // Installed versions per mod id. A key that does not split is not a version of anything.
            Dictionary<string, List<string>> installed = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in installedKeys ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(key)) continue;

                string trimmed = key.Trim();
                int at = trimmed.IndexOf('@');
                if (at <= 0) continue;

                string id = trimmed.Substring(0, at).Trim();
                if (!installed.TryGetValue(id, out List<string> versions))
                {
                    versions = new List<string>();
                    installed[id] = versions;
                }

                versions.Add(trimmed.Substring(at + 1).Trim());
            }

            List<string> excluded = excludedModIds?.ToList();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string entry in worldList)
            {
                if (!TryParseEntry(entry, out string modId, out string version)) continue;
                if (IsExcluded(modId, excluded)) continue;
                if (!seen.Add(modId)) continue;

                if (installed.TryGetValue(modId, out List<string> versions)
                    && versions.Any(v => SameVersion(v, version) || Supersedes(v, version)))
                {
                    continue;
                }

                result.Add(new RestoreMod { ModId = modId, Version = version });
            }

            result.Sort((a, b) => string.Compare(a.ModId, b.ModId, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        /// <summary>The <c>modid@version</c> keys of <paramref name="mods"/>, in order. Never null.</summary>
        public static List<string> Keys(IEnumerable<RestoreMod> mods)
        {
            return (mods ?? Enumerable.Empty<RestoreMod>()).Where(m => m != null).Select(m => m.Key).ToList();
        }

        /// <summary>
        /// Removes from <paramref name="missing"/> (a world-vs-profile "not enabled" list, <c>modid@version</c>)
        /// every entry in <paramref name="playWithout"/> - the mods the player already chose to play
        /// without on the restore prompt, so the profile prompt does not ask about them a second time.
        /// Matched trimmed and case-insensitively. Returns how many went.
        /// </summary>
        public static int RemoveKeys(List<string> missing, IEnumerable<string> playWithout)
        {
            if (missing == null || playWithout == null) return 0;

            HashSet<string> drop = new HashSet<string>(
                playWithout.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()), StringComparer.OrdinalIgnoreCase);
            if (drop.Count == 0) return 0;

            return missing.RemoveAll(entry => entry != null && drop.Contains(entry.Trim()));
        }

        /// <summary>"Name 1.2.3", the mod id standing in for a blank name. Plain text.</summary>
        public static string Display(RestoreMod mod)
        {
            if (mod == null) return "";

            string name = string.IsNullOrWhiteSpace(mod.Name) ? mod.ModId : mod.Name.Trim();
            if (!string.IsNullOrWhiteSpace(mod.Name) && !string.Equals(mod.Name.Trim(), mod.ModId, StringComparison.OrdinalIgnoreCase))
            {
                name += " (" + mod.ModId + ")";
            }

            return name + " " + mod.Version;
        }

        // ---------------------------------------------------------------- texts

        /// <summary>The restore prompt's title.</summary>
        public static string PromptTitle(int count)
        {
            return Tr.N(count, "{0} mod this world uses is not installed", "{0} mods this world uses are not installed");
        }

        /// <summary>
        /// The restore prompt's body, VTML (every piece of free text is escaped). <paramref name="profileName"/>
        /// is the profile the restored versions are switched on in; <paramref name="restartNotice"/> is
        /// <c>LoadedModVersions.Describe</c> for the mods whose other version this session already loaded
        /// (null or blank: none).
        /// </summary>
        public static string PromptBody(string worldName, IReadOnlyList<RestoreMod> mods, string profileName, string restartNotice)
        {
            StringBuilder sb = new StringBuilder();
            string world = Vtml(worldName, 80);

            bool one = mods != null && mods.Count == 1;

            if (world.Length == 0)
            {
                sb.Append(one
                    ? Tr.T("This world last loaded with this mod, which is not installed any more:")
                    : Tr.T("This world last loaded with these mods, which are not installed any more:"));
            }
            else
            {
                sb.Append(one
                    ? Tr.T("The world <strong>{0}</strong> last loaded with this mod, which is not installed any more:", world)
                    : Tr.T("The world <strong>{0}</strong> last loaded with these mods, which are not installed any more:", world));
            }

            sb.Append('\n');
            Bullets(sb, (mods ?? new List<RestoreMod>()).Select(Display).ToList());

            string profile = Vtml(profileName, 60);
            sb.Append('\n').Append(one
                  ? Tr.T("<strong>Download and play</strong> fetches exactly this version from the mod DB, switches it on in the profile <strong>{0}</strong> and starts the world.", profile)
                  : Tr.T("<strong>Download and play</strong> fetches exactly these versions from the mod DB, switches them on in the profile <strong>{0}</strong> and starts the world.", profile))
              .Append('\n').Append(one
                  ? Tr.T("<strong>Play anyway</strong> starts the world without it.")
                  : Tr.T("<strong>Play anyway</strong> starts the world without them."));

            if (!string.IsNullOrWhiteSpace(restartNotice))
            {
                sb.Append("\n\n").Append(Vtml(restartNotice, 200))
                  .Append(' ').Append(Tr.T("This session already loaded another version, so until then the world loads without it."));
            }

            return sb.ToString();
        }

        /// <summary>The failure prompt's title.</summary>
        public static string FailureTitle => Tr.T("Not every mod could be restored");

        /// <summary>
        /// The failure prompt's body, VTML. <paramref name="failed"/> is each mod that could not be
        /// restored with why; <paramref name="restored"/> what did install (switched on in
        /// <paramref name="profileName"/>); <paramref name="dependencyProblems"/> the dependency fixer's
        /// outcome lines that were problems. The world has NOT been started.
        /// </summary>
        public static string FailureBody(
            IReadOnlyList<KeyValuePair<string, string>> failed, IReadOnlyList<string> restored, string profileName,
            IReadOnlyList<string> dependencyProblems)
        {
            StringBuilder sb = new StringBuilder();

            if (failed != null && failed.Count > 0)
            {
                sb.Append(Tr.T("Not restored:")).Append('\n');
                Bullets(sb, failed.Select(f => (f.Key ?? "") + ": " + (string.IsNullOrWhiteSpace(f.Value) ? Tr.T("unexpected error") : f.Value)).ToList());
            }

            if (dependencyProblems != null && dependencyProblems.Count > 0)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(Tr.T("Dependencies not fixed:")).Append('\n');
                Bullets(sb, dependencyProblems.ToList());
            }

            if (restored != null && restored.Count > 0)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(Tr.T("Restored and switched on in <strong>{0}</strong>:", Vtml(profileName, 60))).Append('\n');
                Bullets(sb, restored.ToList());
            }

            if (sb.Length > 0) sb.Append('\n');
            sb.Append(Tr.T("The world has not been started. <strong>Play anyway</strong> starts it without what is missing; "
                           + "the details are in the BetterMods log (click the red notice)."));

            return sb.ToString();
        }

        /// <summary>The error toast after a restore that left something missing.</summary>
        public static string FailureToastText(int notRestored, int total)
        {
            int left = Math.Max(0, notRestored);
            if (total >= 1) left = Math.Min(left, total);

            return total >= 1
                ? Tr.N(total, "Restoring mods: {1} of {0} could not be restored", "Restoring mods: {1} of {0} could not be restored", left)
                : Tr.T("Restoring mods for this world failed");
        }

        /// <summary>The info toast after a restore that worked.</summary>
        public static string SuccessToastText(int restored)
        {
            return Tr.N(Math.Max(0, restored), "Restored {0} mod for this world", "Restored {0} mods for this world");
        }

        /// <summary>The restart prompt's title, after a restore whose versions cannot load until a restart.</summary>
        public static string RestartTitle => Tr.T("Restart needed");

        /// <summary>
        /// The restart prompt's body, VTML: what was restored, <paramref name="restartNotice"/>
        /// (<c>LoadedModVersions.Describe</c>), and that the world would load without those mods now.
        /// </summary>
        public static string RestartBody(IReadOnlyList<string> restored, string restartNotice)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(Tr.T("Restored and switched on:")).Append('\n');
            Bullets(sb, (restored ?? new List<string>()).ToList());
            sb.Append('\n').Append(Vtml(restartNotice, 200))
              .Append(' ').Append(Tr.T("This session already loaded another version, so the world would load without it now.")).Append('\n')
              .Append(Tr.T("<strong>Play anyway</strong> starts it regardless."));
            return sb.ToString();
        }

        /// <summary>The progress line while the downloads run: "Downloading 1 of 3: teepee 1.0.10, ...".</summary>
        public static string DownloadingText(int finished, int total, IReadOnlyList<RestoreMod> mods)
        {
            string list = string.Join(", ", (mods ?? new List<RestoreMod>()).Take(4).Select(m => m.ModId + " " + m.Version));
            if (mods != null && mods.Count > 4) list += ", ...";

            int shown = total > 0 ? Math.Min(total, Math.Max(0, finished) + 1) : 0;
            return total > 0
                ? Tr.T("Downloading {0} of {1} from the mod DB: {2}", shown, total, list)
                : Tr.T("Looking up on the mod DB: {0}", list);
        }

        /// <summary>
        /// Third-party text for a VTML body: made safe to show, one line, <c>&lt;</c> and <c>&gt;</c> escaped. VTML
        /// decodes only <c>&amp;gt;</c>, <c>&amp;lt;</c> and <c>&amp;nbsp;</c> (1.22.7 <c>VtmlParser</c>), so
        /// a plain <c>&amp;</c> stays as it is.
        /// </summary>
        public static string Vtml(string text, int maxLength)
        {
            return ModUpdateRules.DisplayLine(text, maxLength).Replace("<", "&lt;").Replace(">", "&gt;");
        }

        private static void Bullets(StringBuilder sb, List<string> items)
        {
            int shown = Math.Min(items.Count, ListLimit);
            for (int i = 0; i < shown; i++) sb.Append("  - ").Append(Vtml(items[i], 160)).Append('\n');

            int rest = items.Count - shown;
            if (rest > 0) sb.Append("  ").Append(Tr.N(rest, "... and {0} more", "... and {0} more")).Append('\n');
        }
    }
}
