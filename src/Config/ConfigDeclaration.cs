using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>Which side reads a config file. Informational in slice 1; the editor shows it.</summary>
    public enum ConfigSide
    {
        Both,
        Client,
        Server
    }

    /// <summary>When an edit takes effect.</summary>
    public enum ConfigApplies
    {
        /// <summary>The mod reads the file when a world loads (the default, and what most mods do).</summary>
        NextWorldLoad,

        /// <summary>The mod re-reads the file while running.</summary>
        Live
    }

    /// <summary>
    /// The editor control for one setting. All but <see cref="Json"/> can be declared; <see cref="Json"/>
    /// is never declared - it is what objects, nulls and lists the <see cref="List"/> text cannot
    /// represent get (a raw JSON text field).
    /// </summary>
    public enum ConfigControl
    {
        Switch,
        Slider,
        Number,
        Text,
        Dropdown,
        Json,

        /// <summary>
        /// A list of plain values (all text, all numbers or all true/false) edited as one line of
        /// comma-separated items (<see cref="ConfigListText"/>). Added after <see cref="Json"/> so the
        /// earlier values keep their numbers.
        /// </summary>
        List
    }

    /// <summary>
    /// A parsed <c>bettermods-config.json</c> (format v1): what a mod ships to describe its own
    /// config files to the editor. Produced by <see cref="ConfigDeclarationParser"/>.
    /// </summary>
    public sealed class ConfigDeclarationFile
    {
        public const int SupportedFormat = 1;

        public int Format { get; init; } = SupportedFormat;

        /// <summary>Where it was read from, for log lines (e.g. <c>mymod.zip!bettermods-config.json</c>).</summary>
        public string Source { get; init; }

        public IReadOnlyList<ConfigDeclaration> Configs { get; init; } = new List<ConfigDeclaration>();
    }

    /// <summary>One <c>configs[]</c> entry: the description of one file in <c>ModConfig</c>.</summary>
    public sealed class ConfigDeclaration
    {
        /// <summary>The file name in <c>ModConfig</c>, always ending in <c>.json</c> (the parser adds it).</summary>
        public string File { get; init; }

        public ConfigSide Side { get; init; } = ConfigSide.Both;

        public ConfigApplies Applies { get; init; } = ConfigApplies.NextWorldLoad;

        /// <summary>Headings and settings, in declaration order.</summary>
        public IReadOnlyList<ConfigEntry> Entries { get; init; } = new List<ConfigEntry>();
    }

    /// <summary>One <c>settings[]</c> entry: a <see cref="ConfigHeadingEntry"/> or a <see cref="ConfigSettingEntry"/>.</summary>
    public abstract class ConfigEntry
    {
    }

    /// <summary><c>{"heading": "Loot"}</c>.</summary>
    public sealed class ConfigHeadingEntry : ConfigEntry
    {
        public string Title { get; init; }
    }

    /// <summary>
    /// One declared setting. Everything but <see cref="Path"/> is optional; an absent field is null
    /// (or false for <see cref="Hidden"/>) and the editor infers it from the value in the file.
    /// </summary>
    public sealed class ConfigSettingEntry : ConfigEntry
    {
        /// <summary>The path exactly as written in the declaration, for log lines.</summary>
        public string PathText { get; init; }

        public ConfigPath Path { get; init; }

        public string Title { get; init; }

        public string Description { get; init; }

        public double? Min { get; init; }

        public double? Max { get; init; }

        /// <summary>Always positive when set.</summary>
        public double? Step { get; init; }

        /// <summary>The declared default value, or null. A JSON <c>null</c> default is a JValue of type Null.</summary>
        public JToken Default { get; init; }

        /// <summary>The declared options, or null when none were declared.</summary>
        public IReadOnlyList<ConfigOptionEntry> Options { get; init; }

        /// <summary>
        /// True when <see cref="Options"/> came from a plain string list (<c>["Off","Sparse"]</c>):
        /// each option has only a <see cref="ConfigOptionEntry.Label"/>, and the stored value is the
        /// label for a string setting or the 0-based index for a number setting.
        /// </summary>
        public bool OptionsArePlain { get; init; }

        /// <summary>The declared control, or null to infer it (also null for an unknown control name).</summary>
        public ConfigControl? Control { get; init; }

        public bool Hidden { get; init; }
    }

    /// <summary>One declared option. <see cref="Value"/> is null for a plain-list option.</summary>
    public sealed class ConfigOptionEntry
    {
        public JToken Value { get; init; }

        public string Label { get; init; }
    }
}
