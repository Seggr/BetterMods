using System;
using System.Globalization;

namespace BetterMods.Compat
{
    /// <summary>
    /// Pure, game-free descriptor of ONE workaround for another mod's mistake, and the two log lines
    /// <see cref="ModCompat.Used"/> writes for it. The registered instances live in
    /// <see cref="CompatWorkarounds"/>.
    /// <para>
    /// Project rule (CLAUDE.md, Conventions): a workaround is gated on the offending mod being loaded
    /// (<see cref="ModCompat.IsActive(CompatWorkaround)"/>) - without it BetterMods behaves exactly as
    /// vanilla - and every use is reported through <see cref="ModCompat.Used"/>: a Notification saying
    /// what we did, and an Error, addressed to the other mod's author, saying what THEY do wrong.
    /// </para>
    /// </summary>
    internal sealed class CompatWorkaround
    {
        public CompatWorkaround(string id, string offendingModId, string foundInVersion, string theirMistake, string ourWorkaround)
        {
            Id = id;
            OffendingModId = offendingModId;
            FoundInVersion = foundInVersion;
            TheirMistake = theirMistake;
            OurWorkaround = ourWorkaround;
        }

        /// <summary>Stable id, unique across <see cref="CompatWorkarounds.All"/>; also the rate-limit key.</summary>
        public string Id { get; }

        /// <summary>The mod id (modinfo <c>modid</c>) whose mistake this works around.</summary>
        public string OffendingModId { get; }

        /// <summary>The offending mod's version the mistake was found in, so the workaround can be dropped once fixed.</summary>
        public string FoundInVersion { get; }

        /// <summary>What the other mod does wrong, precisely enough for its author to act on. One or more sentences.</summary>
        public string TheirMistake { get; }

        /// <summary>What BetterMods did instead, as a past-tense clause ("uploaded ...").</summary>
        public string OurWorkaround { get; }

        /// <summary>True when every field is non-blank. Every registered workaround must be.</summary>
        public bool IsWellFormed =>
            !string.IsNullOrWhiteSpace(Id)
            && !string.IsNullOrWhiteSpace(OffendingModId)
            && !string.IsNullOrWhiteSpace(FoundInVersion)
            && !string.IsNullOrWhiteSpace(TheirMistake)
            && !string.IsNullOrWhiteSpace(OurWorkaround);

        /// <summary>
        /// The Notification line: which workaround ran, for which mod and version, and what we did.
        /// <code>[BetterMods] Compat workaround "{Id}" used for {modid} {version}: {OurWorkaround} (Workaround added for {modid} {FoundInVersion}; logged at most once every {window}.)</code>
        /// </summary>
        public string HackUsedMessage(string loadedVersion, TimeSpan window)
        {
            return "[BetterMods] Compat workaround \"" + Id + "\" used for " + ModLabel(OffendingModId, loadedVersion)
                + ": " + EndSentence(OurWorkaround)
                + " (Workaround added for " + ModLabel(OffendingModId, FoundInVersion)
                + "; logged at most once every " + WindowText(window) + ".)";
        }

        /// <summary>
        /// The Error line, for the other mod's author: which mod and version, and what it does wrong.
        /// <code>[BetterMods] Bug in {modid} {version}, for its author: {TheirMistake} BetterMods works around it (compat workaround "{Id}", found in {modid} {FoundInVersion}); please fix it in {modid}. Logged at most once every {window}.</code>
        /// </summary>
        public string TheirMistakeMessage(string loadedVersion, TimeSpan window)
        {
            return "[BetterMods] Bug in " + ModLabel(OffendingModId, loadedVersion) + ", for its author: "
                + EndSentence(TheirMistake)
                + " BetterMods works around it (compat workaround \"" + Id + "\", found in "
                + ModLabel(OffendingModId, FoundInVersion) + "); please fix it in " + Blank(OffendingModId, "the mod")
                + ". Logged at most once every " + WindowText(window) + ".";
        }

        /// <summary><c>"komet 3.2.0"</c>, or <c>"komet (version unknown)"</c> when the version is blank.</summary>
        public static string ModLabel(string modId, string version)
        {
            string id = Blank(modId, "(unknown mod)");
            return string.IsNullOrWhiteSpace(version) ? id + " (version unknown)" : id + " " + version.Trim();
        }

        /// <summary>
        /// A window as words: whole minutes as <c>"10 minutes"</c> / <c>"1 minute"</c>, anything else
        /// in seconds (<c>"90 seconds"</c>). Never negative.
        /// </summary>
        public static string WindowText(TimeSpan window)
        {
            if (window < TimeSpan.Zero) window = TimeSpan.Zero;

            double minutes = window.TotalMinutes;
            if (minutes >= 1 && Math.Abs(minutes - Math.Round(minutes)) < 1e-9)
            {
                long whole = (long)Math.Round(minutes);
                return whole.ToString(CultureInfo.InvariantCulture) + (whole == 1 ? " minute" : " minutes");
            }

            long seconds = (long)Math.Round(window.TotalSeconds);
            return seconds.ToString(CultureInfo.InvariantCulture) + (seconds == 1 ? " second" : " seconds");
        }

        private static string Blank(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }

        /// <summary>Trims and makes sure the text ends in sentence punctuation.</summary>
        private static string EndSentence(string text)
        {
            string t = (text ?? string.Empty).Trim();
            if (t.Length == 0) return "(not described).";
            char last = t[t.Length - 1];
            return last == '.' || last == '!' || last == '?' ? t : t + ".";
        }
    }
}
