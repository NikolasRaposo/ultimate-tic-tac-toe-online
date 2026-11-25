using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace UTTT.Core.Tests {

    public class UltimateBoardTests {

        private static int I(int board, int cell) => UltimateBoard.ToIndex(board, cell);

        [Test]
        public void FirstMove_CanGoAnywhere_AndSendsOpponentToMatchingBoard() {
            var board = new UltimateBoard();
            Assert.AreEqual(UltimateBoard.AnyBoard, board.ActiveBoard);
            Assert.AreEqual(MoveError.None, board.TryPlay(Mark.X, I(4, 2)));
            Assert.AreEqual(2, board.ActiveBoard);
            Assert.AreEqual(Mark.O, board.Turn);
        }

        [Test]
        public void Move_OutsideActiveBoard_IsRejected_AndLeavesStateUntouched() {
            var board = new UltimateBoard();
            board.TryPlay(Mark.X, I(4, 2));
            Assert.AreEqual(MoveError.WrongBoard, board.TryPlay(Mark.O, I(5, 0)));
            Assert.AreEqual(Mark.None, board.GetCell(5, 0));
            Assert.AreEqual(Mark.O, board.Turn);
            Assert.AreEqual(1, board.MoveCount);
        }

        [Test]
        public void Move_OutOfTurn_IsRejected() {
            Assert.AreEqual(MoveError.NotYourTurn, new UltimateBoard().TryPlay(Mark.O, I(0, 0)));
        }

        [Test]
        public void Move_OnOccupiedCell_IsRejected() {
            var board = new UltimateBoard();
            board.TryPlay(Mark.X, I(0, 0)); // O is sent to board 0
            Assert.AreEqual(MoveError.CellOccupied, board.TryPlay(Mark.O, I(0, 0)));
        }

        [TestCase(-1)]
        [TestCase(81)]
        public void Move_OutOfRange_IsRejected(int index) {
            Assert.AreEqual(MoveError.OutOfRange, new UltimateBoard().TryPlay(Mark.X, index));
        }

        [Test]
        public void CompletingALine_WinsTheSmallBoard() {
            var board = Position(Mark.X, active: 0, B(0, "XX.OO...."));
            Assert.AreEqual(MoveError.None, board.TryPlay(Mark.X, I(0, 2)));
            Assert.AreEqual(BoardResult.XWon, board.GetBoard(0));
            Assert.AreEqual(BoardResult.Open, board.Result);
            Assert.AreEqual(2, board.ActiveBoard);
        }

        [Test]
        public void FillingASmallBoardWithoutALine_IsADrawnBoard() {
            var board = Position(Mark.X, active: 0, B(0, "XOXXOOOX."));
            Assert.AreEqual(MoveError.None, board.TryPlay(Mark.X, I(0, 8)));
            Assert.AreEqual(BoardResult.Draw, board.GetBoard(0));
        }

        [Test]
        public void BeingSentToAClosedBoard_AllowsAnyOpenBoard() {
            // Board 3 is already won by O. X plays cell 3, so O would be sent there.
            var board = Position(Mark.X, active: 0, B(3, "OOO......"));
            Assert.AreEqual(MoveError.None, board.TryPlay(Mark.X, I(0, 3)));
            Assert.AreEqual(UltimateBoard.AnyBoard, board.ActiveBoard);
            Assert.AreEqual(MoveError.BoardClosed, board.TryPlay(Mark.O, I(3, 5)));
            Assert.AreEqual(MoveError.None, board.TryPlay(Mark.O, I(7, 7)));
        }

        [Test]
        public void WinningTheSmallBoardYouAreSentTo_CanFreeTheOpponent() {
            // X wins board 4 by playing its own cell 4: O is sent to board 4, which just closed.
            var board = Position(Mark.X, active: 4, B(4, "X.......X"));
            Assert.AreEqual(MoveError.None, board.TryPlay(Mark.X, I(4, 4)));
            Assert.AreEqual(BoardResult.XWon, board.GetBoard(4));
            Assert.AreEqual(UltimateBoard.AnyBoard, board.ActiveBoard);
        }

        [Test]
        public void ThreeSmallBoardsInALine_WinTheGame() {
            var board = Position(Mark.O, active: 2,
                B(0, "OOO......"), B(1, "OO.XX...."), B(4, "XXX......"));
            Assert.AreEqual(MoveError.WrongBoard, board.TryPlay(Mark.O, I(1, 2)));
            board = Position(Mark.O, active: 1,
                B(0, "OOO......"), B(1, "OO.XX...."), B(2, "OOO......"), B(4, "XXX......"));
            Assert.AreEqual(MoveError.None, board.TryPlay(Mark.O, I(1, 2)));
            Assert.AreEqual(BoardResult.OWon, board.Result);
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, board.WinningLine);
            Assert.AreEqual(MoveError.GameOver, board.TryPlay(board.Turn, I(5, 5)));
            var moves = new List<int>();
            board.GetLegalMoves(moves);
            Assert.IsEmpty(moves);
        }

        [Test]
        public void AllBoardsClosedWithoutAMacroLine_IsADraw() {
            // Macro board X O X / X O O / O X . with the last board one move from drawing.
            var board = Position(Mark.X, active: 8,
                B(0, "XXX......"), B(1, "OOO......"), B(2, "XXX......"),
                B(3, "XXX......"), B(4, "OOO......"), B(5, "OOO......"),
                B(6, "OOO......"), B(7, "XXX......"), B(8, "XOXXOOOX."));
            Assert.AreEqual(MoveError.None, board.TryPlay(Mark.X, I(8, 8)));
            Assert.AreEqual(BoardResult.Draw, board.Result);
            Assert.IsNull(board.WinningLine);
        }

        [Test]
        public void Serialization_RoundTrip_RecomputesDerivedState() {
            var original = Position(Mark.O, active: UltimateBoard.AnyBoard,
                B(0, "XXX......"), B(4, "OO.......") );
            original.TryPlay(Mark.O, I(4, 2));
            var bytes = new byte[UltimateBoard.SerializedSize];
            original.WriteTo(bytes, 0);

            var copy = new UltimateBoard();
            copy.ReadFrom(bytes, 0);
            Assert.AreEqual(original.Turn, copy.Turn);
            Assert.AreEqual(original.ActiveBoard, copy.ActiveBoard);
            Assert.AreEqual(original.LastMove, copy.LastMove);
            Assert.AreEqual(original.MoveCount, copy.MoveCount);
            for (int b = 0; b < 9; b++) Assert.AreEqual(original.GetBoard(b), copy.GetBoard(b));
        }

        [Test]
        public void Serialization_RejectsCorruptData() {
            var bytes = new byte[UltimateBoard.SerializedSize];
            new UltimateBoard().WriteTo(bytes, 0);
            bytes[10] = 7;
            Assert.Throws<FormatException>(() => new UltimateBoard().ReadFrom(bytes, 0));

            new UltimateBoard().WriteTo(bytes, 0);
            bytes[81] = 0; // turn must be X or O
            Assert.Throws<FormatException>(() => new UltimateBoard().ReadFrom(bytes, 0));
        }

        [Test]
        public void RandomGames_OnlyEverOfferLegalMoves_AndAlwaysEnd() {
            var rng = new Random(1234);
            var moves = new List<int>();
            for (int game = 0; game < 500; game++) {
                var board = new UltimateBoard(game % 2 == 0 ? Mark.X : Mark.O);
                while (!board.IsOver) {
                    board.GetLegalMoves(moves);
                    Assert.IsNotEmpty(moves, "Open game with no legal move");
                    Assert.AreEqual(MoveError.None, board.TryPlay(board.Turn, moves[rng.Next(moves.Count)]));
                    Assert.LessOrEqual(board.MoveCount, 81);
                }
            }
        }

        // ---------- helpers ----------

        internal struct SmallBoard {
            public int Index;
            public string Cells;
        }

        /// <summary>One small board as 9 chars, row by row: 'X', 'O' or '.'.</summary>
        internal static SmallBoard B(int index, string cells) => new SmallBoard { Index = index, Cells = cells };

        /// <summary>Builds a position through the public serializer, so tests start mid-game.</summary>
        internal static UltimateBoard Position(Mark turn, int active, params SmallBoard[] boards) {
            var bytes = new byte[UltimateBoard.SerializedSize];
            foreach (SmallBoard sb in boards) {
                Assert.AreEqual(9, sb.Cells.Length);
                for (int c = 0; c < 9; c++) {
                    char ch = sb.Cells[c];
                    bytes[I(sb.Index, c)] = (byte)(ch == 'X' ? Mark.X : ch == 'O' ? Mark.O : Mark.None);
                }
            }
            bytes[81] = (byte)turn;
            bytes[82] = (byte)(active + 1);
            bytes[83] = 0;
            var board = new UltimateBoard();
            board.ReadFrom(bytes, 0);
            return board;
        }
    }
}
