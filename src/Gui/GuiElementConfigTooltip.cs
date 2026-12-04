using System;
using System.Collections.Generic;
using Vintagestory.API.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// The config editor's hover text: ONE <see cref="GuiElementHoverText"/> for the whole settings
    /// list, added to the composer after the list (outside its clip), that shows the text of
    /// whichever setting name is under the mouse. The same approach as
    /// <see cref="GuiElementModCardTooltip"/>.
    /// <para>
    /// Why not one vanilla hover element per row inside the list's <see cref="GuiElementContainer"/>
    /// (what the editor did first): the container renders its children in insertion order, so a
    /// row's tooltip was drawn before the rows below it, whose controls then painted through it; and
    /// each row's hover zone was the whole label column for the full row height while vanilla puts
    /// the box 10/15 px right of and below the cursor - so hovering the lower half of one name put
    /// that name's tooltip squarely over the NEXT row's name, where it read as the next row's text
    /// covering its label. Vanilla's own customize screen at least adds all its hover elements after
    /// every row (<c>GuiScreenWorldCustomize.InitGui</c>). Here the zones are each name's own ink
    /// (<see cref="Zone"/>), only a mouse inside the list's clip counts, and the element's
    /// <see cref="GuiElementHoverText.DrawOrder"/> puts it after everything else in the composer.
    /// </para>
    /// <para>
    /// Zone bounds must be children of the list's bounds so they scroll with it. The text is
    /// recomposed only when the hovered zone's text changes. Never throws: a failure switches it off.
    /// </para>
    /// </summary>
    internal sealed class GuiElementConfigTooltip : GuiElementHoverText
    {
        /// <summary>One hover zone: the bounds of a setting's name and what to show over it (VTML).</summary>
        public sealed class Zone
        {
            public ElementBounds Bounds;
            public string Text;
        }

        private readonly ElementBounds clipBounds;
        private readonly IReadOnlyList<Zone> zones;
        private readonly Func<bool> suppressed;

        private string shownText;
        private bool failed;

        /// <param name="bounds">Any bounds the composer can hold; the box is placed at the mouse.</param>
        /// <param name="clipBounds">The list's clip - only a hover inside it counts.</param>
        /// <param name="zones">The hover zones, read each frame.</param>
        /// <param name="suppressed">True while the tooltip must not show (a dropdown is open).</param>
        public GuiElementConfigTooltip(ICoreClientAPI capi, int unscaledMaxWidth, ElementBounds bounds, ElementBounds clipBounds,
            IReadOnlyList<Zone> zones, Func<bool> suppressed)
            : base(capi, "", CairoFont.WhiteSmallText(), unscaledMaxWidth, bounds)
        {
            this.clipBounds = clipBounds;
            this.zones = zones;
            this.suppressed = suppressed;

            // Shown and hidden from RenderInteractiveElements below, not by vanilla's own test
            // against this element's bounds.
            SetAutoDisplay(false);
            SetVisible(true);
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (failed) return;

            try
            {
                string text = HoveredText();
                if (string.IsNullOrEmpty(text)) return;

                if (!string.Equals(text, shownText, StringComparison.Ordinal))
                {
                    shownText = text;
                    SetNewText(text);
                }

                base.RenderInteractiveElements(deltaTime);
            }
            catch (Exception e)
            {
                // Once, not per frame: a broken tooltip is not worth a log flood or a crash.
                failed = true;
                BetterModsModSystem.Logger?.Error("[BetterMods] The config editor's hover text failed and is switched off for this screen.");
                BetterModsModSystem.Logger?.Error(e);
            }
        }

        private string HoveredText()
        {
            if (zones == null || zones.Count == 0) return null;
            if (suppressed != null && suppressed()) return null;

            int mouseX = api.Input.MouseX;
            int mouseY = api.Input.MouseY;
            if (clipBounds == null || !clipBounds.PointInside(mouseX, mouseY)) return null;

            foreach (Zone zone in zones)
            {
                if (zone?.Bounds != null && zone.Bounds.PointInside(mouseX, mouseY)) return zone.Text;
            }

            return null;
        }
    }
}
