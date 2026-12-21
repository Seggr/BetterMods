namespace BetterMods.Localization
{
    /// <summary>
    /// Which languages the monospaced fonts (Consolas, Menlo) cannot write. The game draws text with one font and
    /// no fallback, so a missing character shows as a box. Pure.
    /// </summary>
    public static class MonospaceFontRules
    {
        /// <summary>False when translated text in <paramref name="locale"/> would be boxes in a monospaced font.</summary>
        public static bool CanShow(string locale)
        {
            switch (locale)
            {
                case "ja":
                case "ko":
                case "zh-cn":
                case "zh-tw":
                case "th":
                case "ar":
                    return false;
                default:
                    return true;
            }
        }
    }
}
