using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using BetterMods.Hook;

namespace BetterMods.Startup
{
    /// <summary>
    /// What a mod declares in its <c>modinfo.json</c> to be loaded early:
    /// <c>"custom": { "betterMods": { "earlyLoad": "Namespace.Type.Method", "earlyUnload": "Namespace.Type.Method" } }</c>.
    /// The game ignores the key (Newtonsoft drops unknown members of <c>ModInfo</c>), and the mod DB's
    /// upload validator (modpeek) leaves <c>custom</c> alone while it rejects unknown top-level keys.
    /// A top-level <c>"betterMods": { ... }</c> block (the original form) is still read, as legacy.
    /// </summary>
    public sealed class EarlyLoadDeclaration
    {
        /// <summary>Called once at startup, on a hooked launch. Never null in a parsed declaration.</summary>
        public EarlyLoadEntryPoint EarlyLoad;

        /// <summary>Optional: called when the player switches the mod off during the session. Null when not declared.</summary>
        public EarlyLoadEntryPoint EarlyUnload;
    }

    /// <summary>Where <see cref="EarlyLoadRules.TryParseDeclaration(string, out EarlyLoadDeclaration, out string, out EarlyLoadDeclarationLocation)"/> found the <c>betterMods</c> block.</summary>
    public enum EarlyLoadDeclarationLocation
    {
        /// <summary>No block (or the file could not be read).</summary>
        None,

        /// <summary><c>custom.betterMods</c> - the documented form.</summary>
        Custom,

        /// <summary>Only a top-level <c>betterMods</c> block - legacy; the mod DB rejects the upload.</summary>
        Root,

        /// <summary>Both; <c>custom.betterMods</c> is used and the top-level block ignored.</summary>
        CustomAndRoot
    }

    /// <summary>A <c>"Namespace.Type.Method"</c> entry point, split at the last dot.</summary>
    public sealed class EarlyLoadEntryPoint
    {
        /// <summary>The type's full name as <c>Assembly.GetType</c> takes it (a nested type is <c>Outer+Inner</c>).</summary>
        public string TypeName;

        public string MethodName;

        public override string ToString() => TypeName + "." + MethodName;

        /// <summary>
        /// Splits <paramref name="spec"/>; false and the reason when it cannot name a static method of a
        /// type in the mod's dll. Only the shape is checked here - whether the method exists is only
        /// known once the dll is loaded.
        /// </summary>
        public static bool TryParse(string spec, out EarlyLoadEntryPoint entryPoint, out string problem)
        {
            entryPoint = null;
            problem = null;

            if (string.IsNullOrWhiteSpace(spec))
            {
                problem = "it is empty";
                return false;
            }

            int dot = spec.LastIndexOf('.');
            if (dot <= 0 || dot == spec.Length - 1)
            {
                problem = "'" + spec + "' is not Namespace.Type.Method";
                return false;
            }

            string typeName = spec.Substring(0, dot);
            string methodName = spec.Substring(dot + 1);

            if (!IsIdentifier(methodName))
            {
                problem = "'" + methodName + "' is not a method name";
                return false;
            }

            foreach (string part in typeName.Split('.', '+'))
            {
                // A generic type's arity suffix (Name`1) is legal in a type name; a generic type is
                // refused later anyway, since its methods cannot be called without type arguments.
                string name = part;
                int tick = name.IndexOf('`');
                if (tick > 0) name = name.Substring(0, tick);

                if (!IsIdentifier(name))
                {
                    problem = "'" + typeName + "' is not a type name";
                    return false;
                }
            }

            entryPoint = new EarlyLoadEntryPoint { TypeName = typeName, MethodName = methodName };
            return true;
        }

        private static bool IsIdentifier(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (!(char.IsLetter(name[0]) || name[0] == '_')) return false;

            foreach (char c in name)
            {
                if (!(char.IsLetterOrDigit(c) || c == '_')) return false;
            }

            return true;
        }
    }

    /// <summary>
    /// One installed folder or zip mod, as the early-load rules see it. Built by
    /// <see cref="EarlyLoader"/> from the scan the startup hook uses to find BetterMods
    /// (<c>HookModLocator.FindAll</c>), so both answer "which copy does the game load" the same way.
    /// </summary>
    public sealed class EarlyLoadCopy
    {
        public string ModId;
        public string Version = "";

        /// <summary>The raw <c>type</c> value; null when missing (the game then cannot read the modinfo).</summary>
        public string ModType;

        /// <summary>The raw <c>side</c> value; null when missing (Universal).</summary>
        public string Side;

        /// <summary>Every dependency: exact mod id to required version (<c>""</c>/<c>"*"</c> = any).</summary>
        public List<KeyValuePair<string, string>> Dependencies = new List<KeyValuePair<string, string>>();

        /// <summary>
        /// The parsed <c>betterMods</c> block (<c>custom.betterMods</c>, or the legacy top-level one), or
        /// null when the copy declares none (or a broken one).
        /// </summary>
        public EarlyLoadDeclaration Declaration;

        /// <summary>Why the <c>betterMods</c> block could not be used; null when it is absent or fine.</summary>
        public string DeclarationProblem;

        /// <summary>
        /// A note for the mod's author about where the block sits (a legacy top-level <c>betterMods</c>,
        /// alone or next to <c>custom.betterMods</c>), logged once; null when there is nothing to say.
        /// </summary>
        public string DeclarationNote;

        /// <summary>The folder or zip, as found in the mod search path.</summary>
        public string Path;

        public bool IsZip;

        /// <summary>
        /// Its folder or zip name starts with <c>.</c>: Vintage Story 1.23 skips such entries, 1.22 loads
        /// them. A mod with such a copy is never early-loaded (the game's pick depends on the version).
        /// </summary>
        public bool DotName;

        /// <summary>It declares a license (<c>custom.license</c>) that the player has not accepted, and nothing can ask this early.</summary>
        public bool LicenseOpen;

        /// <summary>On the game's mod blocklist (only known once the list has loaded).</summary>
        public bool Blocked;

        /// <summary>
        /// Files of the mod relative to its root, <c>/</c> or <c>\</c> separated, as the game's file scan
        /// would meet them once unpacked. For a zip, every archive entry; for a folder, every file when
        /// <see cref="FilesComplete"/>, else only the root files (enough for the dll-name clash test).
        /// </summary>
        public List<string> Files = new List<string>();

        /// <summary>True when <see cref="Files"/> lists every file, not just the root.</summary>
        public bool FilesComplete;

        public override string ToString() => ModId + " " + Version + " ('" + Path + "')";
    }

    /// <summary>A mod that declares an early load and will not get one this launch.</summary>
    public sealed class EarlyLoadSkip
    {
        public string ModId;

        /// <summary>The copy the reason is about; null when no copy of the mod would load at all.</summary>
        public EarlyLoadCopy Copy;

        public string Reason;

        public override string ToString() => ModId + ": " + Reason;
    }

    /// <summary>The outcome of <see cref="EarlyLoadRules.Plan"/>.</summary>
    public sealed class EarlyLoadPlan
    {
        /// <summary>The mods to early-load, dependencies before the mods that need them.</summary>
        public List<EarlyLoadCopy> Order = new List<EarlyLoadCopy>();

        /// <summary>Mod id to the file name of its one root dll, for every mod in <see cref="Order"/>.</summary>
        public Dictionary<string, string> RootDll = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// Mod id to the ids of its CODE dependencies, for every mod in <see cref="Order"/>; each of them
        /// is earlier in <see cref="Order"/> and must have loaded for this one to be attempted.
        /// </summary>
        public Dictionary<string, List<string>> CodeDependencies = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        /// <summary>Every mod that declared an early load but is not in <see cref="Order"/>, with one reason each.</summary>
        public List<EarlyLoadSkip> Skipped = new List<EarlyLoadSkip>();
    }

    /// <summary>Everything <see cref="EarlyLoadRules.Plan"/> decides from. Plain values; no IO.</summary>
    public sealed class EarlyLoadInputs
    {
        /// <summary>Every parseable folder/zip mod in the mod search paths (all ids, all versions).</summary>
        public List<EarlyLoadCopy> Installed = new List<EarlyLoadCopy>();

        /// <summary><c>ClientSettings.DisabledMods</c>, exactly as stored.</summary>
        public List<string> DisabledMods = new List<string>();

        /// <summary>The running game's <c>GameVersion.ShortGameVersion</c> - what the <c>game</c> core mod reports.</summary>
        public string GameVersion;

        /// <summary>
        /// Simple names of the loose <c>.dll</c> files directly in the mod search paths (core mods and
        /// loose code mods). A candidate whose dll shares one is refused: whichever the game loads
        /// second fails with "same name already loaded".
        /// </summary>
        public List<string> LooseAssemblyNames = new List<string>();

        /// <summary>BetterMods' own id, never early-loaded by this mechanism.</summary>
        public string SelfModId = "bettermods";

        /// <summary>
        /// The game's dependency rule, <c>ModLoader.SatisfiesVersion(required, provided)</c> (SemVer,
        /// a minimum). Injected so these rules stay free of game types.
        /// </summary>
        public Func<string, string, bool> Satisfies;
    }

    /// <summary>The state of one mod BetterMods early-loaded, for the rest of the session.</summary>
    public enum EarlyLoadState
    {
        /// <summary>Its <c>earlyLoad</c> ran and nothing has undone it.</summary>
        Loaded,

        /// <summary>Switched off, and its <c>earlyUnload</c> ran without throwing.</summary>
        Unloaded,

        /// <summary>Switched off, and its <c>earlyUnload</c> threw or could not be called. Final for the session.</summary>
        UnloadFailed
    }

    /// <summary>What to do with an early-loaded mod after the live enabled/disabled set changed.</summary>
    public enum EarlyLoadAction
    {
        None,

        /// <summary>Call its <c>earlyUnload</c>.</summary>
        Unload,

        /// <summary>Call its <c>earlyLoad</c> again: it was unloaded and is selected again.</summary>
        Reload
    }

    /// <summary>
    /// The pure half of "early load for third-party mods": the <c>modinfo.json</c> declaration, the
    /// strict v1 eligibility rules, the dependency order, and the per-session unload/restart decisions.
    /// No IO and no game types - <see cref="EarlyLoader"/> feeds it and acts on the answer.
    /// <para>
    /// The guiding constraint: BetterMods loads the mod's dll with <c>Assembly.UnsafeLoadFrom</c>
    /// before the game does, so it must be EXACTLY the dll, from EXACTLY the path, the game will load
    /// at world load - anything else is "Assembly with same name is already loaded" and
    /// <c>ModError.ChangedVersion</c> for that mod. So every rule here says no whenever the game's
    /// own choice could differ, and the mod then simply loads normally at world load.
    /// </para>
    /// </summary>
    public static class EarlyLoadRules
    {
        /// <summary>The block's key: inside <see cref="CustomKey"/> (the documented form) or, legacy, at the top level.</summary>
        public const string DeclarationKey = "betterMods";

        /// <summary>The top-level <c>modinfo.json</c> key the mod DB's upload validator ignores; it holds the <c>betterMods</c> block.</summary>
        public const string CustomKey = "custom";

        public const string EarlyLoadKey = "earlyLoad";
        public const string EarlyUnloadKey = "earlyUnload";

        /// <summary>
        /// The <c>AppContext</c> data key BetterMods sets to <c>true</c> for each mod whose
        /// <c>earlyLoad</c> it ran in this process: <c>BetterMods.EarlyLoaded.&lt;modid&gt;</c>, the mod id
        /// exactly as in that mod's <c>modinfo.json</c>.
        /// </summary>
        public const string AppContextKeyPrefix = "BetterMods.EarlyLoaded.";

        /// <summary>Ids the game itself provides; a dependency on them is checked against the running game version.</summary>
        private static readonly HashSet<string> GameProvidedIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "game", "creative", "survival"
        };

        public static string AppContextKey(string modId) => AppContextKeyPrefix + modId;

        // ---------------------------------------------------------------- declaration

        /// <summary>
        /// Reads the early-load declaration of a <c>modinfo.json</c>: the <c>betterMods</c> block inside
        /// <c>custom</c> (<c>"custom": { "betterMods": { ... } }</c>), or - legacy - a top-level
        /// <c>betterMods</c> block. The mod DB's upload validator (modpeek) rejects unknown top-level
        /// keys but leaves <c>custom</c> alone, so the nested form is the one to ship. When
        /// <c>custom.betterMods</c> is present (not JSON null) it is THE declaration, even when broken,
        /// and a top-level block is ignored. A <c>custom</c> that is missing, null, not an object or has
        /// no <c>betterMods</c> is simply "not declared there" (other mods use <c>custom</c> too).
        /// <para>
        /// Keys match case-insensitively (the last match wins), as Newtonsoft fills <c>ModInfo</c>. False
        /// with a null <paramref name="problem"/> when nothing is declared; false with a problem when the
        /// block is there but unusable; true with the parsed declaration otherwise. Never throws.
        /// </para>
        /// </summary>
        public static bool TryParseDeclaration(string modInfoJson, out EarlyLoadDeclaration declaration, out string problem)
        {
            return TryParseDeclaration(modInfoJson, out declaration, out problem, out _);
        }

        /// <summary>
        /// <see cref="TryParseDeclaration(string, out EarlyLoadDeclaration, out string)"/>, also saying
        /// where the block was found (<paramref name="location"/>; <see cref="EarlyLoadDeclarationLocation.None"/>
        /// when there is none, or the file cannot be read). Never throws.
        /// </summary>
        public static bool TryParseDeclaration(string modInfoJson, out EarlyLoadDeclaration declaration, out string problem,
                                               out EarlyLoadDeclarationLocation location)
        {
            declaration = null;
            problem = null;
            location = EarlyLoadDeclarationLocation.None;
            if (string.IsNullOrWhiteSpace(modInfoJson)) return false;

            try
            {
                using JsonDocument document = JsonDocument.Parse(
                    modInfoJson.TrimStart('﻿'),
                    new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });

                if (document.RootElement.ValueKind != JsonValueKind.Object) return false;

                JsonElement? rootBlock = LastMatch(document.RootElement, DeclarationKey);
                JsonElement? custom = LastMatch(document.RootElement, CustomKey);
                JsonElement? customBlock = custom != null && custom.Value.ValueKind == JsonValueKind.Object
                    ? LastMatch(custom.Value, DeclarationKey)
                    : null;

                bool hasRoot = rootBlock != null && rootBlock.Value.ValueKind != JsonValueKind.Null;
                bool hasCustom = customBlock != null && customBlock.Value.ValueKind != JsonValueKind.Null;

                if (hasCustom)
                {
                    location = hasRoot ? EarlyLoadDeclarationLocation.CustomAndRoot : EarlyLoadDeclarationLocation.Custom;
                    return TryParseBlock(customBlock.Value, CustomKey + "." + DeclarationKey, out declaration, out problem);
                }

                if (hasRoot)
                {
                    location = EarlyLoadDeclarationLocation.Root;
                    return TryParseBlock(rootBlock.Value, DeclarationKey, out declaration, out problem);
                }

                return false;
            }
            catch (Exception)
            {
                // The game's own read decides whether the file is usable at all; here, unreadable simply
                // means "declares nothing".
                declaration = null;
                problem = null;
                location = EarlyLoadDeclarationLocation.None;
                return false;
            }
        }

        /// <summary>
        /// The author-facing note for a declaration found at <paramref name="location"/>
        /// (<see cref="EarlyLoadCopy.DeclarationNote"/>), worded to follow the mod's name; null when
        /// there is nothing to say (none, or only <c>custom.betterMods</c>).
        /// </summary>
        public static string DeclarationNote(EarlyLoadDeclarationLocation location)
        {
            switch (location)
            {
                case EarlyLoadDeclarationLocation.Root:
                    return "declares its betterMods block at the top level of modinfo.json; that still works here, " +
                           "but the mod DB rejects the upload - move it under \"custom\": { \"betterMods\": ... }";
                case EarlyLoadDeclarationLocation.CustomAndRoot:
                    return "has both custom.betterMods and a top-level betterMods block; using custom.betterMods " +
                           "(remove the top-level one - the mod DB rejects it)";
                default:
                    return null;
            }
        }

        /// <summary>The value of <paramref name="key"/> in <paramref name="obj"/>, case-insensitive, last match wins; null when absent.</summary>
        private static JsonElement? LastMatch(JsonElement obj, string key)
        {
            JsonElement? found = null;
            foreach (JsonProperty property in obj.EnumerateObject())
            {
                if (property.Name.Equals(key, StringComparison.OrdinalIgnoreCase)) found = property.Value;
            }

            return found;
        }

        /// <summary>
        /// Validates one non-null declaration block (wherever it was found); <paramref name="blockName"/>
        /// is how the "not an object" problem names it.
        /// </summary>
        private static bool TryParseBlock(JsonElement block, string blockName, out EarlyLoadDeclaration declaration, out string problem)
        {
            declaration = null;
            problem = null;

            if (block.ValueKind != JsonValueKind.Object)
            {
                problem = "\"" + blockName + "\" is not an object";
                return false;
            }

            JsonElement? load = LastMatch(block, EarlyLoadKey);
            JsonElement? unload = LastMatch(block, EarlyUnloadKey);

            bool hasUnload = unload != null && unload.Value.ValueKind != JsonValueKind.Null;
            if (load == null || load.Value.ValueKind == JsonValueKind.Null)
            {
                if (hasUnload) problem = "\"" + EarlyUnloadKey + "\" without \"" + EarlyLoadKey + "\"";
                return false;
            }

            if (load.Value.ValueKind != JsonValueKind.String)
            {
                problem = "\"" + EarlyLoadKey + "\" is not a string";
                return false;
            }

            if (!EarlyLoadEntryPoint.TryParse(load.Value.GetString(), out EarlyLoadEntryPoint loadPoint, out string why))
            {
                problem = "\"" + EarlyLoadKey + "\": " + why;
                return false;
            }

            EarlyLoadEntryPoint unloadPoint = null;
            if (hasUnload)
            {
                if (unload.Value.ValueKind != JsonValueKind.String)
                {
                    problem = "\"" + EarlyUnloadKey + "\" is not a string";
                    return false;
                }

                if (!EarlyLoadEntryPoint.TryParse(unload.Value.GetString(), out unloadPoint, out why))
                {
                    problem = "\"" + EarlyUnloadKey + "\": " + why;
                    return false;
                }
            }

            declaration = new EarlyLoadDeclaration { EarlyLoad = loadPoint, EarlyUnload = unloadPoint };
            return true;
        }

        // ---------------------------------------------------------------- modinfo values

        /// <summary><c>ModLoader.DisableMods</c>' test: <c>"modid@version"</c> or the bare <c>"modid"</c>, exact and ordinal.</summary>
        public static bool IsDisabled(ICollection<string> disabled, string modId, string version)
        {
            return HookModLocator.IsDisabled(disabled, modId, version);
        }

        /// <summary>
        /// The <c>type</c> as Newtonsoft reads it into <c>EnumModType</c> (Theme 0, Content 1, Code 2):
        /// a name in any case, or the number. Null when missing or unreadable - <c>ModInfo.Type</c> is
        /// <c>[JsonRequired]</c>, so the game then has no ModInfo and disables the mod.
        /// </summary>
        public static bool? IsCode(string type)
        {
            if (string.IsNullOrWhiteSpace(type)) return null;

            switch (type.Trim().ToLowerInvariant())
            {
                case "code":
                case "2":
                    return true;
                case "content":
                case "theme":
                case "0":
                case "1":
                    return false;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Whether <c>side</c> includes the client (<c>EnumAppSide</c> is <c>[Flags]</c>: Server 1, Client 2,
        /// Universal 3; Newtonsoft reads names in any case, comma-separated combinations and numbers).
        /// Missing = Universal. Null when the value cannot be read.
        /// </summary>
        public static bool? IncludesClient(string side)
        {
            if (side == null) return true;

            int flags = 0;
            foreach (string raw in side.Split(','))
            {
                string part = raw.Trim().ToLowerInvariant();
                switch (part)
                {
                    case "server": flags |= 1; break;
                    case "client": flags |= 2; break;
                    case "universal": flags |= 3; break;
                    default:
                        if (!int.TryParse(part, out int number) || number < 0) return null;
                        flags |= number;
                        break;
                }
            }

            return (flags & 2) != 0;
        }

        // ---------------------------------------------------------------- files

        /// <summary>
        /// How the game's file scan (<c>ModContainer.Unpack</c>'s loop, 1.22.3 ModContainer.cs:175-224)
        /// classifies a mod's files.
        /// </summary>
        public sealed class FileLayout
        {
            /// <summary><c>.dll</c> files at the mod root: the game's <c>AssemblyFiles</c>, every one of which it loads.</summary>
            public List<string> RootDlls = new List<string>();

            /// <summary><c>.dll</c> files in a subfolder other than <c>native/</c> (an error; fails a zip mod).</summary>
            public List<string> NestedDlls = new List<string>();

            /// <summary><c>.cs</c> files anywhere: the game COMPILES these instead of loading any dll.</summary>
            public List<string> SourceFiles = new List<string>();

            /// <summary>A root <c>.ignore</c>, which can hide files from the game's scan.</summary>
            public bool HasIgnoreFile;
        }

        /// <summary>
        /// Classifies relative paths (<c>/</c> or <c>\</c>) the way the game's file scan does: the
        /// extension goes through <c>Enum.TryParse&lt;EnumModSourceType&gt;</c> after upper-casing (so
        /// <c>.DLL</c> counts, and so - like the game - does a numeric extension), files under any
        /// <c>.git</c> folder are not visited, <c>native/</c> dlls are skipped.
        /// </summary>
        public static FileLayout ClassifyFiles(IEnumerable<string> relativePaths)
        {
            FileLayout layout = new FileLayout();
            if (relativePaths == null) return layout;

            foreach (string raw in relativePaths)
            {
                if (string.IsNullOrEmpty(raw)) continue;

                string[] segments = raw.Replace('\\', '/').Trim('/').Split('/');
                if (segments.Length == 0) continue;

                bool underGit = false;
                for (int i = 0; i < segments.Length - 1; i++)
                {
                    if (segments[i] == ".git") underGit = true;
                }

                if (underGit) continue;

                string fileName = segments[segments.Length - 1];
                bool atRoot = segments.Length == 1;

                if (atRoot && fileName == ".ignore") layout.HasIgnoreFile = true;

                switch (SourceType(fileName))
                {
                    case ModFileType.CS:
                        layout.SourceFiles.Add(raw);
                        break;

                    case ModFileType.DLL:
                        if (atRoot) layout.RootDlls.Add(fileName);
                        else if (segments[0] != "native") layout.NestedDlls.Add(raw);
                        break;
                }
            }

            return layout;
        }

        /// <summary>Mirrors <c>EnumModSourceType</c> (CS 0, DLL 1, ZIP 2, Folder 3) so <c>Enum.TryParse</c> behaves identically.</summary>
        private enum ModFileType
        {
            CS,
            DLL,
            ZIP,
            Folder
        }

        /// <summary><c>ModContainer.GetSourceTypeFromExtension</c>.</summary>
        private static ModFileType? SourceType(string fileName)
        {
            string extension = System.IO.Path.GetExtension(fileName);
            if (string.IsNullOrEmpty(extension)) return null;

            return Enum.TryParse(extension.Substring(1).ToUpperInvariant(), out ModFileType type) ? type : null;
        }

        // ---------------------------------------------------------------- the plan

        /// <summary>
        /// Which mods to early-load, in dependency order, and why each other declaring mod is not.
        /// <para>
        /// A mod is early-loaded only when ALL of these hold (strict v1):
        /// </para>
        /// <list type="bullet">
        /// <item>it is not BetterMods, and the copy the game will load declares a usable <c>earlyLoad</c>;</item>
        /// <item>the game will load that copy: some copy is enabled (<c>modid@version</c>/bare id not in
        /// the disabled mods), exactly one enabled copy is strictly newest (a tie is refused; the
        /// game's own pick could go either way), it is not blocked, its <c>type</c> and <c>side</c> are
        /// readable, and every dependency is met the game's way (<see cref="Loads"/>);</item>
        /// <item>it declares no license, or one the player has accepted (<see cref="EarlyLoadCopy.LicenseOpen"/>);</item>
        /// <item>it is a <c>code</c> mod whose <c>side</c> includes the client;</item>
        /// <item>exactly one <c>.dll</c> at its root, no other (non-<c>native/</c>) dll, no <c>.cs</c>
        /// file (the game would compile those instead), no root <c>.ignore</c>;</item>
        /// <item>no other mod the game loads, no loose dll in a mod path, and not BetterMods, has a dll of
        /// the same name;</item>
        /// <item>every dependency that is not the game itself is either content/theme (no code), BetterMods
        /// (already running), or a code mod that is itself early-loaded - earlier in
        /// <see cref="EarlyLoadPlan.Order"/>.</item>
        /// </list>
        /// </summary>
        public static EarlyLoadPlan Plan(EarlyLoadInputs inputs)
        {
            EarlyLoadPlan plan = new EarlyLoadPlan();
            if (inputs?.Installed == null) return plan;

            Planner planner = new Planner(inputs, plan);
            planner.Run();
            return plan;
        }

        /// <summary>
        /// The ids the game itself provides as core mods - <c>game</c> (VSEssentials), <c>creative</c>,
        /// <c>survival</c> - all reporting the running game version (<c>GameVersion.ShortGameVersion</c>
        /// in their <c>ModInfo</c> attributes). A dependency on one is checked against that version.
        /// </summary>
        private static bool IsGameProvided(string modId) => modId != null && GameProvidedIds.Contains(modId);

        private sealed class Planner
        {
            private readonly EarlyLoadInputs inputs;
            private readonly EarlyLoadPlan plan;
            private readonly HashSet<string> disabled;
            private readonly Dictionary<string, List<EarlyLoadCopy>> byId = new Dictionary<string, List<EarlyLoadCopy>>(StringComparer.Ordinal);
            private readonly Dictionary<string, EarlyLoadCopy> chosen = new Dictionary<string, EarlyLoadCopy>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> notChosen = new Dictionary<string, string>(StringComparer.Ordinal);

            // Memo: null reason = yes. "Visiting" marks a dependency cycle.
            private readonly Dictionary<string, string> loads = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> eligible = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly HashSet<string> loadsVisiting = new HashSet<string>(StringComparer.Ordinal);
            private readonly HashSet<string> eligibleVisiting = new HashSet<string>(StringComparer.Ordinal);
            private readonly HashSet<string> ordered = new HashSet<string>(StringComparer.Ordinal);

            public Planner(EarlyLoadInputs inputs, EarlyLoadPlan plan)
            {
                this.inputs = inputs;
                this.plan = plan;
                disabled = new HashSet<string>(inputs.DisabledMods ?? new List<string>(), StringComparer.Ordinal);
            }

            public void Run()
            {
                foreach (EarlyLoadCopy copy in inputs.Installed)
                {
                    if (copy?.ModId == null) continue;
                    if (!byId.TryGetValue(copy.ModId, out List<EarlyLoadCopy> copies)) byId[copy.ModId] = copies = new List<EarlyLoadCopy>();
                    copies.Add(copy);
                }

                foreach (KeyValuePair<string, List<EarlyLoadCopy>> group in byId)
                {
                    EarlyLoadCopy dotted = group.Value.Find(copy => copy.DotName);
                    if (dotted != null)
                    {
                        notChosen[group.Key] = "a copy's name starts with '.' ('" + dotted.Path +
                                               "'); some game versions load such a copy and others skip it";
                        continue;
                    }

                    List<EarlyLoadCopy> enabled = group.Value.FindAll(copy => !IsDisabled(disabled, copy.ModId, copy.Version));
                    if (enabled.Count == 0)
                    {
                        notChosen[group.Key] = "it is switched off in the mod manager";
                        continue;
                    }

                    EarlyLoadCopy newest = HookModLocator.PickNewest(enabled, copy => copy.Version);
                    if (newest == null)
                    {
                        notChosen[group.Key] = enabled.Count + " enabled copies and none is newer than the others";
                        continue;
                    }

                    chosen[group.Key] = newest;
                }

                List<string> ids = new List<string>(byId.Keys);
                ids.Sort(StringComparer.Ordinal);

                // Fail closed: without the running game version no game/creative/survival dependency can be
                // checked, and Satisfies() would wave an unknown version through - so nothing early-loads.
                bool gameVersionUnknown = string.IsNullOrWhiteSpace(inputs.GameVersion);

                foreach (string id in ids)
                {
                    if (!Declares(id)) continue;

                    string reason = gameVersionUnknown ? "the running game version is unknown" : Eligible(id);
                    if (reason == null)
                    {
                        Order(id);
                        continue;
                    }

                    chosen.TryGetValue(id, out EarlyLoadCopy copy);
                    plan.Skipped.Add(new EarlyLoadSkip { ModId = id, Copy = copy, Reason = reason });
                }
            }

            /// <summary>Any installed copy declares (or tried to declare) an early load: only those are reported.</summary>
            private bool Declares(string id)
            {
                return byId[id].Exists(copy => copy.Declaration != null || copy.DeclarationProblem != null);
            }

            /// <summary>Null when the game will load <paramref name="id"/> (as far as can be replayed), else why not.</summary>
            private string Loads(string id)
            {
                if (loads.TryGetValue(id, out string memo)) return memo;
                if (!loadsVisiting.Add(id)) return "its dependencies form a cycle";

                string reason = LoadsUncached(id);
                loadsVisiting.Remove(id);
                loads[id] = reason;
                return reason;
            }

            private string LoadsUncached(string id)
            {
                if (!chosen.TryGetValue(id, out EarlyLoadCopy copy))
                {
                    return notChosen.TryGetValue(id, out string why) ? why : "it is not installed as a folder or zip mod";
                }

                if (copy.Blocked) return "version " + copy.Version + " is on the game's mod blocklist";
                if (IsCode(copy.ModType) == null) return "its modinfo.json has no readable \"type\"";
                if (IncludesClient(copy.Side) == null) return "its modinfo.json has an unreadable \"side\"";

                foreach (KeyValuePair<string, string> dependency in copy.Dependencies)
                {
                    string problem = DependencyProblem(dependency.Key, dependency.Value);
                    if (problem != null) return problem;
                }

                return null;
            }

            /// <summary>The game's rule for one dependency: provided, enabled, error-free, version at least the one required.</summary>
            private string DependencyProblem(string depId, string required)
            {
                if (IsGameProvided(depId))
                {
                    if (IsDisabled(disabled, depId, inputs.GameVersion)) return "it needs " + depId + ", which is switched off";
                    if (!Satisfies(required, inputs.GameVersion))
                    {
                        return "it needs " + depId + " " + required + " and this is game version " + inputs.GameVersion;
                    }

                    return null;
                }

                string depReason = Loads(depId);
                if (depReason != null) return "it needs " + depId + ", which will not load (" + depReason + ")";

                EarlyLoadCopy provider = chosen[depId];
                if (!Satisfies(required, provider.Version))
                {
                    return "it needs " + depId + " " + required + " and " + provider.Version + " is the one that loads";
                }

                return null;
            }

            private bool Satisfies(string required, string provided)
            {
                if (string.IsNullOrEmpty(required) || string.IsNullOrEmpty(provided) || required == "*") return true;
                if (inputs.Satisfies == null) return false;

                try
                {
                    return inputs.Satisfies(required, provided);
                }
                catch (Exception)
                {
                    // The game's own check would throw here; never early-load on a guess.
                    return false;
                }
            }

            /// <summary>Null when <paramref name="id"/> may be early-loaded, else the one reason why not.</summary>
            private string Eligible(string id)
            {
                if (eligible.TryGetValue(id, out string memo)) return memo;
                if (!eligibleVisiting.Add(id)) return "its code dependencies form a cycle";

                string reason = EligibleUncached(id);
                eligibleVisiting.Remove(id);
                eligible[id] = reason;
                return reason;
            }

            private string EligibleUncached(string id)
            {
                if (string.Equals(id, inputs.SelfModId, StringComparison.Ordinal)) return "BetterMods itself is loaded by the startup hook directly";

                string loadReason = Loads(id);
                if (loadReason != null) return loadReason;

                EarlyLoadCopy copy = chosen[id];

                if (copy.Declaration == null)
                {
                    return copy.DeclarationProblem != null
                        ? "its betterMods block cannot be used: " + copy.DeclarationProblem
                        : "version " + copy.Version + " (the one that loads) does not declare an early load";
                }

                if (copy.LicenseOpen) return "its license has not been accepted yet";
                if (IsCode(copy.ModType) != true) return "it is not a code mod";
                if (IncludesClient(copy.Side) != true) return "it is a server-side mod";

                if (!copy.FilesComplete) return "its files could not be listed";

                FileLayout layout = ClassifyFiles(copy.Files);
                if (layout.HasIgnoreFile) return "it has a .ignore file, which can change which files the game loads";
                if (layout.SourceFiles.Count > 0) return "it has .cs source files, which the game compiles instead of loading its dll";
                if (layout.NestedDlls.Count > 0) return "it has a dll outside its root folder (" + layout.NestedDlls[0] + "); only a single root dll is supported";
                if (layout.RootDlls.Count != 1) return layout.RootDlls.Count == 0 ? "it has no dll at its root" : "it has " + layout.RootDlls.Count + " dlls at its root; only one is supported";

                string dll = layout.RootDlls[0];
                string clash = NameClash(id, dll);
                if (clash != null) return clash;

                List<string> codeDependencies = new List<string>();
                foreach (KeyValuePair<string, string> dependency in copy.Dependencies)
                {
                    if (IsGameProvided(dependency.Key)) continue;

                    // BetterMods is running already - it is what runs this plan, loaded by the hook from the
                    // copy the game will load - so a dependency on it counts as early-loaded.
                    if (string.Equals(dependency.Key, inputs.SelfModId, StringComparison.Ordinal)) continue;

                    // Loads(id) passed, so every dependency is installed, chosen and version-satisfied.
                    EarlyLoadCopy provider = chosen[dependency.Key];
                    if (IsCode(provider.ModType) != true) continue;

                    string depReason = Eligible(dependency.Key);
                    if (depReason != null)
                    {
                        return "its code dependency " + dependency.Key + " is not early-loaded (" + depReason + ")";
                    }

                    if (!codeDependencies.Contains(dependency.Key)) codeDependencies.Add(dependency.Key);
                }

                plan.RootDll[id] = dll;
                plan.CodeDependencies[id] = codeDependencies;
                return null;
            }

            /// <summary>Another dll of the same name that the game loads (or BetterMods itself): whichever is loaded second fails.</summary>
            private string NameClash(string id, string dll)
            {
                string simple = System.IO.Path.GetFileNameWithoutExtension(dll);

                if (string.Equals(simple, "BetterMods", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(simple, "BetterModsHook", StringComparison.OrdinalIgnoreCase))
                {
                    return "its dll is named like BetterMods' own";
                }

                foreach (string loose in inputs.LooseAssemblyNames ?? new List<string>())
                {
                    if (string.Equals(loose, simple, StringComparison.OrdinalIgnoreCase))
                    {
                        return "a loose dll in a mod folder is also named " + simple;
                    }
                }

                foreach (KeyValuePair<string, EarlyLoadCopy> other in chosen)
                {
                    if (other.Key == id) continue;

                    foreach (string otherDll in ClassifyFiles(other.Value.Files).RootDlls)
                    {
                        if (string.Equals(System.IO.Path.GetFileNameWithoutExtension(otherDll), simple, StringComparison.OrdinalIgnoreCase))
                        {
                            return "mod " + other.Key + " also has a dll named " + otherDll;
                        }
                    }
                }

                return null;
            }

            /// <summary>Depth-first: every code dependency before the mod (all are eligible, hence acyclic).</summary>
            private void Order(string id)
            {
                if (!ordered.Add(id)) return;

                foreach (string dependency in plan.CodeDependencies[id]) Order(dependency);
                plan.Order.Add(chosen[id]);
            }
        }

        // ---------------------------------------------------------------- the rest of the session

        /// <summary>
        /// What to do with an early-loaded mod now that the live disabled-mods set is known:
        /// <paramref name="selected"/> = its loaded version is enabled there. Off and loaded with an
        /// <c>earlyUnload</c>: unload. On again after an unload: run <c>earlyLoad</c> again (its contract
        /// is idempotent). A failed unload is final for the session.
        /// </summary>
        public static EarlyLoadAction NextAction(bool selected, bool hasUnload, EarlyLoadState state)
        {
            switch (state)
            {
                case EarlyLoadState.Loaded:
                    return !selected && hasUnload ? EarlyLoadAction.Unload : EarlyLoadAction.None;
                case EarlyLoadState.Unloaded:
                    return selected ? EarlyLoadAction.Reload : EarlyLoadAction.None;
                default:
                    return EarlyLoadAction.None;
            }
        }

        /// <summary>
        /// Whether switching an early-loaded mod OFF needs a restart: its early code stays in effect
        /// (Harmony patches, hooks) unless an <c>earlyUnload</c> undid it. A declared unload that has not
        /// run yet is expected to succeed (it runs as soon as the switch-off reaches the game's
        /// settings), so it raises nothing; one that failed does, for the rest of the session.
        /// </summary>
        public static bool TurnOffNeedsRestart(bool hasUnload, EarlyLoadState state)
        {
            switch (state)
            {
                case EarlyLoadState.Loaded:
                    return !hasUnload;
                case EarlyLoadState.Unloaded:
                    return false;
                default:
                    return true;
            }
        }

        /// <summary>A short, single-line form of an exception for a log line.</summary>
        public static string Describe(Exception e)
        {
            if (e == null) return "";

            StringBuilder text = new StringBuilder(e.GetType().Name).Append(": ").Append(e.Message);
            return text.Replace('\r', ' ').Replace('\n', ' ').ToString();
        }
    }
}
