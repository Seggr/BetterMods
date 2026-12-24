namespace BetterMods.Licensing
{
    /// <summary>What becomes of a join once its server's address was looked up.</summary>
    internal enum JoinStep
    {
        GoOn,

        /// <summary>Another question is open over the lookup's window, and may lead back to it.</summary>
        Wait,

        /// <summary>It was cancelled, or the player started something else.</summary>
        Drop
    }

    /// <summary>
    /// Numbers the joins and world starts the player confirmed, so that of several only the latest goes on: a
    /// join link can be accepted while the address of another server is still being looked up. Pure; main thread.
    /// </summary>
    internal sealed class JoinTurns
    {
        private int latest;

        /// <summary>A join or a world start was confirmed. Everything before it is over.</summary>
        public int Begin() => ++latest;

        /// <summary>The player cancelled <paramref name="turn"/>, or it cannot go on. Does nothing to a later one.</summary>
        public void End(int turn)
        {
            if (IsCurrent(turn)) latest++;
        }

        public bool IsCurrent(int turn) => turn == latest;

        /// <param name="turn">The join whose lookup is done.</param>
        /// <param name="onScreen">Its window is the current screen.</param>
        /// <param name="underneath">Its window is under the current screen.</param>
        public JoinStep AfterLookup(int turn, bool onScreen, bool underneath)
        {
            if (!IsCurrent(turn)) return JoinStep.Drop;
            if (onScreen) return JoinStep.GoOn;
            return underneath ? JoinStep.Wait : JoinStep.Drop;
        }
    }
}
