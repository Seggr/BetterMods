using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using BetterMods.Localization;
using BetterMods.Profiles;
using BetterMods.Updates;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// The details behind an error toast (<see cref="BetterModsToast"/>): one <see cref="OperationLog"/>'s
    /// lines in a scrolling, monospaced list, warnings and errors coloured and marked "&gt;&gt;", and three
    /// buttons - Close, Open log file (the game's <c>client-main.log</c> in the system's default app) and
    /// Copy error (the problems with the lines before them, as plain text, to the clipboard).
    /// <para>
    /// Same shape and layout rules as <see cref="GuiScreenBetterModsConfirm"/>: sized from the window and
    /// <c>RuntimeEnv.GUIScale</c>, body scrolls (the credits-screen idiom), sidebar hidden, centred on the
    /// window, the screen underneath kept (<see cref="ShouldDisposePreviousScreen"/> false). Close or
    /// Escape goes back to it, the mods screen keeping its tab and scroll. Opened by
    /// <see cref="Open"/>. Our English is ASCII only - Cairo's toy font API does no glyph fallback. Never throws.
    /// </para>
    /// </summary>
    public class GuiScreenBetterModsLog : GuiScreen
    {
        private const string CloseButtonKey = "bettermods-log-close";
        private const string OpenFileButtonKey = "bettermods-log-openfile";
        private const string CopyButtonKey = "bettermods-log-copy";
        private const string BodyKey = "bettermods-log-body";
        private const string StatusKey = "bettermods-log-status";
        private const string ScrollbarKey = "scrollbar";

        private const double TitleHeight = 34.0;
        private const double TitleGap = 10.0;
        private const double StatusGap = 6.0;
        private const double StatusHeight = 20.0;
        private const double ButtonGap = 10.0;
        private const double ButtonRowHeight = 40.0;
        private const double ScrollbarGutter = 40.0;
        private const double PreferredDialogWidth = 820.0;
        private const double MinDialogWidth = 300.0 + ScrollbarGutter;
        private const double MinBodyHeight = 80.0;
        private const double ButtonPadX = 10.0;
        private const double ButtonSpacing = 12.0;

        // tr: button; copies the errors in the log to the clipboard
        private static string CopyLabel => Tr.T("Copy error");
        private static string OpenFileLabel => Tr.T("Open log file"); // tr: button

        private readonly OperationLog log;
        private ElementBounds bodyBounds;

        public override bool ShouldDisposePreviousScreen => false;

        /// <summary>
        /// Shows <paramref name="log"/> over whatever main-menu screen is up now. Main thread, outside any
        /// composer walk (the toast's click is queued). Never throws.
        /// </summary>
        internal static void Open(ScreenManager manager, GuiScreen current, OperationLog log)
        {
            try
            {
                if (manager == null || log == null) return;

                // A second log opened from inside a first goes back to what was under the first.
                GuiScreen parent = current is GuiScreenBetterModsLog open ? open.ParentScreen : current;
                manager.LoadScreen(new GuiScreenBetterModsLog(manager, parent, log));
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not open the log window.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        public GuiScreenBetterModsLog(ScreenManager screenManager, GuiScreen parentScreen, OperationLog log)
            : base(screenManager, parentScreen)
        {
            this.log = log;

            // A window over the screen it came from; the sidebar cannot navigate away under it.
            ShowMainMenu = false;
            Compose();
        }

        public override void OnWindowResized(int width, int height)
        {
            Compose();
        }

        /// <summary>Escape is Close.</summary>
        public override bool OnBackPressed()
        {
            GoBack();
            return true;
        }

        // ---------------------------------------------------------------- compose

        private void Compose()
        {
            try
            {
                List<OperationLogLine> lines = log?.Snapshot() ?? new List<OperationLogLine>();

                int windowWidth = ScreenManager.GamePlatform.FramebufferSize.Width;
                int windowHeight = ScreenManager.GamePlatform.FramebufferSize.Height;

                double guiScale = RuntimeEnv.GUIScale;
                if (!(guiScale > 0.01)) guiScale = 1.0;

                double maxDialogWidth = windowWidth / guiScale - 2.0 * GuiStyle.ElementToDialogPadding - 2.0 * MenuLayout.UnscaledWindowMargin;
                double rowWidth = ButtonWidth(Tr.T("Close")) + ButtonSpacing + ButtonWidth(OpenFileLabel) + ButtonSpacing + ButtonWidth(CopyLabel);
                double dialogWidth = Math.Max(MinDialogWidth, Math.Min(Math.Max(PreferredDialogWidth, rowWidth), maxDialogWidth));
                double bodyWidth = Math.Max(200.0, dialogWidth - ScrollbarGutter);

                string body = OperationLogRules.ToVtml(lines,
                    OperationLogRules.ToHexColor(GuiStyle.ErrorTextColor) ?? "#ff8080",
                    OperationLogRules.ToHexColor(GuiStyle.WarningTextColor) ?? "#ffcc66");

                if ((log?.DroppedCount ?? 0) > 0)
                {
                    body = Tr.N(log.DroppedCount,
                        "({0} earlier line not kept - the log file has everything)",
                        "({0} earlier lines not kept - the log file has everything)") + "\n" + body;
                }

                CairoFont font = LogFont();
                double maxContentHeight = Math.Max(300.0, windowHeight) / guiScale - 120.0;
                double fixedParts = TitleHeight + TitleGap + 6.0 + StatusGap + StatusHeight + ButtonGap + ButtonRowHeight;
                double maxBodyHeight = Math.Max(MinBodyHeight, maxContentHeight - fixedParts);
                double textHeight = ScreenManager.api.Gui.Text.GetMultilineTextHeight(font, body, GuiElement.scaled(bodyWidth)) / guiScale;
                double bodyHeight = Math.Max(MinBodyHeight, Math.Min(textHeight + 10.0, maxBodyHeight));

                ElementBounds titleBounds = ElementBounds.Fixed(EnumDialogArea.LeftTop, 0.0, 0.0, bodyWidth, TitleHeight);

                // The credits-screen idiom (see GuiScreenBetterModsConfirm).
                bodyBounds = ElementBounds.Fixed(0.0, 0.0, bodyWidth, bodyHeight);
                ElementBounds insetBounds = bodyBounds.ForkBoundingParent(3.0, 3.0, 3.0, 3.0).FixedUnder(titleBounds, TitleGap);
                ElementBounds clipBounds = bodyBounds.CopyOffsetedSibling();

                ElementBounds statusBounds = ElementBounds.Fixed(0.0, 0.0, bodyWidth, StatusHeight).FixedUnder(insetBounds, StatusGap);
                ElementBounds buttonBounds = ElementBounds.Fixed(0.0, 0.0, 0.0, 0.0)
                    .WithFixedPadding(ButtonPadX, 2.0)
                    .FixedUnder(statusBounds, ButtonGap);

                double contentHeight = TitleHeight + TitleGap + insetBounds.fixedHeight + StatusGap + StatusHeight + ButtonGap + ButtonRowHeight;
                double copyWidth = ButtonWidth(CopyLabel);

                string title = ModUpdateRules.DisplayLine(log?.Title.Local ?? "BetterMods", 80);

                GuiComposer composer = dialogBase("mainmenu-bettermods-log", dialogWidth, contentHeight)
                    .AddStaticText(title, CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold), titleBounds)
                    .AddInset(insetBounds)
                    .AddVerticalScrollbar(OnNewScrollbarValue, ElementStdBounds.VerticalScrollbar(insetBounds), ScrollbarKey)
                    .BeginClip(clipBounds)
                    .AddRichtext(body, font, bodyBounds, BodyKey)
                    .EndClip()
                    .AddDynamicText(CountsLine(), StatusFont(false), statusBounds, StatusKey)
                    .AddButton(Tr.T("Close"), OnClose, buttonBounds, EnumButtonStyle.Normal, CloseButtonKey)
                    .AddButton(CopyLabel, OnCopy,
                        buttonBounds.FlatCopy().WithAlignment(EnumDialogArea.RightFixed), EnumButtonStyle.Normal, CopyButtonKey)
                    .AddButton(OpenFileLabel, OnOpenFile,
                        buttonBounds.FlatCopy().WithAlignment(EnumDialogArea.RightFixed).WithFixedAlignmentOffset(-(copyWidth + ButtonSpacing), 0.0),
                        EnumButtonStyle.Normal, OpenFileButtonKey);

                composer.OnComposed += () => MenuLayout.Centre(this, composer);

                // Creating a composer under the same name disposes the previous one (GuiComposerManager.Create).
                ElementComposer = composer.EndChildElements().Compose();

                clipBounds.CalcWorldBounds();
                ElementComposer.GetScrollbar(ScrollbarKey)?.SetHeights((float)clipBounds.fixedHeight, (float)bodyBounds.fixedHeight);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not show the log window.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>
        /// A monospaced face where the platform has a well-known one (Consolas on Windows); Cairo falls back to its
        /// default otherwise. The game's own font in a language that face has no characters for.
        /// </summary>
        private static CairoFont LogFont()
        {
            CairoFont font = CairoFont.WhiteDetailText().WithLineHeightMultiplier(1.15);
            font.Color = (double[])GuiStyle.DialogDefaultTextColor.Clone();
            if (!MonospaceFontRules.CanShow(Lang.CurrentLocale)) return font;

            return font.WithFont(OperatingSystem.IsWindows() ? "Consolas" : OperatingSystem.IsMacOS() ? "Menlo" : "monospace");
        }

        private static CairoFont StatusFont(bool isError)
        {
            return isError
                ? CairoFont.WhiteDetailText().WithColor(GuiStyle.ErrorTextColor)
                : CairoFont.WhiteDetailText().WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, 0.75));
        }

        private string CountsLine()
        {
            string counts = OperationLogRules.CountsText(log?.ErrorCount ?? 0, log?.WarningCount ?? 0);
            // tr: {0} is "No errors" or "2 errors, 1 warning", {1} a time of day
            string line = log == null ? counts : Tr.T("{0} - started {1}", counts, log.Started.ToString("HH:mm:ss"));
            return ModUpdateRules.DisplayLine(line, 200);
        }

        private void SetStatus(string text, bool isError)
        {
            try
            {
                GuiElementDynamicText status = ElementComposer?.GetDynamicText(StatusKey);
                if (status == null) return;

                status.Font = StatusFont(isError);
                status.SetNewText(ModUpdateRules.DisplayLine(text, 200), forceRedraw: true);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not update the log window's status line: {0}", e.Message);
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

        private void OnNewScrollbarValue(float value)
        {
            try
            {
                ElementBounds bounds = ElementComposer?.GetRichtext(BodyKey)?.Bounds;
                if (bounds == null) return;

                bounds.fixedY = 0.0 - value;
                bounds.CalcWorldBounds();
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not scroll the log window: {0}", e.Message);
            }
        }

        private bool OnClose()
        {
            GoBack();
            return true;
        }

        /// <summary>The problems and the lines before them, as plain text, through the game's clipboard (<see cref="ProfileExports.TrySetClipboard"/>).</summary>
        private bool OnCopy()
        {
            try
            {
                string report = OperationLogRules.ErrorReport(log?.Title.English, log?.SnapshotEnglish(), OperationLogRules.DefaultContextLines, Environment.NewLine);
                bool copied = ProfileExports.TrySetClipboard(report);
                SetStatus(copied ? Tr.T("Copied") : Tr.T("Could not copy to the clipboard (see the log file)"), !copied);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Copy error failed: {0}", e.Message);
                SetStatus(Tr.T("Could not copy to the clipboard"), true);
            }

            return true;
        }

        /// <summary>
        /// Opens the game's own log, <c>GamePaths.Logs\client-main.log</c> (where <c>ClientLogger</c> writes
        /// notifications, warnings and errors), in the system's default app; the Logs folder when the file is
        /// not there. Windows: the shell's default app (<c>UseShellExecute</c>, which takes a path with spaces);
        /// elsewhere the game's own <c>NetUtil.OpenUrlInBrowser</c> (xdg-open / open, quoted).
        /// </summary>
        private bool OnOpenFile()
        {
            string target = null;

            try
            {
                string folder = GamePaths.Logs;
                string file = System.IO.Path.Combine(folder, "client-main.log");
                target = File.Exists(file) ? file : folder;

                if (OperatingSystem.IsWindows())
                {
                    using (Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }))
                    {
                    }
                }
                else
                {
                    NetUtil.OpenUrlInBrowser(target);
                }

                SetStatus(ReferenceEquals(target, folder) ? Tr.T("Opened the Logs folder (no client-main.log in it)") : Tr.T("Opened client-main.log"), false);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not open the log file '{0}': {1}", target, e.Message);
                SetStatus(target == null ? Tr.T("Could not open the log file: no path") : Tr.T("Could not open the log file: {0}", target), true);
            }

            return true;
        }

        /// <summary>Back to the screen underneath, on the next frame - a button handler runs inside the composer walk.</summary>
        private void GoBack()
        {
            GuiScreen back = ParentScreen;
            ScreenManager manager = ScreenManager;

            Vintagestory.Client.ScreenManager.EnqueueMainThreadTask(() =>
            {
                try
                {
                    if (!IsOpened) return;

                    if (back is GuiScreenMods) ModsScreenProfileUi.SuppressNextViewReset();
                    if (back != null) manager.LoadScreen(back);
                    else manager.LoadAndCacheScreen(typeof(GuiScreenMods));
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Error("[BetterMods] Could not leave the log window.");
                    BetterModsModSystem.Logger?.Error(e);
                }
            });
        }
    }
}
