using System;

namespace UTTT.Core {

    public enum MatchPhase : byte {
        WaitingForOpponent = 0,
        Playing = 1,
        /// <summary>A player dropped mid-game; the seat is held while the reconnect window runs.</summary>
        Paused = 2,
        GameOver = 3,
    }

    public enum EndReason : byte { None = 0, Line = 1, Draw = 2, Forfeit = 3 }

    public enum JoinResult : byte { Joined, Rejoined, RoomFull, InvalidPlayer }

    /// <summary>
    /// Session state the host owns: two seats keyed by player id, the board, the score,
    /// rematch votes and the reconnect window. No Unity or networking types, so it is unit tested
    /// directly; the network layer only forwards requests here and broadcasts <see cref="WriteSnapshot"/>.
    ///
    /// Seat 0 is X (the host), seat 1 is O. The starting mark alternates every game.
    /// Time is passed in as seconds so tests control the clock.
    /// </summary>
    public sealed class MatchSession {

        public const float ReconnectWindowSeconds = 30f;
        public const int SeatCount = 2;

        private readonly string[] seatPlayerIds = new string[SeatCount];
        private readonly bool[] seatConnected = new bool[SeatCount];
        private readonly bool[] rematchVotes = new bool[SeatCount];

        public UltimateBoard Board { get; } = new UltimateBoard();
        public MatchPhase Phase { get; private set; } = MatchPhase.WaitingForOpponent;
        public EndReason LastEndReason { get; private set; }
        public Mark LastWinner { get; private set; }
        public int XWins { get; private set; }
        public int OWins { get; private set; }
        public int Draws { get; private set; }
        public int GameNumber { get; private set; }
        public Mark StartingMark { get; private set; } = Mark.X;

        /// <summary>Seat waiting to reconnect, or -1.</summary>
        public int DisconnectedSeat { get; private set; } = -1;
        private double reconnectDeadline;
        private MatchPhase phaseBeforePause;

        /// <summary>Raised whenever anything visible changed, so the host knows to broadcast.</summary>
        public event Action Changed;

        public static Mark MarkForSeat(int seat) => seat == 0 ? Mark.X : Mark.O;
        public string GetSeatPlayerId(int seat) => seatPlayerIds[seat];
        public bool IsSeatConnected(int seat) => seatConnected[seat];
        public bool HasVotedRematch(int seat) => rematchVotes[seat];

        public int FindSeat(string playerId) {
            for (int i = 0; i < SeatCount; i++) {
                if (seatPlayerIds[i] == playerId) return i;
            }
            return -1;
        }

        public float ReconnectSecondsLeft(double now) =>
            DisconnectedSeat < 0 ? 0f : (float)Math.Max(0, reconnectDeadline - now);

        // ---------- Seats ----------

        public JoinResult Join(string playerId, out int seat) {
            seat = -1;
            if (string.IsNullOrEmpty(playerId)) return JoinResult.InvalidPlayer;

            seat = FindSeat(playerId);
            if (seat >= 0) {
                // Same player id coming back: a reconnect, or a duplicate tab that replaces the old one.
                seatConnected[seat] = true;
                if (DisconnectedSeat == seat) {
                    DisconnectedSeat = -1;
                    Phase = phaseBeforePause;
                }
                Notify();
                return JoinResult.Rejoined;
            }

            for (int i = 0; i < SeatCount; i++) {
                if (seatPlayerIds[i] == null) {
                    seat = i;
                    seatPlayerIds[i] = playerId;
                    seatConnected[i] = true;
                    if (seatPlayerIds[0] != null && seatPlayerIds[1] != null) {
                        // A new pair starts a fresh scoreboard.
                        XWins = OWins = Draws = 0;
                        GameNumber = 0;
                        StartingMark = Mark.O; // flipped to X by StartGame
                        StartGame();
                    }
                    Notify();
                    return JoinResult.Joined;
                }
            }
            seat = -1;
            return JoinResult.RoomFull;
        }

        public void Disconnect(int seat, double now) {
            if (seat < 0 || seat >= SeatCount || !seatConnected[seat]) return;
            seatConnected[seat] = false;
            rematchVotes[seat] = false;

            if (Phase == MatchPhase.WaitingForOpponent) {
                seatPlayerIds[seat] = null;
            } else if (DisconnectedSeat < 0) {
                DisconnectedSeat = seat;
                reconnectDeadline = now + ReconnectWindowSeconds;
                phaseBeforePause = Phase;
                Phase = MatchPhase.Paused;
            } else {
                // Both players gone: nothing left to protect.
                ResetToLobby();
            }
            Notify();
        }

        /// <summary>A deliberate leave: no reconnect window, the seat opens right away.</summary>
        public void Leave(int seat, double now) {
            Disconnect(seat, now);
            if (DisconnectedSeat == seat) {
                reconnectDeadline = now;
                Tick(now);
            }
        }

        /// <summary>Call every frame on the host. Ends the reconnect window when it runs out.</summary>
        public void Tick(double now) {
            if (DisconnectedSeat < 0 || now < reconnectDeadline) return;

            int gone = DisconnectedSeat;
            DisconnectedSeat = -1;
            MatchPhase interrupted = phaseBeforePause;

            if (interrupted == MatchPhase.Playing) {
                Mark winner = MarkForSeat(gone).Opponent();
                FinishGame(EndReason.Forfeit, winner);
            }
            // The seat opens for someone new; the remaining player waits in the room.
            seatPlayerIds[gone] = null;
            Array.Clear(rematchVotes, 0, SeatCount);
            Phase = MatchPhase.WaitingForOpponent;
            Notify();
        }

        // ---------- Game ----------

        public MoveError RequestMove(int seat, int index) {
            if (seat < 0 || seat >= SeatCount) return MoveError.NotYourTurn;
            if (Phase != MatchPhase.Playing) return MoveError.GameOver;

            MoveError error = Board.TryPlay(MarkForSeat(seat), index);
            if (error != MoveError.None) return error;

            if (Board.IsOver) {
                if (Board.Result == BoardResult.Draw) FinishGame(EndReason.Draw, Mark.None);
                else FinishGame(EndReason.Line, Board.Result.Winner());
            }
            Notify();
            return MoveError.None;
        }

        /// <summary>Both seats must vote. Returns true when the new game started.</summary>
        public bool RequestRematch(int seat) {
            if (Phase != MatchPhase.GameOver || seat < 0 || seat >= SeatCount) return false;
            rematchVotes[seat] = true;
            bool start = rematchVotes[0] && rematchVotes[1];
            if (start) StartGame();
            Notify();
            return start;
        }

        private void StartGame() {
            GameNumber++;
            StartingMark = StartingMark.Opponent();
            Board.Reset(StartingMark);
            Array.Clear(rematchVotes, 0, SeatCount);
            LastEndReason = EndReason.None;
            LastWinner = Mark.None;
            Phase = MatchPhase.Playing;
        }

        private void FinishGame(EndReason reason, Mark winner) {
            LastEndReason = reason;
            LastWinner = winner;
            if (winner == Mark.X) XWins++;
            else if (winner == Mark.O) OWins++;
            else Draws++;
            Phase = MatchPhase.GameOver;
        }

        private void ResetToLobby() {
            Array.Clear(seatPlayerIds, 0, SeatCount);
            Array.Clear(seatConnected, 0, SeatCount);
            Array.Clear(rematchVotes, 0, SeatCount);
            DisconnectedSeat = -1;
            Phase = MatchPhase.WaitingForOpponent;
            Board.Reset();
        }

        private void Notify() => Changed?.Invoke();

        // ---------- Snapshot sent to clients ----------

        public MatchSnapshot ToSnapshot(double now) => new MatchSnapshot {
            Phase = Phase,
            EndReason = LastEndReason,
            LastWinner = LastWinner,
            XWins = XWins,
            OWins = OWins,
            Draws = Draws,
            GameNumber = GameNumber,
            SeatConnected0 = seatConnected[0],
            SeatConnected1 = seatConnected[1],
            SeatTaken1 = seatPlayerIds[1] != null,
            Rematch0 = rematchVotes[0],
            Rematch1 = rematchVotes[1],
            DisconnectedSeat = DisconnectedSeat,
            ReconnectSecondsLeft = ReconnectSecondsLeft(now),
        };

        public byte[] WriteSnapshot(double now) => ToSnapshot(now).Serialize(Board);
    }
}
