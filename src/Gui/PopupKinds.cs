namespace BetterMods.Gui
{
    /// <summary>
    /// What a BetterMods question on the main menu is about, whatever language its title is in: the values of
    /// <c>PopupKind</c> on <c>GuiScreenBetterModsConfirm</c>, <c>GuiScreenBetterModsTextPrompt</c> and
    /// <c>GuiScreenProfileMismatch</c>.
    /// <para>
    /// Published for other mods that restyle these screens; BetterMods itself works the same without a reader.
    /// Never change or reuse a value; a new one is fine, a reader treats what it does not know as <see cref="Other"/>. Pure.
    /// </para>
    /// </summary>
    public static class PopupKinds
    {
        /// <summary>No kind of its own.</summary>
        public const string Other = "other";

        /// <summary>Confirms deleting something for good (a playstyle).</summary>
        public const string Delete = "delete";

        /// <summary>Says that something could not be done.</summary>
        public const string Failed = "failed";

        /// <summary>Install a release that is not tagged for the running game version?</summary>
        public const string InstallOtherGameVersion = "install-other-game-version";

        /// <summary>The game has to be restarted before a world can load.</summary>
        public const string Restart = "restart";

        /// <summary>An install is still running.</summary>
        public const string Wait = "wait";

        /// <summary>Open a mod page in the browser?</summary>
        public const string OpenModPage = "open-mod-page";

        /// <summary>Any step of importing or migrating a profile.</summary>
        public const string ImportProfile = "import-profile";

        /// <summary>Which profile a mod is added to.</summary>
        public const string ChooseProfile = "choose-profile";

        /// <summary>After an import: mods that were not installed, or that have no release for this game version.</summary>
        public const string ImportResult = "import-result";

        /// <summary>Save over an existing playstyle?</summary>
        public const string ReplacePlaystyle = "replace-playstyle";

        /// <summary>Saving a config file would drop its comments.</summary>
        public const string RemoveComments = "remove-comments";

        /// <summary>Name and description of a playstyle to save.</summary>
        public const string SavePlaystyle = "save-playstyle";

        /// <summary>The world and the profile about to be used do not fit together.</summary>
        public const string ProfileMismatch = "profile-mismatch";

        /// <summary>The license of a mod, to accept or decline.</summary>
        public const string License = "license";
    }
}
