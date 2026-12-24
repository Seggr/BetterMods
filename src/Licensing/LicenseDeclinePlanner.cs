using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterMods.Licensing
{
    /// <summary>One installed copy of a mod, as <see cref="LicenseDeclinePlanner"/> sees it.</summary>
    internal sealed class LicensedCopy
    {
        public string ModId;
        public string Version = "";

        /// <summary>With its version, for the player.</summary>
        public string Name;

        public string Path;

        /// <summary>Switched on, or about to be.</summary>
        public bool Enabled;

        /// <summary>Its declared dependencies, mod id to requested version.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Dependencies = Array.Empty<KeyValuePair<string, string>>();

        /// <summary><c>"modid@version"</c>, the profile key.</summary>
        public string Key => ModId + "@" + Version;

        /// <summary>
        /// The key the menu's mod list has for the same file, where that is another one: the game read it
        /// differently, or before the file changed. It goes off with <see cref="Key"/>. Null otherwise.
        /// </summary>
        public string MenuKey;
    }

    /// <summary>What declining some licenses switches off.</summary>
    internal sealed class LicenseDeclinePlan
    {
        /// <summary>For every mod that changes: all its keys, and the one that stays on, or null.</summary>
        public readonly List<KeyValuePair<List<string>, string>> Selections = new List<KeyValuePair<List<string>, string>>();

        /// <summary>The copies that go off although their own license was not declined: they need one that was.</summary>
        public readonly List<LicensedCopy> Dependents = new List<LicensedCopy>();
    }

    /// <summary>
    /// Works out what has to be switched off when the player declines a license. The declined mod alone is not
    /// enough: a mod that needs it would be left with an unmet dependency, and the game then does not start the
    /// world but offers to download the missing mod - which can switch the declined one back on. Pure.
    /// </summary>
    internal sealed class LicenseDeclinePlanner
    {
        private readonly IReadOnlyList<LicensedCopy> copies;
        private readonly Func<LicensedCopy, bool> isOpen;
        private readonly Func<string, string, bool> satisfies;
        private readonly Func<string, bool> mayGoOff;

        /// <param name="copies">Every installed copy of every mod, off or on.</param>
        /// <param name="isOpen">Whether a copy's license still has to be accepted.</param>
        /// <param name="satisfies">The game's version rule: (requested, provided).</param>
        /// <param name="mayGoOff">Which mod ids may be switched off as dependents.</param>
        public LicenseDeclinePlanner(IReadOnlyList<LicensedCopy> copies, Func<LicensedCopy, bool> isOpen,
            Func<string, string, bool> satisfies, Func<string, bool> mayGoOff)
        {
            this.copies = copies;
            this.isOpen = isOpen;
            this.satisfies = satisfies;
            this.mayGoOff = mayGoOff;
        }

        /// <summary>
        /// The declined copies go off, and with them every other copy of the same mod whose license is open.
        /// Another version that is switched on and needs no answer takes over, as the game would load it. Then
        /// every mod goes off that had a dependency met before and has not now, and those that need that one,
        /// and so on. A dependency that was unmet already is nobody's fault here.
        /// </summary>
        public LicenseDeclinePlan Plan(IEnumerable<LicenseInfo> declined)
        {
            LicenseDeclinePlan plan = new LicenseDeclinePlan();
            Dictionary<string, LicensedCopy> before = Loaded(copies.Where(copy => copy.Enabled));
            Dictionary<string, LicensedCopy> after = new Dictionary<string, LicensedCopy>(before, StringComparer.OrdinalIgnoreCase);
            HashSet<string> changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (IGrouping<string, LicenseInfo> mod in declined.Where(info => info?.ModId != null).GroupBy(info => info.ModId, StringComparer.OrdinalIgnoreCase))
            {
                HashSet<string> off = new HashSet<string>(mod.Select(info => info.ModId + "@" + info.Version), StringComparer.OrdinalIgnoreCase);
                LicensedCopy keep = Loaded(copies.Where(copy => copy.Enabled && Same(copy.ModId, mod.Key) && !off.Contains(copy.Key) && !isOpen(copy)))
                    .Values.FirstOrDefault();

                List<string> keys = KeysOf(mod.Key);
                keys.AddRange(off.Where(key => !keys.Contains(key)));
                if (keep?.MenuKey != null) keys.Remove(keep.MenuKey);
                plan.Selections.Add(new KeyValuePair<List<string>, string>(keys, keep?.Key));

                changed.Add(mod.Key);
                if (keep != null) after[mod.Key] = keep;
                else after.Remove(mod.Key);
            }

            for (bool again = true; again;)
            {
                again = false;
                foreach (LicensedCopy copy in after.Values.ToList())
                {
                    if (!mayGoOff(copy.ModId) || !copy.Dependencies.Any(needed => Lost(needed, changed, before, after))) continue;

                    after.Remove(copy.ModId);
                    changed.Add(copy.ModId);
                    plan.Dependents.Add(copy);

                    // A declined mod whose other version was to take over is in the list already.
                    plan.Selections.RemoveAll(selection => selection.Key.Contains(copy.Key));
                    plan.Selections.Add(new KeyValuePair<List<string>, string>(KeysOf(copy.ModId), null));
                    again = true;
                }
            }

            return plan;
        }

        private bool Lost(KeyValuePair<string, string> needed, HashSet<string> changed,
            Dictionary<string, LicensedCopy> before, Dictionary<string, LicensedCopy> after)
        {
            if (!changed.Contains(needed.Key)) return false;
            if (!before.TryGetValue(needed.Key, out LicensedCopy was) || !satisfies(needed.Value, was.Version)) return false;

            return !after.TryGetValue(needed.Key, out LicensedCopy now) || !satisfies(needed.Value, now.Version);
        }

        /// <summary>Told apart by case, as the game does it.</summary>
        private List<string> KeysOf(string modId)
        {
            return copies.Where(copy => Same(copy.ModId, modId)).SelectMany(copy => new[] { copy.Key, copy.MenuKey }).Where(key => key != null).Distinct().ToList();
        }

        /// <summary>The copy the game would load of each mod; the first one where it cannot be told.</summary>
        private static Dictionary<string, LicensedCopy> Loaded(IEnumerable<LicensedCopy> enabled)
        {
            Dictionary<string, LicensedCopy> loaded = new Dictionary<string, LicensedCopy>(StringComparer.OrdinalIgnoreCase);
            foreach (LicensedCopy copy in LicenseRules.WillLoad(enabled, Array.Empty<string>(), copy => copy.ModId, copy => copy.Version))
            {
                loaded.TryAdd(copy.ModId, copy);
            }

            return loaded;
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
