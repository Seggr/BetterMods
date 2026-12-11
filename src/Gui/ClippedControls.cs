using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace BetterMods.Gui
{
    /// <summary>
    /// Marks an element that is safe inside a scrolling clip (<c>BeginClip</c>): it draws nothing while
    /// it is scrolled out of view, and it leaves the clip's scissor exactly as it found it. Only such
    /// elements may go into a <see cref="ClippedList"/> (its <c>Add</c> is constrained to this
    /// interface), and every interactive element BetterMods puts in a clip implements it.
    /// </summary>
    internal interface IClipAwareElement
    {
    }

    /// <summary>
    /// The one place that creates interactive controls for a scrolling list. Every method returns the
    /// clip-aware variant of a stock control; add the result with <see cref="ClippedList.Add{T}"/>.
    /// <para>
    /// Why the stock controls are not enough (NOTES, "Clipped lists"): <c>GuiElementTextInput</c> (and
    /// so <c>GuiElementNumberInput</c>) scissors its text to its OWN bounds and then turns scissoring
    /// OFF, so its value draws over the dialog when its row is scrolled away and every element drawn
    /// after it in the same clip is unclipped. The other stock controls draw under whatever scissor
    /// is active, so they leak as soon as an input before them has broken it.
    /// </para>
    /// </summary>
    internal static class ClippedControls
    {
        public static GuiElementClippedTextInput TextInput(ICoreClientAPI api, ElementBounds bounds, Action<string> onTextChanged, CairoFont font)
        {
            return new GuiElementClippedTextInput(api, bounds, onTextChanged, font);
        }

        public static GuiElementClippedNumberInput NumberInput(ICoreClientAPI api, ElementBounds bounds, Action<string> onTextChanged, CairoFont font)
        {
            return new GuiElementClippedNumberInput(api, bounds, onTextChanged, font);
        }

        public static GuiElementClippedSwitch Switch(ICoreClientAPI api, Action<bool> onToggled, ElementBounds bounds, double size)
        {
            return new GuiElementClippedSwitch(api, onToggled, bounds, size);
        }

        public static GuiElementClippedSlider Slider(ICoreClientAPI api, ActionConsumable<int> onNewValue, ElementBounds bounds)
        {
            return new GuiElementClippedSlider(api, onNewValue, bounds);
        }

        public static GuiElementClippedDropDown DropDown(ICoreClientAPI api, string[] values, string[] names, int selectedIndex,
            SelectionChangedDelegate onSelectionChanged, ElementBounds bounds, CairoFont font, bool multiSelect)
        {
            return new GuiElementClippedDropDown(api, values, names, selectedIndex, onSelectionChanged, bounds, font, multiSelect);
        }

        public static GuiElementClippedTextButton TextButton(ICoreClientAPI api, string text, CairoFont font, CairoFont hoverFont,
            ActionConsumable onClick, ElementBounds bounds)
        {
            return new GuiElementClippedTextButton(api, text, font, hoverFont, onClick, bounds);
        }
    }

    /// <summary>
    /// The clip tests and the scissor repair the clip-aware controls share. Pure reads of the element's
    /// render bounds against its <c>InsideClipBounds</c> - the bounds <c>BeginClip</c> pushed, which
    /// <c>GuiElementContainer.Add</c> and <c>GuiComposer.AddInteractiveElement</c> copy into every element
    /// inside the clip. An element with no clip bounds is never considered outside.
    /// </summary>
    internal static class ClipGuard
    {
        /// <summary>Rounding slack in screen pixels: render coordinates are doubles, the scissor is whole pixels.</summary>
        private const double Slack = 1.0;

        private static readonly HashSet<string> LoggedFailures = new HashSet<string>();

        /// <summary>True when the element's whole box is inside its clip (or it has no clip).</summary>
        public static bool FullyInside(GuiElement element)
        {
            ElementBounds clip = element?.InsideClipBounds;
            if (clip == null) return true;

            ElementBounds bounds = element.Bounds;
            if (bounds == null) return false;

            return bounds.renderX >= clip.renderX - Slack
                   && bounds.renderY >= clip.renderY - Slack
                   && bounds.renderX + bounds.OuterWidth <= clip.renderX + clip.InnerWidth + Slack
                   && bounds.renderY + bounds.OuterHeight <= clip.renderY + clip.InnerHeight + Slack;
        }

        /// <summary>True when any part of the element's box is inside its clip (or it has no clip).</summary>
        public static bool Overlaps(GuiElement element)
        {
            ElementBounds clip = element?.InsideClipBounds;
            if (clip == null) return true;

            ElementBounds bounds = element.Bounds;
            if (bounds == null) return false;

            return bounds.renderX < clip.renderX + clip.InnerWidth
                   && bounds.renderX + bounds.OuterWidth > clip.renderX
                   && bounds.renderY < clip.renderY + clip.InnerHeight
                   && bounds.renderY + bounds.OuterHeight > clip.renderY;
        }

        /// <summary>
        /// Puts the active clip back: takes the top of the scissor stack off and pushes it again, so
        /// <c>RenderAPIBase.PushScissor</c> re-applies exactly the rectangle <c>BeginClip</c>'s
        /// <c>GuiElementClip</c> applied (same call, same frame-height source) and re-enables the flag.
        /// The stack ends up as it was. With an empty stack (no clip) there is nothing to restore.
        /// Verified against the live 1.22.7 <c>VintagestoryLib.dll</c> (NOTES, "Clipped lists").
        /// </summary>
        public static void Reapply(ICoreClientAPI api)
        {
            try
            {
                Stack<ElementBounds> stack = api?.Render?.ScissorStack;
                if (stack == null || stack.Count == 0) return;

                ElementBounds top = stack.Pop();
                api.Render.PushScissor(top);
            }
            catch (Exception e)
            {
                LogOnce("scissor", "could not restore a list's clip: " + e.Message);
            }
        }

        /// <summary>One warning per kind for the session: a render failure would otherwise repeat every frame.</summary>
        public static void LogOnce(string kind, string line)
        {
            lock (LoggedFailures)
            {
                if (!LoggedFailures.Add(kind ?? "")) return;
            }

            BetterModsModSystem.Logger?.Warning(("[BetterMods] Clipped list: " + line).Replace("{", "{{").Replace("}", "}}"));
        }
    }

    /// <summary>
    /// A text input for a scrolling list. Vanilla's input cannot be drawn partly (its text texture and
    /// scissor values are internal), so one that is not FULLY inside its clip is neither drawn nor
    /// hit-testable; after drawing, the clip it switched off is put back.
    /// </summary>
    internal sealed class GuiElementClippedTextInput : GuiElementTextInput, IClipAwareElement
    {
        internal GuiElementClippedTextInput(ICoreClientAPI api, ElementBounds bounds, Action<string> onTextChanged, CairoFont font)
            : base(api, bounds, onTextChanged, font)
        {
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (!ClipGuard.FullyInside(this)) return;

            ClipGuard.Reapply(api);
            try
            {
                base.RenderInteractiveElements(deltaTime);
            }
            catch (Exception e)
            {
                ClipGuard.LogOnce(nameof(GuiElementClippedTextInput), "a text field failed to draw: " + e.Message);
            }
            finally
            {
                ClipGuard.Reapply(api);
            }
        }

        public override bool IsPositionInside(int posX, int posY)
        {
            return ClipGuard.FullyInside(this) && base.IsPositionInside(posX, posY);
        }
    }

    /// <summary>The number-field counterpart of <see cref="GuiElementClippedTextInput"/>; same rules.</summary>
    internal sealed class GuiElementClippedNumberInput : GuiElementNumberInput, IClipAwareElement
    {
        internal GuiElementClippedNumberInput(ICoreClientAPI api, ElementBounds bounds, Action<string> onTextChanged, CairoFont font)
            : base(api, bounds, onTextChanged, font)
        {
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (!ClipGuard.FullyInside(this)) return;

            ClipGuard.Reapply(api);
            try
            {
                base.RenderInteractiveElements(deltaTime);
            }
            catch (Exception e)
            {
                ClipGuard.LogOnce(nameof(GuiElementClippedNumberInput), "a number field failed to draw: " + e.Message);
            }
            finally
            {
                ClipGuard.Reapply(api);
            }
        }

        public override bool IsPositionInside(int posX, int posY)
        {
            return ClipGuard.FullyInside(this) && base.IsPositionInside(posX, posY);
        }
    }

    /// <summary>A switch for a scrolling list: skipped when entirely outside its clip, drawn under the clip otherwise.</summary>
    internal sealed class GuiElementClippedSwitch : GuiElementSwitch, IClipAwareElement
    {
        internal GuiElementClippedSwitch(ICoreClientAPI api, Action<bool> onToggled, ElementBounds bounds, double size)
            : base(api, onToggled, bounds, size)
        {
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (!ClipGuard.Overlaps(this)) return;

            ClipGuard.Reapply(api);
            try
            {
                base.RenderInteractiveElements(deltaTime);
            }
            catch (Exception e)
            {
                ClipGuard.LogOnce(nameof(GuiElementClippedSwitch), "a switch failed to draw: " + e.Message);
            }
            finally
            {
                ClipGuard.Reapply(api);
            }
        }
    }

    /// <summary>
    /// A slider for a scrolling list: skipped when entirely outside its clip. Vanilla's slider pops the
    /// clip to draw its drag tooltip and pushes <c>InsideClipBounds</c> back; the repair after it keeps
    /// the stack top the clip either way.
    /// </summary>
    internal sealed class GuiElementClippedSlider : GuiElementSlider, IClipAwareElement
    {
        internal GuiElementClippedSlider(ICoreClientAPI api, ActionConsumable<int> onNewValue, ElementBounds bounds)
            : base(api, onNewValue, bounds)
        {
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (!ClipGuard.Overlaps(this)) return;

            ClipGuard.Reapply(api);
            try
            {
                base.RenderInteractiveElements(deltaTime);
            }
            catch (Exception e)
            {
                ClipGuard.LogOnce(nameof(GuiElementClippedSlider), "a slider failed to draw: " + e.Message);
            }
            finally
            {
                ClipGuard.Reapply(api);
            }
        }
    }

    /// <summary>
    /// A dropdown for a scrolling list: skipped when entirely outside its clip unless its list is open
    /// (the open list draws over the rows by design; the list's owner closes it when the list scrolls).
    /// </summary>
    internal sealed class GuiElementClippedDropDown : GuiElementDropDown, IClipAwareElement
    {
        internal GuiElementClippedDropDown(ICoreClientAPI api, string[] values, string[] names, int selectedIndex,
            SelectionChangedDelegate onSelectionChanged, ElementBounds bounds, CairoFont font, bool multiSelect)
            : base(api, values, names, selectedIndex, onSelectionChanged, bounds, font, multiSelect)
        {
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            bool open = listMenu != null && listMenu.IsOpened;
            if (!open && !ClipGuard.Overlaps(this)) return;

            ClipGuard.Reapply(api);
            try
            {
                base.RenderInteractiveElements(deltaTime);
            }
            catch (Exception e)
            {
                ClipGuard.LogOnce(nameof(GuiElementClippedDropDown), "a dropdown failed to draw: " + e.Message);
            }
            finally
            {
                ClipGuard.Reapply(api);
            }
        }
    }

    /// <summary>A text button for a scrolling list: skipped when entirely outside its clip.</summary>
    internal sealed class GuiElementClippedTextButton : GuiElementTextButton, IClipAwareElement
    {
        internal GuiElementClippedTextButton(ICoreClientAPI api, string text, CairoFont font, CairoFont hoverFont, ActionConsumable onClick, ElementBounds bounds)
            : base(api, text, font, hoverFont, onClick, bounds)
        {
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (!ClipGuard.Overlaps(this)) return;

            ClipGuard.Reapply(api);
            try
            {
                base.RenderInteractiveElements(deltaTime);
            }
            catch (Exception e)
            {
                ClipGuard.LogOnce(nameof(GuiElementClippedTextButton), "a button failed to draw: " + e.Message);
            }
            finally
            {
                ClipGuard.Reapply(api);
            }
        }
    }
}
