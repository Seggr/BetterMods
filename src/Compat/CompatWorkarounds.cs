using System.Collections.Generic;

namespace BetterMods.Compat
{
    /// <summary>
    /// Pure, game-free registry of every workaround BetterMods carries for another mod's mistake.
    /// Add a new one here (with the version it was found in), gate its code on
    /// <see cref="ModCompat.IsActive(CompatWorkaround)"/> and report each use through
    /// <see cref="ModCompat.Used"/>. Remove it once the other mod ships a fix.
    /// </summary>
    internal static class CompatWorkarounds
    {
        /// <summary>Komet's mod id (modinfo <c>modid</c>).</summary>
        public const string KometModId = "komet";

        /// <summary>
        /// Komet 3.2.0: in-place GUI texture updates can keep showing the old picture. Used by
        /// <c>Gui\FreshTexture.Upload</c>. NOTES, "Komet: in-place texture updates can show stale content".
        /// </summary>
        public static readonly CompatWorkaround KometStaleTexture = new CompatWorkaround(
            id: "komet-stale-texture",
            offendingModId: KometModId,
            foundInVersion: "3.2.0",
            theirMistake:
                "In its Vulkan-only \"lean\" mode it skips a full-size level-0 glTexSubImage2D into an existing "
                + "single-level GL texture (GlTap.Skipped marks it \"behind\") - which is exactly what the game's own "
                + "LoadOrUpdateCairoTexture / GuiElement.generateTexture do when a GUI texture is redrawn at the same "
                + "size - and its LoadOrUpdateCairoTexture postfix then refreshes the Vulkan image by reading the GL "
                + "texture back (VulkanRenderer.CairoUpdated -> TextureImages.Get), which still holds the OLD pixels. "
                + "Any mod's GUI element that redraws in place keeps showing its previous picture",
            ourWorkaround:
                "uploaded a redrawn GUI texture into a brand-new GL texture (GenTexture + TexImage2D) and deleted the "
                + "old one, instead of updating it in place with glTexSubImage2D as vanilla does");

        /// <summary>
        /// Komet 3.2.0: its Controls page treats vanilla's "no key" as a bound key. Used by
        /// <c>BetterModsModSystem.RegisterProfileDialog</c> / <c>HotkeyRules</c>. NOTES, "Komet's
        /// Controls page uses 511, not -1".
        /// </summary>
        public static readonly CompatWorkaround KometUnboundHotkey = new CompatWorkaround(
            id: "komet-unbound-hotkey",
            offendingModId: KometModId,
            foundInVersion: "3.2.0",
            theirMistake:
                "Its Controls page treats a negative key code - the game's own \"no key\", which vanilla shows as "
                + "\"?\" - as a real binding: it gives it a clear (x) button and flags it as clashing with every other "
                + "unbound hotkey (EngineOptions.Clashes), while using its own private key code 511 "
                + "(EngineOptions.NoKey) as \"not bound\". Hotkeys that mods register unbound the vanilla way "
                + "therefore show up as bound and clashing",
            ourWorkaround:
                "used Komet's private 511 instead of vanilla's -1 as the \"Mod Profiles\" hotkey's no-key code "
                + "(its registered default, and a saved -1 rewritten to 511)");

        /// <summary>Every registered workaround. Ids are unique.</summary>
        public static readonly IReadOnlyList<CompatWorkaround> All = new[]
        {
            KometStaleTexture,
            KometUnboundHotkey,
        };
    }
}
