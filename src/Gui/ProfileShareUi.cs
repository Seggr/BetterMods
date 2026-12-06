using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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

                string exportLabel = "Export profile";
                string importLabel = "Import profile";
                if (ButtonWidth(exportLabel, guiScale) + ButtonGap + ButtonWidth(importLabel, guiScale) > available)
                {
                    exportLabel = "Export";
                    importLabel = "Import";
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
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not add Export / Import profile: " + e.Message);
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
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not add Export / Import profile: " + e.Message);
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
                    Report("Nothing exported - the installed mod list could not be read", true);
                    return;
                }

                string status = Export(profileId, mods, null, out string path, out bool _, out bool isError);
                if (path != null && !ProfileExports.OpenFolder()) status += " (the folder could not be opened)";

                Report(status, isError);
                if (path != null) screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
            });

            return true;
        }

        /// <summary>
        /// Exports <paramref name="profileId"/>, grouped from <paramref name="installed"/>, to a new file
        /// and the clipboard (<paramref name="capi"/> in a world, null in the menu). Returns the one
        /// ASCII line to show; <paramref name="path"/> is the written file or null, <paramref name="copied"/>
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
                if (profile == null) return "Nothing exported - no profile is selected";

                List<ModContainer> mods = (installed ?? Enumerable.Empty<ModContainer>()).Where(m => m?.Info != null).ToList();
                List<ModVersionGroup> groups = ModGrouping.Build(mods, profileId);

                SharedProfile shared = ProfileExports.Build(profile.Name, groups);
                string json = ProfileShareFormat.Serialize(shared);

                string name = "\"" + ModUpdateRules.AsciiLine(profile.Name, 40) + "\" (" + Plural(shared.Mods.Count, "mod") + ")";

                // Never hand out a file the import would refuse (over MaxChars or MaxMods).
                if (ProfileShareFormat.Parse(json, out string unusable) == null)
                {
                    BetterModsModSystem.Logger?.Warning("[BetterMods] Not exporting profile '" + profile.Name + "': " + unusable + ".");
                    return "Could not export " + name + ": it could not be imported again - " + unusable;
                }

                path = ProfileExports.Write(profile.Name, json, out string error);
                copied = ProfileExports.TrySetClipboard(json, capi);

                if (path == null)
                {
                    return copied
                        ? "Copied " + name + " to the clipboard; the file could not be written: " + error
                        : "Could not export " + name + ": " + error;
                }

                isError = !copied;
                return "Exported " + name + " to " + ProfileExports.FolderName + "\\" + System.IO.Path.GetFileName(path) +
                       (copied ? " and copied it to the clipboard" : "; the clipboard could not be set");
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Exporting profile '" + profileId + "' failed.");
                BetterModsModSystem.Logger?.Error(e);
                return "Could not export the profile (see the log)";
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
            if (BetterModsModSystem.ClientApi != null) return "Not importing - leave the world first";
            if (ProfileStore.PersistenceSuspended) return "Not importing - profile config unreadable";
            if (ModUpdateService.IsInstalling) return "Not importing - wait for the running install to finish";
            if (LookupsPending) return "Not importing - wait for the Mod DB lookups of the last import to finish";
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
                ? "Paste a profile someone shared with you, pick an exported file, or copy one of your profiles from another game version.\n\n"
                : "Paste a profile someone shared with you, or pick an exported file.\n\n");

            if (files.Count == 0)
            {
                body.Append("<font opacity=\"0.6\">No profile files in ").Append(Vtml(ProfileExports.FolderName)).Append(" yet. Put a received .json file there, or paste it.</font>");
            }
            else
            {
                body.Append("<strong>Files in ").Append(Vtml(ProfileExports.FolderName)).Append("</strong> (newest first):\n");
                for (int i = 0; i < files.Count; i++)
                {
                    body.Append("<a href=\"").Append(FileHref).Append(i).Append("\">").Append(Vtml(files[i].FileName)).Append("</a>")
                        .Append("  <font opacity=\"0.6\">").Append(files[i].ModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm")).Append("</font>\n");
                }
            }

            if (others.Count > 0)
            {
                body.Append("\n\n<strong>From another game version</strong> (migrated into a copy for ")
                    .Append(Vtml(ProfileGameVersionRules.Label(ModUpdateService.GameVersionChecked))).Append("; the original stays):\n");
                for (int i = 0; i < others.Count; i++)
                {
                    body.Append("<a href=\"").Append(StoredHref).Append(i).Append("\">").Append(Vtml(others[i].Name)).Append("</a>")
                        .Append("  <font opacity=\"0.6\">").Append(Vtml(ProfileGameVersionRules.Label(others[i].GameVersion))).Append("</font>\n");
                }
            }

            ShowModal(screen, manager => new GuiScreenBetterModsConfirm(
                "Import profile", body.ToString(), "Paste from clipboard", "Open folder",
                choice => Post(() =>
                {
                    Return(screen);
                    if (choice == BetterModsConfirmChoice.Confirm)
                    {
                        string text = ProfileExports.TryGetClipboard(out bool tooLarge);
                        if (tooLarge)
                        {
                            Message(screen, "Cannot import profile", "The clipboard holds more than " + (ProfileShareFormat.MaxChars / 1024) +
                                    " KB of text, which is not a BetterMods profile. Copy the whole exported profile (it starts with {) and try again.");
                        }
                        else
                        {
                            FromText(screen, text, "The clipboard");
                        }
                    }
                    else if (choice == BetterModsConfirmChoice.Extra && !ProfileExports.OpenFolder())
                    {
                        Report("Could not open the " + ProfileExports.FolderName + " folder", true);
                    }
                }),
                manager, screen,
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
                        Continue(screen, shared, error, "The file " + ModUpdateRules.AsciiLine(files[index].FileName, 60));
                    });
                }));
        }

        private static void FromText(GuiScreenMods screen, string text, string source)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                Message(screen, "Nothing to import", source + " is empty or does not hold text. Copy the whole exported profile (it starts with {) and try again.");
                return;
            }

            SharedProfile shared = ProfileShareFormat.Parse(text, out string error);
            Continue(screen, shared, error, source);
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
                Message(screen, "Cannot import profile", "That profile no longer exists.");
                return;
            }

            List<InstalledModVersions> installed = InstalledNow(out bool reliable);
            if (!reliable)
            {
                Message(screen, "Cannot import profile", "The installed mod list could not be read, so BetterMods cannot tell which mods the profile uses. Press Reload Mods and try again.");
                return;
            }

            SharedProfile shared = ProfileImportRules.FromStoredProfile(stored.Name, ProfileStore.GetDisabledMods(stored.Id), installed, stored.GameVersion);
            Continue(screen, shared, null, "The profile " + ModUpdateRules.AsciiLine(stored.Name, 60), fromStored: true);
        }

        private static void Continue(GuiScreenMods screen, SharedProfile shared, string error, string source, bool fromStored = false)
        {
            if (shared == null)
            {
                Message(screen, "Cannot import profile", source + " does not hold a usable BetterMods profile: " + (error ?? "unknown problem") + ".");
                return;
            }

            AskName(screen, shared, fromStored);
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
                // Plain text, capped at 400 by the prompt.
                string made = ProfileGameVersionRules.Label(shared.GameVersion);
                intro = "\"" + shared.Name + "\" was made for " + made + ". It will be migrated to " + running +
                        ": a NEW profile for this version is created" + (fromStored ? " and the original stays for " + made : "") +
                        ". Mods are matched to what is installed here, and releases tagged for this version are offered where needed.";
            }
            else
            {
                intro = "\"" + shared.Name + "\" lists " + Plural(shared.Mods.Count, "mod") +
                        (string.IsNullOrEmpty(shared.GameVersion) ? "" : ", exported on Vintage Story " + shared.GameVersion) +
                        (string.IsNullOrEmpty(shared.ExportedBy) ? "" : " with " + shared.ExportedBy) +
                        ". It becomes a new profile; your other profiles are not changed.";
            }

            ShowModal(screen, manager => new GuiScreenBetterModsTextPrompt(
                "Import profile",
                intro,
                "Name of the new profile",
                shared.Name,
                ProfileShareFormat.MaxNameLength,
                null,
                null,
                1,
                "Next",
                name => string.IsNullOrWhiteSpace(name) ? "Enter a name." : null,
                (confirmed, name, _) => Post(() =>
                {
                    Return(screen);
                    if (confirmed) ConfirmPlan(screen, shared, name, fromStored);
                }),
                manager,
                screen));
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
                Message(screen, "Cannot import profile", "The installed mod list could not be read, so BetterMods cannot tell what to download. Press Reload Mods and try again.");
                return;
            }

            ImportPlan plan = ProfileImportRules.Plan(installed, shared);
            string body = PlanBody(shared, name, plan, fromStored);
            string confirmLabel = plan.Downloads.Count > 0 ? "Create and download" : "Create profile";

            ShowModal(screen, manager => new GuiScreenBetterModsConfirm(
                IsMigration(shared) ? "Migrate profile" : "Import profile", body, confirmLabel, null,
                choice => Post(() =>
                {
                    Return(screen);
                    if (choice == BetterModsConfirmChoice.Confirm) Execute(screen, shared, name, plan);
                }),
                manager, screen));
        }

        private static string PlanBody(SharedProfile shared, string name, ImportPlan plan, bool fromStored)
        {
            StringBuilder body = new StringBuilder();
            bool migration = IsMigration(shared);

            if (migration)
            {
                string made = Vtml(ProfileGameVersionRules.Label(shared.GameVersion));
                string running = Vtml(ProfileGameVersionRules.Label(ModUpdateService.GameVersionChecked));
                body.Append("<strong>Made for ").Append(made).Append(" - migrating to ").Append(running).Append(".</strong> ")
                    .Append("A new profile is created for this version")
                    .Append(fromStored ? "; the original is not changed and stays available to " + made : "")
                    .Append(". Afterwards each of its mods is looked up on the Mod DB, and a release tagged for this version is offered where the one in the profile is not.\n\n");
            }

            body.Append("Create the profile <strong>").Append(Vtml(name)).Append("</strong>?");
            if (!string.IsNullOrEmpty(shared.Description)) body.Append("\n<font opacity=\"0.6\">").Append(Vtml(shared.Description)).Append("</font>");
            body.Append("\n\n");

            if (plan.Downloads.Count > 0)
            {
                body.Append("<strong>Download from the Mod DB (").Append(plan.Downloads.Count).Append("):</strong>\n");
                foreach (ImportMod mod in plan.Downloads.Take(MaxListedNames))
                {
                    body.Append("- ").Append(Vtml(mod.Label)).Append(' ').Append(Vtml(mod.Version))
                        .Append(mod.ExistingKeys.Count > 0 ? " <font opacity=\"0.6\">(another version is installed)</font>" : "").Append('\n');
                }

                AppendMore(body, plan.Downloads.Count);
                body.Append('\n');
            }

            if (plan.Installed.Count > 0)
            {
                body.Append("<strong>Already installed (").Append(plan.Installed.Count).Append("):</strong> ")
                    .Append(Vtml(NameList(plan.Installed.Select(m => m.Label)))).Append("\n\n");
            }

            if (plan.Unavailable.Count > 0)
            {
                body.Append("<strong>Not available at that version (").Append(plan.Unavailable.Count).Append("):</strong> ")
                    .Append(Vtml(NameList(plan.Unavailable.Select(m => m.Label + " " + m.Version))))
                    .Append("\n<font opacity=\"0.6\">The Mod DB cannot be asked for these versions; you will be offered the newest release instead.</font>\n\n");
            }

            if (plan.TurnedOff.Count > 0)
            {
                body.Append("<strong>Off in the new profile (").Append(plan.TurnedOff.Count).Append(")</strong> - ")
                    .Append(fromStored ? "off in the original: " : "installed here but not in the file: ")
                    .Append(Vtml(NameList(plan.TurnedOff))).Append("\n\n");
            }

            if (shared.SkippedEntries > 0)
            {
                body.Append("<font opacity=\"0.6\">").Append(Plural(shared.SkippedEntries, "entry", "entries"))
                    .Append(" of the file skipped (game mods, BetterMods, repeats or unreadable).</font>\n\n");
            }

            body.Append("<font opacity=\"0.6\">Game mods and BetterMods stay as they are. Downloads are switched on in the new profile only; " +
                        "every other profile keeps what it has. The new profile is not applied - press Apply Profile when you want to use it.</font>");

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
                string problem = ProfileStore.TakeWriteProblem();
                if (created == null)
                {
                    Report("Not imported, nothing downloaded" + (problem != null ? " - " + problem : " - the profile could not be created (see the log)"), true);
                    return;
                }

                ModsScreenProfileUi.SetViewedProfile(created.Id);
                ImportSession session = new ImportSession { ProfileId = created.Id, Name = created.Name, Plan = plan, Migrating = IsMigration(shared) };

                BetterModsModSystem.Logger?.Notification("[BetterMods] Imported profile '" + created.Name + "'" +
                    (session.Migrating ? " (migrated from " + ProfileGameVersionRules.Label(shared.GameVersion) + ")" : "") + ": " +
                    plan.Installed.Count + " installed, " + plan.Downloads.Count + " to download, " + plan.Unavailable.Count + " unavailable, " +
                    plan.TurnedOff.Count + " switched off.");

                if (plan.Downloads.Count == 0)
                {
                    FinishExact(screen, session, new List<DependencyInstallResult>(), problem);
                    return;
                }

                List<DependencyRelease> releases = plan.Downloads
                    .Select(d => new DependencyRelease { ModId = d.ModId, Version = d.Version, ExistingKeys = new List<string>(d.ExistingKeys) })
                    .ToList();

                bool started = ModUpdateService.StartDependencyInstall(releases, created.Id,
                    results => FinishExact(screen, session, results, problem), "Importing profile");

                if (!started)
                {
                    // The profile exists, so still summarise: every download as not installed, plus
                    // the unavailable ones, with the newest releases and the Install latest offer.
                    BetterModsModSystem.Logger?.Warning("[BetterMods] The downloads for imported profile '" + created.Name + "' could not start.");
                    List<DependencyInstallResult> notStarted = plan.Downloads
                        .Select(d => new DependencyInstallResult { ModId = d.ModId, Version = d.Version, Error = "the download could not start" })
                        .ToList();

                    FinishExact(screen, session, notStarted, problem ?? "its downloads could not start (see the log)");
                    return;
                }

                screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Importing a profile failed.");
                BetterModsModSystem.Logger?.Error(e);
                Report("Importing the profile failed (see the log)", true);
            }
        }

        /// <summary>A mod the import could not install, and what the mod DB has for it.</summary>
        private sealed class ImportLookup
        {
            public ImportMod Mod;
            public string Reason;

            /// <summary>
            /// Not a failure: a migrated mod that IS installed, looked up to see whether a release tagged
            /// for this game version should be offered instead (<see cref="ProfileImportRules.OffersTaggedRelease"/>).
            /// </summary>
            public bool Review;

            public bool NotOnDb;
            public string LookupError;
            public List<ModRelease> Releases;
            public LatestPick Pick;
        }

        /// <summary>
        /// After the exact releases (main thread, mod list already reloaded) - or straight after creating
        /// the profile when there was nothing to download or the downloads could not start: success goes
        /// to the status line; anything not installed is looked up on the mod DB and listed.
        /// </summary>
        private static void FinishExact(GuiScreenMods screen, ImportSession session, List<DependencyInstallResult> results, string writeProblem)
        {
            try
            {
                results ??= new List<DependencyInstallResult>();
                int downloaded = results.Count(r => r?.InstalledKey != null);

                List<ImportLookup> failures = new List<ImportLookup>();
                foreach (DependencyInstallResult result in results)
                {
                    if (result == null || result.InstalledKey != null) continue;

                    ImportMod mod = session.Plan.Downloads.FirstOrDefault(d => string.Equals(d.ModId, result.ModId, StringComparison.OrdinalIgnoreCase))
                                    ?? new ImportMod { ModId = result.ModId, Version = result.Version };
                    failures.Add(new ImportLookup { Mod = mod, Reason = result.Error ?? "unexpected error" });
                }

                foreach (ImportMod mod in session.Plan.Unavailable)
                {
                    failures.Add(new ImportLookup { Mod = mod, Reason = "the Mod DB cannot be asked for version " + mod.Version });
                }

                // A migration also asks the Mod DB about every mod it did install, to offer a release
                // tagged for this game version where the one in the profile is not.
                List<ImportLookup> reviews = session.Migrating ? MigrationReviews(session, results) : new List<ImportLookup>();

                List<string> parts = new List<string>();
                if (downloaded > 0) parts.Add(downloaded + " downloaded");
                if (session.Plan.Installed.Count > 0) parts.Add(session.Plan.Installed.Count + " already installed");
                string head = (session.Migrating ? "Migrated \"" : "Imported \"") + ModUpdateRules.AsciiLine(session.Name, 40) + "\"" +
                              (parts.Count > 0 ? " (" + string.Join(", ", parts) + ")" : "");

                if (failures.Count == 0 && reviews.Count == 0)
                {
                    ReportDone(session, head, writeProblem);
                    return;
                }

                if (writeProblem != null) head += " - " + writeProblem;

                Report(head + (failures.Count > 0 ? " - " + failures.Count + " not installed, looking for their newest releases..." : " - checking the Mod DB for releases for this game version..."),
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
                Report("Imported \"" + ModUpdateRules.AsciiLine(session?.Name, 40) + "\", but its summary failed (see the log)", true);
            }
        }

        /// <summary>
        /// The success line of an import with nothing left to offer. A migration adds how many of the
        /// new profile's mods have unmet dependencies (<see cref="DependencySummary"/>).
        /// </summary>
        private static void ReportDone(ImportSession session, string head, string writeProblem)
        {
            if (writeProblem != null)
            {
                Report(head + " - " + writeProblem, true);
                return;
            }

            string dependencies = session.Migrating ? DependencySummary(session.ProfileId) : null;
            Report(head + (dependencies != null ? " - " + dependencies : " - press Apply Profile to use it"), dependencies != null);
        }

        /// <summary>
        /// One <see cref="ImportLookup.Review"/> per mod a migration switched on - selected because it
        /// was installed, or just downloaded - except game-provided ones. Looked up after the failures,
        /// so they never push a failure past <see cref="MaxLookups"/>.
        /// </summary>
        private static List<ImportLookup> MigrationReviews(ImportSession session, List<DependencyInstallResult> results)
        {
            List<ImportLookup> reviews = new List<ImportLookup>();
            string reason = "not tagged for " + ModUpdateRules.AsciiLine(ModUpdateService.GameVersionChecked, 30);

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
                return count == 0 ? null : Plural(count, "mod") + " with unmet dependencies - see their cards (Fix dependencies)";
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not check the dependencies of a migrated profile: " + e.Message);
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
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not update the Import profile button: " + e.Message);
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
            foreach (ImportLookup lookup in failures.Skip(MaxLookups)) lookup.LookupError = "not looked up (too many mods)";

            if (modDbUrl == null || ModUpdateRules.HttpsModDbRoot(modDbUrl) == null)
            {
                foreach (ImportLookup lookup in work) lookup.LookupError = "the configured Mod DB address is not https";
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
                            else if (parsed == null) lookup.LookupError = "the Mod DB's answer could not be read";
                            else lookup.Releases = parsed;
                        }
                    }
                    catch (ModDbException e)
                    {
                        lookup.LookupError = e.Message;
                    }
                    catch (Exception e)
                    {
                        lookup.LookupError = "unexpected error (" + ModUpdateRules.AsciiLine(e.Message, 80) + ")";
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
                    Report(head + (notInstalled > 0 ? " - " + notInstalled + " not installed (see the log)" : " - its Mod DB check was not finished (see the log)"), true);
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
                    : failure.LookupError != null ? "lookup failed: " + failure.LookupError
                    : "no installable release";

                BetterModsModSystem.Logger?.Notification("[BetterMods]   " + failure.Mod.ModId + " " + failure.Mod.Version + " (" + failure.Reason + "; " + newest + ")");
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
            if (failures.Count > 0) line.Add(failures.Count + " not installed");
            if (reviews.Count > 0) line.Add(Plural(reviews.Count, "release") + " for this game version to offer");
            else if (candidates.Count > 0) line.Add(candidates.Count + " with a newer release to offer");
            if (dependencies != null) line.Add(dependencies);
            Report(head + " - " + string.Join(", ", line), true);

            if (screen == null || !screen.IsOpened) return;

            string running = ModUpdateRules.AsciiLine(ModUpdateService.GameVersionChecked, 30);
            StringBuilder body = new StringBuilder();

            if (failures.Count > 0)
            {
                body.Append("Created <strong>").Append(Vtml(session.Name)).Append("</strong>, but these mods could not be installed at the version in the ")
                    .Append(session.Migrating ? "profile" : "file").Append(":\n\n");
            }
            else
            {
                body.Append("Created <strong>").Append(Vtml(session.Name)).Append("</strong>.\n\n");
            }

            foreach (ImportLookup failure in failures)
            {
                ImportMod mod = failure.Mod;
                body.Append("- ");
                if (failure.Releases != null) body.Append("<a href=\"").Append(ModPageHref).Append(Vtml(mod.ModId)).Append("\">").Append(Vtml(mod.Label)).Append("</a>");
                else body.Append(Vtml(mod.Label));

                body.Append(' ').Append(Vtml(mod.Version)).Append(" <font opacity=\"0.6\">(").Append(Vtml(ModUpdateRules.AsciiLine(failure.Reason, 120))).Append(")</font>\n   ");

                if (failure.Pick != null)
                {
                    body.Append("Newest: <strong>").Append(Vtml(failure.Pick.Release.Version)).Append("</strong>");
                    if (!failure.Pick.TaggedForRunning) body.Append(" <font opacity=\"0.6\">(not tagged for ").Append(Vtml(running)).Append(")</font>");
                }
                else if (failure.NotOnDb)
                {
                    body.Append("Not on the Mod DB.");
                }
                else if (failure.LookupError != null)
                {
                    body.Append("Mod DB lookup failed: ").Append(Vtml(ModUpdateRules.AsciiLine(failure.LookupError, 120)));
                }
                else
                {
                    body.Append("No release on the Mod DB can be installed.");
                }

                body.Append('\n');
            }

            if (reviews.Count > 0)
            {
                body.Append(failures.Count > 0 ? "\n" : "")
                    .Append("<strong>Not tagged for ").Append(Vtml(running)).Append(" (").Append(reviews.Count).Append("):</strong>\n");

                foreach (ImportLookup review in reviews)
                {
                    ImportMod mod = review.Mod;
                    body.Append("- <a href=\"").Append(ModPageHref).Append(Vtml(mod.ModId)).Append("\">").Append(Vtml(mod.Label)).Append("</a> ")
                        .Append(Vtml(mod.Version)).Append(" <font opacity=\"0.6\">to</font> <strong>").Append(Vtml(review.Pick.Release.Version)).Append("</strong>\n");
                }
            }

            if (dependencies != null)
            {
                body.Append("\n<font opacity=\"0.6\">").Append(Vtml(dependencies)).Append(".</font>\n");
            }

            if (candidates.Count > 0)
            {
                body.Append("\n<font opacity=\"0.6\">Install latest puts the release shown above into <strong>")
                    .Append(Vtml(session.Name)).Append("</strong> for each mod that has one; other profiles keep their versions. A release not tagged for your game version may not work.</font>");
            }

            ShowModal(screen, manager => new GuiScreenBetterModsConfirm(
                failures.Count > 0 ? "Some mods were not installed" : "Releases for " + running, body.ToString(), "Install latest", null,
                choice => Post(() =>
                {
                    Return(screen);
                    if (choice == BetterModsConfirmChoice.Confirm) InstallLatest(screen, session, candidates);
                }),
                manager, screen,
                cancelLabel: "Close",
                onlyCancel: candidates.Count == 0,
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
                    Report("Not installing - the imported profile no longer exists", true);
                    return;
                }

                List<InstalledModVersions> installedList = InstalledNow(out bool reliable);
                if (!reliable)
                {
                    Report("Not installing - the installed mod list could not be read; press Reload Mods and try again", true);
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

                string problem = ProfileStore.TakeWriteProblem();
                string name = "\"" + ModUpdateRules.AsciiLine(session.Name, 40) + "\"";

                if (downloads.Count == 0)
                {
                    Report(problem ?? "Selected the newest installed releases in " + name, problem != null);
                    return;
                }

                bool started = ModUpdateService.StartDependencyInstall(downloads, session.ProfileId, results =>
                {
                    int ok = results?.Count(r => r.InstalledKey != null) ?? 0;
                    DependencyInstallResult first = results?.FirstOrDefault(r => r.InstalledKey == null);
                    Report("Installed " + ok + " of " + downloads.Count + " newest releases into " + name +
                           (first != null ? " - " + first.ModId + ": " + first.Error : ""), first != null);
                }, "Installing newest releases");

                if (!started) Report("Could not start installing the newest releases - see the log", true);
                else screen?.ElementComposer?.Api?.Gui.PlaySound("menubutton");
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Installing the newest releases for an imported profile failed.");
                BetterModsModSystem.Logger?.Error(e);
                Report("Installing the newest releases failed (see the log)", true);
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
                manager, screen, cancelLabel: "OK", onlyCancel: true));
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
            string list = string.Join(", ", all.Take(MaxListedNames).Select(n => ModUpdateRules.AsciiLine(n, 60)));
            return all.Count > MaxListedNames ? list + " and " + (all.Count - MaxListedNames) + " more" : list;
        }

        private static void AppendMore(StringBuilder body, int count)
        {
            if (count > MaxListedNames) body.Append("<font opacity=\"0.6\">... and ").Append(count - MaxListedNames).Append(" more</font>\n");
        }

        private static string Plural(int count, string noun, string plural = null)
        {
            return count + " " + (count == 1 ? noun : plural ?? noun + "s");
        }

        private static string Vtml(string text)
        {
            // VTML text decodes only &lt; &gt; &nbsp; (NOTES, "VTML layout details").
            return ModUpdateRules.AsciiLine(text, 400).Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
