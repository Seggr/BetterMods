using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Updates;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace BetterMods.Gui
{
    /// <summary>
    /// The main-menu mod DB browser: list the mods on <c>mods.vintagestory.at</c>, read a mod's
    /// description and releases, open its page, and install it. Phase 1, text only - no logos or
    /// screenshots (DES-0026).
    /// <para>
    /// A standalone <see cref="GuiScreen"/> loaded with <c>ScreenManager.LoadScreen</c> and
    /// <see cref="ShouldDisposePreviousScreen"/> false, exactly like
    /// <see cref="GuiScreenBetterModsConfirm"/> / <see cref="GuiScreenProfileMismatch"/>, reached from
    /// a "Browse mods online" button on the grafted mods screen and returning to it with
    /// <c>LoadScreen</c> (the mods screen's re-entry guard keeps its tab and scroll). List and detail
    /// are one screen: switching between them re-composes this screen's own composer rather than
    /// loading a new screen.
    /// </para>
    /// <para>
    /// All the real logic is pure and elsewhere: the list comes from <see cref="ModDbListCatalog"/>
    /// (fetched once, cached, filtered/sorted/paged on the client by <see cref="ModBrowseRules"/>), a
    /// mod's detail from <see cref="ModDetailCatalog"/>, the description from
    /// <see cref="ModBrowseRules.HtmlToVtml"/>, the mod page from <see cref="ModPageLinks"/>, and the
    /// install from <see cref="ModUpdateService.StartDependencyInstall"/>. This class only composes and
    /// routes. Never crashes the menu: every handler is wrapped and degrades. ASCII only - Cairo's toy
    /// font API does no glyph fallback.
    /// </para>
    /// </summary>
    public class GuiScreenModDbBrowser : GuiScreen
    {
        private enum View { List, Detail }

        private const double TitleHeight = 30.0;
        private const double ControlsY = 40.0;
        private const double FooterHeight = 30.0;
        private const double DetailHeaderY = 36.0;
        private const double DetailBodyTop = 58.0;

        private readonly ScreenManager manager;
        private readonly GuiScreen parent;

        private View view = View.List;

        // List view state.
        private string search = "";
        private int sortIndex = ModDbBrowserUi.DefaultSortIndex;
        private int page;
        private bool focusSearchOnce;
        private bool suppressSearchEvent;
        private int listPageSize = 10;

        // Structured filter state (iteration 2). Side/type are exact values from the loaded list, tags
        // are OR-of-selected, installed narrows to the local install/update join, compat swaps in the
        // server-side "compatible with my game version" list.
        private string sideFilter;
        private string typeFilter;
        private readonly HashSet<string> selectedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private ModBrowseRules.ModInstalledFilter installedMode = ModBrowseRules.ModInstalledFilter.All;
        private bool compatOn;
        private int compatStamp = -1;

        // Exact-author narrowing (iteration 4): set when the player clicks the author name in the detail
        // view; shows the list filtered to that one author. Cleared by Clear filters. Distinct from the
        // free-text search (which matches the author as a substring).
        private string authorFilter;

        // Detail view state.
        private ModListItem detailItem;

        // The description's section headers and their measured Y offsets, for the left-hand TOC nav
        // (iteration 4). Rebuilt each detail compose; the offsets are read after compose.
        private List<ModBrowseRules.DescriptionHeader> detailHeaders = new List<ModBrowseRules.DescriptionHeader>();
        private Dictionary<int, double> headerOffsets = new Dictionary<int, double>();
        private double descVisibleHeight;

        // The version chosen in the install-version dropdown (iteration 3), by version string so it
        // survives a recompose and a refetch; null falls back to the closest-to-running default.
        private string selectedVersion;

        // Comments panel state: the right-side comments card is expanded by default (iteration 3 gave it
        // its own column), and which comments are expanded is tracked per comment id. Both reset when a
        // different mod is opened.
        private bool commentsExpanded = true;
        private readonly HashSet<int> expandedCommentIds = new HashSet<int>();

        // One status line, shared by the views (install progress, errors).
        private string status;

        private int listStamp = -1;
        private int detailStamp = -1;
        private int commentsStamp = -1;
        private int commentAuthorStamp = -1;
        private int logoStamp = -1;
        private int imageStamp = -1;
        private bool dirty;

        private readonly ModDbBrowserLayout.SearchDebounce searchDebounce = new ModDbBrowserLayout.SearchDebounce(150);

        // The installed mod ids, resolved once per open for the "installed" row marker. Null until built.
        private HashSet<string> installedIds;

        // The installed mod ids that have an update to offer, for the "Has update only" filter. Null until built.
        private HashSet<string> hasUpdateIds;

        public override bool ShouldDisposePreviousScreen => false;

        public GuiScreenModDbBrowser(ScreenManager screenManager, GuiScreen parentScreen)
            : base(screenManager, parentScreen)
        {
            manager = screenManager;
            parent = parentScreen;
            ShowMainMenu = true;

            ModDbListCatalog.Request();
            // The "Has update only" filter joins against the update check; make sure it has run.
            ModUpdateService.EnsureChecked();
            Rebuild();
        }

        public override void OnScreenLoaded()
        {
            // Not base.OnScreenLoaded(): its session-key check can bounce to the login screen, which is
            // wrong in the middle of browsing. A re-entry (returning from a confirmation or the game's
            // external-link prompt) re-composes the current view, keeping all the state above.
            try
            {
                Rebuild();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not (re)load the mod DB browser.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        public override void RenderToDefaultFramebuffer(float dt)
        {
            try
            {
                // A debounced search fires here, when the typing has paused, so the list recomposes once.
                if (searchDebounce.TryFire(out string applied) && applied != search)
                {
                    search = applied;
                    page = 0;
                    focusSearchOnce = true;
                    dirty = true;
                }

                int ls = ModDbListCatalog.Stamp;
                int ds = ModDetailCatalog.Stamp;
                int cs = ModCommentsCatalog.Stamp;
                int cas = ModCommentAuthorCatalog.Stamp;

                // Logos render live each frame from the rows, so a logo arrival needs no recompose; only
                // list view bothers (a cheap paged rebuild, no scroll to lose), and never detail view
                // where it would reset a scrolled panel.
                int gs = ModLogoCatalog.Stamp;
                bool logoChanged = gs != logoStamp && view == View.List;
                logoStamp = gs;

                // Inline description/screenshot images draw live each frame like logos, so an arrival
                // needs no recompose to APPEAR; a recompose only settles each image's reserved box from
                // its placeholder size to the real aspect once known. Only detail view holds images, and
                // only there is a rebuild wanted. (This resets a scrolled description panel - acceptable:
                // a description opens at the top and moddbcdn images settle within a second.)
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
                    // tr: "Compatible only" is a filter for mods made for the player's game version
                    status = Tr.T("Compatible-only is unavailable (could not read the game version list).");
                    dirty = true;
                }

                if (dirty || logoChanged || imageChanged || compatChanged || ls != listStamp || ds != detailStamp || cs != commentsStamp || cas != commentAuthorStamp)
                {
                    listStamp = ls;
                    detailStamp = ds;
                    commentsStamp = cs;
                    commentAuthorStamp = cas;
                    dirty = false;
                    Rebuild();
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not refresh the mod DB browser: {0}", e.Message);
            }

            base.RenderToDefaultFramebuffer(dt);
        }

        public override bool OnBackPressed()
        {
            // Escape: detail goes back to the list; the list leaves the browser.
            if (view == View.Detail)
            {
                GoToList();
                return true;
            }

            ReturnToParent();
            return true;
        }

        private void MarkDirty() => dirty = true;

        // ---------------------------------------------------------------- navigation

        private void GoToList()
        {
            view = View.List;
            detailItem = null;
            status = null;
            MarkDirty();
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

            MarkDirty();
        }

        private void ReturnToParent()
        {
            // Genuine exit of the browser: drop the logo textures and the scraped comment-author names
            // (a transient confirm-screen hop keeps ShouldDisposePreviousScreen false and never reaches
            // here, so the caches survive those).
            ModLogoCatalog.Clear();
            ModImageCatalog.Clear();
            ModCommentAuthorCatalog.Clear();

            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    if (parent != null) ModsScreenProfileUi.SuppressNextViewReset();
                    manager.LoadScreen(parent ?? this);
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not leave the mod DB browser.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }

        // ---------------------------------------------------------------- compose

        private double GuiScale()
        {
            double scale = RuntimeEnv.GUIScale;
            return scale > 0.01 ? scale : 1.0;
        }

        private void Rebuild()
        {
            try
            {
                // Rebuilt below; cleared here so a compose that throws before AfterCompose cannot leave
                // stale bounds that the next compose would then double up.
                pendingScrollbars.Clear();

                double guiScale = GuiScale();
                double windowWidth = manager.GamePlatform.FramebufferSize.Width;
                double windowHeight = manager.GamePlatform.FramebufferSize.Height;

                double availPx = MenuLayout.AvailableWidthPx(this, windowWidth);
                double maxWidth = Math.Max(320.0, availPx / guiScale - 2.0 * GuiStyle.ElementToDialogPadding);

                // ~70% of the screen, within sane bounds and never wider than the space left of the
                // sidebar. Math.Min(maxWidth, ...) rather than Math.Clamp so a narrow window (maxWidth
                // below the preferred floor) does not throw.
                double width = Math.Min(maxWidth, Math.Max(760.0, 0.70 * windowWidth / guiScale));
                double maxHeight = Math.Max(300.0, windowHeight / guiScale - 90.0);
                double height = Math.Min(maxHeight, Math.Max(460.0, 0.72 * windowHeight / guiScale));

                GuiComposer composer = dialogBase("bettermods-moddbbrowser", width, height);

                if (view == View.Detail && detailItem != null) ComposeDetail(composer, width, height);
                else ComposeList(composer, width, height);

                composer.OnComposed += () => MenuLayout.Centre(this, composer);
                ElementComposer = composer.EndChildElements().Compose();

                AfterCompose();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not compose the mod DB browser.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        // ---------------------------------------------------------------- list view

        private void ComposeList(GuiComposer composer, double width, double height)
        {
            composer.AddStaticText(Tr.T("Browse mods online"), CairoFont.WhiteSmallishText().WithWeight(Cairo.FontWeight.Bold),
                ElementBounds.Fixed(0.0, 0.0, width, TitleHeight), ModDbBrowserUi.TitleKey);

            // Active list: the compat list when the compat toggle is on, else the full list.
            if (compatOn) ModDbCompatCatalog.Request();
            ModListState state = compatOn ? ModDbCompatCatalog.State : ModDbListCatalog.State;
            IReadOnlyList<ModListItem> all = compatOn ? ModDbCompatCatalog.Items : ModDbListCatalog.Items;
            bool compatEnabled = !ModDbCompatCatalog.Unavailable;

            double footerY = height - FooterHeight;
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

            // The shared top bar; it returns where the list begins.
            double listTop = ModDbBrowserLayout.AddTopBar(composer, BuildTopBar(width, all, countText, compatEnabled));

            if (!loaded)
            {
                if (failed)
                {
                    string err = compatOn ? ModDbCompatCatalog.Error : ModDbListCatalog.Error;
                    composer.AddStaticText(err == null
                            ? Tr.T("Could not reach the mod DB. Press Refresh to try again.")
                            // tr: {0} is the reason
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
                Top = ControlsY,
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
            composer.AddSmallButton(Tr.T("Back"), OnBackButton,
                ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, footerY, 60.0, FooterHeight).WithFixedPadding(8.0, 2.0),
                EnumButtonStyle.Normal, ModDbBrowserUi.BackKey);

            // tr: button; max 10
            composer.AddSmallButton(Tr.T("Refresh"), OnRefreshClicked,
                ElementBounds.Fixed(EnumDialogArea.LeftTop, 92.0, footerY, 70.0, FooterHeight).WithFixedPadding(8.0, 2.0),
                EnumButtonStyle.Normal, ModDbBrowserUi.RefreshKey);

            // tr: button; the next page; max 10
            composer.AddSmallButton(Tr.T("Next >"), OnNextPage,
                ElementBounds.Fixed(0.0, footerY, 70.0, FooterHeight).WithFixedPadding(8.0, 2.0).WithAlignment(EnumDialogArea.RightFixed),
                EnumButtonStyle.Normal, ModDbBrowserUi.NextKey);

            // tr: button; the previous page; max 10
            composer.AddSmallButton(Tr.T("< Prev"), OnPrevPage,
                ElementBounds.Fixed(0.0, footerY, 70.0, FooterHeight).WithFixedPadding(8.0, 2.0)
                    .WithAlignment(EnumDialogArea.RightFixed).WithFixedAlignmentOffset(-96.0, 0.0),
                EnumButtonStyle.Normal, ModDbBrowserUi.PrevKey);
        }

        // ---------------------------------------------------------------- detail view

        private void ComposeDetail(GuiComposer composer, double width, double height)
        {
            string modId = detailItem.PrimaryModId;
            ModDetailState state = modId == null ? ModDetailState.NotRequested : ModDetailCatalog.StateOf(modId);
            ModDetail detail = modId == null ? null : ModDetailCatalog.DetailOf(modId);

            composer.AddStaticText(ModUpdateRules.DisplayLine(detailItem.Name ?? Tr.T("(unnamed)"), 80),
                CairoFont.WhiteSmallishText().WithWeight(Cairo.FontWeight.Bold),
                ElementBounds.Fixed(0.0, 0.0, width, TitleHeight), ModDbBrowserUi.TitleKey);

            // Clickable header (iteration 4): author name (filters the list to that author) + stats +
            // "Engage In Mod Drama" (opens the mod page - replaces the removed in-game comments).
            ModDbBrowserLayout.AddDetailHeaderRich(composer, 0.0, DetailHeaderY, width, detailItem, detail, OnDescriptionLinkClick);

            double footerY = height - FooterHeight;

            // Footer: Back (to list) and Open mod page.
            // tr: button; back to the list; max 10
            composer.AddSmallButton(Tr.T("< Back"), OnBackButton,
                ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, footerY, 70.0, FooterHeight).WithFixedPadding(8.0, 2.0),
                EnumButtonStyle.Normal, ModDbBrowserUi.BackKey);

            if (ModPageLinks.Available() && modId != null)
            {
                // tr: button and window title; opens the mod's web page; max 18
                composer.AddSmallButton(Tr.T("Open mod page"), OnOpenModPage,
                    ElementBounds.Fixed(0.0, footerY, 140.0, FooterHeight).WithFixedPadding(8.0, 2.0).WithAlignment(EnumDialogArea.RightFixed),
                    EnumButtonStyle.Normal, ModDbBrowserUi.OpenPageKey);
            }

            // Status line above the footer.
            double statusY = footerY - 22.0;
            if (!string.IsNullOrEmpty(status))
            {
                composer.AddStaticText(ModUpdateRules.DisplayLine(status, 200), CairoFont.WhiteDetailText().WithColor(GuiStyle.WarningTextColor),
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, statusY, width, 18.0), ModDbBrowserUi.StatusKey);
            }

            // The install row (recommended + a few alternative versions).
            double installRowY = statusY - 36.0;
            ComposeInstallRow(composer, width, installRowY, modId, detail, state);

            // The body between the header and the install row (iteration 4): a left TOC nav of the
            // description's section headers, and the description taking the rest of the width (the
            // comments card was removed - the "Engage In Mod Drama" link sends the player to the page's
            // comments instead). Screenshots still render at the TOP of the description.
            double bodyTop = DetailBodyTop;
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
                ModDbBrowserLayout.AddTocNav(composer, 0.0, bodyTop, tocCol, bodyRegion, detailHeaders, OnDescriptionLinkClick, OnTocScroll, pendingScrollbars);
            }

            ModDbBrowserLayout.AddDescriptionPanel(composer, descLeft, descCol, bodyTop, bodyRegion, modId, detail, state,
                OnDescriptionScroll, OnDescriptionLinkClick, pendingScrollbars);
        }

        private void ComposeInstallRow(GuiComposer composer, double width, double y, string modId, ModDetail detail, ModDetailState state)
        {
            if (modId == null)
            {
                composer.AddStaticText(Tr.T("This mod carries no installable id."), CairoFont.WhiteDetailText(),
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, y + 4.0, width, 18.0));
                return;
            }

            if (state != ModDetailState.Loaded || detail == null)
            {
                return;
            }

            List<ModRelease> sorted = ModReleaseRules.SortReleasesNewestFirst(detail.Releases);
            if (sorted.Count == 0)
            {
                composer.AddStaticText(Tr.T("No downloadable releases are listed for this mod."), CairoFont.WhiteDetailText(),
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, y + 4.0, width, 18.0));
                return;
            }

            bool installing = ModUpdateService.IsInstalling;
            string running = ModUpdateService.GameVersionChecked;

            // Version picker (iteration 3): a dropdown of every listed release, defaulting to the one
            // closest to the running game version; the Install button installs the selected one.
            int selIdx = ResolveSelectedReleaseIndex(sorted, running);
            ModDbBrowserUi.BuildVersionOptions(sorted, running, out string[] vals, out string[] names);

            // Install controls, right-aligned at the bottom-right (iteration 5): a normal-sized Install
            // button, the version dropdown to its left, the label left of that. The button carries 8px of
            // horizontal padding, so its OUTER right edge is btnX + btnW + 2*8; insetting btnX by that
            // padding lands the outer edge on `width`, lining the cluster up with the RightFixed "Open mod
            // page" button below (whose outer edge is also `width`) instead of jutting past it and crowding
            // the description scrollbar.
            const double btnW = 100.0, ddW = 210.0, labelW = 52.0, gap = 8.0, btnPad = 8.0;
            double btnX = Math.Max(labelW + 4.0 + ddW + gap, width - btnW - 2.0 * btnPad);
            double ddX = btnX - gap - ddW;
            double labelX = Math.Max(0.0, ddX - 4.0 - labelW);

            // tr: label before a dropdown; max 8
            composer.AddStaticText(ModDbBrowserLayout.BarLabel(Tr.T("Version"), CairoFont.WhiteDetailText(), labelW), CairoFont.WhiteDetailText(),
                ElementBounds.Fixed(EnumDialogArea.LeftTop, labelX, y + 6.0, labelW, 18.0));
            composer.AddDropDown(vals, names, selIdx, OnReleaseSelected,
                ElementBounds.Fixed(EnumDialogArea.LeftTop, ddX, y, ddW, 28.0), ModDbBrowserUi.InstallVersionKey);

            // The primary action: vanilla's button, its label bold in the active-button colour.
            string installLabel = installing
                ? Tr.T("Installing...") // tr: on a button while a mod installs; max 13
                : Tr.T("Install"); // tr: button; max 13
            MenuLayout.AddPrimaryButton(composer, installLabel, OnInstallSelected,
                ElementBounds.Fixed(EnumDialogArea.LeftTop, btnX, y, btnW, 28.0).WithFixedPadding(8.0, 2.0),
                ModDbBrowserUi.InstallKey);

            ModRelease selected = sorted[selIdx];
            if (!installing && !ModReleaseRules.IsTaggedFor(selected, running))
            {
                // tr: {0} is the player's game version
                composer.AddStaticText(Tr.T("This version is not tagged for {0}; you will be asked to confirm first.", ModUpdateRules.DisplayLine(running, 20)),
                    CairoFont.WhiteDetailText(),
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, y + 32.0, width, 16.0));
            }
        }

        /// <summary>
        /// The index into <paramref name="sorted"/> of the version the dropdown shows: the one the player
        /// picked (<see cref="selectedVersion"/>) when it is still in the list, else the closest-to-running
        /// default (<see cref="ModReleaseRules.PickDefaultReleaseIndex"/>). Pins <see cref="selectedVersion"/>
        /// to the resolved version so the next compose and the Install click agree.
        /// </summary>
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
            // Recompose so the "not tagged" note tracks the selection; the dropdown keeps its value.
            MarkDirty();
        }

        private bool OnInstallSelected()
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
                BeginInstall(modId, release, ModReleaseRules.IsTaggedFor(release, running));
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not start the selected install.");
                BetterModsModSystem.Logger?.Error(e);
            }

            return true;
        }

        private readonly List<ModDbBrowserLayout.PendingScrollbar> pendingScrollbars =
            new List<ModDbBrowserLayout.PendingScrollbar>();

        private void AfterCompose()
        {
            try
            {
                if (view == View.List && ElementComposer?.GetTextInput(ModDbBrowserUi.SearchKey) is GuiElementTextInput input)
                {
                    // Keep the box showing the current filter across every rebuild (a list-load or a
                    // sort can rebuild while the player has typed), and give it the keyboard back when
                    // the rebuild was the typing itself.
                    if (!string.IsNullOrEmpty(search))
                    {
                        suppressSearchEvent = true;
                        try { input.SetValue(search); }
                        finally { suppressSearchEvent = false; }
                    }

                    if (focusSearchOnce)
                    {
                        focusSearchOnce = false;
                        ElementComposer.FocusElement(input.TabIndex);
                    }
                }

                if (view == View.List)
                {
                    ModDbBrowserLayout.ApplyTagSelection(ElementComposer, selectedTags);
                }

                if (view == View.Detail)
                {
                    ModDbBrowserLayout.SizeScrollbars(ElementComposer, pendingScrollbars);
                    headerOffsets = ModDbBrowserLayout.MeasureHeaderOffsets(ElementComposer, ModDbBrowserUi.BodyKey, detailHeaders);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not finish composing the mod DB browser: {0}", e.Message);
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
                ElementBounds bounds = ElementComposer?.GetRichtext(bodyKey)?.Bounds;
                if (bounds == null) return;

                bounds.fixedY = 0.0 - value;
                bounds.CalcWorldBounds();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not scroll a mod DB browser panel: {0}", e.Message);
            }
        }

        /// <summary>
        /// Scrolls the description panel so the clicked TOC header's measured Y is at the top of the view,
        /// by driving the description scrollbar (which re-fires the scroll callback). Clamped to the
        /// scroll range. A header with no measured offset (not matched in the laid-out text) does nothing.
        /// </summary>
        private void ScrollDescriptionToHeader(int index)
        {
            try
            {
                if (headerOffsets == null || !headerOffsets.TryGetValue(index, out double y)) return;
                if (!(ElementComposer?.GetScrollbar(ModDbBrowserUi.ScrollbarKey) is GuiElementScrollbar scrollbar)) return;

                double content = 0.0;
                if (ElementComposer?.GetRichtext(ModDbBrowserUi.BodyKey) is GuiElementRichtext rt)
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

            // Debounced: do not recompose on each keystroke. RenderToDefaultFramebuffer applies the
            // latest text once the typing pauses (~150 ms), so a burst of keys costs one rebuild.
            searchDebounce.Schedule(text ?? "");
        }

        private void OnSortSelected(string code, bool selected)
        {
            if (int.TryParse(code, out int index)) sortIndex = Math.Clamp(index, 0, ModDbBrowserUi.SortOptions.Length - 1);
            page = 0;
            MarkDirty();
        }

        private void OnSideSelected(string code, bool selected)
        {
            sideFilter = string.IsNullOrWhiteSpace(code) ? null : code;
            page = 0;
            MarkDirty();
        }

        private void OnTypeSelected(string code, bool selected)
        {
            typeFilter = string.IsNullOrWhiteSpace(code) ? null : code;
            page = 0;
            MarkDirty();
        }

        private void OnTagSelected(string code, bool selected)
        {
            if (string.IsNullOrWhiteSpace(code)) return;
            if (selected) selectedTags.Add(code.Trim());
            else selectedTags.Remove(code.Trim());
            page = 0;
            MarkDirty();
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
            MarkDirty();
        }

        private void OnCompatSelected(string code, bool selected)
        {
            bool on = code == "compat";
            if (on) ModDbCompatCatalog.Request();
            compatOn = on;
            page = 0;
            MarkDirty();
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
            MarkDirty();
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
            MarkDirty();
            return true;
        }

        private bool OnBackButton()
        {
            if (view == View.Detail) GoToList();
            else ReturnToParent();
            return true;
        }

        private bool OnPrevPage()
        {
            if (page > 0) { page--; MarkDirty(); }
            return true;
        }

        private bool OnNextPage()
        {
            page++;
            MarkDirty();
            return true;
        }

        private bool OnOpenModPage()
        {
            string modId = detailItem?.PrimaryModId;
            if (string.IsNullOrEmpty(modId)) return true;

            ModPageLinks.Open(modId, url =>
            {
                if (!IsOpened) return;

                switch (ModPageLinks.Classify(url, out string host))
                {
                    case ModPageTrust.Trusted:
                        if (!ModPageLinks.OpenTrusted(url)) BetterModsModSystem.Logger?.Warning("[BetterMods] The mod page was not opened: {0}", url);
                        return;

                    case ModPageTrust.Untrusted:
                        AskToOpenModPage(url, host);
                        return;

                    default:
                        OpenWithGameConfirm(url);
                        return;
                }
            });

            return true;
        }

        private void OnDescriptionLinkClick(LinkTextComponent component)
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
                    MarkDirty();
                    return;
                }

                if (ModBrowseRules.TryParseCommentToggleHref(href, out int commentId))
                {
                    if (!expandedCommentIds.Remove(commentId)) expandedCommentIds.Add(commentId);
                    MarkDirty();
                    return;
                }

                // A description or comment-body link is never one ModPageLinks resolved this session, so
                // Classify returns Untrustable and it goes through the game's own confirm-every-time
                // prompt. A link that does happen to match a trusted resolved mod page opens as that would.
                switch (ModPageLinks.Classify(href, out string host))
                {
                    case ModPageTrust.Trusted:
                        ModPageLinks.OpenTrusted(href);
                        return;

                    case ModPageTrust.Untrusted:
                        AskToOpenModPage(href, host);
                        return;

                    default:
                        OpenWithGameConfirm(href);
                        return;
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not open a description link: {0}", e.Message);
            }
        }

        private void OpenWithGameConfirm(string url)
        {
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    manager.api.Gui.OpenLink(url);
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Warning("[BetterMods] Could not hand a link to the game: {0}", e.Message);
                }
            });
        }

        private void AskToOpenModPage(string url, string host)
        {
            string body = Tr.T("Open this mod page in your browser?") + "\n\n" + VtmlText(url) + "\n\n<font opacity=\"0.6\">" +
                          Tr.T("Always trust {0} opens mod pages on {0} without asking from now on. Remove it from TrustedLinkHosts in bettermods.json to undo.", VtmlText(host)) +
                          "</font>";

            manager.LoadScreen(new GuiScreenBetterModsConfirm(Tr.T("Open mod page"), body, Tr.T("Open"), Tr.T("Always trust {0}", host), choice =>
            {
                try
                {
                    manager.LoadScreen(this);
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not return to the mod DB browser.");
                    BetterModsModSystem.Logger?.Error(e);
                }

                bool opened = choice switch
                {
                    BetterModsConfirmChoice.Confirm => ModPageLinks.OpenOnce(url),
                    BetterModsConfirmChoice.Extra => ModPageLinks.TrustAndOpen(url, host),
                    _ => true
                };

                if (!opened) BetterModsModSystem.Logger?.Warning("[BetterMods] The mod page was not opened: {0}", url);
            }, manager, this, popupKind: PopupKinds.OpenModPage));
        }

        // ---------------------------------------------------------------- install

        private void BeginInstall(string modId, ModRelease release, bool compatible)
        {
            if (release == null || string.IsNullOrWhiteSpace(release.Version)) return;

            if (compatible)
            {
                DoInstall(modId, release.Version);
                return;
            }

            // Not tagged for the running game version: ask first, the same caution the mods screen
            // and the version picker take. Returns to this screen either way.
            string name = ModUpdateRules.DisplayLine(detailItem?.Name ?? modId, 60);
            string target = ModUpdateRules.DisplayLine(release.Version, 30);
            string running = ModUpdateRules.DisplayLine(ModUpdateService.GameVersionChecked, 30);
            string tagged = ModReleaseRules.NewestTag(release);
            string mod = "<strong>" + VtmlText(name) + " " + VtmlText(target) + "</strong>";
            string taggedLine = string.IsNullOrWhiteSpace(tagged)
                // tr: {0} is a mod with its version, {1} a game version
                ? Tr.T("{0} is not tagged for any game version, so it has not been marked as tested on {1} and may not work.", mod, VtmlText(running))
                // tr: {0} is a mod with its version, {1} and {2} are game versions
                : Tr.T("{0} is tagged for game version {1}, not for {2}. It has not been marked as tested on this version and may not work.",
                    mod, "<strong>" + VtmlText(ModUpdateRules.DisplayLine(tagged, 30)) + "</strong>", VtmlText(running));

            string body = taggedLine + "\n\n" +
                          Tr.T("Only the profile you are viewing switches to it; every other profile keeps the version it has.") + "\n\n" +
                          Tr.T("Install it anyway?");

            string version = release.Version;
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                manager.LoadScreen(new GuiScreenBetterModsConfirm(Tr.T("Install a release for another game version?"), body, Tr.T("Install"), confirmed =>
                {
                    try
                    {
                        manager.LoadScreen(this);
                    }
                    catch (Exception e)
                    {
                        BetterModsModSystem.Logger?.Error("[BetterMods] Could not return to the mod DB browser.");
                        BetterModsModSystem.Logger?.Error(e);
                    }

                    if (confirmed) DoInstall(modId, version);
                }, manager, this, PopupKinds.InstallOtherGameVersion));
            });
        }

        private void DoInstall(string modId, string version)
        {
            if (ModUpdateService.IsInstalling)
            {
                status = Tr.T("An install is already running.");
                MarkDirty();
                return;
            }

            // With more than one profile, ask which profile the mod is added to (iteration 3). A single
            // profile installs silently into it, as before.
            List<ModProfile> profiles = ProfileStore.Profiles;
            if (profiles == null || profiles.Count <= 1)
            {
                InstallInto(modId, version, ModsScreenProfileUi.ViewedProfileId);
                return;
            }

            PromptProfile(modId, version, profiles);
        }

        /// <summary>
        /// A profile picker (reusing <see cref="GuiScreenBetterModsConfirm"/> with a clickable body): each
        /// profile is a link that installs into it; the confirm button adds the mod to the profile being
        /// viewed; Cancel/Escape does nothing. Returns here afterward either way.
        /// </summary>
        private void PromptProfile(string modId, string version, List<ModProfile> profiles)
        {
            string viewedId = ModsScreenProfileUi.ViewedProfileId;
            string name = ModUpdateRules.DisplayLine(detailItem?.Name ?? modId, 60);

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            // tr: {0} is a mod with its version
            sb.Append(Tr.T("Which profile should {0} be added to?", "<strong>" + VtmlText(name) + " " + VtmlText(version) + "</strong>")).Append("\n\n")
              .Append(Tr.T("Click a profile below, or add it to the one you are viewing. Every other profile keeps what it has.")).Append("\n\n");
            foreach (ModProfile profile in profiles)
            {
                if (profile == null) continue;
                string label = VtmlText(string.IsNullOrWhiteSpace(profile.Name) ? Tr.T("(unnamed profile)") : profile.Name);
                sb.Append("<a href=\"").Append(ProfileHrefPrefix).Append(profile.Id).Append("\">").Append(label).Append("</a>");
                // tr: after the name of the profile the player is viewing
                if (profile.Id == viewedId) sb.Append("  <font opacity=\"0.6\">").Append(Tr.T("(current)")).Append("</font>");
                sb.Append('\n');
            }

            string body = sb.ToString();
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                manager.LoadScreen(new GuiScreenBetterModsConfirm(
                    Tr.T("Choose a profile"), body,
                    Tr.T("Add to current"), // tr: button; adds the mod to the profile the player is viewing
                    null,
                    choice =>
                    {
                        ReturnFromPicker();
                        if (choice == BetterModsConfirmChoice.Confirm) InstallInto(modId, version, viewedId);
                    },
                    manager, this,
                    popupKind: PopupKinds.ChooseProfile,
                    onBodyLink: link =>
                    {
                        // Deferred: a richtext link click runs inside the confirm composer's mouse walk,
                        // so swapping the screen inline would dispose it mid-iteration.
                        string href = link?.Href;
                        ScreenManager.EnqueueMainThreadTask(() =>
                        {
                            ReturnFromPicker();
                            if (!string.IsNullOrEmpty(href) && href.StartsWith(ProfileHrefPrefix, StringComparison.Ordinal))
                            {
                                InstallInto(modId, version, href.Substring(ProfileHrefPrefix.Length));
                            }
                        });
                    }));
            });
        }

        /// <summary>The private href scheme the profile picker's body links carry (intercepted, never opened as a url).</summary>
        private const string ProfileHrefPrefix = "bmprofile:";

        private void ReturnFromPicker()
        {
            try
            {
                manager.LoadScreen(this);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not return to the mod DB browser from the profile picker.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        private void InstallInto(string modId, string version, string profileId)
        {
            try
            {
                if (ModUpdateService.IsInstalling)
                {
                    status = Tr.T("An install is already running.");
                    MarkDirty();
                    return;
                }

                DependencyRelease release = new DependencyRelease { ModId = modId, Version = version, ExistingKeys = new List<string>() };

                bool started = ModUpdateService.StartDependencyInstall(new[] { release }, profileId, OnInstallFinished);
                status = started
                    ? Tr.T("Installing {0}...", ModUpdateRules.DisplayLine(version, 30))
                    : Tr.T("Could not start the install (the mod config may be unreadable).");

                if (started) manager.api?.Gui.PlaySound("menubutton");
                MarkDirty();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] The mod DB browser install failed to start.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        private void OnInstallFinished(List<DependencyInstallResult> results)
        {
            ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    DependencyInstallResult result = results != null && results.Count > 0 ? results[0] : null;
                    if (result == null)
                    {
                        status = Tr.T("Install finished.");
                    }
                    else if (result.InstalledKey != null)
                    {
                        // tr: {0} is a mod with its version
                        status = Tr.T("Installed {0}. Open the mods list to enable it.", ModUpdateRules.DisplayLine(result.ModId + " " + result.Version, 60));
                    }
                    else
                    {
                        string reason = result.Error?.Local ?? Tr.T("unexpected error");
                        // tr: {0} is a version, {1} the reason
                        status = Tr.T("Could not install {0}: {1}", ModUpdateRules.DisplayLine(result.Version, 30), ModUpdateRules.DisplayLine(reason, 120));
                    }

                    MarkDirty();
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not report a mod DB browser install result.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }

        // ---------------------------------------------------------------- helpers

        private (ModBrowseSort Sort, ModBrowseSortDirection Dir) CurrentSort()
        {
            int index = Math.Clamp(sortIndex, 0, ModDbBrowserUi.SortOptions.Length - 1);
            var option = ModDbBrowserUi.SortOptions[index];
            return (option.Sort, option.Dir);
        }

        /// <summary>The mod ids installed right now, for the list's "installed" marker. Built once per open; empty on failure.</summary>
        private HashSet<string> InstalledIds()
        {
            if (installedIds != null) return installedIds;

            installedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (ModContainer mod in InstalledModScanner.MenuMods(ClientProgram.screenManager, out bool _))
                {
                    string id = InstalledModScanner.ModIdOf(mod);
                    if (!string.IsNullOrEmpty(id)) installedIds.Add(id);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not list installed mods for the browser: {0}", e.Message);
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
                List<ModContainer> mods = new List<ModContainer>(InstalledModScanner.MenuMods(ClientProgram.screenManager, out bool _));
                List<ModVersionGroup> groups = ModGrouping.Build(mods, ModsScreenProfileUi.ViewedProfileId);
                hasUpdateIds = ModUpdateService.ModsWithUpdates(groups);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not work out which mods have updates for the browser: {0}", e.Message);
            }

            return hasUpdateIds;
        }

        private static string VtmlText(string text)
        {
            return ModUpdateRules.DisplayLine(text, 300).Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
