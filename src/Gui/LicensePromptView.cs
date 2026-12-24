using System;
using System.Collections.Generic;
using BetterMods.Licensing;
using BetterMods.Localization;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace BetterMods.Gui
{
    /// <summary>
    /// What a license prompt shows, and its layout, for the main menu's window
    /// (<see cref="GuiScreenLicensePrompt"/>) and the dialog in a world (<see cref="GuiDialogLicensePrompt"/>):
    /// which mod and what declining means, the license texts in scrolling pages, and the buttons - Decline
    /// left, Accept right, none of them focused or preselected.
    /// </summary>
    internal sealed class LicensePromptView
    {
        private const string BodyKey = "bettermods-license-body";
        private const string ScrollbarKey = "scrollbar";

        private const double PreferredWidth = 700.0;
        private const double MinWidth = 320.0;
        private const double PreferredBodyHeight = 460.0;
        private const double MinBodyHeight = 80.0;
        private const double ScrollbarGutter = 40.0;
        private const double HeadingHeight = 24.0;
        private const double RowHeight = 34.0;
        private const double Gap = 10.0;
        private const double ButtonPadX = 10.0;
        private const double ButtonSpacing = 12.0;

        private const float FontSize = 15f;
        private const double LineHeight = 1.2;

        private readonly LicensePromptKind kind;
        private readonly string header;
        private readonly List<LicensePage> pages;
        private readonly double scale;
        private readonly double headerHeight;
        private readonly double bodyHeight;
        private int page;

        private ElementBounds bodyBounds;
        private ElementBounds clipBounds;

        /// <param name="info">The license.</param>
        /// <param name="kind">Why it is asked about.</param>
        /// <param name="number">Which one of <paramref name="total"/> this is, from 1.</param>
        /// <param name="total">How many there are to answer.</param>
        /// <param name="changed">The player accepted another license of this mod before.</param>
        /// <param name="windowWidth">The game window's width, in pixels.</param>
        /// <param name="windowHeight">The game window's height, in pixels.</param>
        public LicensePromptView(LicenseInfo info, LicensePromptKind kind, int number, int total, bool changed, int windowWidth, int windowHeight)
        {
            this.kind = kind;
            Title = LicensePromptText.Title(number, total);
            header = LicensePromptText.HeaderVtml(info, kind, changed);

            scale = RuntimeEnv.GUIScale;
            if (!(scale > 0.01)) scale = 1.0;

            // Room for the window's margins, its title and, in a world, the title bar.
            double maxWidth = windowWidth / scale - 2.0 * GuiStyle.ElementToDialogPadding - 40.0;
            double maxHeight = windowHeight / scale - 2.0 * GuiStyle.ElementToDialogPadding - 90.0;

            Width = Math.Max(MinWidth, Math.Min(PreferredWidth, maxWidth));
            headerHeight = new TextDrawUtil().GetMultilineTextHeight(HeaderFont(), Plain(header), GuiElement.scaled(Width)) / scale + 6.0;

            double around = headerHeight + Gap + HeadingHeight + Gap + 6.0 + RowHeight + Gap + RowHeight;
            bodyHeight = Math.Max(MinBodyHeight, Math.Min(PreferredBodyHeight, maxHeight - around));
            Height = around + bodyHeight;

            // Half of what the largest texture holds: the lines are counted by average character widths.
            int maxLines = (int)(ClippedList.MaxContentHeight(scale) / (FontSize * LineHeight) / 2.0);
            int columns = (int)(LicensePromptText.Columns * (BodyWidth / (PreferredWidth - ScrollbarGutter)));
            pages = LicensePromptText.Pages(info, columns, Math.Min(LicensePromptText.MaxLines, maxLines));
        }

        public string Title { get; }

        /// <summary>Unscaled, without the window's own title and padding.</summary>
        public double Width { get; }

        public double Height { get; }

        private double BodyWidth => Width - ScrollbarGutter;

        /// <summary>Adds everything below the title, from <paramref name="top"/> on, to an open composer.</summary>
        /// <param name="composer">The composer, inside its dialog background.</param>
        /// <param name="top">Unscaled height taken by the title.</param>
        /// <param name="answer">Called with the player's answer.</param>
        /// <param name="recompose">Builds the window again, for another page. Never called inside a click.</param>
        public void AddTo(GuiComposer composer, double top, Action<LicenseAnswer> answer, Action recompose)
        {
            LicensePage shown = pages[page];
            double y = top;

            composer.AddRichtext(header, HeaderFont(), ElementBounds.Fixed(0.0, y, Width, headerHeight));
            y += headerHeight + Gap;

            composer.AddRichtext("<strong>" + shown.Heading + "</strong>", HeaderFont(), ElementBounds.Fixed(0.0, y, Width, HeadingHeight));
            y += HeadingHeight + Gap;

            // As in GuiScreenBetterModsConfirm: the clip is a copy taken before the text grows its own bounds.
            bodyBounds = ElementBounds.Fixed(0.0, 0.0, BodyWidth, bodyHeight);
            ElementBounds insetBounds = bodyBounds.ForkBoundingParent(3.0, 3.0, 3.0, 3.0);
            insetBounds.fixedY = y;
            clipBounds = bodyBounds.CopyOffsetedSibling();

            composer.AddInset(insetBounds)
                .AddVerticalScrollbar(value => OnScroll(composer, value), ElementStdBounds.VerticalScrollbar(insetBounds), ScrollbarKey)
                .BeginClip(clipBounds)
                .AddRichtext(shown.Body, BodyFont(), bodyBounds, BodyKey)
                .EndClip();
            y += bodyHeight + 6.0 + Gap;

            if (pages.Count > 1) AddPageRow(composer, y, recompose);
            y += RowHeight;

            AddButtonRow(composer, y, answer);
        }

        /// <summary>After <c>Compose</c>: the text has its real height now.</summary>
        public void AfterCompose(GuiComposer composer)
        {
            clipBounds.CalcWorldBounds();
            composer.GetScrollbar(ScrollbarKey)?.SetHeights((float)clipBounds.fixedHeight, (float)bodyBounds.fixedHeight);
        }

        private void AddPageRow(GuiComposer composer, double y, Action recompose)
        {
            string previous = Tr.T("Previous page");
            string next = Tr.T("Next page");

            if (page > 0)
            {
                composer.AddSmallButton(previous, () => Turn(-1, recompose), ButtonAt(0.0, y, EnumDialogArea.LeftFixed));
            }

            CairoFont font = CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Center);
            composer.AddStaticText(Tr.T("Page {0} of {1}", page + 1, pages.Count), font, ElementBounds.Fixed(0.0, y + 6.0, Width, RowHeight));

            if (page < pages.Count - 1)
            {
                composer.AddSmallButton(next, () => Turn(1, recompose), ButtonAt(0.0, y, EnumDialogArea.RightFixed));
            }
        }

        private void AddButtonRow(GuiComposer composer, double y, Action<LicenseAnswer> answer)
        {
            string decline = Tr.T("Decline"); // tr: button: do not accept a license
            string close = LicensePromptText.CloseLabel(kind);
            string accept = Tr.T("Accept"); // tr: button: accept a license

            composer.AddSmallButton(decline, () => Click(answer, LicenseAnswer.Decline), ButtonAt(0.0, y, EnumDialogArea.LeftFixed));
            if (close != null)
            {
                // Beside Decline, far from Accept.
                composer.AddSmallButton(close, () => Click(answer, LicenseAnswer.Closed),
                    ButtonAt(ButtonWidth(decline) + ButtonSpacing, y, EnumDialogArea.LeftFixed));
            }

            composer.AddSmallButton(accept, () => Click(answer, LicenseAnswer.Accept), ButtonAt(0.0, y, EnumDialogArea.RightFixed));
        }

        private static ElementBounds ButtonAt(double x, double y, EnumDialogArea side)
        {
            return ElementBounds.Fixed(side, x, y, 0.0, 0.0).WithFixedPadding(ButtonPadX, 4.0);
        }

        private static bool Click(Action<LicenseAnswer> answer, LicenseAnswer choice)
        {
            answer(choice);
            return true;
        }

        private bool Turn(int by, Action recompose)
        {
            page = Math.Clamp(page + by, 0, pages.Count - 1);

            // This click is still being handed around the composer that is about to be replaced.
            Vintagestory.Client.ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    recompose();
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not turn the page of a license.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
            return true;
        }

        private void OnScroll(GuiComposer composer, float value)
        {
            bodyBounds.fixedY = 0.0 - value;
            bodyBounds.CalcWorldBounds();
        }

        private static CairoFont HeaderFont() => CairoFont.WhiteSmallText();

        private static CairoFont BodyFont() => CairoFont.WhiteSmallText().WithFontSize(FontSize).WithLineHeightMultiplier(LineHeight);

        private static string Plain(string vtml) => vtml.Replace("<strong>", "").Replace("</strong>", "").Replace("&lt;", "<").Replace("&gt;", ">");

        /// <summary>A small button's outer width, unscaled, as it sizes itself.</summary>
        private double ButtonWidth(string text)
        {
            return CairoFont.SmallButtonText().GetTextExtents(text).Width / scale + 1.0 + 2.0 * ButtonPadX;
        }
    }
}
