using BetterMods.Compat;
using Cairo;
using Vintagestory.API.Client;

namespace BetterMods.Gui
{
    /// <summary>
    /// The ONE place BetterMods uploads a baked Cairo surface to a GL texture: every redraw goes through
    /// <see cref="Upload"/> instead of calling <c>GuiElement.generateTexture</c> /
    /// <c>IGuiAPI.LoadOrUpdateCairoTexture</c> directly (a source-scan test enforces it).
    /// <para>
    /// <b>Without Komet</b> (the default, and always in the main menu) it does exactly what vanilla's
    /// <c>generateTexture</c> does: <c>LoadOrUpdateCairoTexture</c>, which re-uploads a same-size
    /// surface in place with <c>TexSubImage2D</c>.
    /// </para>
    /// <para>
    /// <b>With Komet loaded in the current world</b> - compat workaround
    /// <see cref="CompatWorkarounds.KometStaleTexture"/>, found in Komet 3.2.0; remove once Komet
    /// fixes it - it uploads into a BRAND-NEW GL texture instead. Under Komet's Vulkan renderer in its
    /// "lean" mode a full-size <c>TexSubImage2D</c> into an existing texture is skipped and then read
    /// back stale, so the OLD picture stays on screen; a texture created from id 0 (<c>GenTexture</c> +
    /// <c>TexImage2D</c>) always shows what was uploaded. NOTES, "Komet: in-place texture updates can
    /// show stale content".
    /// </para>
    /// <para>
    /// The <see cref="LoadedTexture"/> OBJECT is kept on both paths: in the Komet path the new GL name
    /// is moved into it and the old name deleted, so every reference a caller holds (array slots, ref
    /// parameters, cached locals) stays valid. The new name is generated while the old one is still
    /// alive, so the driver cannot hand the same name back - the texture is new to Komet, not a
    /// recycled id. Callers only come here when the content changed; the per-frame render path is
    /// untouched.
    /// </para>
    /// </summary>
    internal static class FreshTexture
    {
        /// <summary>
        /// Uploads <paramref name="surface"/> into <paramref name="texture"/> (created if null). Main
        /// thread only, like every GL upload. Throws what the upload throws; on the Komet path the
        /// previous texture is then left untouched.
        /// </summary>
        public static void Upload(ICoreClientAPI api, ImageSurface surface, ref LoadedTexture texture, bool linearMag = true)
        {
            if (!ModCompat.IsActive(CompatWorkarounds.KometStaleTexture))
            {
                // Vanilla: exactly GuiElement.generateTexture (in place when the size is unchanged).
                if (texture == null) texture = new LoadedTexture(api);
                api.Gui.LoadOrUpdateCairoTexture(surface, linearMag, ref texture);
                return;
            }

            // Compat workaround for Komet 3.2.0 (CompatWorkarounds.KometStaleTexture): always a new GL texture.
            LoadedTexture fresh = new LoadedTexture(api);
            api.Gui.LoadOrUpdateCairoTexture(surface, linearMag, ref fresh);

            if (texture == null)
            {
                texture = fresh;
            }
            else
            {
                int previousId = texture.TextureId;
                texture.TextureId = fresh.TextureId;
                texture.Width = fresh.Width;
                texture.Height = fresh.Height;

                // The GL name now belongs to `texture`; the shell must not delete it. With TextureId 0
                // its Dispose is a no-op and its finalizer stays quiet.
                fresh.TextureId = 0;
                fresh.Dispose();

                if (previousId != 0 && previousId != texture.TextureId)
                {
                    api.Gui.DeleteTexture(previousId);
                }
            }

            ModCompat.Used(CompatWorkarounds.KometStaleTexture);
        }
    }
}
