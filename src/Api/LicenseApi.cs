using System;
using System.Collections.Generic;
using BetterMods.Licensing;

namespace BetterMods.Api
{
    /// <summary>
    /// Whether the player accepted a mod's license (<c>custom.license</c> in its <c>modinfo.json</c>, see
    /// <c>docs\LICENSE-PROMPTS.md</c>), for other mods. Read-only on purpose: only the player can accept,
    /// in BetterMods' own prompt, and nothing here can record, change or trigger that.
    /// <para>
    /// BCL types only, usable by reflection; a caller checks <see cref="Version"/>. New status values or
    /// members raise it, existing ones keep their meaning. Never throws. Any thread, but not free: it
    /// looks at the mod folders on disk, so ask once and keep the answer, never every frame.
    /// </para>
    /// <para>
    /// In a world it is about the copy the game loaded, from the <c>Start</c> phase on
    /// (<c>ModSystem.Start</c>, <c>StartClientSide</c> and everything later). Before that, and in the main
    /// menu, it is about the copy the game would load: the newest one switched on, or the newest installed
    /// when all are switched off.
    /// </para>
    /// </summary>
    public static class LicenseApi
    {
        public const int Version = 1;

        /// <summary>The player accepted exactly this license.</summary>
        public const string Accepted = "accepted";

        /// <summary>It declares a license, and the player never accepted one of this mod.</summary>
        public const string NotAccepted = "not-accepted";

        /// <summary>The player accepted another license of this mod before, but not the present one.</summary>
        public const string Changed = "changed";

        /// <summary>It declares no license to accept. Also a loose <c>.dll</c> or <c>.cs</c> mod, and BetterMods itself.</summary>
        public const string NotDeclared = "not-declared";

        /// <summary>Its declaration or a text of it is broken, or the check failed; the log says why. The player was not asked.</summary>
        public const string Unreadable = "unreadable";

        /// <summary>No such mod is installed.</summary>
        public const string UnknownMod = "unknown-mod";

        private static readonly HashSet<string> LoggedFailures = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>One of the constants of this class for a mod id, ignoring case. Never null.</summary>
        public static string GetLicenseStatus(string modId)
        {
            try
            {
                if (!LicenseGate.TryFindCopy(modId, out LicenseInfo copy)) return UnknownMod;

                switch (LicenseStore.StatusOf(copy))
                {
                    case LicenseStatus.Accepted: return Accepted;
                    case LicenseStatus.NotAccepted: return NotAccepted;
                    case LicenseStatus.Changed: return Changed;
                    case LicenseStatus.NotDeclared: return NotDeclared;
                    default: return Unreadable;
                }
            }
            catch (Exception e)
            {
                Failed(nameof(GetLicenseStatus), e);
                return Unreadable;
            }
        }

        /// <summary>
        /// True only for <see cref="Accepted"/>. False therefore does not mean declined: ask
        /// <see cref="GetLicenseStatus"/> for the difference. True also for an Accept that could not be
        /// saved, until the game is closed.
        /// </summary>
        public static bool IsLicenseAccepted(string modId) => GetLicenseStatus(modId) == Accepted;

        private static void Failed(string member, Exception e)
        {
            try
            {
                lock (LoggedFailures)
                {
                    if (!LoggedFailures.Add(member)) return;
                }

                BetterModsModSystem.Logger?.Error("[BetterMods] LicenseApi.{0} failed (logged once).", member);
                BetterModsModSystem.Logger?.Error(e);
            }
            catch (Exception)
            {
                // Never into the calling mod.
            }
        }
    }
}
