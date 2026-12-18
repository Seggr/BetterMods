using System;
using System.Collections.Generic;
using System.Text;
using BetterMods.Localization;
using BetterMods.Updates;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace BetterMods.Gui
{
    /// <summary>
    /// The mod DB browser's shared LAYOUT: the one copy of the list-row geometry, the row-adder (which
    /// builds a <see cref="GuiElementModRow"/> per visible item), and the detail view's description and
    /// comments panels - each a boxed, scrolling richtext sized correctly after compose. Both
    /// <see cref="GuiScreenModDbBrowser"/> and <see cref="GuiDialogModDbBrowser"/> compose through here
    /// so the two surfaces stay identical; what the controls DO stays with each surface, passed in as
    /// callbacks.
    /// <para>
    /// This is the counterpart to <see cref="ModDbBrowserUi"/>: that file is the shared keys and pure
    /// text builders, this one is the shared element layout. No surface-specific state lives here.
    /// </para>
    /// </summary>
    public static class ModDbBrowserLayout
    {
        /// <summary>One list row's fixed height, unscaled.</summary>
        public const double RowHeight = GuiElementModRow.UnscaledHeight;

        /// <summary>Clear space between rows, unscaled.</summary>
        public const double RowGap = 4.0;

        /// <summary>Vertical pitch of the list, one row plus its gap.</summary>
        public const double RowBlock = RowHeight + RowGap;

        /// <summary>How many rows fit in <paramref name="listAreaUnscaled"/> pixels of list height. At least one.</summary>
        public static int PageSize(double listAreaUnscaled)
        {
            return Math.Max(1, (int)(Math.Max(RowBlock, listAreaUnscaled) / RowBlock));
        }

        /// <summary>
        /// Adds the visible rows top-to-bottom from <paramref name="top"/> (unscaled), each a full-width
        /// <see cref="GuiElementModRow"/> keyed by its page index, firing <paramref name="onOpen"/> for
        /// the row's item when clicked. When <paramref name="onAuthor"/> is given, each row's author name
        /// becomes its own clickable span that fires it with that mod's author (the same author-filter the
        /// detail view uses), taking precedence over the row's open-detail click. Never throws.
        /// </summary>
        public static void AddRows(
            GuiComposer composer, IReadOnlyList<ModListItem> pageItems, HashSet<string> installed,
            double top, double width, Action<ModListItem> onOpen, Action<string> onAuthor = null)
        {
            if (composer == null || pageItems == null) return;

            // While a top-bar dropdown/multiselect popup is open over the list, a row must NOT paint its
            // hover highlight: that highlight is drawn with RenderRectangle, whose z argument is applied
            // raw (no -20000+151 offset), so a hover at z 50 lands ~20000 units in FRONT of the dropdown's
            // list menu (drawn via Render2DTexture at z 310 -> mapped to -19539) and bleeds over it. See
            // NOTES "GUI draw depth". Suppressing the highlight while a popup is open is the fix.
            GuiComposer captured = composer;
            Func<bool> popupOpen = () => AnyBarDropdownOpen(captured);

            double y = top;
            for (int i = 0; i < pageItems.Count; i++)
            {
                ModListItem item = pageItems[i];
                bool isInstalled = item?.PrimaryModId != null && installed != null && installed.Contains(item.PrimaryModId);

                ElementBounds bounds = ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, y, width, RowHeight);
                ModListItem captured2 = item;
                composer.AddInteractiveElement(
                    new GuiElementModRow(composer.Api, bounds, captured2, isInstalled, () => onOpen?.Invoke(captured2), popupOpen, onAuthor),
                    ModDbBrowserUi.RowKey(i));

                y += RowBlock;
            }
        }

        /// <summary>
        /// The element keys of the top-bar dropdowns and the multiselect tags popup, for the hover-suppression
        /// check. The sort and facet controls are all <see cref="GuiElementDropDown"/>; the tags one is the
        /// same element in multi-select mode.
        /// </summary>
        private static readonly string[] BarDropdownKeys =
        {
            ModDbBrowserUi.SortKey, ModDbBrowserUi.SideKey, ModDbBrowserUi.TypeKey,
            ModDbBrowserUi.TagsKey, ModDbBrowserUi.InstalledKey, ModDbBrowserUi.CompatKey
        };

        /// <summary>
        /// True while any top-bar dropdown or the tags multiselect popup is expanded over the list. Used
        /// to suppress the row hover highlight so it cannot bleed above the open popup. Never throws.
        /// </summary>
        internal static bool AnyBarDropdownOpen(GuiComposer composer)
        {
            if (composer == null) return false;
            foreach (string key in BarDropdownKeys)
            {
                try
                {
                    if (composer.GetDropDown(key) is GuiElementDropDown dd && dd.listMenu != null && dd.listMenu.IsOpened) return true;
                }
                catch (Exception)
                {
                    // A missing control is simply not open.
                }
            }

            return false;
        }

        /// <summary>
        /// The detail view's description panel (iteration 3: the left column of the detail view, beside the
        /// comments card): one scrolling richtext holding the rendered description VTML - the screenshots
        /// gallery at the TOP, then the description - or the right loading/missing/failed line. The render
        /// is cached per mod id by <see cref="ModDetailCatalog.DescriptionVtmlOf"/>, so reopening a mod or
        /// recomposing does not re-run the HTML-to-VTML pass. Never throws.
        /// </summary>
        public static void AddDescriptionPanel(
            GuiComposer composer, double left, double width, double top, double visibleHeight,
            string modId, ModDetail detail, ModDetailState state,
            Action<float> onScroll, Action<LinkTextComponent> onLink, List<PendingScrollbar> pending)
        {
            string body;
            if (state == ModDetailState.Loading || state == ModDetailState.NotRequested)
            {
                body = Tr.T("Loading the description...");
            }
            else if (state == ModDetailState.NotOnDb)
            {
                body = Tr.T("The mod DB has no page for this mod.");
            }
            else if (state == ModDetailState.Failed || detail == null)
            {
                body = Tr.T("Could not load this mod's description from the mod DB.");
            }
            else
            {
                // Screenshots-at-top + description, rendered once and cached per mod id; DisplayVtml
                // leaves the (ASCII) tags and urls the cached VTML carries alone.
                body = ModUpdateRules.DisplayVtml(ModDetailCatalog.DescriptionVtmlOf(modId));
                if (string.IsNullOrWhiteSpace(body)) body = Tr.T("This mod has no description.");
            }

            AddScrollPanel(composer, left, width, top, visibleHeight, body,
                ModDbBrowserUi.BodyKey, ModDbBrowserUi.ScrollbarKey, onScroll, onLink, pending);
        }

        /// <summary>
        /// The detail view's clickable header line (iteration 4): the author name as a link (filters the
        /// list to that author), the download/follow counts, and the "Engage In Mod Drama" link (opens the
        /// mod page). Built by <see cref="ModDbBrowserUi.DetailHeaderVtml"/>; the clicks ride
        /// <paramref name="onLink"/>, which the surface intercepts for the private author/drama schemes.
        /// Never throws.
        /// </summary>
        public static void AddDetailHeaderRich(
            GuiComposer composer, double left, double top, double width,
            ModListItem item, ModDetail detail, Action<LinkTextComponent> onLink)
        {
            if (composer == null) return;

            try
            {
                string vtml = ModUpdateRules.DisplayVtml(ModDbBrowserUi.DetailHeaderVtml(item, detail));
                composer.AddRichtext(vtml, CairoFont.WhiteDetailText(),
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, left, top, Math.Max(120.0, width), 20.0),
                    onLink, ModDbBrowserUi.DetailHeaderKey);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not compose the mod DB detail header: {0}", e.Message);
            }
        }

        /// <summary>Unscaled height of the TOC's "Contents" title line.</summary>
        private const double TocTitleHeight = 20.0;

        /// <summary>Unscaled left indent of the TOC entry links relative to the flush-left "Contents" title.</summary>
        private const double TocEntryIndent = 14.0;

        /// <summary>
        /// The detail view's left-hand table-of-contents nav (iteration 5 layout): a bold "Contents" title
        /// anchored flush-left at the TOP of the column (same top as the description panel), then one
        /// clickable link per <paramref name="headers"/> entry (<see cref="ModBrowseRules.TocHref"/>),
        /// indented under the title. The entry list gets a vertical scrollbar ONLY when its content is
        /// taller than the column - a mod with many headers scrolls, a short list shows no scrollbar.
        /// Clicking a link scrolls the description to that header (the surface wires the jump through
        /// <paramref name="onLink"/> and <see cref="MeasureHeaderOffsets"/>); <paramref name="onTocScroll"/>
        /// drives the entry list's own scrollbar (via the surface's ScrollPanel on
        /// <see cref="ModDbBrowserUi.TocBodyKey"/>). The scrollbar, when present, is sized after compose by
        /// <see cref="SizeScrollbars"/> from the <paramref name="pending"/> list. A no-op when there are no
        /// headers. Never throws.
        /// </summary>
        public static void AddTocNav(
            GuiComposer composer, double left, double top, double width, double height,
            IReadOnlyList<ModBrowseRules.DescriptionHeader> headers, Action<LinkTextComponent> onLink,
            Action<float> onTocScroll, List<PendingScrollbar> pending)
        {
            if (composer == null || headers == null || headers.Count == 0) return;

            try
            {
                // The "Contents" title: a flush-left, top-anchored static label (NOT inside the clip, so it
                // never scrolls and sits at the very top of the column, level with the description panel).
                composer.AddStaticText(Tr.T("Contents"), // tr: heading over the list of a description's sections; max 14
                    CairoFont.WhiteSmallText().WithFontSize(15f).WithWeight(Cairo.FontWeight.Bold),
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, left, top, Math.Max(60.0, width), TocTitleHeight));

                // Build the entry links, and a tag-free copy of the same labels for the overflow measurement
                // (GetMultilineTextHeight is VTML-blind, so it must not see the <a href> markup).
                StringBuilder sb = new StringBuilder();
                StringBuilder plain = new StringBuilder();
                for (int i = 0; i < headers.Count; i++)
                {
                    string label = ModUpdateRules.DisplayVtml(ModUpdateRules.DisplayLine(headers[i]?.PlainText ?? "", 40))
                        .Replace("<", "&lt;").Replace(">", "&gt;");
                    if (label.Length == 0) continue;
                    if (sb.Length > 0) { sb.Append('\n'); plain.Append('\n'); }
                    sb.Append("<a href=\"").Append(ModBrowseRules.TocHref(i)).Append("\">").Append(label).Append("</a>");
                    plain.Append(label);
                }

                if (sb.Length == 0) return;

                CairoFont font = CairoFont.WhiteSmallText().WithFontSize(15f).WithLineHeightMultiplier(1.2);

                double listTop = top + TocTitleHeight;
                double listHeight = Math.Max(20.0, height - TocTitleHeight);

                // Estimate the entry list's content height to decide whether a scrollbar is needed. This is a
                // close estimate (see the rough-edge note): it measures the tag-free labels at the indented
                // body width, not the laid-out richtext, so the yes/no overflow decision can be off by about
                // a line right at the boundary.
                double bodyWidthNoBar = Math.Max(40.0, width - TocEntryIndent);
                double contentHeight = listHeight;
                try
                {
                    double scale = RuntimeEnv.GUIScale;
                    if (!(scale > 0.01)) scale = 1.0;
                    contentHeight = composer.Api.Gui.Text.GetMultilineTextHeight(
                        font, plain.ToString(), GuiElement.scaled(bodyWidthNoBar)) / scale;
                }
                catch (Exception)
                {
                    // Treat an unmeasurable list as fitting; at worst the bottom clips with no scrollbar.
                }

                bool overflow = contentHeight > listHeight + 1.0;

                // Reserve a gutter for the scrollbar only when overflowing, so a short list uses the full
                // column width and shows no scrollbar.
                double gutter = overflow ? (GuiElementScrollbar.DefaultScrollbarWidth + 6.0) : 0.0;
                double clipLeft = left + TocEntryIndent;
                double clipWidth = Math.Max(30.0, width - TocEntryIndent - gutter);

                ElementBounds clip = ElementBounds.Fixed(EnumDialogArea.LeftTop, clipLeft, listTop, clipWidth, listHeight);

                if (overflow)
                {
                    // Gate the wheel to this column so it does not steal scrolling from the description
                    // panel (see GuiElementBoundedScrollbar). The region is the TOC list clip.
                    composer.AddInteractiveElement(
                        new GuiElementBoundedScrollbar(composer.Api, onTocScroll, ElementStdBounds.VerticalScrollbar(clip), clip),
                        ModDbBrowserUi.TocScrollbarKey);
                }

                // The entry list richtext lives inside the clip, so its bounds are RELATIVE to the clip:
                // (0, 0) puts it flush at the indented column left and at the top of the list area. Scrolling
                // moves its fixedY negative (SizeScrollbars sizes the bar; the surface's ScrollPanel drives it).
                composer.BeginClip(clip);
                composer.AddRichtext(sb.ToString(), font,
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, 0.0, clipWidth, listHeight), onLink, ModDbBrowserUi.TocBodyKey);
                composer.EndClip();

                if (overflow && pending != null)
                {
                    pending.Add(new PendingScrollbar(ModDbBrowserUi.TocBodyKey, clip, ModDbBrowserUi.TocScrollbarKey));
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not compose the mod DB detail TOC: {0}", e.Message);
            }
        }

        /// <summary>
        /// Maps each header index (into <paramref name="headers"/>) to the unscaled Y offset of that header
        /// within the laid-out description richtext (<paramref name="bodyKey"/>), read from the matching
        /// <see cref="RichTextComponent"/>'s bounds after compose. Scanned in document order (a pointer
        /// advances so a repeated heading word later in the text cannot win), matching a bold component
        /// whose text begins (or is begun by) the header's plain text. The Y is
        /// <c>BoundsPerLine[0].Y / GUIScale</c>, which is the content coordinate the description scrollbar
        /// scrolls in. A header not found is simply absent from the map. Never throws.
        /// </summary>
        public static Dictionary<int, double> MeasureHeaderOffsets(
            GuiComposer composer, string bodyKey, IReadOnlyList<ModBrowseRules.DescriptionHeader> headers)
        {
            Dictionary<int, double> map = new Dictionary<int, double>();
            if (composer == null || headers == null || headers.Count == 0) return map;

            try
            {
                if (!(composer.GetRichtext(bodyKey) is GuiElementRichtext rt) || rt.Components == null) return map;

                double scale = RuntimeEnv.GUIScale;
                if (!(scale > 0.01)) scale = 1.0;

                int ci = 0;
                for (int h = 0; h < headers.Count; h++)
                {
                    string want = headers[h]?.PlainText?.Trim();
                    if (string.IsNullOrEmpty(want)) continue;

                    for (int c = ci; c < rt.Components.Length; c++)
                    {
                        if (!(rt.Components[c] is RichTextComponent tc)) continue;
                        if (tc.BoundsPerLine == null || tc.BoundsPerLine.Length == 0) continue;
                        if (tc.Font == null || tc.Font.FontWeight != Cairo.FontWeight.Bold) continue;

                        string disp = tc.DisplayText?.Trim();
                        if (string.IsNullOrEmpty(disp)) continue;

                        if (want.StartsWith(disp, StringComparison.OrdinalIgnoreCase)
                            || disp.StartsWith(want, StringComparison.OrdinalIgnoreCase))
                        {
                            map[h] = Math.Max(0.0, tc.BoundsPerLine[0].Y / scale);
                            ci = c + 1;
                            break;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not measure the mod DB description headers: {0}", e.Message);
            }

            return map;
        }

        /// <summary>Unscaled height of the comments card header (the count + show/hide toggle line).</summary>
        private const double CommentsHeaderHeight = 22.0;

        /// <summary>Unscaled gap under the comments header and under the Respond button.</summary>
        private const double CommentsHeaderGap = 6.0;

        /// <summary>Unscaled height of the "Respond on mod DB" button in the comments card.</summary>
        private const double RespondButtonHeight = 26.0;

        /// <summary>
        /// The detail view's read-only comments CARD - iteration 3's right-hand column, beside the
        /// description. The card fills the column (<paramref name="left"/>, <paramref name="width"/>,
        /// <paramref name="top"/>, <paramref name="columnHeight"/>). Its header is always a clickable
        /// richtext: the count plus a "[show]"/"[hide]" toggle riding the richtext onLink mechanism
        /// (<see cref="ModBrowseRules.PanelToggleHref"/>, which the surface intercepts before any
        /// browser-open). Collapsed (<paramref name="panelExpanded"/> false) the header is all there is;
        /// expanded it is joined by an optional "Respond on mod DB" button (only when
        /// <paramref name="onRespond"/> is non-null) and a scrolling richtext of the comments, newest
        /// first, as a conversation (<see cref="ModBrowseRules.BuildCommentsVtml"/>): each with a coloured
        /// author header and timestamp, longer ones collapsed to a preview with their own "[more]"/
        /// "[less]" toggle unless in <paramref name="expandedCommentIds"/>. Authors are named from the
        /// per-mod scrape (<see cref="ModCommentAuthorCatalog"/>), falling back to "User #&lt;id&gt;".
        /// Keyed on the item's asset id. Never throws.
        /// <para>Neither surface shows it any more, so its words are English only.</para>
        /// </summary>
        public static void AddCommentsPanel(
            GuiComposer composer, double left, double width, double top, double columnHeight,
            ModListItem detailItem, bool panelExpanded, IReadOnlyCollection<int> expandedCommentIds,
            ActionConsumable onRespond, Action<float> onScroll, Action<LinkTextComponent> onLink,
            List<PendingScrollbar> pending)
        {
            int assetId = detailItem?.AssetId ?? 0;
            ModCommentsState state = assetId > 0 ? ModCommentsCatalog.StateOf(assetId) : ModCommentsState.Loaded;
            IReadOnlyList<ModComment> comments = assetId > 0 ? ModCommentsCatalog.CommentsOf(assetId) : null;
            int loaded = comments?.Count ?? 0;
            int serverTotal = Math.Max(loaded, detailItem?.Comments ?? 0);

            // The header is a clickable richtext (label + toggle link), not static text, so the whole
            // card can collapse and expand through the same onLink path the comments use.
            string label = assetId > 0 ? ModDbBrowserUi.CommentsLabel(state, loaded, serverTotal) : "Comments";
            string toggle = panelExpanded ? "[hide]" : "[show]";
            string headerVtml = EscapeVtml(ModUpdateRules.DisplayVtml(label))
                                + "  <a href=\"" + ModBrowseRules.PanelToggleHref + "\">" + toggle + "</a>";

            composer.AddRichtext(headerVtml, CairoFont.WhiteSmallishText().WithWeight(Cairo.FontWeight.Bold),
                ElementBounds.Fixed(EnumDialogArea.LeftTop, left, top, Math.Max(120.0, width), CommentsHeaderHeight),
                onLink, ModDbBrowserUi.CommentsLabelKey);

            // Collapsed: just the header line, so the player can expand the card when they want it.
            if (!panelExpanded) return;

            double y = top + CommentsHeaderHeight + CommentsHeaderGap;
            if (onRespond != null)
            {
                composer.AddSmallButton("Respond on mod DB", onRespond,
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, left, y, Math.Min(width, 170.0), RespondButtonHeight).WithFixedPadding(6.0, 1.0),
                    EnumButtonStyle.Normal, ModDbBrowserUi.RespondKey);
                y += RespondButtonHeight + CommentsHeaderGap;
            }

            string body;
            if (assetId <= 0)
            {
                body = "This mod carries no asset id, so its comments cannot be shown.";
            }
            else if (state == ModCommentsState.Loaded && loaded > 0)
            {
                IReadOnlyDictionary<int, string> names = ModCommentAuthorCatalog.NamesOf(assetId);
                body = ModUpdateRules.DisplayVtml(ModBrowseRules.BuildCommentsVtml(comments, names, expandedCommentIds));
                if (string.IsNullOrWhiteSpace(body)) body = ModDbBrowserUi.CommentsPlaceholder(state);
            }
            else
            {
                body = ModDbBrowserUi.CommentsPlaceholder(state);
            }

            double panelHeight = Math.Max(40.0, top + columnHeight - y);
            AddScrollPanel(composer, left, width, y, panelHeight, body,
                ModDbBrowserUi.CommentsBodyKey, ModDbBrowserUi.CommentsScrollbarKey, onScroll, onLink, pending);
        }

        /// <summary>Escapes the two characters VTML's tokenizer would mis-read (<c>&lt;</c>, <c>&gt;</c>) in a plain run.</summary>
        private static string EscapeVtml(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("<", "&lt;").Replace(">", "&gt;");
        }

        /// <summary>
        /// A boxed, scrolling richtext panel: inset, scrollbar, clip and the rich text. The scrollbar is
        /// NOT sized here - the richtext's real height is only known after compose, so the caller calls
        /// <see cref="SizeScrollbars"/> once the composer is composed, passing the same
        /// <paramref name="pending"/> list this appends to. Never throws.
        /// </summary>
        private static void AddScrollPanel(
            GuiComposer composer, double left, double width, double top, double visibleHeight, string body,
            string bodyKey, string scrollbarKey, Action<float> onScroll, Action<LinkTextComponent> onLink,
            List<PendingScrollbar> pending)
        {
            CairoFont font = CairoFont.WhiteSmallText().WithFontSize(16f).WithLineHeightMultiplier(1.25);
            double bodyWidth = Math.Max(120.0, width - 40.0);

            ElementBounds insetBounds = ElementBounds.Fixed(EnumDialogArea.LeftTop, left, top, bodyWidth + 6.0, visibleHeight);
            // The richtext lives inside the clip, so its bounds are RELATIVE to the clip: fixedX 0 puts the
            // body flush at the panel's left (matching the inset), not offset a second time by `left` - the
            // old fixedX of `left` double-counted the column offset and indented the text far to the right.
            // Initial body height is just a placeholder; the real VTML-aware height is applied in
            // SizeScrollbars (which also regenerates the richtext texture at that height).
            ElementBounds bodyBounds = ElementBounds.Fixed(0.0, 0.0, bodyWidth, visibleHeight);
            ElementBounds clipBounds = ElementBounds.Fixed(left, top + 3.0, bodyWidth, visibleHeight - 6.0);

            composer.AddInset(insetBounds);
            // Gate the wheel to this panel's region (its clip) so each scrolling panel - description,
            // comments, TOC - only scrolls when the pointer is over it (see GuiElementBoundedScrollbar).
            composer.AddInteractiveElement(
                new GuiElementBoundedScrollbar(composer.Api, onScroll, ElementStdBounds.VerticalScrollbar(insetBounds), clipBounds),
                scrollbarKey);
            composer.BeginClip(clipBounds);
            composer.AddRichtext(body, font, bodyBounds, onLink, bodyKey);
            composer.EndClip();

            pending.Add(new PendingScrollbar(bodyKey, clipBounds, scrollbarKey));
        }

        /// <summary>
        /// Sizes each pending panel's scrollbar from the richtext's ACTUAL laid-out height, read after
        /// compose. The normal compose path (<c>GuiElementRichtext.Compose</c>) never recomputes the
        /// content height - it sizes its texture from the bounds it was given - so a
        /// <c>GetMultilineTextHeight</c> guess (which is VTML-blind) both truncated the texture and left
        /// the scroll range short, so the last comment never scrolled fully into view. Calling
        /// <c>RecomposeText</c> recomputes the real height AND regenerates a full-height texture; the
        /// scrollbar is then sized from that true height. Never throws; falls back to the placeholder
        /// height on any failure. Call from the surface's AfterCompose with the list this run filled.
        /// </summary>
        public static void SizeScrollbars(GuiComposer composer, List<PendingScrollbar> pending)
        {
            if (composer == null || pending == null) return;

            foreach (PendingScrollbar panel in pending)
            {
                try
                {
                    if (panel.Clip == null) continue;
                    panel.Clip.CalcWorldBounds();
                    double clipHeight = panel.Clip.fixedHeight;
                    double bodyHeight = clipHeight;

                    if (composer.GetRichtext(panel.BodyKey) is GuiElementRichtext richtext)
                    {
                        richtext.RecomposeText();
                        richtext.Bounds.CalcWorldBounds();
                        double real = richtext.Bounds.fixedHeight;
                        if (real > 0.0) bodyHeight = Math.Max(clipHeight, real);
                    }

                    composer.GetScrollbar(panel.ScrollbarKey)?.SetHeights((float)clipHeight, (float)bodyHeight);
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Warning("[BetterMods] Could not size a mod DB browser scroll panel: {0}", e.Message);
                }
            }
        }

        // ---------------------------------------------------------------- shared top bar (search + sort + filters)

        /// <summary>One control row's height, unscaled (search box, dropdowns and the Clear button).</summary>
        private const double BarRowHeight = 30.0;

        /// <summary>Vertical gap between the two bar rows and before the list, unscaled.</summary>
        private const double BarRowGap = 8.0;

        /// <summary>
        /// Everything the shared top bar needs from a surface: the active list (for the facet
        /// dropdowns' options), the current control state, and a callback per control. Both surfaces
        /// fill one of these and hand it to <see cref="AddTopBar"/> so the bar is composed in exactly
        /// one place. The callbacks mutate the surface's own state and recompose.
        /// </summary>
        public sealed class TopBarSpec
        {
            /// <summary>Unscaled left/top origin and width within the composer.</summary>
            public double Left;
            public double Top;
            public double Width;

            /// <summary>The list the facet dropdowns draw their distinct side/type/tag options from (the active list, compat or full). May be null while loading.</summary>
            public IReadOnlyList<ModListItem> Items;

            public string Search;
            public Action<string> OnSearch;

            public int SortIndex;
            public SelectionChangedDelegate OnSort;

            public string Side;
            public SelectionChangedDelegate OnSide;

            public string Type;
            public SelectionChangedDelegate OnType;

            public IReadOnlyCollection<string> SelectedTags;
            public SelectionChangedDelegate OnTags;

            public ModBrowseRules.ModInstalledFilter Installed;
            public SelectionChangedDelegate OnInstalled;

            public bool CompatOn;
            public bool CompatEnabled;
            public SelectionChangedDelegate OnCompat;

            public ActionConsumable OnClear;

            public string CountText;
        }

        /// <summary>
        /// Composes the search box, the sort dropdown, the facet filter dropdowns (side, type, tags,
        /// installed, compatible) and the Clear-filters button into a tidy two-row bar, with the count
        /// right-aligned on the first row. The filter row flows left to right and wraps to further rows
        /// when the width runs out. Returns the unscaled Y where the list should start (just below the
        /// bar). Never throws; on any failure it returns a sane fallback list top.
        /// </summary>
        public static double AddTopBar(GuiComposer composer, TopBarSpec s)
        {
            double row1 = s.Top;
            double listTop = s.Top + 2.0 * (BarRowHeight + BarRowGap);
            if (composer == null || s == null) return listTop;

            try
            {
                CairoFont labelFont = CairoFont.WhiteDetailText();

                // Row 1: search box, sort dropdown, count.
                double searchWidth = Math.Min(s.Width * 0.42, 300.0);
                composer.AddTextInput(
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, s.Left, row1, searchWidth, BarRowHeight),
                    s.OnSearch, CairoFont.TextInput(), ModDbBrowserUi.SearchKey);

                double sortLabelX = s.Left + searchWidth + 12.0;
                // tr: label before a dropdown; max 7
                composer.AddStaticText(BarLabel(Tr.T("Sort"), labelFont, 42.0), labelFont,
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, sortLabelX, row1 + 6.0, 42.0, 18.0));

                double sortX = sortLabelX + 46.0;
                double sortWidth = 180.0;
                string[] sortNames = new string[ModDbBrowserUi.SortOptions.Length];
                string[] sortVals = new string[ModDbBrowserUi.SortOptions.Length];
                for (int i = 0; i < ModDbBrowserUi.SortOptions.Length; i++)
                {
                    sortVals[i] = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    sortNames[i] = ModDbBrowserUi.SortOptionLabel(ModDbBrowserUi.SortOptions[i].Sort);
                }

                int sortIdx = Math.Clamp(s.SortIndex, 0, sortVals.Length - 1);
                composer.AddDropDown(sortVals, sortNames, sortIdx, s.OnSort,
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, sortX, row1, sortWidth, BarRowHeight), ModDbBrowserUi.SortKey);

                double countX = sortX + sortWidth + 12.0;
                double countWidth = Math.Max(40.0, s.Left + s.Width - countX);
                composer.AddStaticText(s.CountText ?? "", CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Right),
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, countX, row1 + 6.0, countWidth, 18.0), ModDbBrowserUi.CountKey);

                // Row 2+: the facet filters, flowing left to right and wrapping.
                double x = s.Left;
                double y = row1 + BarRowHeight + BarRowGap;
                double right = s.Left + s.Width;

                // Side.
                BuildFacet(s.Items, true, s.Side, out string[] sideVals, out string[] sideNames, out int sideIdx);
                // tr: label before a dropdown: mods for the client, the server or both; max 7
                AddLabeledDropDown(composer, labelFont, Tr.T("Side"), 44.0, sideVals, sideNames, sideIdx, s.OnSide,
                    ModDbBrowserUi.SideKey, 120.0, ref x, ref y, right, s.Left);

                // Type.
                BuildFacet(s.Items, false, s.Type, out string[] typeVals, out string[] typeNames, out int typeIdx);
                // tr: label before a dropdown: mod, external tool, theme; max 7
                AddLabeledDropDown(composer, labelFont, Tr.T("Type"), 44.0, typeVals, typeNames, typeIdx, s.OnType,
                    ModDbBrowserUi.TypeKey, 140.0, ref x, ref y, right, s.Left);

                // Tags (multi-select, OR). -1 selects nothing; the surface re-applies the live selection
                // after compose via ApplyTagSelection.
                List<string> tagList = ModBrowseRules.DistinctTags(s.Items);
                string[] tagVals = tagList.ToArray();
                // tr: label before a dropdown; max 7
                AddLabeledMultiDropDown(composer, labelFont, Tr.T("Tags"), 44.0, tagVals, tagVals, s.OnTags,
                    ModDbBrowserUi.TagsKey, 150.0, ref x, ref y, right, s.Left);

                // Installed / has update / not installed.
                string[] instVals = { "all", "installed", "update", "notinstalled" };
                string[] instNames =
                {
                    ModDbBrowserUi.InstalledName(ModBrowseRules.ModInstalledFilter.All),
                    ModDbBrowserUi.InstalledName(ModBrowseRules.ModInstalledFilter.InstalledOnly),
                    ModDbBrowserUi.InstalledName(ModBrowseRules.ModInstalledFilter.HasUpdateOnly),
                    ModDbBrowserUi.InstalledName(ModBrowseRules.ModInstalledFilter.NotInstalledOnly)
                };
                int instIdx = s.Installed == ModBrowseRules.ModInstalledFilter.InstalledOnly ? 1
                            : s.Installed == ModBrowseRules.ModInstalledFilter.HasUpdateOnly ? 2
                            : s.Installed == ModBrowseRules.ModInstalledFilter.NotInstalledOnly ? 3 : 0;
                // tr: label before a dropdown: all mods, installed only...; max 8
                AddLabeledDropDown(composer, labelFont, Tr.T("Show"), 48.0, instVals, instNames, instIdx, s.OnInstalled,
                    ModDbBrowserUi.InstalledKey, 150.0, ref x, ref y, right, s.Left);

                // Compatible with my game version. When the game-version query failed, the toggle is
                // replaced by a plain "n/a" note so no dead control is left behind.
                if (s.CompatEnabled)
                {
                    string[] cmpVals = { "all", "compat" };
                    string[] cmpNames =
                    {
                        Tr.T("Any game version"), // tr: which mods to show; max 18
                        Tr.T("Compatible only") // tr: only mods for the player's game version; max 18
                    };
                    int cmpIdx = s.CompatOn ? 1 : 0;
                    // tr: label before a dropdown: any game version, compatible only; max 8
                    AddLabeledDropDown(composer, labelFont, Tr.T("Game"), 48.0, cmpVals, cmpNames, cmpIdx, s.OnCompat,
                        ModDbBrowserUi.CompatKey, 160.0, ref x, ref y, right, s.Left);
                }
                else
                {
                    WrapIfNeeded(ref x, ref y, right, s.Left, 160.0);
                    // tr: the filter for compatible mods is not available; max 24
                    composer.AddStaticText(Tr.T("Compat: n/a"), labelFont,
                        ElementBounds.Fixed(EnumDialogArea.LeftTop, x, y + 6.0, 160.0, 18.0));
                    x += 160.0 + 14.0;
                }

                // Clear filters.
                double clearW = 110.0;
                WrapIfNeeded(ref x, ref y, right, s.Left, clearW);
                // tr: button; max 15
                composer.AddSmallButton(Tr.T("Clear filters"), s.OnClear,
                    ElementBounds.Fixed(EnumDialogArea.LeftTop, x, y, clearW, BarRowHeight).WithFixedPadding(6.0, 2.0),
                    EnumButtonStyle.Normal, ModDbBrowserUi.ClearKey);

                return y + BarRowHeight + BarRowGap;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not compose the mod DB browser top bar: {0}", e.Message);
                return listTop;
            }
        }

        private static void BuildFacet(
            IReadOnlyList<ModListItem> items, bool side, string current,
            out string[] values, out string[] names, out int selectedIndex)
        {
            List<string> distinct = side ? ModBrowseRules.DistinctSides(items) : ModBrowseRules.DistinctTypes(items);
            values = new string[distinct.Count + 1];
            names = new string[distinct.Count + 1];
            values[0] = "";
            names[0] = side
                ? Tr.T("All sides") // tr: mods for the client, the server or both; max 12
                : Tr.T("All types"); // tr: mods, external tools, themes; max 15

            selectedIndex = 0;
            for (int i = 0; i < distinct.Count; i++)
            {
                values[i + 1] = distinct[i];
                names[i + 1] = side ? ModDbBrowserUi.SideDisplay(distinct[i]) : ModDbBrowserUi.TypeDisplay(distinct[i]);
                if (!string.IsNullOrWhiteSpace(current) && string.Equals(distinct[i], current, StringComparison.OrdinalIgnoreCase))
                {
                    selectedIndex = i + 1;
                }
            }
        }

        /// <summary>
        /// A label in front of a control, cut to its fixed room of <paramref name="width"/> (unscaled) plus the
        /// 4 before the control: a longer one, which only a translation is, would be drawn under it.
        /// </summary>
        internal static string BarLabel(string label, CairoFont font, double width)
        {
            return ModCellLayout.Elide(label, font, GuiElement.scaled(width + 4.0));
        }

        private static void AddLabeledDropDown(
            GuiComposer composer, CairoFont labelFont, string label, double labelWidth,
            string[] values, string[] names, int selectedIndex, SelectionChangedDelegate onSel,
            string key, double ddWidth, ref double x, ref double y, double right, double left)
        {
            double unitWidth = labelWidth + 4.0 + ddWidth;
            WrapIfNeeded(ref x, ref y, right, left, unitWidth);

            composer.AddStaticText(BarLabel(label, labelFont, labelWidth), labelFont,
                ElementBounds.Fixed(EnumDialogArea.LeftTop, x, y + 6.0, labelWidth, 18.0));
            composer.AddDropDown(values, names, Math.Clamp(selectedIndex, 0, Math.Max(0, values.Length - 1)), onSel,
                ElementBounds.Fixed(EnumDialogArea.LeftTop, x + labelWidth + 4.0, y, ddWidth, BarRowHeight), key);

            x += unitWidth + 14.0;
        }

        private static void AddLabeledMultiDropDown(
            GuiComposer composer, CairoFont labelFont, string label, double labelWidth,
            string[] values, string[] names, SelectionChangedDelegate onSel,
            string key, double ddWidth, ref double x, ref double y, double right, double left)
        {
            double unitWidth = labelWidth + 4.0 + ddWidth;
            WrapIfNeeded(ref x, ref y, right, left, unitWidth);

            composer.AddStaticText(BarLabel(label, labelFont, labelWidth), labelFont,
                ElementBounds.Fixed(EnumDialogArea.LeftTop, x, y + 6.0, labelWidth, 18.0));
            composer.AddMultiSelectDropDown(values, names, -1, onSel,
                ElementBounds.Fixed(EnumDialogArea.LeftTop, x + labelWidth + 4.0, y, ddWidth, BarRowHeight), key);

            x += unitWidth + 14.0;
        }

        private static void WrapIfNeeded(ref double x, ref double y, double right, double left, double unitWidth)
        {
            if (x > left && x + unitWidth > right)
            {
                x = left;
                y += BarRowHeight + BarRowGap;
            }
        }

        /// <summary>
        /// Re-applies the live tag selection to the multi-select tags dropdown after compose (the
        /// control is composed with nothing selected, since its constructor takes a single index). Call
        /// from the surface's AfterCompose. Never throws.
        /// </summary>
        public static void ApplyTagSelection(GuiComposer composer, IReadOnlyCollection<string> selectedTags)
        {
            try
            {
                if (composer == null || selectedTags == null || selectedTags.Count == 0) return;
                if (!(composer.GetDropDown(ModDbBrowserUi.TagsKey) is GuiElementDropDown dropdown)) return;

                List<string> values = new List<string>(selectedTags.Count);
                foreach (string tag in selectedTags)
                {
                    if (!string.IsNullOrWhiteSpace(tag)) values.Add(tag);
                }

                if (values.Count > 0) dropdown.SetSelectedValue(values.ToArray());
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not restore the mod DB browser tag selection: {0}", e.Message);
            }
        }

        /// <summary>One scroll panel awaiting its post-compose scrollbar sizing.</summary>
        public sealed class PendingScrollbar
        {
            public readonly string BodyKey;
            public readonly ElementBounds Clip;
            public readonly string ScrollbarKey;

            public PendingScrollbar(string bodyKey, ElementBounds clip, string scrollbarKey)
            {
                BodyKey = bodyKey;
                Clip = clip;
                ScrollbarKey = scrollbarKey;
            }
        }

        /// <summary>
        /// A keystroke debounce for the search box: each change reschedules a single fire a short delay
        /// later, so a burst of typing recomposes the list once, when the typing pauses, not on every
        /// keystroke. Polled each frame by the surface's render hook (both surfaces already tick there).
        /// </summary>
        public sealed class SearchDebounce
        {
            private readonly long delayMs;
            private string pending;
            private long dueTick;
            private bool active;

            public SearchDebounce(long delayMs = 150)
            {
                this.delayMs = delayMs;
            }

            /// <summary>Supersedes any pending fire with <paramref name="text"/>, due <c>delayMs</c> from now.</summary>
            public void Schedule(string text)
            {
                pending = text ?? "";
                dueTick = Environment.TickCount64 + delayMs;
                active = true;
            }

            /// <summary>Drops any pending fire without firing it.</summary>
            public void Cancel() => active = false;

            /// <summary>True once per scheduled change, when its delay has elapsed; hands back the latest text.</summary>
            public bool TryFire(out string text)
            {
                text = null;
                if (!active || Environment.TickCount64 < dueTick) return false;

                active = false;
                text = pending;
                return true;
            }
        }
    }
}
