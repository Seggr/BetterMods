using BetterMods.Config;
using Xunit;

namespace BetterMods.Tests
{
    public class SettingsHeaderGateTests
    {
        private const string Menu = "Vintagestory.Client.NoObf.GuiScreenSettings";
        private const string InGame = "Vintagestory.Client.NoObf.GuiDialogEscapeMenu";

        // ---------------------------------------------------------------- IsVanillaHost

        [Theory]
        [InlineData(Menu)]
        [InlineData(InGame)]
        public void IsVanillaHost_ExactHosts_True(string type)
        {
            Assert.True(SettingsHeaderGate.IsVanillaHost(type));
        }

        [Theory]
        [InlineData("Vintagestory.Client.NoObf.GuiScreenUixSettings")] // BetterUIX subclass, same namespace
        [InlineData("BetterUIX.GuiScreenUixSettings")]
        [InlineData("vintagestory.client.noobf.guiscreensettings")] // case mismatch
        [InlineData("Vintagestory.Client.NoObf.GuiDialogEscapemenu")]
        [InlineData("GuiScreenSettings")] // short name, not FullName
        [InlineData(" Vintagestory.Client.NoObf.GuiScreenSettings")]
        [InlineData("Vintagestory.Client.NoObf.GuiScreenSettings ")]
        [InlineData("Vintagestory.Client.NoObf.GuiScreenSettings+Inner")]
        [InlineData("")]
        [InlineData(null)]
        public void IsVanillaHost_AnythingElse_False(string type)
        {
            Assert.False(SettingsHeaderGate.IsVanillaHost(type));
        }

        // ---------------------------------------------------------------- ExpectedComposerName

        [Fact]
        public void ExpectedComposerName_Menu_AppendsMain()
        {
            Assert.Equal("gamesettingsmain", SettingsHeaderGate.ExpectedComposerName(Menu, "gamesettings"));
        }

        [Fact]
        public void ExpectedComposerName_InGame_AppendsIngame()
        {
            Assert.Equal("gamesettingsingame", SettingsHeaderGate.ExpectedComposerName(InGame, "gamesettings"));
        }

        [Theory]
        [InlineData("Vintagestory.Client.NoObf.GuiScreenUixSettings", "gamesettings")]
        [InlineData("BetterUIX.GuiScreenUixSettings", "gamesettings")]
        [InlineData("vintagestory.client.noobf.guiscreensettings", "gamesettings")]
        [InlineData(null, "gamesettings")]
        [InlineData("", "gamesettings")]
        [InlineData(Menu, null)]
        [InlineData(Menu, "")]
        [InlineData(InGame, null)]
        [InlineData(InGame, "")]
        public void ExpectedComposerName_NotVanillaOrNoName_Null(string type, string dialogName)
        {
            Assert.Null(SettingsHeaderGate.ExpectedComposerName(type, dialogName));
        }

        // ---------------------------------------------------------------- MayAddTabs

        [Theory]
        [InlineData(Menu, "gamesettings", "gamesettingsmain")]
        [InlineData(InGame, "gamesettings", "gamesettingsingame")]
        public void MayAddTabs_VanillaHostAndMatchingComposer_True(string type, string dialogName, string composer)
        {
            Assert.True(SettingsHeaderGate.MayAddTabs(type, dialogName, composer));
        }

        [Theory]
        // wrong suffix for the host
        [InlineData(Menu, "gamesettings", "gamesettingsingame")]
        [InlineData(InGame, "gamesettings", "gamesettingsmain")]
        // subclass / foreign host, even with the composer vanilla would have built
        [InlineData("Vintagestory.Client.NoObf.GuiScreenUixSettings", "gamesettings", "gamesettingsmain")]
        [InlineData("BetterUIX.GuiScreenUixSettings", "gamesettings", "gamesettingsmain")]
        // case mismatch on host, dialog name or composer
        [InlineData("VINTAGESTORY.CLIENT.NOOBF.GUISCREENSETTINGS", "gamesettings", "gamesettingsmain")]
        [InlineData(Menu, "gamesettings", "GameSettingsMain")]
        [InlineData(Menu, "gamesettings", "gamesettingsMAIN")]
        [InlineData(InGame, "GameSettings", "gamesettingsingame")]
        // composer for a different dialog, or bare suffix / bare name
        [InlineData(Menu, "gamesettings", "othersettingsmain")]
        [InlineData(Menu, "gamesettings", "main")]
        [InlineData(Menu, "gamesettings", "gamesettings")]
        [InlineData(Menu, "gamesettings", "gamesettingsmain ")]
        // null / empty inputs
        [InlineData(null, "gamesettings", "gamesettingsmain")]
        [InlineData("", "gamesettings", "gamesettingsmain")]
        [InlineData(Menu, null, "main")]
        [InlineData(Menu, "", "main")]
        [InlineData(InGame, "", "ingame")]
        [InlineData(Menu, "gamesettings", null)]
        [InlineData(Menu, "gamesettings", "")]
        [InlineData(null, null, null)]
        [InlineData("", "", "")]
        public void MayAddTabs_AnythingElse_False(string type, string dialogName, string composer)
        {
            Assert.False(SettingsHeaderGate.MayAddTabs(type, dialogName, composer));
        }

        // ---------------------------------------------------------------- MayRebuild

        [Theory]
        [InlineData(Menu, "gamesettings", "gamesettingsmain")]
        [InlineData(InGame, "gamesettings", "gamesettingsingame")]
        public void MayRebuild_VanillaShownAndMatching_True(string type, string dialogName, string composer)
        {
            Assert.True(SettingsHeaderGate.MayRebuild(type, dialogName, composer, isStillShown: true));
        }

        [Theory]
        [InlineData(Menu, "gamesettings", "gamesettingsmain")]
        [InlineData(InGame, "gamesettings", "gamesettingsingame")]
        public void MayRebuild_NoLongerShown_False(string type, string dialogName, string composer)
        {
            Assert.False(SettingsHeaderGate.MayRebuild(type, dialogName, composer, isStillShown: false));
        }

        [Theory]
        [InlineData(Menu, "gamesettings", "gamesettingsingame")]
        [InlineData(InGame, "gamesettings", "gamesettingsmain")]
        [InlineData("Vintagestory.Client.NoObf.GuiScreenUixSettings", "gamesettings", "gamesettingsmain")]
        [InlineData("BetterUIX.GuiScreenUixSettings", "gamesettings", "gamesettingsmain")]
        [InlineData("vintagestory.client.noobf.guidialogescapemenu", "gamesettings", "gamesettingsingame")]
        [InlineData(Menu, "gamesettings", "GAMESETTINGSMAIN")]
        [InlineData(null, "gamesettings", "gamesettingsmain")]
        [InlineData("", "gamesettings", "gamesettingsmain")]
        [InlineData(Menu, null, "main")]
        [InlineData(Menu, "", "main")]
        [InlineData(Menu, "gamesettings", null)]
        [InlineData(Menu, "gamesettings", "")]
        public void MayRebuild_ShownButNotVanillaMatch_False(string type, string dialogName, string composer)
        {
            Assert.False(SettingsHeaderGate.MayRebuild(type, dialogName, composer, isStillShown: true));
            Assert.False(SettingsHeaderGate.MayRebuild(type, dialogName, composer, isStillShown: false));
        }
    }
}
