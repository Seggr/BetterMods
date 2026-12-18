using System;
using System.Globalization;
using System.Threading;
using BetterMods.Diagnostics;
using Xunit;

namespace BetterMods.Tests
{
    public class DiagnosticsRulesTests
    {
        // ------------------------------------------------------------ world id

        [Fact]
        public void HashWorldId_IsFirst16HexOfSha256OfUtf8()
        {
            // SHA-256("abc") = ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad
            Assert.Equal("ba7816bf8f01cfea", DiagnosticsRules.HashWorldId("abc"));
            // Non-ASCII: hashed as UTF-8 (c3 a9), not UTF-16.
            byte[] utf8 = System.Security.Cryptography.SHA256.HashData(new byte[] { 0xc3, 0xa9 });
            Assert.Equal(Convert.ToHexString(utf8, 0, 8).ToLowerInvariant(), DiagnosticsRules.HashWorldId("é"));
        }

        [Fact]
        public void HashWorldId_StableLowerHex_DoesNotLeakInput()
        {
            string id = "5b3f2a90-1c4e-4d7b-9a1e-0f8e2b7c6d5a";
            string hash = DiagnosticsRules.HashWorldId(id);

            Assert.Equal(hash, DiagnosticsRules.HashWorldId(id));
            Assert.Matches("^[0-9a-f]{16}$", hash);
            Assert.DoesNotContain("5b3f2a90", hash);
            Assert.NotEqual(hash, DiagnosticsRules.HashWorldId(id.ToUpperInvariant()));
            Assert.NotEqual(hash, DiagnosticsRules.HashWorldId(id + " "));
        }

        [Fact]
        public void HashWorldId_NullOrEmpty_IsNull()
        {
            Assert.Null(DiagnosticsRules.HashWorldId(null));
            Assert.Null(DiagnosticsRules.HashWorldId(""));
        }

        // ------------------------------------------------------------ text

        [Fact]
        public void Truncate_CutsAtMax_NeverSplitsSurrogatePair()
        {
            Assert.Null(DiagnosticsRules.Truncate(null, 5, out bool t0));
            Assert.False(t0);

            Assert.Equal("abc", DiagnosticsRules.Truncate("abc", 3, out bool t1));
            Assert.False(t1);

            Assert.Equal("ab", DiagnosticsRules.Truncate("abc", 2, out bool t2));
            Assert.True(t2);

            string emoji = "ab\U0001F600cd"; // a b <hi> <lo> c d
            Assert.Equal("ab", DiagnosticsRules.Truncate(emoji, 3, out bool t3));
            Assert.True(t3);
            Assert.Equal("ab\U0001F600", DiagnosticsRules.Truncate(emoji, 4));

            Assert.Equal("", DiagnosticsRules.Truncate("abc", -1, out bool t4));
            Assert.True(t4);
        }

        // ------------------------------------------------------------ game log

        [Theory]
        [InlineData(0, "chat")]
        [InlineData(1, "event")]
        [InlineData(2, "story_event")]
        [InlineData(3, "build")]
        [InlineData(4, "verbose_debug")]
        [InlineData(5, "debug")]
        [InlineData(6, "notification")]
        [InlineData(7, "warning")]
        [InlineData(8, "error")]
        [InlineData(9, "fatal")]
        [InlineData(10, "audit")]
        [InlineData(11, "worldgen")]
        [InlineData(12, "level_12")]
        [InlineData(-1, "level_-1")]
        public void LogLevelName_MatchesEnumLogType(int type, string name)
        {
            Assert.Equal(name, DiagnosticsRules.LogLevelName(type));
        }

        [Fact]
        public void ShouldCaptureLog_OnlySpecLevels()
        {
            string[] recorded = { "event", "story_event", "build", "notification", "warning", "error", "fatal" };

            for (int type = -2; type < 20; type++)
            {
                bool expected = Array.IndexOf(recorded, DiagnosticsRules.LogLevelName(type)) >= 0;
                Assert.True(expected == DiagnosticsRules.ShouldCaptureLog(type), "level " + type);
            }
        }

        [Fact]
        public void FormatLogMessage_NoArgsVerbatim_ArgsInvariant_BadFormatKept()
        {
            Assert.Equal("", DiagnosticsRules.FormatLogMessage(null, new object[] { 1 }));
            Assert.Equal("a {0} b", DiagnosticsRules.FormatLogMessage("a {0} b", null));
            Assert.Equal("a {0} b", DiagnosticsRules.FormatLogMessage("a {0} b", new object[0]));
            Assert.Equal("a {oops", DiagnosticsRules.FormatLogMessage("a {oops", new object[] { 1 }));
            Assert.Equal("x {1}", DiagnosticsRules.FormatLogMessage("x {1}", new object[] { 1 }));

            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("v=1.5 n=x", DiagnosticsRules.FormatLogMessage("v={0} n={1}", new object[] { 1.5, "x" }));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // ------------------------------------------------------------ http

        [Fact]
        public void TryUrlParts_HostAndPath_NeverQueryFragmentOrUserInfo()
        {
            Assert.True(DiagnosticsRules.TryUrlParts(new Uri("https://user:secret@mods.vintagestory.at/api/mod/carryon?token=abc#frag"), out string host, out string path));
            Assert.Equal("mods.vintagestory.at", host);
            Assert.Equal("/api/mod/carryon", path);

            Assert.True(DiagnosticsRules.TryUrlParts(new Uri("http://localhost:8080/a%20b?x=1"), out host, out path));
            Assert.Equal("localhost:8080", host);
            Assert.Equal("/a%20b", path);

            Assert.True(DiagnosticsRules.TryUrlParts(new Uri("https://example.com:443"), out host, out path));
            Assert.Equal("example.com", host);
            Assert.Equal("/", path);
        }

        [Fact]
        public void TryUrlParts_RelativeOrNull_False()
        {
            Assert.False(DiagnosticsRules.TryUrlParts(null, out string host, out string path));
            Assert.Null(host);
            Assert.False(DiagnosticsRules.TryUrlParts(new Uri("/api/mod?x=1", UriKind.Relative), out host, out path));
            Assert.Null(path);
        }

        // ------------------------------------------------------------ hardware

        [Fact]
        public void GpuFromGraphicCardInfos_TakesRendererLine()
        {
            string infos = "GC Vendor: NVIDIA Corporation\r\nGC Version: 4.6.0 NVIDIA 566.36\r\nGC Renderer: NVIDIA GeForce RTX 3070/PCIe/SSE2\r\nGC ShaderVersion: 4.60 NVIDIA";

            Assert.Equal("NVIDIA GeForce RTX 3070/PCIe/SSE2", DiagnosticsRules.GpuFromGraphicCardInfos(infos));
            Assert.Null(DiagnosticsRules.GpuFromGraphicCardInfos("GC Vendor: x\nGC Version: y"));
            Assert.Null(DiagnosticsRules.GpuFromGraphicCardInfos("GC Renderer:   "));
            Assert.Null(DiagnosticsRules.GpuFromGraphicCardInfos(null));
            Assert.Null(DiagnosticsRules.GpuFromGraphicCardInfos(""));
        }

        [Fact]
        public void CpuFromProcCpuinfo_FirstModelName()
        {
            string cpuinfo = "processor\t: 0\nvendor_id\t: AuthenticAMD\nmodel name\t: AMD Ryzen 7 5800X 8-Core Processor\ncpu MHz\t\t: 3800.000\n\nprocessor\t: 1\nmodel name\t: Other CPU\n";

            Assert.Equal("AMD Ryzen 7 5800X 8-Core Processor", DiagnosticsRules.CpuFromProcCpuinfo(cpuinfo));
            Assert.Null(DiagnosticsRules.CpuFromProcCpuinfo("processor\t: 0\nvendor_id\t: x\n"));
            Assert.Null(DiagnosticsRules.CpuFromProcCpuinfo(null));
        }

        // ------------------------------------------------------------ process

        [Fact]
        public void CpuPercent_OfAllCores_Clamped_NullForBadInterval()
        {
            Assert.Equal(25.0, DiagnosticsRules.CpuPercent(1000, 1000, 4).Value, 9);
            Assert.Equal(100.0, DiagnosticsRules.CpuPercent(1000, 1000, 1).Value, 9);
            Assert.Equal(100.0, DiagnosticsRules.CpuPercent(5000, 1000, 2).Value, 9);
            Assert.Equal(0.0, DiagnosticsRules.CpuPercent(-5, 1000, 2).Value, 9);
            Assert.Equal(0.0, DiagnosticsRules.CpuPercent(0, 60000, 16).Value, 9);
            Assert.Null(DiagnosticsRules.CpuPercent(10, 0, 4));
            Assert.Null(DiagnosticsRules.CpuPercent(10, -1, 4));
            Assert.Null(DiagnosticsRules.CpuPercent(10, 1000, 0));
        }

        [Fact]
        public void HandlerName_TypeDotMethod_QuestionMarksWhenUnknown()
        {
            Assert.Equal("CarryOn.Server.BlockEntityCarried.OnTick", DiagnosticsRules.HandlerName("CarryOn.Server.BlockEntityCarried", "OnTick"));
            Assert.Equal("?.OnTick", DiagnosticsRules.HandlerName(null, "OnTick"));
            Assert.Equal("T.?", DiagnosticsRules.HandlerName("T", ""));
        }

        [Fact]
        public void UnixMs_TreatsInputAsUtc()
        {
            Assert.Equal(0, DiagnosticsRules.UnixMs(new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
            Assert.Equal(1797604853000, DiagnosticsRules.UnixMs(new DateTime(2026, 12, 18, 14, 40, 53, DateTimeKind.Unspecified)));
        }
    }

    public class DiagnosticsSettingsTests
    {
        [Fact]
        public void Defaults_OffFiftyFiftyHardwareOn()
        {
            DiagnosticsSettings s = new DiagnosticsSettings();

            Assert.False(s.Enabled);
            Assert.Equal(50, s.MaxDiskMB);
            Assert.Equal(50, s.SlowCallMs);
            Assert.True(s.RecordHardware);
            Assert.Equal(50L * 1024 * 1024, s.MaxDiskBytes());
        }

        [Fact]
        public void Normalized_Null_IsDefaults()
        {
            DiagnosticsSettings s = DiagnosticsSettings.Normalized(null);

            Assert.False(s.Enabled);
            Assert.Equal(50, s.MaxDiskMB);
            Assert.Equal(50, s.SlowCallMs);
            Assert.True(s.RecordHardware);
        }

        [Fact]
        public void Normalized_IsACopy_FlagsCarried()
        {
            DiagnosticsSettings source = new DiagnosticsSettings { Enabled = true, RecordHardware = false, MaxDiskMB = 200, SlowCallMs = 16 };

            DiagnosticsSettings s = DiagnosticsSettings.Normalized(source);

            Assert.NotSame(source, s);
            Assert.True(s.Enabled);
            Assert.False(s.RecordHardware);
            Assert.Equal(200, s.MaxDiskMB);
            Assert.Equal(16, s.SlowCallMs);
            Assert.Equal(200L * 1024 * 1024, s.MaxDiskBytes());
        }

        [Theory]
        [InlineData(int.MinValue, 50)]
        [InlineData(-1, 50)]
        [InlineData(0, 50)]
        [InlineData(1, 5)]
        [InlineData(4, 5)]
        [InlineData(5, 5)]
        [InlineData(10240, 10240)]
        [InlineData(10241, 10240)]
        [InlineData(int.MaxValue, 10240)]
        public void Normalized_MaxDiskMB_DefaultWhenNonPositive_Clamped5To10240(int value, int expected)
        {
            Assert.Equal(expected, DiagnosticsSettings.Normalized(new DiagnosticsSettings { MaxDiskMB = value }).MaxDiskMB);
        }

        [Theory]
        [InlineData(-10, 50)]
        [InlineData(0, 50)]
        [InlineData(1, 1)]
        [InlineData(60000, 60000)]
        [InlineData(60001, 60000)]
        [InlineData(int.MaxValue, 60000)]
        public void Normalized_SlowCallMs_DefaultWhenNonPositive_Clamped1To60000(int value, int expected)
        {
            Assert.Equal(expected, DiagnosticsSettings.Normalized(new DiagnosticsSettings { SlowCallMs = value }).SlowCallMs);
        }

        [Fact]
        public void MaxDiskBytes_NoIntOverflowAtTheTop()
        {
            Assert.Equal(10240L * 1024 * 1024, DiagnosticsSettings.Normalized(new DiagnosticsSettings { MaxDiskMB = int.MaxValue }).MaxDiskBytes());
        }
    }
}
