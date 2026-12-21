using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using BetterMods.Gui;
using Xunit;

namespace BetterMods.Tests
{
    public class ModCardIconRulesTests
    {
        private const int Precision = 9;

        /// <summary>Vanilla's text colour (#e9ddce), the fallback for a missing text colour.</summary>
        private static readonly double[] VanillaText = { 0xE9 / 255.0, 0xDD / 255.0, 0xCE / 255.0, 1.0 };

        private static readonly double[] VanillaError = { 1.0, 0.5, 0.5, 1.0 };

        /// <summary>Vanilla's dialog background (#403529).</summary>
        private static readonly double[] VanillaBackground = { 0x40 / 255.0, 0x35 / 255.0, 0x29 / 255.0, 1.0 };

        private static void AssertColor(double[] expected, double[] actual)
        {
            Assert.NotNull(actual);
            Assert.Equal(4, actual.Length);
            for (int i = 0; i < 4; i++) Assert.Equal(expected[i], actual[i], Precision);
        }

        private static double Chroma(double[] c) => c.Take(3).Max() - c.Take(3).Min();

        // ---------------------------------------------------------------- GlyphSide

        [Theory]
        [InlineData(28.0, 28.0, 16.0)]
        [InlineData(24.0, 24.0, 14.0)]
        [InlineData(28.0, 20.0, 12.0)]
        [InlineData(20.0, 28.0, 12.0)]
        public void GlyphSide_IsShareOfShorterSide_Rounded(double w, double h, double expected)
        {
            Assert.Equal(expected, ModCardIconRules.GlyphSide(w, h));
        }

        [Theory]
        [InlineData(5.0)]
        [InlineData(3.0)]
        [InlineData(1.0)]
        public void GlyphSide_TinyButton_DrawsNoGlyph(double side)
        {
            Assert.Equal(0.0, ModCardIconRules.GlyphSide(side, side));
        }

        [Fact]
        public void GlyphSide_SmallestDrawableButton_GivesMinGlyph()
        {
            // 6 * 14/24 = 3.5 rounds away to 4 = MinGlyphPx: the cut-off sits between 5 and 6 px.
            Assert.Equal(ModCardIconRules.MinGlyphPx, ModCardIconRules.GlyphSide(6.0, 6.0));
        }

        [Theory]
        [InlineData(0.0, 28.0)]
        [InlineData(28.0, 0.0)]
        [InlineData(-28.0, 28.0)]
        [InlineData(double.NaN, 28.0)]
        [InlineData(28.0, double.NaN)]
        [InlineData(double.NegativeInfinity, 28.0)]
        public void GlyphSide_UnusableSize_IsZero(double w, double h)
        {
            Assert.Equal(0.0, ModCardIconRules.GlyphSide(w, h));
        }

        // ---------------------------------------------------------------- StrokePx

        [Theory]
        [InlineData(16.0, 1.0)]
        [InlineData(18.0, 2.0)]
        [InlineData(24.0, 2.0)]
        [InlineData(4.0, 1.0)]
        public void StrokePx_ViewBoxStroke_WholePxAtLeastOne(double glyph, double expected)
        {
            Assert.Equal(expected, ModCardIconRules.StrokePx(ModCardIconRules.ViewBoxStroke, glyph));
        }

        [Theory]
        [InlineData(0.0, 16.0)]
        [InlineData(double.NaN, 16.0)]
        [InlineData(-2.0, 16.0)]
        [InlineData(2.0, 0.0)]
        [InlineData(2.0, double.NaN)]
        [InlineData(2.0, -16.0)]
        public void StrokePx_NoStrokeOrNoGlyph_IsZero(double stroke, double glyph)
        {
            Assert.Equal(0.0, ModCardIconRules.StrokePx(stroke, glyph));
        }

        // ---------------------------------------------------------------- CrispNudge

        [Theory]
        [InlineData(10.0, 1.0, 0.5)]
        [InlineData(10.9, 1.0, -0.4)]
        [InlineData(10.4, 2.0, -0.4)]
        [InlineData(10.5, 2.0, 0.5)]
        public void CrispNudge_MovesToPixelCentreForOdd_PixelEdgeForEven(double lineY, double stroke, double expected)
        {
            Assert.Equal(expected, ModCardIconRules.CrispNudge(lineY, stroke), Precision);
        }

        [Fact]
        public void CrispNudge_AlwaysWithinHalfOpenHalfPixel()
        {
            foreach (double stroke in new[] { 1.0, 2.0, 3.0, 4.0 })
            {
                for (double y = -3.0; y <= 3.0; y += 0.05)
                {
                    double nudge = ModCardIconRules.CrispNudge(y, stroke);
                    Assert.True(nudge > -0.5 - 1e-9 && nudge <= 0.5 + 1e-9, $"nudge {nudge} for y={y}, stroke={stroke}");
                }
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(-1.0)]
        [InlineData(double.NaN)]
        public void CrispNudge_NoStroke_IsZero(double stroke)
        {
            Assert.Equal(0.0, ModCardIconRules.CrispNudge(10.3, stroke));
        }

        // ---------------------------------------------------------------- GlyphOrigin

        [Theory]
        [InlineData(0.0, 0.0, 28.0, 28.0)]
        [InlineData(10.3, 7.7, 24.0, 24.0)]
        [InlineData(101.0, 53.0, 28.0, 20.0)]
        [InlineData(5.5, 2.25, 36.0, 36.0)]
        [InlineData(0.0, 0.0, 41.0, 41.0)]
        public void GlyphOrigin_CentredAndBaselineCrisp(double x, double y, double w, double h)
        {
            double side = ModCardIconRules.GlyphSide(w, h);
            Assert.True(side > 0.0);
            double stroke = ModCardIconRules.StrokePx(ModCardIconRules.ViewBoxStroke, side);

            ModCardIconRules.GlyphOrigin(x, y, w, h, side, stroke, out double gx, out double gy);

            Assert.True(Math.Abs(gx - (x + (w - side) / 2.0)) <= 0.5 + 1e-9, $"gx {gx} not centred");
            Assert.True(Math.Abs(gy - (y + (h - side) / 2.0)) <= 1.0 + 1e-9, $"gy {gy} too far from centre");

            double baseline = gy + ModCardIconRules.PulseBaseline * side / ModCardIconRules.ViewBox;
            double frac = baseline - Math.Floor(baseline);
            bool odd = ((long)Math.Round(stroke)) % 2 == 1;
            if (odd) Assert.Equal(0.5, frac, Precision);
            else Assert.True(frac < 1e-9 || frac > 1.0 - 1e-9, $"even-stroke baseline {baseline} not on a pixel edge");
        }

        // ---------------------------------------------------------------- GlyphColor

        [Fact]
        public void GlyphColor_On_IsTextColour()
        {
            double[] text = { 0.2, 0.4, 0.6, 0.8 };
            AssertColor(text, ModCardIconRules.GlyphColor(text, false));
        }

        [Fact]
        public void GlyphColor_Off_IsMutedAlpha()
        {
            double[] text = { 0.2, 0.4, 0.6, 0.8 };
            AssertColor(new[] { 0.2, 0.4, 0.6, 0.8 * 0.6 }, ModCardIconRules.GlyphColor(text, true));
        }

        [Fact]
        public void GlyphColor_NullOrShort_FallsBackToVanillaText()
        {
            AssertColor(VanillaText, ModCardIconRules.GlyphColor(null, false));
            AssertColor(VanillaText, ModCardIconRules.GlyphColor(new[] { 0.1, 0.2 }, false));
            AssertColor(new[] { VanillaText[0], VanillaText[1], VanillaText[2], 0.6 }, ModCardIconRules.GlyphColor(null, true));
        }

        [Fact]
        public void GlyphColor_DoesNotMutateInput()
        {
            double[] text = { 0.2, 0.4, 0.6, 0.8 };
            double[] result = ModCardIconRules.GlyphColor(text, true);
            Assert.NotSame(text, result);
            Assert.Equal(new[] { 0.2, 0.4, 0.6, 0.8 }, text);
        }

        // ---------------------------------------------------------------- SlashColor

        [Fact]
        public void SlashColor_ErrorPulledTowardText_Opaque()
        {
            double[] slash = ModCardIconRules.SlashColor(VanillaError, VanillaText);
            double t = ModCardIconRules.DangerTowardText;
            Assert.Equal(0.3, t, Precision);
            double[] expected =
            {
                1.0 + (VanillaText[0] - 1.0) * t,
                0.5 + (VanillaText[1] - 0.5) * t,
                0.5 + (VanillaText[2] - 0.5) * t,
                1.0
            };
            AssertColor(expected, slash);
        }

        [Fact]
        public void SlashColor_IsLessSaturatedThanError()
        {
            double[] slash = ModCardIconRules.SlashColor(VanillaError, VanillaText);
            Assert.True(Chroma(slash) < Chroma(VanillaError), $"slash chroma {Chroma(slash)} vs error {Chroma(VanillaError)}");
        }

        [Fact]
        public void SlashColor_TranslucentInputs_StillOpaque()
        {
            double[] slash = ModCardIconRules.SlashColor(new[] { 1.0, 0.5, 0.5, 0.2 }, new[] { 0.9, 0.9, 0.9, 0.1 });
            Assert.Equal(1.0, slash[3]);
        }

        // ---------------------------------------------------------------- GapColor

        [Fact]
        public void GapColor_BackgroundUnderRestFill_Opaque()
        {
            double a = ModCardIconRules.RestFillAlpha;
            Assert.Equal(0.05, a, Precision);
            double[] expected =
            {
                VanillaBackground[0] + (1.0 - VanillaBackground[0]) * a,
                VanillaBackground[1] + (1.0 - VanillaBackground[1]) * a,
                VanillaBackground[2] + (1.0 - VanillaBackground[2]) * a,
                1.0
            };
            AssertColor(expected, ModCardIconRules.GapColor(VanillaBackground));
            AssertColor(expected, ModCardIconRules.GapColor(null));
            AssertColor(expected, ModCardIconRules.GapColor(new[] { VanillaBackground[0], VanillaBackground[1], VanillaBackground[2], 0.3 }));
        }

        // ---------------------------------------------------------------- Mix

        [Fact]
        public void Mix_Endpoints()
        {
            double[] a = { 0.1, 0.2, 0.3, 0.4 };
            double[] b = { 0.9, 0.8, 0.7, 0.6 };
            AssertColor(a, ModCardIconRules.Mix(a, b, 0.0));
            AssertColor(b, ModCardIconRules.Mix(a, b, 1.0));
            AssertColor(new[] { 0.5, 0.5, 0.5, 0.5 }, ModCardIconRules.Mix(a, b, 0.5));
        }

        [Fact]
        public void Mix_TIsClamped()
        {
            double[] a = { 0.1, 0.2, 0.3, 0.4 };
            double[] b = { 0.9, 0.8, 0.7, 0.6 };
            AssertColor(a, ModCardIconRules.Mix(a, b, -2.0));
            AssertColor(b, ModCardIconRules.Mix(a, b, 3.0));
            AssertColor(a, ModCardIconRules.Mix(a, b, double.NaN));
        }

        [Fact]
        public void Mix_ComponentsClamped()
        {
            double[] a = { -1.0, 2.0, double.NaN, 5.0 };
            double[] b = { 0.0, 1.0, 0.0, 1.0 };
            double[] mixed = ModCardIconRules.Mix(a, b, 0.0);
            AssertColor(new[] { 0.0, 1.0, 0.0, 1.0 }, mixed);
            Assert.All(ModCardIconRules.Mix(a, new[] { 3.0, -3.0, 9.0, -1.0 }, 0.5), c => Assert.InRange(c, 0.0, 1.0));
        }

        [Fact]
        public void Mix_DoesNotMutateInputs()
        {
            double[] a = { 0.1, 0.2, 0.3, 0.4 };
            double[] b = { 0.9, 0.8, 0.7, 0.6 };
            ModCardIconRules.Mix(a, b, 0.5);
            Assert.Equal(new[] { 0.1, 0.2, 0.3, 0.4 }, a);
            Assert.Equal(new[] { 0.9, 0.8, 0.7, 0.6 }, b);
        }

        // ---------------------------------------------------------------- HairlinePx / SlashGapPx

        [Theory]
        [InlineData(1.0, 1.0)]
        [InlineData(1.5, 2.0)]
        [InlineData(2.4, 2.0)]
        [InlineData(0.3, 1.0)]
        [InlineData(0.0, 1.0)]
        [InlineData(-1.0, 1.0)]
        [InlineData(double.NaN, 1.0)]
        [InlineData(double.PositiveInfinity, 1.0)]
        public void HairlinePx_WholePxAtLeastOne(double scaled, double expected)
        {
            Assert.Equal(expected, ModCardIconRules.HairlinePx(scaled));
        }

        [Theory]
        [InlineData(2.0, 6.0)]
        [InlineData(1.0, 3.0)]
        [InlineData(0.0, 0.0)]
        [InlineData(-1.0, 0.0)]
        [InlineData(double.NaN, 0.0)]
        public void SlashGapPx_ThreeStrokes(double stroke, double expected)
        {
            Assert.Equal(expected, ModCardIconRules.SlashGapPx(stroke));
        }

        // ---------------------------------------------------------------- Pulse

        [Fact]
        public void Pulse_ArraysMatch_InsideViewBox_StartAndEndOnBaseline()
        {
            double[] xs = ModCardIconRules.PulseX;
            double[] ys = ModCardIconRules.PulseY;
            Assert.Equal(xs.Length, ys.Length);
            Assert.True(xs.Length >= 2);
            Assert.All(xs, v => Assert.InRange(v, 0.0, ModCardIconRules.ViewBox));
            Assert.All(ys, v => Assert.InRange(v, 0.0, ModCardIconRules.ViewBox));
            Assert.Equal(ModCardIconRules.PulseBaseline, ys[0]);
            Assert.Equal(ModCardIconRules.PulseBaseline, ys[ys.Length - 1]);
            Assert.Equal(12.0, ModCardIconRules.PulseBaseline);
        }

        [Fact]
        public void Pulse_XIsLeftToRight()
        {
            double[] xs = ModCardIconRules.PulseX;
            for (int i = 1; i < xs.Length; i++) Assert.True(xs[i] > xs[i - 1], $"PulseX[{i}] not increasing");
        }

        // ---------------------------------------------------------------- source scan: ModCardIcons public contract

        private static string RepoRoot([CallerFilePath] string thisFile = "")
        {
            foreach (string start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(thisFile) })
            {
                for (DirectoryInfo dir = string.IsNullOrEmpty(start) ? null : new DirectoryInfo(start); dir != null; dir = dir.Parent)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "BetterMods.csproj")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                    {
                        return dir.FullName;
                    }
                }
            }

            throw new InvalidOperationException("Could not find the BetterMods repo root (BetterMods.csproj + src) above " + AppContext.BaseDirectory);
        }

        [Fact]
        public void ModCardIcons_KeepsPublicDrawContract()
        {
            string path = Path.Combine(RepoRoot(), "src", "Gui", "ModCardIcons.cs");
            Assert.True(File.Exists(path), "missing " + path);

            // Code only: drop // and /// comment lines so the doc comment's copy of the signature does not count.
            string code = string.Join("\n", File.ReadAllLines(path).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));

            Assert.Matches(new Regex(@"\bpublic\s+static\s+class\s+ModCardIcons\b"), code);
            Assert.Matches(new Regex(
                @"\bpublic\s+static\s+void\s+Draw\s*\(\s*(?:Cairo\s*\.\s*)?Context\s+\w+\s*,\s*ModCardIcon\s+\w+\s*,\s*double\s+\w+\s*,\s*double\s+\w+\s*,\s*double\s+\w+\s*,\s*double\s+\w+\s*\)"),
                code);
        }
    }
}
