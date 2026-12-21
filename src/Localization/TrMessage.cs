namespace BetterMods.Localization
{
    /// <summary>
    /// One message in both languages: <see cref="English"/> for the log, <see cref="Local"/> for the screen.
    /// Made by <see cref="Tr.Both"/>; both texts are fixed when it is made. <see cref="ToString"/> is English,
    /// so one that slips into a log line is still right.
    /// </summary>
    public sealed class TrMessage
    {
        public readonly string English;

        public readonly string Local;

        internal TrMessage(string english, string local)
        {
            English = english;
            Local = local;
        }

        /// <summary>Text that is not ours to translate (an exception message), the same in both.</summary>
        public static TrMessage Raw(string text) => new TrMessage(text, text);

        /// <summary>The text for where it is used: English inside <see cref="Tr.English"/>, else <see cref="Local"/>.</summary>
        internal string Current => Tr.IsEnglishScope ? English : Local;

        public override string ToString() => English ?? "";
    }
}
