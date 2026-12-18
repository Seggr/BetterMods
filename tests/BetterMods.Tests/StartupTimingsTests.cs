using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using BetterMods.Profiling;
using Xunit;

namespace BetterMods.Tests
{
    public class StartupTimingsTests
    {
        private static StartupRecord Rec(bool server, string modId = "mymod", int phase = StartupTimings.PhaseStart,
            long ticks = 10, bool failed = false, string system = "Sys")
        {
            return new StartupRecord(server, server ? "server" : "client", modId, null, false, system, phase, ticks, failed);
        }

        [Fact]
        public void StartupRecord_NullsAndNegativeTicks_Normalised()
        {
            StartupRecord r = new StartupRecord(true, null, null, null, true, null, 3, -50, true);

            Assert.Equal("", r.ThreadName);
            Assert.Equal("", r.ModId);
            Assert.Null(r.ModName);
            Assert.Equal("", r.SystemType);
            Assert.Equal(0, r.ElapsedTicks);
            Assert.True(r.IsServer);
            Assert.True(r.CoreMod);
            Assert.True(r.Failed);
            Assert.Equal(3, r.Phase);
        }

        [Fact]
        public void Phases_MirrorModRunPhase()
        {
            Assert.Equal(0, StartupTimings.PhasePre);
            Assert.Equal(1, StartupTimings.PhaseStart);
            Assert.Equal(2, StartupTimings.PhaseAssetsLoaded);
            Assert.Equal(3, StartupTimings.PhaseAssetsFinalize);
            Assert.Equal(4, StartupTimings.PhaseNormal);
            Assert.Equal(5, StartupTimings.PhaseDispose);
        }

        [Fact]
        public void Fresh_SessionZero_Empty()
        {
            StartupTimings t = new StartupTimings();
            Assert.Equal(0, t.Session);
            Assert.Empty(t.Snapshot());
            Assert.Equal(0, t.Dropped);
        }

        [Fact]
        public void NullArguments_Ignored()
        {
            StartupTimings t = new StartupTimings();
            t.Add(null, Rec(false));
            t.Add(new object(), null);

            Assert.Equal(0, t.Session);
            Assert.Empty(t.Snapshot());
        }

        [Fact]
        public void FirstRecord_StartsSessionOne()
        {
            StartupTimings t = new StartupTimings();
            t.Add(new object(), Rec(false));

            Assert.Equal(1, t.Session);
            Assert.Single(t.Snapshot());
        }

        [Fact]
        public void ServerFirst_ThenClient_OneSession()
        {
            StartupTimings t = new StartupTimings();
            object server = new object(), client = new object();

            t.Add(server, Rec(true, "a"));
            t.Add(client, Rec(false, "b"));
            t.Add(server, Rec(true, "c"));
            t.Add(client, Rec(false, "d"));

            Assert.Equal(1, t.Session);
            Assert.Equal(new[] { "a", "b", "c", "d" }, t.Snapshot().Select(r => r.ModId));
        }

        [Fact]
        public void ClientFirst_ThenServer_OneSession()
        {
            StartupTimings t = new StartupTimings();
            object server = new object(), client = new object();

            t.Add(client, Rec(false, "a"));
            t.Add(server, Rec(true, "b"));

            Assert.Equal(1, t.Session);
            Assert.Equal(2, t.Snapshot().Count);
        }

        [Fact]
        public void NewLoaderSameSide_StartsNewSession_DropsOldRecords()
        {
            StartupTimings t = new StartupTimings();
            object client1 = new object(), server1 = new object(), client2 = new object();

            t.Add(client1, Rec(false, "old1"));
            t.Add(server1, Rec(true, "old2"));
            t.Add(client2, Rec(false, "new"));

            Assert.Equal(2, t.Session);
            Assert.Equal(new[] { "new" }, t.Snapshot().Select(r => r.ModId));

            // The old server loader is no longer part of the session: it is unknown, the server side is
            // free, so it JOINS the new session rather than resetting it.
            t.Add(server1, Rec(true, "late"));
            Assert.Equal(2, t.Session);
            Assert.Equal(new[] { "new", "late" }, t.Snapshot().Select(r => r.ModId));
        }

        [Fact]
        public void NewServerLoaderAfterServer_StartsNewSession()
        {
            StartupTimings t = new StartupTimings();
            t.Add(new object(), Rec(true, "a"));
            t.Add(new object(), Rec(true, "b"));

            Assert.Equal(2, t.Session);
            Assert.Equal(new[] { "b" }, t.Snapshot().Select(r => r.ModId));
        }

        [Fact]
        public void KnownLoader_NeverStartsSession()
        {
            StartupTimings t = new StartupTimings();
            object client = new object();
            for (int i = 0; i < 5; i++) t.Add(client, Rec(false));

            Assert.Equal(1, t.Session);
            Assert.Equal(5, t.Snapshot().Count);
        }

        [Fact]
        public void AfterDispose_KnownLoaderStillAppends_NewLoaderOtherSideResets()
        {
            StartupTimings t = new StartupTimings();
            object client = new object(), server = new object();

            t.Add(client, Rec(false, "start"));
            t.Add(client, Rec(false, "bye", StartupTimings.PhaseDispose));
            t.Add(client, Rec(false, "bye2", StartupTimings.PhaseDispose));
            Assert.Equal(1, t.Session);
            Assert.Equal(3, t.Snapshot().Count);

            // The server side was free, but the world was left: a new loader is a new join.
            t.Add(server, Rec(true, "next"));
            Assert.Equal(2, t.Session);
            Assert.Equal(new[] { "next" }, t.Snapshot().Select(r => r.ModId));

            // ...and the new session is not "disposed": the matching client joins it.
            t.Add(new object(), Rec(false, "next-client"));
            Assert.Equal(2, t.Session);
            Assert.Equal(2, t.Snapshot().Count);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference AddWithTransientLoader(StartupTimings t, bool server, string modId)
        {
            object loader = new object();
            t.Add(loader, Rec(server, modId));
            return new WeakReference(loader);
        }

        [Fact]
        public void CollectedLoader_IsNotHeld_AndStillCountsAsSideTaken()
        {
            StartupTimings t = new StartupTimings();
            WeakReference gone = AddWithTransientLoader(t, false, "old");

            for (int i = 0; i < 10 && gone.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            Assert.False(gone.IsAlive); // held weakly: the loader of a left world can be collected
            Assert.Equal(1, t.Session);

            t.Add(new object(), Rec(false, "new"));
            Assert.Equal(2, t.Session);
            Assert.Equal(new[] { "new" }, t.Snapshot().Select(r => r.ModId));
        }

        [Fact]
        public void MaxRecords_ExtraDropped_ResetOnNewSession()
        {
            StartupTimings t = new StartupTimings();
            object loader = new object();

            for (int i = 0; i < StartupTimings.MaxRecords + 7; i++) t.Add(loader, Rec(false, ticks: i));

            List<StartupRecord> snap = t.Snapshot();
            Assert.Equal(StartupTimings.MaxRecords, snap.Count);
            Assert.Equal(7, t.Dropped);
            Assert.Equal(StartupTimings.MaxRecords - 1, snap[snap.Count - 1].ElapsedTicks); // the first ones are kept

            t.Add(new object(), Rec(false));
            Assert.Equal(0, t.Dropped);
            Assert.Single(t.Snapshot());
        }

        [Fact]
        public void Snapshot_InAddOrder_AndIndependentCopy()
        {
            StartupTimings t = new StartupTimings();
            object loader = new object();
            for (int i = 0; i < 5; i++) t.Add(loader, Rec(false, "m" + i));

            List<StartupRecord> snap = t.Snapshot();
            Assert.Equal(new[] { "m0", "m1", "m2", "m3", "m4" }, snap.Select(r => r.ModId));

            snap.Clear();
            t.Add(loader, Rec(false, "m5"));
            Assert.Empty(snap);
            Assert.Equal(6, t.Snapshot().Count);

            List<StartupRecord> before = t.Snapshot();
            t.Add(new object(), Rec(false, "reset"));
            Assert.Equal(6, before.Count);
        }

        [Fact]
        public void ConcurrentAdds_OneLoader_NoLostOrTornRecords()
        {
            const int threads = 8;
            const int perThread = 2000;
            StartupTimings t = new StartupTimings();
            object loader = new object();
            using Barrier barrier = new Barrier(threads + 1);
            int snapshotsTaken = 0;

            Task[] writers = Enumerable.Range(0, threads).Select(n => Task.Factory.StartNew(() =>
            {
                barrier.SignalAndWait();
                for (int i = 0; i < perThread; i++)
                {
                    long id = n * 100000L + i;
                    t.Add(loader, new StartupRecord(false, "t" + n, "mod" + n, "Mod " + n, false, "Sys" + id, i % 5, id, i % 2 == 0));
                }
            }, TaskCreationOptions.LongRunning)).ToArray();

            Task reader = Task.Factory.StartNew(() =>
            {
                barrier.SignalAndWait();
                while (!Task.WaitAll(writers, 0))
                {
                    List<StartupRecord> s = t.Snapshot();
                    Assert.True(s.Count <= threads * perThread);
                    Assert.DoesNotContain(null, s);
                    _ = t.Dropped;
                    snapshotsTaken++;
                }
            }, TaskCreationOptions.LongRunning);

            Task.WaitAll(writers);
            reader.Wait();

            List<StartupRecord> all = t.Snapshot();
            Assert.Equal(1, t.Session);
            Assert.Equal(0, t.Dropped);
            Assert.Equal(threads * perThread, all.Count);
            Assert.Equal(threads * perThread, all.Select(r => r.ElapsedTicks).Distinct().Count());

            foreach (StartupRecord r in all)
            {
                int n = (int)(r.ElapsedTicks / 100000L);
                int i = (int)(r.ElapsedTicks % 100000L);
                Assert.Equal("t" + n, r.ThreadName);
                Assert.Equal("mod" + n, r.ModId);
                Assert.Equal("Mod " + n, r.ModName);
                Assert.Equal("Sys" + r.ElapsedTicks, r.SystemType);
                Assert.Equal(i % 5, r.Phase);
                Assert.Equal(i % 2 == 0, r.Failed);
            }

            // Each thread's own records stay in that thread's order.
            for (int n = 0; n < threads; n++)
            {
                List<long> mine = all.Where(r => r.ThreadName == "t" + n).Select(r => r.ElapsedTicks).ToList();
                Assert.Equal(mine.OrderBy(x => x), mine);
            }
        }

        [Fact]
        public void ConcurrentAdds_ClientAndServerLoaders_EndUpInOneSession()
        {
            const int perSide = 3000;
            StartupTimings t = new StartupTimings();
            object client = new object(), server = new object();
            using Barrier barrier = new Barrier(2);

            Task Side(bool isServer, object loader) => Task.Factory.StartNew(() =>
            {
                barrier.SignalAndWait();
                for (int i = 0; i < perSide; i++) t.Add(loader, Rec(isServer, ticks: i));
            }, TaskCreationOptions.LongRunning);

            Task.WaitAll(Side(false, client), Side(true, server));

            List<StartupRecord> all = t.Snapshot();
            Assert.Equal(1, t.Session);
            Assert.Equal(perSide, all.Count(r => r.IsServer));
            Assert.Equal(perSide, all.Count(r => !r.IsServer));
        }
    }
}
