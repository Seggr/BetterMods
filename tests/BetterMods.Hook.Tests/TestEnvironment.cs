using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace BetterMods.Hook.Tests
{
    /// <summary>Where the things the tests need are. Everything here is only ever read.</summary>
    internal static class TestEnvironment
    {
        /// <summary>
        /// NOT this branch's game version. The tests that need a game API use 1.22.7's, say so in their
        /// displayed names, and fail on any other version; they say nothing about 1.23.
        /// </summary>
        public const string ExpectedGameVersion = "1.22.7";

        public const string GameApiLabel = " [" + ExpectedGameVersion + " game API, not 1.23]";

        private static readonly string TestsDir = Metadata("TestsDir");

        public static string CurrentHook => Path.Combine(TestsDir, "HookUnderTest", Metadata("BuildOutput"), "BetterModsHook.dll");

        public static string ProbeDirectory => Path.Combine(TestsDir, "HookProbe", Metadata("BuildOutput"));

        public static string PatchBootstrapSource => Path.Combine(TestsDir, "..", "src", "PatchBootstrap.cs");

        /// <summary>The 1.22.7 API dll, or null. BETTERMODS_TEST_GAME_DIR overrides the install folder.</summary>
        public static string GameApi
        {
            get
            {
                string dir = Environment.GetEnvironmentVariable("BETTERMODS_TEST_GAME_DIR");
                string dll = Path.Combine(string.IsNullOrEmpty(dir) ? @"A:\Vintagestory-1.22.7" : dir, "VintagestoryAPI.dll");
                return File.Exists(dll) ? dll : null;
            }
        }

        /// <summary>
        /// Opt-in: a folder of <c>released_&lt;version&gt;</c> / <c>tag_&lt;version&gt;</c> folders, each
        /// with a <c>BetterModsHook.dll</c> and, for a released one, that release's zip as
        /// <c>release.zip</c>. Null when BETTERMODS_TEST_RELEASED_HOOKS does not name one.
        /// </summary>
        public static string ReleasedHooks
        {
            get
            {
                string dir = Environment.GetEnvironmentVariable("BETTERMODS_TEST_RELEASED_HOOKS");
                return !string.IsNullOrEmpty(dir) && Directory.Exists(dir) ? dir : null;
            }
        }

        private static string Metadata(string key)
        {
            return typeof(TestEnvironment).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == key).Value;
        }
    }

    /// <summary>A fact that needs the game's API dll: skipped, never passed, without it.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class GameApiFactAttribute : FactAttribute
    {
        public GameApiFactAttribute([CallerMemberName] string test = null)
        {
            DisplayName = test + TestEnvironment.GameApiLabel;
            if (TestEnvironment.GameApi == null) Skip = "No VintagestoryAPI.dll (set BETTERMODS_TEST_GAME_DIR to a 1.22.7 install).";
        }
    }

    /// <summary>A theory over released hooks: skipped, never passed, without them or the API dll.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class ReleasedHookTheoryAttribute : TheoryAttribute
    {
        public ReleasedHookTheoryAttribute([CallerMemberName] string test = null)
        {
            DisplayName = test + TestEnvironment.GameApiLabel;
            if (TestEnvironment.ReleasedHooks == null) Skip = "Set BETTERMODS_TEST_RELEASED_HOOKS to a folder of extracted release hooks.";
            else if (TestEnvironment.GameApi == null) Skip = "No VintagestoryAPI.dll (set BETTERMODS_TEST_GAME_DIR to a 1.22.7 install).";
        }
    }
}
