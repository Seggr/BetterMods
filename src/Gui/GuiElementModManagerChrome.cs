using System;
using System.Collections.Generic;
using Cairo;
using Vintagestory.API.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// The native layout's static lines: the 1-unit divider between the sidebar and the main area, and the rule along the top of
    /// the status bar. Drawn once into the composer's static texture; nothing interactive. Its bounds span the content box, and
    /// each rule is given in content-box coordinates (unscaled).
    /// </summary>
    public sealed class GuiElementModManagerChrome : GuiElement
    {
        public const string ElementKey = "bettermods-modmanager-chrome";

        private readonly List<ModRect> rules;

        public GuiElementModManagerChrome(ICoreClientAPI capi, ElementBounds bounds, IEnumerable<ModRect> rules)
            : base(capi, bounds)
        {
            this.rules = rules != null ? new List<ModRect>(rules) : new List<ModRect>();
        }

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            try
            {
                Bounds.CalcWorldBounds();

                ctx.Save();
                try
                {
                    ctx.Antialias = Antialias.None;
                    foreach (ModRect rule in rules)
                    {
                        // A dark line with a faint light one beside it - the engine's engraved-rule look (the trigger divider's).
                        double x = Math.Floor(Bounds.drawX + scaled(rule.X));
                        double y = Math.Floor(Bounds.drawY + scaled(rule.Y));
                        bool vertical = rule.Height > rule.Width;
                        double length = vertical ? scaled(rule.Height) : scaled(rule.Width);

                        ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.35);
                        if (vertical) ctx.Rectangle(x, y, 1.0, length);
                        else ctx.Rectangle(x, y, length, 1.0);
                        ctx.Fill();

                        ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.1);
                        if (vertical) ctx.Rectangle(x + 1.0, y, 1.0, length);
                        else ctx.Rectangle(x, y + 1.0, length, 1.0);
                        ctx.Fill();
                    }
                }
                finally
                {
                    ctx.Restore();
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw the mod manager's rules: {0}", e.Message);
            }
        }
    }
}
