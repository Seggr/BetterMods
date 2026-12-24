using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Licensing;
using BetterMods.Profiles;
using Xunit;

namespace BetterMods.Tests
{
    public class DisabledListRulesTests
    {
        [Fact]
        public void DecliningCopiesWhoseIdsDifferOnlyInCase_SwitchesBothOff()
        {
            LicensedCopy[] copies =
            {
                new LicensedCopy { ModId = "MyMod", Version = "1.0.0", Enabled = true },
                new LicensedCopy { ModId = "mymod", Version = "1.0.0", Enabled = true }
            };
            LicenseDeclinePlanner planner = new LicenseDeclinePlanner(copies, _ => true, (_, _) => true, _ => true);
            KeyValuePair<List<string>, string> off = Assert.Single(planner.Plan(new[] { new LicenseInfo { ModId = "MyMod", Version = "1.0.0" } }).Selections);

            List<string> disabled = new List<string> { "other@1.0.0", "mymod" };
            DisabledListRules.ApplyGroup(disabled, off.Key, off.Value, StringComparison.Ordinal);

            Assert.True(DisabledListRules.IsApplied(disabled, off.Key, off.Value));
            Assert.Equal(new[] { "MyMod@1.0.0", "mymod@1.0.0", "other@1.0.0" }, disabled.OrderBy(key => key, StringComparer.Ordinal));
        }

        [Fact]
        public void IgnoringCase_KeepsOneEntry_AsEveryOtherCallerExpects()
        {
            List<string> disabled = new List<string> { "MYMOD@1.0.0", "mymod@2.0.0", "MyMod" };
            DisabledListRules.ApplyGroup(disabled, new[] { "mymod@1.0.0", "mymod@2.0.0" }, "MyMod@2.0.0", StringComparison.OrdinalIgnoreCase);

            Assert.Equal(new[] { "mymod@1.0.0" }, disabled);
        }

        [Fact]
        public void IsApplied_IsExact()
        {
            Assert.False(DisabledListRules.IsApplied(new List<string> { "mymod@1.0.0" }, new List<string> { "MyMod@1.0.0" }, null));
            Assert.True(DisabledListRules.IsApplied(new List<string>(), new List<string> { "MyMod@1.0.0" }, "MyMod@1.0.0"));
        }
    }
}
