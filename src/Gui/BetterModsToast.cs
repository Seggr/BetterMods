using System;
using System.Collections.Generic;
using BetterMods.Updates;
using Cairo;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client;

namespace BetterMods.Gui
{
    /// <summary>What a <see cref="BetterModsToast"/> is about.</summary>
    internal enum ToastKind
    {
        /// <summary>Brief and click-through: "nothing to purge", "busy". Not an error.</summary>
        Info,

        /// <summary>Something went wrong. Stays longer, pauses while hovered, and a click opens the details.</summary>
        Error
    }

    /// <summary>
    /// Small notifications in the bottom-right corner of the main menu - BetterMods' way of saying something
    /// without a window. Any feature can raise one (<see cref="ShowInfo"/>, <see cref="ShowError"/>); the
    /// purge is the first.
    /// <para>
    /// <b>Drawing.</b> Not part of any screen or composer: <c>Patches\ToastPatches</c> postfixes
    /// <c>ScreenManager.Render</c>, which ends with the current screen's <c>RenderToDefaultFramebuffer</c>
    /// (sidebar included), so a toast is drawn last, over whatever screen is up, and survives every
    /// recompose and screen change. Each toast is baked once into its own Cairo texture (re-baked when the
    /// GUI scale changes) and drawn with the depth test off, so no z value of any screen can hide it (NOTES,
    /// "GUI draw depth"). Main menu only: while a world runs (<c>GuiScreenRunningGame</c>) the toasts are
    /// dropped.
    /// </para>
    /// <para>
    /// <b>Clicks.</b> An error toast takes a mouse-down that lands on it at <c>ScreenManager.OnMouseDown</c>,
    /// before any screen sees it, and the matching mouse-up too - the screen underneath never gets either
    /// half (the mods list reacts on mouse-up; see <see cref="PopupMouseRouting"/> for the same problem one
    /// level down). Left click opens the details, the corner "x" or a right click dismisses. Info toasts
    /// take no clicks at all.
    /// </para>
    /// <para>
    /// <b>No stacking.</b> At most <see cref="MaxToasts"/> are kept (the oldest goes first), and a toast with
    /// the same text replaces its twin. Info toasts hide after <see cref="InfoSeconds"/>, error toasts after
    /// <see cref="ErrorSeconds"/> of not being hovered. Show/Dismiss may be called from any thread; baking
    /// and drawing happen on the main thread. Never throws.
    /// </para>
    /// </summary>
    internal static class BetterModsToast
    {
        internal const int MaxToasts = 3;

        /// <summary>Longest detail shown, characters: a failure reason with a file path in it ends in what went wrong.</summary>
        private const int MaxDetailChars = 300;

        internal const double InfoSeconds = 5.0;
        internal const double ErrorSeconds = 10.0;
        private const double FadeSeconds = 0.4;

        private const double UnscaledWidth = 380.0;
        private const double UnscaledPad = 10.0;
        private const double UnscaledAccent = 5.0;
        private const double UnscaledClose = 14.0;
        private const double UnscaledGap = 8.0;
        private const double UnscaledMarginRight = 15.0;

        /// <summary>Above the version number vanilla prints in the bottom-right corner.</summary>
        private const double UnscaledMarginBottom = 32.0;

        private static readonly AccessTools.FieldRef<ScreenManager, GuiScreen> CurrentScreenRef =
            GameFields.Ref<ScreenManager, GuiScreen>("CurrentScreen", "BetterMods toasts are not shown");

        private sealed class Toast
        {
            public ToastKind Kind;
            public string Text;
            public string Detail;
            public Action OnClick;
            public double Remaining;

            public LoadedTexture Texture;
            public double BakedScale;

            // Where it was drawn last frame, for the mouse (screen pixels; zero size until drawn).
            public double X, Y, Width, Height;
        }

        private static readonly object Gate = new object();
        private static readonly List<Toast> Toasts = new List<Toast>();
        private static readonly List<Toast> Retired = new List<Toast>();
        private static readonly TextDrawUtil TextUtil = new TextDrawUtil();

        private static Toast pressed;
        private static bool pressedOnClose;
        private static bool swallowMouseUp;

        // ---------------------------------------------------------------- raising

        /// <summary>A brief, click-through note. Not an error.</summary>
        internal static void ShowInfo(string text, string detail = null)
        {
            Add(ToastKind.Info, text, detail, null, InfoSeconds);
        }

        /// <summary>
        /// A problem. <paramref name="onClick"/> runs on the main thread, outside any composer walk, when the
        /// player clicks the toast (which also dismisses it); null makes the click only dismiss.
        /// </summary>
        internal static void ShowError(string text, string detail, Action onClick)
        {
            Add(ToastKind.Error, text, detail, onClick, ErrorSeconds);
        }

        /// <summary>Drops every toast.</summary>
        internal static void Clear()
        {
            lock (Gate)
            {
                Retired.AddRange(Toasts);
                Toasts.Clear();
                pressed = null;
            }
        }

        private static void Add(ToastKind kind, string text, string detail, Action onClick, double seconds)
        {
            try
            {
                string line = ModUpdateRules.DisplayLine(text, 160);
                if (string.IsNullOrEmpty(line)) return;

                Toast toast = new Toast
                {
                    Kind = kind,
                    Text = line,
                    Detail = string.IsNullOrWhiteSpace(detail) ? null : ModUpdateRules.DisplayLine(detail, MaxDetailChars),
                    OnClick = onClick,
                    Remaining = seconds
                };

                lock (Gate)
                {
                    for (int i = Toasts.Count - 1; i >= 0; i--)
                    {
                        if (Toasts[i].Kind == kind && string.Equals(Toasts[i].Text, line, StringComparison.Ordinal))
                        {
                            Retired.Add(Toasts[i]);
                            Toasts.RemoveAt(i);
                        }
                    }

                    Toasts.Add(toast);

                    while (Toasts.Count > MaxToasts)
                    {
                        Retired.Add(Toasts[0]);
                        Toasts.RemoveAt(0);
                    }
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not show a notification: {0}", e.Message);
            }
        }

        // ---------------------------------------------------------------- drawing (ScreenManager.Render postfix)

        internal static void Render(ScreenManager manager, float dt)
        {
            try
            {
                List<Toast> live;
                List<Toast> retired = null;

                lock (Gate)
                {
                    if (Toasts.Count == 0 && Retired.Count == 0) return;

                    if (Retired.Count > 0)
                    {
                        retired = new List<Toast>(Retired);
                        Retired.Clear();
                    }

                    live = new List<Toast>(Toasts);
                }

                if (retired != null) DisposeAll(retired);
                if (manager?.api == null || live.Count == 0) return;

                if (!IsMainMenu(manager))
                {
                    Clear();
                    return;
                }

                DrawAll(manager, live, dt);
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw the notifications; dropping them: {0}", e.Message);
                Clear();
            }
        }

        private static void DrawAll(ScreenManager manager, List<Toast> live, float dt)
        {
            ICoreClientAPI api = manager.api;
            int windowWidth = manager.GamePlatform.FramebufferSize.Width;
            int windowHeight = manager.GamePlatform.FramebufferSize.Height;
            double scale = GuiElement.scaled(1.0);

            int mouseX = api.Input.MouseX;
            int mouseY = api.Input.MouseY;

            double y = windowHeight - GuiElement.scaled(UnscaledMarginBottom);
            List<Toast> expired = null;

            ScreenManager.Platform.GlDisableDepthTest();
            try
            {
                // Newest at the bottom, nearest the corner; older ones stack upwards.
                for (int i = live.Count - 1; i >= 0; i--)
                {
                    Toast toast = live[i];
                    if (toast.Texture == null || toast.Texture.TextureId == 0 || Math.Abs(toast.BakedScale - scale) > 0.0001)
                    {
                        Bake(api, toast, scale);
                    }

                    if (toast.Texture == null || toast.Texture.TextureId == 0) continue;

                    double width = toast.Texture.Width;
                    double height = toast.Texture.Height;
                    double x = windowWidth - GuiElement.scaled(UnscaledMarginRight) - width;
                    y -= height;

                    toast.X = x;
                    toast.Y = y;
                    toast.Width = width;
                    toast.Height = height;

                    bool hovered = mouseX >= x && mouseX < x + width && mouseY >= y && mouseY < y + height;
                    if (!(hovered && toast.Kind == ToastKind.Error)) toast.Remaining -= dt;

                    if (toast.Remaining <= 0.0)
                    {
                        (expired ??= new List<Toast>()).Add(toast);
                        continue;
                    }

                    float alpha = (float)GameMath.Clamp(toast.Remaining / FadeSeconds, 0.0, 1.0);
                    api.Render.Render2DTexturePremultipliedAlpha(toast.Texture.TextureId, (float)x, (float)y, (float)width, (float)height, 50f,
                        alpha < 1f ? new Vec4f(alpha, alpha, alpha, alpha) : null);

                    y -= GuiElement.scaled(UnscaledGap);
                }
            }
            finally
            {
                ScreenManager.Platform.GlEnableDepthTest();
            }

            if (expired == null) return;

            lock (Gate)
            {
                foreach (Toast toast in expired)
                {
                    if (Toasts.Remove(toast)) Retired.Add(toast);
                    if (ReferenceEquals(pressed, toast)) pressed = null;
                }
            }
        }

        /// <summary>Card, accent bar, text and (for an error) the close cross, into the toast's own texture.</summary>
        private static void Bake(ICoreClientAPI api, Toast toast, double scale)
        {
            toast.BakedScale = scale;

            try
            {
                bool clickable = toast.Kind == ToastKind.Error;
                double pad = GuiElement.scaled(UnscaledPad);
                double accent = GuiElement.scaled(UnscaledAccent);
                double close = clickable ? GuiElement.scaled(UnscaledClose) : 0.0;

                int width = (int)Math.Ceiling(GuiElement.scaled(UnscaledWidth));
                double textLeft = accent + pad;
                double textWidth = Math.Max(GuiElement.scaled(60.0), width - textLeft - pad - (clickable ? close + pad / 2.0 : 0.0));

                CairoFont textFont = CairoFont.WhiteSmallText().WithWeight(FontWeight.Bold);
                textFont.Color = (double[])GuiStyle.DialogDefaultTextColor.Clone();
                CairoFont detailFont = CairoFont.WhiteDetailText().WithColor(ModCellLayout.Muted(GuiStyle.DialogDefaultTextColor, 0.7));

                double textHeight = TextUtil.GetMultilineTextHeight(textFont, toast.Text, textWidth);
                double detailGap = GuiElement.scaled(3.0);
                double detailHeight = toast.Detail == null ? 0.0 : TextUtil.GetMultilineTextHeight(detailFont, toast.Detail, textWidth);
                int height = (int)Math.Ceiling(Math.Max(GuiElement.scaled(36.0), pad + textHeight + (toast.Detail == null ? 0.0 : detailGap + detailHeight) + pad));

                using (ImageSurface surface = new ImageSurface(Format.Argb32, width, height))
                using (Context ctx = GuiElement.GenContext(surface))
                {
                    double radius = GuiElement.scaled(4.0);

                    // Body: the strong dialog colour, nearly opaque so the toast reads over anything.
                    GuiElement.RoundRectangle(ctx, 1.0, 1.0, width - 2.0, height - 2.0, radius);
                    double[] bg = GuiStyle.DialogStrongBgColor;
                    ctx.SetSourceRGBA(bg[0], bg[1], bg[2], 0.96);
                    ctx.FillPreserve();

                    if (clickable)
                    {
                        // A faint red wash over the whole card for an error.
                        ctx.SetSourceRGBA(0.55, 0.12, 0.10, 0.22);
                        ctx.FillPreserve();
                    }

                    // PopupChrome's frame: a dark outline, then a light hairline just inside it.
                    ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.8);
                    ctx.LineWidth = 2.0;
                    ctx.Stroke();
                    GuiElement.RoundRectangle(ctx, 2.5, 2.5, width - 5.0, height - 5.0, radius);
                    ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.12);
                    ctx.LineWidth = 1.0;
                    ctx.Stroke();

                    // The accent bar down the left edge: red for an error, the muted text colour for a note.
                    GuiElement.RoundRectangle(ctx, 3.0, 3.0, accent, height - 6.0, GuiElement.scaled(2.0));
                    if (clickable) ctx.SetSourceRGBA(0.85, 0.30, 0.25, 1.0);
                    else ctx.SetSourceRGBA(0.70, 0.62, 0.50, 0.9);
                    ctx.Fill();

                    textFont.SetupContext(ctx);
                    TextUtil.AutobreakAndDrawMultilineTextAt(ctx, textFont, toast.Text, textLeft, pad, textWidth);

                    if (toast.Detail != null)
                    {
                        detailFont.SetupContext(ctx);
                        TextUtil.AutobreakAndDrawMultilineTextAt(ctx, detailFont, toast.Detail, textLeft, pad + textHeight + detailGap, textWidth);
                    }

                    if (clickable)
                    {
                        CloseBox(width, pad, close, out double cx, out double cy);
                        double inset = close * 0.22;
                        ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.6);
                        ctx.LineWidth = Math.Max(1.5, GuiElement.scaled(1.6));
                        ctx.MoveTo(cx + inset, cy + inset);
                        ctx.LineTo(cx + close - inset, cy + close - inset);
                        ctx.MoveTo(cx + close - inset, cy + inset);
                        ctx.LineTo(cx + inset, cy + close - inset);
                        ctx.Stroke();
                    }

                    // Through FreshTexture: vanilla upload, or a new GL texture while Komet is loaded.
                    FreshTexture.Upload(api, surface, ref toast.Texture);
                }
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] Could not draw a notification: {0}", e.Message);
            }
        }

        /// <summary>The close cross's square, in toast-local pixels: the top-right corner, inside the padding.</summary>
        private static void CloseBox(double width, double pad, double size, out double x, out double y)
        {
            x = width - pad / 2.0 - size - GuiElement.scaled(2.0);
            y = pad / 2.0 + GuiElement.scaled(2.0);
        }

        private static void DisposeAll(List<Toast> toasts)
        {
            foreach (Toast toast in toasts)
            {
                try
                {
                    toast.Texture?.Dispose();
                    toast.Texture = null;
                }
                catch (Exception e)
                {
                    BetterModsModSystem.Logger?.Warning("[BetterMods] Could not free a notification: {0}", e.Message);
                }
            }
        }

        private static bool IsMainMenu(ScreenManager manager)
        {
            if (CurrentScreenRef == null) return false;
            GuiScreen current = CurrentScreenRef(manager);
            return current != null && !(current is GuiScreenRunningGame);
        }

        // ---------------------------------------------------------------- input (ScreenManager.OnMouseDown / OnMouseUp prefixes)

        /// <summary>True when an error toast under the cursor took the mouse-down; the caller then skips the screen.</summary>
        internal static bool OnMouseDown(ScreenManager manager, MouseEvent args)
        {
            try
            {
                if (args == null || manager == null) return false;

                Toast hit;
                lock (Gate)
                {
                    // A press whose mouse-up never arrived (focus lost) must not eat an unrelated one later.
                    swallowMouseUp = false;
                    pressed = null;

                    if (Toasts.Count == 0) return false;
                    hit = HitTest(args.X, args.Y);
                }

                if (hit == null || !IsMainMenu(manager)) return false;

                double pad = GuiElement.scaled(UnscaledPad);
                double size = GuiElement.scaled(UnscaledClose);
                CloseBox(hit.Width, pad, size, out double cx, out double cy);
                double slop = GuiElement.scaled(4.0);
                double localX = args.X - hit.X;
                double localY = args.Y - hit.Y;

                lock (Gate)
                {
                    pressed = hit;
                    pressedOnClose = localX >= cx - slop && localX <= cx + size + slop && localY >= cy - slop && localY <= cy + size + slop;
                    swallowMouseUp = true;
                }

                args.Handled = true;
                return true;
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] A click on a notification failed: {0}", e.Message);
                return false;
            }
        }

        /// <summary>True when this mouse-up ends a press a toast took; the caller then skips the screen.</summary>
        internal static bool OnMouseUp(ScreenManager manager, MouseEvent args)
        {
            Toast toast;
            bool onClose;

            lock (Gate)
            {
                if (!swallowMouseUp) return false;

                swallowMouseUp = false;
                toast = pressed;
                onClose = pressedOnClose;
                pressed = null;
            }

            try
            {
                if (args != null) args.Handled = true;
                if (toast == null || args == null) return true;

                bool stillOn = args.X >= toast.X && args.X < toast.X + toast.Width && args.Y >= toast.Y && args.Y < toast.Y + toast.Height;
                if (!stillOn) return true;

                lock (Gate)
                {
                    if (!Toasts.Remove(toast)) return true;
                    Retired.Add(toast);
                }

                if (onClose || args.Button != EnumMouseButton.Left || toast.OnClick == null) return true;

                manager?.api?.Gui.PlaySound("menubutton");
                Action click = toast.OnClick;
                ScreenManager.EnqueueMainThreadTask(() =>
                {
                    try
                    {
                        click();
                    }
                    catch (Exception e)
                    {
                        BetterModsModSystem.Logger?.Error("[BetterMods] Opening a notification's details failed.");
                        BetterModsModSystem.Logger?.Error(e);
                    }
                });
            }
            catch (Exception e)
            {
                BetterModsModSystem.Logger?.Warning("[BetterMods] A click on a notification failed: {0}", e.Message);
            }

            return true;
        }

        /// <summary>The topmost clickable toast at (x, y) as drawn last frame. Caller holds <see cref="Gate"/>.</summary>
        private static Toast HitTest(int x, int y)
        {
            for (int i = Toasts.Count - 1; i >= 0; i--)
            {
                Toast toast = Toasts[i];
                if (toast.Kind != ToastKind.Error || toast.Width <= 0.0) continue;

                if (x >= toast.X && x < toast.X + toast.Width && y >= toast.Y && y < toast.Y + toast.Height) return toast;
            }

            return null;
        }
    }
}
