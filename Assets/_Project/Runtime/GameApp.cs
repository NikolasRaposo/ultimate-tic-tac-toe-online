using System;
using UnityEngine;
using UnityEngine.UIElements;
using UTTT.Core;

namespace UTTT {

    /// <summary>
    /// Entry point and the whole UI (UI Toolkit, built in code). Owns the current
    /// <see cref="MatchController"/>, a bot game or an online game, and redraws from it.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed class GameApp : MonoBehaviour {

        [SerializeField] private StyleSheet styleSheet;
        [SerializeField] private Texture2D crossTexture;
        [SerializeField] private Texture2D circleTexture;
        [SerializeField] private AudioClip placeSfx;
        [SerializeField] private AudioClip winSfx;
        [SerializeField] private AudioClip loseSfx;

        private AudioSource audioSource;
        private MatchController match;
        private bool busy;

        // Menu
        private VisualElement menuScreen;
        private Button botButton, hostButton, joinButton;
        private TextField codeField;
        private Label menuStatus;

        // Game
        private VisualElement gameScreen;
        private VisualElement xChip, oChip;
        private Label xScore, oScore, drawScore;
        private VisualElement roomChip;
        private Label roomCode;
        private Button copyButton;
        private Label turnLabel, noteLabel;
        private VisualElement boardHost, macro;
        private readonly VisualElement[] smallBoards = new VisualElement[9];
        private readonly VisualElement[] smallWinners = new VisualElement[9];
        private readonly VisualElement[] smallInners = new VisualElement[9];
        private readonly VisualElement[] cells = new VisualElement[81];

        // Game over
        private VisualElement overlay;
        private Label resultLabel, resultDetail;
        private Button rematchButton;

        private int lastDrawnMove = -2;
        private MatchPhase lastPhase;

        private void Awake() {
            Application.targetFrameRate = 60;
            Application.runInBackground = true;
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
        }

        private void OnEnable() {
            BuildUi(GetComponent<UIDocument>().rootVisualElement);
            ShowMenu(null);
            // A reload during an online game, or an invite link, goes straight back to the room.
            string room = OnlineMatch.RecentRoom() ?? BrowserBridge.RoomFromUrl();
            if (!string.IsNullOrEmpty(room)) {
                codeField.value = room;
                Join(room);
            }
        }

        private void OnDisable() {
            match?.Dispose();
            match = null;
        }

        private void Update() {
            match?.Tick(Time.realtimeSinceStartupAsDouble);
        }

        // ---------- Mode switching ----------

        private void StartBotGame() {
            SetMatch(new LocalBotMatch(Environment.TickCount));
        }

        private async void Host() {
            if (busy) return;
            SetBusy(true, "Creating a room...");
            try {
                SetMatch(await OnlineMatch.HostAsync(this));
            } catch (Exception e) {
                Debug.LogException(e);
                SetBusy(false, OnlineServices.Describe(e));
                return;
            }
            SetBusy(false, null);
        }

        private async void Join(string code) {
            if (busy) return;
            code = (code ?? "").Trim().ToUpperInvariant();
            if (code.Length < 6) {
                menuStatus.text = "Room codes have 6 characters.";
                return;
            }
            SetBusy(true, "Joining room " + code + "...");
            try {
                SetMatch(await OnlineMatch.JoinAsync(this, code));
            } catch (Exception e) {
                Debug.LogException(e);
                SetBusy(false, OnlineServices.Describe(e));
                return;
            }
            SetBusy(false, null);
        }

        private void SetMatch(MatchController next) {
            match?.Dispose();
            match = next;
            match.Updated += Redraw;
            match.Ended += OnMatchEnded;
            lastDrawnMove = -2;
            menuScreen.AddToClassList("hidden");
            gameScreen.RemoveFromClassList("hidden");
            Redraw();
        }

        private void OnMatchEnded(string message) {
            if (match != null) {
                match.Updated -= Redraw;
                match.Ended -= OnMatchEnded;
                match = null;
            }
            ShowMenu(message);
        }

        private void ShowMenu(string message) {
            gameScreen.AddToClassList("hidden");
            overlay.AddToClassList("hidden");
            menuScreen.RemoveFromClassList("hidden");
            menuStatus.text = message ?? "";
        }

        private void SetBusy(bool value, string status) {
            busy = value;
            botButton.SetEnabled(!value);
            hostButton.SetEnabled(!value);
            joinButton.SetEnabled(!value);
            if (status != null || !value) menuStatus.text = status ?? "";
        }

        // ---------- Drawing ----------

        private void Redraw() {
            if (match == null) return;
            UltimateBoard board = match.Board;
            MatchSnapshot snap = match.Snapshot;
            Mark me = match.LocalMark;
            bool myTurn = match.IsMyTurn;

            // Score and whose turn it is.
            bool playing = snap.Phase == MatchPhase.Playing;
            xChip.EnableInClassList("turn", playing && board.Turn == Mark.X);
            oChip.EnableInClassList("turn", playing && board.Turn == Mark.O);
            string opponent = match.OpponentLabel;
            xScore.text = $"{(me == Mark.X ? "You" : opponent)}  {snap.XWins}";
            oScore.text = $"{(me == Mark.O ? "You" : opponent)}  {snap.OWins}";
            drawScore.text = snap.Draws > 0 ? $"Draws {snap.Draws}" : "";

            string code = match.RoomCode;
            roomChip.EnableInClassList("hidden", string.IsNullOrEmpty(code));
            roomCode.text = code ?? "";

            turnLabel.text = TurnText(snap, board, me, myTurn);
            noteLabel.text = match.ConnectionNote ?? PausedText(snap, me);
            noteLabel.EnableInClassList("hidden", string.IsNullOrEmpty(noteLabel.text));

            // Boards and cells.
            int[] winningLine = board.WinningLine;
            for (int b = 0; b < 9; b++) {
                BoardResult result = board.GetBoard(b);
                bool closed = result != BoardResult.Open;
                bool playable = myTurn && board.IsBoardPlayable(b);
                bool waitingPlayable = !myTurn && playing && board.IsBoardPlayable(b);
                smallBoards[b].EnableInClassList("playable", playable || waitingPlayable);
                smallBoards[b].EnableInClassList("closed", closed && (winningLine == null || Array.IndexOf(winningLine, b) < 0));
                smallBoards[b].EnableInClassList("winning", winningLine != null && Array.IndexOf(winningLine, b) >= 0);
                // Inline styles: unambiguous, and they don't depend on selector specificity.
                bool winning = winningLine != null && Array.IndexOf(winningLine, b) >= 0;
                VisualElement inner = smallInners[b];
                Color border = winning ? (Color)new Color32(102, 220, 150, 255)
                             : playable ? (Color)new Color32(255, 214, 102, 255)
                             : waitingPlayable ? (Color)new Color32(120, 130, 170, 255)
                             : new Color(0, 0, 0, 0);
                inner.style.borderTopColor = border;
                inner.style.borderBottomColor = border;
                inner.style.borderLeftColor = border;
                inner.style.borderRightColor = border;
                inner.style.backgroundColor = (Color)(playable ? new Color32(44, 48, 72, 255) : new Color32(30, 33, 48, 255));
                inner.style.opacity = closed && !winning ? 0.4f : 1f;
                smallWinners[b].style.backgroundImage = MarkTexture(result.Winner());
                smallWinners[b].style.display = result == BoardResult.XWon || result == BoardResult.OWon ? DisplayStyle.Flex : DisplayStyle.None;

                for (int c = 0; c < 9; c++) {
                    int i = b * 9 + c;
                    Mark mark = board.GetCell(i);
                    VisualElement cell = cells[i];
                    cell.style.backgroundImage = MarkTexture(mark);
                    cell.EnableInClassList("empty", mark == Mark.None);
                    cell.EnableInClassList("mine", playable);
                    cell.EnableInClassList("last", i == board.LastMove);
                    cell.style.backgroundColor = (Color)(i == board.LastMove ? new Color32(96, 84, 40, 255)
                                               : playable && mark == Mark.None ? new Color32(58, 64, 92, 255)
                                               : new Color32(46, 51, 72, 255));
                }
            }

            // Sound on new moves and on game end.
            if (board.LastMove != lastDrawnMove && lastDrawnMove != -2 && board.LastMove >= 0) Play(placeSfx);
            lastDrawnMove = board.LastMove;

            bool over = snap.Phase == MatchPhase.GameOver;
            if (over && lastPhase != MatchPhase.GameOver) Play(snap.LastWinner == me ? winSfx : snap.LastWinner == Mark.None ? placeSfx : loseSfx);
            lastPhase = snap.Phase;

            DrawOverlay(snap, me, over);
        }

        private void DrawOverlay(MatchSnapshot snap, Mark me, bool over) {
            overlay.EnableInClassList("hidden", !over);
            if (!over) return;

            resultLabel.RemoveFromClassList("win");
            resultLabel.RemoveFromClassList("lose");
            resultLabel.RemoveFromClassList("draw");
            if (snap.LastWinner == Mark.None) {
                resultLabel.text = "DRAW";
                resultLabel.AddToClassList("draw");
            } else if (snap.LastWinner == me) {
                resultLabel.text = "YOU WIN!";
                resultLabel.AddToClassList("win");
            } else {
                resultLabel.text = "YOU LOSE";
                resultLabel.AddToClassList("lose");
            }

            string how = snap.EndReason == EndReason.Forfeit ? "Opponent did not come back." :
                         snap.EndReason == EndReason.Draw ? "Every board is closed and nobody has a line." :
                         "Three boards in a line.";
            bool iVoted = match.LocalSeat == 0 ? snap.Rematch0 : snap.Rematch1;
            bool theyVoted = match.LocalSeat == 0 ? snap.Rematch1 : snap.Rematch0;
            if (iVoted) how += "\nWaiting for the other player to accept the rematch...";
            else if (theyVoted) how += "\nYour opponent wants a rematch.";
            resultDetail.text = how;
            rematchButton.SetEnabled(!iVoted);
            rematchButton.text = theyVoted ? "Accept rematch" : "Rematch";
        }

        private string TurnText(MatchSnapshot snap, UltimateBoard board, Mark me, bool myTurn) {
            switch (snap.Phase) {
                case MatchPhase.WaitingForOpponent:
                    return snap.EndReason == EndReason.Forfeit
                        ? "Your opponent left. Share the code to play someone new."
                        : "Waiting for a second player. Share the room code.";
                case MatchPhase.Paused:
                    return "Game paused";
                case MatchPhase.GameOver:
                    return "Game over";
            }
            if (!myTurn) return $"{match.OpponentLabel} is thinking...";
            return board.ActiveBoard == UltimateBoard.AnyBoard
                ? "Your turn: play in any open board"
                : "Your turn: play in the highlighted board";
        }

        private static string PausedText(MatchSnapshot snap, Mark me) {
            if (snap.Phase != MatchPhase.Paused) return null;
            int seconds = Mathf.CeilToInt(snap.ReconnectSecondsLeft);
            return $"Opponent disconnected. Holding their seat for {seconds}s...";
        }

        private StyleBackground MarkTexture(Mark mark) {
            if (mark == Mark.X) return new StyleBackground(crossTexture);
            if (mark == Mark.O) return new StyleBackground(circleTexture);
            return new StyleBackground(StyleKeyword.None);
        }

        private void Play(AudioClip clip) {
            if (clip != null) audioSource.PlayOneShot(clip, 0.6f);
        }

        // ---------- Input ----------

        private void OnCellClicked(int index) {
            if (match == null || !match.IsMyTurn) return;
            // The UI only filters obvious misclicks; the host (or local session) is what validates.
            if (match.Board.Validate(match.LocalMark, index) != MoveError.None) return;
            match.PlayCell(index);
        }

        // ---------- Layout ----------

        private void BuildUi(VisualElement root) {
            root.Clear();
            if (styleSheet != null) root.styleSheets.Add(styleSheet);
            root.AddToClassList("root");

            var header = new VisualElement();
            header.AddToClassList("header");
            header.Add(MakeLabel("Ultimate Tic-Tac-Toe", "title"));
            header.Add(MakeLabel("Online multiplayer in your browser", "subtitle"));
            root.Add(header);

            BuildMenu(root);
            BuildGame(root);
            BuildOverlay(root);
        }

        private void BuildMenu(VisualElement root) {
            menuScreen = new VisualElement();
            menuScreen.AddToClassList("screen");
            var card = new VisualElement();
            card.AddToClassList("menu-card");
            menuScreen.Add(card);

            card.Add(MakeLabel("PLAY ALONE", "section-label"));
            botButton = MakeButton("Play vs Bot", StartBotGame, "btn");
            card.Add(botButton);

            card.Add(MakeLabel("PLAY WITH A FRIEND", "section-label"));
            hostButton = MakeButton("Create online room", Host, "btn", "btn-primary");
            card.Add(hostButton);

            var joinRow = new VisualElement();
            joinRow.AddToClassList("join-row");
            codeField = new TextField { maxLength = 6 };
            codeField.AddToClassList("code-field");
            codeField.textEdition.placeholder = "CODE";
            codeField.RegisterCallback<KeyDownEvent>(e => {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) Join(codeField.value);
            });
            joinRow.Add(codeField);
            joinButton = MakeButton("Join", () => Join(codeField.value), "btn", "join-btn");
            joinRow.Add(joinButton);
            card.Add(joinRow);

            menuStatus = MakeLabel("", "status");
            card.Add(menuStatus);

            card.Add(MakeLabel(
                "How to play: the board is 3x3 small boards. The cell you pick sends your opponent " +
                "to the matching small board. Win a small board with three in a row; win the game " +
                "with three small boards in a row. Sent to a finished board? Play anywhere.",
                "rules"));

            menuScreen.Add(MakeLabel(
                "Remix of Code Monkey's multiplayer course project by Nikolas Raposo: new rules, " +
                "Relay over WebSockets, reconnect, rematch and a bot.",
                "footer"));
            root.Add(menuScreen);
        }

        private void BuildGame(VisualElement root) {
            gameScreen = new VisualElement();
            gameScreen.AddToClassList("screen");

            var top = new VisualElement();
            top.AddToClassList("top-bar");
            var score = new VisualElement();
            score.AddToClassList("score");
            xChip = MakeScoreChip(crossTexture, out xScore);
            oChip = MakeScoreChip(circleTexture, out oScore);
            drawScore = MakeLabel("", "room-label");
            score.Add(xChip);
            score.Add(oChip);
            score.Add(drawScore);
            top.Add(score);

            var right = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            roomChip = new VisualElement();
            roomChip.AddToClassList("room-chip");
            roomChip.Add(MakeLabel("ROOM", "room-label"));
            roomCode = MakeLabel("", "room-code");
            roomChip.Add(roomCode);
            copyButton = MakeButton("Copy link", CopyInvite, "btn", "small-btn");
            roomChip.Add(copyButton);
            right.Add(roomChip);
            right.Add(MakeButton("Leave", () => match?.Leave(), "btn", "small-btn"));
            top.Add(right);
            gameScreen.Add(top);

            turnLabel = MakeLabel("", "turn-label");
            gameScreen.Add(turnLabel);
            noteLabel = MakeLabel("", "note");
            gameScreen.Add(noteLabel);

            boardHost = new VisualElement();
            boardHost.AddToClassList("board-host");
            macro = new VisualElement();
            macro.AddToClassList("macro");
            for (int b = 0; b < 9; b++) {
                var small = new VisualElement();
                small.AddToClassList("small-board");
                var inner = new VisualElement();
                inner.AddToClassList("small-inner");
                small.Add(inner);
                for (int c = 0; c < 9; c++) {
                    int index = b * 9 + c;
                    var cellSlot = new VisualElement();
                    cellSlot.AddToClassList("cell");
                    var cell = new VisualElement();
                    cell.AddToClassList("cell-inner");
                    cell.RegisterCallback<PointerDownEvent>(_ => OnCellClicked(index));
                    cellSlot.Add(cell);
                    inner.Add(cellSlot);
                    cells[index] = cell;
                }
                var winner = new VisualElement { pickingMode = PickingMode.Ignore };
                winner.AddToClassList("small-winner");
                small.Add(winner);
                smallBoards[b] = small;
                smallWinners[b] = winner;
                smallInners[b] = inner;
                macro.Add(small);
            }
            boardHost.Add(macro);
            // Keep the board square and as large as the space allows.
            boardHost.RegisterCallback<GeometryChangedEvent>(_ => {
                float size = Mathf.Floor(Mathf.Min(boardHost.layout.width, boardHost.layout.height));
                if (size > 0) {
                    macro.style.width = size;
                    macro.style.height = size;
                }
            });
            gameScreen.Add(boardHost);
            root.Add(gameScreen);
        }

        private void BuildOverlay(VisualElement root) {
            overlay = new VisualElement();
            overlay.AddToClassList("overlay");
            var card = new VisualElement();
            card.AddToClassList("overlay-card");
            resultLabel = MakeLabel("", "result");
            resultDetail = MakeLabel("", "result-detail");
            rematchButton = MakeButton("Rematch", () => match?.RequestRematch(), "btn", "btn-primary");
            card.Add(resultLabel);
            card.Add(resultDetail);
            card.Add(rematchButton);
            card.Add(MakeButton("Leave", () => match?.Leave(), "btn"));
            overlay.Add(card);
            root.Add(overlay);
        }

        private void CopyInvite() {
            string code = match?.RoomCode;
            if (string.IsNullOrEmpty(code)) return;
            string link = BrowserBridge.InviteLink(code) ?? code;
            copyButton.text = BrowserBridge.Copy(link) ? "Copied!" : "Copy failed";
            copyButton.schedule.Execute(() => copyButton.text = "Copy link").StartingIn(1500);
        }

        private VisualElement MakeScoreChip(Texture2D icon, out Label text) {
            var chip = new VisualElement();
            chip.AddToClassList("score-chip");
            var image = new VisualElement { style = { backgroundImage = new StyleBackground(icon) } };
            image.AddToClassList("score-icon");
            chip.Add(image);
            text = MakeLabel("", "score-text");
            chip.Add(text);
            return chip;
        }

        private static Label MakeLabel(string text, string cssClass) {
            var label = new Label(text);
            label.AddToClassList(cssClass);
            return label;
        }

        private static Button MakeButton(string text, Action onClick, params string[] classes) {
            var button = new Button(onClick) { text = text };
            foreach (string c in classes) button.AddToClassList(c);
            return button;
        }
    }
}
