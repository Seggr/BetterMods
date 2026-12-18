using System.Collections.Generic;
using BetterMods.Diagnostics;
using Xunit;

namespace BetterMods.Tests
{
    public class JoinTraceBuilderTests
    {
        /// <summary>One tick = one millisecond.</summary>
        private const long Tps = 1000;

        private const long Base = 1_000_000;

        private static PhaseSample S(bool server, string mod, string sys, int phase, long start, long ms, bool failed = false, string ver = "1.0.0")
            => new PhaseSample(server, mod, ver, sys, phase, Base + start, ms, failed);

        [Fact]
        public void Build_ReproducesSpecExample()
        {
            List<PhaseSample> samples = new List<PhaseSample>
            {
                // Deliberately out of order.
                new PhaseSample(false, "carryon", "1.10.3", "CarryOn.CarrySystem", PhaseNames.Normal, Base + 3000, 25, true),
                new PhaseSample(true, "carryon", "1.10.3", "CarryOn.CarrySystem", PhaseNames.Normal, Base + 100, 20, false),
                new PhaseSample(true, "game", "1.22.7", "Vintagestory.GameContent.Core", PhaseNames.Pre, Base, 2, false),
                new PhaseSample(true, "carryon", "1.10.3", "CarryOn.CarrySystem", PhaseNames.Pre, Base + 10, 1, false),
            };
            JoinRecord record = new JoinRecord { T = 1797604890000, World = "9f2c1a7be04d3c55", Sp = true, Complete = true };

            long origin = JoinTraceBuilder.Build(record, samples, Tps, Base + 5000);

            Assert.Equal(Base, origin);
            Assert.Equal(
                "{\"type\":\"join\",\"t\":1797604890000,\"world\":\"9f2c1a7be04d3c55\",\"sp\":true,\"complete\":true,\"ms\":5000,\"sides\":[{\"side\":\"server\",\"start_ms\":0,\"ms\":120,\"mods\":[{\"id\":\"game\",\"ver\":\"1.22.7\",\"start_ms\":0,\"ms\":2,\"failed\":false,\"phases\":[{\"sys\":\"Vintagestory.GameContent.Core\",\"phase\":\"start_pre\",\"start_ms\":0,\"ms\":2,\"failed\":false}]},{\"id\":\"carryon\",\"ver\":\"1.10.3\",\"start_ms\":10,\"ms\":21,\"failed\":false,\"phases\":[{\"sys\":\"CarryOn.CarrySystem\",\"phase\":\"start_pre\",\"start_ms\":10,\"ms\":1,\"failed\":false},{\"sys\":\"CarryOn.CarrySystem\",\"phase\":\"start_server_side\",\"start_ms\":100,\"ms\":20,\"failed\":false}]}]},{\"side\":\"client\",\"start_ms\":3000,\"ms\":25,\"mods\":[{\"id\":\"carryon\",\"ver\":\"1.10.3\",\"start_ms\":3000,\"ms\":25,\"failed\":true,\"phases\":[{\"sys\":\"CarryOn.CarrySystem\",\"phase\":\"start_client_side\",\"start_ms\":3000,\"ms\":25,\"failed\":true}]}]}]}",
                DiagnosticsLineSerializer.ToLine(record));
        }

        [Fact]
        public void ModMs_IsSelfTime_SideMs_IsWallSpan()
        {
            List<PhaseSample> samples = new List<PhaseSample>
            {
                S(true, "a", "A", PhaseNames.Pre, 0, 5),
                S(true, "b", "B", PhaseNames.Pre, 5, 100),
                S(true, "a", "A", PhaseNames.Start, 500, 7),
            };
            JoinRecord record = new JoinRecord();

            JoinTraceBuilder.Build(record, samples, Tps, null);

            SideSpan side = Assert.Single(record.Sides);
            Assert.Equal(507, side.Ms);
            ModSpan a = side.Mods[0];
            Assert.Equal("a", a.Id);
            Assert.Equal(12, a.Ms);       // 5 + 7, not the 507 ms span
            Assert.Equal(2, a.Phases.Count);
            Assert.Equal(507, record.Ms); // no end timestamp: last phase end
        }

        [Fact]
        public void DisposePhases_AreSkipped_AndDoNotMoveTheOrigin()
        {
            List<PhaseSample> samples = new List<PhaseSample>
            {
                S(true, "old", "Old", PhaseNames.Dispose, -10_000, 50),
                S(true, "a", "A", PhaseNames.Pre, 0, 5),
                S(true, "a", "A", PhaseNames.Dispose, 10, 900),
            };
            JoinRecord record = new JoinRecord();

            long origin = JoinTraceBuilder.Build(record, samples, Tps, null);

            Assert.Equal(Base, origin);
            ModSpan mod = Assert.Single(Assert.Single(record.Sides).Mods);
            Assert.Equal("a", mod.Id);
            Assert.Single(mod.Phases);
            Assert.Equal(5, record.Ms);
            Assert.DoesNotContain("dispose", DiagnosticsLineSerializer.ToLine(record));
        }

        [Fact]
        public void Ordering_ByFirstStart_ServerFirstOnTie_ModsAndPhasesByStart()
        {
            List<PhaseSample> samples = new List<PhaseSample>
            {
                S(false, "c", "C", PhaseNames.Pre, 0, 1),
                S(true, "z", "Z", PhaseNames.Start, 30, 1),
                S(true, "y", "Y", PhaseNames.Pre, 20, 1),
                S(true, "z", "Z", PhaseNames.Pre, 0, 1),
            };
            JoinRecord record = new JoinRecord();

            JoinTraceBuilder.Build(record, samples, Tps, null);

            Assert.Equal(new[] { "server", "client" }, record.Sides.ConvertAll(s => s.Side).ToArray());
            SideSpan server = record.Sides[0];
            Assert.Equal(new[] { "z", "y" }, server.Mods.ConvertAll(m => m.Id).ToArray());
            Assert.Equal(new[] { "start_pre", "start" }, server.Mods[0].Phases.ConvertAll(p => p.Phase).ToArray());
            Assert.Equal(0, record.Sides[1].StartMs);
        }

        [Fact]
        public void SameModOnBothSides_IsTwoEntries_FailedIsPerSide()
        {
            List<PhaseSample> samples = new List<PhaseSample>
            {
                S(true, "m", "M", PhaseNames.Normal, 0, 4, failed: true),
                S(false, "m", "M", PhaseNames.Normal, 10, 6),
            };
            JoinRecord record = new JoinRecord();

            JoinTraceBuilder.Build(record, samples, Tps, Base + 100);

            Assert.Equal(2, record.Sides.Count);
            Assert.True(record.Sides[0].Mods[0].Failed);
            Assert.False(record.Sides[1].Mods[0].Failed);
            Assert.Equal("start_server_side", record.Sides[0].Mods[0].Phases[0].Phase);
            Assert.Equal("start_client_side", record.Sides[1].Mods[0].Phases[0].Phase);
            Assert.Equal(10, record.Sides[1].StartMs);
            Assert.Equal(100, record.Ms);
        }

        [Fact]
        public void TicksConvertToMilliseconds()
        {
            List<PhaseSample> samples = new List<PhaseSample>
            {
                new PhaseSample(true, "a", null, "A", PhaseNames.Pre, 0, 15_000, false),
                new PhaseSample(true, "a", null, "A", PhaseNames.Start, 20_000, -5, false),
            };
            JoinRecord record = new JoinRecord();

            JoinTraceBuilder.Build(record, samples, 10_000_000, null);

            ModSpan mod = record.Sides[0].Mods[0];
            Assert.Equal(1.5, mod.Ms, 9);
            Assert.Equal(2.0, mod.Phases[1].StartMs, 9);
            Assert.Equal(0, mod.Phases[1].Ms);
            Assert.Null(mod.Ver);
        }

        [Fact]
        public void NoSamples_ReturnsMaxValue_EmptyTrace()
        {
            JoinRecord record = new JoinRecord { Ms = 99 };

            Assert.Equal(long.MaxValue, JoinTraceBuilder.Build(record, null, Tps, 5));
            Assert.Equal(long.MaxValue, JoinTraceBuilder.Build(record, new List<PhaseSample> { null, S(true, "a", "A", PhaseNames.Dispose, 0, 1) }, Tps, 5));
            Assert.Equal(0, record.Ms);
            Assert.Empty(record.Sides);
        }

        [Fact]
        public void EndBeforeOrigin_MsIsNeverNegative()
        {
            JoinRecord record = new JoinRecord();
            JoinTraceBuilder.Build(record, new List<PhaseSample> { S(true, "a", "A", PhaseNames.Pre, 10, 1) }, Tps, Base);

            Assert.Equal(0, record.Ms);
        }
    }
}
