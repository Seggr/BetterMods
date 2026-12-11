using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace BetterMods.Compat
{
    /// <summary>
    /// The one place every workaround for ANOTHER mod's mistake goes through (CLAUDE.md, Conventions):
    /// <list type="bullet">
    /// <item><see cref="IsActive(CompatWorkaround)"/> gates it on the offending mod being loaded.
    /// Without that mod BetterMods behaves exactly as vanilla - the other mod's convention is never
    /// our default.</item>
    /// <item><see cref="Used"/> is called every time the workaround actually runs. It writes two lines,
    /// at most once per <see cref="CompatLogLimiter.DefaultWindow"/> per workaround: a Notification
    /// (what we did, for which mod and version) and an Error naming the mod and version and what IT
    /// does wrong, so the log is useful to that mod's author.</item>
    /// </list>
    /// <para>
    /// "Loaded" means enabled in the CURRENT world's mod loader (<see cref="BetterModsModSystem.ClientApi"/>);
    /// in the main menu nothing is loaded. That matches the only offender so far: Komet installs its GL
    /// interception and Harmony patches per world and removes them when the world is left (NOTES,
    /// "Komet: in-place texture updates can show stale content"). If a future offender's effect
    /// outlives its world, give that workaround a sticky check instead of changing this one.
    /// </para>
    /// <para>The answer is cached per world. Thread-safe. Nothing here throws.</para>
    /// </summary>
    internal static class ModCompat
    {
        private readonly struct Presence
        {
            public Presence(bool loaded, string version)
            {
                Loaded = loaded;
                Version = version;
            }

            public bool Loaded { get; }

            public string Version { get; }
        }

        private static readonly object Gate = new object();
        private static readonly CompatLogLimiter Limiter = new CompatLogLimiter();
        private static readonly Dictionary<string, Presence> Cache = new Dictionary<string, Presence>(StringComparer.Ordinal);

        /// <summary>The world API the cache belongs to; weak so a left world is never kept alive.</summary>
        private static WeakReference<ICoreClientAPI> cachedFor;

        /// <summary>True if the mod <paramref name="workaround"/> works around is loaded in the current world.</summary>
        public static bool IsActive(CompatWorkaround workaround)
        {
            return workaround != null && IsActive(workaround.OffendingModId);
        }

        /// <summary>True if <paramref name="modId"/> is enabled in the current world. False in the main menu or on any failure.</summary>
        public static bool IsActive(string modId)
        {
            return Lookup(modId).Loaded;
        }

        /// <summary>The loaded version of <paramref name="modId"/> in the current world, or null.</summary>
        public static string LoadedVersion(string modId)
        {
            return Lookup(modId).Version;
        }

        /// <summary>
        /// Reports that <paramref name="workaround"/> just ran. Rate-limited per workaround; never throws.
        /// Message formats: <see cref="CompatWorkaround.HackUsedMessage"/> (Notification) and
        /// <see cref="CompatWorkaround.TheirMistakeMessage"/> (Error).
        /// </summary>
        public static void Used(CompatWorkaround workaround)
        {
            try
            {
                if (workaround == null) return;

                ILogger logger = BetterModsModSystem.Logger;
                if (logger == null) return;

                if (!Limiter.TryAcquire(workaround.Id)) return;

                string version = LoadedVersion(workaround.OffendingModId);
                logger.Notification("{0}", workaround.HackUsedMessage(version, Limiter.Window));
                logger.Error("{0}", workaround.TheirMistakeMessage(version, Limiter.Window));
            }
            catch (Exception)
            {
                // Logging a workaround must never break the thing it works around.
            }
        }

        /// <summary>Drops the per-world cache. Called when the world is left.</summary>
        public static void Forget()
        {
            lock (Gate)
            {
                Cache.Clear();
                cachedFor = null;
            }
        }

        private static Presence Lookup(string modId)
        {
            if (string.IsNullOrWhiteSpace(modId)) return default;

            ICoreClientAPI api;
            try
            {
                api = BetterModsModSystem.ClientApi;
            }
            catch (Exception)
            {
                return default;
            }

            if (api == null) return default;

            string failure = null;
            Presence result;
            lock (Gate)
            {
                if (cachedFor == null || !cachedFor.TryGetTarget(out ICoreClientAPI owner) || !ReferenceEquals(owner, api))
                {
                    Cache.Clear();
                    cachedFor = new WeakReference<ICoreClientAPI>(api);
                }

                if (Cache.TryGetValue(modId, out result)) return result;

                try
                {
                    IModLoader loader = api.ModLoader;
                    bool loaded = loader != null && loader.IsModEnabled(modId);
                    string version = loaded ? loader.GetMod(modId)?.Info?.Version : null;
                    result = new Presence(loaded, version);
                }
                catch (Exception e)
                {
                    failure = e.Message;
                    result = default;
                }

                // A failure is cached too: one warning per mod per world, not one per call.
                Cache[modId] = result;
            }

            if (failure != null)
            {
                try
                {
                    BetterModsModSystem.Logger?.Warning(
                        "[BetterMods] Could not check whether {0} is loaded; treating it as absent (vanilla behaviour): {1}", modId, failure);
                }
                catch (Exception)
                {
                    // Never throw from here.
                }
            }

            return result;
        }
    }
}
