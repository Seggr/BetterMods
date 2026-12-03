using System.Collections.Generic;
using BetterMods.Profiles;

namespace BetterMods.Updates
{
    /// <summary>What to do with a downloaded BetterMods version.</summary>
    public enum SelfInstallStep
    {
        /// <summary>Look again later.</summary>
        Wait,

        /// <summary>Install nothing and end with an error.</summary>
        GiveUp,

        /// <summary>Install it and select it, as for any update. BetterMods stays off if it is off.</summary>
        InstallAndSelect,

        /// <summary>Install it, but leave it unselected, so what is selected now stays.</summary>
        InstallOnly
    }

    /// <summary>
    /// When a downloaded BetterMods version may be put in place, and whether it is selected. Pure - no
    /// game types. Null always means "could not be read", and nothing is installed on the strength of it.
    /// </summary>
    public static class SelfInstallRule
    {
        /// <summary>How long something may stay unreadable before the install gives up.</summary>
        public const long UnreadableLimitMs = 30 * 1000;

        /// <summary>
        /// Whether what the next step depends on cannot be read, which may only last
        /// <see cref="UnreadableLimitMs"/>. While a world is open nothing else matters yet.
        /// </summary>
        public static bool IsUnreadable(bool? worldActive, IReadOnlyCollection<string> liveNow)
        {
            return worldActive == null || (worldActive == false && liveNow == null);
        }

        /// <summary>
        /// An open world is waited for without a limit. The player's latest choice wins over the install:
        /// it is only selected when nothing was chosen since it was started
        /// (<paramref name="choseSince"/>, which also sees a choice made and taken back) and the
        /// BetterMods entries of the live disabled list are still the ones from then (which also sees a
        /// change BetterMods did not make). Entries that could not be read then count as changed.
        /// </summary>
        public static SelfInstallStep Next(
            bool? worldActive,
            IReadOnlyCollection<string> liveAtStart,
            IReadOnlyCollection<string> liveNow,
            bool choseSince,
            long unreadableForMs)
        {
            if (worldActive == true) return SelfInstallStep.Wait;

            if (IsUnreadable(worldActive, liveNow))
            {
                return unreadableForMs < UnreadableLimitMs ? SelfInstallStep.Wait : SelfInstallStep.GiveUp;
            }

            return !choseSince && liveAtStart != null && SharedModRule.InStep(liveAtStart, liveNow)
                ? SelfInstallStep.InstallAndSelect
                : SelfInstallStep.InstallOnly;
        }
    }
}
