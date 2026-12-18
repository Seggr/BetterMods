using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace BetterMods.Diagnostics
{
    /// <summary>
    /// Pure, test-linkable: the recorder's memory between world joins and launches (<c>state.json</c> in
    /// the Diagnostics folder) - the mod list and profile of the last recorded join, so the next join can
    /// tell what changed. Not a data file; the viewer does not need it.
    /// </summary>
    public sealed class RecorderState
    {
        /// <summary>Mod id (lower case) to version ("" when unknown).</summary>
        public Dictionary<string, string> Mods = new Dictionary<string, string>(StringComparer.Ordinal);

        public string ProfileId;
        public string ProfileName;

        /// <summary>Parses <c>state.json</c>; null for null, empty or unreadable text. Never throws.</summary>
        public static RecorderState Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;

            try
            {
                using JsonDocument document = JsonDocument.Parse(json);
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return null;

                RecorderState state = new RecorderState();
                if (root.TryGetProperty("mods", out JsonElement mods) && mods.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty mod in mods.EnumerateObject())
                    {
                        string id = Normalize(mod.Name);
                        if (id.Length == 0) continue;
                        state.Mods[id] = mod.Value.ValueKind == JsonValueKind.String ? mod.Value.GetString() ?? "" : "";
                    }
                }

                if (root.TryGetProperty("profile", out JsonElement profile) && profile.ValueKind == JsonValueKind.Object)
                {
                    if (profile.TryGetProperty("id", out JsonElement id) && id.ValueKind == JsonValueKind.String) state.ProfileId = id.GetString();
                    if (profile.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String) state.ProfileName = name.GetString();
                }

                return state;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public string Serialize()
        {
            using MemoryStream stream = new MemoryStream();
            using (Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteNumber("format", DiagnosticsFormat.Version);
                w.WriteStartObject("mods");
                List<string> ids = new List<string>(Mods.Keys);
                ids.Sort(StringComparer.Ordinal);
                foreach (string id in ids) w.WriteString(id, Mods[id] ?? "");
                w.WriteEndObject();
                if (ProfileId != null || ProfileName != null)
                {
                    w.WriteStartObject("profile");
                    if (ProfileId != null) w.WriteString("id", ProfileId);
                    if (ProfileName != null) w.WriteString("name", ProfileName);
                    w.WriteEndObject();
                }

                w.WriteEndObject();
            }

            return Encoding.UTF8.GetString(stream.ToArray());
        }

        /// <summary>The state a <c>world_join</c> leaves behind.</summary>
        public static RecorderState FromJoin(IEnumerable<ModEntry> mods, ProfileRef profile)
        {
            RecorderState state = new RecorderState
            {
                ProfileId = profile?.Id,
                ProfileName = profile?.Name
            };

            if (mods != null)
            {
                foreach (ModEntry mod in mods)
                {
                    string id = Normalize(mod?.Id);
                    if (id.Length > 0) state.Mods[id] = mod.Ver ?? "";
                }
            }

            return state;
        }

        public static string Normalize(string id) => (id ?? "").Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Pure, test-linkable: the custom events a world join implies against the previous join
    /// (<see cref="RecorderState"/>). No previous state (the first recorded join ever) yields nothing - there
    /// is no baseline to compare with.
    /// </summary>
    public static class ModListDiff
    {
        /// <summary>
        /// <c>profile_switch</c> when the active profile id changed, then <c>mod_enabled</c>,
        /// <c>mod_disabled</c> and <c>mod_version_changed</c> per mod, each group sorted by mod id. All
        /// stamped <paramref name="t"/>.
        /// </summary>
        public static List<EventRecord> Compare(RecorderState previous, RecorderState current, long t)
        {
            List<EventRecord> events = new List<EventRecord>();
            if (previous == null || current == null) return events;

            if (!string.Equals(previous.ProfileId ?? "", current.ProfileId ?? "", StringComparison.Ordinal))
            {
                events.Add(new EventRecord
                {
                    T = t,
                    Name = EventRecord.ProfileSwitch,
                    FromProfile = new ProfileRef { Id = previous.ProfileId, Name = previous.ProfileName },
                    ToProfile = new ProfileRef { Id = current.ProfileId, Name = current.ProfileName }
                });
            }

            List<string> added = new List<string>();
            List<string> removed = new List<string>();
            List<string> changed = new List<string>();

            foreach (KeyValuePair<string, string> mod in current.Mods)
            {
                if (!previous.Mods.TryGetValue(mod.Key, out string oldVersion)) added.Add(mod.Key);
                else if (!string.Equals(oldVersion ?? "", mod.Value ?? "", StringComparison.Ordinal)) changed.Add(mod.Key);
            }

            foreach (string id in previous.Mods.Keys)
            {
                if (!current.Mods.ContainsKey(id)) removed.Add(id);
            }

            added.Sort(StringComparer.Ordinal);
            removed.Sort(StringComparer.Ordinal);
            changed.Sort(StringComparer.Ordinal);

            foreach (string id in added)
            {
                events.Add(new EventRecord { T = t, Name = EventRecord.ModEnabled, ModId = id, Ver = Blank(current.Mods[id]) });
            }

            foreach (string id in removed)
            {
                events.Add(new EventRecord { T = t, Name = EventRecord.ModDisabled, ModId = id, Ver = Blank(previous.Mods[id]) });
            }

            foreach (string id in changed)
            {
                events.Add(new EventRecord
                {
                    T = t,
                    Name = EventRecord.ModVersionChanged,
                    ModId = id,
                    FromVer = Blank(previous.Mods[id]),
                    ToVer = Blank(current.Mods[id])
                });
            }

            return events;
        }

        private static string Blank(string value) => string.IsNullOrEmpty(value) ? null : value;
    }
}
