using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using BetterMods.Diagnostics;
using BetterMods.Localization;
using BetterMods.Profiling;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace BetterMods.Gui
{
    /// <summary>
    /// The in-game "Mod Performance" window: where each mod's time goes, per side.
    /// <para>
    /// Three views over one scrolling, monospaced text table (<see cref="ProfilerReport"/> builds the
    /// text): <b>Ticks</b> - tick listeners and delayed callbacks per mod, client and server, average
    /// ms per second over the last 10 s, total, calls, longest call; <b>Startup</b> - the last world
    /// join's mod system phases per mod, client and server ms; <b>Systems</b> - the same per system and
    /// phase. Opening the window starts a fresh tick profiling session (<see cref="ModProfiler.Start"/>),
    /// closing it stops timing ticks, so a closed window costs one flag check per tick listener call.
    /// The text refreshes once a second in place (no recompose), keeping the scroll position.
    /// </para>
    /// <para>
    /// Hotkey "Mod Performance", registered with no default key like "Mod Profiles"
    /// (<c>BetterModsModSystem</c>). Built like <see cref="GuiDialogModProfiles"/>: shaded background,
    /// title bar, small buttons, draw order 0.25. Never throws.
    /// </para>
    /// <para>
    /// "Open report" (only when diagnostics recording is on or its folder exists,
    /// <see cref="DiagnosticsReport.IsAvailable"/>) opens the offline diagnostics viewer in the browser.
    /// </para>
    /// </summary>
    public class GuiDialogModPerformance : GuiDialog
    {
        public const string HotkeyCode = "bettermodsperformance";

        private const string ComposerName = "bettermods-performance";
        private const string BodyKey = "body";
        private const string ScrollbarKey = "scrollbar";
        private const string StatusKey = "status";
        private const string TicksKey = "view-ticks";
        private const string StartupKey = "view-startup";
        private const string SystemsKey = "view-systems";

        private const double PreferredWidth = 860.0;
        private const double MinWidth = 520.0;
        private const double ViewButtonWidth = 100.0;
        private const double ButtonRowHeight = 28.0;
        private const double ScrollbarGutter = 26.0;

        private const int MaxTickRows = 150;
        private const int MaxStartupRows = 150;
        private const int MaxSystemRows = 200;

        /// <summary>How long the "Open report" outcome stays in the status line.</summary>
        private const double ReportNoteSeconds = 6.0;

        private static string NoteText => Tr.T(
            "Time spent inside another mod's Harmony patch is counted under the method it patches. " +
            "Delayed callbacks are timed only when registered while this window is open.");

        private enum View
        {
            Ticks,
            Startup,
            Systems
        }

        private View view = View.Ticks;
        private long refreshListenerId;
        private long profilingSince;
        private int tableChars = 100;
        private CairoFont tableFont;
        private ElementBounds bodyBounds;
        private ElementBounds clipBounds;
        private string reportNote;
        private long reportNoteUntil;

        public GuiDialogModPerformance(ICoreClientAPI capi)
            : base(capi)
        {
        }

        public override string ToggleKeyCombinationCode => HotkeyCode;

        public override bool PrefersUngrabbedMouse => true;

        /// <summary>Above the ordinary 0.2 dialogs, like Mod Profiles (NOTES, "In-game dialog stacking").</summary>
        public override double DrawOrder => 0.25;

        public override void OnGuiOpened()
        {
            ModProfiler.Start();
            profilingSince = Stopwatch.GetTimestamp();

            Compose();

            try
            {
                if (refreshListenerId != 0) capi.Event.UnregisterGameTickListener(refreshListenerId);
                refreshListenerId = capi.Event.RegisterGameTickListener(OnRefresh, 1000);
            }
            catch (Exception e)
            {
                refreshListenerId = 0;
                BetterModsModSystem.Logger?.Warning("[BetterMods] The performance window cannot refresh itself: {0}", e.Message);
            }

            base.OnGuiOpened();
        }

        public override void OnGuiClosed()
        {
            ModProfiler.Stop();

            try
            {
                if (refreshListenerId != 0) capi.Event.UnregisterGameTickListener(refreshListenerId);
            }
            catch (Exception)
            {
                // The world is going away; nothing left to refresh.
            }

            refreshListenerId = 0;
            base.OnGuiClosed();
        }

        // ---------------------------------------------------------------- compose

        private void Compose()
        {
            try
            {
                double guiScale = RuntimeEnv.GUIScale;
                if (!(guiScale > 0.01)) guiScale = 1.0;

                double width = Math.Clamp(
                    (double)capi.Render.FrameWidth / guiScale - 2.0 * GuiStyle.ElementToDialogPadding - 40.0,
                    MinWidth,
                    PreferredWidth);
                double bodyHeight = Math.Clamp((double)capi.Render.FrameHeight / guiScale - 300.0, 160.0, 560.0);
                double bodyWidth = width - ScrollbarGutter;

                tableFont = TableFont();
                tableChars = CharsThatFit(tableFont, bodyWidth - 8.0, guiScale);

                CairoFont noteFont = CairoFont.WhiteDetailText().WithColor(GuiStyle.DialogDefaultTextColor);
                string note = NoteText;
                double noteHeight = capi.Gui.Text.GetMultilineTextHeight(noteFont, note, GuiElement.scaled(width)) / guiScale;

                ElementBounds ticksBounds = ElementBounds.Fixed(0.0, GuiStyle.TitleBarHeight + 4.0, ViewButtonWidth, ButtonRowHeight);
                ElementBounds startupBounds = ticksBounds.RightCopy(6.0);
                ElementBounds systemsBounds = startupBounds.RightCopy(6.0);
                ElementBounds resetBounds = ElementBounds.Fixed(0.0, GuiStyle.TitleBarHeight + 4.0, 0.0, 0.0)
                    .WithFixedPadding(6.0, 4.0)
                    .WithAlignment(EnumDialogArea.RightFixed);

                ElementBounds statusBounds = ElementBounds.Fixed(0.0, 0.0, width, 20.0).FixedUnder(ticksBounds, 8.0);

                bodyBounds = ElementBounds.Fixed(0.0, 0.0, bodyWidth, bodyHeight);
                ElementBounds insetBounds = bodyBounds.ForkBoundingParent(3.0, 3.0, 3.0, 3.0).FixedUnder(statusBounds, 4.0);
                clipBounds = bodyBounds.CopyOffsetedSibling();

                ElementBounds noteBounds = ElementBounds.Fixed(0.0, 0.0, width, noteHeight).FixedUnder(insetBounds, 8.0);
                ElementBounds closeBounds = ElementBounds.Fixed(0.0, 0.0, 0.0, 0.0)
                    .WithFixedPadding(10.0, 2.0)
                    .WithAlignment(EnumDialogArea.RightFixed)
                    .FixedUnder(noteBounds, 8.0);
                ElementBounds reportBounds = ElementBounds.Fixed(0.0, 0.0, 0.0, 0.0)
                    .WithFixedPadding(10.0, 2.0)
                    .FixedUnder(noteBounds, 8.0);
                bool reportAvailable = DiagnosticsReport.IsAvailable;

                ElementBounds bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
                bgBounds.BothSizing = ElementSizing.FitToChildren;

                CairoFont toggleFont = CairoFont.ButtonText();

                SingleComposer?.Dispose();
                SingleComposer = capi.Gui.CreateCompo(ComposerName, ElementStdBounds.AutosizedMainDialog)
                    .AddShadedDialogBG(bgBounds)
                    .AddDialogTitleBar(Tr.T("Mod Performance"), () => TryClose())
                    .BeginChildElements(bgBounds)
                        // tr: button; shows what mods cost per game tick; max 11
                        .AddToggleButton(Tr.T("Ticks"), toggleFont, on => OnViewToggled(View.Ticks), ticksBounds, TicksKey)
                        // tr: button; shows what mods cost while a world starts; max 11
                        .AddToggleButton(Tr.T("Startup"), toggleFont, on => OnViewToggled(View.Startup), startupBounds, StartupKey)
                        // tr: button; the same per mod system (a part of a mod's code); max 11
                        .AddToggleButton(Tr.T("Systems"), toggleFont, on => OnViewToggled(View.Systems), systemsBounds, SystemsKey)
                        // tr: button; starts counting again
                        .AddSmallButton(Tr.T("Reset ticks"), OnReset, resetBounds)
                        .AddDynamicText("", CairoFont.WhiteDetailText(), statusBounds, StatusKey)
                        .AddInset(insetBounds)
                        .AddVerticalScrollbar(OnNewScrollbarValue, ElementStdBounds.VerticalScrollbar(insetBounds), ScrollbarKey)
                        .BeginClip(clipBounds)
                            .AddDynamicText("", tableFont, bodyBounds, BodyKey)
                        .EndClip()
                        .AddStaticText(note, noteFont, noteBounds)
                        .AddIf(reportAvailable)
                            // tr: button; opens the diagnostics report in the browser
                            .AddSmallButton(Tr.T("Open report"), OnOpenReport, reportBounds)
                        .EndIf()
                        .AddSmallButton(Tr.T("Close"), () => TryClose(), closeBounds)
                    .EndChildElements()
                    .Compose();

                clipBounds.CalcWorldBounds();
                SingleComposer.GetScrollbar(ScrollbarKey)?.SetHeights((float)clipBounds.fixedHeight, (float)bodyBounds.fixedHeight);

                UpdateToggles();
                Refresh(resetScroll: true);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Error("[BetterMods] Could not build the performance window.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        /// <summary>A monospaced face where the platform has a well-known one, as the BetterMods log window uses.</summary>
        private static CairoFont TableFont()
        {
            CairoFont font = CairoFont.WhiteDetailText().WithLineHeightMultiplier(1.1);
            font.Color = (double[])GuiStyle.DialogDefaultTextColor.Clone();
            return font.WithFont(OperatingSystem.IsWindows() ? "Consolas" : OperatingSystem.IsMacOS() ? "Menlo" : "monospace");
        }

        /// <summary>How many characters of <paramref name="font"/> fit in <paramref name="width"/> (unscaled); a safe guess when it cannot be measured.</summary>
        private static int CharsThatFit(CairoFont font, double width, double guiScale)
        {
            try
            {
                double charWidth = font.GetTextExtents("0000000000").Width / guiScale / 10.0;
                if (charWidth > 0.5) return Math.Max(40, (int)Math.Floor(width / charWidth) - 2);
            }
            catch (Exception)
            {
                // Fall through to the guess.
            }

            return Math.Max(40, (int)(width / 8.0));
        }

        // ---------------------------------------------------------------- refresh

        private void OnRefresh(float dt)
        {
            if (!IsOpened()) return;

            // Startup figures do not change while the world runs; only the tick view and the status move.
            Refresh(resetScroll: false);
        }

        private void Refresh(bool resetScroll)
        {
            try
            {
                GuiComposer composer = SingleComposer;
                if (composer == null) return;

                string body;
                string status;
                BuildText(out body, out status);
                if (reportNote != null && Stopwatch.GetTimestamp() < reportNoteUntil) status = reportNote;

                composer.GetDynamicText(StatusKey)?.SetNewText(status);

                GuiElementDynamicText text = composer.GetDynamicText(BodyKey);
                if (text == null) return;

                text.SetNewText(body, autoHeight: true);

                GuiElementScrollbar scrollbar = composer.GetScrollbar(ScrollbarKey);
                if (scrollbar != null)
                {
                    // Never shorter than the visible area, so a short table does not scroll.
                    float total = (float)Math.Max(bodyBounds.fixedHeight, clipBounds.fixedHeight);
                    scrollbar.SetNewTotalHeight(total);
                    if (resetScroll) scrollbar.SetScrollbarPosition(0);
                }
            }
            catch (Exception e)
            {
                ModProfiler.LogOnce("dialog-refresh", "[BetterMods] The performance window could not refresh: " + e.Message);
            }
        }

        private void BuildText(out string body, out string status)
        {
            List<StartupRecord> startup = ModProfiler.Startup.Snapshot();
            bool startupHasServer = startup.Exists(r => r.IsServer);

            switch (view)
            {
                case View.Startup:
                {
                    List<StartupModRow> rows = ProfilerReport.AggregateStartup(startup, ModProfiler.TicksPerSecond, ModProfiler.Label);
                    body = Table(() => ProfilerReport.StartupTable(rows, tableChars, MaxStartupRows));
                    status = StartupStatus(startup);
                    return;
                }

                case View.Systems:
                {
                    List<StartupDetailRow> rows = ProfilerReport.StartupDetail(startup, ModProfiler.TicksPerSecond, ModProfiler.Label);
                    body = Table(() => ProfilerReport.StartupDetailTable(rows, tableChars, MaxSystemRows));
                    // tr: explains the letters C, S and ! in the table above; keep them
                    status = StartupStatus(startup) + "  " + Tr.T("C = client, S = server, ! = failed.");
                    return;
                }

                default:
                {
                    List<TickRow> rows = ModProfiler.TickRows(out bool anyServer);
                    bool showServer = anyServer || startupHasServer;
                    body = Table(() => ProfilerReport.TicksTable(rows, tableChars, showServer, MaxTickRows));

                    double seconds = (Stopwatch.GetTimestamp() - profilingSince) / (double)Stopwatch.Frequency;
                    int window = (int)Math.Clamp(Math.Floor(seconds), 1, TickAccumulator.WindowSeconds);
                    // tr: {0} and {1} are seconds; "ms/s" is a column of the table
                    status = Tr.T("Timing tick listeners and delayed callbacks for {0} s; ms/s is the average over the last {1} s.",
                                 ((int)seconds).ToString(CultureInfo.InvariantCulture), window.ToString(CultureInfo.InvariantCulture)) +
                             (showServer ? "" : " " + Tr.T("Client only (no server in this process)."));
                    return;
                }
            }
        }

        /// <summary>
        /// A table's text. Its columns need the monospaced font, so its few translated lines stay English in a
        /// language that font has no characters for.
        /// </summary>
        private static string Table(Func<string> build)
        {
            return MonospaceFontRules.CanShow(Lang.CurrentLocale) ? build() : Tr.English(build);
        }

        private static string StartupStatus(List<StartupRecord> startup)
        {
            if (startup.Count == 0) return Tr.T("No world start recorded in this session.");

            int failed = 0;
            double clientMs = 0.0;
            double serverMs = 0.0;
            foreach (StartupRecord record in startup)
            {
                if (record.Phase == StartupTimings.PhaseDispose) continue;

                double ms = ProfilerReport.TicksToMs(record.ElapsedTicks, ModProfiler.TicksPerSecond);
                if (record.IsServer) serverMs += ms;
                else clientMs += ms;

                if (record.Failed) failed++;
            }

            if (failed == 0)
            {
                // tr: {0} and {1} are milliseconds
                return Tr.T("Last world start: client {0} ms, server {1} ms in mod systems.", ProfilerReport.Ms(clientMs), ProfilerReport.Ms(serverMs));
            }

            // tr: {1} and {2} are milliseconds, {0} counts the mod systems that failed
            return Tr.N(failed,
                "Last world start: client {1} ms, server {2} ms in mod systems, {0} failed.",
                "Last world start: client {1} ms, server {2} ms in mod systems, {0} failed.", ProfilerReport.Ms(clientMs), ProfilerReport.Ms(serverMs));
        }

        // ---------------------------------------------------------------- input

        private void OnViewToggled(View clicked)
        {
            view = clicked;
            UpdateToggles();
            Refresh(resetScroll: true);
        }

        /// <summary>Exactly one view button is down: the shown one (a click on it again leaves it down).</summary>
        private void UpdateToggles()
        {
            try
            {
                SingleComposer?.GetToggleButton(TicksKey)?.SetValue(view == View.Ticks);
                SingleComposer?.GetToggleButton(StartupKey)?.SetValue(view == View.Startup);
                SingleComposer?.GetToggleButton(SystemsKey)?.SetValue(view == View.Systems);
            }
            catch (Exception)
            {
                // Cosmetic only.
            }
        }

        private bool OnReset()
        {
            ModProfiler.Start();
            profilingSince = Stopwatch.GetTimestamp();
            Refresh(resetScroll: false);
            return true;
        }

        /// <summary>
        /// Writes the diagnostics viewer next to the data, refreshes its data bundle (background thread) and then opens
        /// it in the browser; the outcome shows in the status line.
        /// </summary>
        private bool OnOpenReport()
        {
            bool opened = DiagnosticsReport.OpenReport();
            reportNote = opened
                ? Tr.T("Opening the diagnostics report in your browser (it loads the recorded data by itself).")
                : Tr.T("Could not open the diagnostics report (see the client log).");
            reportNoteUntil = Stopwatch.GetTimestamp() + (long)(ReportNoteSeconds * Stopwatch.Frequency);
            Refresh(resetScroll: false);
            return true;
        }

        private void OnNewScrollbarValue(float value)
        {
            try
            {
                if (bodyBounds == null) return;

                bodyBounds.fixedY = 0.0 - value;
                bodyBounds.CalcWorldBounds();
            }
            catch (Exception)
            {
                // A missed scroll step is harmless.
            }
        }
    }
}
