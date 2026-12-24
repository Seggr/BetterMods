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
    /// which mod and what declining means, the license texts in scrolling pages with a button for each text, and
    /// the buttons - Decline left, Accept right, none of them focused or preselected. Accept stays inactive, and
    /// says why, until every text was opened (<see cref="LicenseReading"/>).
    /// </summary>
    internal sealed class LicensePromptView
    {
        private const string BodyKey = "bettermods-license-body";
        private const string ScrollbarKey = "scrollbar";
        private const string AcceptKey = "bettermods-license-accept";

        private const double PreferredWidth = 700.0;
        private const double MinWidth = 320.0;
        private const double ScrollbarGutter = 40.0;
        private const double HeadingHeight = LicensePromptLayout.HeadingHeight;
        private const double RowHeight = LicensePromptLayout.RowHeight;
        private const double Gap = LicensePromptLayout.Gap;
        private const double ButtonPadX = 10.0;
        private const double ButtonSpacing = 12.0;

        private const float FontSize = 15f;
        private const double LineHeight = 1.2;

        private readonly LicensePromptKind kind;
        private readonly string header;
        private readonly List<LicensePage> pages;
        private readonly LicenseReading reading;
        private readonly double scale;
        private readonly LicensePromptLayout layout;
        private readonly LongWordBreaks plainBreaks;
        private readonly LongWordBreaks boldBreaks;

        /// <summary>The rows with a button for each text, with two texts, and the line that says why Accept is inactive.</summary>
        private readonly double openHeight;
        private readonly double blockedHeight;

        private ElementBounds bodyBounds;
        private ElementBounds clipBounds;

        /// <param name="info">The license.</param>
        /// <param name="texts">Its texts, as the player gets to see them.</param>
        /// <param name="kind">Why it is asked about.</param>
        /// <param name="number">Which one of <paramref name="total"/> this is, from 1.</param>
        /// <param name="total">How many there are to answer.</param>
        /// <param name="changed">The player accepted another license of this mod before.</param>
        /// <param name="dependents">The names of the mods that are switched off with it when it is declined.</param>
        /// <param name="windowWidth">The game window's width, in pixels.</param>
        /// <param name="windowHeight">The game window's height, in pixels.</param>
        public LicensePromptView(LicenseInfo info, LicenseTexts texts, LicensePromptKind kind, int number, int total, bool changed,
            IReadOnlyList<string> dependents, int windowWidth, int windowHeight)
        {
            this.kind = kind;
            Texts = texts;
            Title = LicensePromptText.Title(number, total);
            scale = RuntimeEnv.GUIScale;
            if (!(scale > 0.01)) scale = 1.0;

            // Room for the window's margins.
            double maxWidth = windowWidth / scale - 2.0 * GuiStyle.ElementToDialogPadding - 40.0;
            Width = Math.Max(MinWidth, Math.Min(PreferredWidth, maxWidth));
            plainBreaks = BreaksFor(HeaderFont(), Width);
            boldBreaks = BreaksFor(HeaderFont().WithWeight(Cairo.FontWeight.Bold), Width);
            if (texts.Agreement != null)
            {
                openHeight = OpenButtonsStacked ? 2.0 * RowHeight : RowHeight;

                // The first text is on screen from the start, so this names the other one.
                blockedHeight = HeightOf(Blocked(new[] { LicensePromptText.AgreementHeading(texts) })) + Gap;
            }

            string name = Broken(LicensePromptText.NameVtml(info));
            string whole = Broken(LicensePromptText.HeaderVtml(info, texts, kind, changed, dependents));
            layout = LicensePromptLayout.Fit(windowHeight / scale, HeightOf(whole), HeightOf(name), openHeight, blockedHeight);
            if (layout.HeaderScrolls)
            {
                // The details are on screen first, so no text is open yet.
                List<string> headings = new List<string> { LicensePromptText.LicenseHeading(texts) };
                if (texts.Agreement != null) headings.Add(LicensePromptText.AgreementHeading(texts));
                blockedHeight = HeightOf(Blocked(headings)) + Gap;
                layout = LicensePromptLayout.Fit(windowHeight / scale, HeightOf(whole), HeightOf(name), openHeight, blockedHeight);
            }

            header = layout.HeaderScrolls ? name : whole;

            // Half of what the largest texture holds: the lines are counted by average character widths.
            int maxLines = (int)(ClippedList.MaxContentHeight(scale) / (FontSize * LineHeight) / 2.0);
            int columns = (int)(LicensePromptText.Columns * (BodyWidth / (PreferredWidth - ScrollbarGutter)));
            LongWordBreaks bodyBreaks = BreaksFor(BodyFont(), BodyWidth);
            pages = LicensePromptText.Pages(texts, columns, Math.Min(LicensePromptText.MaxLines, maxLines), bodyBreaks.Break);
            if (layout.HeaderScrolls)
            {
                string details = LicensePromptText.DetailsVtml(info, texts, kind, changed, dependents);
                pages = LicensePromptText.WithDetails(LicensePromptText.BreakVtml(details, (line, _) => bodyBreaks.Break(line)), pages);
            }

            reading = new LicenseReading(pages);
        }

        public string Title { get; }

        /// <summary>What is shown, for as long as the prompt is open: the files are not read again.</summary>
        public LicenseTexts Texts { get; }

        /// <summary>Unscaled, without the window's own title and padding.</summary>
        public double Width { get; }

        public double Height => layout.Height;

        private double BodyWidth => Width - ScrollbarGutter;

        private bool OpenButtonsStacked => ButtonWidth(LicensePromptText.OpenLabel(0)) + ButtonSpacing + ButtonWidth(LicensePromptText.OpenLabel(1)) > Width;

        /// <summary>Adds everything below the title, from <paramref name="top"/> on, to an open composer.</summary>
        /// <param name="composer">The composer, inside its dialog background.</param>
        /// <param name="top">Unscaled height taken by the title.</param>
        /// <param name="answer">Called with the player's answer.</param>
        /// <param name="recompose">Builds the window again, for another page. Never called inside a click.</param>
        public void AddTo(GuiComposer composer, double top, Action<LicenseAnswer> answer, Action recompose)
        {
            LicensePage shown = reading.Current;
            reading.Shown();
            double y = top;

            composer.AddRichtext(header, HeaderFont(), ElementBounds.Fixed(0.0, y, Width, layout.HeaderHeight));
            y += layout.HeaderHeight + Gap;

            if (reading.Documents > 1) AddOpenButtons(composer, y, recompose);
            y += openHeight;

            composer.AddRichtext("<strong>" + shown.Heading + "</strong>", HeaderFont(), ElementBounds.Fixed(0.0, y, Width, HeadingHeight));
            y += HeadingHeight + Gap;

            // As in GuiScreenBetterModsConfirm: the clip is a copy taken before the text grows its own bounds.
            bodyBounds = ElementBounds.Fixed(0.0, 0.0, BodyWidth, layout.BodyHeight);
            ElementBounds insetBounds = bodyBounds.ForkBoundingParent(3.0, 3.0, 3.0, 3.0);
            insetBounds.fixedY = y;
            clipBounds = bodyBounds.CopyOffsetedSibling();

            composer.AddInset(insetBounds)
                .AddVerticalScrollbar(value => OnScroll(composer, value), ElementStdBounds.VerticalScrollbar(insetBounds), ScrollbarKey)
                .BeginClip(clipBounds)
                .AddRichtext(shown.Body, BodyFont(), bodyBounds, BodyKey)
                .EndClip();
            y += layout.BodyHeight + LicensePromptLayout.InsetPadding + Gap;

            if (pages.Count > 1) AddPageRow(composer, y, recompose);
            y += RowHeight;

            if (!reading.CanAccept)
            {
                CairoFont font = HeaderFont().WithColor(GuiStyle.WarningTextColor);
                composer.AddRichtext(Blocked(reading.Unopened()), font, ElementBounds.Fixed(0.0, y + Gap, Width, blockedHeight - Gap));
            }

            y += blockedHeight;
            AddButtonRow(composer, y, answer);
        }

        /// <summary>After <c>Compose</c>: the text has its real height now.</summary>
        public void AfterCompose(GuiComposer composer)
        {
            clipBounds.CalcWorldBounds();
            if (composer.GetButton(AcceptKey) is { } accept) accept.Enabled = reading.CanAccept;
            composer.GetScrollbar(ScrollbarKey)?.SetHeights((float)clipBounds.fixedHeight, (float)bodyBounds.fixedHeight);
        }

        private void AddOpenButtons(GuiComposer composer, double y, Action recompose)
        {
            string license = LicensePromptText.OpenLabel(0);
            string agreement = LicensePromptText.OpenLabel(1);
            bool stacked = OpenButtonsStacked;

            composer.AddSmallButton(license, () => Turn(() => reading.Open(0), recompose), ButtonAt(0.0, y, EnumDialogArea.LeftFixed));
            composer.AddSmallButton(agreement, () => Turn(() => reading.Open(1), recompose),
                ButtonAt(stacked ? 0.0 : ButtonWidth(license) + ButtonSpacing, stacked ? y + RowHeight : y, EnumDialogArea.LeftFixed));
        }

        private void AddPageRow(GuiComposer composer, double y, Action recompose)
        {
            string previous = Tr.T("Previous page");
            string next = Tr.T("Next page");

            if (reading.Page > 0)
            {
                composer.AddSmallButton(previous, () => Turn(() => reading.Turn(-1), recompose), ButtonAt(0.0, y, EnumDialogArea.LeftFixed));
            }

            CairoFont font = CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Center);
            composer.AddStaticText(Tr.T("Page {0} of {1}", reading.Page + 1, pages.Count), font, ElementBounds.Fixed(0.0, y + 6.0, Width, RowHeight));

            if (reading.Page < pages.Count - 1)
            {
                composer.AddSmallButton(next, () => Turn(() => reading.Turn(1), recompose), ButtonAt(0.0, y, EnumDialogArea.RightFixed));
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

            composer.AddSmallButton(accept, () => !reading.CanAccept || Click(answer, LicenseAnswer.Accept), ButtonAt(0.0, y, EnumDialogArea.RightFixed), EnumButtonStyle.Normal, AcceptKey);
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

        private static bool Turn(Action turn, Action recompose)
        {
            turn();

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

        private static LongWordBreaks BreaksFor(CairoFont font, double width)
        {
            // Where RichTextComponent gets it.
            bool wrapsAnywhere = Lang.AvailableLanguages[Lang.CurrentLocale].LineBreakBehavior == EnumLinebreakBehavior.AfterCharacter;
            return new LongWordBreaks(GuiElement.scaled(width), text => font.GetTextExtents(text).Width, wrapsAnywhere);
        }

        private string Blocked(IReadOnlyList<string> headings) => Broken(LicensePromptText.AcceptBlockedVtml(headings));

        /// <summary>For text in the header's font over the whole width.</summary>
        private string Broken(string vtml) => LicensePromptText.BreakVtml(vtml, (line, bold) => (bold ? boldBreaks : plainBreaks).Break(line));

        private double HeightOf(string vtml)
        {
            return new TextDrawUtil().GetMultilineTextHeight(HeaderFont(), Plain(vtml), GuiElement.scaled(Width)) / scale + 6.0;
        }

        private static string Plain(string vtml) => vtml.Replace("<strong>", "").Replace("</strong>", "").Replace("&lt;", "<").Replace("&gt;", ">");

        /// <summary>A small button's outer width, unscaled, as it sizes itself.</summary>
        private double ButtonWidth(string text)
        {
            return CairoFont.SmallButtonText().GetTextExtents(text).Width / scale + 1.0 + 2.0 * ButtonPadX;
        }
    }
}
