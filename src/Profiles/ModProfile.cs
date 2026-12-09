using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterMods.Profiles
{
    /// <summary>
    /// A named set of mod enable/disable state.
    /// <para>
    /// We store the DISABLED set rather than the enabled set so that it maps 1:1 onto
    /// <c>ClientSettings.DisabledMods</c>, and so a newly installed mod defaults to enabled
    /// in every profile — exactly matching vanilla behaviour.
    /// </para>
    /// <para>
    /// Since config schema v7 each profile is its own file, <c>&lt;ModConfig&gt;\BetterMods\Profiles\&lt;slug&gt;.json</c>,
    /// holding exactly this object (see <c>ProfileStore</c>, <see cref="ProfileFileRules"/>). The file
    /// name follows the name; the identity is <see cref="Id"/>.
    /// </para>
    /// </summary>
    public class ModProfile
    {
        /// <summary>
        /// Format version of the profile FILE (<see cref="ProfileFileRules.CurrentFormatVersion"/>). Never
        /// lowered on save: a file from a newer build keeps its number.
        /// </summary>
        public int FormatVersion = ProfileFileRules.CurrentFormatVersion;

        /// <summary>Stable identity of the profile. A GUID string; names are free to collide.</summary>
        public string Id = Guid.NewGuid().ToString();

        /// <summary>Display name. Not unique.</summary>
        public string Name = "";

        /// <summary>
        /// Disabled mods in <c>"modid@version"</c> form, mirroring <c>ClientSettings.DisabledMods</c>.
        /// <para>
        /// A profile written by BetterMods 1.2.7 or older (schema v4+) may also hold a BARE <c>modid</c>,
        /// meaning "every installed copy of this mod is off". <c>ModLoader.DisableMods</c> honours it
        /// (ModLoader.cs:325), so it is still read as that, but it is never written any more and
        /// <c>ProfileStore.MigrateBareIds</c> replaces it - see <c>BareIdRules</c>.
        /// </para>
        /// </summary>
        public List<string> DisabledMods = new List<string>();

        /// <summary>
        /// The game version this profile is for, as major.minor (<c>"1.22"</c>), added in schema v6.
        /// Stamped when a profile is created, imported or migrated, and on LOAD for a legacy profile.
        /// <para>
        /// Empty is a legacy profile (an older build, or a file dropped in by hand). Loading adopts it
        /// for the running client (<see cref="ProfileGameVersionRules.AdoptedVersion"/>) and saves it, so
        /// on a shared data folder whichever client loads it first claims it. A profile for another
        /// major.minor is hidden on this client (<see cref="ProfileGameVersionRules.IsForClient"/>,
        /// <c>ProfileStore.IsForThisClient</c>).
        /// </para>
        /// </summary>
        public string GameVersion = "";

        /// <summary>
        /// Keys this build does not know (written by a newer BetterMods), kept so a load/save round
        /// trip does not drop them. Never read.
        /// </summary>
        [JsonExtensionData]
        public IDictionary<string, JToken> UnknownKeys;

        public ModProfile()
        {
        }

        public ModProfile(string name, IEnumerable<string> disabledMods = null, string gameVersion = "")
        {
            Id = Guid.NewGuid().ToString();
            Name = name ?? "";
            DisabledMods = disabledMods != null ? new List<string>(disabledMods) : new List<string>();
            GameVersion = gameVersion ?? "";
        }
    }
}
