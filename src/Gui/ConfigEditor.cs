using System;
using System.Collections.Generic;
using System.Text;
using BetterMods.Config;
using BetterMods.Updates;
using Cairo;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace BetterMods.Gui
{
    /// <summary>What a surface hosting a <see cref="ConfigEditor"/> provides.</summary>
    internal sealed class ConfigEditorHost
    {
        /// <summary>Rebuilds the host's whole composer - always on a later frame, never inline.</summary>
        public Action Recompose;

        /// <summary>Leaves the editor (on a later frame).</summary>
        public Action Close;

        /// <summary>
        /// Asks a yes/no question: title, plain-text body (ASCII, no markup), confirm label, answer.
        /// The answer may arrive on a later frame; it arrives exactly once.
        /// </summary>
        public Action<string, string, string, Action<bool>> Confirm;

        /// <summary>
        /// In game on a multiplayer server (not single player): server-side files are the server's
        /// business, so they are shown read-only. Always false in the main menu.
        /// </summary>
        public bool RemoteServer;
    }

    /// <summary>
    /// The config editor itself, shared by the main-menu <see cref="GuiScreenConfigEditor"/> and the
    /// in-game <see cref="GuiDialogConfigEditor"/>: it holds the edit state of one mod's config files
    /// (one <see cref="ConfigFileGroup"/>), adds its elements to a composer the host opened, and runs
    /// Save.
    /// <para>
    /// Layout is vanilla's world-customize screen (<c>GuiScreenWorldCustomize.InitGui</c>): an inset,
    /// a clip, a <see cref="GuiElementContainer"/> holding one row per setting (label left, control
    /// right) and a vertical scrollbar beside the inset. The container is added to the composer
    /// BEFORE its rows, so every row inherits the clip (<c>GuiElementContainer.Add</c> copies the
    /// container's <c>InsideClipBounds</c>) and a row scrolled out of view cannot be clicked.
    /// </para>
    /// <para>
    /// Every value lives in a <see cref="ConfigSettingEdit"/>, written by the controls' change
    /// callbacks, so the host can recompose at any time (file switch, reset, a refused save, a window
    /// resize) without losing an edit. Edits are kept per file: switching files and back keeps them;
    /// Save writes only the file on show. Nothing here recomposes inline - every handler runs inside
    /// the composer's element walk (NOTES, GUI) - it asks the host, which defers.
    /// </para>
    /// <para>ASCII only on screen (Cairo's toy font API does no glyph fallback). Never throws out.</para>
    /// </summary>
    internal sealed class ConfigEditor
    {
        public const string ScrollbarKey = "bettermods-config-scrollbar";
        private const string ContainerKey = "bettermods-config-list";
        private const string FileDropDownKey = "bettermods-config-file";
        private const string CancelButtonKey = "bettermods-config-cancel";
        private const string SaveButtonKey = "bettermods-config-save";
        private const string TooltipKey = "bettermods-config-tooltip";

        private const string ReadOnlyNote = "Server setting: edit it on the server";
        private const string UndeclaredNote = "This mod does not describe these settings; every value is shown as found in the file.";
        private const string ListHint = "Comma-separated";

        private const double RowHeight = 26.0;
        private const double RowGap = 6.0;
        private const double LineGap = 8.0;
        private const double StatusHeight = 20.0;
        private const double ButtonHeight = 30.0;

        /// <summary>Pitch of a setting name's lines when it wraps, unscaled (small text is 16 px).</summary>
        private const double LabelLineHeight = 20.0;

        /// <summary>A setting name wraps onto at most this many lines; the last is cut with "...".</summary>
        private const int MaxLabelLines = 2;

        /// <summary>Height of a dim line under a name (the range, the list hint), unscaled.</summary>
        private const double NoteHeight = 16.0;

        /// <summary>Room the scrollbar takes beside the inset: 3 gap + 20 bar + 3 slack.</summary>
        private const double ScrollbarGutter = 26.0;

        /// <summary>Widest the hover text over a setting's name wraps at, unscaled.</summary>
        private const int HoverWidth = 340;

        private enum StatusKind
        {
            Neutral,
            Success,
            Warning,
            Error
        }

        private sealed class FileState
        {
            public ConfigFileEntry Entry;
            public ConfigDocument Document;
            public ConfigDisplayModel Model;
            public string OpenError;
            public List<ConfigSettingEdit> Edits = new List<ConfigSettingEdit>();
            public string Status;
            public StatusKind StatusKind;
        }

        private readonly ConfigFileGroup group;
        private readonly ConfigEditorHost host;
        private readonly Dictionary<int, FileState> files = new Dictionary<int, FileState>();
        private int fileIndex;

        private GuiElementContainer container;
        private ElementBounds clipBounds;
        private ElementBounds listBounds;

        /// <summary>
        /// The hover zones of the composer being built. A new list per Compose: the previous composer's
        /// tooltip keeps reading its own until it is disposed.
        /// </summary>
        private List<GuiElementConfigTooltip.Zone> tooltipZones = new List<GuiElementConfigTooltip.Zone>();

        /// <summary>
        /// The comment question a Save is waiting on. A newer Save replaces it, and only the newest
        /// answer counts - vanilla's in-game confirmation closed by its title bar or Escape never
        /// answers at all, so nothing may wait on it.
        /// </summary>
        private object pendingQuestion;

        public ConfigEditor(ConfigFileGroup group, ConfigEditorHost host)
        {
            this.group = group ?? new ConfigFileGroup();
            this.host = host ?? new ConfigEditorHost();
        }

        /// <summary>The group's display name as one ASCII line, for a title.</summary>
        public string Title => ModUpdateRules.AsciiLine(string.IsNullOrWhiteSpace(group.Title) ? group.ModId ?? "Mod settings" : group.Title, 70);

        /// <summary>The scroll position to carry into the next composer. Call before the old one is disposed.</summary>
        public float CaptureScroll(GuiComposer composer)
        {
            return ModListScroll.Capture(composer, ScrollbarKey);
        }

        // ---------------------------------------------------------------- composition

        /// <summary>
        /// Adds the editor to <paramref name="composer"/>, which the host has opened with its child
        /// elements begun: rows from <paramref name="top"/> down, <paramref name="width"/> wide, the
        /// whole thing <paramref name="height"/> tall (unscaled, relative to the host's content box).
        /// Cancel sits bottom left and Save bottom right, aligned against that box. On any failure the
        /// editor degrades to a line saying so plus Cancel. Never throws.
        /// </summary>
        public void Compose(GuiComposer composer, double top, double width, double height)
        {
            if (composer == null) return;

            container = null;
            clipBounds = null;
            listBounds = null;
            tooltipZones = new List<GuiElementConfigTooltip.Zone>();

            double y = top;
            bool canSave = false;

            try
            {
                ICoreClientAPI api = composer.Api;
                FileState state = Current;
                bool readOnly = IsReadOnly(state);
                canSave = state?.Document != null && !readOnly;

                double scale = GuiScale();

                // Which file. A dropdown when the mod has more than one.
                if (group.Files.Count > 1)
                {
                    string[] values = new string[group.Files.Count];
                    string[] names = new string[group.Files.Count];
                    for (int i = 0; i < group.Files.Count; i++)
                    {
                        values[i] = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        names[i] = ModUpdateRules.AsciiLine(group.Files[i]?.FileName, 60);
                    }

                    composer.AddStaticText("File:", CairoFont.WhiteSmallText(), ElementBounds.Fixed(0.0, y + 5.0, 44.0, 24.0));
                    composer.AddDropDown(values, names, Math.Clamp(fileIndex, 0, group.Files.Count - 1), OnFileSelected,
                        ElementBounds.Fixed(48.0, y, Math.Max(120.0, Math.Min(width - 48.0, 360.0)), 28.0), FileDropDownKey);
                    y += 28.0 + LineGap;
                }
                else
                {
                    CairoFont font = DimFont(CairoFont.WhiteDetailText());
                    composer.AddStaticText(Elide(state?.Entry?.FileName, font, width, scale), font, ElementBounds.Fixed(0.0, y, width, 20.0));
                    y += 20.0 + 4.0;
                }

                string note = readOnly ? ReadOnlyNote : state?.Model != null && !state.Model.Declared ? UndeclaredNote : null;
                if (note != null)
                {
                    CairoFont font = readOnly ? CairoFont.WhiteDetailText().WithColor(GuiStyle.WarningTextColor) : DimFont(CairoFont.WhiteDetailText());
                    composer.AddStaticText(Elide(note, font, width, scale), font, ElementBounds.Fixed(0.0, y, width, 20.0));
                    y += 20.0 + 4.0;
                }

                double bottom = LineGap + StatusHeight + LineGap + ButtonHeight + 4.0;
                double insetHeight = Math.Max(80.0, top + height - y - bottom);

                ElementBounds insetBounds = ElementBounds.Fixed(0.0, y, Math.Max(120.0, width - ScrollbarGutter), insetHeight);
                clipBounds = insetBounds.ForkContainingChild(3.0, 3.0, 3.0, 3.0);
                listBounds = clipBounds.ForkContainingChild(0.0, 0.0, 0.0, -3.0).WithFixedPadding(10.0);
                container = new GuiElementContainer(api, listBounds) { Tabbable = true };

                // Container first, rows after: see the class remarks on the clip.
                composer.AddInset(insetBounds)
                    .BeginClip(clipBounds)
                    .AddInteractiveElement(container, ContainerKey)
                    .EndClip()
                    .AddVerticalScrollbar(OnScroll, ElementStdBounds.VerticalScrollbar(insetBounds), ScrollbarKey);

                // The padding sits on both sides of the list but only the left one is inside the clip.
                double innerWidth = Math.Max(100.0, insetBounds.fixedWidth - 6.0 - 20.0);
                FillRows(api, state, readOnly, innerWidth, scale);

                // After the list and outside its clip: drawn over every row, its own clip test inside.
                if (tooltipZones.Count > 0)
                {
                    GuiComposer owner = composer;
                    composer.AddInteractiveElement(new GuiElementConfigTooltip(api, HoverWidth, ElementBounds.Fixed(0.0, 0.0, 1.0, 1.0),
                        clipBounds, tooltipZones, () => AnyDropDownOpen(owner)), TooltipKey);
                }

                y += insetHeight + LineGap;

                string status = state?.Status;
                if (!string.IsNullOrEmpty(status))
                {
                    CairoFont font = StatusFont(state.StatusKind);
                    composer.AddStaticText(Elide(status, font, width, scale), font, ElementBounds.Fixed(0.0, y, width, StatusHeight));
                }

                y += StatusHeight + LineGap;
            }
            catch (Exception e)
            {
                Log("could not lay out the editor: " + e.Message);
                canSave = false;
                container = null;

                try
                {
                    composer.AddStaticText("Could not show this file: " + ModUpdateRules.AsciiLine(e.Message, 120),
                        CairoFont.WhiteSmallText().WithColor(GuiStyle.ErrorTextColor), ElementBounds.Fixed(0.0, y, width, 40.0));
                    y = Math.Max(y + 48.0, top + height - ButtonHeight - 4.0);
                }
                catch (Exception inner)
                {
                    Log("could not show the error: " + inner.Message);
                }
            }

            try
            {
                ElementBounds buttonBounds = ElementBounds.FixedSize(60.0, ButtonHeight).WithFixedPadding(10.0, 2.0);
                buttonBounds.fixedY = y;

                composer.AddSmallButton("Cancel", OnCancel, buttonBounds.FlatCopy().WithAlignment(EnumDialogArea.LeftFixed), EnumButtonStyle.Normal, CancelButtonKey);
                if (canSave)
                {
                    composer.AddSmallButton("Save", OnSave, buttonBounds.FlatCopy().WithAlignment(EnumDialogArea.RightFixed), EnumButtonStyle.Normal, SaveButtonKey);
                }
            }
            catch (Exception e)
            {
                Log("could not add the editor's buttons: " + e.Message);
            }
        }

        /// <summary>
        /// After the host's <c>Compose()</c>: tells the scrollbar how tall the list is and puts the
        /// scroll position back. Never throws.
        /// </summary>
        public void AfterCompose(GuiComposer composer, float scroll)
        {
            try
            {
                if (composer == null || clipBounds == null || listBounds == null) return;

                listBounds.CalcWorldBounds();
                clipBounds.CalcWorldBounds();
                composer.GetScrollbar(ScrollbarKey)?.SetHeights((float)clipBounds.fixedHeight, (float)listBounds.fixedHeight);
                ModListScroll.Restore(composer, ScrollbarKey, clipBounds, listBounds, scroll);
            }
            catch (Exception e)
            {
                Log("could not size the settings list: " + e.Message);
            }
        }

        /// <summary>The rows of the list: headings, one row per setting, the range and error lines under them.</summary>
        private void FillRows(ICoreClientAPI api, FileState state, bool readOnly, double innerWidth, double scale)
        {
            double y = 0.0;

            if (state == null || state.Document == null || state.Model == null)
            {
                string reason = state?.OpenError ?? "the file is missing";
                AddText(api, "Could not open this file: " + ModUpdateRules.AsciiLine(reason, 200), CairoFont.WhiteSmallText().WithColor(GuiStyle.ErrorTextColor), 0.0, y, innerWidth, 60.0, multiline: true, scale);
                return;
            }

            if (state.Edits.Count == 0)
            {
                AddText(api, "This file has no settings to show.", DimFont(CairoFont.WhiteSmallText()), 0.0, y, innerWidth, RowHeight, multiline: false, scale);
                return;
            }

            bool anyReset = false;
            if (!readOnly)
            {
                foreach (ConfigSettingEdit edit in state.Edits) anyReset |= edit.CanReset;
            }

            double resetWidth = anyReset ? ButtonWidth("Reset", scale) : 0.0;
            double controlWidth = Math.Clamp(innerWidth * 0.42, 110.0, 320.0);
            double controlX = Math.Max(60.0, innerWidth - resetWidth - (anyReset ? 8.0 : 0.0) - controlWidth);
            double labelWidth = Math.Max(40.0, controlX - 10.0);

            int editIndex = 0;
            foreach (ConfigDisplayItem item in state.Model.Items)
            {
                if (item is ConfigDisplayHeading heading)
                {
                    bool top = heading.Level <= 0;
                    if (y > 0.0) y += top ? 10.0 : 4.0;

                    CairoFont font = top
                        ? CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold)
                        : DimFont(CairoFont.WhiteSmallText().WithWeight(FontWeight.Bold), 0.8);
                    double h = top ? 28.0 : 24.0;
                    AddText(api, ModUpdateRules.AsciiLine(heading.Title, 120), font, 0.0, y, innerWidth, h, multiline: false, scale);
                    y += h + 2.0;
                    continue;
                }

                if (!(item is ConfigDisplaySetting) || editIndex >= state.Edits.Count) continue;

                ConfigSettingEdit row = state.Edits[editIndex++];
                y = AddSettingRow(api, row, readOnly, y, labelWidth, controlX, controlWidth, innerWidth, resetWidth, scale);
            }
        }

        private double AddSettingRow(ICoreClientAPI api, ConfigSettingEdit edit, bool readOnly, double y, double labelWidth,
            double controlX, double controlWidth, double innerWidth, double resetWidth, double scale)
        {
            ConfigDisplaySetting setting = edit.Setting;

            // The name: wrapped onto a second line rather than cut, and cut only past that.
            CairoFont labelFont = CairoFont.WhiteSmallText();
            string title = ModUpdateRules.AsciiLine(setting.Title, 120);
            List<string> lines = LabelLines(title, labelFont, labelWidth, scale);
            double inkWidth = 0.0;
            for (int i = 0; i < lines.Count; i++)
            {
                container.Add(new GuiElementStaticText(api, lines[i], EnumTextOrientation.Left,
                    ElementBounds.Fixed(0.0, y + 4.0 + i * LabelLineHeight, labelWidth, 22.0), labelFont));
                inkWidth = Math.Max(inkWidth, MeasureUnscaled(lines[i], labelFont, scale));
            }

            int lineCount = Math.Max(1, lines.Count);
            bool cut = lines.Count > 0 && lines[lines.Count - 1].EndsWith(LabelWrap.Ellipsis, StringComparison.Ordinal)
                       && !title.EndsWith(LabelWrap.Ellipsis, StringComparison.Ordinal);

            // Hover text over the name itself (its ink, not the whole column), shown by the editor's
            // one tooltip element. No zone at all when there is nothing to say.
            string hover = HoverText(edit, cut ? title : null);
            if (hover != null && listBounds != null)
            {
                ElementBounds zone = ElementBounds.Fixed(0.0, y + 2.0, Math.Min(labelWidth, Math.Max(16.0, inkWidth + 6.0)),
                    (lineCount - 1) * LabelLineHeight + 24.0);
                listBounds.WithChild(zone);
                tooltipZones.Add(new GuiElementConfigTooltip.Zone { Bounds = zone, Text = hover });
            }

            GuiElementControl control = CreateControl(api, edit, ElementBounds.Fixed(controlX, y, controlWidth, RowHeight));
            if (control != null)
            {
                control.Enabled = !readOnly;
                container.Add(control);
            }

            if (!readOnly && edit.CanReset)
            {
                ConfigSettingEdit target = edit;
                CairoFont font = CairoFont.SmallButtonText();
                CairoFont hoverFont = CairoFont.SmallButtonText();
                hoverFont.Color = (double[])GuiStyle.ActiveButtonTextColor.Clone();

                GuiElementTextButton reset = new GuiElementTextButton(api, "Reset", font, hoverFont, () => OnReset(target),
                    ElementBounds.Fixed(innerWidth - resetWidth, y + 1.0, resetWidth, RowHeight - 2.0));
                reset.SetOrientation(font.Orientation);
                container.Add(reset);
            }

            y += Math.Max(RowHeight, 4.0 + (lineCount - 1) * LabelLineHeight + 22.0) + 2.0;

            if (edit.Control == ConfigControl.List)
            {
                AddText(api, ListHint, DimFont(CairoFont.WhiteDetailText()), 0.0, y, labelWidth, NoteHeight, multiline: false, scale);
                y += NoteHeight;
            }

            string range = RangeLine(setting);
            if (range != null)
            {
                AddText(api, range, DimFont(CairoFont.WhiteDetailText()), 0.0, y, labelWidth, NoteHeight, multiline: false, scale);
                y += NoteHeight;
            }

            if (!string.IsNullOrEmpty(edit.Error))
            {
                CairoFont font = CairoFont.WhiteDetailText().WithColor(GuiStyle.ErrorTextColor);
                AddText(api, ModUpdateRules.AsciiLine(setting.Title, 60) + ": " + ModUpdateRules.AsciiLine(edit.Error, 200), font, 0.0, y, innerWidth, 18.0, multiline: false, scale);
                y += 18.0;
            }

            return y + RowGap;
        }

        /// <summary>The vanilla control for a setting, already showing the edit's value; null for none.</summary>
        private GuiElementControl CreateControl(ICoreClientAPI api, ConfigSettingEdit edit, ElementBounds bounds)
        {
            switch (edit.Control)
            {
                case ConfigControl.Switch:
                {
                    GuiElementSwitch toggle = new GuiElementSwitch(api, on =>
                    {
                        edit.Value = new JValue(on);
                        edit.Error = null;
                    }, ElementBounds.Fixed(bounds.fixedX, bounds.fixedY, RowHeight, RowHeight), RowHeight);
                    toggle.SetValue(edit.Value != null && edit.Value.Type == JTokenType.Boolean && (bool)edit.Value);
                    return toggle;
                }

                case ConfigControl.Slider:
                {
                    ConfigSliderScale scale = edit.Slider;
                    GuiElementSlider slider = new GuiElementSlider(api, position =>
                    {
                        edit.SetSliderPosition(position);
                        return true;
                    }, bounds)
                    {
                        TooltipExceedClipBounds = true,
                        ShowTextWhenResting = true,
                        OnSliderTooltip = position => scale.Format(position),
                        OnSliderRestingText = position => scale.Format(position)
                    };
                    slider.SetValues(edit.SliderPosition, 0, scale.Positions, 1);
                    return slider;
                }

                case ConfigControl.Number:
                {
                    GuiElementNumberInput number = new GuiElementNumberInput(api, bounds, text =>
                    {
                        edit.Text = text;
                    }, CairoFont.WhiteSmallText())
                    {
                        IntMode = edit.IsIntegerNumber
                    };

                    double? step = edit.Setting.Step;
                    if (step.HasValue && step.Value > 0 && step.Value < float.MaxValue) number.Interval = (float)step.Value;

                    number.SetValue(edit.Text ?? "");
                    return number;
                }

                case ConfigControl.Dropdown:
                {
                    IReadOnlyList<ConfigDisplayOption> options = edit.Setting.Options;
                    int selected = edit.OptionIndex;

                    // A value that is none of the options keeps its own entry, so opening the file never
                    // changes it - vanilla's customize screen does the same (it appends the stray value).
                    JToken stray = selected < 0 ? edit.Value?.DeepClone() : null;
                    int count = options.Count + (stray != null ? 1 : 0);

                    string[] values = new string[count];
                    string[] names = new string[count];
                    for (int i = 0; i < options.Count; i++)
                    {
                        values[i] = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        names[i] = ModUpdateRules.AsciiLine(options[i]?.Label, 60);
                    }

                    if (stray != null)
                    {
                        values[count - 1] = (count - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        names[count - 1] = ModUpdateRules.AsciiLine(ConfigSettingEdit.TextOf(stray, ConfigControl.Json), 50) + " (not a listed choice)";
                        selected = count - 1;
                    }

                    int optionCount = options.Count;
                    return new GuiElementDropDown(api, values, names, Math.Max(0, selected), (code, on) =>
                    {
                        if (!on || !int.TryParse(code, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int index)) return;

                        if (index < optionCount) edit.SelectOption(index);
                        else if (stray != null)
                        {
                            edit.Value = stray.DeepClone();
                            edit.Error = null;
                        }
                    }, bounds, CairoFont.WhiteSmallText(), false);
                }

                case ConfigControl.Text:
                case ConfigControl.List:
                case ConfigControl.Json:
                default:
                {
                    GuiElementTextInput input = new GuiElementTextInput(api, bounds, text =>
                    {
                        edit.Text = text;
                    }, CairoFont.WhiteSmallText());
                    input.SetValue(edit.Text ?? "");
                    return input;
                }
            }
        }

        // ---------------------------------------------------------------- handlers

        private void OnFileSelected(string code, bool selected)
        {
            try
            {
                if (!selected || !int.TryParse(code, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int index)) return;
                if (index == fileIndex || index < 0 || index >= group.Files.Count) return;

                fileIndex = index;
                host.Recompose?.Invoke();
            }
            catch (Exception e)
            {
                Log("could not switch files: " + e.Message);
            }
        }

        private bool OnReset(ConfigSettingEdit edit)
        {
            try
            {
                edit?.ResetToDefault();
                host.Recompose?.Invoke();
            }
            catch (Exception e)
            {
                Log("could not reset a setting: " + e.Message);
            }

            return true;
        }

        /// <summary>
        /// The vanilla customize screen's scroll handler: move the list, and close any open dropdown,
        /// whose popup would otherwise stay where the row was.
        /// </summary>
        private void OnScroll(float value)
        {
            try
            {
                if (listBounds == null) return;

                listBounds.fixedY = 0.0 - value;
                listBounds.CalcWorldBounds();

                if (container == null) return;
                foreach (GuiElement element in container.Elements)
                {
                    // GuiElementListMenu.Close is internal; losing focus is its public way to close.
                    if (element is GuiElementDropDown dropDown && dropDown.listMenu != null && dropDown.listMenu.IsOpened) dropDown.listMenu.OnFocusLost();
                }
            }
            catch (Exception e)
            {
                Log("could not scroll: " + e.Message);
            }
        }

        private bool OnCancel()
        {
            try
            {
                host.Close?.Invoke();
            }
            catch (Exception e)
            {
                Log("could not close the editor: " + e.Message);
            }

            return true;
        }

        /// <summary>
        /// Save: every changed value is checked against a fresh read of the file - the file as it is
        /// on disk now, so a change the mod made since the editor opened survives - and if any is
        /// invalid nothing is written and the reasons show under each setting. A file whose comments
        /// cannot all be kept asks first. Then the values are written in, the file saved atomically,
        /// and the editor re-reads it so it shows exactly what is on disk.
        /// </summary>
        private bool OnSave()
        {
            FileState state = null;
            try
            {
                state = Current;
                if (state?.Document == null || IsReadOnly(state)) return true;

                foreach (ConfigSettingEdit edit in state.Edits) edit.Error = null;

                List<ConfigSettingEdit> changed = new List<ConfigSettingEdit>();
                foreach (ConfigSettingEdit edit in state.Edits)
                {
                    if (edit.Changed) changed.Add(edit);
                }

                if (changed.Count == 0)
                {
                    SetStatus(state, "No changes to save.", StatusKind.Neutral);
                    host.Recompose?.Invoke();
                    return true;
                }

                if (!ConfigCatalog.TryOpen(state.Entry, out ConfigDocument fresh, out _, out string openError))
                {
                    SetStatus(state, "Could not read the file again: " + openError + ". Nothing was saved.", StatusKind.Error);
                    host.Recompose?.Invoke();
                    return true;
                }

                int invalid = 0;
                List<KeyValuePair<ConfigSettingEdit, JToken>> writes = new List<KeyValuePair<ConfigSettingEdit, JToken>>();
                foreach (ConfigSettingEdit edit in changed)
                {
                    JToken existing = fresh.Get(edit.Setting.Path);
                    if (existing == null)
                    {
                        edit.Error = "no longer in the file";
                        invalid++;
                        continue;
                    }

                    if (!edit.TryGetValue(existing, out JToken value, out string error))
                    {
                        edit.Error = error ?? "not a valid value";
                        invalid++;
                        continue;
                    }

                    writes.Add(new KeyValuePair<ConfigSettingEdit, JToken>(edit, value));
                }

                if (invalid > 0)
                {
                    SetStatus(state, (invalid == 1 ? "1 value needs fixing" : invalid + " values need fixing") + "; nothing was saved.", StatusKind.Error);
                    host.Recompose?.Invoke();
                    return true;
                }

                if (fresh.CommentsDropped && host.Confirm != null)
                {
                    int lost = Math.Max(1, fresh.CommentsInText - fresh.CommentsKept);
                    string body = "Saving will remove " + lost + (lost == 1 ? " comment" : " comments") + " from this file.\n\n" +
                                  "The game's JSON reader cannot keep a comment that sits between settings. Every value, and comments inside lists, are kept.";

                    object question = new object();
                    pendingQuestion = question;
                    FileState target = state;
                    host.Confirm("Remove comments?", body, "Save", confirmed =>
                    {
                        if (!ReferenceEquals(pendingQuestion, question)) return;
                        pendingQuestion = null;

                        try
                        {
                            if (confirmed) Commit(target, fresh, writes);
                            else SetStatus(target, "Not saved.", StatusKind.Neutral);
                        }
                        catch (Exception e)
                        {
                            Log("saving failed: " + e.Message);
                            SetStatus(target, "Could not save: " + e.Message, StatusKind.Error);
                        }

                        host.Recompose?.Invoke();
                    });
                    return true;
                }

                pendingQuestion = null;
                Commit(state, fresh, writes);
                host.Recompose?.Invoke();
            }
            catch (Exception e)
            {
                Log("saving failed: " + e.Message);
                if (state != null) SetStatus(state, "Could not save: " + e.Message, StatusKind.Error);
                host.Recompose?.Invoke();
            }

            return true;
        }

        /// <summary>Writes the checked values into the fresh document and saves it; the status says how it went.</summary>
        private void Commit(FileState state, ConfigDocument fresh, List<KeyValuePair<ConfigSettingEdit, JToken>> writes)
        {
            int failed = 0;
            foreach (KeyValuePair<ConfigSettingEdit, JToken> write in writes)
            {
                if (fresh.TrySet(write.Key.Setting.Path, write.Value, out string error)) continue;

                write.Key.Error = error ?? "could not be written";
                failed++;
            }

            // The fresh document is thrown away: the file on disk is untouched.
            if (failed > 0)
            {
                SetStatus(state, (failed == 1 ? "1 value needs fixing" : failed + " values need fixing") + "; nothing was saved.", StatusKind.Error);
                return;
            }

            if (!ConfigCatalog.Save(state.Entry, fresh, out string saveError))
            {
                SetStatus(state, "Could not save: " + (saveError ?? "unknown error"), StatusKind.Error);
                return;
            }

            ConfigApplies applies = state.Model?.Applies ?? ConfigApplies.NextWorldLoad;
            Reopen(state);

            // A "live" file is one the mod itself re-reads while running (declared; BetterMods'
            // own live reload is a later slice), so only the default case needs the world-load line.
            string saved = applies == ConfigApplies.NextWorldLoad
                ? "Saved. Changes take effect the next time a world loads."
                : "Saved.";
            SetStatus(state, saved, StatusKind.Success);
        }

        // ---------------------------------------------------------------- state

        /// <summary>The file on show, opened on first look. Null when the group has no files.</summary>
        private FileState Current
        {
            get
            {
                if (group.Files.Count == 0) return null;

                fileIndex = Math.Clamp(fileIndex, 0, group.Files.Count - 1);
                if (files.TryGetValue(fileIndex, out FileState state)) return state;

                state = new FileState { Entry = group.Files[fileIndex] };
                Reopen(state);
                files[fileIndex] = state;
                return state;
            }
        }

        /// <summary>(Re)reads a file: document, display model and a fresh edit per setting. Never throws.</summary>
        private static void Reopen(FileState state)
        {
            state.Document = null;
            state.Model = null;
            state.OpenError = null;
            state.Edits = new List<ConfigSettingEdit>();

            try
            {
                if (!ConfigCatalog.TryOpen(state.Entry, out ConfigDocument document, out ConfigDisplayModel model, out string error))
                {
                    state.OpenError = string.IsNullOrEmpty(error) ? "unknown error" : error;
                    return;
                }

                state.Document = document;
                state.Model = model;

                foreach (ConfigDisplayItem item in model.Items)
                {
                    if (item is ConfigDisplaySetting setting) state.Edits.Add(new ConfigSettingEdit(setting, document.Get(setting.Path)));
                }
            }
            catch (Exception e)
            {
                state.Document = null;
                state.Model = null;
                state.Edits = new List<ConfigSettingEdit>();
                state.OpenError = e.Message;
                Log("could not open " + (state.Entry?.FileName ?? "a config file") + ": " + e.Message);
            }
        }

        /// <summary>
        /// Server-side files are read-only in game on a multiplayer server: the server reads its own
        /// copy, so an edit here would change nothing that matters. The side comes from the mod's
        /// declaration; an undeclared file is <see cref="ConfigSide.Both"/> and stays editable.
        /// </summary>
        private bool IsReadOnly(FileState state)
        {
            return host.RemoteServer && state?.Model != null && state.Model.Side == ConfigSide.Server;
        }

        private static void SetStatus(FileState state, string text, StatusKind kind)
        {
            if (state == null) return;
            state.Status = text;
            state.StatusKind = kind;
        }

        // ---------------------------------------------------------------- text

        /// <summary>
        /// The hover text over a setting's name, as VTML: the full name when the label had to be cut
        /// (<paramref name="fullTitle"/>, else null), its description, its default, and for a value
        /// the mod does not describe, where it sits in the file - only when that says more than the
        /// name does (a nested path, a key that needs quoting, different casing). Null when there is
        /// nothing to say.
        /// </summary>
        private static string HoverText(ConfigSettingEdit edit, string fullTitle)
        {
            ConfigDisplaySetting setting = edit.Setting;
            StringBuilder text = new StringBuilder();

            if (!string.IsNullOrEmpty(fullTitle)) text.Append(Vtml(fullTitle));

            string description = Paragraph(setting.Description);
            if (description.Length > 0)
            {
                if (text.Length > 0) text.Append("\n\n");
                text.Append(description);
            }

            if (setting.Default != null)
            {
                if (text.Length > 0) text.Append("\n\n");
                ConfigControl shownAs = edit.Control == ConfigControl.Text || edit.Control == ConfigControl.List ? edit.Control : ConfigControl.Json;
                text.Append("<font opacity=\"0.7\">Default: ")
                    .Append(Vtml(ModUpdateRules.AsciiLine(ConfigSettingEdit.TextOf(setting.Default, shownAs), 120)))
                    .Append("</font>");
            }

            // For a value the mod does not describe, its path - but only when it says more than the
            // name already does: a nested path, a key that needs quoting, or different casing.
            string inFile = setting.Path?.ToString();
            if (!setting.Declared && !string.IsNullOrEmpty(inFile) && !string.Equals(inFile, setting.Title, StringComparison.Ordinal))
            {
                if (text.Length > 0) text.Append("\n");
                text.Append("<font opacity=\"0.7\">In the file as ").Append(Vtml(ModUpdateRules.AsciiLine(inFile, 120))).Append("</font>");
            }

            return text.Length == 0 ? null : text.ToString();
        }

        /// <summary>"Range 1 to 10" / "At least 1" / "At most 10", or null without a bound.</summary>
        private static string RangeLine(ConfigDisplaySetting setting)
        {
            if (setting.Min.HasValue && setting.Max.HasValue) return "Range " + ConfigValueRules.Format(setting.Min.Value) + " to " + ConfigValueRules.Format(setting.Max.Value);
            if (setting.Min.HasValue) return "At least " + ConfigValueRules.Format(setting.Min.Value);
            if (setting.Max.HasValue) return "At most " + ConfigValueRules.Format(setting.Max.Value);
            return null;
        }

        /// <summary>A description as VTML: line breaks kept, each line ASCII and escaped, capped.</summary>
        private static string Paragraph(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";

            List<string> lines = new List<string>();
            foreach (string raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string line = ModUpdateRules.AsciiLine(raw, 300);
                if (line.Length == 0) continue;
                if (lines.Count == 10) break;
                lines.Add(Vtml(line));
            }

            return string.Join("\n", lines);
        }

        private static string Vtml(string text)
        {
            return string.IsNullOrEmpty(text) ? "" : text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        /// <summary>A setting name broken to fit <paramref name="width"/> (unscaled) on up to <see cref="MaxLabelLines"/> lines.</summary>
        private static List<string> LabelLines(string title, CairoFont font, double width, double scale)
        {
            List<string> lines = LabelWrap.Wrap(title, width, text => MeasureUnscaled(text, font, scale), MaxLabelLines);
            if (lines.Count == 0) lines.Add("");
            return lines;
        }

        /// <summary>The unscaled width of one line in <paramref name="font"/>; a rough estimate if measuring fails.</summary>
        private static double MeasureUnscaled(string text, CairoFont font, double scale)
        {
            if (string.IsNullOrEmpty(text)) return 0.0;

            try
            {
                return font.GetTextExtents(text).XAdvance / scale;
            }
            catch (Exception)
            {
                return 8.0 * text.Length;
            }
        }

        /// <summary>True while any dropdown of the editor (the file picker or a setting's) has its list open.</summary>
        private bool AnyDropDownOpen(GuiComposer composer)
        {
            if (group.Files.Count > 1 && composer?.GetElement(FileDropDownKey) is GuiElementDropDown files && files.listMenu != null && files.listMenu.IsOpened) return true;

            GuiElementContainer list = container;
            if (list == null) return false;

            foreach (GuiElement element in list.Elements)
            {
                if (element is GuiElementDropDown dropDown && dropDown.listMenu != null && dropDown.listMenu.IsOpened) return true;
            }

            return false;
        }

        private void AddText(ICoreClientAPI api, string text, CairoFont font, double x, double y, double width, double height, bool multiline, double scale)
        {
            string shown = multiline ? text ?? "" : Elide(text, font, width, scale);
            container.Add(new GuiElementStaticText(api, shown, EnumTextOrientation.Left, ElementBounds.Fixed(x, y, width, height), font));
        }

        /// <summary>One line cut to fit <paramref name="width"/> (unscaled), ASCII only.</summary>
        private static string Elide(string text, CairoFont font, double width, double scale)
        {
            string line = ModUpdateRules.AsciiLine(text ?? "", 300);
            try
            {
                return ModCellLayout.Elide(line, font, width * scale);
            }
            catch (Exception)
            {
                return line;
            }
        }

        private static CairoFont DimFont(CairoFont font, double alpha = 0.6)
        {
            double[] color = (double[])font.Color.Clone();
            color[3] = alpha;
            font.Color = color;
            return font;
        }

        private static CairoFont StatusFont(StatusKind kind)
        {
            CairoFont font = CairoFont.WhiteDetailText();
            switch (kind)
            {
                case StatusKind.Success: return font.WithColor(GuiStyle.SuccessTextColor);
                case StatusKind.Warning: return font.WithColor(GuiStyle.WarningTextColor);
                case StatusKind.Error: return font.WithColor(GuiStyle.ErrorTextColor);
                default: return font;
            }
        }

        /// <summary>A small button's outer width, unscaled, the way <c>GuiElementTextButton</c> sizes itself.</summary>
        private static double ButtonWidth(string text, double scale)
        {
            try
            {
                return CairoFont.SmallButtonText().GetTextExtents(text ?? "").Width / scale + 1.0 + 2.0 * 6.0;
            }
            catch (Exception)
            {
                return 9.0 * (text?.Length ?? 0) + 12.0;
            }
        }

        private static double GuiScale()
        {
            double scale = RuntimeEnv.GUIScale;
            return scale > 0.01 ? scale : 1.0;
        }

        /// <summary>Braces doubled: the game's logger formats even one-argument lines (NOTES, "Log lines are format strings").</summary>
        private static void Log(string line)
        {
            BetterModsModSystem.Logger?.Warning(("[BetterMods] Config editor: " + line).Replace("{", "{{").Replace("}", "}}"));
        }
    }
}
