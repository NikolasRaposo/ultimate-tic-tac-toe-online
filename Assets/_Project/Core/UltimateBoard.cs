using System;
using System.Collections.Generic;

namespace UTTT.Core {

    public enum Mark : byte { None = 0, X = 1, O = 2 }

    /// <summary>State of one of the nine small boards (or of the whole game).</summary>
    public enum BoardResult : byte { Open = 0, XWon = 1, OWon = 2, Draw = 3 }

    public enum MoveError : byte {
        None = 0,
        GameOver,
        NotYourTurn,
        OutOfRange,
        WrongBoard,
        BoardClosed,
        CellOccupied,
    }

    public static class MarkExtensions {
        public static Mark Opponent(this Mark mark) =>
            mark == Mark.X ? Mark.O : mark == Mark.O ? Mark.X : Mark.None;

        public static BoardResult ToWin(this Mark mark) =>
            mark == Mark.X ? BoardResult.XWon : mark == Mark.O ? BoardResult.OWon : BoardResult.Open;

        public static Mark Winner(this BoardResult result) =>
            result == BoardResult.XWon ? Mark.X : result == BoardResult.OWon ? Mark.O : Mark.None;
    }

    /// <summary>
    /// Ultimate tic-tac-toe rules, with no Unity dependency so the host, the bot and the tests
    /// all run the exact same code.
    ///
    /// Layout: 9 small boards, each with 9 cells. A move is a global index 0..80 where
    /// board = index / 9 and cell = index % 9. Inside a 3x3 group, index = row * 3 + col.
    ///
    /// Rules:
    /// - X moves first unless the match says otherwise.
    /// - The cell you play decides the board your opponent must play in next.
    /// - If that board is already won or full, the opponent may play in any open board.
    /// - Three won boards in a line win the game. If every board closes without that, it's a draw.
    /// </summary>
    public sealed class UltimateBoard {

        public const int BoardCount = 9;
        public const int CellCount = 81;
        public const int AnyBoard = -1;

        public static readonly int[][] Lines = {
            new[] { 0, 1, 2 }, new[] { 3, 4, 5 }, new[] { 6, 7, 8 }, // rows
            new[] { 0, 3, 6 }, new[] { 1, 4, 7 }, new[] { 2, 5, 8 }, // columns
            new[] { 0, 4, 8 }, new[] { 2, 4, 6 },                    // diagonals
        };

        private readonly Mark[] cells = new Mark[CellCount];
        private readonly BoardResult[] boards = new BoardResult[BoardCount];

        public Mark Turn { get; private set; }
        /// <summary>Board the current player must play in, or <see cref="AnyBoard"/>.</summary>
        public int ActiveBoard { get; private set; }
        public BoardResult Result { get; private set; }
        /// <summary>Global index of the last move, or -1.</summary>
        public int LastMove { get; private set; }
        public int MoveCount { get; private set; }
        /// <summary>The three small boards that won the game, or null.</summary>
        public int[] WinningLine { get; private set; }

        public bool IsOver => Result != BoardResult.Open;

        public UltimateBoard(Mark firstPlayer = Mark.X) {
            Reset(firstPlayer);
        }

        public void Reset(Mark firstPlayer = Mark.X) {
            if (firstPlayer == Mark.None) throw new ArgumentException("First player must be X or O.", nameof(firstPlayer));
            Array.Clear(cells, 0, cells.Length);
            Array.Clear(boards, 0, boards.Length);
            Turn = firstPlayer;
            ActiveBoard = AnyBoard;
            Result = BoardResult.Open;
            LastMove = -1;
            MoveCount = 0;
            WinningLine = null;
        }

        public UltimateBoard Clone() {
            var copy = new UltimateBoard(Turn);
            CopyTo(copy);
            return copy;
        }

        public void CopyTo(UltimateBoard target) {
            Array.Copy(cells, target.cells, CellCount);
            Array.Copy(boards, target.boards, BoardCount);
            target.Turn = Turn;
            target.ActiveBoard = ActiveBoard;
            target.Result = Result;
            target.LastMove = LastMove;
            target.MoveCount = MoveCount;
            target.WinningLine = WinningLine;
        }

        public Mark GetCell(int index) => cells[index];
        public Mark GetCell(int board, int cell) => cells[board * 9 + cell];
        public BoardResult GetBoard(int board) => boards[board];
        public static int ToIndex(int board, int cell) => board * 9 + cell;

        public bool IsBoardPlayable(int board) {
            if (IsOver || boards[board] != BoardResult.Open) return false;
            return ActiveBoard == AnyBoard || ActiveBoard == board;
        }

        public MoveError Validate(Mark player, int index) {
            if (IsOver) return MoveError.GameOver;
            if (player != Turn) return MoveError.NotYourTurn;
            if (index < 0 || index >= CellCount) return MoveError.OutOfRange;
            int board = index / 9;
            if (boards[board] != BoardResult.Open) return MoveError.BoardClosed;
            if (ActiveBoard != AnyBoard && ActiveBoard != board) return MoveError.WrongBoard;
            if (cells[index] != Mark.None) return MoveError.CellOccupied;
            return MoveError.None;
        }

        /// <summary>Validates and applies a move. The board is unchanged when this returns an error.</summary>
        public MoveError TryPlay(Mark player, int index) {
            MoveError error = Validate(player, index);
            if (error != MoveError.None) return error;
            Apply(index);
            return MoveError.None;
        }

        private void Apply(int index) {
            int board = index / 9;
            int cell = index % 9;
            cells[index] = Turn;
            LastMove = index;
            MoveCount++;

            boards[board] = EvaluateSmallBoard(board);
            UpdateResult();

            Turn = Turn.Opponent();
            // The cell played picks the next board. A closed board frees the next move.
            ActiveBoard = boards[cell] == BoardResult.Open ? cell : AnyBoard;
            if (IsOver) ActiveBoard = AnyBoard;
        }

        private BoardResult EvaluateSmallBoard(int board) {
            int offset = board * 9;
            foreach (int[] line in Lines) {
                Mark a = cells[offset + line[0]];
                if (a != Mark.None && a == cells[offset + line[1]] && a == cells[offset + line[2]]) {
                    return a.ToWin();
                }
            }
            for (int i = 0; i < 9; i++) {
                if (cells[offset + i] == Mark.None) return BoardResult.Open;
            }
            return BoardResult.Draw;
        }

        private void UpdateResult() {
            foreach (int[] line in Lines) {
                BoardResult a = boards[line[0]];
                if ((a == BoardResult.XWon || a == BoardResult.OWon) && a == boards[line[1]] && a == boards[line[2]]) {
                    Result = a;
                    WinningLine = line;
                    return;
                }
            }
            for (int b = 0; b < BoardCount; b++) {
                if (boards[b] == BoardResult.Open) return;
            }
            Result = BoardResult.Draw;
        }

        public void GetLegalMoves(List<int> into) {
            into.Clear();
            if (IsOver) return;
            for (int b = 0; b < BoardCount; b++) {
                if (!IsBoardPlayable(b)) continue;
                int offset = b * 9;
                for (int c = 0; c < 9; c++) {
                    if (cells[offset + c] == Mark.None) into.Add(offset + c);
                }
            }
        }

        // ---------- Serialization (the whole game fits in 85 bytes) ----------

        public const int SerializedSize = CellCount + 4;

        public void WriteTo(byte[] buffer, int offset) {
            for (int i = 0; i < CellCount; i++) buffer[offset + i] = (byte)cells[i];
            buffer[offset + 81] = (byte)Turn;
            buffer[offset + 82] = (byte)(ActiveBoard + 1);
            buffer[offset + 83] = (byte)(LastMove + 1);
            buffer[offset + 84] = (byte)Math.Min(MoveCount, 255);
        }

        /// <summary>Rebuilds a board from bytes. Derived state (board results, winner) is recomputed, not trusted.</summary>
        public void ReadFrom(byte[] buffer, int offset) {
            int xCount = 0, oCount = 0;
            for (int i = 0; i < CellCount; i++) {
                byte value = buffer[offset + i];
                if (value > 2) throw new FormatException("Invalid cell value " + value);
                cells[i] = (Mark)value;
                if (value == 1) xCount++; else if (value == 2) oCount++;
            }
            byte turn = buffer[offset + 81];
            if (turn != 1 && turn != 2) throw new FormatException("Invalid turn " + turn);
            Turn = (Mark)turn;
            ActiveBoard = buffer[offset + 82] - 1;
            if (ActiveBoard < AnyBoard || ActiveBoard >= BoardCount) throw new FormatException("Invalid active board");
            LastMove = buffer[offset + 83] - 1;
            if (LastMove < -1 || LastMove >= CellCount) throw new FormatException("Invalid last move");
            MoveCount = xCount + oCount;

            Result = BoardResult.Open;
            WinningLine = null;
            for (int b = 0; b < BoardCount; b++) boards[b] = EvaluateSmallBoard(b);
            UpdateResult();
        }
    }
}
