using System.Collections.Generic;
using NUnit.Framework;
using static UTTT.Core.Tests.UltimateBoardTests;

namespace UTTT.Core.Tests {

    public class UltimateBotTests {

        [Test]
        public void TakesTheGameWinningMove() {
            var board = Position(Mark.X, active: 2,
                B(0, "XXX......"), B(1, "XXX......"), B(2, "XX.OO...."));
            Assert.AreEqual(UltimateBoard.ToIndex(2, 2), new UltimateBot(1).ChooseMove(board));
        }

        [Test]
        public void BlocksASmallBoardThreat() {
            var board = Position(Mark.X, active: 4, B(4, "OO..X...."));
            Assert.AreEqual(UltimateBoard.ToIndex(4, 2), new UltimateBot(1).ChooseMove(board));
        }

        [Test]
        public void AvoidsSendingOpponentToTheirGameWinningBoard() {
            // O owns boards 0 and 1 and threatens board 2 (cells 0,1). X is in board 4 and must not play cell 2.
            var board = Position(Mark.X, active: 4,
                B(0, "OOO......"), B(1, "OOO......"), B(2, "OO.XX...."), B(4, "........."));
            int move = new UltimateBot(1).ChooseMove(board);
            Assert.AreNotEqual(UltimateBoard.ToIndex(4, 2), move);
        }

        [Test]
        public void AlwaysReturnsALegalMove_AndBeatsRandomPlayMostOfTheTime() {
            var rng = new System.Random(99);
            var moves = new List<int>();
            int botWins = 0, games = 60;
            for (int g = 0; g < games; g++) {
                var bot = new UltimateBot(g);
                Mark botMark = g % 2 == 0 ? Mark.X : Mark.O;
                var board = new UltimateBoard();
                while (!board.IsOver) {
                    int move;
                    if (board.Turn == botMark) {
                        move = bot.ChooseMove(board);
                    } else {
                        board.GetLegalMoves(moves);
                        move = moves[rng.Next(moves.Count)];
                    }
                    Assert.AreEqual(MoveError.None, board.TryPlay(board.Turn, move));
                }
                if (board.Result == botMark.ToWin()) botWins++;
            }
            Assert.Greater(botWins, games * 3 / 4, $"Bot won {botWins}/{games}");
        }
    }
}
