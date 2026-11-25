using System;
using System.Collections.Generic;

namespace UTTT.Core {

    /// <summary>
    /// Local opponent for visitors who play alone. A one-ply heuristic with a short look at what the
    /// move hands the opponent: strong enough to punish careless sends, weak enough to beat.
    /// </summary>
    public sealed class UltimateBot {

        private readonly Random random;
        private readonly List<int> moves = new List<int>(81);
        private readonly List<int> replies = new List<int>(81);
        private readonly UltimateBoard scratch = new UltimateBoard();

        public UltimateBot(int seed) {
            random = new Random(seed);
        }

        public int ChooseMove(UltimateBoard board) {
            board.GetLegalMoves(moves);
            if (moves.Count == 0) return -1;

            Mark me = board.Turn;
            int best = moves[0];
            float bestScore = float.MinValue;
            // Copy: Score reuses the shared lists.
            int[] candidates = moves.ToArray();
            foreach (int move in candidates) {
                float score = Score(board, move, me) + (float)random.NextDouble() * 2f;
                if (score > bestScore) {
                    bestScore = score;
                    best = move;
                }
            }
            return best;
        }

        private float Score(UltimateBoard board, int move, Mark me) {
            int smallBoard = move / 9;
            int cell = move % 9;
            float score = 0f;

            board.CopyTo(scratch);
            scratch.TryPlay(me, move);

            if (scratch.Result == me.ToWin()) return 10000f;
            if (scratch.Result == BoardResult.Draw) score += 5f;

            if (scratch.GetBoard(smallBoard) == me.ToWin()) {
                score += 120f;
                score += 30f * MacroThreat(scratch, smallBoard, me);
            }
            if (WouldWinSmallBoard(board, smallBoard, cell, me.Opponent())) score += 90f;

            // Positional preference inside the small board.
            if (cell == 4) score += 6f;
            else if (cell % 2 == 0) score += 3f;

            // What does this hand the opponent?
            if (!scratch.IsOver) {
                Mark them = me.Opponent();
                if (scratch.ActiveBoard == UltimateBoard.AnyBoard) score -= 45f;

                scratch.GetLegalMoves(replies);
                bool givesSmallWin = false;
                foreach (int reply in replies) {
                    int rb = reply / 9;
                    if (!WouldWinSmallBoard(scratch, rb, reply % 9, them)) continue;
                    givesSmallWin = true;
                    if (WinsGameWithBoard(scratch, rb, them)) return score - 5000f;
                }
                if (givesSmallWin) score -= 60f;
            }
            return score;
        }

        private static bool WouldWinSmallBoard(UltimateBoard board, int smallBoard, int cell, Mark mark) {
            if (board.GetBoard(smallBoard) != BoardResult.Open) return false;
            if (board.GetCell(smallBoard, cell) != Mark.None) return false;
            foreach (int[] line in UltimateBoard.Lines) {
                if (Array.IndexOf(line, cell) < 0) continue;
                bool win = true;
                foreach (int c in line) {
                    if (c != cell && board.GetCell(smallBoard, c) != mark) { win = false; break; }
                }
                if (win) return true;
            }
            return false;
        }

        private static bool WinsGameWithBoard(UltimateBoard board, int smallBoard, Mark mark) {
            BoardResult win = mark.ToWin();
            foreach (int[] line in UltimateBoard.Lines) {
                if (Array.IndexOf(line, smallBoard) < 0) continue;
                bool ok = true;
                foreach (int b in line) {
                    if (b != smallBoard && board.GetBoard(b) != win) { ok = false; break; }
                }
                if (ok) return true;
            }
            return false;
        }

        /// <summary>Number of macro lines through <paramref name="smallBoard"/> that are still winnable for me.</summary>
        private static int MacroThreat(UltimateBoard board, int smallBoard, Mark me) {
            BoardResult mine = me.ToWin();
            int count = 0;
            foreach (int[] line in UltimateBoard.Lines) {
                if (Array.IndexOf(line, smallBoard) < 0) continue;
                bool open = true;
                int owned = 0;
                foreach (int b in line) {
                    BoardResult r = board.GetBoard(b);
                    if (r == mine) owned++;
                    else if (r != BoardResult.Open) { open = false; break; }
                }
                if (open) count += owned;
            }
            return count;
        }
    }
}
