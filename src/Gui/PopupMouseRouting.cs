using System;
using Vintagestory.API.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// Gives an open BetterMods popup (the version picker, a compact row's "..." menu, the rename panel)
    /// the first look at a mouse-down that lands ON it, before the composer's own walk.
    /// <para>
    /// The popups are added to their composer last, so they draw on top and their mouse-up runs after the
    /// rows have read <see cref="PopupClickGate"/>. But <c>GuiComposer.OnMouseDown</c> offers a mouse-down to
    /// the elements in that same insertion order and stops calling <c>OnMouseDown</c> once one has set
    /// <c>Handled</c> - and every plain element sets it for a click inside its bounds
    /// (<c>GuiElement.OnMouseDownOnElement</c>). So an entry drawn over an earlier element never got the
    /// click: that element took it, and a <c>GuiElementTextButton</c> then fired on the mouse-up. A row
    /// menu hanging down over the status bar ran "Open Mods Folder" instead of its last entry (Purge
    /// unused versions). See NOTES-vs-internals.md, "GUI".
    /// </para>
    /// <para>
    /// Only a click inside an open popup is routed, and only when the popup claims it is the composer's
    /// walk skipped; a click outside (which closes the popup) goes through the walk exactly as before.
    /// Main thread. Never throws.
    /// </para>
    /// </summary>
    internal static class PopupMouseRouting
    {
        /// <summary>
        /// True when an open popup of <paramref name="composer"/> under the cursor took the mouse-down - the
        /// caller then skips the composer's walk. False leaves the click to the walk.
        /// </summary>
        internal static bool OfferFirst(GuiComposer composer, MouseEvent args)
        {
            try
            {
                if (composer == null || args == null || !composer.Enabled || args.Handled) return false;

                GuiElement popup = OpenPopupAt(composer, args.X, args.Y);
                if (popup == null) return false;

                popup.OnMouseDown(composer.Api, args);
                return args.Handled;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not route a click to an open popup: {0}", e.Message);
                return false;
            }
        }

        /// <summary>The open popup under (x, y), topmost first (the reverse of the order they were added); null when none.</summary>
        private static GuiElement OpenPopupAt(GuiComposer composer, int x, int y)
        {
            if (composer.GetElement(ModsScreenProfileUi.RenamePanelKey) is GuiElementRenamePanel panel && panel.IsOpen && panel.IsPositionInside(x, y)) return panel;
            if (composer.GetElement(ModsScreenProfileUi.RowMenuKey) is GuiElementVersionMenu rowMenu && rowMenu.IsOpened && rowMenu.IsPositionInside(x, y)) return rowMenu;
            if (composer.GetElement(ModsScreenProfileUi.VersionMenuKey) is GuiElementVersionMenu menu && menu.IsOpened && menu.IsPositionInside(x, y)) return menu;
            return null;
        }
    }
}
