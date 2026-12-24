using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterMods.Licensing;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Updates;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace BetterMods.Gui
{
    /// <summary>
    /// Export / Import profile: the main-menu buttons and their flows, plus the in-game export.
    /// <para>
    /// <b>Export</b> writes the viewed profile's ON mods at their selected versions
    /// (<see cref="ProfileExports.Build"/>) to <c>&lt;data&gt;\ProfileExports\&lt;slug&gt;.json</c> - never
    /// overwriting - and puts the same JSON on the clipboard. The menu then opens the folder.
    /// </para>
    /// <para>
    /// <b>Import</b> (main menu only - downloads need the menu's mod list): chooser (clipboard or a file
    /// from the folder) -> parse (<see cref="ProfileShareFormat.Parse"/>) -> name prompt -> plan
    /// (<see cref="ProfileImportRules.Plan"/>) shown in a confirmation -> a NEW profile with the planned
    /// disabled set (<see cref="ProfileStore.CreateProfileWithDisabled"/>), viewed but not applied ->
    /// the missing exact releases through <see cref="ModUpdateService.StartDependencyInstall"/>, which
    /// switches them on in the new profile only. Whatever could not be installed is looked up on the mod
    /// DB and listed with its newest release, and "Install latest" installs those the same way.
    /// </para>
    /// <para>
    /// Every modal goes back to the mods screen before the next one is shown (a re-entry, so tab and
    /// scroll survive), and every answer is handled on the next frame, outside the modal's button walk.
    /// Restart notices are not raised here: the new profile is not active until Apply Profile, which
    /// goes through <c>LoadedModVersions</c> as always. Nothing here throws into the GUI.
    /// </para>
    /// </summary>
    public static class ProfileShareUi
    {
        public const string ExportButtonKey = "bettermods-exportprofile";
        public const string ImportButtonKey = "bettermods-importprofile";

        private const string FileHref = "bmimportfile:";
        private const string StoredHref = "bmimportstored:";
        private const string ModPageHref = "bmmodpage:";

        /// <summary>Names listed per section of a confirmation before "and N more".</summary>
        private const int MaxListedNames = 12;

        /// <summary>Mod DB lookups after a failed import, at most (each is one small request).</summary>
        private const int MaxLookups = 60;

        private const int LookupParallel = 4;

        private const double ButtonPadX = 10.0;
        private const double ButtonGap = 10.0;

        // ---------------------------------------------------------------- menu buttons

        /// <summary>
        /// Adds Export / Import to the mods screen's bottom-left slot (vanilla's hidden "Browse Online
        /// Mods"), under the list like vanilla's own buttons, with short labels when the long ones would
        /// reach the centred Apply Profile and none at all when even those would. Returns the bounds it
        /// added, for the caller to re-parent onto the content box. The composer must be open. Never throws.
        /// </summary>
        public static List<ElementBounds> AddMenuButtons(GuiScreenMods screen, GuiComposer composer, ElementBounds insetBounds, string applyLabel)
        {
            List<ElementBounds> added = new List<ElementBounds>();

            try
            {
                double guiScale = RuntimeEnv.GUIScale;
                if (!(guiScale > 0.01)) guiScale = 1.0;

                // Apply Profile is centred on the content box, which the inset spans.
                double available = insetBounds.fixedWidth / 2.0 - ButtonWidth(applyLabel, guiScale) / 2.0 - ButtonGap;

                string exportLabel = ModManagerLayoutRules.ExportProfileLabel;
                string importLabel = ModManagerLayoutRules.ImportProfileLabel;
                if (ButtonWidth(exportLabel, guiScale) + ButtonGap + ButtonWidth(importLabel, guiScale) > available)
                {
                    exportLabel = Tr.T("Export"); // tr: button, exports a profile, used when the full label does not fit; both buttons are left out when this one does not fit either; max 10
                    importLabel = Tr.T("Import"); // tr: button, imports a profile, used when the full label does not fit; both buttons are left out when this one does not fit either; max 10
                }

                double exportWidth = ButtonWidth(exportLabel, guiScale);
                if (exportWidth + ButtonGap + ButtonWidth(importLabel, guiScale) > available)
                {
                    BetterModsModSystem.Logger?.VerboseDebug("[BetterMods] No room for Export / Import profile at this window size.");
                    return added;
                }

                // Same shape as vanilla's bottom row (FixedSize(60, 30), padding 10/2, 10 under the
                // inset); AutoBoxSize grows each to its text.
                ElementBounds exportBounds = ElementBounds.FixedSize(60.0, 30.0)
                    .WithFixedPadding(ButtonPadX, 2.0)
                    .WithAlignment(EnumDialogArea.LeftFixed)
                    .FixedUnder(insetBounds, 10.0);

                ElementBounds importBounds = ElementBounds.FixedSize(60.0, 30.0)
                    .WithFixedPadding(ButtonPadX, 2.0)
                    .WithAlignment(EnumDialogArea.LeftFixed)
                    .WithFixedAlignmentOffset(exportWidth + ButtonGap, 0.0)
                    .FixedUnder(insetBounds, 10.0);

                composer.AddSmallButton(exportLabel, () => OnExportClicked(screen), exportBounds, EnumButtonStyle.Normal, ExportButtonKey);
                composer.AddSmallButton(importLabel, () => OnImportClicked(screen), importBounds, EnumButtonStyle.Normal, ImportButtonKey);

                added.Add(exportBounds);
                added.Add(importBounds);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not add Export / Import profile: {0}", e.Message);
            }

            return added;
        }

        /// <summary>
        /// The native layout's Export / Import: the same two buttons under the same keys and handlers, at the sidebar rectangles
        /// (unscaled, content-box coordinates), with their full labels. Returns the bounds it added, for the caller to re-parent.
        /// The composer must be open. Never throws.
        /// </summary>
        public static List<ElementBounds> AddMenuButtonsAt(GuiScreenMods screen, GuiComposer composer, ModRect exportRect, ModRect importRect)
        {
            List<ElementBounds> added = new List<ElementBounds>();

            try
            {
                ElementBounds exportBounds = MenuLayout.ButtonBoundsAt(exportRect);
                ElementBounds importBounds = MenuLayout.ButtonBoundsAt(importRect);

                composer.AddSmallButton(ModManagerLayoutRules.ExportProfileLabel, () => OnExportClicked(screen), exportBounds, EnumButtonStyle.Normal, ExportButtonKey);
                composer.AddSmallButton(ModManagerLayoutRules.ImportProfileLabel, () => OnImportClicked(screen), importBounds, EnumButtonStyle.Normal, ImportButtonKey);

                added.Add(exportBounds);
                added.Add(importBounds);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not add Export / Import profile: {0}", e.Message);
            }

            return added;
        }

        /// <summary>
        /// A small button's outer width, unscaled, the way <c>GuiElementTextButton</c> sizes itself
        /// (ink width / GUIScale + 1) plus its padding on both sides.
        /// </summary>
        public static double ButtonWidth(string text, double guiScale)
        {
            try
            {
                return CairoFont.SmallButtonText().GetTextExtents(text).Width / guiScale + 1.0 + 2.0 * ButtonPadX;
            }
            catch (Exception)
            {
                return 10.0 * (text?.Length ?? 0) + 2.0 * ButtonPadX;
            }
        }

        // ---------------------------------------------------------------- export

        /// <summary>A button handler: the work runs on the next frame, outside the composer's walk.</summary>
        private static bool OnExportClicked(GuiScreenMods screen)
        {
            Post(() =>
            {
                string profileId = ModsScreenProfileUi.ViewedProfileId;
                List<ModContainer> mods = InstalledModScanner.MenuMods(ClientProgram.screenManager, out bool reliable);
                if (!reliable)
                {
                    Report(Tr.T("Nothing exported - the installed mod list could not be read"), true);
                    return;
                }

                string status = Export(profileId, mods, null, out string path, out bool _, out bool isError);
                if (path != null && !ProfileExports.OpenFolder()) status += " " + Tr.T("(the folder could not be opened)"); // tr: added after "Exported ..."

                Report(status, isError);
                if (path != null) screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
            });

            return true;
        }

        /// <summary>
        /// Exports <paramref name="profileId"/>, grouped from <paramref name="installed"/>, to a new file
        /// and the clipboard (<paramref name="capi"/> in a world, null in the menu). Returns the one
        /// line to show; <paramref name="path"/> is the written file or null, <paramref name="copied"/>
        /// whether the clipboard holds it. Never throws.
        /// </summary>
        public static string Export(string profileId, IEnumerable<ModContainer> installed, ICoreClientAPI capi, out string path, out bool copied, out bool isError)
        {
            path = null;
            copied = false;
            isError = true;

            try
            {
                ModProfile profile = ProfileStore.FindProfile(profileId);
                if (profile == null) return Tr.T("Nothing exported - no profile is selected");

                List<ModContainer> mods = (installed ?? Enumerable.Empty<ModContainer>()).Where(m => m?.Info != null).ToList();
                List<ModVersionGroup> groups = ModGrouping.Build(mods, profileId);

                SharedProfile shared = ProfileExports.Build(profile.Name, groups);
                string json = ProfileShareFormat.Serialize(shared);

                // tr: a profile's name and how many mods it lists; used as the name in "Could not export {0}" and the like
                string name = Tr.N(shared.Mods.Count, "\"{1}\" ({0} mod)", "\"{1}\" ({0} mods)", ModUpdateRules.DisplayLine(profile.Name, 40));

                // Never hand out a file the import would refuse (over MaxChars or MaxMods).
                if (ProfileShareFormat.Parse(json, out string unusable) == null)
                {
                    BetterModsModSystem.Logger?.Warning("[BetterMods] Not exporting profile '{0}': {1}.", profile.Name,
                        Tr.English(() => ProfileShareFormat.Parse(json, out string reason) == null ? reason : null));
                    return Tr.T("Could not export {0}: it could not be imported again - {1}", name, unusable);
                }

                path = ProfileExports.Write(profile.Name, json, out string error);
                copied = ProfileExports.TrySetClipboard(json, capi);

                if (path == null)
                {
                    return copied
                        ? Tr.T("Copied {0} to the clipboard; the file could not be written: {1}", name, error)
                        : Tr.T("Could not export {0}: {1}", name, error);
                }

                isError = !copied;
                string file = ProfileExports.FolderName + "\\" + System.IO.Path.GetFileName(path);
                return copied
                    ? Tr.T("Exported {0} to {1} and copied it to the clipboard", name, file)
                    : Tr.T("Exported {0} to {1}; the clipboard could not be set", name, file);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Exporting profile '{0}' failed.", profileId);
                BetterModsModSystem.Logger?.Error(e);
                return Tr.T("Could not export the profile (see the log)");
            }
        }

        // ---------------------------------------------------------------- import: source

        private static bool OnImportClicked(GuiScreenMods screen)
        {
            Post(() => BeginImport(screen));
            return true;
        }

        /// <summary>Why an import cannot run right now, or null.</summary>
        private static string ImportBlocked()
        {
            if (BetterModsModSystem.ClientApi != null) return Tr.T("Not importing - leave the world first");
            if (ProfileStore.PersistenceSuspended) return Tr.T("Not importing - profile config unreadable");
            if (ModUpdateService.IsInstalling) return Tr.T("Not importing - wait for the running install to finish");
            if (LookupsPending) return Tr.T("Not importing - wait for the Mod DB lookups of the last import to finish");
            return null;
        }

        private static void BeginImport(GuiScreenMods screen)
        {
            string blocked = ImportBlocked();
            if (blocked != null)
            {
                Report(blocked, true);
                return;
            }

            List<ProfileExportFile> files = ProfileExports.ListFiles();

            // Stored profiles made for another game version - hidden from the tabs, offered here only,
            // to migrate a copy for this version. Taken once, so an index in a link stays valid.
            List<ModProfile> others = ProfileStore.OtherVersionProfiles;

            StringBuilder body = new StringBuilder();
            body.Append(others.Count > 0
                ? Tr.T("Paste a profile someone shared with you, pick an exported file, or copy one of your profiles from another game version.")
                : Tr.T("Paste a profile someone shared with you, or pick an exported file.")).Append("\n\n");

            if (files.Count == 0)
            {
                body.Append("<font opacity=\"0.6\">")
                    .Append(Tr.T("No profile files in {0} yet. Put a received .json file there, or paste it.", Vtml(ProfileExports.FolderName))) // tr: {0} is a folder's name
                    .Append("</font>");
            }
            else
            {
                body.Append(Tr.T("<strong>Files in {0}</strong> (newest first):", Vtml(ProfileExports.FolderName))).Append('\n'); // tr: {0} is a folder's name
                for (int i = 0; i < files.Count; i++)
                {
                    body.Append("<a href=\"").Append(FileHref).Append(i).Append("\">").Append(Vtml(files[i].FileName)).Append("</a>")
                        .Append("  <font opacity=\"0.6\">").Append(files[i].ModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm")).Append("</font>\n");
                }
            }

            if (others.Count > 0)
            {
                body.Append("\n\n")
                    // tr: heading over the player's own profiles; {0} is a game version such as "Vintage Story 1.22"
                    .Append(Tr.T("<strong>From another game version</strong> (migrated into a copy for {0}; the original stays):", Vtml(ProfileGameVersionRules.Label(ModUpdateService.GameVersionChecked))))
                    .Append('\n');
                for (int i = 0; i < others.Count; i++)
                {
                    body.Append("<a href=\"").Append(StoredHref).Append(i).Append("\">").Append(Vtml(others[i].Name)).Append("</a>")
                        .Append("  <font opacity=\"0.6\">").Append(Vtml(ProfileGameVersionRules.Label(others[i].GameVersion))).Append("</font>\n");
                }
            }

            ShowModal(screen, manager => new GuiScreenBetterModsConfirm(
                Tr.T("Import profile"), body.ToString(),
                Tr.T("Paste from clipboard"), // tr: button; max 26
                Tr.T("Open folder"), // tr: button; max 20
                choice => Post(() =>
                {
                    Return(screen);
                    if (choice == BetterModsConfirmChoice.Confirm)
                    {
                        string text = ProfileExports.TryGetClipboard(out bool tooLarge);
                        if (tooLarge)
                        {
                            Message(screen, CannotImport, Tr.T("The clipboard holds more than {0} KB of text, which is not a BetterMods profile.", ProfileShareFormat.MaxChars / 1024) +
                                    " " + CopyWholeProfile);
                        }
                        else
                        {
                            FromClipboard(screen, text);
                        }
                    }
                    else if (choice == BetterModsConfirmChoice.Extra && !ProfileExports.OpenFolder())
                    {
                        Report(Tr.T("Could not open the {0} folder", ProfileExports.FolderName), true); // tr: {0} is a folder's name
                    }
                }),
                manager, screen,
                popupKind: PopupKinds.ImportProfile,
                onBodyLink: link =>
                {
                    string href = link?.Href;
                    Post(() =>
                    {
                        Return(screen);
                        if (href == null) return;

                        if (href.StartsWith(StoredHref, StringComparison.Ordinal))
                        {
                            if (!int.TryParse(href.Substring(StoredHref.Length), out int stored) || stored < 0 || stored >= others.Count) return;
                            FromStoredProfile(screen, others[stored]);
                            return;
                        }

                        if (!href.StartsWith(FileHref, StringComparison.Ordinal)) return;
                        if (!int.TryParse(href.Substring(FileHref.Length), out int index) || index < 0 || index >= files.Count) return;

                        SharedProfile shared = ProfileExports.Read(files[index].Path, out string error);
                        if (shared != null)
                        {
                            AskName(screen, shared, fromStored: false);
                            return;
                        }

                        Message(screen, CannotImport, Tr.T("The file {0} does not hold a usable BetterMods profile: {1}.",
                            ModUpdateRules.DisplayLine(files[index].FileName, 60), error ?? UnknownProblem));
                    });
                }));
        }

        private static string CannotImport => Tr.T("Cannot import profile"); // tr: dialog title

        // tr: { is the character an exported profile starts with
        private static string CopyWholeProfile => Tr.T("Copy the whole exported profile (it starts with {) and try again.");

        // tr: stands for the reason in "... does not hold a usable BetterMods profile: {1}."
        private static string UnknownProblem => Tr.T("unknown problem");

        private static void FromClipboard(GuiScreenMods screen, string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                Message(screen, Tr.T("Nothing to import"), Tr.T("The clipboard is empty or does not hold text.") + " " + CopyWholeProfile);
                return;
            }

            SharedProfile shared = ProfileShareFormat.Parse(text, out string error);
            if (shared == null)
            {
                Message(screen, CannotImport, Tr.T("The clipboard does not hold a usable BetterMods profile: {0}.", error ?? UnknownProblem));
                return;
            }

            AskName(screen, shared, fromStored: false);
        }

        /// <summary>
        /// A stored profile made for another game version, picked in the chooser: its disabled set is
        /// turned into the same input a shared file gives (<see cref="ProfileImportRules.FromStoredProfile"/>),
        /// against what is installed now, and goes through the ordinary import from there - name,
        /// plan, confirmation, a NEW profile stamped for this version. The original is never changed.
        /// </summary>
        private static void FromStoredProfile(GuiScreenMods screen, ModProfile stored)
        {
            if (stored == null || ProfileStore.FindProfile(stored.Id) == null)
            {
                Message(screen, CannotImport, Tr.T("That profile no longer exists."));
                return;
            }

            List<InstalledModVersions> installed = InstalledNow(out bool reliable);
            if (!reliable)
            {
                Message(screen, CannotImport, Tr.T("The installed mod list could not be read, so BetterMods cannot tell which mods the profile uses. Press Reload Mods and try again.")); // tr: Reload Mods is the game's button
                return;
            }

            SharedProfile shared = ProfileImportRules.FromStoredProfile(stored.Name, ProfileStore.GetDisabledMods(stored.Id), installed, stored.GameVersion);
            if (shared == null)
            {
                Message(screen, CannotImport, Tr.T("The profile {0} does not hold a usable BetterMods profile: {1}.", ModUpdateRules.DisplayLine(stored.Name, 60), UnknownProblem));
                return;
            }

            AskName(screen, shared, fromStored: true);
        }

        /// <summary>
        /// True when <paramref name="shared"/> was made for another game version (major.minor) than the
        /// running one - a shared file's <c>gameVersion</c>, or a stored profile's tag. Importing it is a
        /// MIGRATION: the player is warned, and once the copy exists the Mod DB is asked for releases
        /// tagged for this version.
        /// </summary>
        private static bool IsMigration(SharedProfile shared)
        {
            return shared != null && ProfileGameVersionRules.IsDifferentGameVersion(shared.GameVersion, ModUpdateService.GameVersionChecked);
        }

        // ---------------------------------------------------------------- import: name, plan, confirm

        private static void AskName(GuiScreenMods screen, SharedProfile shared, bool fromStored)
        {
            string running = ProfileGameVersionRules.Label(ModUpdateService.GameVersionChecked);
            string intro;

            if (IsMigration(shared))
            {
                // Plain text, capped at 700 by the prompt.
                string made = ProfileGameVersionRules.Label(shared.GameVersion);
                intro = (fromStored
                            // tr: {1} and {2} are game versions such as "Vintage Story 1.22"; this and the next text share 700 characters, keep them short
                            ? Tr.T("\"{0}\" was made for {1}. It will be migrated to {2}: a NEW profile for this version is created and the original stays for {1}.", shared.Name, made, running)
                            // tr: {1} and {2} are game versions such as "Vintage Story 1.22"; this and the next text share 700 characters, keep them short
                            : Tr.T("\"{0}\" was made for {1}. It will be migrated to {2}: a NEW profile for this version is created.", shared.Name, made, running)) +
                        " " + Tr.T("Mods are matched to what is installed here, and releases tagged for this version are offered where needed.");
            }
            else
            {
                intro = ListsMods(shared) + " " + Tr.T("It becomes a new profile; your other profiles are not changed.");
            }

            ShowModal(screen, manager => new GuiScreenBetterModsTextPrompt(
                Tr.T("Import profile"),
                intro,
                Tr.T("Name of the new profile"),
                shared.Name,
                ProfileShareFormat.MaxNameLength,
                null,
                null,
                1,
                Tr.T("Next"), // tr: button, to the next step
                name => string.IsNullOrWhiteSpace(name) ? Tr.T("Enter a name.") : null,
                (confirmed, name, _) => Post(() =>
                {
                    Return(screen);
                    if (confirmed) ConfirmPlan(screen, shared, name, fromStored);
                }),
                manager,
                screen,
                PopupKinds.ImportProfile));
        }

        /// <summary>What a shared profile is, one sentence; where it was exported only as far as the file says.</summary>
        private static string ListsMods(SharedProfile shared)
        {
            int count = shared.Mods.Count;
            bool version = !string.IsNullOrEmpty(shared.GameVersion);
            bool by = !string.IsNullOrEmpty(shared.ExportedBy);

            // tr: {1} is the profile's name, {3} (or {2} in the text without a game version) the program it was exported with, such as "BetterMods 1.2.9"
            if (version && by) return Tr.N(count, "\"{1}\" lists {0} mod, exported on Vintage Story {2} with {3}.", "\"{1}\" lists {0} mods, exported on Vintage Story {2} with {3}.", shared.Name, shared.GameVersion, shared.ExportedBy);
            if (version) return Tr.N(count, "\"{1}\" lists {0} mod, exported on Vintage Story {2}.", "\"{1}\" lists {0} mods, exported on Vintage Story {2}.", shared.Name, shared.GameVersion);
            if (by) return Tr.N(count, "\"{1}\" lists {0} mod with {2}.", "\"{1}\" lists {0} mods with {2}.", shared.Name, shared.ExportedBy); // tr: {2} is the program the profile was exported with, such as "BetterMods 1.2.9"
            return Tr.N(count, "\"{1}\" lists {0} mod.", "\"{1}\" lists {0} mods.", shared.Name);
        }

        private static void ConfirmPlan(GuiScreenMods screen, SharedProfile shared, string name, bool fromStored)
        {
            string blocked = ImportBlocked();
            if (blocked != null)
            {
                Report(blocked, true);
                return;
            }

            List<InstalledModVersions> installed = InstalledNow(out bool reliable);
            if (!reliable)
            {
                Message(screen, CannotImport, Tr.T("The installed mod list could not be read, so BetterMods cannot tell what to download. Press Reload Mods and try again.")); // tr: Reload Mods is the game's button
                return;
            }

            ImportPlan plan = ProfileImportRules.Plan(installed, shared);
            string body = PlanBody(shared, name, plan, fromStored);
            string confirmLabel = plan.Downloads.Count > 0
                ? Tr.T("Create and download") // tr: button, creates a profile and downloads its mods; max 30
                : Tr.T("Create profile"); // tr: button; max 30

            ShowModal(screen, manager => new GuiScreenBetterModsConfirm(
                IsMigration(shared) ? Tr.T("Migrate profile") : Tr.T("Import profile"), body, confirmLabel, null,
                choice => Post(() =>
                {
                    Return(screen);
                    if (choice == BetterModsConfirmChoice.Confirm) Execute(screen, shared, name, plan);
                }),
                manager, screen, popupKind: PopupKinds.ImportProfile));
        }

        private static string PlanBody(SharedProfile shared, string name, ImportPlan plan, bool fromStored)
        {
            StringBuilder body = new StringBuilder();
            bool migration = IsMigration(shared);

            if (migration)
            {
                string made = Vtml(ProfileGameVersionRules.Label(shared.GameVersion));
                string running = Vtml(ProfileGameVersionRules.Label(ModUpdateService.GameVersionChecked));
                // tr: {0} and {1} are game versions such as "Vintage Story 1.22"
                body.Append("<strong>").Append(Tr.T("Made for {0} - migrating to {1}.", made, running)).Append("</strong> ")
                    .Append(fromStored
                        ? Tr.T("A new profile is created for this version; the original is not changed and stays available to {0}.", made) // tr: {0} is a game version such as "Vintage Story 1.22"
                        : Tr.T("A new profile is created for this version."))
                    .Append(' ')
                    .Append(Tr.T("Afterwards each of its mods is looked up on the Mod DB, and a release tagged for this version is offered where the one in the profile is not."))
                    .Append("\n\n");
            }

            body.Append(Tr.T("Create the profile <strong>{0}</strong>?", Vtml(name)));
            if (!string.IsNullOrEmpty(shared.Description)) body.Append("\n<font opacity=\"0.6\">").Append(Vtml(shared.Description)).Append("</font>");
            body.Append("\n\n");

            if (plan.Downloads.Count > 0)
            {
                body.Append("<strong>").Append(Tr.T("Download from the Mod DB ({0}):", plan.Downloads.Count)).Append("</strong>\n"); // tr: heading over the mods to download; {0} is how many
                foreach (ImportMod mod in plan.Downloads.Take(MaxListedNames))
                {
                    body.Append("- ").Append(Vtml(mod.Label)).Append(' ').Append(Vtml(mod.Version))
                        .Append(mod.ExistingKeys.Count > 0 ? " <font opacity=\"0.6\">" + Tr.T("(another version is installed)") + "</font>" : "").Append('\n');
                }

                AppendMore(body, plan.Downloads.Count);
                body.Append('\n');
            }

            if (plan.Installed.Count > 0)
            {
                body.Append("<strong>").Append(Tr.T("Already installed ({0}):", plan.Installed.Count)).Append("</strong> ") // tr: heading before the names of the mods; {0} is how many
                    .Append(Vtml(NameList(plan.Installed.Select(m => m.Label)))).Append("\n\n");
            }

            if (plan.Unavailable.Count > 0)
            {
                body.Append("<strong>").Append(Tr.T("Not available at that version ({0}):", plan.Unavailable.Count)).Append("</strong> ") // tr: heading before the names of the mods; {0} is how many
                    .Append(Vtml(NameList(plan.Unavailable.Select(m => m.Label + " " + m.Version))))
                    .Append("\n<font opacity=\"0.6\">").Append(Tr.T("The Mod DB cannot be asked for these versions; you will be offered the newest release instead.")).Append("</font>\n\n");
            }

            if (plan.TurnedOff.Count > 0)
            {
                body.Append(fromStored
                        ? Tr.T("<strong>Off in the new profile ({0})</strong> - off in the original:", plan.TurnedOff.Count) // tr: before the names of the mods that will be switched off; {0} is how many
                        : Tr.T("<strong>Off in the new profile ({0})</strong> - installed here but not in the file:", plan.TurnedOff.Count)) // tr: before the names of the mods that will be switched off; {0} is how many
                    .Append(' ').Append(Vtml(NameList(plan.TurnedOff))).Append("\n\n");
            }

            if (shared.SkippedEntries > 0)
            {
                body.Append("<font opacity=\"0.6\">")
                    .Append(Tr.N(shared.SkippedEntries, "{0} entry of the file skipped (game mods, BetterMods, repeats or unreadable).", "{0} entries of the file skipped (game mods, BetterMods, repeats or unreadable)."))
                    .Append("</font>\n\n");
            }

            body.Append("<font opacity=\"0.6\">")
                // tr: Apply Profile is the button's name
                .Append(Tr.T("Game mods and BetterMods stay as they are. Downloads are switched on in the new profile only; " +
                             "every other profile keeps what it has. The new profile is not applied - press Apply Profile when you want to use it."))
                .Append("</font>");

            return body.ToString();
        }

        // ---------------------------------------------------------------- import: create + install

        /// <summary>The state an import carries from the confirmation to its summaries.</summary>
        private sealed class ImportSession
        {
            public string ProfileId;
            public string Name;
            public ImportPlan Plan;

            /// <summary>The profile was made for another game version (<see cref="IsMigration"/>).</summary>
            public bool Migrating;
        }

        private static void Execute(GuiScreenMods screen, SharedProfile shared, string name, ImportPlan plan)
        {
            try
            {
                string blocked = ImportBlocked();
                if (blocked != null)
                {
                    Report(blocked, true);
                    return;
                }

                // Null also when the profile file could not be saved: nothing is downloaded into a
                // profile that would be gone after a restart.
                ModProfile created = ProfileStore.CreateProfileWithDisabled(name, plan.Disabled);
                TrMessage problem = ProfileStore.TakeWriteProblem();
                if (created == null)
                {
                    Report(problem != null
                        ? Tr.T("Not imported, nothing downloaded - {0}", problem)
                        : Tr.T("Not imported, nothing downloaded - the profile could not be created (see the log)"), true);
                    return;
                }

                ModsScreenProfileUi.SetViewedProfile(created.Id);
                ImportSession session = new ImportSession { ProfileId = created.Id, Name = created.Name, Plan = plan, Migrating = IsMigration(shared) };

                BetterModsModSystem.Logger?.Notification("[BetterMods] Imported profile '{0}'{1}: {2} installed, {3} to download, {4} unavailable, {5} switched off.",
                    created.Name, session.Migrating ? " (migrated from " + ProfileGameVersionRules.LogLabel(shared.GameVersion) + ")" : "", plan.Installed.Count, plan.Downloads.Count, plan.Unavailable.Count, plan.TurnedOff.Count);

                if (plan.Downloads.Count == 0)
                {
                    FinishExact(screen, session, new List<DependencyInstallResult>(), problem);
                    return;
                }

                List<DependencyRelease> releases = plan.Downloads
                    .Select(d => new DependencyRelease { ModId = d.ModId, Version = d.Version, ExistingKeys = new List<string>(d.ExistingKeys) })
                    .ToList();

                bool started = ModUpdateService.StartDependencyInstall(releases, created.Id,
                    results => FinishExact(screen, session, results, problem), Tr.T("Importing profile")); // tr: before the progress of the downloads

                if (!started)
                {
                    // The profile exists, so still summarise: every download as not installed, plus
                    // the unavailable ones, with the newest releases and the Install latest offer.
                    BetterModsModSystem.Logger?.Warning("[BetterMods] The downloads for imported profile '{0}' could not start.", created.Name);
                    List<DependencyInstallResult> notStarted = plan.Downloads
                        .Select(d => new DependencyInstallResult { ModId = d.ModId, Version = d.Version, Error = Tr.Both(() => Tr.T("the download could not start")) })
                        .ToList();

                    FinishExact(screen, session, notStarted, problem ?? Tr.Both(() => Tr.T("its downloads could not start (see the log)"))); // tr: after "Imported ... -"
                    return;
                }

                screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Importing a profile failed.");
                BetterModsModSystem.Logger?.Error(e);
                Report(Tr.T("Importing the profile failed (see the log)"), true);
            }
        }

        /// <summary>A mod the import could not install, and what the mod DB has for it.</summary>
        private sealed class ImportLookup
        {
            public ImportMod Mod;
            public TrMessage Reason;

            /// <summary>
            /// Not a failure: a migrated mod that IS installed, looked up to see whether a release tagged
            /// for this game version should be offered instead (<see cref="ProfileImportRules.OffersTaggedRelease"/>).
            /// </summary>
            public bool Review;

            public bool NotOnDb;
            public TrMessage LookupError;
            public List<ModRelease> Releases;
            public LatestPick Pick;
        }

        /// <summary>
        /// After the exact releases (main thread, mod list already reloaded) - or straight after creating
        /// the profile when there was nothing to download or the downloads could not start: success goes
        /// to the status line; anything not installed is looked up on the mod DB and listed.
        /// </summary>
        private static void FinishExact(GuiScreenMods screen, ImportSession session, List<DependencyInstallResult> results, TrMessage writeProblem)
        {
            try
            {
                results ??= new List<DependencyInstallResult>();
                int downloaded = results.Count(r => r?.InstalledKey != null);

                List<ImportLookup> failures = new List<ImportLookup>();
                foreach (DependencyInstallResult result in results)
                {
                    // A declined license is an answer, not something to look for another release of.
                    if (result == null || result.InstalledKey != null || result.Declined) continue;

                    ImportMod mod = session.Plan.Downloads.FirstOrDefault(d => string.Equals(d.ModId, result.ModId, StringComparison.OrdinalIgnoreCase))
                                    ?? new ImportMod { ModId = result.ModId, Version = result.Version };
                    failures.Add(new ImportLookup { Mod = mod, Reason = result.Error ?? Tr.Both(() => Tr.T("unexpected error")) });
                }

                foreach (ImportMod mod in session.Plan.Unavailable)
                {
                    failures.Add(new ImportLookup { Mod = mod, Reason = Tr.Both(() => Tr.T("the Mod DB cannot be asked for version {0}", mod.Version)) });
                }

                // A migration also asks the Mod DB about every mod it did install, to offer a release
                // tagged for this game version where the one in the profile is not.
                List<ImportLookup> reviews = session.Migrating ? MigrationReviews(session, results) : new List<ImportLookup>();

                List<string> parts = new List<string>();
                if (downloaded > 0) parts.Add(Tr.N(downloaded, "{0} downloaded", "{0} downloaded")); // tr: counts mods
                if (session.Plan.Installed.Count > 0) parts.Add(Tr.N(session.Plan.Installed.Count, "{0} already installed", "{0} already installed")); // tr: counts mods
                string details = string.Join(", ", parts);
                string name = ModUpdateRules.DisplayLine(session.Name, 40);

                string head;
                if (session.Migrating) head = parts.Count > 0 ? Tr.T("Migrated \"{0}\" ({1})", name, details) : Tr.T("Migrated \"{0}\"", name); // tr: {0} is a profile's name
                else head = parts.Count > 0 ? Tr.T("Imported \"{0}\" ({1})", name, details) : Tr.T("Imported \"{0}\"", name); // tr: {0} is a profile's name

                List<string> declined = results.Where(r => r?.Declined == true).Select(r => r.ModId + " " + r.Version).ToList();
                if (declined.Count > 0) head += " - " + LicensePromptText.NotInstalled(string.Join(", ", declined));

                if (failures.Count == 0 && reviews.Count == 0)
                {
                    ReportDone(session, head, writeProblem);
                    return;
                }

                if (writeProblem != null) head += " - " + writeProblem.Local;

                Report(head + " - " + (failures.Count > 0
                        ? Tr.N(failures.Count, "{0} not installed, looking for their newest releases...", "{0} not installed, looking for their newest releases...") // tr: counts mods
                        : Tr.T("checking the Mod DB for releases for this game version...")),
                    failures.Count > 0);

                List<ImportLookup> all = failures.Concat(reviews).ToList();
                LookUpLatest(screen, all, head, () =>
                {
                    List<ImportLookup> offered = KeptReviews(reviews);
                    if (failures.Count == 0 && offered.Count == 0)
                    {
                        ReportDone(session, head, null);
                        return;
                    }

                    ShowFailures(screen, session, failures, offered, head);
                });
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Finishing a profile import failed.");
                BetterModsModSystem.Logger?.Error(e);
                Report(Tr.T("Imported \"{0}\", but its summary failed (see the log)", ModUpdateRules.DisplayLine(session?.Name, 40)), true);
            }
        }

        /// <summary>
        /// The success line of an import with nothing left to offer. A migration adds how many of the
        /// new profile's mods have unmet dependencies (<see cref="DependencySummary"/>).
        /// </summary>
        private static void ReportDone(ImportSession session, string head, TrMessage writeProblem)
        {
            if (writeProblem != null)
            {
                Report(head + " - " + writeProblem.Local, true);
                return;
            }

            string dependencies = session.Migrating ? DependencySummary(session.ProfileId) : null;
            Report(head + " - " + (dependencies ?? Tr.T("press Apply Profile to use it")), dependencies != null); // tr: Apply Profile is the button's name; follows "Imported ... -"
        }

        /// <summary>
        /// One <see cref="ImportLookup.Review"/> per mod a migration switched on - selected because it
        /// was installed, or just downloaded - except game-provided ones. Looked up after the failures,
        /// so they never push a failure past <see cref="MaxLookups"/>.
        /// </summary>
        private static List<ImportLookup> MigrationReviews(ImportSession session, List<DependencyInstallResult> results)
        {
            List<ImportLookup> reviews = new List<ImportLookup>();
            string running = ModUpdateRules.DisplayLine(ModUpdateService.GameVersionChecked, 30);
            TrMessage reason = Tr.Both(() => Tr.T("not tagged for {0}", running)); // tr: a mod's release; {0} is a game version

            foreach (ImportMod mod in session.Plan.Installed)
            {
                if (mod == null || ProfileShareFormat.IsReservedModId(mod.ModId)) continue;
                reviews.Add(new ImportLookup { Mod = mod, Reason = reason, Review = true });
            }

            foreach (DependencyInstallResult result in results ?? new List<DependencyInstallResult>())
            {
                if (result?.InstalledKey == null || ProfileShareFormat.IsReservedModId(result.ModId)) continue;

                ImportMod mod = session.Plan.Downloads.FirstOrDefault(d => string.Equals(d.ModId, result.ModId, StringComparison.OrdinalIgnoreCase))
                                ?? new ImportMod { ModId = result.ModId, Version = result.Version };
                reviews.Add(new ImportLookup { Mod = mod, Reason = reason, Review = true });
            }

            return reviews;
        }

        /// <summary>The reviews that ended with an offer (<see cref="ProfileImportRules.OffersTaggedRelease"/>). Main thread.</summary>
        private static List<ImportLookup> KeptReviews(List<ImportLookup> reviews)
        {
            string running = ModUpdateService.GameVersionChecked;
            return reviews.Where(r => r.Releases != null && ProfileImportRules.OffersTaggedRelease(r.Mod.Version, r.Releases, r.Pick, running)).ToList();
        }

        /// <summary>
        /// "N mods with unmet dependencies" for <paramref name="profileId"/> - the cards' own check
        /// (<see cref="DependencyFixService.BuildView"/>, <see cref="DependencyRules.Issues"/>) over the
        /// installed mods - or null when there are none or it cannot be told. Never throws.
        /// </summary>
        private static string DependencySummary(string profileId)
        {
            try
            {
                List<ModContainer> mods = InstalledModScanner.MenuMods(ClientProgram.screenManager, out bool reliable);
                if (!reliable) return null;

                List<ModVersionGroup> groups = ModGrouping.Build(mods.Where(m => m?.Info != null).ToList(), profileId);
                DependencyView view = DependencyFixService.BuildView(groups);
                if (view == null) return null;

                int count = groups.Count(g => g != null && view.IssuesFor(g).Count > 0);
                return count == 0
                    ? null
                    // tr: Fix dependencies is the name of a button on a mod's card
                    : Tr.N(count, "{0} mod with unmet dependencies - see their cards (Fix dependencies)", "{0} mods with unmet dependencies - see their cards (Fix dependencies)");
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not check the dependencies of a migrated profile: {0}", e.Message);
                return null;
            }
        }

        /// <summary>
        /// Mod DB lookup runs in flight (<see cref="LookUpLatest"/>). While any is, a new import and
        /// Install latest are refused (<see cref="ImportBlocked"/>) and the Import button is disabled.
        /// </summary>
        private static int pendingLookups;

        /// <summary>True while a Mod DB lookup for an import is still running.</summary>
        public static bool LookupsPending => Volatile.Read(ref pendingLookups) > 0;

        /// <summary>
        /// Called by the mods screen after it composed: the Import button is off while
        /// <see cref="LookupsPending"/> (the screen rebuilds when the lookups end). Never throws.
        /// </summary>
        public static void AfterCompose(GuiComposer composer)
        {
            try
            {
                if (composer?.GetButton(ImportButtonKey) is GuiElementTextButton import) import.Enabled = !LookupsPending;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not update the Import profile button: {0}", e.Message);
            }
        }

        /// <summary>
        /// One <c>api/mod/&lt;modid&gt;</c> request per failure (at most <see cref="MaxLookups"/>, four at a
        /// time) on the thread pool; the answers are parsed there, the pick (which reads the blocklist)
        /// is made back on the main thread, then <paramref name="done"/> runs there - unless the mods
        /// screen was closed meanwhile, in which case the results are logged and only the status line
        /// says how many were not installed. Counted in <see cref="pendingLookups"/> until then.
        /// </summary>
        private static void LookUpLatest(GuiScreenMods screen, List<ImportLookup> failures, string head, Action done)
        {
            string modDbUrl;
            try
            {
                modDbUrl = ClientSettings.ModDbUrl;
            }
            catch (Exception)
            {
                modDbUrl = null;
            }

            List<ImportLookup> work = failures.Take(MaxLookups).ToList();
            foreach (ImportLookup lookup in failures.Skip(MaxLookups)) lookup.LookupError = Tr.Both(() => Tr.T("not looked up (too many mods)"));

            if (modDbUrl == null || ModUpdateRules.HttpsModDbRoot(modDbUrl) == null)
            {
                foreach (ImportLookup lookup in work) lookup.LookupError = Tr.Both(() => Tr.T("the configured Mod DB address is not https"));
                Post(done);
                return;
            }

            Interlocked.Increment(ref pendingLookups);

            Task.Run(async () =>
            {
                using SemaphoreSlim gate = new SemaphoreSlim(LookupParallel, LookupParallel);
                await Task.WhenAll(work.Select(async lookup =>
                {
                    await gate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        string json = await ModDbClient.FetchModAsync(modDbUrl, lookup.Mod.ModId, CancellationToken.None).ConfigureAwait(false);
                        if (json == null)
                        {
                            lookup.NotOnDb = true;
                        }
                        else
                        {
                            List<ModRelease> parsed = ModReleaseRules.ParseReleases(json, out bool notOnDb);
                            if (notOnDb) lookup.NotOnDb = true;
                            else if (parsed == null) lookup.LookupError = Tr.Both(() => Tr.T("the Mod DB's answer could not be read"));
                            else lookup.Releases = parsed;
                        }
                    }
                    catch (ModDbException e)
                    {
                        lookup.LookupError = e.Text;
                    }
                    catch (Exception e)
                    {
                        lookup.LookupError = Tr.Both(() => Tr.T("unexpected error ({0})", ModUpdateRules.DisplayLine(e.Message, 80)));
                    }
                    finally
                    {
                        gate.Release();
                    }
                })).ConfigureAwait(false);
            }).ContinueWith(_ => Post(() =>
            {
                // Cleared first, so a throw below cannot leave imports blocked for the session.
                Interlocked.Decrement(ref pendingLookups);

                string running = ModUpdateService.GameVersionChecked;
                foreach (ImportLookup lookup in work)
                {
                    if (lookup.Releases != null)
                    {
                        lookup.Pick = ProfileImportRules.PickLatest(lookup.Mod.ModId, lookup.Releases, running, ModUpdateService.IsReleaseBlocked);
                    }
                }

                if (screen == null || !screen.IsOpened)
                {
                    // Late: the mods screen is gone (or under another dialog). No modal over whatever
                    // is open now - the results go to the log and the status line.
                    LogDroppedLookups(failures);
                    int notInstalled = failures.Count(f => !f.Review);
                    Report(head + " - " + (notInstalled > 0
                        ? Tr.N(notInstalled, "{0} not installed (see the log)", "{0} not installed (see the log)") // tr: counts mods
                        : Tr.T("its Mod DB check was not finished (see the log)")), true);
                    return;
                }

                done();
            }), TaskScheduler.Default);
        }

        private static void LogDroppedLookups(List<ImportLookup> failures)
        {
            BetterModsModSystem.Logger?.Notification("[BetterMods] The mods screen was closed before the Mod DB lookups for an imported profile finished; not installed:");
            foreach (ImportLookup failure in failures)
            {
                if (failure.Review) continue;

                string newest = failure.Pick != null ? "newest " + failure.Pick.Release.Version
                    : failure.NotOnDb ? "not on the Mod DB"
                    : failure.LookupError != null ? "lookup failed: " + failure.LookupError.English
                    : "no installable release";

                BetterModsModSystem.Logger?.Notification("[BetterMods]   {0} {1} ({2}; {3})", failure.Mod.ModId, failure.Mod.Version, failure.Reason?.English, newest);
            }
        }

        /// <summary>
        /// The list after an import: <paramref name="failures"/> (not installed at the version asked
        /// for) with their newest release, and - for a migration - <paramref name="reviews"/> (installed,
        /// but at a version not tagged for this game version, with one that is). "Install latest" takes
        /// every entry that has a pick.
        /// </summary>
        private static void ShowFailures(GuiScreenMods screen, ImportSession session, List<ImportLookup> failures, List<ImportLookup> reviews, string head)
        {
            reviews ??= new List<ImportLookup>();
            List<ImportLookup> candidates = failures.Where(f => f.Pick != null).Concat(reviews).ToList();

            string dependencies = session.Migrating ? DependencySummary(session.ProfileId) : null;
            List<string> line = new List<string>();
            if (failures.Count > 0) line.Add(Tr.N(failures.Count, "{0} not installed", "{0} not installed")); // tr: counts mods
            if (reviews.Count > 0) line.Add(Tr.N(reviews.Count, "{0} release for this game version to offer", "{0} releases for this game version to offer"));
            else if (candidates.Count > 0) line.Add(Tr.N(candidates.Count, "{0} with a newer release to offer", "{0} with a newer release to offer")); // tr: counts mods
            if (dependencies != null) line.Add(dependencies);
            Report(head + " - " + string.Join(", ", line), true);

            if (screen == null || !screen.IsOpened) return;

            string running = ModUpdateRules.DisplayLine(ModUpdateService.GameVersionChecked, 30);
            StringBuilder body = new StringBuilder();

            if (failures.Count > 0)
            {
                body.Append(session.Migrating
                        ? Tr.T("Created <strong>{0}</strong>, but these mods could not be installed at the version in the profile:", Vtml(session.Name)) // tr: {0} is a profile's name
                        : Tr.T("Created <strong>{0}</strong>, but these mods could not be installed at the version in the file:", Vtml(session.Name))) // tr: {0} is a profile's name
                    .Append("\n\n");
            }
            else
            {
                body.Append(Tr.T("Created <strong>{0}</strong>.", Vtml(session.Name))).Append("\n\n"); // tr: {0} is a profile's name
            }

            foreach (ImportLookup failure in failures)
            {
                ImportMod mod = failure.Mod;
                body.Append("- ");
                if (failure.Releases != null) body.Append("<a href=\"").Append(ModPageHref).Append(Vtml(mod.ModId)).Append("\">").Append(Vtml(mod.Label)).Append("</a>");
                else body.Append(Vtml(mod.Label));

                body.Append(' ').Append(Vtml(mod.Version)).Append(" <font opacity=\"0.6\">(").Append(Vtml(ModUpdateRules.DisplayLine(failure.Reason?.Local, 120))).Append(")</font>\n   ");

                if (failure.Pick != null)
                {
                    body.Append(Tr.T("Newest: <strong>{0}</strong>", Vtml(failure.Pick.Release.Version))); // tr: {0} is the newest version of a mod
                    if (!failure.Pick.TaggedForRunning) body.Append(" <font opacity=\"0.6\">").Append(Tr.T("(not tagged for {0})", Vtml(running))).Append("</font>"); // tr: a mod's release; {0} is a game version
                }
                else if (failure.NotOnDb)
                {
                    body.Append(Tr.T("Not on the Mod DB."));
                }
                else if (failure.LookupError != null)
                {
                    body.Append(Tr.T("Mod DB lookup failed: {0}", Vtml(ModUpdateRules.DisplayLine(failure.LookupError.Local, 120))));
                }
                else
                {
                    body.Append(Tr.T("No release on the Mod DB can be installed."));
                }

                body.Append('\n');
            }

            if (reviews.Count > 0)
            {
                body.Append(failures.Count > 0 ? "\n" : "")
                    .Append("<strong>").Append(Tr.T("Not tagged for {0} ({1}):", Vtml(running), reviews.Count)).Append("</strong>\n"); // tr: heading over a list of mods; {0} is a game version, {1} how many mods

                foreach (ImportLookup review in reviews)
                {
                    ImportMod mod = review.Mod;
                    body.Append("- <a href=\"").Append(ModPageHref).Append(Vtml(mod.ModId)).Append("\">").Append(Vtml(mod.Label)).Append("</a> ")
                        .Append(Tr.T("{0} <font opacity=\"0.6\">to</font> <strong>{1}</strong>", Vtml(mod.Version), Vtml(review.Pick.Release.Version))).Append('\n'); // tr: from one version of a mod to another
                }
            }

            if (dependencies != null)
            {
                body.Append("\n<font opacity=\"0.6\">").Append(Vtml(dependencies)).Append(".</font>\n");
            }

            if (candidates.Count > 0)
            {
                body.Append("\n<font opacity=\"0.6\">")
                    // tr: Install latest is the button's name; {0} is a profile's name
                    .Append(Tr.T("Install latest puts the release shown above into <strong>{0}</strong> for each mod that has one; other profiles keep their versions. A release not tagged for your game version may not work.", Vtml(session.Name)))
                    .Append("</font>");
            }

            ShowModal(screen, manager => new GuiScreenBetterModsConfirm(
                failures.Count > 0
                    ? Tr.T("Some mods were not installed") // tr: dialog title
                    : Tr.T("Releases for {0}", running), // tr: dialog title; {0} is a game version
                body.ToString(),
                Tr.T("Install latest"), // tr: button, installs the newest versions of the mods; max 30
                null,
                choice => Post(() =>
                {
                    Return(screen);
                    if (choice == BetterModsConfirmChoice.Confirm) InstallLatest(screen, session, candidates);
                }),
                manager, screen,
                cancelLabel: Tr.T("Close"),
                onlyCancel: candidates.Count == 0,
                popupKind: PopupKinds.ImportResult,
                onBodyLink: link =>
                {
                    string href = link?.Href;
                    Post(() =>
                    {
                        Return(screen);
                        if (href == null || !href.StartsWith(ModPageHref, StringComparison.Ordinal)) return;

                        string modId = href.Substring(ModPageHref.Length);
                        if (!failures.Concat(reviews).Any(f => string.Equals(f.Mod.ModId, modId, StringComparison.OrdinalIgnoreCase))) return;

                        // Comes back to this list after the page opened (or the question was answered).
                        ModsScreenProfileUi.OpenModPage(screen, modId, () => ShowFailures(screen, session, failures, reviews, head));
                    });
                }));
        }

        /// <summary>
        /// "Install latest": a pick that is installed by now is just selected in the imported profile;
        /// the rest are downloaded into it with the same installer.
        /// </summary>
        private static void InstallLatest(GuiScreenMods screen, ImportSession session, List<ImportLookup> candidates)
        {
            try
            {
                string blocked = ImportBlocked();
                if (blocked != null)
                {
                    Report(blocked, true);
                    return;
                }

                if (ProfileStore.FindProfile(session.ProfileId) == null)
                {
                    Report(Tr.T("Not installing - the imported profile no longer exists"), true);
                    return;
                }

                List<InstalledModVersions> installedList = InstalledNow(out bool reliable);
                if (!reliable)
                {
                    Report(Tr.T("Not installing - the installed mod list could not be read; press Reload Mods and try again"), true); // tr: Reload Mods is the game's button
                    return;
                }

                Dictionary<string, InstalledModVersions> installed = installedList.ToDictionary(m => m.ModId, StringComparer.OrdinalIgnoreCase);

                List<KeyValuePair<List<string>, string>> selections = new List<KeyValuePair<List<string>, string>>();
                List<DependencyRelease> downloads = new List<DependencyRelease>();

                foreach (ImportLookup candidate in candidates)
                {
                    string modId = candidate.Mod.ModId;
                    string version = candidate.Pick.Release.Version;
                    List<string> keys = installed.TryGetValue(modId, out InstalledModVersions mod) ? mod.Keys : new List<string>();
                    string key = keys.FirstOrDefault(k => string.Equals(ProfileImportRules.VersionOf(k), version, StringComparison.OrdinalIgnoreCase));

                    if (key != null) selections.Add(new KeyValuePair<List<string>, string>(new List<string>(keys), key));
                    else downloads.Add(new DependencyRelease { ModId = modId, Version = version, ExistingKeys = new List<string>(keys) });
                }

                if (selections.Count > 0)
                {
                    ProfileStore.SetVersionSelections(session.ProfileId, selections);
                    if (ProfileStore.IsLiveProfile(session.ProfileId)) ProfileStore.PushGroupsToClientSettings(selections);
                }

                TrMessage problem = ProfileStore.TakeWriteProblem();
                string name = ModUpdateRules.DisplayLine(session.Name, 40);

                if (downloads.Count == 0)
                {
                    Report(problem != null ? problem.Local : Tr.T("Selected the newest installed releases in \"{0}\"", name), problem != null); // tr: {0} is a profile's name
                    return;
                }

                bool started = ModUpdateService.StartDependencyInstall(downloads, session.ProfileId, results =>
                {
                    int ok = results?.Count(r => r.InstalledKey != null) ?? 0;
                    DependencyInstallResult first = results?.FirstOrDefault(r => r.InstalledKey == null);
                    // tr: {0} is the number of releases to install, {1} how many were installed, {2} a profile's name
                    Report(Tr.N(downloads.Count, "Installed {1} of {0} newest releases into \"{2}\"", "Installed {1} of {0} newest releases into \"{2}\"", ok, name) +
                           (first != null ? " - " + first.ModId + ": " + first.Error?.Local : ""), results?.Exists(r => r.InstalledKey == null && !r.Declined) == true);
                }, Tr.T("Installing newest releases")); // tr: before the progress of the downloads

                if (!started) Report(Tr.T("Could not start installing the newest releases - see the log"), true);
                else screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Installing the newest releases for an imported profile failed.");
                BetterModsModSystem.Logger?.Error(e);
                Report(Tr.T("Installing the newest releases failed (see the log)"), true);
            }
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Every installed mod id with its keys newest first, as the planner wants them.</summary>
        private static List<InstalledModVersions> InstalledNow(out bool reliable)
        {
            return InstalledModScanner.MenuModVersions(ClientProgram.screenManager, out reliable);
        }

        /// <summary>Puts <paramref name="make"/>'s screen over the mods screen on the next frame, if that is still the open screen.</summary>
        private static void ShowModal(GuiScreenMods screen, Func<ScreenManager, GuiScreen> make)
        {
            Post(() =>
            {
                if (screen == null || !screen.IsOpened) return;

                ScreenManager manager = screen.ScreenManager;
                manager.LoadScreen(make(manager));
            });
        }

        /// <summary>Back to the mods screen as a re-entry (tab and scroll kept). Never throws.</summary>
        private static void Return(GuiScreenMods screen)
        {
            try
            {
                if (screen == null || screen.IsOpened) return;

                ModsScreenProfileUi.SuppressNextViewReset();
                screen.ScreenManager.LoadScreen(screen);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not return to the mods screen.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        private static void Message(GuiScreenMods screen, string title, string text)
        {
            ShowModal(screen, manager => new GuiScreenBetterModsConfirm(
                title, Vtml(text), null, null,
                _ => Post(() => Return(screen)),
                manager, screen, cancelLabel: Tr.T("OK"), onlyCancel: true, popupKind: PopupKinds.Failed));
        }

        /// <summary>One line on the mods screen's status slot (which rebuilds the screen on the next frame).</summary>
        private static void Report(string text, bool isError)
        {
            ModUpdateService.ReportSummary(text, isError);
        }

        /// <summary>
        /// Next frame, main thread. The queue invokes actions bare, so a throw would take the game
        /// down - hence the wrapper.
        /// </summary>
        private static void Post(Action action)
        {
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] A profile export/import step failed.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }

        private static string NameList(IEnumerable<string> names)
        {
            List<string> all = names.Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
            string list = string.Join(", ", all.Take(MaxListedNames).Select(n => ModUpdateRules.DisplayLine(n, 60)));
            return all.Count > MaxListedNames
                ? Tr.N(all.Count - MaxListedNames, "{1} and {0} more", "{1} and {0} more", list) // tr: {1} is a list of names, {0} how many are left out
                : list;
        }

        private static void AppendMore(StringBuilder body, int count)
        {
            if (count <= MaxListedNames) return;

            body.Append("<font opacity=\"0.6\">").Append(Tr.N(count - MaxListedNames, "... and {0} more", "... and {0} more")).Append("</font>\n"); // tr: last line of a list that is cut short
        }

        private static string Vtml(string text)
        {
            // VTML text decodes only &lt; &gt; &nbsp; (NOTES, "VTML layout details").
            return ModUpdateRules.DisplayLine(text, 400).Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
