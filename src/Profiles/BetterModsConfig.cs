using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterMods.Profiles
{
    /// <summary>
    /// On-disk shape of <c>ModConfig/bettermods.json</c>.
    /// </summary>
    public class BetterModsConfig
    {
        /// <summary>
        /// Schema version the running code writes.
        /// <list type="bullet">
        /// <item><description>1 — profiles + active profile id.</description></item>
        /// <item><description>2 — adds <see cref="SavegameBindings"/>.</description></item>
        /// <item><description>3 — adds <see cref="SavegameBinding.ModList"/>.</description></item>
        /// <item><description>4 — adds <see cref="LastAppliedClientDisabled"/>, and allows a BARE
        /// <c>modid</c> (no <c>@version</c>) in <see cref="ModProfile.DisabledMods"/> as
        /// "every installed copy of this mod is off". No longer written by builds after 1.2.7 - the
        /// game's Mods screen can neither show nor clear one - only read, and replaced by every
        /// installed copy's key (<c>ProfileStore.MigrateBareIds</c>).</description></item>
        /// <item><description>5 — adds <see cref="TrustedLinkHosts"/>.</description></item>
        /// <item><description>6 — adds <see cref="ModProfile.GameVersion"/> (major.minor; an empty
        /// one is adopted for the running client on load), and every persisted type keeps keys it does
        /// not know (<c>[JsonExtensionData]</c>). <c>ProfileStore.Migrate</c> never LOWERS
        /// <see cref="Version"/>: a file from a newer build keeps its number
        /// (<see cref="ProfileGameVersionRules.SchemaVersionToWrite"/>).</description></item>
        /// <item><description>7 — profiles move OUT of this file, one file each, into
        /// <c>&lt;ModConfig&gt;\BetterMods\Profiles\</c>. <see cref="Profiles"/> is only read (the v6
        /// layout, or an older build that wrote it back) and is merged into the files on every load,
        /// then stripped. The first migration keeps a copy of the v6 file as
        /// <c>bettermods.v6.bak</c>.</description></item>
        /// </list>
        /// Every bump so far has been purely additive, so an older file simply has no key for the new
        /// field and Newtonsoft leaves it at its initialiser; <c>ProfileStore.Migrate</c> only has to
        /// normalise nulls and stamp the version. Note that <c>ModList</c>'s initialiser is
        /// deliberately <c>null</c> rather than an empty list — see <see cref="SavegameBinding"/>.
        /// <para>
        /// A v3 file has no bare ids and none are invented for it, so it keeps behaving exactly as it
        /// did; a v4 file read by older code simply pushes the bare id through to
        /// <c>ClientSettings.DisabledMods</c>, where <c>ModLoader.DisableMods</c> understands it
        /// (ModLoader.cs:325). Both directions therefore keep working.
        /// </para>
        /// <para>
        /// The move away from bare ids needed no bump: it adds no field, and
        /// <c>ProfileStore.MigrateBareIds</c> is idempotent, so it runs with every reconciliation
        /// instead of once behind a schema marker (it needs the installed mods, which a load may come
        /// before). Older builds read the result - per-version keys only - as they always did.
        /// </para>
        /// </summary>
        public const int CurrentVersion = 7;

        /// <summary>Schema version, bumped when the on-disk shape changes.</summary>
        public int Version = CurrentVersion;

        /// <summary>
        /// The LEGACY profile array (schema v1-v6). Since v7 profiles live in their own files and the
        /// running store is <c>ProfileStore</c>'s list; this is only what was read from - and what is
        /// written back to - <c>bettermods.json</c>: on load every entry is merged into the files
        /// (<see cref="ProfileFileRules.PlanStaleArray"/>), and on save it holds only profiles that have
        /// no file yet (normally none, so the key is omitted). Released builds read only this array, so
        /// one may write it back; the next load merges it again.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ModProfile> Profiles;

        /// <summary><see cref="ModProfile.Id"/> of the currently active profile.</summary>
        public string ActiveProfileId = "";

        /// <summary>Savegame-to-profile bindings, keyed by savegame identifier. Added in v2.</summary>
        public List<SavegameBinding> SavegameBindings = new List<SavegameBinding>();

        /// <summary>
        /// The last <c>ClientSettings.DisabledMods</c> BetterMods itself wrote, as the baseline for
        /// detecting changes made by anything else — <c>ModDbUtil.MaybeEnableMod</c> above all, which
        /// enables a mod for the player by editing <c>ClientSettings</c> directly. Added in v4.
        /// <para>
        /// <c>null</c> means "no baseline yet" and is NOT the empty list: with no baseline there is
        /// nothing to attribute a difference to, so <c>ProfileStore.ReconcileActiveFromClientSettings</c>
        /// records one and changes nothing. It has to be persisted rather than kept per session,
        /// because an external edit can happen before the first reconciliation of a session — or in a
        /// session that never reconciled at all.
        /// </para>
        /// </summary>
        public List<string> LastAppliedClientDisabled;

        /// <summary>
        /// Hosts the player chose to "always trust" for a card's "Open mod page" button - lower-case
        /// DNS names, exact match, e.g. <c>mods.vintagestory.at</c>. A mod page on a listed host opens
        /// in the browser without a confirmation. Consulted ONLY for mod page addresses BetterMods
        /// built itself (<c>ModPageLinks</c>), never for any other link. Removing a host from this list
        /// (or the whole key) brings the confirmation back. Added in v5.
        /// </summary>
        public List<string> TrustedLinkHosts = new List<string>();

        /// <summary>
        /// "Allow other mods to load early": on a launch through the startup hook, BetterMods runs the
        /// <c>earlyLoad</c> entry point of mods that declare one in their <c>modinfo.json</c>
        /// (<c>Startup.EarlyLoader</c>, <c>docs\EARLY-LOAD.md</c>). <c>false</c> = BetterMods early-loads
        /// nobody else; those mods then load at world load like any other. Default on. Read once, at the
        /// hooked startup, so a change takes effect at the next launch.
        /// <para>
        /// Added WITHOUT a schema bump: a plain key with a default, absent in every older file (so on),
        /// and kept by every v6+ build that does not know it (<see cref="UnknownKeys"/>).
        /// </para>
        /// </summary>
        public bool AllowEarlyLoad = true;

        /// <summary>
        /// The opt-in local diagnostics recorder (<c>Diagnostics\DiagnosticsRecorder</c>,
        /// <c>docs\DIAGNOSTICS-FORMAT.md</c>): <c>Enabled</c> (default false), <c>MaxDiskMB</c> (50),
        /// <c>SlowCallMs</c> (50), <c>RecordHardware</c> (true). Read once per launch when the patches are
        /// installed (with the startup hook: before the singleplayer server's first <c>StartPre</c>), so a
        /// change takes effect at the next launch. Null or absent = the defaults (off).
        /// <para>
        /// Added WITHOUT a schema bump, like <see cref="AllowEarlyLoad"/>: absent in every older file, kept by
        /// every v6+ build that does not know it (<see cref="UnknownKeys"/>).
        /// </para>
        /// </summary>
        public BetterMods.Diagnostics.DiagnosticsSettings Diagnostics = new BetterMods.Diagnostics.DiagnosticsSettings();

        /// <summary>
        /// Keys this build does not know (written by a newer BetterMods), kept so a load/save round
        /// trip does not drop them. Never read.
        /// </summary>
        [JsonExtensionData]
        public IDictionary<string, JToken> UnknownKeys;
    }
}
