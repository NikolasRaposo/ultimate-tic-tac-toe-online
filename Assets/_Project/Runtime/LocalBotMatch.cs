using UTTT.Core;

namespace UTTT {

    /// <summary>
    /// Offline game against <see cref="UltimateBot"/>. It runs the very same <see cref="MatchSession"/>
    /// the online host runs: the bot is just a second seat that answers instantly (after a short
    /// "thinking" delay so the move is readable).
    /// </summary>
    public sealed class LocalBotMatch : MatchController {

        private const string HumanId = "local-human";
        private const string BotId = "local-bot";
        private const double BotDelay = 0.55;

        private readonly MatchSession session = new MatchSession();
        private readonly UltimateBot bot;
        private double botMoveAt = -1;
        private double now;

        public override UltimateBoard Board => session.Board;
        public override string OpponentLabel => "Bot";

        public LocalBotMatch(int seed) {
            bot = new UltimateBot(seed);
            LocalSeat = 0;
            session.Changed += OnChanged;
            session.Join(HumanId, out _);
            session.Join(BotId, out _);
        }

        private void OnChanged() {
            Snapshot = session.ToSnapshot(now);
            if (Snapshot.Phase == MatchPhase.Playing && session.Board.Turn != LocalMark && botMoveAt < 0) {
                botMoveAt = now + BotDelay;
            }
            RaiseUpdated();
        }

        public override void Tick(double time) {
            now = time;
            if (botMoveAt >= 0 && now >= botMoveAt) {
                botMoveAt = -1;
                if (session.Phase == MatchPhase.Playing && session.Board.Turn != LocalMark) {
                    session.RequestMove(1, bot.ChooseMove(session.Board));
                }
            }
        }

        public override void PlayCell(int index) {
            session.RequestMove(LocalSeat, index);
        }

        public override void RequestRematch() {
            // The bot always accepts.
            session.RequestRematch(1);
            session.RequestRematch(LocalSeat);
        }

        public override void Leave() {
            RaiseEnded(null);
        }
    }
}
