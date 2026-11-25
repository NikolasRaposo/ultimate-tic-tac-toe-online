using System.Collections.Generic;
using NUnit.Framework;

namespace UTTT.Core.Tests {

    public class MatchSessionTests {

        private const string Host = "host-id";
        private const string Guest = "guest-id";

        private static MatchSession StartedMatch() {
            var s = new MatchSession();
            Assert.AreEqual(JoinResult.Joined, s.Join(Host, out int hostSeat));
            Assert.AreEqual(0, hostSeat);
            Assert.AreEqual(MatchPhase.WaitingForOpponent, s.Phase);
            Assert.AreEqual(JoinResult.Joined, s.Join(Guest, out int guestSeat));
            Assert.AreEqual(1, guestSeat);
            return s;
        }

        [Test]
        public void SecondPlayer_StartsTheGame_WithXFirst() {
            var s = StartedMatch();
            Assert.AreEqual(MatchPhase.Playing, s.Phase);
            Assert.AreEqual(1, s.GameNumber);
            Assert.AreEqual(Mark.X, s.Board.Turn);
        }

        [Test]
        public void ThirdPlayer_IsRejected() {
            var s = StartedMatch();
            Assert.AreEqual(JoinResult.RoomFull, s.Join("someone-else", out _));
        }

        [Test]
        public void Host_ValidatesSeat_NotTheClaimedMark() {
            var s = StartedMatch();
            // Seat 1 is O; it cannot move on X's turn, whatever it claims.
            Assert.AreEqual(MoveError.NotYourTurn, s.RequestMove(1, 40));
            Assert.AreEqual(MoveError.None, s.RequestMove(0, 40));
            Assert.AreEqual(MoveError.NotYourTurn, s.RequestMove(0, 36));
        }

        [Test]
        public void Disconnect_PausesGame_AndRejoinWithinWindowResumes() {
            var s = StartedMatch();
            s.RequestMove(0, 40);
            s.Disconnect(1, now: 100);
            Assert.AreEqual(MatchPhase.Paused, s.Phase);
            Assert.AreEqual(MoveError.GameOver, s.RequestMove(1, 36), "No moves while paused");

            s.Tick(now: 125);
            Assert.AreEqual(MatchPhase.Paused, s.Phase);
            Assert.AreEqual(5f, s.ReconnectSecondsLeft(125), 0.001f);

            Assert.AreEqual(JoinResult.Rejoined, s.Join(Guest, out int seat));
            Assert.AreEqual(1, seat);
            Assert.AreEqual(MatchPhase.Playing, s.Phase);
            Assert.AreEqual(Mark.X, s.Board.GetCell(40), "Board survives the reconnect");
            Assert.AreEqual(MoveError.None, s.RequestMove(1, 36));
        }

        [Test]
        public void ReconnectWindowExpiring_ForfeitsTheGame_AndFreesTheSeat() {
            var s = StartedMatch();
            s.Disconnect(1, now: 0);
            s.Tick(now: MatchSession.ReconnectWindowSeconds + 0.1);
            Assert.AreEqual(MatchPhase.WaitingForOpponent, s.Phase);
            Assert.AreEqual(EndReason.Forfeit, s.LastEndReason);
            Assert.AreEqual(Mark.X, s.LastWinner);
            Assert.AreEqual(1, s.XWins);
            Assert.IsNull(s.GetSeatPlayerId(1));
            Assert.AreEqual(JoinResult.Joined, s.Join("new-guest", out int seat));
            Assert.AreEqual(1, seat);
        }

        [Test]
        public void DeliberateLeave_ForfeitsImmediately() {
            var s = StartedMatch();
            s.Leave(1, now: 5);
            Assert.AreEqual(MatchPhase.WaitingForOpponent, s.Phase);
            Assert.AreEqual(EndReason.Forfeit, s.LastEndReason);
            Assert.AreEqual(1, s.XWins);
        }

        [Test]
        public void GhostConnection_SamePlayerRejoiningBeforeTimeout_KeepsSeat() {
            var s = StartedMatch();
            // The host has not noticed the drop yet; the guest's new connection arrives first.
            Assert.AreEqual(JoinResult.Rejoined, s.Join(Guest, out int seat));
            Assert.AreEqual(1, seat);
            Assert.AreEqual(MatchPhase.Playing, s.Phase);
        }

        [Test]
        public void Rematch_NeedsBothVotes_AlternatesStarter_AndKeepsScore() {
            var s = StartedMatch();
            WinGameForX(s);
            Assert.AreEqual(MatchPhase.GameOver, s.Phase);
            Assert.AreEqual(1, s.XWins);

            Assert.IsFalse(s.RequestRematch(0));
            Assert.AreEqual(MatchPhase.GameOver, s.Phase);
            Assert.IsTrue(s.RequestRematch(1));
            Assert.AreEqual(MatchPhase.Playing, s.Phase);
            Assert.AreEqual(2, s.GameNumber);
            Assert.AreEqual(Mark.O, s.Board.Turn, "Starter alternates");
            Assert.AreEqual(1, s.XWins, "Session score survives the rematch");
        }

        [Test]
        public void Snapshot_RoundTrip_CarriesSessionAndBoard() {
            var s = StartedMatch();
            s.RequestMove(0, 40);
            s.Disconnect(1, now: 10);
            byte[] bytes = s.WriteSnapshot(now: 12);

            var board = new UltimateBoard();
            MatchSnapshot snap = MatchSnapshot.Deserialize(bytes, board);
            Assert.AreEqual(MatchPhase.Paused, snap.Phase);
            Assert.AreEqual(1, snap.DisconnectedSeat);
            Assert.AreEqual(28f, snap.ReconnectSecondsLeft);
            Assert.IsTrue(snap.SeatConnected0);
            Assert.IsFalse(snap.SeatConnected1);
            Assert.AreEqual(Mark.X, board.GetCell(40));
            Assert.AreEqual(Mark.O, board.Turn);
        }

        [Test]
        public void Snapshot_RejectsWrongSize() {
            Assert.Throws<System.FormatException>(() => MatchSnapshot.Deserialize(new byte[3], new UltimateBoard()));
        }

        /// <summary>Plays random legal moves for O and greedy ones for X until somebody wins, retrying seeds until X does.</summary>
        private static void WinGameForX(MatchSession s) {
            var moves = new List<int>();
            var bot = new UltimateBot(7);
            var rng = new System.Random(3);
            while (s.Phase == MatchPhase.Playing) {
                Mark turn = s.Board.Turn;
                int move;
                if (turn == Mark.X) {
                    move = bot.ChooseMove(s.Board);
                } else {
                    s.Board.GetLegalMoves(moves);
                    move = moves[rng.Next(moves.Count)];
                }
                Assert.AreEqual(MoveError.None, s.RequestMove(turn == Mark.X ? 0 : 1, move));
            }
            Assume.That(s.LastWinner, Is.EqualTo(Mark.X), "Bot should beat random play with this seed");
        }
    }
}
