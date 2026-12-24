using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Licensing;
using Xunit;

namespace BetterMods.Tests
{
    public class LicenseDeclinePlannerTests
    {
        private readonly List<LicensedCopy> copies = new List<LicensedCopy>();
        private readonly HashSet<string> open = new HashSet<string>();

        private void Add(string id, string version, bool enabled = true, bool licenseOpen = false, params string[] needs)
        {
            copies.Add(new LicensedCopy
            {
                ModId = id,
                Version = version,
                Name = id + " " + version,
                Path = id + ".zip",
                Enabled = enabled,
                Dependencies = needs.Select(need => need.Split('@')).Select(part => new KeyValuePair<string, string>(part[0], part.Length > 1 ? part[1] : "")).ToList()
            });
            if (licenseOpen) open.Add(id + "@" + version);
        }

        private LicenseDeclinePlan Decline(params string[] keys) => Decline(_ => true, keys);

        private LicenseDeclinePlan Decline(Func<string, bool> mayGoOff, params string[] keys)
        {
            LicenseDeclinePlanner planner = new LicenseDeclinePlanner(copies, copy => open.Contains(copy.Key),
                (requested, provided) => requested == "" || Version.Parse(provided) >= Version.Parse(requested), mayGoOff);
            return planner.Plan(keys.Select(key => key.Split('@')).Select(part => new LicenseInfo { ModId = part[0], Version = part[1] }));
        }

        private static string[] Ids(LicenseDeclinePlan plan) => plan.Dependents.Select(copy => copy.ModId).OrderBy(id => id).ToArray();

        private static string KeptOf(LicenseDeclinePlan plan, string id) => plan.Selections.Single(selection => selection.Key.Exists(key => key.StartsWith(id + "@"))).Value;

        [Fact]
        public void Dependents_GoOffToo_Transitively()
        {
            Add("lib", "1.0.0", licenseOpen: true);
            Add("mod", "1.0.0", needs: "lib@1.0.0");
            Add("addon", "1.0.0", needs: "mod");
            Add("other", "1.0.0", needs: "game@1.22.0");

            LicenseDeclinePlan plan = Decline("lib@1.0.0");

            Assert.Equal(new[] { "addon", "mod" }, Ids(plan));
            Assert.Equal(new[] { "addon@1.0.0", "lib@1.0.0", "mod@1.0.0" }, plan.Selections.SelectMany(s => s.Key).OrderBy(key => key));
            Assert.All(plan.Selections, selection => Assert.Null(selection.Value));
        }

        [Fact]
        public void KeyOfTheMenusList_GoesOffToo_WhereItIsAnotherOne()
        {
            Add("lib", "1.1", licenseOpen: true);
            Add("mod", "1.0", needs: "lib");
            copies[0].MenuKey = "lib@1.10";
            copies[1].MenuKey = "mod@0.9";

            Assert.Equal(new[] { "lib@1.1", "lib@1.10", "mod@0.9", "mod@1.0" }, Decline("lib@1.1").Selections.SelectMany(s => s.Key).OrderBy(key => key, StringComparer.Ordinal));
        }

        [Fact]
        public void MutualDependency_Ends()
        {
            Add("lib", "1.0.0", licenseOpen: true, needs: "mod");
            Add("mod", "1.0.0", needs: "lib");

            Assert.Equal(new[] { "mod" }, Ids(Decline("lib@1.0.0")));
        }

        [Fact]
        public void AnotherEnabledVersionThatSatisfies_TakesOver()
        {
            Add("lib", "2.0.0", licenseOpen: true);
            Add("lib", "1.5.0");
            Add("mod", "1.0.0", needs: "lib@1.0.0");

            LicenseDeclinePlan plan = Decline("lib@2.0.0");

            Assert.Empty(plan.Dependents);
            Assert.Equal("lib@1.5.0", KeptOf(plan, "lib"));
        }

        [Fact]
        public void AnotherEnabledVersionThatIsTooOld_StaysOn_ButTheDependentGoesOff()
        {
            Add("lib", "2.0.0", licenseOpen: true);
            Add("lib", "1.5.0");
            Add("mod", "1.0.0", needs: "lib@2.0.0");

            LicenseDeclinePlan plan = Decline("lib@2.0.0");

            Assert.Equal(new[] { "mod" }, Ids(plan));
            Assert.Equal("lib@1.5.0", KeptOf(plan, "lib"));
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, true)]
        public void AnotherVersionThatIsOff_OrOpenToo_DoesNotTakeOver(bool enabled, bool licenseOpen)
        {
            Add("lib", "2.0.0", licenseOpen: true);
            Add("lib", "1.5.0", enabled, licenseOpen);
            Add("mod", "1.0.0", needs: "lib@1.0.0");

            LicenseDeclinePlan plan = Decline("lib@2.0.0");

            Assert.Equal(new[] { "mod" }, Ids(plan));
            Assert.Null(KeptOf(plan, "lib"));
        }

        [Fact]
        public void UnmetBefore_OrOff_OrProtected_IsLeftAlone()
        {
            Add("lib", "1.0.0", licenseOpen: true);
            Add("broken", "1.0.0", needs: "lib@3.0.0");
            Add("off", "1.0.0", enabled: false, needs: "lib");
            Add("fixed", "1.0.0", needs: "lib");

            Assert.Empty(Decline(id => id != "fixed", "lib@1.0.0").Dependents);
        }

        [Fact]
        public void EveryCopyOfADependent_GoesOff()
        {
            Add("lib", "1.0.0", licenseOpen: true);
            Add("mod", "2.0.0", needs: "lib");
            Add("mod", "1.0.0");

            KeyValuePair<List<string>, string> mod = Decline("lib@1.0.0").Selections.Single(selection => selection.Key.Contains("mod@2.0.0"));

            Assert.Contains("mod@1.0.0", mod.Key);
            Assert.Null(mod.Value);
        }

        [Fact]
        public void ADeclinedModWhoseOlderVersionNeedsAnotherDeclinedOne_GoesOffOnce()
        {
            Add("lib", "1.0.0", licenseOpen: true);
            Add("mod", "2.0.0", licenseOpen: true);
            Add("mod", "1.0.0", needs: "lib");

            LicenseDeclinePlan plan = Decline("lib@1.0.0", "mod@2.0.0");

            Assert.Null(KeptOf(plan, "mod"));
        }
    }
}
