using System.IO;
using Vintagestory.API.Config;

namespace BetterMods.Localization
{
    /// <summary>The game edge of <see cref="Tr"/>: the game's locale and words, and the files embedded in this assembly.</summary>
    public static class TrGame
    {
        private const string ResourcePrefix = "BetterMods.Localization.";

        private static bool installed;

        /// <summary>
        /// Called by <see cref="PatchBootstrap"/> before anything of BetterMods can show, on the startup hook's
        /// path as well. Only stores delegates; every later call does nothing.
        /// </summary>
        public static void Install()
        {
            if (installed) return;
            installed = true;

            Tr.Configure(() => Lang.CurrentLocale, ReadEmbedded, GameText,
                message => BetterModsModSystem.Logger?.Warning("{0}", "[BetterMods] " + message));
        }

        /// <summary>The current locale's own text only: <c>Lang.Get</c> would fall back to the game's English.</summary>
        private static string GameText(string key)
        {
            return Lang.HasTranslation(key, findWildcarded: false, logErrors: false) ? Lang.GetUnformatted(key) : null;
        }

        private static string ReadEmbedded(string name)
        {
            using Stream stream = typeof(TrGame).Assembly.GetManifestResourceStream(ResourcePrefix + name + ".json");
            if (stream == null) return null;

            using StreamReader reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
