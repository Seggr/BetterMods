using BetterMods.Localization;
using Xunit;

namespace BetterMods.Tests
{
    public sealed class MonospaceFontRulesTests
    {
        [Theory]
        [InlineData("ja")]
        [InlineData("ko")]
        [InlineData("zh-cn")]
        [InlineData("zh-tw")]
        [InlineData("th")]
        [InlineData("ar")]
        public void Languages_the_font_has_no_characters_for(string locale)
        {
            Assert.False(MonospaceFontRules.CanShow(locale));
        }

        [Theory]
        [InlineData("en")]
        [InlineData("de")]
        [InlineData("ru")]
        [InlineData("vi")]
        [InlineData("bg")]
        [InlineData("da")]
        [InlineData("eo")]
        [InlineData("fi")]
        [InlineData("lt")]
        [InlineData("nl")]
        [InlineData("no")]
        [InlineData("pt-pt")]
        [InlineData("sr")]
        [InlineData("sv-se")]
        [InlineData("")]
        [InlineData(null)]
        public void Every_other_language_keeps_the_monospaced_font(string locale)
        {
            Assert.True(MonospaceFontRules.CanShow(locale));
        }
    }
}
