using System;
using System.Collections.Generic;

namespace BetterMods.Profiling
{
    /// <summary>
    /// Pure, test-linkable: one mod system's run of one loader phase, as the game edge measured it.
    /// <see cref="Phase"/> is the numeric value of the game's <c>ModRunPhase</c> (see
    /// <see cref="StartupTimings"/> for the values).
    /// </summary>
    public sealed class StartupRecord
    {
        public StartupRecord(bool isServer, string threadName, string modId, string modName, bool coreMod,
            string systemType, int phase, long elapsedTicks, bool failed)
        {
            IsServer = isServer;
            ThreadName = threadName ?? "";
            ModId = modId ?? "";
            ModName = modName;
            CoreMod = coreMod;
            SystemType = systemType ?? "";
            Phase = phase;
            ElapsedTicks = elapsedTicks < 0 ? 0 : elapsedTicks;
            Failed = failed;
        }

        public bool IsServer { get; }
        public string ThreadName { get; }
        public string ModId { get; }
        public string ModName { get; }
        public bool CoreMod { get; }
        public string SystemType { get; }
        public int Phase { get; }
        public long ElapsedTicks { get; }
        public bool Failed { get; }
    }

    /// <summary>
    /// Pure, test-linkable and thread-safe: the startup timings of the last world joined.
    /// <para>
    /// A world join runs one mod loader per side - the client's, plus in singleplayer the integrated
    /// server's on its own thread - and the two interleave. A "session" is therefore the set of loaders
    /// that belong to one join. A record from a loader the session has not seen starts a NEW session
    /// (dropping the old records) when the session already has a loader on that side, or when any
    /// loader of it has already run the dispose phase (the world was left); otherwise the loader joins
    /// the session. So the server's and the client's records of one singleplayer join end up together,
    /// whichever side starts first, and the last world's results stay until the next join.
    /// </para>
    /// <para>
    /// Loaders are compared by reference only; the game edge passes the <c>ModLoader</c> instance. They
    /// are held WEAKLY, so a world that was left does not keep its loader (and every mod system it
    /// holds) alive until the next join. Phases mirror <c>Vintagestory.Common.ModRunPhase</c>
    /// (verified 1.22.3 decompile / live 1.22.7): Pre 0, Start 1, AssetsLoaded 2, AssetsFinalize 3,
    /// Normal 4, Dispose 5.
    /// </para>
    /// </summary>
    public sealed class StartupTimings
    {
        public const int PhasePre = 0;
        public const int PhaseStart = 1;
        public const int PhaseAssetsLoaded = 2;
        public const int PhaseAssetsFinalize = 3;
        public const int PhaseNormal = 4;
        public const int PhaseDispose = 5;

        /// <summary>Records kept per session, so a mod that loops a loader cannot grow this without bound.</summary>
        public const int MaxRecords = 20000;

        private readonly object sync = new object();
        private readonly List<StartupRecord> records = new List<StartupRecord>();

        private WeakReference<object> clientLoader;
        private WeakReference<object> serverLoader;
        private bool disposed;
        private int dropped;

        /// <summary>Increases by one every time a new session starts; 0 before the first record.</summary>
        public int Session { get; private set; }

        /// <summary>
        /// Adds <paramref name="record"/> for <paramref name="loader"/>, starting a new session first
        /// when the loader belongs to a new world (see the class summary). Null arguments are ignored.
        /// </summary>
        public void Add(object loader, StartupRecord record)
        {
            if (loader == null || record == null) return;

            lock (sync)
            {
                bool known = Is(clientLoader, loader) || Is(serverLoader, loader);
                if (!known)
                {
                    // A collected loader still counts as "this side already had one".
                    WeakReference<object> sameSide = record.IsServer ? serverLoader : clientLoader;
                    if (Session == 0 || disposed || sameSide != null) StartSession();

                    if (record.IsServer) serverLoader = new WeakReference<object>(loader);
                    else clientLoader = new WeakReference<object>(loader);
                }

                if (record.Phase == PhaseDispose) disposed = true;

                if (records.Count < MaxRecords) records.Add(record);
                else dropped++;
            }
        }

        /// <summary>A copy of the current session's records, in the order they were added.</summary>
        public List<StartupRecord> Snapshot()
        {
            lock (sync)
            {
                return new List<StartupRecord>(records);
            }
        }

        /// <summary>Records of the current session that did not fit under <see cref="MaxRecords"/>.</summary>
        public int Dropped
        {
            get
            {
                lock (sync) return dropped;
            }
        }

        private static bool Is(WeakReference<object> held, object loader)
        {
            return held != null && held.TryGetTarget(out object target) && ReferenceEquals(target, loader);
        }

        private void StartSession()
        {
            records.Clear();
            clientLoader = null;
            serverLoader = null;
            disposed = false;
            dropped = 0;
            Session++;
        }
    }
}
