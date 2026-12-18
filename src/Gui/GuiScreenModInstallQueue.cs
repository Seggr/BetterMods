using System;
using System.Collections.Generic;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Updates;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// The main-menu install queue panel (<see cref="ModInstallQueue"/>): every queued mod as a card in
    /// BetterMods' own style (<see cref="GuiElementQueueCard"/> - logo, name, version, state line, a
    /// checkbox), then what the last run installed or skipped, a short muted explanation, the progress or
    /// outcome line, and Back / Clear / Install selected. Opened over the mods screen - by its "Install N
    /// queued" header button, or by a 1-click install from the mod DB website - and back to it with Back /
    /// Escape, or by itself once an "Install selected" run leaves nothing on it (the mods screen then
    /// reloads its list; see <see cref="ModInstallQueueRules.ClosePanelAfterRun"/>).
    /// <para>
    /// Same shape and layout rules as <see cref="GuiScreenBetterModsConfirm"/> (framebuffer-sized,
    /// scrolling body, sidebar hidden, centred on the window, the screen underneath kept). Unlike a
    /// question it stays up while the queue installs: it recomposes itself on the next frame whenever
    /// the queue (a tick included), the installer's progress or a looked-up mod detail changes, keeping
    /// the scroll position. A checkbox only changes the queue; the recompose that shows it happens in the
    /// render pass, never inside the composer's mouse walk. Logos need no recompose: the cards render
    /// them live.
    /// </para>
    /// <para>Our own wording is ASCII (Cairo's toy font API does no glyph fallback); text from outside goes through <c>ModUpdateRules.DisplayLine</c>.</para>
    /// </summary>
    public class GuiScreenModInstallQueue : GuiScreen
    {
        private const string BackButtonKey = "bettermods-queue-back";
        private const string ClearButtonKey = "bettermods-queue-clear";
        private const string InstallButtonKey = "bettermods-queue-install";
        private const string CardKeyPrefix = "bettermods-queue-card-";
        private const string EmptyKey = "bettermods-queue-empty";
        private const string NoteKey = "bettermods-queue-note";
        private const string StatusKey = "bettermods-queue-status";
        private const string ScrollbarKey = "scrollbar";

        private const double TitleHeight = 34.0;
        private const double TitleGap = 10.0;
        private const double InsetPad = 3.0;
        private const double CardGap = 4.0;
        private const double CardBlock = GuiElementQueueCard.UnscaledHeight + CardGap;
        private const double EmptyListHeight = 60.0;
        private const double NoteGap = 8.0;
        private const double StatusGap = 6.0;
        private const double StatusHeight = 20.0;
        private const double ButtonGap = 10.0;
        private const double ButtonRowHeight = 40.0;
        private const double ScrollbarGutter = 40.0;
        private const double PreferredDialogWidth = 640.0;
        private const double MinDialogWidth = 300.0 + ScrollbarGutter;
        private const double ButtonPadX = 10.0;
        private const double ButtonSpacing = 12.0;

        /// <summary>The panel last opened, for the confirmations the dependency fixer may ask while it is up.</summary>
        internal static GuiScreenModInstallQueue Current { get; private set; }

        private readonly Func<DependencyFixSurface> surfaceFactory;
        private readonly Func<string> profileId;

        private ElementBounds clipBounds;
        private ElementBounds listBounds;
        private double listTop;

        private int composedQueueStamp = -1;
        private int composedDetailStamp = -1;
        private bool composedInstalling;
        private int composedInstallFinished = -1;

        /// <summary><see cref="ModInstallQueue.RunsFinished"/> as this panel last saw it: only a run that ends while it is up closes it.</summary>
        private int seenRunsFinished;

        public override bool ShouldDisposePreviousScreen => false;

        /// <param name="surfaceFactory">What the mods screen lends "Install selected" (groups, mirroring, confirmations, status line).</param>
        /// <param name="profileId">The profile on view on the mods screen, read at click time.</param>
        public GuiScreenModInstallQueue(ScreenManager screenManager, GuiScreen parentScreen, Func<DependencyFixSurface> surfaceFactory, Func<string> profileId)
            : base(screenManager, parentScreen)
        {
            this.surfaceFactory = surfaceFactory;
            this.profileId = profileId;
            seenRunsFinished = ModInstallQueue.RunsFinished;

            // A panel over the mods screen; like the confirmations, the sidebar cannot navigate away under it.
            ShowMainMenu = false;
            Current = this;

            Compose();
        }

        public override void OnScreenLoaded()
        {
            base.OnScreenLoaded();
            Current = this;
            Compose();
        }

        public override void OnWindowResized(int width, int height)
        {
            Compose();
        }

        public override void RenderToDefaultFramebuffer(float dt)
        {
            CloseIfRunEnded();
            if (IsStale()) Compose();
            base.RenderToDefaultFramebuffer(dt);
        }

        /// <summary>
        /// An "Install selected" run ended while this panel was up. When it left nothing on the panel
        /// (<see cref="ModInstallQueueRules.ClosePanelAfterRun"/>) the panel goes back to the mods screen,
        /// which reloads its list and shows the run's summary on its status line; after a failure it stays,
        /// with the red reasons and the Installed/Skipped cards. A run ends only after every question the
        /// dependency fixer asked has been answered and the fix is done, so this never cuts one short. The
        /// restart check the run's end queued (<c>RestartGate.CheckSoon</c>) is asked again by the mods
        /// screen as it opens.
        /// </summary>
        private void CloseIfRunEnded()
        {
            // Not while another screen is on top (one that draws this panel underneath it): the run's end
            // is noticed once the panel is current again.
            if (!IsOpened) return;

            int finished = ModInstallQueue.RunsFinished;
            if (finished == seenRunsFinished) return;

            seenRunsFinished = finished;
            if (ModInstallQueue.IsRunning || !ModInstallQueue.LastRunClosesPanel) return;

            GoBack(reloadMods: true);
        }

        /// <summary>Escape is Back.</summary>
        public override bool OnBackPressed()
        {
            GoBack();
            return true;
        }

        public override void Dispose()
        {
            if (ReferenceEquals(Current, this)) Current = null;
            base.Dispose();
        }

        // ---------------------------------------------------------------- compose

        private bool IsStale()
        {
            return composedQueueStamp != ModInstallQueue.Stamp
                   || composedDetailStamp != ModDetailCatalog.Stamp
                   || composedInstalling != ModUpdateService.IsInstalling
                   || composedInstallFinished != ModUpdateService.InstallFinished;
        }

        /// <summary>(Re)builds the composer from the queue as it is now. Never throws; a failure leaves the last composer up.</summary>
        private void Compose()
        {
            try
            {
                LearnDetails();

                composedQueueStamp = ModInstallQueue.Stamp;
                composedDetailStamp = ModDetailCatalog.Stamp;
                composedInstalling = ModUpdateService.IsInstalling;
                composedInstallFinished = ModUpdateService.InstallFinished;

                float scroll = ModListScroll.Capture(ElementComposer, ScrollbarKey);

                int windowWidth = ScreenManager.GamePlatform.FramebufferSize.Width;
                int windowHeight = ScreenManager.GamePlatform.FramebufferSize.Height;

                double guiScale = RuntimeEnv.GUIScale;
                if (!(guiScale > 0.01)) guiScale = 1.0;

                bool running = ModInstallQueue.IsRunning;
                bool busy = running || ModUpdateService.IsInstalling || DependencyFixService.IsRunning;
                IReadOnlyList<QueueEntry> items = ModInstallQueue.Items;
                IReadOnlyList<QueueEntry> done = ModInstallQueue.Finished;
                int count = items.Count;
                int selected = ModInstallQueue.SelectedCount;
                string installLabel = ModInstallQueueRules.InstallButtonLabel(selected);

                double maxDialogWidth = windowWidth / guiScale - 2.0 * GuiStyle.ElementToDialogPadding - 2.0 * MenuLayout.UnscaledWindowMargin;
                string backLabel = Tr.T("Back");
                string clearLabel = Tr.T("Clear"); // tr: button; empties the list of queued installs
                double rowWidth = ButtonWidth(backLabel) + ButtonSpacing + ButtonWidth(clearLabel) + ButtonSpacing + ButtonWidth(installLabel);
                double dialogWidth = Math.Max(MinDialogWidth, Math.Min(Math.Max(PreferredDialogWidth, rowWidth), maxDialogWidth));
                double bodyWidth = Math.Max(200.0, dialogWidth - ScrollbarGutter);

                // The explanation under the list: plain static text, so the height measured here is the
                // height drawn (both wrap through TextDrawUtil).
                string note = NoteText();
                CairoFont noteFont = MutedFont(0.6);
                double noteHeight = Math.Ceiling(ScreenManager.api.Gui.Text.GetMultilineTextHeight(noteFont, note, GuiElement.scaled(bodyWidth)) / guiScale) + 2.0;

                int cardCount = CountCards(items) + CountCards(done);
                double listContentHeight = cardCount == 0 ? EmptyListHeight : cardCount * CardBlock - CardGap;

                double fixedParts = TitleHeight + TitleGap + 2.0 * InsetPad + NoteGap + noteHeight + StatusGap + StatusHeight + ButtonGap + ButtonRowHeight;
                double maxContentHeight = Math.Max(300.0, windowHeight) / guiScale - 120.0;
                double maxListHeight = Math.Max(GuiElementQueueCard.UnscaledHeight, maxContentHeight - fixedParts);
                double listHeight = Math.Max(Math.Min(GuiElementQueueCard.UnscaledHeight, listContentHeight), Math.Min(listContentHeight, maxListHeight));

                ElementBounds titleBounds = ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, 0.0, bodyWidth, TitleHeight);

                // The credits-screen idiom (see GuiScreenBetterModsConfirm): the clip is a sibling copy taken
                // at the visible height, then the list grows to its content height; the scrollbar moves it.
                listBounds = ElementBounds.Fixed(0.0, 0.0, bodyWidth, listHeight);
                ElementBounds insetBounds = listBounds.ForkBoundingParent(InsetPad, InsetPad, InsetPad, InsetPad).FixedUnder(titleBounds, TitleGap);
                clipBounds = listBounds.CopyOffsetedSibling();
                listTop = listBounds.fixedY;
                listBounds.fixedHeight = Math.Max(listHeight, listContentHeight);

                ElementBounds noteBounds = ElementBounds.Fixed(0.0, 0.0, bodyWidth, noteHeight).FixedUnder(insetBounds, NoteGap);
                ElementBounds statusBounds = ElementBounds.Fixed(0.0, 0.0, bodyWidth, StatusHeight).FixedUnder(noteBounds, StatusGap);

                ElementBounds buttonBounds = ElementBounds.Fixed(0.0, 0.0, 0.0, 0.0)
                    .WithFixedPadding(ButtonPadX, 2.0)
                    .FixedUnder(statusBounds, ButtonGap);

                double contentHeight = TitleHeight + TitleGap + insetBounds.fixedHeight + NoteGap + noteHeight + StatusGap + StatusHeight + ButtonGap + ButtonRowHeight;

                string status = StatusText(running, count, selected, out bool statusIsError);
                CairoFont statusFont = statusIsError ? CairoFont.WhiteDetailText().WithColor(GuiStyle.ErrorTextColor) : CairoFont.WhiteDetailText();
                string statusLine = ModCellLayout.Elide(ModUpdateRules.DisplayLine(status ?? "", 200), statusFont, GuiElement.scaled(bodyWidth));

                double installWidth = ButtonWidth(installLabel);

                GuiComposer composer = dialogBase("mainmenu-bettermods-installqueue", dialogWidth, contentHeight)
                    .AddStaticText(ModUpdateRules.DisplayLine(Tr.T("Mod install queue ({0})", count), 60), CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold), titleBounds)
                    .AddInset(insetBounds)
                    .AddVerticalScrollbar(OnNewScrollbarValue, ElementStdBounds.VerticalScrollbar(insetBounds), ScrollbarKey)
                    .BeginClip(clipBounds)
                    .BeginChildElements(listBounds);

                if (cardCount == 0)
                {
                    composer.AddStaticText(
                        Tr.T("The queue is empty. Use the 1-click install button on a mod's page on the mod DB website, or queue a release from the in-game mod browser."),
                        MutedFont(0.6), ElementBounds.Fixed(8.0, 8.0, Math.Max(50.0, bodyWidth - 16.0), EmptyListHeight - 16.0), EmptyKey);
                }
                else
                {
                    AddCards(composer, items, done, bodyWidth);
                }

                composer.EndChildElements()
                    .EndClip()
                    .AddStaticText(note, noteFont, noteBounds, NoteKey)
                    .AddStaticText(statusLine, statusFont, statusBounds, StatusKey)
                    .AddButton(backLabel, OnBack, buttonBounds, EnumButtonStyle.Normal, BackButtonKey)
                    .AddButton(installLabel, OnInstallSelected,
                        buttonBounds.FlatCopy().WithAlignment(EnumDialogArea.RightFixed), EnumButtonStyle.Normal, InstallButtonKey)
                    .AddButton(clearLabel, OnClear,
                        buttonBounds.FlatCopy().WithAlignment(EnumDialogArea.RightFixed).WithFixedAlignmentOffset(-(installWidth + ButtonSpacing), 0.0),
                        EnumButtonStyle.Normal, ClearButtonKey);

                composer.OnComposed += () => MenuLayout.Centre(this, composer);

                // Creating a composer under the same name disposes the previous one (GuiComposerManager.Create).
                ElementComposer = composer.EndChildElements().Compose();

                if (ElementComposer.GetButton(InstallButtonKey) is GuiElementTextButton install) install.Enabled = !busy && selected > 0;
                if (ElementComposer.GetButton(ClearButtonKey) is GuiElementTextButton clear) clear.Enabled = !running && (count > 0 || done.Count > 0);

                clipBounds.CalcWorldBounds();
                ElementComposer.GetScrollbar(ScrollbarKey)?.SetHeights((float)clipBounds.fixedHeight, (float)listBounds.fixedHeight);
                ModListScroll.Restore(ElementComposer, ScrollbarKey, clipBounds, listBounds, scroll);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not show the install queue.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>One card per queued entry (with a checkbox), then one per finished entry (without), top to bottom.</summary>
        private void AddCards(GuiComposer composer, IReadOnlyList<QueueEntry> items, IReadOnlyList<QueueEntry> done, double width)
        {
            string gameVersion = ModUpdateService.GameVersionChecked;
            double y = 0.0;
            int index = 0;

            foreach (QueueEntry entry in items)
            {
                if (entry == null) continue;
                AddCard(composer, entry, gameVersion, width, y, index++, true);
                y += CardBlock;
            }

            foreach (QueueEntry entry in done)
            {
                if (entry == null) continue;
                AddCard(composer, entry, gameVersion, width, y, index++, false);
                y += CardBlock;
            }
        }

        private void AddCard(GuiComposer composer, QueueEntry entry, string gameVersion, double width, double y, int index, bool queued)
        {
            try
            {
                string status = ModInstallQueueRules.CardStatus(entry, out bool isError);
                bool dimmed = queued && !entry.Selected;

                QueueEntry captured = entry;
                // Inside the list's clip: through ClippedList's clip-aware gate, like every row in a clip.
                ClippedList.AddInteractive(composer,
                    new GuiElementQueueCard(composer.Api, ElementBounds.Fixed(0.0, y, width, GuiElementQueueCard.UnscaledHeight),
                        entry.ModId, entry.LogoUrl, ModInstallQueueRules.DisplayName(entry), ModInstallQueueRules.CardSubline(entry, gameVersion),
                        status, isError, queued, entry.Selected, dimmed,
                        () => !ModInstallQueue.IsRunning,
                        () => ModInstallQueue.SetSelected(captured, !captured.Selected)),
                    CardKeyPrefix + index);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not add an install queue card for {0}: {1}", entry?.ModId, e.Message);
            }
        }

        private static int CountCards(IReadOnlyList<QueueEntry> entries)
        {
            int count = 0;
            if (entries == null) return count;

            foreach (QueueEntry entry in entries)
            {
                if (entry != null) count++;
            }

            return count;
        }

        /// <summary>
        /// Fills in what a bare-id entry lacks from the mod DB detail (a 1-click link carries neither name
        /// nor logo), asking for the detail when it is not cached yet. Each learned value bumps the queue
        /// stamp, so the next frame shows it.
        /// </summary>
        private static void LearnDetails()
        {
            LearnDetails(ModInstallQueue.Items);
            LearnDetails(ModInstallQueue.Finished);
        }

        private static void LearnDetails(IReadOnlyList<QueueEntry> entries)
        {
            foreach (QueueEntry entry in entries)
            {
                if (entry == null) continue;

                bool needsName = string.IsNullOrWhiteSpace(entry.Name);
                bool needsLogo = string.IsNullOrWhiteSpace(entry.LogoUrl);
                if (!needsName && !needsLogo) continue;

                ModDetail detail = ModDetailCatalog.DetailOf(entry.ModId);
                if (detail == null)
                {
                    ModDetailCatalog.Request(entry.ModId);
                    continue;
                }

                if (needsName && !string.IsNullOrWhiteSpace(detail.Name)) ModInstallQueue.LearnName(entry, ModUpdateRules.DisplayLine(detail.Name, 60));
                if (needsLogo) ModInstallQueue.LearnLogo(entry, detail.LogoUrl);
            }
        }

        private string NoteText()
        {
            string profileName = ModUpdateRules.DisplayLine(ProfileStore.FindProfile(SafeProfileId())?.Name ?? "", 40);
            string what = profileName.Length > 0
                // tr: "Install selected" is the button; {0} is the profile's name
                ? Tr.T("Install selected downloads each ticked mod into the profile you are viewing ({0}) and switches it on there; every other profile keeps what it has.", profileName)
                // tr: "Install selected" is the button
                : Tr.T("Install selected downloads each ticked mod into the profile you are viewing and switches it on there; every other profile keeps what it has.");
            return what + " " +
                   Tr.T("Missing dependencies are added afterwards, and a mod already installed at that version is skipped.") + " " +
                   Tr.T("Unticked mods leave the queue when you install.");
        }

        private static CairoFont MutedFont(double alpha)
        {
            return CairoFont.WhiteDetailText().WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, alpha));
        }

        private static string StatusText(bool running, int count, int selected, out bool isError)
        {
            if (ModUpdateService.IsInstalling)
            {
                isError = false;
                return ModUpdateService.InstallLabel + " (" + ModUpdateService.InstallFinished + "/" + ModUpdateService.InstallTotal + ")...";
            }

            if (!running && count > 0 && selected == 0)
            {
                isError = false;
                return Tr.T("Nothing is ticked - tick the mods to install.");
            }

            isError = ModInstallQueue.StatusIsError;
            return ModInstallQueue.StatusLine;
        }

        private string SafeProfileId()
        {
            try
            {
                return profileId?.Invoke();
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// A button's outer width, unscaled, the way <c>GuiElementTextButton</c> sizes itself
        /// (<c>CairoFont.AutoBoxSize</c>: ink width / GUIScale + 1) plus its padding on both sides.
        /// </summary>
        private static double ButtonWidth(string text)
        {
            try
            {
                double scale = RuntimeEnv.GUIScale;
                if (!(scale > 0.01)) scale = 1.0;

                return CairoFont.ButtonText().GetTextExtents(text ?? "").Width / scale + 1.0 + 2.0 * ButtonPadX;
            }
            catch (Exception)
            {
                return 10.0 * (text?.Length ?? 0) + 2.0 * ButtonPadX;
            }
        }

        // ---------------------------------------------------------------- input

        /// <summary>Moves the card list under the clip; the cards render at their live bounds, so nothing is recomposed.</summary>
        private void OnNewScrollbarValue(float value)
        {
            try
            {
                if (listBounds == null) return;

                listBounds.fixedY = listTop - value;
                listBounds.CalcWorldBounds();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not scroll the install queue: {0}", e.Message);
            }
        }

        private bool OnBack()
        {
            GoBack();
            return true;
        }

        private bool OnClear()
        {
            ModInstallQueue.Clear();
            return true;
        }

        private bool OnInstallSelected()
        {
            try
            {
                DependencyFixSurface surface = surfaceFactory?.Invoke();
                if (surface != null && ModInstallQueue.InstallSelected(SafeProfileId(), surface))
                {
                    ScreenManager.api?.Gui.PlaySound("menubutton");
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] The install queue's Install selected failed.");
                BetterModsModSystem.Logger?.Error(e);
            }

            return true;
        }

        /// <summary>Back to the mods screen (or whatever opened the panel), on the next frame - a button handler runs inside the composer walk.</summary>
        /// <param name="reloadMods">
        /// Re-reads the game's mod list first - the rescan <c>ModsScreenProfileUi.Rebuild</c> does - so the mods screen
        /// is built once, already listing what the run installed.
        /// </param>
        private void GoBack(bool reloadMods = false)
        {
            GuiScreen back = ParentScreen;
            ScreenManager manager = ScreenManager;

            Vintagestory.Client.ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    if (!IsOpened) return;

                    if (reloadMods) manager.loadMods();
                    if (back is Vintagestory.Client.GuiScreenMods) ModsScreenProfileUi.SuppressNextViewReset();
                    if (back != null) manager.LoadScreen(back);
                    else manager.LoadAndCacheScreen(typeof(Vintagestory.Client.GuiScreenMods));
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not leave the install queue.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }
    }
}
