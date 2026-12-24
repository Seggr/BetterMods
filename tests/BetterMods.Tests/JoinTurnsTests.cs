using BetterMods.Licensing;
using Xunit;

namespace BetterMods.Tests
{
    public class JoinTurnsTests
    {
        private readonly JoinTurns turns = new JoinTurns();

        [Fact]
        public void TheLatestGoesOn_AndOnlyThat()
        {
            int a = turns.Begin();
            int b = turns.Begin();

            // Whichever lookup ends first, and even with the window of the older one still under the newer.
            Assert.Equal(JoinStep.Drop, turns.AfterLookup(a, onScreen: false, underneath: true));
            Assert.Equal(JoinStep.Drop, turns.AfterLookup(a, onScreen: true, underneath: true));
            Assert.Equal(JoinStep.GoOn, turns.AfterLookup(b, onScreen: true, underneath: true));
        }

        [Fact]
        public void AQuestionOverTheWindow_IsAnsweredFirst()
        {
            int a = turns.Begin();
            Assert.Equal(JoinStep.Wait, turns.AfterLookup(a, onScreen: false, underneath: true));

            // Cancel in that question leads back to the window.
            Assert.Equal(JoinStep.GoOn, turns.AfterLookup(a, onScreen: true, underneath: true));
        }

        [Fact]
        public void AWindowThatIsGone_JoinsNothing()
        {
            Assert.Equal(JoinStep.Drop, turns.AfterLookup(turns.Begin(), onScreen: false, underneath: false));
        }

        [Fact]
        public void Cancel_EndsItsOwnJoin_NotALaterOne()
        {
            int a = turns.Begin();
            turns.End(a);
            Assert.False(turns.IsCurrent(a));
            Assert.Equal(JoinStep.Drop, turns.AfterLookup(a, onScreen: true, underneath: true));

            int b = turns.Begin();
            turns.End(a);
            Assert.True(turns.IsCurrent(b));
        }
    }
}
