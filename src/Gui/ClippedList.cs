using System;
using System.Collections.Generic;
using BetterMods.Localization;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace BetterMods.Gui
{
    /// <summary>
    /// The single way BetterMods builds a scrolling list of controls: a vanilla
    /// <see cref="GuiElementContainer"/> inside a <c>BeginClip</c>, the way vanilla's world-customize
    /// screen does it, with two guarantees the bare container does not give.
    /// <list type="number">
    /// <item><b>Only clip-aware elements.</b> <see cref="Add{T}"/> takes nothing but an
    /// <see cref="IClipAwareElement"/> (made by <see cref="ClippedControls"/>), and static text through
    /// <see cref="AddText"/>. A stock text or number input cannot get in, so no row can paint over the
    /// dialog or switch the clip off for the rows after it (NOTES, "Clipped lists").</item>
    /// <item><b>A list texture the GPU can hold.</b> The container composes ALL its rows onto ONE
    /// Cairo surface the full height of the list (<c>GuiElementContainer.ComposeList</c>), scaled by the
    /// GUI scale. Past Cairo's 32767 px or the card's texture limit that surface fails and every label
    /// vanishes. Rows whose bottom would pass <see cref="MaxContentHeight"/> are refused, counted, and
    /// summed up in one line at the end of the list (<see cref="Finish"/>); the first time that happens
    /// in a session it is logged. Callers page their content against the same limit so the backstop
    /// should never fire.</item>
    /// </list>
    /// <para>
    /// The container is added to the composer BEFORE any row (<see cref="AddTo"/> does it), because
    /// <c>GuiElementContainer.Add</c> copies the container's <c>InsideClipBounds</c> into each row at add
    /// time - a row added first would stay clickable scrolled out of view.
    /// </para>
    /// <para>Never throws out of its public members; a failure skips the element and logs.</para>
    /// </summary>
    internal sealed class ClippedList
    {
        /// <summary>
        /// The tallest list texture this class lets the container compose, in screen pixels. Cairo's own
        /// limit is 32767 and a GL texture's is the card's <c>GL_MAX_TEXTURE_SIZE</c> - 16384 on most
        /// current cards, 8192 on some older ones the game still runs on - so 8192 is safe everywhere.
        /// </summary>
        public const double SafeMaxTextureHeight = 8192.0;

        /// <summary>
        /// Unscaled height the container adds around its rows: 10 cell spacing below the lowest row plus
        /// the list bounds' padding (callers use 10 each side), with slack for rounding.
        /// </summary>
        private const double ContainerOverhead = 40.0;

        /// <summary>Unscaled room kept free at the bottom for the "N more" line.</summary>
        private const double OverflowNoteHeight = 22.0;

        private static bool overflowLogged;

        private readonly ICoreClientAPI api;
        private readonly GuiElementContainer container;
        private readonly double maxBottom;
        private readonly string name;

        private double lowestBottom;
        private int refused;

        private ClippedList(ICoreClientAPI api, GuiElementContainer container, double maxBottom, string name)
        {
            this.api = api;
            this.container = container;
            this.maxBottom = maxBottom;
            this.name = name;
        }

        /// <summary>
        /// The tallest a list's content may be (bottom of its lowest row, unscaled, relative to the list
        /// bounds) at <paramref name="guiScale"/> so the composed texture stays under
        /// <see cref="SafeMaxTextureHeight"/>. Never below 200, so a list always shows something.
        /// </summary>
        public static double MaxContentHeight(double guiScale)
        {
            double scale = guiScale > 0.01 ? guiScale : 1.0;
            return Math.Max(200.0, SafeMaxTextureHeight / scale - ContainerOverhead - OverflowNoteHeight);
        }

        /// <summary><see cref="MaxContentHeight(double)"/> at the current GUI scale.</summary>
        public static double MaxContentHeight()
        {
            return MaxContentHeight(RuntimeEnv.GUIScale);
        }

        /// <summary>
        /// Adds a clip over <paramref name="clipBounds"/> holding a new container at
        /// <paramref name="listBounds"/> (tabbable, so the container takes keyboard focus) and returns the
        /// list to fill. <paramref name="name"/> only labels log lines. Null if the composer refused it.
        /// </summary>
        public static ClippedList AddTo(GuiComposer composer, ElementBounds clipBounds, ElementBounds listBounds, string key, string name)
        {
            if (composer == null || clipBounds == null || listBounds == null) return null;

            try
            {
                GuiElementContainer container = new GuiElementContainer(composer.Api, listBounds) { Tabbable = true };
                composer.BeginClip(clipBounds)
                    .AddInteractiveElement(container, key)
                    .EndClip();

                return new ClippedList(composer.Api, container, MaxContentHeight(), name ?? key ?? "list");
            }
            catch (Exception e)
            {
                ClipGuard.LogOnce("addto:" + (name ?? key), "could not add the " + (name ?? key) + " list: " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// Adds a clip-aware element to a clip that is not a container (a composer's own
        /// <c>BeginClip</c>/<c>BeginChildElements</c>): the same type rule as <see cref="Add{T}"/>.
        /// Call between the caller's <c>BeginClip</c> and <c>EndClip</c>.
        /// </summary>
        public static T AddInteractive<T>(GuiComposer composer, T element, string key) where T : GuiElement, IClipAwareElement
        {
            if (composer == null || element == null) return null;

            composer.AddInteractiveElement(element, key);
            return element;
        }

        /// <summary>The API the list's elements are built with.</summary>
        public ICoreClientAPI Api => api;

        /// <summary>The list's rows, in insertion order (read-only use: closing an open dropdown, say).</summary>
        public IReadOnlyList<GuiElement> Elements => container.Elements;

        /// <summary>How many elements the height guard turned away.</summary>
        public int Refused => refused;

        /// <summary>Bottom of the lowest element accepted so far, unscaled.</summary>
        public double ContentHeight => lowestBottom;

        /// <summary>
        /// Adds a clip-aware control (from <see cref="ClippedControls"/>). Returns it, or null when it
        /// would make the list too tall to compose (counted in <see cref="Refused"/>) or adding failed.
        /// </summary>
        public T Add<T>(T element) where T : GuiElement, IClipAwareElement
        {
            return AddChecked(element) ? element : null;
        }

        /// <summary>A line of static text, baked into the list's texture (it draws nothing per frame).</summary>
        public GuiElementStaticText AddText(string text, CairoFont font, EnumTextOrientation orientation, ElementBounds bounds)
        {
            if (bounds == null || font == null) return null;

            GuiElementStaticText element = new GuiElementStaticText(api, text ?? "", orientation, bounds, font);
            return AddChecked(element) ? element : null;
        }

        /// <summary>
        /// After the last row: when the height guard refused anything, one dim line under the last
        /// accepted row says how many. Safe to call when nothing was refused (does nothing).
        /// </summary>
        public void Finish(double width)
        {
            if (refused == 0) return;

            try
            {
                CairoFont font = CairoFont.WhiteDetailText();
                double[] color = (double[])font.Color.Clone();
                color[3] = 0.6;
                font.Color = color;

                string text = Tr.N(refused,
                    "{0} more row could not be shown: the list is too tall for one screen.",
                    "{0} more rows could not be shown: the list is too tall for one screen.");

                container.Add(new GuiElementStaticText(api, text, EnumTextOrientation.Left,
                    ElementBounds.Fixed(0.0, lowestBottom + 2.0, Math.Max(40.0, width), 18.0), font));
            }
            catch (Exception e)
            {
                ClipGuard.LogOnce("finish:" + name, "could not add the overflow line to the " + name + " list: " + e.Message);
            }
        }

        private bool AddChecked(GuiElement element)
        {
            if (element == null) return false;

            try
            {
                ElementBounds bounds = element.Bounds;
                double bottom = bounds == null ? 0.0 : bounds.fixedY + bounds.fixedHeight + 2.0 * bounds.fixedPaddingY;
                if (bottom > maxBottom)
                {
                    refused++;
                    if (!overflowLogged)
                    {
                        overflowLogged = true;
                        BetterModsModSystem.Logger?.Warning(("[BetterMods] The " + name + " list is taller than a texture can hold (limit "
                            + Math.Round(maxBottom) + " unscaled px at GUI scale " + RuntimeEnv.GUIScale
                            + "); rows past it are not shown. Logged once per session.").Replace("{", "{{").Replace("}", "}}"));
                    }

                    return false;
                }

                container.Add(element);
                lowestBottom = Math.Max(lowestBottom, bottom);
                return true;
            }
            catch (Exception e)
            {
                ClipGuard.LogOnce("add:" + name, "could not add a row to the " + name + " list: " + e.Message);
                return false;
            }
        }
    }
}
