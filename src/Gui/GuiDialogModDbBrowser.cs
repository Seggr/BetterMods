using System;
using System.Collections.Generic;
using BetterMods.Localization;
using BetterMods.Updates;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Client.NoObf;

namespace BetterMods.Gui
{
    /// <summary>
    /// The in-game mod DB browser: list the mods on <c>mods.vintagestory.at</c>, read a mod's
    /// description and its comments, open its page, and queue an install for the main menu. Opened from
    /// a button on <see cref="GuiDialogModProfiles"/>.
    /// <para>
    /// The in-game counterpart of <see cref="GuiScreenModDbBrowser"/>, the same way
    /// <see cref="GuiDialogModProfiles"/> is the in-game counterpart of <see cref="ModsScreenProfileUi"/>:
    /// it shares the element keys and the pure text/format builders in <see cref="ModDbBrowserUi"/> and
    /// all the browse logic in <see cref="ModBrowseRules"/> and the catalogs, and composes its own layout
    /// with the in-game chrome (a <see cref="GuiDialog"/> composer, <see cref="GuiDialogOpenModPage"/>
    /// for untrusted links, <see cref="GuiDialogConfirm"/> for the queue question).
    /// </para>
    /// <para>
    /// Install differs from the menu: <see cref="ModUpdateService.StartDependencyInstall"/> refuses
    /// while a world is open (the menu's mod list cannot be refreshed there, and a loaded assembly
    /// cannot be version-swapped until a restart), so the in-game Install button QUEUES the request
    /// (<see cref="ModInstallQueue"/>); the main-menu mods screen then offers to run the queue. Browsing,
    /// reading descriptions and reading comments are fully available in-world. Never crashes the game:
    /// every handler is wrapped and degrades. ASCII only - Cairo's toy font API does no glyph fallback.
    /// </para>
    /// </summary>
    public class GuiDialogModDbBrowser : GuiDialog
    {
        private enum View { List, Detail }

        private const string ComposerName = "bettermods-moddbbrowser-ingame";

        // Title-bar clearance: the first content row sits this far below the top of the background, the
        // same offset GuiDialogModProfiles uses.
        private const double TopPad = 30.0;
        private const double TitleHeight = 30.0;
        private const double ControlsOff = 36.0;
        private const double FooterHeight = 30.0;
        private const double DetailHeaderOff = 36.0;
        private const double DetailBodyOff = 58.0;

        private View view = View.List;

        private string search = "";
        private int sortIndex = ModDbBrowserUi.DefaultSortIndex;
        private int page;
        private int listPageSize = 10;
        private bool focusSearchOnce;
        private bool suppressSearchEvent;

        // Structured filter state (iteration 2); see GuiScreenModDbBrowser for the shared meaning.
        private string sideFilter;
        private string typeFilter;
        private readonly HashSet<string> selectedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private ModBrowseRules.ModInstalledFilter installedMode = ModBrowseRules.ModInstalledFilter.All;
        private bool compatOn;
        private int compatStamp = -1;

        // Exact-author narrowing (iteration 4): set when the author name is clicked in the detail view.
        private string authorFilter;

        private ModListItem detailItem;
        private string status;

        // The description's section headers and their measured Y offsets, for the left-hand TOC nav.
        private List<ModBrowseRules.DescriptionHeader> detailHeaders = new List<ModBrowseRules.DescriptionHeader>();
        private Dictionary<int, double> headerOffsets = new Dictionary<int, double>();
        private double descVisibleHeight;

        // The version chosen in the install-version dropdown (iteration 3), by version string.
        private string selectedVersion;

        // Comments card state: expanded by default (iteration 3 gave it its own column), per-comment
        // expansion tracked by id; both reset when a different mod is opened. See GuiScreenModDbBrowser.
        private bool commentsExpanded = true;
        private readonly HashSet<int> expandedCommentIds = new HashSet<int>();

        private int listStamp = -1;
        private int detailStamp = -1;
        private int commentsStamp = -1;
        private int commentAuthorStamp = -1;
        private int logoStamp = -1;
        private int imageStamp = -1;
        private bool recomposeQueued;

        private HashSet<string> installedIds;
        private HashSet<string> hasUpdateIds;

        private readonly ModDbBrowserLayout.SearchDebounce searchDebounce = new ModDbBrowserLayout.SearchDebounce(150);

        private readonly List<ModDbBrowserLayout.PendingScrollbar> pendingScrollbars =
            new List<ModDbBrowserLayout.PendingScrollbar>();

        public GuiDialogModDbBrowser(ICoreClientAPI capi)
            : base(capi)
        {
        }

        public override string ToggleKeyCombinationCode => null;

        public override bool PrefersUngrabbedMouse => true;

        /// <summary>
        /// Above the Mod Profiles dialog (0.25) it is opened over, below the confirmations
        /// (<see cref="GuiDialogOpenModPage"/> / <see cref="GuiDialogConfirm"/> at 2.0) it in turn opens.
        /// </summary>
        public override double DrawOrder => 0.3;

        public override void OnGuiOpened()
        {
            try
            {
                view = View.List;
                detailItem = null;
                status = null;
                search = "";
                sortIndex = ModDbBrowserUi.DefaultSortIndex;
                page = 0;
                sideFilter = null;
                typeFilter = null;
                authorFilter = null;
                selectedTags.Clear();
                installedMode = ModBrowseRules.ModInstalledFilter.All;
                compatOn = false;
                commentsExpanded = true;
                expandedCommentIds.Clear();
                selectedVersion = null;
                installedIds = null;
                hasUpdateIds = null;

                capi.Gui.SetDialogPosition(ComposerName, null);

                ModDbListCatalog.Request();
                // The "Has update only" filter joins against the update check; make sure it has run.
                ModUpdateService.EnsureChecked();
                Compose();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not open the in-game mod DB browser.");
                BetterModsModSystem.Logger?.Error(e);
            }

            base.OnGuiOpened();
        }

        public override void OnGuiClosed()
        {
            // Genuine close of the browser: drop the logo textures. (The dialog opens child confirm
            // dialogs over itself rather than closing, so this fires only on a real close.)
            try
            {
                searchDebounce.Cancel();
                ModLogoCatalog.Clear();
                ModImageCatalog.Clear();
                ModCommentAuthorCatalog.Clear();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not clean up the in-game mod DB browser: {0}", e.Message);
            }

            base.OnGuiClosed();
        }

        public override void OnRenderGUI(float deltaTime)
        {
            try
            {
                // A debounced search fires here, when the typing has paused, so the list recomposes once.
                if (searchDebounce.TryFire(out string applied) && applied != search)
                {
                    search = applied;
                    page = 0;
                    focusSearchOnce = true;
                    RecomposeDeferred();
                }

                int ls = ModDbListCatalog.Stamp;
                int ds = ModDetailCatalog.Stamp;
                int cs = ModCommentsCatalog.Stamp;
                int cas = ModCommentAuthorCatalog.Stamp;

                // Logos render live from the rows, so only list view needs a recompose on a logo arrival
                // (cheap, paged, no scroll to lose); detail view must not, or it would reset a scrolled panel.
                int gs = ModLogoCatalog.Stamp;
                bool logoChanged = gs != logoStamp && view == View.List;
                logoStamp = gs;

                // Inline images draw live each frame; a recompose only settles their reserved boxes from
                // the placeholder size to the real aspect. Only detail view holds them. See the screen
                // surface for the scroll-reset note.
                int ims = ModImageCatalog.Stamp;
                bool imageChanged = ims != imageStamp && view == View.Detail;
                imageStamp = ims;

                int ps = ModDbCompatCatalog.Stamp;
                bool compatChanged = ps != compatStamp;
                compatStamp = ps;

                // If the compatible-only list could not be built, drop back to the full list and say so.
                if (compatOn && ModDbCompatCatalog.Unavailable)
                {
                    compatOn = false;
                    status = Tr.T("Compatible-only is unavailable (could not read the game version list).");
                    RecomposeDeferred();
                }

                if (!recomposeQueued && (logoChanged || imageChanged || compatChanged || ls != listStamp || ds != detailStamp || cs != commentsStamp || cas != commentAuthorStamp))
                {
                    listStamp = ls;
                    detailStamp = ds;
                    commentsStamp = cs;
                    commentAuthorStamp = cas;
                    RecomposeDeferred();
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not refresh the in-game mod DB browser: {0}", e.Message);
            }

            base.OnRenderGUI(deltaTime);
        }

        /// <summary>
        /// Recomposes on the next frame rather than inline: a render-time or mouse-handler recompose
        /// would dispose the composer underneath the walk that is iterating it. Coalesced so a burst of
        /// stamp changes costs one recompose.
        /// </summary>
        private void RecomposeDeferred()
        {
            if (recomposeQueued) return;
            recomposeQueued = true;
            capi.Event.EnqueueMainThreadTask(() =>
            {
                recomposeQueued = false;
                if (IsOpened()) Compose();
            }, "bettermods-moddbbrowser-recompose");
        }

        // ---------------------------------------------------------------- navigation

        private void GoToList()
        {
            view = View.List;
            detailItem = null;
            status = null;
            RecomposeDeferred();
        }

        /// <summary>
        /// Filters the list to exactly <paramref name="author"/> and shows the list view - the shared path
        /// behind both the detail header's author link and a list row's clickable author name. A blank
        /// author clears the author filter. Resets to the first page. Never throws.
        /// </summary>
        private void ApplyAuthorFilter(string author)
        {
            authorFilter = string.IsNullOrWhiteSpace(author) ? null : author;
            page = 0;
            GoToList();
        }

        private void OpenDetail(ModListItem item)
        {
            if (item == null) return;
            detailItem = item;
            view = View.Detail;
            status = null;
            selectedVersion = null;

            // A different mod: the comments card starts expanded (its own column) and no comment preview
            // is individually expanded.
            commentsExpanded = true;
            expandedCommentIds.Clear();

            string modId = item.PrimaryModId;
            if (!string.IsNullOrEmpty(modId)) ModDetailCatalog.Request(modId);

            // The in-game comments were removed in iteration 4; the mod page's comments are reached via
            // the "Engage In Mod Drama" link instead, so nothing fetches the comment list any more.

            RecomposeDeferred();
        }

        // ---------------------------------------------------------------- compose

        private void Compose()
        {
            try
            {
                pendingScrollbars.Clear();

                double guiScale = RuntimeEnv.GUIScale;
                if (!(guiScale > 0.01)) guiScale = 1.0;

                // ~70% of the screen, within sane bounds and never wider/taller than the frame leaves.
                double availW = (double)capi.Render.FrameWidth / guiScale - 2.0 * GuiStyle.ElementToDialogPadding - 40.0;
                double width = Math.Max(560.0, Math.Min(0.70 * capi.Render.FrameWidth / guiScale, availW));
                double availH = (double)capi.Render.FrameHeight / guiScale - 120.0;
                double regionH = Math.Max(360.0, Math.Min(0.72 * capi.Render.FrameHeight / guiScale, availH));

                ElementBounds bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
                bgBounds.BothSizing = ElementSizing.FitToChildren;

                SingleComposer?.Dispose();
                GuiComposer composer = capi.Gui.CreateCompo(ComposerName, ElementStdBounds.AutosizedMainDialog)
                    .AddShadedDialogBG(bgBounds)
                    .AddDialogTitleBar(Tr.T("Browse mods online"), OnTitleClose)
                    .BeginChildElements(bgBounds);

                if (view == View.Detail && detailItem != null) ComposeDetail(composer, width, regionH);
                else ComposeList(composer, width, regionH);

                SingleComposer = composer.EndChildElements().Compose(focusFirstElement: false);

                AfterCompose();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not compose the in-game mod DB browser.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        // ---------------------------------------------------------------- list view

        private void ComposeList(GuiComposer composer, double width, double regionH)
        {
            composer.AddStaticText(Tr.T("Browse mods online"), CairoFont.WhiteSmallishText().WithWeight(Cairo.FontWeight.Bold),
                ElementBounds.Fixed(0.0, TopPad, width, TitleHeight), ModDbBrowserUi.TitleKey);

            if (compatOn) ModDbCompatCatalog.Request();
            ModListState state = compatOn ? ModDbCompatCatalog.State : ModDbListCatalog.State;
            IReadOnlyList<ModListItem> all = compatOn ? ModDbCompatCatalog.Items : ModDbListCatalog.Items;
            bool compatEnabled = !ModDbCompatCatalog.Unavailable;

            double footerY = TopPad + regionH - FooterHeight;
            double listBottom = footerY - 8.0;
            ComposeFooterNav(composer, width, footerY);

            bool loaded = state == ModListState.Loaded && all != null;
            bool failed = state == ModListState.Failed || (state != ModListState.Loading && state != ModListState.NotRequested && all == null);

            List<ModListItem> sorted = null;
            string countText;
            if (loaded)
            {
                ModBrowseRules.ModBrowseFilter filter = BuildFilter();
                List<ModListItem> filtered = ModBrowseRules.Filter(all, search, filter, InstalledIds(), HasUpdateIds());
                sorted = ModBrowseRules.Sort(filtered, CurrentSort().Sort, CurrentSort().Dir);
                bool filtering = !string.IsNullOrWhiteSpace(search) || !filter.IsEmpty;
                countText = ModDbBrowserUi.CountText(filtered.Count, all.Count, filtering);
            }
            else
            {
                countText = state == ModListState.Failed ? Tr.T("Could not load") : Tr.T("Loading mods...");
            }

            double listTop = ModDbBrowserLayout.AddTopBar(composer, BuildTopBar(width, all, countText, compatEnabled));

            if (!loaded)
            {
                if (failed)
                {
                    string err = compatOn ? ModDbCompatCatalog.Error : ModDbListCatalog.Error;
                    composer.AddStaticText(err == null
                            ? Tr.T("Could not reach the mod DB. Press Refresh to try again.")
                            : Tr.T("Could not reach the mod DB ({0}). Press Refresh to try again.", ModUpdateRules.DisplayLine(err, 80)),
                        CairoFont.WhiteDetailText().WithColor(GuiStyle.ErrorTextColor),
                        ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, listTop, width, 48.0), ModDbBrowserUi.BodyKey);
                }
                else
                {
                    composer.AddStaticText(Tr.T("Loading the mod list from the mod DB..."), CairoFont.WhiteDetailText(),
                        ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, listTop, width, 24.0), ModDbBrowserUi.BodyKey);
                }
            }
            else
            {
                listPageSize = ModDbBrowserLayout.PageSize(listBottom - listTop);
                int pageCount = ModBrowseRules.PageCount(sorted.Count, listPageSize);
                page = Math.Clamp(page, 0, pageCount - 1);
                List<ModListItem> pageItems = ModBrowseRules.Page(sorted, page, listPageSize);

                ModDbBrowserLayout.AddRows(composer, pageItems, InstalledIds(), listTop, width, OpenDetail, ApplyAuthorFilter);

                composer.AddStaticText(ModDbBrowserUi.PageText(page, pageCount),
                    CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Center),
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, width / 2.0 - 90.0, footerY + 6.0, 180.0, 18.0), ModDbBrowserUi.PageKey);
            }

            if (!string.IsNullOrEmpty(status))
            {
                composer.AddStaticText(ModUpdateRules.DisplayLine(status, 160), CairoFont.WhiteDetailText().WithColor(GuiStyle.WarningTextColor),
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, listBottom - 18.0, width, 18.0), ModDbBrowserUi.StatusKey);
            }
        }

        private ModBrowseRules.ModBrowseFilter BuildFilter()
        {
            return new ModBrowseRules.ModBrowseFilter
            {
                Side = sideFilter,
                Type = typeFilter,
                Author = authorFilter,
                AnyTags = selectedTags.Count > 0 ? new List<string>(selectedTags) : null,
                Installed = installedMode
            };
        }

        private ModDbBrowserLayout.TopBarSpec BuildTopBar(double width, IReadOnlyList<ModListItem> all, string countText, bool compatEnabled)
        {
            return new ModDbBrowserLayout.TopBarSpec
            {
                Left = 0.0,
                Top = TopPad + ControlsOff,
                Width = width,
                Items = all,
                Search = search,
                OnSearch = OnSearchChanged,
                SortIndex = sortIndex,
                OnSort = OnSortSelected,
                Side = sideFilter,
                OnSide = OnSideSelected,
                Type = typeFilter,
                OnType = OnTypeSelected,
                SelectedTags = selectedTags,
                OnTags = OnTagSelected,
                Installed = installedMode,
                OnInstalled = OnInstalledSelected,
                CompatOn = compatOn,
                CompatEnabled = compatEnabled,
                OnCompat = OnCompatSelected,
                OnClear = OnClearFilters,
                CountText = countText
            };
        }

        private void ComposeFooterNav(GuiComposer composer, double width, double footerY)
        {
            composer.AddSmallButton(Tr.T("Close"), OnCloseButton,
                ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, footerY, 60.0, FooterHeight).WithFixedPadding(8.0, 2.0),
                EnumButtonStyle.Normal, ModDbBrowserUi.BackKey);

            composer.AddSmallButton(Tr.T("Refresh"), OnRefreshClicked,
                ElementBounds.Fixed(EnumDialogArea.LeftTop, 92.0, footerY, 70.0, FooterHeight).WithFixedPadding(8.0, 2.0),
                EnumButtonStyle.Normal, ModDbBrowserUi.RefreshKey);

            composer.AddSmallButton(Tr.T("Next >"), OnNextPage,
                ElementBounds.Fixed(0.0, footerY, 70.0, FooterHeight).WithFixedPadding(8.0, 2.0).WithAlignment(EnumDialogArea.RightFixed),
                EnumButtonStyle.Normal, ModDbBrowserUi.NextKey);

            composer.AddSmallButton(Tr.T("< Prev"), OnPrevPage,
                ElementBounds.Fixed(0.0, footerY, 70.0, FooterHeight).WithFixedPadding(8.0, 2.0)
                    .WithAlignment(EnumDialogArea.RightFixed).WithFixedAlignmentOffset(-96.0, 0.0),
                EnumButtonStyle.Normal, ModDbBrowserUi.PrevKey);
        }

        // ---------------------------------------------------------------- detail view

        private void ComposeDetail(GuiComposer composer, double width, double regionH)
        {
            string modId = detailItem.PrimaryModId;
            ModDetailState state = modId == null ? ModDetailState.NotRequested : ModDetailCatalog.StateOf(modId);
            ModDetail detail = modId == null ? null : ModDetailCatalog.DetailOf(modId);

            composer.AddStaticText(ModUpdateRules.DisplayLine(detailItem.Name ?? Tr.T("(unnamed)"), 80),
                CairoFont.WhiteSmallishText().WithWeight(Cairo.FontWeight.Bold),
                ElementBounds.Fixed(0.0, TopPad, width, TitleHeight), ModDbBrowserUi.TitleKey);

            // Clickable header (iteration 4): author name link + stats + "Engage In Mod Drama" link.
            ModDbBrowserLayout.AddDetailHeaderRich(composer, 0.0, TopPad + DetailHeaderOff, width, detailItem, detail, OnLinkClick);

            double footerY = TopPad + regionH - FooterHeight;

            composer.AddSmallButton(Tr.T("< Back"), OnBackButton,
                ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, footerY, 70.0, FooterHeight).WithFixedPadding(8.0, 2.0),
                EnumButtonStyle.Normal, ModDbBrowserUi.BackKey);

            if (ModPageLinks.Available() && modId != null)
            {
                composer.AddSmallButton(Tr.T("Open mod page"), OnOpenModPage,
                    ElementBounds.Fixed(0.0, footerY, 140.0, FooterHeight).WithFixedPadding(8.0, 2.0).WithAlignment(EnumDialogArea.RightFixed),
                    EnumButtonStyle.Normal, ModDbBrowserUi.OpenPageKey);
            }

            double statusY = footerY - 22.0;
            if (!string.IsNullOrEmpty(status))
            {
                composer.AddStaticText(ModUpdateRules.DisplayLine(status, 200), CairoFont.WhiteDetailText().WithColor(GuiStyle.WarningTextColor),
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, statusY, width, 18.0), ModDbBrowserUi.StatusKey);
            }

            double installRowY = statusY - 36.0;
            ComposeInstallRow(composer, width, installRowY, modId, detail, state);

            // Body (iteration 4): a left TOC nav of the description's section headers, and the description
            // taking the rest of the width (the comments card was removed - "Engage In Mod Drama" sends
            // the player to the page's comments instead). Screenshots still render at the TOP.
            double bodyTop = TopPad + DetailBodyOff;
            double bodyBottom = installRowY - 10.0;
            double bodyRegion = Math.Max(80.0, bodyBottom - bodyTop);
            descVisibleHeight = bodyRegion;

            detailHeaders = (state == ModDetailState.Loaded && modId != null)
                ? ModBrowseRules.ExtractHeaders(ModUpdateRules.DisplayVtml(ModDetailCatalog.DescriptionVtmlOf(modId)))
                : new List<ModBrowseRules.DescriptionHeader>();

            const double colGap = 12.0;
            double tocCol = detailHeaders.Count > 0 ? Math.Min(170.0, Math.Max(120.0, width * 0.22)) : 0.0;
            double descLeft = tocCol > 0.0 ? tocCol + colGap : 0.0;
            double descCol = Math.Max(220.0, width - descLeft);

            if (tocCol > 0.0)
            {
                ModDbBrowserLayout.AddTocNav(composer, 0.0, bodyTop, tocCol, bodyRegion, detailHeaders, OnLinkClick, OnTocScroll, pendingScrollbars);
            }

            ModDbBrowserLayout.AddDescriptionPanel(composer, descLeft, descCol, bodyTop, bodyRegion, modId, detail, state,
                OnDescriptionScroll, OnLinkClick, pendingScrollbars);
        }

        private void ComposeInstallRow(GuiComposer composer, double width, double y, string modId, ModDetail detail, ModDetailState state)
        {
            if (modId == null)
            {
                composer.AddStaticText(Tr.T("This mod carries no installable id."), CairoFont.WhiteDetailText(),
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, y + 4.0, width, 18.0));
                return;
            }

            if (state != ModDetailState.Loaded || detail == null) return;

            List<ModRelease> sorted = ModReleaseRules.SortReleasesNewestFirst(detail.Releases);
            if (sorted.Count == 0)
            {
                composer.AddStaticText(Tr.T("No downloadable releases are listed for this mod."), CairoFont.WhiteDetailText(),
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, y + 4.0, width, 18.0));
                return;
            }

            string running = ModUpdateService.GameVersionChecked;

            // Version picker (iteration 3): a dropdown of every listed release, defaulting to the one
            // closest to the running game version; the button queues the selected one for the main menu.
            int selIdx = ResolveSelectedReleaseIndex(sorted, running);
            ModDbBrowserUi.BuildVersionOptions(sorted, running, out string[] vals, out string[] names);

            // Install controls, right-aligned at the bottom-right (iteration 5). The button carries 8px of
            // horizontal padding, so insetting btnX by that padding lands its OUTER right edge on `width`,
            // lining the cluster up with the RightFixed "Open mod page" button below instead of jutting past
            // it and crowding the description scrollbar.
            const double btnW = 120.0, ddW = 200.0, labelW = 52.0, gap = 8.0, btnPad = 8.0;
            double btnX = Math.Max(labelW + 4.0 + ddW + gap, width - btnW - 2.0 * btnPad);
            double ddX = btnX - gap - ddW;
            double labelX = Math.Max(0.0, ddX - 4.0 - labelW);

            composer.AddStaticText(ModDbBrowserLayout.BarLabel(Tr.T("Version"), CairoFont.WhiteDetailText(), labelW), CairoFont.WhiteDetailText(),
                ElementBounds.Fixed(EnumDialogArea.LeftTop, labelX, y + 6.0, labelW, 18.0));
            composer.AddDropDown(vals, names, selIdx, OnReleaseSelected,
                ElementBounds.Fixed(EnumDialogArea.LeftTop, ddX, y, ddW, 28.0), ModDbBrowserUi.InstallVersionKey);

            // The primary action: vanilla's button, its label bold in the active-button colour.
            // tr: button; puts the mod on the list of installs that waits for the main menu; max 16
            MenuLayout.AddPrimaryButton(composer, Tr.T("Queue install"), OnQueueSelected,
                ElementBounds.Fixed(EnumDialogArea.LeftTop, btnX, y, btnW, 28.0).WithFixedPadding(8.0, 2.0),
                ModDbBrowserUi.InstallKey);

            composer.AddStaticText(Tr.T("Installing happens on the main menu; queued here while a world is open."),
                CairoFont.WhiteDetailText(),
                ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, y + 32.0, width, 16.0));
        }

        /// <summary>See <see cref="GuiScreenModDbBrowser"/>: the dropdown index for the picked version, else the closest-to-running default; pins <see cref="selectedVersion"/>.</summary>
        private int ResolveSelectedReleaseIndex(IReadOnlyList<ModRelease> sorted, string running)
        {
            if (sorted == null || sorted.Count == 0) return 0;

            if (selectedVersion != null)
            {
                for (int i = 0; i < sorted.Count; i++)
                {
                    if (string.Equals(sorted[i].Version, selectedVersion, StringComparison.Ordinal)) return i;
                }
            }

            int idx = ModReleaseRules.PickDefaultReleaseIndex(sorted, running);
            idx = Math.Clamp(idx, 0, sorted.Count - 1);
            selectedVersion = sorted[idx].Version;
            return idx;
        }

        private void OnReleaseSelected(string code, bool selected)
        {
            if (!string.IsNullOrEmpty(code)) selectedVersion = code;
            RecomposeDeferred();
        }

        private bool OnQueueSelected()
        {
            try
            {
                string modId = detailItem?.PrimaryModId;
                ModDetail detail = modId == null ? null : ModDetailCatalog.DetailOf(modId);
                if (modId == null || detail == null) return true;

                List<ModRelease> sorted = ModReleaseRules.SortReleasesNewestFirst(detail.Releases);
                if (sorted.Count == 0) return true;

                string running = ModUpdateService.GameVersionChecked;
                int idx = ResolveSelectedReleaseIndex(sorted, running);
                ModRelease release = sorted[idx];
                BeginQueue(modId, release, ModReleaseRules.IsTaggedFor(release, running));
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not queue the selected install.");
                BetterModsModSystem.Logger?.Error(e);
            }

            return true;
        }

        private void AfterCompose()
        {
            try
            {
                if (view == View.List && SingleComposer?.GetTextInput(ModDbBrowserUi.SearchKey) is GuiElementTextInput input)
                {
                    if (!string.IsNullOrEmpty(search))
                    {
                        suppressSearchEvent = true;
                        try { input.SetValue(search); }
                        finally { suppressSearchEvent = false; }
                    }

                    if (focusSearchOnce)
                    {
                        focusSearchOnce = false;
                        SingleComposer.FocusElement(input.TabIndex);
                    }
                }

                if (view == View.List)
                {
                    ModDbBrowserLayout.ApplyTagSelection(SingleComposer, selectedTags);
                }

                if (view == View.Detail)
                {
                    ModDbBrowserLayout.SizeScrollbars(SingleComposer, pendingScrollbars);
                    headerOffsets = ModDbBrowserLayout.MeasureHeaderOffsets(SingleComposer, ModDbBrowserUi.BodyKey, detailHeaders);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not finish composing the in-game mod DB browser: {0}", e.Message);
            }
            finally
            {
                pendingScrollbars.Clear();
            }
        }

        private void OnDescriptionScroll(float value) => ScrollPanel(ModDbBrowserUi.BodyKey, value);

        private void OnCommentsScroll(float value) => ScrollPanel(ModDbBrowserUi.CommentsBodyKey, value);

        private void OnTocScroll(float value) => ScrollPanel(ModDbBrowserUi.TocBodyKey, value);

        private void ScrollPanel(string bodyKey, float value)
        {
            try
            {
                ElementBounds bounds = SingleComposer?.GetRichtext(bodyKey)?.Bounds;
                if (bounds == null) return;

                bounds.fixedY = 0.0 - value;
                bounds.CalcWorldBounds();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not scroll an in-game mod DB browser panel: {0}", e.Message);
            }
        }

        /// <summary>Scrolls the description so the clicked TOC header's measured Y is at the top; clamped to range. See the menu surface for the mechanism.</summary>
        private void ScrollDescriptionToHeader(int index)
        {
            try
            {
                if (headerOffsets == null || !headerOffsets.TryGetValue(index, out double y)) return;
                if (!(SingleComposer?.GetScrollbar(ModDbBrowserUi.ScrollbarKey) is GuiElementScrollbar scrollbar)) return;

                double content = 0.0;
                if (SingleComposer?.GetRichtext(ModDbBrowserUi.BodyKey) is GuiElementRichtext rt)
                {
                    rt.Bounds.CalcWorldBounds();
                    content = rt.Bounds.fixedHeight;
                }

                double maxY = content > 0.0 ? Math.Max(0.0, content - descVisibleHeight) : y;
                scrollbar.CurrentYPosition = (float)Math.Clamp(y, 0.0, maxY);
                scrollbar.TriggerChanged();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not jump the description to a header: {0}", e.Message);
            }
        }

        // ---------------------------------------------------------------- handlers

        private void OnSearchChanged(string text)
        {
            if (suppressSearchEvent) return;

            // Debounced: do not recompose on each keystroke. OnRenderGUI applies the latest text once the
            // typing pauses (~150 ms), so a burst of keys costs one recompose.
            searchDebounce.Schedule(text ?? "");
        }

        private void OnSortSelected(string code, bool selected)
        {
            if (int.TryParse(code, out int index)) sortIndex = Math.Clamp(index, 0, ModDbBrowserUi.SortOptions.Length - 1);
            page = 0;
            RecomposeDeferred();
        }

        private void OnSideSelected(string code, bool selected)
        {
            sideFilter = string.IsNullOrWhiteSpace(code) ? null : code;
            page = 0;
            RecomposeDeferred();
        }

        private void OnTypeSelected(string code, bool selected)
        {
            typeFilter = string.IsNullOrWhiteSpace(code) ? null : code;
            page = 0;
            RecomposeDeferred();
        }

        private void OnTagSelected(string code, bool selected)
        {
            if (string.IsNullOrWhiteSpace(code)) return;
            if (selected) selectedTags.Add(code.Trim());
            else selectedTags.Remove(code.Trim());
            page = 0;
            RecomposeDeferred();
        }

        private void OnInstalledSelected(string code, bool selected)
        {
            installedMode = code switch
            {
                "installed" => ModBrowseRules.ModInstalledFilter.InstalledOnly,
                "update" => ModBrowseRules.ModInstalledFilter.HasUpdateOnly,
                _ => ModBrowseRules.ModInstalledFilter.All
            };
            page = 0;
            RecomposeDeferred();
        }

        private void OnCompatSelected(string code, bool selected)
        {
            bool on = code == "compat";
            if (on) ModDbCompatCatalog.Request();
            compatOn = on;
            page = 0;
            RecomposeDeferred();
        }

        private bool OnClearFilters()
        {
            search = "";
            sideFilter = null;
            typeFilter = null;
            authorFilter = null;
            selectedTags.Clear();
            installedMode = ModBrowseRules.ModInstalledFilter.All;
            compatOn = false;
            page = 0;
            RecomposeDeferred();
            return true;
        }

        private bool OnRefreshClicked()
        {
            ModDbListCatalog.Clear();
            ModDbCompatCatalog.Clear();
            ModDetailCatalog.Clear();
            ModCommentsCatalog.Clear();
            ModCommentAuthorCatalog.Clear();
            ModLogoCatalog.Clear();
            ModImageCatalog.Clear();
            installedIds = null;
            hasUpdateIds = null;
            ModDbListCatalog.Request();
            if (compatOn) ModDbCompatCatalog.Request();
            if (view == View.Detail && detailItem?.PrimaryModId != null) ModDetailCatalog.Request(detailItem.PrimaryModId);
            RecomposeDeferred();
            return true;
        }

        private bool OnBackButton()
        {
            if (view == View.Detail) GoToList();
            else TryClose();
            return true;
        }

        private bool OnCloseButton()
        {
            TryClose();
            return true;
        }

        private void OnTitleClose()
        {
            TryClose();
        }

        private bool OnPrevPage()
        {
            if (page > 0) { page--; RecomposeDeferred(); }
            return true;
        }

        private bool OnNextPage()
        {
            page++;
            RecomposeDeferred();
            return true;
        }

        private bool OnOpenModPage()
        {
            string modId = detailItem?.PrimaryModId;
            if (string.IsNullOrEmpty(modId)) return true;

            ModPageLinks.Open(modId, url =>
            {
                if (!IsOpened()) return;
                OpenResolvedLink(url);
            });

            return true;
        }

        private void OnLinkClick(LinkTextComponent component)
        {
            try
            {
                string href = component?.Href;
                if (string.IsNullOrWhiteSpace(href)) return;

                // Detail-view private schemes (iteration 4), intercepted BEFORE any browser-open.
                if (ModBrowseRules.IsDramaLinkHref(href))
                {
                    OnOpenModPage();
                    return;
                }

                if (ModBrowseRules.TryParseAuthorFilterHref(href, out string author))
                {
                    ApplyAuthorFilter(author);
                    return;
                }

                if (ModBrowseRules.TryParseTocHref(href, out int headerIndex))
                {
                    ScrollDescriptionToHeader(headerIndex);
                    return;
                }

                // The comments panel's own toggles ride this same onLink path with a private scheme;
                // intercept them BEFORE the trust/open logic so they never reach a browser.
                if (ModBrowseRules.IsPanelToggleHref(href))
                {
                    commentsExpanded = !commentsExpanded;
                    RecomposeDeferred();
                    return;
                }

                if (ModBrowseRules.TryParseCommentToggleHref(href, out int commentId))
                {
                    if (!expandedCommentIds.Remove(commentId)) expandedCommentIds.Add(commentId);
                    RecomposeDeferred();
                    return;
                }

                OpenResolvedLink(href);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not open a browser link: {0}", e.Message);
            }
        }

        /// <summary>
        /// Opens <paramref name="url"/> through the shared trust gate: a trusted host opens straight
        /// away, an untrusted one gets <see cref="GuiDialogOpenModPage"/>, anything else goes through
        /// the game's own <c>OpenLink</c> confirmation - exactly as <see cref="GuiDialogModProfiles"/>
        /// does for a card's "Open mod page".
        /// </summary>
        private void OpenResolvedLink(string url)
        {
            switch (ModPageLinks.Classify(url, out string host))
            {
                case ModPageTrust.Trusted:
                    if (!ModPageLinks.OpenTrusted(url)) BetterModsModSystem.Logger?.Warning("[BetterMods] The link was not opened: {0}", url);
                    return;

                case ModPageTrust.Untrusted:
                    new GuiDialogOpenModPage(capi, url, host).TryOpen();
                    return;

                default:
                    capi.Gui.OpenLink(url);
                    return;
            }
        }

        // ---------------------------------------------------------------- install (queue only, in a world)

        /// <summary>
        /// The in-world Install button: installing cannot run while a world is open, so this asks to
        /// QUEUE the release for the main menu (<see cref="ModInstallQueue"/>). A release not tagged for
        /// the running game version has that said in the question. The queue is picked up by the
        /// main-menu mods screen, which asks again before it downloads anything.
        /// </summary>
        private void BeginQueue(string modId, ModRelease release, bool compatible)
        {
            if (string.IsNullOrEmpty(modId) || release == null || string.IsNullOrWhiteSpace(release.Version)) return;

            string name = ModUpdateRules.DisplayLine(detailItem?.Name ?? modId, 60);
            string version = release.Version;
            string logo = detailItem?.Logo ?? ModDetailCatalog.DetailOf(modId)?.LogoUrl;
            string running = ModUpdateRules.DisplayLine(ModUpdateService.GameVersionChecked, 30);

            string body = BuildQueueBody(name, version, compatible, running);

            capi.Event.EnqueueMainThreadTask(() =>
            {
                try
                {
                    new GuiDialogConfirm(capi, body, confirmed =>
                    {
                        if (!confirmed) return;
                        QueueInstall(modId, version, name, compatible, logo);
                    }).TryOpen();
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not ask about queueing an install.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            }, "bettermods-queue-confirm");
        }

        private static string BuildQueueBody(string name, string version, bool compatible, string running)
        {
            string tail = compatible
                ? ""
                // tr: {0} is a game version
                : "\n\n" + Tr.T("This release is not tagged for {0}, so it has not been marked as tested on this version and may not work.", running);

            return Tr.T("Installing mods is not possible while a world is open.") + "\n\n" +
                   // tr: {0} is a mod with its version
                   Tr.T("Queue {0} to install from the main-menu mods list? You will be asked to confirm there before anything is downloaded.", name + " " + version) + tail;
        }

        private void QueueInstall(string modId, string version, string name, bool compatible, string logoUrl)
        {
            try
            {
                if (ModInstallQueue.Add(modId, version, name, compatible, ModInstallQueue.SourceBrowser, out _, logoUrl))
                {
                    // tr: {0} counts the queue, {1} is a mod with its version
                    status = Tr.N(ModInstallQueue.Count,
                        "Queued {1} ({0} in the queue). It installs from the main-menu mods list.",
                        "Queued {1} ({0} in the queue). It installs from the main-menu mods list.", ModUpdateRules.DisplayLine(name + " " + version, 60));
                    capi.Gui.PlaySound("menubutton");
                }
                else
                {
                    status = Tr.T("Could not queue that install.");
                }

                RecomposeDeferred();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not queue a mod install.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        // ---------------------------------------------------------------- helpers

        private (ModBrowseSort Sort, ModBrowseSortDirection Dir) CurrentSort()
        {
            int index = Math.Clamp(sortIndex, 0, ModDbBrowserUi.SortOptions.Length - 1);
            var option = ModDbBrowserUi.SortOptions[index];
            return (option.Sort, option.Dir);
        }

        private HashSet<string> InstalledIds()
        {
            if (installedIds != null) return installedIds;

            installedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (Vintagestory.Common.ModContainer mod in BetterMods.Profiles.InstalledModScanner.Scan(capi))
                {
                    string id = BetterMods.Profiles.InstalledModScanner.ModIdOf(mod);
                    if (!string.IsNullOrEmpty(id)) installedIds.Add(id);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not list installed mods for the in-game browser: {0}", e.Message);
            }

            return installedIds;
        }

        /// <summary>The installed mod ids that have an update to offer, for the "Has update only" filter. Built once per open; empty on failure.</summary>
        private HashSet<string> HasUpdateIds()
        {
            if (hasUpdateIds != null) return hasUpdateIds;

            hasUpdateIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                List<Vintagestory.Common.ModContainer> mods =
                    new List<Vintagestory.Common.ModContainer>(BetterMods.Profiles.InstalledModScanner.Scan(capi));
                List<BetterMods.Profiles.ModVersionGroup> groups =
                    BetterMods.Profiles.ModGrouping.Build(mods, ModsScreenProfileUi.ViewedProfileId);
                hasUpdateIds = ModUpdateService.ModsWithUpdates(groups);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not work out which mods have updates for the in-game browser: {0}", e.Message);
            }

            return hasUpdateIds;
        }
    }
}
