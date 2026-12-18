using System;

namespace BetterMods.Profiling
{
    /// <summary>
    /// Pure, test-linkable: which row of the performance window a piece of timed code belongs to.
    /// No game types - the game edge (<see cref="ModProfiler"/>) hands in plain strings: the name of
    /// the assembly that declares the timed method, the mod id that assembly was seen loading for (or
    /// null), and that mod's <c>ModInfo.CoreMod</c> flag.
    /// <para>
    /// Group KEYS are either a mod id or one of the three special keys below. The special keys start
    /// with <c>*</c>, which a mod id can never contain (mod ids are lowercase letters and digits), so
    /// a mod can never land in a special row by its id.
    /// </para>
    /// </summary>
    public static class ProfilerGroupRules
    {
        /// <summary>The base game's own content mods (game, survival, creative, essentials).</summary>
        public const string BaseGameKey = "*base";

        /// <summary>The engine itself: VintagestoryLib, VintagestoryAPI and the two executables.</summary>
        public const string EngineKey = "*engine";

        /// <summary>Code that maps to no mod: dynamic methods (no declaring type), unmapped assemblies.</summary>
        public const string UnknownKey = "*unknown";

        public const string BaseGameLabel = "Vintage Story";
        public const string EngineLabel = "Vintage Story (engine)";
        public const string UnknownLabel = "unknown";

        private static readonly string[] BaseGameModIds = { "game", "survival", "creative", "essentials" };

        private static readonly string[] EngineAssemblies = { "VintagestoryLib", "VintagestoryAPI", "Vintagestory", "VintagestoryServer" };

        /// <summary>True for the mod ids the base game ships (case-insensitive).</summary>
        public static bool IsBaseGameModId(string modId)
        {
            if (string.IsNullOrEmpty(modId)) return false;

            foreach (string id in BaseGameModIds)
            {
                if (string.Equals(id, modId, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        /// <summary>True for the engine's own assemblies, by simple name (case-insensitive).</summary>
        public static bool IsEngineAssembly(string assemblyName)
        {
            if (string.IsNullOrEmpty(assemblyName)) return false;

            foreach (string name in EngineAssemblies)
            {
                if (string.Equals(name, assemblyName, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        /// <summary>
        /// The group key for a mod id the loader reported. A base-game id or a core mod is
        /// <see cref="BaseGameKey"/>; a blank id is <see cref="UnknownKey"/>; any other id is itself,
        /// lower-cased so two spellings of one id share a row.
        /// </summary>
        public static string KeyForMod(string modId, bool coreMod)
        {
            if (string.IsNullOrWhiteSpace(modId)) return UnknownKey;
            if (coreMod || IsBaseGameModId(modId)) return BaseGameKey;

            return modId.Trim().ToLowerInvariant();
        }

        /// <summary>
        /// The group key for timed code declared in <paramref name="assemblyName"/>.
        /// <paramref name="mappedModId"/> is the mod that assembly was seen loading for (null when it
        /// was not), and wins over the engine check. Null <paramref name="assemblyName"/> - code with
        /// no declaring type, i.e. a dynamic method - is <see cref="UnknownKey"/>.
        /// </summary>
        public static string KeyForAssembly(string assemblyName, string mappedModId, bool coreMod)
        {
            if (!string.IsNullOrWhiteSpace(mappedModId)) return KeyForMod(mappedModId, coreMod);
            if (IsEngineAssembly(assemblyName)) return EngineKey;

            return UnknownKey;
        }

        /// <summary>True for the three special keys.</summary>
        public static bool IsSpecialKey(string key)
        {
            return key == BaseGameKey || key == EngineKey || key == UnknownKey;
        }

        /// <summary>
        /// What the window shows for a key: the special labels, else the mod's name followed by its id
        /// in brackets when the name differs from it, else the id. <paramref name="modName"/> may be null.
        /// </summary>
        public static string Label(string key, string modName)
        {
            if (key == BaseGameKey) return BaseGameLabel;
            if (key == EngineKey) return EngineLabel;
            if (key == UnknownKey || string.IsNullOrEmpty(key)) return UnknownLabel;

            string name = modName?.Trim();
            if (string.IsNullOrEmpty(name) || string.Equals(name, key, StringComparison.OrdinalIgnoreCase)) return key;

            return name + " (" + key + ")";
        }
    }
}
