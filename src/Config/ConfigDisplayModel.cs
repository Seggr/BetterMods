using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>
    /// A setting's own check, after the value has the right type: gives the value to write (it may be tidied up),
    /// or false with a short error.
    /// </summary>
    public delegate bool ConfigValueCheck(JToken value, out JToken accepted, out string error);

    /// <summary>
    /// What the editor shows for one config file: headings and settings in display order, built by
    /// <see cref="ConfigDisplayBuilder"/>. Holds no values - the UI reads each current value from the
    /// <see cref="ConfigDocument"/> through <see cref="ConfigDisplaySetting.Path"/>, so the model
    /// stays valid across edits.
    /// </summary>
    public sealed class ConfigDisplayModel
    {
        public string FileName { get; init; }

        /// <summary>True when a declaration described this file.</summary>
        public bool Declared { get; init; }

        public ConfigSide Side { get; init; } = ConfigSide.Both;

        public ConfigApplies Applies { get; init; } = ConfigApplies.NextWorldLoad;

        public IReadOnlyList<ConfigDisplayItem> Items { get; init; } = new List<ConfigDisplayItem>();
    }

    /// <summary>A row of the editor: a <see cref="ConfigDisplayHeading"/> or a <see cref="ConfigDisplaySetting"/>.</summary>
    public abstract class ConfigDisplayItem
    {
    }

    public sealed class ConfigDisplayHeading : ConfigDisplayItem
    {
        public string Title { get; init; }

        /// <summary>
        /// 0 for a declared heading and the "Other" heading; 1 for a section of undeclared values
        /// named after the nested object's path.
        /// </summary>
        public int Level { get; init; }
    }

    public sealed class ConfigDisplaySetting : ConfigDisplayItem
    {
        /// <summary>The value's path, spelled as in the file (a declared path that matched case-insensitively is corrected).</summary>
        public ConfigPath Path { get; init; }

        public string Title { get; init; }

        /// <summary>Null when none was declared.</summary>
        public string Description { get; init; }

        public ConfigControl Control { get; init; }

        public double? Min { get; init; }

        public double? Max { get; init; }

        public double? Step { get; init; }

        /// <summary>The declared default, or null.</summary>
        public JToken Default { get; init; }

        /// <summary>
        /// The dropdown entries with their STORED values resolved (a plain list becomes the label
        /// text or the index, by the file's type), or null when the control is not a dropdown.
        /// </summary>
        public IReadOnlyList<ConfigDisplayOption> Options { get; init; }

        /// <summary>One more check before a changed value is written, or null (always null for a mod's file).</summary>
        public ConfigValueCheck Check { get; init; }

        /// <summary>The value's JSON type when the model was built.</summary>
        public JTokenType ValueType { get; init; }

        /// <summary>True when the setting came from the declaration, false when inferred.</summary>
        public bool Declared { get; init; }
    }

    public sealed class ConfigDisplayOption
    {
        /// <summary>The value written to the file when this option is picked.</summary>
        public JToken Value { get; init; }

        public string Label { get; init; }
    }
}
