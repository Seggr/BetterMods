using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace BetterMods.Hook
{
    /// <summary>
    /// Works out which BetterMods the game is going to load, and returns the one
    /// <c>BetterMods.dll</c> path the game will load it from - unpacking a zip install into the
    /// game's own unpack cache first if the game has not done that yet.
    /// <para>
    /// Returning the *wrong* path would be worse than returning none: the hook pre-loads the assembly
    /// with <c>Assembly.UnsafeLoadFrom</c>, which is exactly what <c>ModAssemblyLoader.LoadFrom</c>
    /// does (ModAssemblyLoader.cs:28-31). Loading the same path twice returns the same instance and
    /// the game's load is a no-op; loading a *different* path with the same simple name makes
    /// <c>ModContainer.LoadAssembly</c> throw "Assembly with same name is already loaded" and flags
    /// the mod <c>ModError.ChangedVersion</c> - BetterMods would then fail to load at all. So this
    /// replays the game's own choice, and stands down wherever that choice cannot be replayed exactly.
    /// </para>
    /// <para>
    /// The game's choice, identical on 1.22.7 and 1.23.0 (ModLoader.LoadMods / DisableMods /
    /// CheckDuplicateModIDMods / CheckAndSortDependencies):
    /// </para>
    /// <list type="number">
    /// <item>Every folder (with a <c>modinfo.json</c>) and every <c>.zip</c> (any case) directly in a
    /// mod search path is a mod; its id is <c>modinfo.json</c>'s <c>modid</c> - read from the archive
    /// root for a zip - or, without one, <c>ModInfo.ToModID(name)</c>. File names do not matter.</item>
    /// <item><c>ClientSettings.DisabledMods</c> switches off every mod listed as
    /// <c>"modid@version"</c> or bare <c>"modid"</c> (exact, ordinal) - which is how a BetterMods
    /// profile picks one of several installed versions.</item>
    /// <item>Of the enabled mods sharing an id, only the newest (<c>ModInfo.CompareTo</c>, i.e.
    /// <c>GameVersion.IsNewerVersionThan</c>) survives; the rest are errored.</item>
    /// <item>The survivor is dropped if its <c>game</c> dependency is not met
    /// (<c>SemVer(running) &gt;= SemVer(required)</c>).</item>
    /// </list>
    /// <para>
    /// Where that cannot be replayed exactly - two enabled copies of the same version, a version the
    /// game's own comparer would throw on - this stands down, as the hook always has when it found
    /// more than one candidate. Loose <c>.dll</c>/<c>.cs</c> copies of BetterMods are not considered:
    /// they are not a way BetterMods is distributed.
    /// </para>
    /// </summary>
    internal static class HookModLocator
    {
        public const string ModId = "bettermods";

        private const string ModInfoFileName = "modinfo.json";
        private const long MaxModInfoBytes = 1024 * 1024;

        private const string ApiAssemblyName = "VintagestoryAPI";
        private const string GameVersionTypeName = "Vintagestory.API.Config.GameVersion";
        private const string ShortGameVersionFieldName = "ShortGameVersion";
        private const string SemVerTypeName = "ProperVersion.SemVer";

        /// <summary>
        /// One installed folder or zip mod, as the game would see it. The locator only needs the first
        /// four fields; the rest are what BetterMods' early load of other mods reads from the same scan
        /// (this file is compiled into BetterMods.dll too, so there is one scanner, not two).
        /// </summary>
        internal sealed class ModSource
        {
            public string Path;
            public bool IsZip;
            public string Version;

            /// <summary>The <c>"game"</c> dependency's version string; null when there is none.</summary>
            public string GameDependency;

            /// <summary><c>modid</c>, or <c>ModInfo.ToModID(name)</c> when it has none.</summary>
            public string ModId;

            /// <summary>The raw <c>type</c> value (<c>"code"</c>, <c>"content"</c>, <c>"theme"</c>, any case); null when missing.</summary>
            public string ModType;

            /// <summary>The raw <c>side</c> value; null when missing (the game's default is Universal).</summary>
            public string Side;

            /// <summary>Every dependency, keyed by its exact name; a repeated name keeps the last value, as Newtonsoft does.</summary>
            public List<KeyValuePair<string, string>> Dependencies = new List<KeyValuePair<string, string>>();

            /// <summary>The whole <c>modinfo.json</c> text, for fields only BetterMods reads.</summary>
            public string ModInfoJson;

            /// <summary>For a zip: every file entry's <c>FullName</c> (directories left out). Null for a folder.</summary>
            public List<string> ZipFiles;

            /// <summary>
            /// The folder or zip name starts with <c>.</c>: 1.23's <c>CollectMods</c> skips it, 1.22's does
            /// not. Only listed when the caller asks (<see cref="FindAll"/>).
            /// </summary>
            public bool DotName;

            public override string ToString()
            {
                return "'" + Path + "' (v" + Version + ")";
            }
        }

        /// <summary>
        /// The <c>BetterMods.dll</c> to load, or null - in which case a line saying why has already
        /// been written to the hook log. Never throws.
        /// </summary>
        public static string Locate()
        {
            List<string> roots = HookPaths.ModSearchPaths();
            List<ModSource> installed = FindInstalled(roots);

            if (installed.Count == 0)
            {
                // Not finding the mod is a no-op, not a failure - the player may have uninstalled it
                // and left the hook configured, and that has to stay harmless. But it is never
                // silent: the list of places that were looked at is what turns "no tabs" into an
                // answer.
                HookLog.Write("Did nothing: no BetterMods (a folder or .zip whose modinfo.json says modid '" + ModId +
                              "') in these mod paths: " + Describe(roots) + ". If BetterMods was removed on purpose " +
                              "this is harmless; to stop it entirely, delete the 'Vintage Story (BetterMods)' " +
                              "shortcut and the ModConfig\\BetterMods folder.");
                return null;
            }

            HashSet<string> disabled = new HashSet<string>(HookPaths.ReadDisabledMods(), StringComparer.Ordinal);

            // A bare "bettermods" (left by BetterMods 1.2.7 or older) keeps every copy off, the game's
            // Mods screen can neither show nor clear it, and BetterMods is not running to: only this
            // hook can. Removed from the game's live settings, which the game then saves itself - never
            // by editing the file, which the game has already read by now.
            string bareProblem = null;
            List<string> versions = new List<string>();
            foreach (ModSource mod in installed) versions.Add(mod.Version);

            if (ShouldRemoveBareId(disabled, ModId, versions, out bool switchesOn) &&
                TryRemoveLiveDisabledEntry(ModId, out bareProblem))
            {
                disabled.Remove(ModId);
                HookLog.Write("Removed the bare '" + ModId + "' entry from the game's disabled mods (disabledMods in " +
                              HookPaths.ClientSettingsPath + "). BetterMods no longer writes one: the game's Mods screen can " +
                              "neither show nor clear it. " +
                              (switchesOn
                                  ? "BetterMods is switched on again, as the Mods screen already showed it."
                                  : "Each installed copy is still switched off by its own entry; switch one on in the game's Mods screen.") +
                              (bareProblem != null ? " " + bareProblem : ""));
                bareProblem = null;
            }

            List<ModSource> enabled = new List<ModSource>();
            foreach (ModSource mod in installed)
            {
                if (!IsDisabled(disabled, ModId, mod.Version)) enabled.Add(mod);
            }

            if (enabled.Count == 0)
            {
                HookLog.Write("Did nothing: BetterMods is switched off in the mod manager (installed: " +
                              Describe(installed) + "). " + DescribeSwitchOff(disabled, ModId, versions, HookPaths.ClientSettingsPath, bareProblem));
                return null;
            }

            ModSource chosen = PickNewest(enabled);
            if (chosen == null)
            {
                HookLog.Write("Skipped: " + enabled.Count + " enabled copies of BetterMods and none is newer than the " +
                              "others (" + Describe(enabled) + "). Remove or switch off all but one.");
                return null;
            }

            bool? gameOk = SatisfiesGameDependency(chosen.GameDependency, out string running);
            if (gameOk == false)
            {
                HookLog.Write("Skipped: BetterMods " + chosen + " needs game " + chosen.GameDependency + ", and this is " +
                              running + ". The game will not load it either.");
                return null;
            }

            if (!chosen.IsZip)
            {
                string dll = Path.Combine(chosen.Path, HookPaths.ModAssemblyFileName);
                if (!File.Exists(dll))
                {
                    HookLog.Write("Did nothing: the BetterMods folder " + chosen + " has no " + HookPaths.ModAssemblyFileName + ".");
                    return null;
                }

                return Path.GetFullPath(dll);
            }

            // Unpacking is a permanent decision about the game's cache, so it is only made once the
            // game is known to accept this zip. If the check itself could not run, an extraction the
            // game already made is still used - exactly what the hook did before it could unpack.
            if (gameOk == null)
            {
                HookLog.Write("Could not check BetterMods " + chosen + " against the running game version; " +
                              "will use an existing extraction but not make one.");
            }

            return HookZipUnpacker.Resolve(chosen.Path, HookPaths.UnpackCachePath, allowUnpack: gameOk == true);
        }

        // ---------------------------------------------------------------- finding installed copies

        /// <summary>
        /// Every folder or zip in the mod search paths whose mod id is <see cref="ModId"/>. Other mods'
        /// archives are only opened read-only to read their <c>modinfo.json</c>, and never kept open.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<ModSource> FindInstalled(List<string> roots)
        {
            return FindAll(roots, ModId, includeDotNames: false);
        }

        /// <summary>
        /// Every folder (with a root <c>modinfo.json</c>) or <c>.zip</c> (any case, <c>modinfo.json</c>
        /// at the archive root) directly in <paramref name="roots"/>, in the roots' order, whose
        /// <c>modinfo.json</c> parses - only those with mod id <paramref name="onlyModId"/> (ordinal)
        /// when it is not null. Loose <c>.dll</c>/<c>.cs</c> mods are not read. Never throws; an
        /// unreadable entry is skipped. Names starting with <c>.</c> are left out unless
        /// <paramref name="includeDotNames"/> (then flagged <see cref="ModSource.DotName"/>).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static List<ModSource> FindAll(List<string> roots, string onlyModId, bool includeDotNames)
        {
            List<ModSource> found = new List<ModSource>();

            foreach (string root in roots)
            {
                FileSystemInfo[] entries;
                try
                {
                    DirectoryInfo dir = new DirectoryInfo(root);
                    if (!dir.Exists) continue;
                    entries = dir.GetFileSystemInfos();
                }
                catch (Exception)
                {
                    continue;
                }

                foreach (FileSystemInfo entry in entries)
                {
                    // CollectMods skips dot-names on 1.23 (not on 1.22); nobody installs BetterMods as one
                    // anyway. The early load of other mods asks for them, to refuse a mod that has one.
                    bool dotName = entry.Name.StartsWith('.');
                    if (dotName && !includeDotNames) continue;

                    try
                    {
                        string modInfo;
                        bool isZip;
                        List<string> zipFiles = null;

                        if (entry is DirectoryInfo folder)
                        {
                            string file = Path.Combine(folder.FullName, ModInfoFileName);
                            if (!File.Exists(file)) continue;
                            if (new FileInfo(file).Length > MaxModInfoBytes) continue;
                            modInfo = File.ReadAllText(file);
                            isZip = false;
                        }
                        else if (string.Equals(Path.GetExtension(entry.Name), ".zip", StringComparison.OrdinalIgnoreCase))
                        {
                            modInfo = ReadModInfoFromZip(entry.FullName, out zipFiles);
                            if (modInfo == null) continue;
                            isZip = true;
                        }
                        else
                        {
                            continue;
                        }

                        ModSource source = ParseModInfo(modInfo);
                        if (source == null) continue;
                        if (onlyModId != null && !string.Equals(source.ModId, onlyModId, StringComparison.Ordinal)) continue;

                        source.Path = entry.FullName;
                        source.IsZip = isZip;
                        source.ZipFiles = zipFiles;
                        source.DotName = dotName;
                        found.Add(source);
                    }
                    catch (Exception)
                    {
                        // Somebody else's unreadable mod is not ours to report.
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// <c>modinfo.json</c> from the archive root, as <c>ZipArchive.GetEntry("modinfo.json")</c>
        /// finds it (exact name, as ModContainer.LoadModInfo does), or null.
        /// </summary>
        private static string ReadModInfoFromZip(string zipPath, out List<string> files)
        {
            files = null;

            using FileStream stream = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using ZipArchive archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);

            ZipArchiveEntry entry = archive.GetEntry(ModInfoFileName);
            if (entry == null || entry.Length > MaxModInfoBytes) return null;

            string text;
            using (StreamReader reader = new StreamReader(entry.Open(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            {
                text = reader.ReadToEnd();
            }

            // The central directory is already in memory, so the listing costs nothing extra.
            files = new List<string>(archive.Entries.Count);
            foreach (ZipArchiveEntry item in archive.Entries)
            {
                if (!item.FullName.EndsWith('/')) files.Add(item.FullName);
            }

            return text;
        }

        /// <summary>
        /// The three fields the game's choice depends on, read the way Newtonsoft fills
        /// <c>ModInfo</c>: property names case-insensitively (the last match wins), a missing
        /// <c>modid</c> derived from <c>name</c>, a missing <c>version</c> left as <c>""</c>, and
        /// dependencies keyed by their exact name.
        /// </summary>
        internal static bool TryParseModInfo(string json, out string modId, out string version, out string gameDependency)
        {
            ModSource parsed = ParseModInfo(json);

            modId = parsed?.ModId;
            version = parsed?.Version ?? "";
            gameDependency = parsed?.GameDependency;
            return parsed != null;
        }

        /// <summary>
        /// <see cref="TryParseModInfo"/> plus the fields only the early load of other mods needs
        /// (<c>type</c>, <c>side</c>, every dependency, the raw text). Null when the text is not a JSON
        /// object or yields no mod id. Never throws.
        /// </summary>
        internal static ModSource ParseModInfo(string json)
        {
            try
            {
                using JsonDocument document = JsonDocument.Parse(
                    json.TrimStart('﻿'),
                    new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });

                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return null;

                ModSource source = new ModSource { Version = "", ModInfoJson = json };
                string name = null;
                JsonElement? dependencies = null;

                foreach (JsonProperty property in root.EnumerateObject())
                {
                    if (property.Name.Equals("modid", StringComparison.OrdinalIgnoreCase))
                    {
                        source.ModId = AsString(property.Value);
                    }
                    else if (property.Name.Equals("version", StringComparison.OrdinalIgnoreCase))
                    {
                        source.Version = AsString(property.Value) ?? "";
                    }
                    else if (property.Name.Equals("name", StringComparison.OrdinalIgnoreCase))
                    {
                        name = AsString(property.Value);
                    }
                    else if (property.Name.Equals("type", StringComparison.OrdinalIgnoreCase))
                    {
                        source.ModType = AsString(property.Value);
                    }
                    else if (property.Name.Equals("side", StringComparison.OrdinalIgnoreCase))
                    {
                        source.Side = AsString(property.Value);
                    }
                    else if (property.Name.Equals("dependencies", StringComparison.OrdinalIgnoreCase))
                    {
                        dependencies = property.Value;
                    }
                }

                if (source.ModId == null) source.ModId = ToModId(name);
                if (source.ModId == null) return null;

                if (dependencies.HasValue && dependencies.Value.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty dependency in dependencies.Value.EnumerateObject())
                    {
                        string required = AsString(dependency.Value) ?? "";
                        if (dependency.Name == "game") source.GameDependency = required;

                        source.Dependencies.RemoveAll(existing => existing.Key == dependency.Name);
                        source.Dependencies.Add(new KeyValuePair<string, string>(dependency.Name, required));
                    }
                }

                return source;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// <c>ModLoader.DisableMods</c>' test: <c>"modid@version"</c> or the bare <c>"modid"</c> is in the
        /// set (the caller builds it ordinal, as the game does).
        /// </summary>
        internal static bool IsDisabled(ICollection<string> disabled, string modId, string version)
        {
            if (disabled == null || disabled.Count == 0) return false;
            return disabled.Contains(modId + "@" + version) || disabled.Contains(modId ?? "");
        }

        // ---------------------------------------------------------------- the bare id (self-heal)

        /// <summary>
        /// Whether the hook removes the bare <paramref name="modId"/> from the disabled mods: it is
        /// there (exactly, as the game matches) and at least one copy is installed. Removing it is
        /// always safe then, because nothing writes a bare id any more and the game's Mods screen keys
        /// every copy as <c>modid@version</c>:
        /// <list type="bullet">
        /// <item>some copy has no <c>modid@version</c> entry (<paramref name="switchesOn"/> true): the
        /// player switched it on in the Mods screen, which only removes that key, and the bare id is
        /// what still keeps it off - removing it does what the screen shows;</item>
        /// <item>every copy has its own entry (<paramref name="switchesOn"/> false): the bare id adds
        /// nothing, and removing it changes nothing - except that switching a copy on in the Mods
        /// screen works again.</item>
        /// </list>
        /// Versions are the installed copies' (<c>""</c> for none, as <c>ModInfo.Version</c>); nulls are
        /// skipped. False for null input. Pure.
        /// </summary>
        internal static bool ShouldRemoveBareId(
            ICollection<string> disabled, string modId, IEnumerable<string> installedVersions, out bool switchesOn)
        {
            switchesOn = false;
            if (disabled == null || string.IsNullOrEmpty(modId) || installedVersions == null) return false;
            if (!disabled.Contains(modId)) return false;

            bool anyInstalled = false;
            foreach (string version in installedVersions)
            {
                if (version == null) continue;

                anyInstalled = true;
                if (!disabled.Contains(modId + "@" + version)) switchesOn = true;
            }

            if (!anyInstalled) switchesOn = false;
            return anyInstalled;
        }

        /// <summary>
        /// The "how to switch it back on" half of the hook's "BetterMods is switched off" line: which
        /// entry of <paramref name="disabled"/> switches off each copy - the bare id, or that copy's
        /// own <c>modid@version</c> - and how to clear it. <paramref name="bareProblem"/> is why the
        /// hook could not remove a bare id itself (null when it was not tried). Pure.
        /// </summary>
        internal static string DescribeSwitchOff(
            ICollection<string> disabled, string modId, IEnumerable<string> installedVersions, string settingsPath, string bareProblem)
        {
            if (disabled != null && modId != null && disabled.Contains(modId))
            {
                return "It is switched off by the bare entry \"" + modId + "\" (no @version) in disabledMods in " + settingsPath +
                       ", which the game's Mods screen can neither show nor clear" +
                       (bareProblem != null ? ", and this hook could not remove it (" + bareProblem + ")" : "") +
                       ". To switch BetterMods back on: close the game, delete that one line from disabledMods in that file, " +
                       "and start the game again.";
            }

            List<string> keys = new List<string>();
            foreach (string version in installedVersions ?? new List<string>())
            {
                string quoted = "\"" + modId + "@" + version + "\"";
                if (disabled != null && disabled.Contains(modId + "@" + version) && !keys.Contains(quoted)) keys.Add(quoted);
            }

            return "It is switched off by " + (keys.Count == 0 ? "its disabledMods entries" : string.Join(", ", keys)) +
                   ". To switch BetterMods back on, switch it on in the game's Mods screen and restart the game.";
        }

        private const string GameLibAssemblyName = "VintagestoryLib";
        private const string ClientSettingsTypeName = "Vintagestory.Client.NoObf.ClientSettings";

        /// <summary>
        /// Removes <paramref name="entry"/> (exact) from the game's LIVE <c>ClientSettings.DisabledMods</c>
        /// and has the game save its settings, by reflection: the setter, then
        /// <c>ClientSettings.Inst.Save(force: true)</c> - the same calls BetterMods makes in game
        /// (NOTES, "Mod enable/disable persistence"). True when the live value no longer holds it;
        /// <paramref name="note"/> then says if the file could not be saved (the next launch removes it
        /// again). False, with nothing changed and <paramref name="note"/> saying why, when anything is
        /// not exactly as expected. Never throws.
        /// <para>
        /// Not by editing clientsettings.json: the hook runs after the game's first <c>ClientSettings</c>
        /// read (ClientProgram.cs:155, see <c>HookBootstrap</c>), so an edit of the file would not reach
        /// this session, and the game's next save of its own copy would put the entry back. The live
        /// value is what <c>ModLoader.DisableMods</c> reads when the mods are loaded, after this.
        /// </para>
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryRemoveLiveDisabledEntry(string entry, out string note)
        {
            note = null;

            try
            {
                Type settings = FindLoaded(GameLibAssemblyName)?.GetType(ClientSettingsTypeName, throwOnError: false);
                PropertyInfo property = settings?.GetProperty("DisabledMods", BindingFlags.Public | BindingFlags.Static);
                FieldInfo instField = settings?.GetField("Inst", BindingFlags.Public | BindingFlags.Static);

                if (property == null || instField == null || !property.CanRead || !property.CanWrite ||
                    property.PropertyType != typeof(List<string>))
                {
                    note = "the game's settings (" + ClientSettingsTypeName + ".DisabledMods) were not found";
                    return false;
                }

                object inst = instField.GetValue(null);
                MethodInfo save = inst?.GetType().GetMethod("Save", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(bool) }, null);
                if (inst == null || save == null || save.ReturnType != typeof(bool))
                {
                    note = "the game's settings are not loaded";
                    return false;
                }

                // The file said it is there; the game's own copy is what counts from here on.
                if (!(property.GetValue(null) is List<string> live))
                {
                    note = "the game's disabled mods could not be read";
                    return false;
                }

                if (!live.Contains(entry))
                {
                    note = "The game's live settings already did not hold it.";
                    return true;
                }

                List<string> updated = new List<string>(live);
                updated.RemoveAll(e => string.Equals(e, entry, StringComparison.Ordinal));

                try
                {
                    property.SetValue(null, updated);
                }
                catch (Exception)
                {
                    // A settings watcher can throw after the value was stored (SettingsClass.Set);
                    // what the game now holds is checked below either way.
                }

                if (!(property.GetValue(null) is List<string> now) || now.Contains(entry) || now.Count != updated.Count)
                {
                    note = "the game did not take the change";
                    return false;
                }

                bool saved = false;
                try
                {
                    saved = save.Invoke(inst, new object[] { true }) is bool ok && ok;
                }
                catch (Exception)
                {
                    // Not saved; the value is live regardless.
                }

                if (!saved)
                {
                    note = "The game could not save its settings file yet; it is removed for this session, and again at the next launch if the game does not save it first.";
                }

                return true;
            }
            catch (Exception e)
            {
                note = "unexpected failure: " + e.Message;
                return false;
            }
        }

        private static string AsString(JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.String: return value.GetString();
                case JsonValueKind.Number:
                case JsonValueKind.True:
                case JsonValueKind.False: return value.GetRawText();
                default: return null;
            }
        }

        /// <summary><c>ModInfo.ToModID</c>: ASCII letters and digits only, lower-cased.</summary>
        private static string ToModId(string name)
        {
            if (name == null) return null;

            StringBuilder id = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool letter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                bool digit = c >= '0' && c <= '9';
                if (digit && i == 0) return null; // the game throws, so the mod has no info at all
                if (letter || digit) id.Append(char.ToLowerInvariant(c));
            }

            return id.ToString();
        }

        // ---------------------------------------------------------------- the game's choice

        /// <summary>
        /// The copy <c>CheckDuplicateModIDMods</c> keeps: the one strictly newer than every other by
        /// <c>GameVersion.IsNewerVersionThan</c>. Null if there is no such copy (equal versions), or if
        /// a version is one the game's comparer throws on.
        /// </summary>
        internal static ModSource PickNewest(List<ModSource> enabled)
        {
            return PickNewest(enabled, mod => mod.Version);
        }

        /// <summary>
        /// <see cref="PickNewest(List{ModSource})"/> for any copy type: the one rule for "which enabled
        /// copy of a mod id the game keeps", shared with BetterMods' early load of other mods.
        /// </summary>
        internal static T PickNewest<T>(List<T> enabled, Func<T, string> versionOf) where T : class
        {
            if (enabled == null || enabled.Count == 0) return null;
            if (enabled.Count == 1) return enabled[0];

            try
            {
                foreach (T candidate in enabled)
                {
                    bool newest = true;
                    foreach (T other in enabled)
                    {
                        if (ReferenceEquals(other, candidate)) continue;
                        if (!IsNewerVersionThan(versionOf(candidate), versionOf(other)))
                        {
                            newest = false;
                            break;
                        }
                    }

                    if (newest) return candidate;
                }
            }
            catch (Exception)
            {
                // Fall through: the game's own sort would have thrown on this version too.
            }

            return null;
        }

        /// <summary>
        /// <c>GameVersion.IsNewerVersionThan(version, reference)</c>, ported verbatim (GameVersion.cs,
        /// identical on 1.22.7 and 1.23.0). Not called by reflection because it is a plain function
        /// of two strings and the hook should not need the game for it.
        /// </summary>
        internal static bool IsNewerVersionThan(string version, string reference)
        {
            int[] referenceParts = SplitVersionString(reference);
            int[] versionParts = SplitVersionString(version);

            for (int i = 0; i < referenceParts.Length; i++)
            {
                if (i >= versionParts.Length) return false;
                if (referenceParts[i] > versionParts[i]) return false;
                if (referenceParts[i] < versionParts[i]) return true;
            }

            return false;
        }

        /// <summary><c>GameVersion.SplitVersionString</c>, ported verbatim.</summary>
        private static int[] SplitVersionString(string version)
        {
            if (string.IsNullOrEmpty(version)) throw new ArgumentNullException(nameof(version));

            int dash = version.IndexOf('-');
            string numeric = dash < 1 ? version : version.Substring(0, dash);

            int dots = 0;
            foreach (char c in numeric) if (c == '.') dots++;

            if (dots == 1)
            {
                numeric += ".0";
                version = dash < 1 ? numeric : numeric + version.Substring(dash);
            }

            string[] parts = version.Split(new[] { ".", "-" }, StringSplitOptions.None);

            if (parts.Length <= 3)
            {
                string[] extended = new string[parts.Length + 1];
                Array.Copy(parts, extended, parts.Length);
                extended[parts.Length] = "3";
                parts = extended;
            }
            else if (parts[3] == "rc") parts[3] = "2";
            else if (parts[3] == "pre") parts[3] = "1";
            else parts[3] = "0";

            int[] numbers = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                int.TryParse(parts[i], out numbers[i]);
            }

            return numbers;
        }

        /// <summary>
        /// <c>ModLoader.SatisfiesVersion(required, running game version)</c>: true when there is no
        /// requirement, <c>SemVer(running) &gt;= SemVer(required)</c> otherwise. The SemVer rules are
        /// the game's own, called by reflection on <c>ProperVersion.SemVer</c> (public in
        /// VintagestoryAPI on 1.22.7 and 1.23.0), with the running version read from the
        /// <c>GameVersion.ShortGameVersion</c> const - the version the <c>game</c> core mod reports.
        /// Null if any of that could not be done.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool? SatisfiesGameDependency(string required, out string running)
        {
            running = null;
            if (string.IsNullOrEmpty(required) || required == "*") return true;

            try
            {
                Assembly api = FindLoaded(ApiAssemblyName) ?? Assembly.Load(new AssemblyName(ApiAssemblyName));

                FieldInfo field = api.GetType(GameVersionTypeName, throwOnError: false)
                    ?.GetField(ShortGameVersionFieldName, BindingFlags.Public | BindingFlags.Static);
                if (field == null) return null;

                running = field.IsLiteral ? field.GetRawConstantValue() as string : field.GetValue(null) as string;
                if (string.IsNullOrEmpty(running)) return true;

                Type semVer = api.GetType(SemVerTypeName, throwOnError: false);
                MethodInfo tryParse = semVer?.GetMethod("TryParse", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(string), semVer.MakeByRefType() }, null);
                MethodInfo atLeast = semVer?.GetMethod("op_GreaterThanOrEqual", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { semVer, semVer }, null);
                if (tryParse == null || atLeast == null) return null;

                object[] requiredArgs = { required, null };
                tryParse.Invoke(null, requiredArgs);
                object[] runningArgs = { running, null };
                tryParse.Invoke(null, runningArgs);

                return atLeast.Invoke(null, new[] { runningArgs[1], requiredArgs[1] }) is bool ok ? ok : null;
            }
            catch (Exception e)
            {
                HookLog.Write("Could not compare BetterMods' game dependency '" + required + "' with the running game.", e);
                return null;
            }
        }

        private static Assembly FindLoaded(string name)
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    if (string.Equals(assembly.GetName().Name, name, StringComparison.OrdinalIgnoreCase)) return assembly;
                }
                catch (Exception)
                {
                    // Skip it.
                }
            }

            return null;
        }

        private static string Describe(List<string> paths)
        {
            return paths == null || paths.Count == 0 ? "<none>" : string.Join("; ", paths);
        }

        private static string Describe(List<ModSource> mods)
        {
            List<string> parts = new List<string>();
            foreach (ModSource mod in mods) parts.Add(mod.ToString());
            return Describe(parts);
        }
    }
}
