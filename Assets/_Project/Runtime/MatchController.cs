using System;
using UTTT.Core;

namespace UTTT {

    /// <summary>
    /// What the UI talks to. The local bot game and the online game expose the same surface,
    /// so the board view never knows whether the other player is a bot, a remote client or the host.
    /// </summary>
    public abstract class MatchController : IDisposable {

        /// <summary>Board to draw. Read-only for the UI.</summary>
        public abstract UltimateBoard Board { get; }
        public MatchSnapshot Snapshot { get; protected set; }
        public int LocalSeat { get; protected set; }
        public Mark LocalMark => MatchSession.MarkForSeat(LocalSeat);
        public abstract string OpponentLabel { get; }
        /// <summary>Room code for online games, null for the bot.</summary>
        public virtual string RoomCode => null;
        /// <summary>Extra line for the status bar (connection problems etc.), or null.</summary>
        public string ConnectionNote { get; protected set; }

        /// <summary>Raised when anything to draw changed.</summary>
        public event Action Updated;
        /// <summary>Raised when the match is over for good (left, host closed, failed). The argument is shown to the player.</summary>
        public event Action<string> Ended;

        public bool IsMyTurn =>
            Snapshot.Phase == MatchPhase.Playing && Board.Turn == LocalMark;

        public abstract void Tick(double now);
        public abstract void PlayCell(int index);
        public abstract void RequestRematch();
        public abstract void Leave();
        public virtual void Dispose() { }

        protected void RaiseUpdated() => Updated?.Invoke();
        protected void RaiseEnded(string message) => Ended?.Invoke(message);
    }
}
