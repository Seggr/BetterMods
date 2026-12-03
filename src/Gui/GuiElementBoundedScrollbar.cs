using System;
using Vintagestory.API.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// A vertical scrollbar that only consumes the mouse wheel when the pointer is actually over its
    /// own panel, instead of grabbing every wheel tick in the dialog.
    /// <para>
    /// The vanilla <see cref="GuiElementScrollbar"/> ignores pointer position in
    /// <c>OnMouseWheel</c> - it handles the wheel as long as its content overflows
    /// (<c>GuiElementScrollbar.cs:141</c>, no position check). <c>GuiComposer.OnMouseWheel</c> dispatches
    /// in two passes: first only to the element the pointer is inside, then (if nobody handled it) to
    /// EVERY interactive element until one handles it. The scrollbar's own bounds are just the thin
    /// gutter, so hovering a panel's body - not the gutter - falls through to that second pass, where
    /// the FIRST overflowing scrollbar in composer order wins regardless of where the pointer is. With
    /// both a Contents/TOC scrollbar and a description scrollbar present, the TOC one (added first)
    /// then swallowed the wheel everywhere, so the description would not scroll by wheel.
    /// </para>
    /// <para>
    /// This subclass gates handling on the pointer being inside either the scrollbar's own gutter OR
    /// the supplied panel region (the clip bounds of the content it scrolls), so the wheel scrolls the
    /// panel the pointer is over. A null region restores the vanilla "handle anywhere" behaviour.
    /// </para>
    /// </summary>
    public class GuiElementBoundedScrollbar : GuiElementScrollbar
    {
        private readonly ElementBounds panelRegion;

        public GuiElementBoundedScrollbar(ICoreClientAPI capi, Action<float> onNewScrollbarValue, ElementBounds bounds, ElementBounds panelRegion)
            : base(capi, onNewScrollbarValue, bounds)
        {
            this.panelRegion = panelRegion;
        }

        public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs args)
        {
            if (args == null) return;
            if (args.IsHandled) return;

            if (panelRegion != null)
            {
                int mx = api.Input.MouseX;
                int my = api.Input.MouseY;
                // Over the gutter itself, or anywhere in the content region this bar scrolls.
                bool overGutter = Bounds != null && Bounds.PointInside(mx, my);
                bool overPanel = panelRegion.PointInside(mx, my);
                if (!overGutter && !overPanel) return;
            }

            base.OnMouseWheel(api, args);
        }
    }
}
