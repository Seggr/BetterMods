using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BetterMods.Config;
using BetterMods.Localization;
using BetterMods.Updates;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Config;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.ModDb;

namespace BetterMods.Profiles
{
    /// <summary>
    /// Owns the profile list and its persistence.
    /// <para>
    /// Persistence is deliberately plain <see cref="File"/> IO + Newtonsoft, NOT the mod-config API:
    /// in the main menu the <c>ICoreAPI</c> is a <c>MainMenuAPI</c>, whose <c>LoadModConfig</c>,
    /// <c>StoreModConfig</c> and <c>GetOrCreateDataPath</c> all throw <see cref="NotImplementedException"/>
    /// (VintagestoryLib, Vintagestory.Client.Gui/MainMenuAPI.cs:483-491,523-531). Everything here must be
    /// callable from both the main menu and in-game, so it touches only static game state.
    /// </para>
    /// <para>
    /// Nothing in this class throws into the GUI: every failure is logged and degrades to defaults.
    /// </para>
    /// </summary>
    public static class ProfileStore
    {
        public const string ConfigFileName = "bettermods.json";

        private static readonly object Lock = new object();

        /// <summary>How long <see cref="EnsureLoaded"/> waits before retrying an unreadable file.</summary>
        private const int RetryIntervalMs = 5000;

        private static BetterModsConfig config = new BetterModsConfig();
        private static bool loaded;
        private static long lastLoadAttempt;

        /// <summary>What the last <see cref="Save"/> wrote, so an unchanged config is not rewritten.</summary>
        private static string lastWrittenJson;

        /// <summary>
        /// Every profile, of every game version, in load order: the profile files
        /// (<see cref="ProfileFiles"/>), then any merged from a legacy array, then those created since.
        /// The one in-memory store since schema v7 - <see cref="BetterModsConfig.Profiles"/> is only the
        /// legacy array on disk.
        /// </summary>
        private static List<ModProfile> profiles = new List<ModProfile>();

        /// <summary>Profile Id -> its file name in the profiles folder. No entry: no file yet.</summary>
        private static readonly Dictionary<string, string> fileOf = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Profile Id -> the JSON its file holds, so <see cref="Save"/> writes only profiles that changed.</summary>
        private static readonly Dictionary<string, string> writtenJson = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// True while the legacy array must stay in <c>bettermods.json</c> as it was read: its
        /// pre-migration backup could not be written. Retried on the next load.
        /// </summary>
        private static bool keepLegacyArray;

        /// <summary>The one-time copy of the file a v6 -> v7 migration started from. Never overwritten.</summary>
        public static string MigrationBackupFilePath => Path.Combine(GamePaths.ModConfig, "bettermods.v6.bak");

        /// <summary>Set while suspended so the "not writing" error is logged once, not per save.</summary>
        private static bool suspensionLogged;

        /// <summary>
        /// True when the config file is present but unreadable, so everything the player does this
        /// session is in memory only. The GUI may surface this; nothing here throws because of it.
        /// <para>
        /// This is the ONLY thing anything asks about how the last <see cref="Load"/> ended, which is
        /// why it is a flag and not a status enum: "read", "seeded fresh" and "recovered from the
        /// backup" all mean the same thing to every caller — the file is usable and writing is safe.
        /// The three cases still differ INSIDE <see cref="Load"/>, where recovery is what decides
        /// whether the repaired config is written straight back out.
        /// </para>
        /// </summary>
        public static bool PersistenceSuspended { get; private set; }

        /// <summary>Full path of the config file: <c>&lt;data&gt;/ModConfig/bettermods.json</c>.</summary>
        public static string ConfigFilePath => Path.Combine(GamePaths.ModConfig, ConfigFileName);

        /// <summary>The copy <see cref="Save"/> leaves behind, and the first thing a bad read falls back to.</summary>
        public static string BackupFilePath => ConfigFilePath + ".bak";

        /// <summary>
        /// The profiles for THIS client, in creation order - every profile tagged for the running
        /// major.minor plus every legacy one with no version (<see cref="IsForThisClient"/>). This is
        /// what every tab strip, picker and matcher enumerates. Profiles for another game version are
        /// hidden: see <see cref="OtherVersionProfiles"/>. The returned list is a snapshot copy.
        /// </summary>
        public static List<ModProfile> Profiles
        {
            get
            {
                lock (Lock)
                {
                    EnsureLoaded();
                    return profiles.Where(Visible).ToList();
                }
            }
        }

        /// <summary>
        /// The stored profiles made for ANOTHER game version, hidden on this client - offered only by the
        /// main menu's Import, for migrating a copy. Snapshot copy, creation order.
        /// </summary>
        public static List<ModProfile> OtherVersionProfiles
        {
            get
            {
                lock (Lock)
                {
                    EnsureLoaded();
                    return profiles.Where(p => !Visible(p)).ToList();
                }
            }
        }

        /// <summary>
        /// The running game's major.minor (<c>"1.22"</c>), read once from
        /// <see cref="ModUpdateService.GameVersionChecked"/> (the live <c>ShortGameVersion</c>, never the
        /// compile-time constant). What every new profile is stamped with. Empty when it cannot be
        /// read; nothing is hidden then.
        /// </summary>
        public static string ClientGameVersion => clientGameVersion ??= ReadClientGameVersion();

        private static string clientGameVersion;

        private static string ReadClientGameVersion()
        {
            try
            {
                return ProfileGameVersionRules.Tag(ModUpdateService.GameVersionChecked) ?? "";
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not read the running game version; no profile is hidden: {0}", e.Message);
                return "";
            }
        }

        /// <summary>
        /// Whether <paramref name="profile"/> is shown on this client: tagged for the running
        /// major.minor, or a legacy profile with no version. The ONE visibility rule
        /// (<see cref="ProfileGameVersionRules.IsForClient"/>); false for null.
        /// </summary>
        public static bool IsForThisClient(ModProfile profile) => profile != null && Visible(profile);

        /// <summary><see cref="IsForThisClient"/> by id; false for an unknown id.</summary>
        public static bool IsVisibleProfile(string id)
        {
            lock (Lock)
            {
                EnsureLoaded();
                return IsForThisClient(Find(id));
            }
        }

        private static bool Visible(ModProfile profile) => ProfileGameVersionRules.IsForClient(profile?.GameVersion, ClientGameVersion);

        /// <summary>
        /// The active profile ON THIS CLIENT, always one of <see cref="Profiles"/>. Normally the one
        /// last applied. When that one is for another game version - the other install applied it, and
        /// the two share one config - this is the first profile for this client instead, which has NOT
        /// been applied; <see cref="HiddenActiveProfile"/> then names the one whose mods are actually
        /// set, and nothing is ever applied on the player's behalf. Null only while there is no profile
        /// for this client: a first run whose live setting cannot be read yet (see
        /// <see cref="SeedIfEmpty"/>).
        /// </summary>
        public static ModProfile ActiveProfile
        {
            get
            {
                lock (Lock)
                {
                    EnsureLoaded();
                    return ResolveActive();
                }
            }
        }

        /// <summary>
        /// The profile last applied, when it is for another game version and therefore hidden here;
        /// otherwise null. Its disabled set is what <c>ClientSettings</c> holds, so a world started now
        /// would load its mods - the surfaces say so and the world-start gate asks first.
        /// </summary>
        public static ModProfile HiddenActiveProfile
        {
            get
            {
                lock (Lock)
                {
                    EnsureLoaded();
                    ModProfile applied = Applied();
                    return applied != null && !Visible(applied) ? applied : null;
                }
            }
        }

        /// <summary>
        /// True when <paramref name="profileId"/> is the profile last applied, i.e. its disabled set is
        /// the one in <c>ClientSettings</c> - the test for mirroring an edit straight into the live
        /// setting. False for the stand-in <see cref="ActiveProfile"/> returns while
        /// <see cref="HiddenActiveProfile"/> is set: it was never applied, so its edits stay in the
        /// profile until Apply Profile.
        /// </summary>
        public static bool IsLiveProfile(string profileId)
        {
            if (string.IsNullOrEmpty(profileId)) return false;

            lock (Lock)
            {
                EnsureLoaded();
                return string.Equals(Applied()?.Id, profileId, StringComparison.Ordinal);
            }
        }

        // ---------------------------------------------------------------- load / save

        /// <summary>
        /// Reads the config file, or seeds a first-run config from the current
        /// <c>ClientSettings.DisabledMods</c>. Safe to call repeatedly; safe to call before the
        /// game finished starting.
        /// <para>
        /// "The file is not there" and "the file is there and I could not read it" are deliberately
        /// NOT the same case. The first is a first run and is seeded and written. The second is a
        /// lock, an antivirus scan or a permission problem on a file that still holds every profile
        /// the player has: it degrades to an in-memory config, SUSPENDS all writing so nothing can
        /// overwrite it, and is retried by <see cref="EnsureLoaded"/>. A file that is present but
        /// whose CONTENT will not parse is a third case: the original is preserved as
        /// <c>bettermods.json.corrupt</c> and the <c>.bak</c> left by the last successful save is
        /// tried before anything is seeded.
        /// </para>
        /// </summary>
        private static void Load()
        {
            lock (Lock)
            {
                lastLoadAttempt = Environment.TickCount64;

                string path = ConfigFilePath;
                ReadOutcome outcome = ReadConfigFile(path, out BetterModsConfig read);

                if (outcome == ReadOutcome.Unreadable)
                {
                    // The file is presumed intact. Give the GUI something usable, write NOTHING. The
                    // profile files are still read (only read), so the player sees their profiles.
                    Suspend();
                    config = new BetterModsConfig();
                    LoadProfiles(null);
                    Normalise();
                    SeedIfEmpty();
                    ResolveActive();
                    loaded = false;
                    return;
                }

                bool recovered = false;

                if (outcome == ReadOutcome.Corrupt)
                {
                    if (ReadConfigFile(BackupFilePath, out BetterModsConfig backup) == ReadOutcome.Ok)
                    {
                        BetterModsModSystem.Logger?.Warning(
                            "[BetterMods] {0} could not be parsed; recovering from {1}.", path, BackupFilePath);
                        read = backup;
                    }

                    // Never seed over a file we could not parse — the bytes are the player's only
                    // remaining copy. If it cannot even be moved aside, treat that as unreadable.
                    if (!PreserveCorruptFile(path))
                    {
                        Suspend();
                        config = read ?? new BetterModsConfig();
                        LoadProfiles(null);
                        Normalise();
                        SeedIfEmpty();
                        ResolveActive();
                        loaded = false;
                        return;
                    }

                    recovered = true;
                }

                config = read ?? new BetterModsConfig();

                bool migrated = Migrate();

                // The profile files, plus any legacy array in bettermods.json (the v6 layout, or an
                // older build that wrote one back). A folder that cannot even be listed may hold every
                // profile the player has: write nothing at all, exactly as for an unreadable config.
                if (!LoadProfiles(path))
                {
                    Suspend();
                    Normalise();
                    SeedIfEmpty();
                    ResolveActive();
                    loaded = false;
                    return;
                }

                Normalise();
                bool seeded = SeedIfEmpty();
                ResolveActive();

                // Also the upgrade from builds where each profile chose its own BetterMods version:
                // where stored profiles disagree, the live setting wins.
                bool mirrored = MirrorSharedState();

                // Read, seeded or recovered — all three mean the file is usable again, so a previous
                // suspension is lifted here and writing resumes.
                PersistenceSuspended = false;

                loaded = true;
                suspensionLogged = false;
                lastWrittenJson = null;

                if (!(recovered || migrated || seeded || mirrored))
                {
                    SyncLegacyArray();
                    lastWrittenJson = Serialize();
                }

                // Writes only what changed: profile files whose content moved (adopted, re-identified,
                // merged from the array, seeded), then bettermods.json once the array is filed.
                Save();
            }
        }

        /// <summary>
        /// Fills <see cref="profiles"/> from the profile files and merges any legacy
        /// <see cref="BetterModsConfig.Profiles"/> array read from <c>bettermods.json</c>. Nothing is
        /// written here - <see cref="Save"/> writes what changed. Caller holds the lock.
        /// <list type="number">
        /// <item>Files, in file-name order. A blank Id, or one an earlier file has, gets a new Id
        /// (<see cref="ProfileFileRules.NeedsNewId"/>; logged) and the file is rewritten.</item>
        /// <item>A non-empty array: first a one-time copy of the file it came from
        /// (<see cref="MigrationBackupFilePath"/>), then per entry <see cref="ProfileFileRules.PlanStaleArray"/>:
        /// an Id that already has a file is left alone (logged), the rest are imported and get a file on
        /// the next save. Until then they stay in the array, so nothing is ever lost.</item>
        /// <item>Every profile with no game version is ADOPTED for the running client
        /// (<see cref="ProfileGameVersionRules.AdoptedVersion"/>) and its format version raised
        /// (never lowered).</item>
        /// </list>
        /// <paramref name="rawConfigPath"/> is the file the array was read from, null while suspended
        /// (no backup is attempted then). False when the folder exists but cannot be listed.
        /// </summary>
        private static bool LoadProfiles(string rawConfigPath)
        {
            profiles = new List<ModProfile>();
            fileOf.Clear();
            writtenJson.Clear();
            keepLegacyArray = false;

            List<ModProfile> array = (config.Profiles ?? new List<ModProfile>()).Where(p => p != null).ToList();
            List<ModProfile> arrayAsRead = config.Profiles;

            bool listed = ProfileFiles.TryReadAll(out List<LoadedProfileFile> files);

            bool[] renew = ProfileFileRules.NeedsNewId(files.Select(f => f.Profile.Id).ToList());
            for (int i = 0; i < files.Count; i++)
            {
                ModProfile profile = files[i].Profile;

                // What the file holds now, so the save that follows rewrites it only if loading changed it.
                string asRead = ProfileFiles.Serialize(profile) ?? "";

                if (renew[i])
                {
                    string old = profile.Id;
                    profile.Id = Guid.NewGuid().ToString();
                    BetterModsModSystem.Logger?.Warning(
                        "[BetterMods] Profile file {0}{1}",
                        files[i].FileName, string.IsNullOrWhiteSpace(old)
                            ? " had no Id; it was given " + profile.Id + "."
                            : " has the same Id as an earlier file (" + old + "); it was given " + profile.Id + ".");
                }

                profiles.Add(profile);
                fileOf[profile.Id] = files[i].FileName;
                writtenJson[profile.Id] = asRead;
            }

            if (array.Count > 0)
            {
                if (listed && rawConfigPath != null && !BackUpBeforeMigration(rawConfigPath))
                {
                    // The profiles still get their files, but the array stays in bettermods.json until a
                    // later load has made its backup.
                    keepLegacyArray = true;
                    legacyArrayAsRead = arrayAsRead;
                }

                StaleArrayAction[] actions = ProfileFileRules.PlanStaleArray(profiles.Select(p => p.Id), array.Select(p => p.Id).ToList());
                int imported = 0;

                for (int i = 0; i < array.Count; i++)
                {
                    ModProfile entry = array[i];

                    if (actions[i] == StaleArrayAction.SkipHasFile)
                    {
                        BetterModsModSystem.Logger?.Notification(
                            "[BetterMods] Profile '{0}' ({1}) in {2} already has a profile file; the file is kept and the copy in {3} is dropped.",
                            entry.Name, entry.Id, ConfigFileName, ConfigFileName);
                        continue;
                    }

                    if (actions[i] == StaleArrayAction.ImportWithNewId)
                    {
                        string old = entry.Id;
                        entry.Id = Guid.NewGuid().ToString();
                        BetterModsModSystem.Logger?.Warning(
                            "[BetterMods] Profile '{0}' in {1} had {2}; it was given {3}.",
                            entry.Name, ConfigFileName, string.IsNullOrWhiteSpace(old) ? "no Id" : "a repeated Id (" + old + ")", entry.Id);
                    }

                    profiles.Add(entry);
                    imported++;
                }

                BetterModsModSystem.Logger?.Notification(
                    "[BetterMods] Moving {0} profile(s) from {1} into their own files in {2}.", imported, ConfigFileName, SafeProfileFolder());
            }

            int adopted = 0;
            foreach (ModProfile profile in profiles)
            {
                string version = ProfileGameVersionRules.AdoptedVersion(profile.GameVersion, ClientGameVersion);
                if (!string.Equals(version, profile.GameVersion ?? "", StringComparison.Ordinal))
                {
                    profile.GameVersion = version;
                    adopted++;
                }

                profile.FormatVersion = ProfileFileRules.FormatVersionToWrite(profile.FormatVersion);
            }

            if (adopted > 0)
            {
                BetterModsModSystem.Logger?.Notification(
                    "[BetterMods] {0} profile(s) had no game version; they are now profiles for {1}.", adopted, ProfileGameVersionRules.LogLabel(ClientGameVersion));
            }

            return listed;
        }

        /// <summary>The legacy array exactly as read, kept only while <see cref="keepLegacyArray"/> holds.</summary>
        private static List<ModProfile> legacyArrayAsRead;

        /// <summary>
        /// The one-time copy of <c>bettermods.json</c> before its profiles are moved out
        /// (<see cref="MigrationBackupFilePath"/>). An existing copy is never overwritten - a later array
        /// (an older build wrote one back) is covered by the routine <c>.bak</c> the next save leaves.
        /// True when a copy exists now, or there is no source file to copy.
        /// </summary>
        private static bool BackUpBeforeMigration(string rawConfigPath)
        {
            try
            {
                string backup = MigrationBackupFilePath;
                if (File.Exists(backup) || !File.Exists(rawConfigPath)) return true;

                File.Copy(rawConfigPath, backup, overwrite: false);
                BetterModsModSystem.Logger?.Notification("[BetterMods] Kept a copy of {0} before moving its profiles out: {1}.", ConfigFileName, backup);
                return true;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error(
                    "[BetterMods] Could not back up {0} before moving its profiles out ({1}); the profiles are written to their own files but also stay in {2} for now.",
                    rawConfigPath, e.Message, ConfigFileName);
                return false;
            }
        }

        /// <summary>
        /// Sets the legacy array that <c>bettermods.json</c> is written with: the profiles that have no
        /// file yet (normally none, so the key is left out), or the array as read while its migration
        /// backup is missing. Caller holds the lock.
        /// </summary>
        private static void SyncLegacyArray()
        {
            if (keepLegacyArray && legacyArrayAsRead != null)
            {
                config.Profiles = legacyArrayAsRead;
                return;
            }

            List<ModProfile> unfiled = profiles.Where(p => !fileOf.ContainsKey(p.Id)).ToList();
            config.Profiles = unfiled.Count > 0 ? unfiled : null;
        }

        private static string SafeProfileFolder()
        {
            try
            {
                return ProfileFiles.Folder;
            }
            catch (Exception)
            {
                return "the profiles folder";
            }
        }

        /// <summary>What one attempt at reading a config file produced.</summary>
        private enum ReadOutcome
        {
            Ok,

            /// <summary>No such file. Safe to seed.</summary>
            Missing,

            /// <summary>The bytes could not be obtained. NOT safe to seed.</summary>
            Unreadable,

            /// <summary>The bytes were obtained and are not a config. Safe to seed once preserved.</summary>
            Corrupt
        }

        private static ReadOutcome ReadConfigFile(string path, out BetterModsConfig result)
        {
            result = null;

            string json;
            try
            {
                if (!File.Exists(path)) return ReadOutcome.Missing;
                json = File.ReadAllText(path);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not read {0}: {1}", path, e.Message);
                return ReadOutcome.Unreadable;
            }

            // A zero-length file is what an interrupted write leaves behind, not a valid config.
            if (string.IsNullOrWhiteSpace(json)) return ReadOutcome.Corrupt;

            try
            {
                result = JsonConvert.DeserializeObject<BetterModsConfig>(json);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] {0} is not readable as a config: {1}", path, e.Message);
                return ReadOutcome.Corrupt;
            }

            return result != null ? ReadOutcome.Ok : ReadOutcome.Corrupt;
        }

        /// <summary>
        /// Moves an unparseable config out of the way so the recovery that follows cannot destroy it.
        /// Returns false when it could not be moved, which means nothing may be written at all.
        /// </summary>
        private static bool PreserveCorruptFile(string path)
        {
            try
            {
                string target = path + ".corrupt";
                if (File.Exists(target))
                {
                    // Keep the first one: it is the closest to whatever went wrong.
                    target = path + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".corrupt";
                }

                File.Move(path, target);
                BetterModsModSystem.Logger?.Error("[BetterMods] Preserved the unreadable config as {0}.", target);
                return true;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error(
                    "[BetterMods] Could not preserve the unreadable config {0}: {1}", path, e.Message);
                return false;
            }
        }

        /// <summary>Enters the "the file is there, we cannot read it, touch nothing" state.</summary>
        private static void Suspend()
        {
            PersistenceSuspended = true;
            lastWrittenJson = null;

            if (suspensionLogged) return;
            suspensionLogged = true;

            BetterModsModSystem.Logger?.Error(
                "[BetterMods] {0} exists but could not be read. Profiles are running from memory " +
                "and this file will not be written until it can be read again, so it cannot be overwritten by defaults.", ConfigFilePath);
        }

        /// <summary>Drops structurally broken entries rather than letting them poison the GUI.</summary>
        private static void Normalise()
        {
            profiles ??= new List<ModProfile>();
            profiles.RemoveAll(p => p == null);

            foreach (ModProfile p in profiles)
            {
                // LoadProfiles already gave every loaded profile an Id; this only guards the rest.
                if (string.IsNullOrWhiteSpace(p.Id)) p.Id = Guid.NewGuid().ToString();
                if (p.Name == null) p.Name = "";
                if (p.DisabledMods == null) p.DisabledMods = new List<string>();
                if (p.GameVersion == null) p.GameVersion = "";
            }
        }

        /// <summary>
        /// First run on this client: one profile seeded from whatever the player already has disabled,
        /// stamped for the running game version. Also when every stored profile is for another game
        /// version (the other install made them): the seed is then a profile for this client holding
        /// exactly what is set now, and the others stay hidden, untouched, for migrating through Import.
        /// When the live setting cannot be read there is no profile yet - an empty one would switch
        /// every mod on when applied - and <see cref="EnsureLoaded"/> tries again.
        /// </summary>
        private static bool SeedIfEmpty()
        {
            if (profiles.Any(Visible)) return false;
            if (!TryReadClientDisabledMods(out List<string> disabled)) return false;

            ModProfile seed = new ModProfile(NextAutoName(), disabled, ClientGameVersion);
            profiles.Add(seed);

            // The seed IS the current setting, so it truthfully is what is applied now.
            config.ActiveProfileId = seed.Id;

            // The seed IS the current setting, so this is a baseline we know to be true — which means
            // the very first session can already tell an outside change from one of ours.
            SetBaseline(disabled);
            return true;
        }

        /// <summary>
        /// Brings a config read off disk up to <see cref="BetterModsConfig.CurrentVersion"/>.
        /// Returns true when something actually changed, so <see cref="Load"/> can write it back.
        /// <para>
        /// v1 → v2 added <see cref="BetterModsConfig.SavegameBindings"/>; v2 → v3 added
        /// <see cref="SavegameBinding.ModList"/>; v3 → v4 added
        /// <see cref="BetterModsConfig.LastAppliedClientDisabled"/> and the bare-<c>modid</c> disabled
        /// entry; v4 → v5 added <see cref="BetterModsConfig.TrustedLinkHosts"/>; v5 → v6 added
        /// <see cref="ModProfile.GameVersion"/>. All are additive: the older file has no such key, so Newtonsoft leaves the field at
        /// its initialiser and there is nothing to convert. The only real work is tolerating an
        /// explicit <c>null</c> and dropping broken entries. Older files therefore keep working
        /// untouched — a v3 file simply has no baseline (so the first reconciliation only records one)
        /// and no bare ids (so every surface behaves exactly as it did).
        /// </para>
        /// <para>
        /// Bare ids are no longer written at all. Those a v4+ file still holds are not converted here:
        /// that needs the installed mods, which the menu may not have listed yet, so
        /// <see cref="MigrateBareIds"/> does it with every reconciliation, idempotently, and no schema
        /// bump marks it.
        /// </para>
        /// <para>
        /// A null <c>ModList</c> is left null on purpose — it is the "never observed" state and is not
        /// the same thing as an observed empty list.
        /// </para>
        /// </summary>
        private static bool Migrate()
        {
            bool changed = false;

            if (config.SavegameBindings == null)
            {
                config.SavegameBindings = new List<SavegameBinding>();
                changed = true;
            }

            int removed = config.SavegameBindings.RemoveAll(b =>
                b == null || string.IsNullOrWhiteSpace(b.ProfileId) ||
                (string.IsNullOrWhiteSpace(b.SavegameId) && string.IsNullOrWhiteSpace(b.SaveFilePath)));
            if (removed > 0) changed = true;

            foreach (SavegameBinding binding in config.SavegameBindings)
            {
                if (binding.ModList == null) continue;
                if (binding.ModList.RemoveAll(string.IsNullOrWhiteSpace) > 0) changed = true;
            }

            // Null is "no baseline" and must survive; an empty-but-present one is a real answer.
            if (config.LastAppliedClientDisabled != null &&
                config.LastAppliedClientDisabled.RemoveAll(string.IsNullOrWhiteSpace) > 0)
            {
                changed = true;
            }

            // v5. Absent (an older file) or null is "trusts nothing"; anything that is not a plain
            // lower-case host name is dropped rather than half-honoured.
            List<string> hosts = CleanTrustedHosts(config.TrustedLinkHosts);
            if (config.TrustedLinkHosts == null || !hosts.SequenceEqual(config.TrustedLinkHosts, StringComparer.Ordinal))
            {
                config.TrustedLinkHosts = hosts;
                changed = true;
            }

            // v6 added ModProfile.GameVersion; v7 moved the profiles into their own files. Both are
            // handled by LoadProfiles (legacy profiles are adopted for this client there), not here.

            // Never LOWER the schema version: a file a newer BetterMods wrote keeps its number, so that
            // build does not treat its own data as old. Unknown keys survive through [JsonExtensionData].
            int version = ProfileGameVersionRules.SchemaVersionToWrite(config.Version, BetterModsConfig.CurrentVersion);
            if (config.Version > BetterModsConfig.CurrentVersion)
            {
                BetterModsModSystem.Logger?.Notification(
                    "[BetterMods] {0} was written by a newer BetterMods (schema v{1}, this build writes v{2}). Keys this build does not know are kept as they are.",
                    ConfigFileName, config.Version, BetterModsConfig.CurrentVersion);
            }

            if (config.Version != version)
            {
                config.Version = version;
                changed = true;
            }

            return changed;
        }

        private static List<string> CleanTrustedHosts(IEnumerable<string> hosts)
        {
            List<string> cleaned = new List<string>();
            if (hosts == null) return cleaned;

            foreach (string raw in hosts)
            {
                string host = raw?.Trim().ToLowerInvariant();
                if (!ModUpdateRules.IsTrustableHostName(host) || cleaned.Contains(host)) continue;
                cleaned.Add(host);
            }

            return cleaned;
        }

        // ---------------------------------------------------------------- early load of other mods

        /// <summary>
        /// The player's "Allow other mods to load early" setting (<see cref="BetterModsConfig.AllowEarlyLoad"/>,
        /// default on). Only <c>Startup.EarlyLoader</c> asks, once, at a hooked startup.
        /// </summary>
        public static bool AllowEarlyLoad
        {
            get
            {
                lock (Lock)
                {
                    EnsureLoaded();
                    return config == null || config.AllowEarlyLoad;
                }
            }
        }

        // ---------------------------------------------------------------- diagnostics recorder

        /// <summary>
        /// The diagnostics recorder's settings (<see cref="BetterModsConfig.Diagnostics"/>), normalized - a
        /// copy, defaults (off) when absent. <c>Diagnostics.DiagnosticsRecorder.Start</c> asks once per launch,
        /// from <c>PatchBootstrap</c> right after the store is loaded; the Mods screen's Diagnostics button asks
        /// for its tooltip and its "turn it on?" question.
        /// </summary>
        public static Diagnostics.DiagnosticsSettings DiagnosticsConfig
        {
            get
            {
                lock (Lock)
                {
                    EnsureLoaded();
                    return Diagnostics.DiagnosticsSettings.Normalized(config?.Diagnostics);
                }
            }
        }

        /// <summary>
        /// Switches diagnostics recording on in <c>bettermods.json</c> (<c>Diagnostics.Enabled</c>; the other
        /// diagnostics settings are kept) and saves. It takes effect at the next launch - the recorder reads the
        /// setting once per process. False when the save failed or persistence is suspended (the change then
        /// lasts for this session only, like every other change). Never throws.
        /// </summary>
        public static bool EnableDiagnostics() => SetDiagnosticsEnabled(true);

        /// <summary>
        /// Sets <c>Diagnostics.Enabled</c> in <c>bettermods.json</c> (the other diagnostics settings are kept) and
        /// saves - the card's diagnostics toggle. Like <see cref="EnableDiagnostics"/> it takes effect at the next
        /// launch; switching off never touches recorded data. False when the save failed or persistence is
        /// suspended (the change then lasts for this session only). Never throws.
        /// </summary>
        public static bool SetDiagnosticsEnabled(bool enabled)
        {
            try
            {
                lock (Lock)
                {
                    EnsureLoaded();
                    config.Diagnostics ??= new Diagnostics.DiagnosticsSettings();
                    config.Diagnostics.Enabled = enabled;
                    return Save();
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not switch diagnostics recording {0}", enabled ? "on." : "off.");
                BetterModsModSystem.Logger?.Error(e);
                return false;
            }
        }

        // ---------------------------------------------------------------- "Settings" on BetterMods' own card

        /// <summary>
        /// The options "Settings" on BetterMods' own card shows (<see cref="OwnSettings"/>), as a copy. Null when
        /// they could not be read (logged). Never throws.
        /// </summary>
        public static JObject ReadOwnSettings()
        {
            try
            {
                lock (Lock)
                {
                    EnsureLoaded();
                    return OwnSettings.Read(config);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not read BetterMods' own settings.");
                BetterModsModSystem.Logger?.Error(e);
                return null;
            }
        }

        /// <summary>
        /// Stores the options the player changed there, and only those, with one <see cref="Save"/>. True once
        /// <c>bettermods.json</c> holds them, even if a profile file could not be written (logged). False with a
        /// reason when they were not stored or persistence is suspended. Unlike other changes they then do NOT
        /// last for the session: the editor says they were not saved, so the old values come back. Never throws.
        /// </summary>
        public static bool SaveOwnSettings(IReadOnlyList<KeyValuePair<ConfigSettingEdit, JToken>> writes, out string error)
        {
            error = null;
            try
            {
                lock (Lock)
                {
                    EnsureLoaded();
                    if (PersistenceSuspended)
                    {
                        error = Tr.T("the profile config is unreadable");
                        return false;
                    }

                    bool allowEarlyLoad = config.AllowEarlyLoad;
                    List<string> hosts = config.TrustedLinkHosts;
                    Diagnostics.DiagnosticsSettings diagnostics = config.Diagnostics;

                    bool stored = false;
                    try
                    {
                        OwnSettings.Apply(config, writes);
                        bool allSaved = Save();
                        string json = allSaved ? null : Serialize();
                        stored = allSaved || (json != null && string.Equals(json, lastWrittenJson, StringComparison.Ordinal));

                        if (!stored)
                        {
                            error = Tr.T("the file could not be written ({0})", ConfigFileName);
                            return false;
                        }

                        if (!allSaved)
                        {
                            BetterModsModSystem.Logger?.Warning("[BetterMods] Own settings are stored in {0}, but a profile file could not be written. The next save tries it again.",
                                ConfigFileName);
                        }

                        BetterModsModSystem.Logger?.Notification("[BetterMods] Own settings changed: {0}.",
                            string.Join(", ", writes.Select(write => write.Key.Setting.Path)));
                        return true;
                    }
                    finally
                    {
                        // The file was not written, or something threw before it was.
                        if (!stored)
                        {
                            config.AllowEarlyLoad = allowEarlyLoad;
                            config.TrustedLinkHosts = hosts;
                            config.Diagnostics = diagnostics;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not save BetterMods' own settings.");
                BetterModsModSystem.Logger?.Error(e);
                error = e.Message;
                return false;
            }
        }

        // ---------------------------------------------------------------- trusted link hosts

        /// <summary>
        /// True when the player chose "always trust" for <paramref name="host"/> (exact, ordinal match on
        /// the lower-case name). Only <c>ModPageLinks</c> asks, and only for a page address it built and
        /// re-validated itself.
        /// </summary>
        public static bool IsTrustedLinkHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;

            lock (Lock)
            {
                EnsureLoaded();
                return config.TrustedLinkHosts != null && config.TrustedLinkHosts.Contains(host, StringComparer.Ordinal);
            }
        }

        /// <summary>
        /// Remembers <paramref name="host"/> as trusted and saves. False (nothing stored) for anything that
        /// is not a plain lower-case DNS name. While persistence is suspended the trust lasts for the
        /// session only, like every other change.
        /// </summary>
        public static bool TrustLinkHost(string host)
        {
            if (!ModUpdateRules.IsTrustableHostName(host)) return false;

            lock (Lock)
            {
                EnsureLoaded();
                config.TrustedLinkHosts ??= new List<string>();
                if (!config.TrustedLinkHosts.Contains(host, StringComparer.Ordinal)) config.TrustedLinkHosts.Add(host);
                Save();
                return true;
            }
        }

        /// <summary>
        /// Writes the config via a flushed temp file + replace, so neither a crash mid-write nor a
        /// power loss can leave a truncated or zero-length config behind. Returns false on failure
        /// (logged, never thrown).
        /// <para>
        /// Three things make this safe rather than merely tidy. The temp file is flushed all the way
        /// THROUGH the OS cache before it is swapped in, so the replace cannot publish a file whose
        /// bytes are still in flight. The replace keeps the outgoing file as <c>.bak</c>, which is
        /// what <see cref="Load"/> recovers from. And the fallback for a filesystem that refuses
        /// <see cref="File.Replace"/> copies before it deletes and restores if the move fails, so
        /// there is no window in which the config simply does not exist.
        /// </para>
        /// <para>
        /// A save whose content is byte-identical to the last one is skipped. Vanilla runs
        /// <c>LoadModCells</c> twice per rebuild of the mods screen and every rebuild re-resolves
        /// every version group, so without this a tab switch is several full rewrites of a file
        /// nothing changed in.
        /// </para>
        /// <para>
        /// Since schema v7 the profiles are separate files and are written FIRST, each only when its own
        /// JSON changed (<see cref="SaveProfileFiles"/>) - so editing one profile writes that one file.
        /// <c>bettermods.json</c> follows, carrying a legacy array only for profiles that still have no
        /// file. False when anything failed to write.
        /// </para>
        /// </summary>
        public static bool Save()
        {
            lock (Lock)
            {
                if (PersistenceSuspended)
                {
                    // Logged once by Suspend(); saying it again per save would drown the log.
                    return false;
                }

                bool filesWritten = SaveProfileFiles();
                SyncLegacyArray();

                return SaveConfigFile() && filesWritten;
            }
        }

        /// <summary>
        /// Writes every profile whose JSON differs from what its file holds, in its own file
        /// (<see cref="ProfileFiles.Write"/>, atomic). A profile with no file yet gets
        /// <see cref="ProfileFileRules.FileNameFor"/> its name; a renamed one whose file name no longer
        /// fits (<see cref="ProfileFileRules.FileNameFits"/>) has its file MOVED first - if the move
        /// fails it keeps its old name. False when any write failed; those are retried on the next save
        /// and, until then, a profile with no file at all stays in <c>bettermods.json</c>'s legacy array.
        /// Caller holds the lock.
        /// </summary>
        private static bool SaveProfileFiles()
        {
            bool ok = true;
            List<string> taken = null;

            foreach (ModProfile profile in profiles)
            {
                string json = ProfileFiles.Serialize(profile);
                if (json == null)
                {
                    ok = false;
                    continue;
                }

                fileOf.TryGetValue(profile.Id, out string name);
                bool rename = name != null && !ProfileFileRules.FileNameFits(name, profile.Name);

                if (name != null && !rename &&
                    writtenJson.TryGetValue(profile.Id, out string onDisk) && string.Equals(onDisk, json, StringComparison.Ordinal))
                {
                    continue;
                }

                if (name == null || rename)
                {
                    taken ??= ProfileFiles.AllNames();
                    string target = taken != null ? ProfileFileRules.FileNameFor(profile.Name, taken) : null;

                    if (target != null && name == null)
                    {
                        name = target;
                        taken.Add(target);
                    }
                    else if (target != null && ProfileFiles.Move(name, target))
                    {
                        BetterModsModSystem.Logger?.Notification("[BetterMods] Profile '{0}' renamed: its file {1} is now {2}.", profile.Name, name, target);
                        taken.Add(target);
                        name = target;
                        fileOf[profile.Id] = target;
                    }
                }

                if (name == null)
                {
                    ok = false;
                    continue;
                }

                if (ProfileFiles.Write(name, json))
                {
                    fileOf[profile.Id] = name;
                    writtenJson[profile.Id] = json;
                }
                else
                {
                    ok = false;
                }
            }

            return ok;
        }

        /// <summary><c>bettermods.json</c> itself; the body <see cref="Save"/> always had. Caller holds the lock.</summary>
        private static bool SaveConfigFile()
        {
            {
                string path = ConfigFilePath;

                try
                {
                    string json = Serialize();
                    if (json == null) return false;
                    if (string.Equals(json, lastWrittenJson, StringComparison.Ordinal)) return true;

                    string dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                    string tmp = path + ".tmp";
                    WriteFlushed(tmp, json);

                    if (File.Exists(path)) Swap(tmp, path);
                    else File.Move(tmp, path);

                    lastWrittenJson = json;
                    return true;
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not write {0}.", path);
                    BetterModsModSystem.Logger?.Error(e);
                    lastWrittenJson = null;
                    return false;
                }
            }
        }

        private static string Serialize()
        {
            try
            {
                return JsonConvert.SerializeObject(config, Formatting.Indented);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not serialise the profile config.");
                BetterModsModSystem.Logger?.Error(e);
                return null;
            }
        }

        /// <summary>
        /// Writes a file and does not return until the bytes are on the DEVICE.
        /// <c>File.WriteAllText</c> only guarantees they reached the OS, which is not enough when the
        /// very next thing we do is publish the file as the config.
        /// </summary>
        private static void WriteFlushed(string path, string json)
        {
            using (FileStream stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes(json);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }
        }

        /// <summary>
        /// Puts <paramref name="tmp"/> in place of <paramref name="path"/>, keeping the outgoing file
        /// as <see cref="BackupFilePath"/> and never leaving <paramref name="path"/> missing.
        /// </summary>
        private static void Swap(string tmp, string path)
        {
            string backup = BackupFilePath;

            try
            {
                // Atomic on NTFS, and it produces the .bak for free.
                File.Replace(tmp, path, backup, ignoreMetadataErrors: true);
                return;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning(
                    "[BetterMods] Atomic replace of {0} failed ({1}); falling back to copy + move.", path, e.Message);
            }

            // Copy FIRST: from here on the old config exists in two places, so the delete below can
            // never be the last thing that held it.
            bool haveBackup;
            try
            {
                File.Copy(path, backup, overwrite: true);
                haveBackup = true;
            }
            catch (Exception e)
            {
                haveBackup = false;
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not back up {0}: {1}", path, e.Message);
            }

            try
            {
                File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception)
            {
                if (!File.Exists(path) && haveBackup)
                {
                    // The move failed and the target is gone. Put the old config back rather than
                    // leave the player with nothing.
                    try
                    {
                        File.Copy(backup, path, overwrite: true);
                        BetterModsModSystem.Logger?.Error(
                            "[BetterMods] Could not install the new config; the previous one was restored from {0}.", backup);
                    }
                    catch (Exception restoreFailed)
                    {
                        BetterModsModSystem.Logger?.Error(
                            "[BetterMods] Could not restore {0} from {1}: {2}", path, backup, restoreFailed.Message);
                    }
                }

                throw;
            }
        }

        // ---------------------------------------------------------------- profile CRUD

        /// <summary>
        /// Creates a profile seeded by cloning another profile's disabled set —
        /// <paramref name="cloneFromId"/> when it names a known profile, the active profile
        /// otherwise. A null/blank <paramref name="name"/> auto-names it "Profile N" for the
        /// lowest free N. Null when there is nothing to clone yet (<see cref="SeedIfEmpty"/>).
        /// </summary>
        public static ModProfile CreateProfile(string name, string cloneFromId = null)
        {
            lock (Lock)
            {
                EnsureLoaded();

                ModProfile source = Find(cloneFromId) ?? ResolveActive();
                if (source == null)
                {
                    NoteProblem(SettingsUnreadable);
                    return null;
                }
                string finalName = string.IsNullOrWhiteSpace(name) ? NextAutoName() : name.Trim();

                // A copy is a new profile made on this client, whatever the source was tagged.
                ModProfile created = new ModProfile(finalName, EffectiveDisabledMods(source), ClientGameVersion);
                profiles.Add(created);
                Save();
                return created;
            }
        }

        /// <summary>
        /// Creates a profile with exactly <paramref name="disabledMods"/> as its disabled set - the
        /// profile import, which plans the whole set itself (<see cref="ProfileImportRules.Plan"/>).
        /// Entries are trimmed and de-duplicated; any entry about BetterMods itself is dropped and
        /// replaced by the live ones, as for every profile (<see cref="SharedModRule"/>). A blank
        /// <paramref name="name"/> auto-names it. Stamped for the running game version
        /// (<see cref="ClientGameVersion"/>) - also when it migrates a profile made for another one.
        /// Neither applied nor made active. Null when the
        /// profile config is not being kept (<see cref="PersistenceSuspended"/>) - an imported profile
        /// that silently vanished on restart would be worse than none. For the same reason a failed
        /// save takes the new profile out again and returns null, with the reason in
        /// <see cref="TakeWriteProblem"/>.
        /// </summary>
        public static ModProfile CreateProfileWithDisabled(string name, IEnumerable<string> disabledMods)
        {
            lock (Lock)
            {
                EnsureLoaded();

                // Both surfaces already say nothing is being saved; the caller checks first.
                if (PersistenceSuspended) return null;

                List<string> own = new List<string>();
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string entry in disabledMods ?? Enumerable.Empty<string>())
                {
                    if (string.IsNullOrWhiteSpace(entry)) continue;

                    string trimmed = entry.Trim();
                    if (SharedModRule.IsSharedEntry(trimmed) || !seen.Add(trimmed)) continue;
                    own.Add(trimmed);
                }

                List<string> effective = TryReadClientDisabledMods(out List<string> live)
                    ? SharedModRule.Project(own, live)
                    : own;

                string finalName = string.IsNullOrWhiteSpace(name) ? NextAutoName() : name.Trim();

                // Imported or migrated: either way it is now a profile for this game version.
                ModProfile created = new ModProfile(finalName, effective, ClientGameVersion);
                profiles.Add(created);

                // Kept means: it has its own file. A failure elsewhere in the same save (another
                // profile's file, bettermods.json) does not make this one less kept.
                Save();
                if (fileOf.ContainsKey(created.Id)) return created;

                // Not kept on disk, so not kept at all: anything installed into it would land in a
                // profile that is gone after a restart. Saved again so it leaves the legacy array too.
                profiles.Remove(created);
                Save();
                NoteProblem(ProfileNotSaved);
                return null;
            }
        }

        /// <summary>
        /// A deleted profile's file is renamed to <c>&lt;file&gt;.deleted</c> in the same folder
        /// (<see cref="ProfileFiles.Retire"/>) - never removed - and is never read again. Nothing on disk
        /// moves while persistence is suspended. If the rename fails the profile comes back after a
        /// restart (noted), which is the safe direction. Caller holds the lock.
        /// </summary>
        private static void RetireProfileFile(ModProfile profile)
        {
            if (profile == null || PersistenceSuspended) return;
            if (!fileOf.TryGetValue(profile.Id, out string file)) return;

            fileOf.Remove(profile.Id);
            writtenJson.Remove(profile.Id);

            if (!ProfileFiles.Retire(file)) NoteProblem(ProfileFileNotRetired);
        }

        /// <summary>
        /// Migrates a stored profile made for another game version WITHOUT downloading anything - the
        /// world-start prompt's "copy for this version": the source's disabled set is turned into an
        /// enabled list against <paramref name="installed"/>
        /// (<see cref="ProfileImportRules.FromStoredProfile"/>), planned exactly like an import
        /// (<see cref="ProfileImportRules.Plan"/>) and saved as a NEW profile with the same name, stamped
        /// for this game version (<see cref="CreateProfileWithDisabled"/>). The source is left exactly
        /// as it was, so the other install keeps it. Neither applied nor made active. Null (reason in
        /// <see cref="TakeWriteProblem"/> when there is one) when the source is unknown or the copy
        /// could not be kept.
        /// </summary>
        public static ModProfile CreateMigratedCopy(string sourceId, IEnumerable<InstalledModVersions> installed)
        {
            lock (Lock)
            {
                EnsureLoaded();

                ModProfile source = Find(sourceId);
                if (source == null)
                {
                    NoteProblem(NoProfile);
                    return null;
                }

                SharedProfile shared = ProfileImportRules.FromStoredProfile(source.Name, source.DisabledMods, installed, source.GameVersion);
                ImportPlan plan = ProfileImportRules.Plan(installed, shared);

                ModProfile created = CreateProfileWithDisabled(source.Name, plan.Disabled);
                if (created != null)
                {
                    BetterModsModSystem.Logger?.Notification(
                        "[BetterMods] Migrated a copy of profile '{0}' ({1}) to {2}: {3} mods on, {4} off. The original is unchanged.",
                        source.Name, ProfileGameVersionRules.LogLabel(source.GameVersion), ProfileGameVersionRules.LogLabel(ClientGameVersion), plan.Installed.Count, plan.TurnedOff.Count);
                }

                return created;
            }
        }

        /// <summary>
        /// Renames a profile. The name is trimmed; blank names are rejected. Duplicate names are
        /// allowed on purpose — the GUID is the identity.
        /// </summary>
        public static bool RenameProfile(string id, string newName)
        {
            lock (Lock)
            {
                EnsureLoaded();

                if (string.IsNullOrWhiteSpace(newName)) return false;

                ModProfile profile = Find(id);
                if (profile == null) return false;

                profile.Name = newName.Trim();
                Save();
                return true;
            }
        }

        /// <summary>
        /// Deletes a profile. Refuses to delete the last remaining one - and the last one for this
        /// client's game version (<see cref="Profiles"/>) - and the active one when the profile
        /// replacing it cannot be applied.
        /// <para>
        /// Deleting the ACTIVE profile promotes the first remaining one AND applies it, because the
        /// alternative is a game that boots the deleted profile's mod set while every surface shows
        /// the promoted one as active. Repointing the id without pushing the new disabled set is the
        /// one state this store must never be left in, and no caller can be relied on to finish the
        /// job — so it is done here rather than left to <see cref="ApplyProfile"/>.
        /// </para>
        /// <para>
        /// Savegame bindings pointing at the deleted profile go with it. They were already inert —
        /// <see cref="GetBoundProfileId"/> reads a dangling binding as unbound — so this only stops
        /// the file growing junk that every lookup then has to scan past.
        /// </para>
        /// </summary>
        public static bool DeleteProfile(string id)
        {
            lock (Lock)
            {
                EnsureLoaded();

                if (profiles.Count <= 1) return false;

                ModProfile profile = Find(id);
                if (profile == null) return false;

                // The last profile FOR THIS CLIENT stays too: hidden ones cannot stand in for it.
                ModProfile replacement = profiles.FirstOrDefault(p => p != profile && Visible(p));
                if (Visible(profile) && replacement == null) return false;

                if (config.ActiveProfileId == profile.Id)
                {
                    // Never promote (and apply) a profile for another game version.
                    if (replacement == null || !ApplyInternal(replacement)) return false;
                }

                profiles.Remove(profile);

                if (config.SavegameBindings != null)
                {
                    config.SavegameBindings.RemoveAll(
                        b => b != null && string.Equals(b.ProfileId, profile.Id, StringComparison.Ordinal));
                }

                SaveSelection();
                RetireProfileFile(profile);
                return true;
            }
        }

        /// <summary>
        /// Returns the profile with the given id, or null. The returned instance is the live one —
        /// callers must not mutate it; use the methods on this class instead.
        /// </summary>
        public static ModProfile FindProfile(string id)
        {
            lock (Lock)
            {
                EnsureLoaded();
                return Find(id);
            }
        }

        /// <summary>
        /// Snapshot of a profile's disabled set, in <c>"modid@version"</c> form. Returns an empty
        /// list for an unknown id, which reads as "everything enabled" — the safe direction.
        /// BetterMods' own entries always come from the live setting (<see cref="SharedModRule"/>).
        /// </summary>
        public static List<string> GetDisabledMods(string id)
        {
            lock (Lock)
            {
                EnsureLoaded();

                ModProfile profile = Find(id);
                return EffectiveDisabledMods(profile);
            }
        }

        // ---------------------------------------------------------------- the core operation

        /// <summary>
        /// Makes the profile active and pushes its disabled set into <c>ClientSettings.DisabledMods</c>,
        /// then saves client settings.
        /// <para>
        /// Blocked mods: vanilla enforces the blocklist at load/display time via
        /// <c>ModDbUtil.IsModBlocked</c> (ModLoader.cs:154, GuiScreenMods.cs:93-95), NOT by persisting
        /// blocked ids into <c>DisabledMods</c> — so in practice there is normally nothing to preserve.
        /// We are defensive anyway: any entry currently in <c>ClientSettings.DisabledMods</c> whose
        /// mod is on the blocklist is unioned into the result, so applying a profile can never
        /// silently un-block a blocked mod.
        /// </para>
        /// <para>
        /// Entries are always written in <c>"modid@version"</c> form. <c>ModLoader.DisableMods</c>
        /// matches bare ids too (ModLoader.cs:325), but the mods screen ON/OFF renderer only tests
        /// <c>"modid@version"</c> (GuiScreenMods.cs:110,131) and its switch only removes that form, so
        /// a bare id would desync the UI and could not be cleared there. A bare id from an older
        /// BetterMods is replaced before anything is applied (<see cref="MigrateBareIds"/>, run by
        /// <see cref="ReconcileActiveFromClientSettings"/>).
        /// </para>
        /// <para>
        /// The "one version on, siblings off" invariant needs nothing here: because entries are
        /// per-version, a profile that obeys it already lists every sibling, and this method copies
        /// the set verbatim. The invariant is established on write — <see cref="SetVersionSelection"/>
        /// for every toggle and version pick, and <c>ModGrouping.Build</c>, which normalises a
        /// legacy or freshly cloned profile the first time either surface displays it.
        /// </para>
        /// <para>
        /// BetterMods' own live entries are carried over untouched: no profile chooses its version or
        /// switches it on or off (<see cref="SharedModRule"/>).
        /// </para>
        /// <para>
        /// False, with nothing applied and the active profile unchanged, when the profile is unknown or
        /// the live setting cannot be read or changed (<see cref="TakeWriteProblem"/> says which).
        /// </para>
        /// </summary>
        public static bool ApplyProfile(string id)
        {
            lock (Lock)
            {
                EnsureLoaded();

                ModProfile profile = Find(id);
                if (profile == null)
                {
                    NoteProblem(NoProfile);
                    return false;
                }

                // A profile made for another game version is never applied here - migrate a copy
                // (Import on the main menu, or the world-start prompt) instead.
                if (!Visible(profile))
                {
                    BetterModsModSystem.Logger?.Warning(
                        "[BetterMods] Not applying profile '{0}': it is for {1}.", profile.Name, ProfileGameVersionRules.LogLabel(profile.GameVersion));
                    NoteProblem(OtherVersionProfile);
                    return false;
                }

                // Whatever the game changed behind our back belongs to the profile that is active
                // NOW, so it has to be collected before the active id moves.
                ReconcileActiveFromClientSettingsInternal();

                if (!ApplyInternal(profile)) return false;

                SaveSelection();
                return true;
            }
        }

        /// <summary>
        /// Makes <paramref name="profile"/> the active one and pushes its disabled set into
        /// <c>ClientSettings</c>. Caller holds the lock and is responsible for the <see cref="Save"/>.
        /// Changes nothing and returns false when the live setting cannot be read - its blocked mods'
        /// and BetterMods' own entries have to be kept - or cannot be changed.
        /// </summary>
        private static bool ApplyInternal(ModProfile profile)
        {
            if (!TryReadClientDisabledMods(out List<string> current))
            {
                NoteProblem(SettingsUnreadable);
                return false;
            }

            List<string> target = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string entry in profile.DisabledMods)
            {
                if (string.IsNullOrWhiteSpace(entry)) continue;
                string normalized = entry.Trim();
                if (seen.Add(normalized)) target.Add(normalized);
            }

            // Union back anything vanilla has disabled that is actually blocked.
            foreach (string entry in current)
            {
                if (string.IsNullOrWhiteSpace(entry)) continue;
                string normalized = entry.Trim();
                if (seen.Contains(normalized)) continue;
                if (!IsBlockedEntry(normalized)) continue;
                if (seen.Add(normalized)) target.Add(normalized);
            }

            if (!WriteClientDisabledMods(SharedModRule.Project(target, current))) return false;

            config.ActiveProfileId = profile.Id;
            return true;
        }

        // ---------------------------------------------------------------- live edits

        /// <summary>
        /// Records which version of one mod a profile uses, maintaining the "one version on, siblings
        /// off" invariant: every entry of <paramref name="allVersionKeys"/> ends up in the profile's
        /// disabled set except <paramref name="enabledKey"/>. A null <paramref name="enabledKey"/>
        /// switches the mod off entirely.
        /// <para>
        /// This is the only toggle primitive. A per-entry one cannot maintain the invariant, because
        /// enabling <c>"mymod@2.0"</c> is only meaningful together with the knowledge that
        /// <c>"mymod@1.0"</c> exists and has to go off — <c>ModLoader</c> cannot load both.
        /// </para>
        /// <para>
        /// Keys are <c>"modid@version"</c>. Does not touch <c>ClientSettings</c>; see
        /// <see cref="ApplyProfile"/> and <see cref="PushGroupToClientSettings"/> for that.
        /// Returns true when the choice now holds, whether or not it already did; false when nothing was
        /// changed (<see cref="TakeWriteProblem"/> says why). An unknown id can only hold a choice about
        /// BetterMods itself, which belongs to no profile.
        /// </para>
        /// <para>
        /// A BARE mod id is never written, and one left by an older BetterMods is cleared by any choice
        /// about that mod: the keys written say everything. The game's Mods screen can neither show nor
        /// clear a bare id, so one would keep every copy off however often the player switched it on
        /// there. Per-version keys are enough on 1.22.7: every copy the game loads is in
        /// <c>ScreenManager.allMods</c> with a key - loose <c>.cs</c>/<c>.dll</c> mods included - and
        /// that list is what both surfaces enumerate. When it cannot be read, switching a mod OFF is
        /// refused (<see cref="InstalledListUnreadable"/>) rather than guessed at: a copy nobody could
        /// list would stay on while both surfaces render the mod as off.
        /// </para>
        /// <para>
        /// For BetterMods itself the choice is not this profile's: it goes straight into
        /// <c>ClientSettings</c> and from there into every profile (<see cref="SetSharedSelection"/>).
        /// </para>
        /// </summary>
        public static bool SetVersionSelection(string profileId, IEnumerable<string> allVersionKeys, string enabledKey)
        {
            lock (Lock)
            {
                EnsureLoaded();

                bool changed = false;
                bool applied = SetVersionSelectionInternal(Find(profileId), allVersionKeys, enabledKey, ref changed);
                if (changed) SaveSelection();
                return applied;
            }
        }

        /// <summary>
        /// <see cref="SetVersionSelection"/> for several mods at once, with ONE save at the end.
        /// <para>
        /// <c>ModGrouping.Build</c> normalises every group it resolves, and both surfaces rebuild the
        /// whole list on every tab switch — vanilla even runs <c>LoadModCells</c> twice per rebuild —
        /// so a save per group turns opening the mods screen into a burst of full file rewrites.
        /// </para>
        /// <para>
        /// One result per selection, in order: whether that choice now holds. One that does not never
        /// undoes the others.
        /// </para>
        /// </summary>
        public static List<bool> SetVersionSelections(string profileId, IEnumerable<KeyValuePair<List<string>, string>> selections)
        {
            List<bool> applied = new List<bool>();
            if (selections == null) return applied;

            lock (Lock)
            {
                EnsureLoaded();

                ModProfile profile = Find(profileId);
                bool changed = false;
                foreach (KeyValuePair<List<string>, string> selection in selections)
                {
                    applied.Add(SetVersionSelectionInternal(profile, selection.Key, selection.Value, ref changed));
                }

                if (changed) SaveSelection();
                return applied;
            }
        }

        /// <summary>
        /// The body of <see cref="SetVersionSelection"/>, without the save: raises
        /// <paramref name="changed"/> when there is something to save. Caller holds the lock.
        /// </summary>
        private static bool SetVersionSelectionInternal(
            ModProfile profile, IEnumerable<string> allVersionKeys, string enabledKey, ref bool changed)
        {
            if (allVersionKeys == null) return false;

            List<string> keys = new List<string>(allVersionKeys);
            if (keys.Any(SharedModRule.IsSharedEntry)) return SetSharedSelection(keys, enabledKey, ref changed);

            if (profile == null)
            {
                NoteProblem(NoProfile);
                return false;
            }

            string enabled = string.IsNullOrWhiteSpace(enabledKey) ? null : enabledKey.Trim();

            // Off is only as complete as the list of copies: one nobody could list would stay on.
            if (enabled == null && !InstalledListReadable())
            {
                NoteProblem(InstalledListUnreadable);
                return false;
            }

            string modId = null;

            foreach (string key in keys)
            {
                // A bare id is not a version, and is never written.
                if (string.IsNullOrWhiteSpace(key) || BareIdRules.IsBareId(key)) continue;

                string entry = key.Trim();
                if (modId == null)
                {
                    WorldModList.Split(entry, out string parsed, out _);
                    modId = parsed;
                }

                bool shouldBeDisabled = !string.Equals(entry, enabled, StringComparison.OrdinalIgnoreCase);
                changed |= SetEntry(profile, entry, shouldBeDisabled);
            }

            // A bare id an older BetterMods left would keep every copy off whatever was chosen here;
            // the keys just written say everything.
            if (!string.IsNullOrEmpty(modId)) changed |= SetEntry(profile, modId, disabled: false);

            return true;
        }

        /// <summary>Adds or removes one entry from a profile's disabled set. Returns true if it moved.</summary>
        private static bool SetEntry(ModProfile profile, string entry, bool disabled)
        {
            bool isDisabled = profile.DisabledMods.Any(e => string.Equals(e, entry, StringComparison.OrdinalIgnoreCase));
            if (disabled == isDisabled) return false;

            if (disabled) profile.DisabledMods.Add(entry);
            else profile.DisabledMods.RemoveAll(e => string.Equals(e, entry, StringComparison.OrdinalIgnoreCase));

            return true;
        }

        /// <summary>
        /// Mirrors one mod's version selection straight into <c>ClientSettings.DisabledMods</c>,
        /// for when the profile being edited IS the active one and the player would otherwise see the
        /// menu disagree with what the game will load next. Same invariant as
        /// <see cref="SetVersionSelection"/>; a null <paramref name="enabledKey"/> disables all of them.
        /// False, with nothing changed, when the setting cannot be read or changed.
        /// </summary>
        public static bool PushGroupToClientSettings(List<string> allVersionKeys, string enabledKey)
        {
            return PushGroupsToClientSettings(new[] { new KeyValuePair<List<string>, string>(allVersionKeys, enabledKey) });
        }

        /// <summary>
        /// <see cref="PushGroupToClientSettings"/> for several mods at once, with ONE
        /// <c>ClientSettings</c> write at the end - the mod list toolbar's enable/disable-all. Same pair
        /// shape as <see cref="SetVersionSelections"/>, which has already written any choice about
        /// BetterMods itself; those are skipped here.
        /// </summary>
        public static bool PushGroupsToClientSettings(IEnumerable<KeyValuePair<List<string>, string>> selections)
        {
            if (selections == null) return false;

            lock (Lock)
            {
                if (!TryReadClientDisabledMods(out List<string> disabled))
                {
                    NoteProblem(SettingsNotUpdated);
                    return false;
                }

                bool any = false;
                bool? listReadable = null;

                foreach (KeyValuePair<List<string>, string> selection in selections)
                {
                    if (selection.Key == null || selection.Key.Any(SharedModRule.IsSharedEntry)) continue;

                    // Same refusal as SetVersionSelection: an off is only as complete as the list.
                    if (string.IsNullOrWhiteSpace(selection.Value) && !(listReadable ??= InstalledListReadable()))
                    {
                        NoteProblem(InstalledListUnreadable);
                        continue;
                    }

                    ApplyGroupToDisabledList(disabled, selection.Key, selection.Value);
                    any = true;
                }

                return !any || WriteClientDisabledMods(disabled, SettingsNotUpdated);
            }
        }

        /// <summary>
        /// The body of <see cref="PushGroupToClientSettings"/> against a list in hand: every key off
        /// except <paramref name="enabledKey"/> (all of them when the mod is off). Never writes a bare
        /// id, and clears one an older BetterMods left, exactly as <see cref="SetVersionSelection"/>
        /// does for the profile, so the two never disagree.
        /// </summary>
        private static void ApplyGroupToDisabledList(List<string> disabled, IEnumerable<string> allVersionKeys, string enabledKey)
        {
            string enabled = string.IsNullOrWhiteSpace(enabledKey) ? null : enabledKey.Trim();
            string modId = null;

            foreach (string key in allVersionKeys)
            {
                if (string.IsNullOrWhiteSpace(key) || BareIdRules.IsBareId(key)) continue;

                string entry = key.Trim();
                if (modId == null)
                {
                    WorldModList.Split(entry, out string parsed, out _);
                    modId = parsed;
                }

                disabled.RemoveAll(e => string.Equals(e, entry, StringComparison.OrdinalIgnoreCase));
                if (!string.Equals(entry, enabled, StringComparison.OrdinalIgnoreCase)) disabled.Add(entry);
            }

            if (!string.IsNullOrEmpty(modId))
            {
                string bare = modId;
                disabled.RemoveAll(e => string.Equals(e?.Trim(), bare, StringComparison.OrdinalIgnoreCase));
            }
        }

        /// <summary>
        /// Folds freshly installed mod versions into every profile in ONE transaction, so that only the
        /// profile the player was looking at switches to them.
        /// <para>
        /// Profiles store DISABLED sets, so a new <c>modid@version</c> is ON in every profile that does
        /// not list it - and <c>ModGrouping</c>'s normalisation would then snap each of those profiles
        /// onto the new version the next time it was displayed, silently breaking any deliberate pin.
        /// So, per installed version (<c>Key</c> = every key the mod had before, <c>Value</c> = the new
        /// key):
        /// </para>
        /// <list type="bullet">
        /// <item>the viewed profile, if it had the mod ON, selects the new version (the old ones go
        /// off, exactly as picking it from the version menu would);</item>
        /// <item>the viewed profile with the mod OFF, and every other profile, get the new key added to
        /// their disabled set - nothing about them changes, whether they had the mod on at an older
        /// version or off;</item>
        /// <item><c>ClientSettings</c> follows the ACTIVE profile the same way - its selection when the
        /// active profile is the viewed one and has the mod on, else the new key disabled - written
        /// through <see cref="WriteClientDisabledMods"/>, so the baseline moves with it and
        /// <see cref="ReconcileActiveFromClientSettings"/> reads the write as ours, not a foreign
        /// edit.</item>
        /// </list>
        /// <para>
        /// Anything changed behind our back is reconciled into the active profile FIRST, so it is
        /// attributed before our own write moves the baseline. One save at the end. Unknown viewed ids
        /// are fine: every profile is then treated as "other".
        /// </para>
        /// <para>
        /// <paramref name="enableInViewed"/> is the dependency fixer's variant: the viewed profile
        /// selects the new version even when it had the mod OFF or did not have it at all (the whole
        /// point of downloading a missing dependency is that the profile needing it uses it). Every
        /// other profile is still pinned exactly as above.
        /// </para>
        /// <para>
        /// None of the per-profile rules apply to BetterMods itself. Its state is shared, so the new
        /// version is selected for every profile when it was on (or <paramref name="enableInViewed"/>)
        /// and stays off when it was off - see <see cref="SharedModRule.Install"/>. What was installed
        /// before is read now, not taken from the click, so it covers copies installed since then;
        /// <paramref name="installedPath"/>, the new file, is not one of them.
        /// </para>
        /// <para>
        /// False when <c>ClientSettings</c> could not be read or changed. The profiles then still hold
        /// the result for every other mod, but nothing was selected for BetterMods: its file is only
        /// installed, and what the game loads next is whatever the live setting says.
        /// </para>
        /// </summary>
        public static bool AdoptInstalledVersions(
            string viewedProfileId, IEnumerable<KeyValuePair<List<string>, string>> installs,
            bool enableInViewed = false, string installedPath = null)
        {
            if (installs == null) return false;

            lock (Lock)
            {
                EnsureLoaded();

                ReconcileActiveFromClientSettingsInternal();

                ModProfile viewed = Find(viewedProfileId);

                // The profile whose set ClientSettings holds - of any game version. A stand-in active
                // profile (HiddenActiveProfile set) was never applied, so the live setting must not
                // follow its selection.
                ModProfile active = Applied();
                bool clientKnown = TryReadClientDisabledMods(out List<string> client);
                bool clientTouched = false;
                string sharedInstall = null;

                foreach (KeyValuePair<List<string>, string> install in installs)
                {
                    if (string.IsNullOrWhiteSpace(install.Value)) continue;

                    string newKey = install.Value.Trim();
                    WorldModList.Split(newKey, out string modId, out string version);
                    if (string.IsNullOrEmpty(modId) || string.IsNullOrEmpty(version)) continue;

                    if (SharedModRule.IsShared(modId))
                    {
                        List<string> before = InstalledSharedKeys(out bool listReadable, installedPath);
                        if (!listReadable && install.Key != null) before.AddRange(install.Key);

                        // The key exactly as the archive gives it, which is what the game will look for.
                        client = SharedModRule.Install(client, before, install.Value, enableInViewed, out bool sharedOn);
                        clientTouched = true;

                        // Said only once it is true.
                        sharedInstall = "[BetterMods] Installed " + newKey + "; " +
                            (sharedOn ? "it is now selected for every profile." : "BetterMods is off, so it stays off for every profile.");
                        continue;
                    }

                    List<string> existing = new List<string>();
                    foreach (string key in install.Key ?? new List<string>())
                    {
                        if (string.IsNullOrWhiteSpace(key)) continue;
                        if (string.Equals(key.Trim(), newKey, StringComparison.OrdinalIgnoreCase)) continue;
                        existing.Add(key.Trim());
                    }

                    List<string> allKeys = new List<string>(existing) { newKey };

                    bool viewedOn = viewed != null && (enableInViewed || IsGroupOn(viewed, modId, existing));

                    foreach (ModProfile profile in profiles)
                    {
                        bool ignored = false;
                        if (profile == viewed && viewedOn) SetVersionSelectionInternal(profile, allKeys, newKey, ref ignored);
                        else SetEntry(profile, newKey, disabled: true);
                    }

                    if (active == viewed && viewedOn)
                    {
                        ApplyGroupToDisabledList(client, allKeys, newKey);
                    }
                    else if (!client.Any(e => string.Equals(e?.Trim(), newKey, StringComparison.OrdinalIgnoreCase)))
                    {
                        client.Add(newKey);
                    }

                    clientTouched = true;

                    BetterModsModSystem.Logger?.Notification(
                        "[BetterMods] Installed {0}; {1}, every other profile keeps its previous choice.",
                        newKey, viewedOn ? "profile '" + viewed.Name + "' now uses it" : "no profile was switched to it");
                }

                bool written = !clientTouched || (clientKnown && WriteClientDisabledMods(client));
                SaveSelection();

                if (!written)
                {
                    BetterModsModSystem.Logger?.Error(
                        "[BetterMods] The game's disabled-mods setting could not be updated for what was just installed.{0}",
                        sharedInstall != null ? " No BetterMods version was selected." : "");
                }
                else if (sharedInstall != null)
                {
                    BetterModsModSystem.Logger?.Notification("{0}", sharedInstall);
                }

                return written;
            }
        }

        /// <summary>
        /// Whether a profile has a mod switched ON: not disabled by bare id, and at least one of its
        /// known versions not in the disabled set. Caller holds the lock.
        /// </summary>
        private static bool IsGroupOn(ModProfile profile, string modId, List<string> versionKeys)
        {
            if (profile.DisabledMods.Any(e => string.Equals(e?.Trim(), modId, StringComparison.OrdinalIgnoreCase))) return false;

            foreach (string key in versionKeys)
            {
                if (!profile.DisabledMods.Any(e => string.Equals(e?.Trim(), key, StringComparison.OrdinalIgnoreCase))) return true;
            }

            return false;
        }

        /// <summary>
        /// Folds changes something ELSE made to <c>ClientSettings.DisabledMods</c> back into the
        /// active profile. Returns true when the profile changed.
        /// <para>
        /// The game writes that setting directly on paths we do not own — <c>ModDbUtil.MaybeEnableMod</c>
        /// when it installs or enables a mod for the player, and vanilla's own
        /// <c>GuiScreenMods.SwitchModStatus</c> for a mod we could not key. Without this the mods
        /// screen would keep rendering such a mod from the profile (our <c>LoadModCells</c> postfix
        /// overwrites <c>cell.Enabled</c>) and the next <see cref="ApplyProfile"/> would undo the
        /// change with no explanation.
        /// </para>
        /// <para>
        /// It is a DELTA against <see cref="BetterModsConfig.LastAppliedClientDisabled"/> — the last
        /// value we ourselves wrote — not a wholesale pull, and that distinction is the whole design.
        /// The active profile is legitimately allowed to differ from <c>ClientSettings</c>: the
        /// in-game dialog edits profiles without touching the live setting, on purpose, because
        /// nothing is being enabled or disabled right now. Copying the setting over the profile would
        /// silently discard exactly those edits. Only entries that MOVED since we last wrote are
        /// attributable to somebody else, so only those are applied — the game's write wins for the
        /// mod it touched, and ours wins everywhere else.
        /// </para>
        /// <para>
        /// With no baseline (a v3 config, or a first run) there is nothing to attribute a difference
        /// to, so one is recorded and nothing is changed.
        /// </para>
        /// <para>
        /// BetterMods' own entries are not part of the delta: they are copied from the live setting
        /// into every profile, and into the baseline, first (<see cref="MirrorSharedState()"/>).
        /// </para>
        /// </summary>
        public static bool ReconcileActiveFromClientSettings()
        {
            lock (Lock)
            {
                EnsureLoaded();
                return ReconcileActiveFromClientSettingsInternal();
            }
        }

        private static bool ReconcileActiveFromClientSettingsInternal()
        {
            ModProfile active = Applied();
            if (active == null) return false;

            // Unreadable is not "nothing is disabled": reading it that way would switch every mod on.
            if (!TryReadClientDisabledMods(out List<string> live)) return false;

            // Something else (vanilla's own switch, the mod DB) may have switched an early-loaded mod
            // on or off; its earlyUnload/earlyLoad runs next frame, outside this lock. Free otherwise.
            Startup.EarlyLoader.ScheduleSync();

            // Before anything is compared or mirrored: no bare id may survive in the live setting, or
            // the game keeps every copy off while each screen draws it on.
            live = MigrateBareIds(live);

            MirrorSharedState(live);

            List<string> current = Clean(live);
            List<string> baseline = config.LastAppliedClientDisabled;

            // The applied profile is for another game version: changes made here are not folded into a
            // profile this client neither shows nor may edit. The baseline still moves, so they are not
            // attributed to the next profile applied either.
            if (baseline == null || !Visible(active))
            {
                if (baseline != null && !baseline.SequenceEqual(SortedClean(current), StringComparer.OrdinalIgnoreCase))
                {
                    BetterModsModSystem.Logger?.Notification(
                        "[BetterMods] Mod enable/disable changes made outside BetterMods were not adopted into profile '{0}': it is for {1}.",
                        active.Name, ProfileGameVersionRules.LogLabel(active.GameVersion));
                }

                SetBaseline(current);
                Save();
                return false;
            }

            HashSet<string> before = new HashSet<string>(baseline, StringComparer.OrdinalIgnoreCase);
            HashSet<string> after = new HashSet<string>(current, StringComparer.OrdinalIgnoreCase);

            bool changed = false;

            // Disabled by somebody else: adopt it.
            foreach (string entry in current)
            {
                if (before.Contains(entry)) continue;
                if (SetEntry(active, entry, disabled: true)) changed = true;
            }

            // Enabled by somebody else: drop it, and drop the bare mod id with it — a mod the game
            // just installed or switched on is wanted, and a lingering bare id would keep every
            // version of it off however many times the player enabled it. MigrateBareIds has already
            // dropped that bare id from the live setting, so the profile and the game agree.
            foreach (string entry in baseline)
            {
                if (after.Contains(entry)) continue;
                if (SetEntry(active, entry, disabled: false)) changed = true;

                WorldModList.Split(entry, out string modId, out string version);
                if (string.IsNullOrEmpty(modId) || string.IsNullOrEmpty(version)) continue;
                if (SetEntry(active, modId, disabled: false)) changed = true;
            }

            if (changed)
            {
                BetterModsModSystem.Logger?.Notification(
                    "[BetterMods] Adopted mod enable/disable changes made outside BetterMods into profile '{0}'.", active.Name);
            }

            SetBaseline(current);
            Save();
            return changed;
        }

        /// <summary>
        /// The one-off migration away from bare mod ids, idempotent, so it simply runs with every
        /// reconciliation (no schema marker: once nothing holds a bare id it does nothing). Returns the
        /// live list as it now stands. Caller holds the lock and saves.
        /// <list type="number">
        /// <item>A bare id beside a key that was switched on by somebody else since BetterMods last
        /// wrote the setting (<see cref="BareIdRules.DropStaleBareIds"/>) is dropped: that copy is
        /// wanted on, and the game's Mods screen could never clear the bare id itself.</item>
        /// <item>Only when the installed list is complete: every other bare id in the live setting and
        /// in the baseline (the game's exact match), and in each stored profile for this game version
        /// (the profile match), is replaced by the key of every installed copy of that mod - the menu's
        /// list plus BetterMods copies not listed yet (<see cref="InstalledSharedKeys"/>) - so the same
        /// copies stay off (<see cref="BareIdRules.ReplaceBareIds"/>). With the list unreadable they
        /// wait for the next run.</item>
        /// <item>The same for each stored profile for ANOTHER game version (it shares this data folder,
        /// so this Mods folder), against the copies in the data folder's Mods folder only: those are the
        /// copies both installs load. A bare id with no copy there is left as it is - that install may load
        /// the mod from a folder of its own, and dropping the bare id could switch it on there; its own
        /// BetterMods replaces it against its own list.</item>
        /// </list>
        /// The live setting goes through <see cref="WriteClientSetting"/>; if that fails, live and
        /// baseline are left as they were (and in step) for the next run. No problem is left for a
        /// status line: this is not something the player did.
        /// </summary>
        private static List<string> MigrateBareIds(List<string> live)
        {
            try
            {
                if (live == null || !live.Concat(config.LastAppliedClientDisabled ?? new List<string>())
                        .Concat(profiles.SelectMany(p => p?.DisabledMods ?? new List<string>()))
                        .Any(BareIdRules.IsBareId))
                {
                    return live;
                }

                List<string> baseline = config.LastAppliedClientDisabled;
                List<string> updated = BareIdRules.DropStaleBareIds(live, baseline, out List<string> stale);

                List<string> installed = InstalledKeysForMigration(out bool listReadable, out List<string> modsFolderKeys);
                List<string> replaced = new List<string>();
                if (listReadable) updated = BareIdRules.ReplaceBareIds(updated, installed, ignoreCase: false, out replaced);

                bool liveHolds = true;
                if (stale.Count > 0 || replaced.Count > 0)
                {
                    TrMessage earlier = writeProblem;
                    liveHolds = WriteClientSetting(updated);
                    writeProblem = earlier;

                    if (liveHolds)
                    {
                        if (stale.Count > 0)
                        {
                            LogEscaped("[BetterMods] Removed the bare mod id(s) " + Quote(stale) + " from the game's disabled mods: " +
                                       "a version of each was switched on outside BetterMods, and a bare id would have kept every version off.");
                        }

                        if (replaced.Count > 0)
                        {
                            LogEscaped("[BetterMods] Replaced the bare mod id(s) " + Quote(replaced) + " in the game's disabled mods by the " +
                                       "\"modid@version\" key of each installed copy - the same copies stay off, and the game's Mods screen can now switch them.");
                        }

                        live = updated;
                    }
                    else
                    {
                        BetterModsModSystem.Logger?.Warning(
                            "[BetterMods] Could not replace the bare mod ids in the game's disabled mods; trying again next time.");
                    }
                }

                // The baseline moves with the live setting, so the rewrite is not read as somebody
                // else's edit; never alone, or the two would disagree about a bare id.
                if (liveHolds && listReadable && baseline != null)
                {
                    List<string> migratedBaseline = BareIdRules.ReplaceBareIds(baseline, installed, ignoreCase: false, out List<string> inBaseline);
                    if (inBaseline.Count > 0) SetBaseline(migratedBaseline);
                }

                // A profile for another game version is migrated against the copies both installs load
                // (the shared Mods folder), and keeps a bare id it cannot resolve from here.
                if (listReadable)
                {
                    foreach (ModProfile profile in profiles)
                    {
                        if (profile?.DisabledMods == null) continue;

                        bool own = Visible(profile);
                        List<string> migrated = BareIdRules.ReplaceBareIds(
                            profile.DisabledMods, own ? installed : modsFolderKeys, ignoreCase: true, out List<string> inProfile,
                            keepUnmatched: !own);
                        if (inProfile.Count == 0) continue;

                        profile.DisabledMods = migrated;
                        LogEscaped("[BetterMods] Profile '" + profile.Name + "'" +
                                   (own ? "" : " (" + ProfileGameVersionRules.LogLabel(profile.GameVersion) + ")") +
                                   ": replaced the bare mod id(s) " + Quote(inProfile) + " by the key of each installed copy.");
                    }
                }
            }
            catch (Exception e)
            {
                // Never worth breaking a reconciliation over: the bare ids stay, as before.
                BetterModsModSystem.Logger?.Error("[BetterMods] Migrating bare mod ids failed.");
                BetterModsModSystem.Logger?.Error(e);
            }

            return live;
        }

        /// <summary>
        /// Every installed copy's <c>"modid@version"</c>: the menu's list plus BetterMods copies it does
        /// not hold yet. <paramref name="listReadable"/> as <see cref="InstalledSharedKeys"/>.
        /// <paramref name="modsFolderKeys"/> is the part of it in the data folder's Mods folder (not the
        /// game install): what an install of another game version sharing this data folder loads too.
        /// </summary>
        private static List<string> InstalledKeysForMigration(out bool listReadable, out List<string> modsFolderKeys)
        {
            List<string> keys = new List<string>();
            modsFolderKeys = new List<string>();

            string modsFolder = GamePaths.DataPathMods;
            string install = GamePaths.Binaries;

            foreach (Vintagestory.Common.ModContainer mod in InstalledModScanner.MenuMods(ClientProgram.screenManager, out listReadable))
            {
                string key = InstalledModScanner.EntryKey(mod);
                if (key == null) continue;

                keys.Add(key);
                if (VersionPurgeRules.IsDeletableLocation(mod.SourcePath, modsFolder, install)) modsFolderKeys.Add(key);
            }

            // BetterMods' own copies are mirrored from the live setting into every profile anyway
            // (MirrorSharedState); the ones installed this session are in the Mods folder.
            List<string> shared = InstalledSharedKeys(out bool _);
            keys.AddRange(shared);
            modsFolderKeys.AddRange(shared);
            return keys;
        }

        private static string Quote(IEnumerable<string> entries)
        {
            return string.Join(", ", entries.Select(e => "'" + e + "'"));
        }

        /// <summary>The game's logger formats its message, so a brace in a mod id would throw.</summary>
        private static void LogEscaped(string message)
        {
            BetterModsModSystem.Logger?.Notification(message.Replace("{", "{{").Replace("}", "}}"));
        }

        /// <summary>Trims, drops blanks and de-duplicates a disabled-mod list.</summary>
        private static List<string> Clean(IEnumerable<string> entries)
        {
            List<string> cleaned = new List<string>();
            if (entries == null) return cleaned;

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry)) continue;
                string normalized = entry.Trim();
                if (seen.Add(normalized)) cleaned.Add(normalized);
            }

            return cleaned;
        }

        /// <summary>
        /// Records what <c>ClientSettings.DisabledMods</c> holds now as the baseline future
        /// reconciliations measure against. Sorted, so a reordering of the same set is not mistaken
        /// for a change and does not rewrite the config file.
        /// </summary>
        private static void SetBaseline(IEnumerable<string> entries)
        {
            config.LastAppliedClientDisabled = SortedClean(entries);
        }

        /// <summary><see cref="Clean"/>, sorted the way the baseline is stored.</summary>
        private static List<string> SortedClean(IEnumerable<string> entries)
        {
            List<string> cleaned = Clean(entries);
            cleaned.Sort(StringComparer.OrdinalIgnoreCase);
            return cleaned;
        }

        // ---------------------------------------------------------------- shared BetterMods state

        private static readonly UnlistedCopies Unlisted = new UnlistedCopies();

        /// <summary>
        /// A BetterMods file is on disk: just installed, or found by <c>NextSelfLoad</c>. That is all
        /// this records: whether its version is selected is for the live setting to say.
        /// </summary>
        public static void NoteInstalledShared(string key, string path)
        {
            lock (Lock)
            {
                Unlisted.Add(key, FullPath(path));
            }
        }

        /// <summary>
        /// The key of every BetterMods copy on disk: those in the menu's mod list, plus those installed
        /// this session or found on disk that it does not hold yet (<see cref="UnlistedCopies"/>) - the one set that
        /// adoption, every choice, the restart notice and the re-arm all work from.
        /// <paramref name="listReadable"/> is false when the menu's list could not be read and the set
        /// is therefore incomplete. <paramref name="exceptPath"/> is left out.
        /// </summary>
        public static List<string> InstalledSharedKeys(out bool listReadable, string exceptPath = null)
        {
            lock (Lock)
            {
                List<KeyValuePair<string, string>> listed = new List<KeyValuePair<string, string>>();
                foreach (Vintagestory.Common.ModContainer mod in InstalledModScanner.MenuMods(ClientProgram.screenManager, out listReadable))
                {
                    if (!SharedModRule.IsShared(InstalledModScanner.ModIdOf(mod))) continue;
                    listed.Add(new KeyValuePair<string, string>(FullPath(mod.SourcePath), InstalledModScanner.EntryKey(mod)));
                }

                return Unlisted.InstalledKeys(listed, path => File.Exists(path) || Directory.Exists(path), FullPath(exceptPath));
            }
        }

        private static string FullPath(string path)
        {
            try
            {
                return string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path);
            }
            catch (Exception)
            {
                return path;
            }
        }

        /// <summary>A copy of the live disabled set. False, with an empty list, when it cannot be read.</summary>
        public static bool TryGetLiveDisabledMods(out List<string> live) => TryReadClientDisabledMods(out live);

        /// <summary>
        /// After "Purge unused versions" of <paramref name="modId"/>, in the live
        /// <c>ClientSettings.DisabledMods</c>, the baseline, and every stored profile - this game version's
        /// and another's (they share the data folder, so the same Mods folder, and
        /// <see cref="MirrorSharedState(List{string})"/> already rewrites them) - with
        /// <see cref="VersionPurgeRules.CleanAfterPurge"/>: the <paramref name="stale"/>
        /// <c>modid@version</c> keys (<see cref="VersionPurgeRules.StaleDisabledKeys"/> - versions with no
        /// copy left) are dropped, and every bare id of the mod is replaced by the keys of the copies that
        /// remain, so it stays off for exactly those copies and no bare id of it is left behind.
        /// <paramref name="remainingKeys"/> is every copy still listed (the live setting, the baseline, this
        /// game version's profiles); <paramref name="modsFolderRemainingKeys"/> those in the data folder's Mods
        /// folder, for another game version's profiles, where a bare id with no such copy is kept. Every
        /// other mod's entries are left alone.
        /// <para>
        /// The live list goes through <see cref="WriteClientSetting"/> and the baseline moves only when the
        /// new value is live, by the same keys and nothing else - so whatever was changed behind our back
        /// is still there for <see cref="ReconcileActiveFromClientSettings"/>, and it can neither re-add a
        /// removed key to the active profile (live without it, baseline with it would read as "switched on
        /// elsewhere"; baseline without it, live with it as "switched off elsewhere") nor see a change that
        /// was not made. Profiles are cleaned even when the live list cannot be; one <see cref="Save"/>.
        /// </para>
        /// <para>
        /// Never throws. <see cref="PurgeKeyCleanup.Problem"/> says what could not be read, changed or
        /// saved; a suspended store is not a problem here (both surfaces already say nothing is saved).
        /// Leaves no write problem behind for the profile surfaces' status line.
        /// </para>
        /// </summary>
        public static PurgeKeyCleanup CleanDisabledListsAfterPurge(
            string modId, ICollection<string> stale, IReadOnlyCollection<string> remainingKeys, IReadOnlyCollection<string> modsFolderRemainingKeys)
        {
            PurgeKeyCleanup result = new PurgeKeyCleanup();
            if (string.IsNullOrWhiteSpace(modId)) return result;

            stale ??= new List<string>();

            lock (Lock)
            {
                TrMessage earlier = writeProblem;
                try
                {
                    EnsureLoaded();

                    bool changed = false;

                    if (!TryReadClientDisabledMods(out List<string> live))
                    {
                        result.Problem = Tr.Both(() => Tr.T("the game's own mod settings could not be read, so they keep the stale entries"));
                    }
                    else
                    {
                        List<string> cleaned = VersionPurgeRules.CleanAfterPurge(
                            live, modId, stale, remainingKeys, ignoreCase: false, keepUnresolved: false, out int liveRemoved, out List<string> liveBare);
                        bool liveHolds = true;

                        if (liveRemoved > 0 || liveBare.Count > 0)
                        {
                            writeProblem = null;
                            liveHolds = WriteClientSetting(cleaned);

                            if (!liveHolds) result.Problem = Tr.Both(() => Tr.T("the game's own mod settings could not be changed"));
                            else if (writeProblem != null) result.Problem = Tr.Both(() => Tr.T("the game could not save its settings file"));

                            if (liveHolds)
                            {
                                result.LiveRemoved = liveRemoved;
                                result.BareIdsReplaced += liveBare.Count;
                            }
                        }

                        // Null is "no baseline" and must survive. It moves only with a live value that holds,
                        // by the same rule, so the next reconciliation sees no change that was not made.
                        List<string> baseline = config.LastAppliedClientDisabled;
                        if (liveHolds && baseline != null)
                        {
                            List<string> cleanedBaseline = VersionPurgeRules.CleanAfterPurge(
                                baseline, modId, stale, remainingKeys, ignoreCase: false, keepUnresolved: false,
                                out int baselineRemoved, out List<string> baselineBare);
                            if (baselineRemoved > 0 || baselineBare.Count > 0)
                            {
                                SetBaseline(cleanedBaseline);
                                changed = true;
                            }
                        }
                    }

                    foreach (ModProfile profile in profiles)
                    {
                        if (profile?.DisabledMods == null) continue;

                        bool own = Visible(profile);
                        List<string> cleanedProfile = VersionPurgeRules.CleanAfterPurge(
                            profile.DisabledMods, modId, stale, own ? remainingKeys : modsFolderRemainingKeys,
                            ignoreCase: true, keepUnresolved: !own, out int removed, out List<string> bare);
                        if (removed == 0 && bare.Count == 0) continue;

                        profile.DisabledMods = cleanedProfile;
                        changed = true;
                        result.BareIdsReplaced += bare.Count;
                        result.ProfilesChanged++;
                        if (!own) result.OtherVersionProfilesChanged++;
                    }

                    // BetterMods itself: every profile (and the baseline) holds a verbatim copy of the LIVE
                    // entries (SharedModRule). Cleaned the same way they normally already match; this makes
                    // sure, so no profile keeps (or later re-projects) a key of a purged copy.
                    if (SharedModRule.IsShared(modId)) changed |= MirrorSharedState();

                    if (changed && !Save() && !PersistenceSuspended)
                    {
                        result.Problem ??= Tr.Both(() => Tr.T("the profiles could not be saved"));
                    }
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Cleaning the disabled lists after a purge failed.");
                    BetterModsModSystem.Logger?.Error(e);
                    result.Problem ??= Tr.Both(() => Tr.T("removing them failed ({0})", e.GetType().Name));
                }
                finally
                {
                    writeProblem = earlier;
                }
            }

            return result;
        }

        /// <summary>
        /// <paramref name="profile"/>'s disabled set as it takes effect: its own entries for every other
        /// mod (none for null), the live ones for BetterMods. Caller holds the lock.
        /// </summary>
        private static List<string> EffectiveDisabledMods(ModProfile profile)
        {
            List<string> own = profile?.DisabledMods ?? new List<string>();

            return TryReadClientDisabledMods(out List<string> live)
                ? SharedModRule.Project(own, live)
                : new List<string>(own);
        }

        /// <summary>
        /// Writes a choice about BetterMods itself to <c>ClientSettings</c> at once, whichever profile
        /// is viewed or active, and mirrors it into every profile. No other mod's entry changes, and
        /// the baseline keeps its other entries, so an outside edit is still found by the next
        /// reconciliation. True when the choice now holds in the live setting. Raises
        /// <paramref name="changed"/> when the profiles need saving. Caller holds the lock and saves.
        /// </summary>
        private static bool SetSharedSelection(List<string> versionKeys, string enabledKey, ref bool changed)
        {
            if (!TryReadClientDisabledMods(out List<string> live))
            {
                NoteProblem(SettingsUnreadable);
                return false;
            }

            // The caller's list may be missing copies installed since it was built.
            versionKeys.AddRange(InstalledSharedKeys(out bool listReadable));

            // Off is written as every copy's key, never as a bare id the game's Mods screen could not
            // clear - so it needs every copy, and with none to disable there is nothing to write.
            if (string.IsNullOrWhiteSpace(enabledKey) &&
                (!listReadable || !versionKeys.Any(key => SharedModRule.IsSharedEntry(key) && !BareIdRules.IsBareId(key))))
            {
                NoteProblem(InstalledListUnreadable);
                return false;
            }

            List<string> updated = SharedModRule.Select(live, versionKeys, enabledKey);

            if (!SharedModRule.InStep(live, updated) && !WriteClientSetting(updated))
            {
                changed |= MirrorSharedState();
                return false;
            }

            changed |= MirrorSharedState(updated);
            return true;
        }

        /// <summary>
        /// Runs <paramref name="install"/>, which puts a BetterMods file in place, without changing any
        /// choice (<see cref="SharedModRule.InstallOnly"/>). The setting is changed and saved first, so
        /// the new version is never selected, not even after a restart. False when that did not work:
        /// then nothing is installed. Whenever nothing is installed the setting is put back, also when
        /// <paramref name="install"/> throws, which is passed on. Main thread only.
        /// </summary>
        public static bool InstallSharedUnselected(string newKey, Action install)
        {
            lock (Lock)
            {
                EnsureLoaded();

                if (!TryReadClientDisabledMods(out List<string> before)) return false;

                List<string> updated = SharedModRule.InstallOnly(before, InstalledSharedKeys(out bool _), newKey);
                bool write = !SharedModRule.InStep(before, updated);

                try
                {
                    if (write)
                    {
                        // An older problem is not about this write. Any new one, also that it is not
                        // saved, means the version could still end up selected.
                        TakeWriteProblem();
                        bool written = WriteClientSetting(updated);
                        if (TakeWriteProblem() != null || !written)
                        {
                            UndoClientSetting(updated, before);
                            return false;
                        }
                    }

                    install();
                }
                catch (Exception)
                {
                    if (write) UndoClientSetting(updated, before);
                    throw;
                }

                return true;
            }
        }

        /// <summary>
        /// Puts <paramref name="before"/> back, but only if the live setting can be read and is still
        /// <paramref name="written"/>. Logged if it fails. Caller holds the lock.
        /// </summary>
        private static void UndoClientSetting(List<string> written, List<string> before)
        {
            if (TryReadClientDisabledMods(out List<string> now) && now.SequenceEqual(written, StringComparer.Ordinal))
            {
                WriteClientSetting(before);
            }

            TakeWriteProblem();
        }

        /// <summary>
        /// After <see cref="InstallSharedUnselected"/>: mirrors the live BetterMods entries into every
        /// profile. Separate, because the file is in place by then and nothing here can undo that.
        /// </summary>
        public static void SaveSharedMirror()
        {
            lock (Lock)
            {
                if (MirrorSharedState()) SaveSelection();
            }
        }

        private static bool MirrorSharedState()
        {
            return TryReadClientDisabledMods(out List<string> live) && MirrorSharedState(live);
        }

        /// <summary>
        /// Copies BetterMods' own entries from <paramref name="live"/> into every stored profile and the
        /// baseline. Never writes <c>ClientSettings</c>, never touches another mod's entry, and does
        /// nothing the second time. True when something changed. Caller holds the lock and saves.
        /// </summary>
        private static bool MirrorSharedState(List<string> live)
        {
            bool changed = false;

            foreach (ModProfile profile in profiles)
            {
                if (SharedModRule.InStep(profile.DisabledMods, live)) continue;

                profile.DisabledMods = SharedModRule.Project(profile.DisabledMods, live);
                changed = true;
            }

            // Null is "no baseline" and must survive.
            List<string> baseline = config.LastAppliedClientDisabled;
            if (baseline != null && !SharedModRule.InStep(baseline, Clean(live)))
            {
                SetBaseline(SharedModRule.Project(baseline, live));
                changed = true;
            }

            return changed;
        }

        // ---------------------------------------------------------------- savegame bindings

        /// <summary>
        /// Id of the profile a savegame is bound to, or null when it is unbound OR bound to a profile
        /// that has since been deleted. A dangling binding reads as unbound on purpose: the caller
        /// then records the active profile instead of prompting about a profile nobody can pick.
        /// </summary>
        public static string GetBoundProfileId(string savegameId, string saveFilePath)
        {
            lock (Lock)
            {
                EnsureLoaded();

                SavegameBinding binding = FindBindingInternal(savegameId, saveFilePath);
                if (binding == null) return null;

                return Find(binding.ProfileId) != null ? binding.ProfileId : null;
            }
        }

        /// <summary>
        /// Records (or updates) the binding of a savegame to a profile. Blank arguments are treated as
        /// "unknown" and leave the stored value alone, so the in-game recorder — which knows the
        /// savegame identifier but not the file path — cannot erase what the menu-side one wrote.
        /// <para>
        /// When a binding is found by path but under a different identifier, the identifier is
        /// re-keyed rather than a second binding added. That is what stops a legacy save whose
        /// identifier re-mints itself on every probe from accumulating junk entries, and it is the
        /// filename-based fallback for a save we cannot write the identifier back into.
        /// </para>
        /// <para>
        /// COPIED WORLDS. <c>SavegameIdentifier</c> lives inside the <c>.vcdbs</c>, so copying a world
        /// copies its identifier: two files then claim the same primary key. The policy is that the
        /// identifier stops being a key the moment we can SEE it is duplicated — a binding whose
        /// recorded path is a different file that still exists — and the file path takes over. The
        /// copy gets a binding of its own, seeded from nothing; the original's path, profile and
        /// recorded mod list are left exactly as they were. Neither world can then overwrite the
        /// other's data, which is what used to happen: binding the copy moved the original's binding
        /// onto the copy's path and the copy's first load replaced the original's recorded mod list,
        /// so going back to the original prompted against the copy's data.
        /// </para>
        /// </summary>
        public static bool BindSavegame(string savegameId, string saveFilePath, string worldName, string profileId)
        {
            lock (Lock)
            {
                EnsureLoaded();

                if (string.IsNullOrWhiteSpace(profileId)) return false;
                if (Find(profileId) == null) return false;
                if (string.IsNullOrWhiteSpace(savegameId) && string.IsNullOrWhiteSpace(saveFilePath)) return false;

                SavegameBinding binding = FindBindingInternal(savegameId, saveFilePath);
                bool changed = false;

                if (binding != null && IsForeignCopy(binding, savegameId, saveFilePath))
                {
                    BetterModsModSystem.Logger?.Notification(
                        "[BetterMods] Savegame identifier '{0}' is claimed by both '{1}' and '{2}' — this world is a copy. Giving it its own binding.",
                        savegameId, binding.SaveFilePath, saveFilePath);
                    binding = null;
                }

                if (binding == null)
                {
                    // No path and an identifier that is already spoken for: this is the in-game
                    // recorder looking at one of two copies and unable to say which. A third,
                    // pathless binding for the same identifier would only make the ambiguity worse.
                    if (string.IsNullOrWhiteSpace(saveFilePath) && CountBindingsWithId(savegameId) > 0)
                    {
                        BetterModsModSystem.Logger?.Notification(
                            "[BetterMods] Not binding savegame '{0}': that identifier is shared by more than one known world and no file path is available here.",
                            savegameId);
                        return false;
                    }

                    binding = new SavegameBinding();
                    config.SavegameBindings.Add(binding);
                    changed = true;
                }

                changed |= Assign(ref binding.SavegameId, savegameId);
                changed |= Assign(ref binding.SaveFilePath, saveFilePath);
                changed |= Assign(ref binding.WorldName, worldName);
                changed |= Assign(ref binding.ProfileId, profileId);

                if (changed) Save();
                return changed;
            }
        }

        /// <summary>
        /// The mods a savegame was last observed to load with, as <c>"modid@version"</c>, or null when
        /// it has never been observed. The returned list is a snapshot copy; an EMPTY list is a real
        /// answer ("it loaded no non-core mods") and must not be conflated with null.
        /// </summary>
        public static List<string> GetModList(string savegameId, string saveFilePath)
        {
            lock (Lock)
            {
                EnsureLoaded();

                SavegameBinding binding = FindBindingInternal(savegameId, saveFilePath);
                return binding?.ModList == null ? null : new List<string>(binding.ModList);
            }
        }

        /// <summary>
        /// Records the mod list a savegame actually loaded with. The latest successful load wins: the
        /// previous list is replaced outright rather than merged, because the point of the list is to
        /// describe one real load and a merged list describes none.
        /// <para>
        /// Requires a binding to already exist — callers bind first, which is what decides which
        /// profile the world is associated with. Returns true when something changed.
        /// </para>
        /// </summary>
        public static bool RecordModList(string savegameId, string saveFilePath, IEnumerable<string> modList)
        {
            if (modList == null) return false;

            lock (Lock)
            {
                EnsureLoaded();

                SavegameBinding binding = FindBindingInternal(savegameId, saveFilePath);
                if (binding == null) return false;

                List<string> cleaned = new List<string>();
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string entry in modList)
                {
                    if (string.IsNullOrWhiteSpace(entry)) continue;
                    string normalized = entry.Trim();
                    if (seen.Add(normalized)) cleaned.Add(normalized);
                }

                cleaned.Sort(StringComparer.OrdinalIgnoreCase);

                if (binding.ModList != null && binding.ModList.SequenceEqual(cleaned, StringComparer.OrdinalIgnoreCase))
                {
                    return false;
                }

                binding.ModList = cleaned;
                Save();
                return true;
            }
        }

        /// <summary>How many stored bindings carry this savegame identifier. More than one is a copy.</summary>
        private static int CountBindingsWithId(string savegameId)
        {
            if (config.SavegameBindings == null || string.IsNullOrWhiteSpace(savegameId)) return 0;

            string id = savegameId.Trim();
            return config.SavegameBindings.Count(
                b => b != null && string.Equals(b.SavegameId, id, StringComparison.Ordinal));
        }

        /// <summary>Writes a non-blank value over a field, reporting whether it actually differed.</summary>
        private static bool Assign(ref string field, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;

            string trimmed = value.Trim();
            if (string.Equals(field, trimmed, StringComparison.Ordinal)) return false;

            field = trimmed;
            return true;
        }

        /// <summary>
        /// The binding for a savegame.
        /// <para>
        /// The PATH is tried first when it is known. That is not a demotion of the identifier: a
        /// world that was renamed or moved keeps its identifier and changes path, so it misses on
        /// path and is found (and re-keyed) by id, exactly as before. What path-first buys is the
        /// copied world, where two files share one identifier and the path is the only thing that
        /// tells them apart.
        /// </para>
        /// <para>
        /// With no path — the in-game recorder, which knows the identifier and nothing else — a
        /// DUPLICATED identifier is unanswerable, so it answers nothing rather than pick a side and
        /// write one world's mod list onto the other's binding. The next start through the menu knows
        /// the path and settles it.
        /// </para>
        /// </summary>
        private static SavegameBinding FindBindingInternal(string savegameId, string saveFilePath)
        {
            if (config.SavegameBindings == null) return null;

            if (!string.IsNullOrWhiteSpace(saveFilePath))
            {
                string path = saveFilePath.Trim();
                SavegameBinding byPath = config.SavegameBindings.FirstOrDefault(
                    b => b != null && !string.IsNullOrWhiteSpace(b.SaveFilePath) &&
                         string.Equals(b.SaveFilePath, path, StringComparison.OrdinalIgnoreCase));
                if (byPath != null) return byPath;
            }

            if (string.IsNullOrWhiteSpace(savegameId)) return null;

            string id = savegameId.Trim();
            List<SavegameBinding> byId = config.SavegameBindings.FindAll(
                b => b != null && string.Equals(b.SavegameId, id, StringComparison.Ordinal));

            if (byId.Count == 1) return byId[0];
            if (byId.Count == 0) return null;

            if (string.IsNullOrWhiteSpace(saveFilePath))
            {
                BetterModsModSystem.Logger?.Notification(
                    "[BetterMods] Savegame identifier '{0}' is shared by {1} known worlds and no file path was supplied, so it cannot be told which one this is.",
                    id, byId.Count);
                return null;
            }

            // The path is known and matched none of them: this is another copy again.
            return null;
        }

        /// <summary>
        /// True when <paramref name="binding"/> was matched on identifier alone but demonstrably
        /// belongs to a DIFFERENT file that is still there — i.e. the caller is looking at a copy of
        /// that world, not at the world itself moved somewhere else.
        /// </summary>
        private static bool IsForeignCopy(SavegameBinding binding, string savegameId, string saveFilePath)
        {
            if (string.IsNullOrWhiteSpace(savegameId) || string.IsNullOrWhiteSpace(saveFilePath)) return false;
            if (string.IsNullOrWhiteSpace(binding.SaveFilePath)) return false;
            if (string.Equals(binding.SaveFilePath, saveFilePath.Trim(), StringComparison.OrdinalIgnoreCase)) return false;

            try
            {
                // A path that no longer exists means the world was moved or renamed, which is the
                // case the identifier is the key FOR. Only a file that is still there is a copy.
                return File.Exists(binding.SaveFilePath);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning(
                    "[BetterMods] Could not stat '{0}': {1}", binding.SaveFilePath, e.Message);
                return false;
            }
        }

        // ---------------------------------------------------------------- internals

        /// <summary>
        /// Idempotent <see cref="Load"/>: reads the config exactly once per process, and does nothing
        /// on every call after that. <see cref="Load"/> itself always re-reads from disk, which is why
        /// callers that only need "the store is usable" — every accessor below, and
        /// <c>PatchBootstrap</c>, which runs from both the startup hook and the mod system — go
        /// through here instead.
        /// <para>
        /// A load that failed because the file could not be READ is not treated as done: the cause is
        /// usually transient (an antivirus scan, a cloud-sync lock, a file still being written), so it
        /// is retried, throttled to one attempt per <see cref="RetryIntervalMs"/> so a locked file
        /// cannot turn every property read into a filesystem call. Until it succeeds the store runs
        /// from memory and writes nothing — see <see cref="PersistenceSuspended"/>.
        /// </para>
        /// </summary>
        public static void EnsureLoaded()
        {
            lock (Lock)
            {
                if (loaded)
                {
                    if (SeedIfEmpty()) Save();
                    return;
                }

                if (PersistenceSuspended &&
                    Environment.TickCount64 - lastLoadAttempt < RetryIntervalMs)
                {
                    return;
                }

                Load();
            }
        }

        private static ModProfile Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            return profiles.FirstOrDefault(p => p.Id == id);
        }

        /// <summary>
        /// The profile last applied - whose disabled set <c>ClientSettings</c> holds - of ANY game
        /// version, repairing a dangling/blank active id in place by pointing it at the first profile
        /// for this client (never at a hidden one). Null when there is no such profile yet
        /// (<see cref="SeedIfEmpty"/>). Caller holds the lock.
        /// </summary>
        private static ModProfile Applied()
        {
            ModProfile applied = Find(config.ActiveProfileId);
            if (applied != null) return applied;

            ModProfile first = profiles.FirstOrDefault(Visible);
            if (first == null) return null;

            config.ActiveProfileId = first.Id;
            return first;
        }

        /// <summary>
        /// <see cref="ActiveProfile"/>: the applied profile when it is for this client, else the first
        /// profile for this client as a stand-in. The stand-in is NOT written to
        /// <see cref="BetterModsConfig.ActiveProfileId"/>: the other install still finds its own active
        /// profile, and nothing claims a profile was applied that was not. Null when there is no profile
        /// for this client yet. Caller holds the lock.
        /// </summary>
        private static ModProfile ResolveActive()
        {
            ModProfile applied = Applied();
            if (applied != null && Visible(applied)) return applied;

            return profiles.FirstOrDefault(Visible);
        }

        private static string NextAutoName()
        {
            HashSet<int> taken = new HashSet<int>();
            foreach (ModProfile p in profiles)
            {
                if (p.Name == null) continue;
                if (!p.Name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase)) continue;
                if (int.TryParse(p.Name.Substring("Profile ".Length).Trim(), out int n)) taken.Add(n);
            }

            int candidate = 1;
            while (taken.Contains(candidate)) candidate++;
            return "Profile " + candidate;
        }

        /// <summary>
        /// True if <paramref name="entry"/> ("modid@version" or bare "modid") names a mod on the
        /// downloaded blocklist. Returns false when the blocklist has not been fetched yet:
        /// <c>ModDbUtil.IsModBlocked</c> reports <c>true</c> for EVERY mod while
        /// <c>ModBlockList</c> is null (ModDbUtil.cs:655-659), which would otherwise make us
        /// preserve the entire existing disabled set.
        /// </summary>
        private static bool IsBlockedEntry(string entry)
        {
            try
            {
                if (ModDbUtil.ModBlockList == null || ModDbUtil.ModBlockList.Count == 0) return false;

                string modId = entry;
                string version = null;
                int at = entry.IndexOf('@');
                if (at > 0)
                {
                    modId = entry.Substring(0, at);
                    version = entry.Substring(at + 1);
                }

                return ModDbUtil.IsModBlocked(modId, version, out _);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Blocklist check failed for '{0}': {1}", entry, e.Message);
                return false;
            }
        }

        private static TrMessage SettingsUnreadable => Tr.Both(() => Tr.T("Nothing changed - the game settings could not be read"));
        private static TrMessage SettingsUnwritable => Tr.Both(() => Tr.T("Nothing changed - the game settings could not be changed"));
        private static TrMessage SettingsNotUpdated => Tr.Both(() => Tr.T("Profile changed, but not the game settings - press Apply Profile to retry"));
        private static TrMessage SettingsUnsaved => Tr.Both(() => Tr.T("Changed, but the game could not save its settings file yet"));
        private static TrMessage ProfilesUnsaved => Tr.Both(() => Tr.T("Changed, but the profile file could not be saved"));
        private static TrMessage ProfileNotSaved => Tr.Both(() => Tr.T("Nothing changed - the profile file could not be saved"));
        private static TrMessage NoProfile => Tr.Both(() => Tr.T("Nothing changed - there is no profile to save it in"));
        private static TrMessage OtherVersionProfile => Tr.Both(() => Tr.T("Nothing changed - that profile is for another game version"));
        private static TrMessage ProfileFileNotRetired => Tr.Both(() => Tr.T("Deleted, but its file could not be renamed - it returns after a restart"));
        private static TrMessage InstalledListUnreadable => Tr.Both(() => Tr.T("Nothing changed - the installed mods could not be listed, so nothing can be switched off safely"));

        /// <summary>
        /// Whether the menu's list of installed mods (<c>ScreenManager.allMods</c>) can be read - i.e.
        /// whether a list of "every copy of this mod" built from it is complete. Switching a mod off
        /// needs that; see <see cref="SetVersionSelection"/>.
        /// </summary>
        private static bool InstalledListReadable()
        {
            InstalledModScanner.MenuMods(ClientProgram.screenManager, out bool reliable);
            return reliable;
        }

        private static TrMessage writeProblem;

        /// <summary>
        /// What went wrong with the changes made since the last call, as one line for a status
        /// slot, or null. The first problem wins. Already logged.
        /// </summary>
        public static TrMessage TakeWriteProblem()
        {
            lock (Lock)
            {
                TrMessage problem = writeProblem;
                writeProblem = null;
                return problem;
            }
        }

        private static void NoteProblem(TrMessage problem)
        {
            BetterModsModSystem.Logger?.Warning("[BetterMods] {0}.", problem.English);
            writeProblem ??= problem;
        }

        /// <summary>
        /// <see cref="Save"/> after a change the player asked for. A failed save leaves the change in
        /// effect for this session, and the next save tries again. Suspended needs no word: both
        /// surfaces already say nothing is being saved.
        /// </summary>
        private static void SaveSelection()
        {
            if (!Save() && !PersistenceSuspended) NoteProblem(ProfilesUnsaved);
        }

        /// <summary>So an unreadable live setting is logged once, not on every read, until it is readable again.</summary>
        private static bool unreadableLogged;

        /// <summary>
        /// A copy of the live setting. False, with an empty list, when it could not be READ - which is
        /// not the same as an empty or absent setting, i.e. nothing disabled. There is deliberately no
        /// variant without the result: a list from a failed read must never be saved or written.
        /// </summary>
        private static bool TryReadClientDisabledMods(out List<string> entries)
        {
            try
            {
                List<string> disabled = ClientSettings.DisabledMods;
                entries = disabled != null ? new List<string>(disabled) : new List<string>();
                unreadableLogged = false;
                return true;
            }
            catch (Exception e)
            {
                if (!unreadableLogged) BetterModsModSystem.Logger?.Warning("[BetterMods] Could not read ClientSettings.DisabledMods: {0}", e.Message);
                unreadableLogged = true;
                entries = new List<string>();
                return false;
            }
        }

        private static bool WriteClientDisabledMods(List<string> entries, TrMessage problem = null)
        {
            if (!WriteClientSetting(entries, problem)) return false;

            // Everything from here on is somebody else's edit — see
            // ReconcileActiveFromClientSettings. Recorded even if the caller does not save
            // straight away; the next Save picks it up.
            SetBaseline(entries);
            MirrorSharedState(entries);
            return true;
        }

        /// <summary>
        /// Writes the live setting and nothing else. True when the live value is now
        /// <paramref name="entries"/>; otherwise <paramref name="problem"/> (default: it could not be changed) is noted.
        /// <para>
        /// Setting the value and saving the file are separate: the value is in effect as soon as it is
        /// set. <c>SettingsBase.Save</c> returns false on an <c>IOException</c> and throws anything
        /// else; either way the change is live but not on disk, which is noted too.
        /// </para>
        /// </summary>
        private static bool WriteClientSetting(List<string> entries, TrMessage problem = null)
        {
            // Every change BetterMods makes to its own selection comes through here.
            if (!TryReadClientDisabledMods(out List<string> before) || !SharedModRule.InStep(before, entries))
            {
                Updates.SelfUpdate.NoteChange();
            }

            // An early-loaded mod switched off (or on again) gets its earlyUnload (earlyLoad) next frame,
            // outside this lock; a no-op when nothing was early-loaded. Queued before the write so even a
            // write that half-failed is looked at: Sync reads the live value itself.
            Startup.EarlyLoader.ScheduleSync();

            try
            {
                ClientSettings.DisabledMods = entries;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not write ClientSettings.DisabledMods.");
                BetterModsModSystem.Logger?.Error(e);

                // A settings watcher can throw after the value was stored.
                if (!TryReadClientDisabledMods(out List<string> now) || !now.SequenceEqual(entries, StringComparer.Ordinal))
                {
                    NoteProblem(problem ?? SettingsUnwritable);
                    return false;
                }
            }

            try
            {
                if (ClientSettings.Inst.Save(force: true)) return true;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not save the game's settings file.");
                BetterModsModSystem.Logger?.Error(e);
            }

            NoteProblem(SettingsUnsaved);
            return true;
        }
    }
}
