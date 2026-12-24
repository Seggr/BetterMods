using System.Linq;
using System.Reflection;
using BetterMods.Gui;
using Xunit;

namespace BetterMods.Tests
{
    public sealed class PopupKindsTests
    {
        /// <summary>Other mods compare these values: add to the list, never change it.</summary>
        [Fact]
        public void The_published_ids_stay_the_same()
        {
            string[] ids = typeof(PopupKinds).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Select(field => (string)field.GetRawConstantValue())
                .ToArray();

            Assert.Equal(new[]
            {
                "other", "delete", "failed", "install-other-game-version", "restart", "wait", "open-mod-page", "import-profile",
                "choose-profile", "import-result", "replace-playstyle", "remove-comments", "save-playstyle", "profile-mismatch", "license"
            }, ids);
        }
    }
}
