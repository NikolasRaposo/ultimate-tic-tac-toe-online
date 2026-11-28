# Ultimate Tic-Tac-Toe Online

**[▶ Play in your browser](https://nikolasraposo-portfolio.vercel.app/projetos/tic-tac-toe-multiplayer/#play)**

Online multiplayer **Ultimate Tic-Tac-Toe** that runs in the browser: create a room, send the
6-character code (or the invite link) to a friend, and play. Playing alone? There is a local bot.

![Two browser tabs playing one match](Docs/two-tabs.gif)

**Started from Code Monkey's course; my changes:** the first commit in this repository
(`First Commit`) is the classic 3x3 game from Code Monkey's *Multiplayer Tic-Tac-Toe* course
(Netcode for GameObjects, host/client buttons, lobby sample). Everything after it is mine:

- **New rules: Ultimate Tic-Tac-Toe** (a 3x3 grid of 3x3 boards, where your move picks the board your
  opponent plays next), written as a plain C# library with no Unity dependency.
- **Host-authoritative validation.** Clients only send *"I want cell 40"*. The host maps every
  connection to a seat through connection approval (by Authentication player id) and runs the rules.
  The course version trusted the mark the client sent, so any client could play for the other side.
- **Unity Relay over secure WebSockets** so the game runs as a WebGL build. The Relay join code
  is the room code, and `?room=CODE` links join directly.
- **Reconnect within 30 s.** If a guest drops (network blip, sleeping laptop, page reload) the host
  pauses the game and holds the seat with a visible countdown; the guest retries automatically and
  gets the full state back. After 30 s the game is forfeited and the seat opens.
- **Rematch and session score.** Both players must accept; the starting side alternates;
  wins, losses and draws are kept for the session.
- **Local bot** for visitors who are alone, running the same session code as the host.
- **29 EditMode tests** for rules, session (seats, reconnect, forfeit, rematch), snapshot
  serialization and the bot.
- **New UI** in UI Toolkit, built in code, readable on a phone.
- Upgraded from Unity 6000.0.42f1 to **6000.3.9f1**, NGO 2.2 to 2.14, Multiplayer Services 1.1 to 2.5.
  The course's lobby browser and per-mark `NetworkObject` spawning were removed.

## Architecture

```
            ┌──────────────── UTTT.Core (pure C#, unit tested) ────────────────┐
            │ UltimateBoard   rules, legal moves, 85-byte serialization        │
            │ MatchSession    seats, phases, reconnect window, rematch, score   │
            │ MatchSnapshot   everything a client draws, ~100 bytes             │
            │ UltimateBot     heuristic opponent                                │
            └───────────────────────────────────────────────────────────────────┘
                     ▲                                   ▲
   LocalBotMatch ────┘                                   └──── OnlineMatch (NGO named messages)
   (bot = second seat)                                         host: MatchSession is the truth
                                                               guest: sends intents, draws snapshots
                     ▲                                   ▲
                     └────────── GameApp (UI Toolkit) ───┘
```

**Why snapshots instead of NetworkVariables?** The whole match is about 100 bytes. Sending the full
state after each change (reliable, sequenced) means a reconnecting player is one message away from
the exact board, there is no per-cell `NetworkObject`, and the client cannot drift. The host still
validates every request; a rejected move just resends the truth to that client.

**Seats and identity.** Each browser tab signs in anonymously with its own Authentication profile,
kept in `sessionStorage`: two tabs are two players, and a reload keeps the same player id, which is
how a reloaded tab gets its seat back.

| Message | Direction | Payload |
|---|---|---|
| `uttt.move` | guest → host | cell index 0–80 |
| `uttt.rematch` | guest → host | — |
| `uttt.leaving` | guest → host | — (deliberate leave, no 30 s wait) |
| `uttt.snapshot` | host → guest | `MatchSnapshot` bytes |
| `uttt.closing` | host → guest | — (host left) |

### Verified in the WebGL build

Two players in one browser (`Tools/side-by-side.html`, one iframe per player) over Unity Relay:

| Check | Result |
|---|---|
| Create a room, join by code | Works; moves show on both sides within a frame or two |
| Move validation | Only the highlighted board accepts clicks; the host rejects anything else |
| Guest reloads the page mid-game | Rejoins the same seat automatically with the full board |
| Guest gone longer | Host pauses with a countdown; rejoining by code within 30 s resumes the game |
| Third player with the code | Refused: "This room already has two players." |
| Game over and rematch | Both must accept; score kept (1-0), the other side starts |
| Play vs Bot | Works offline, no services needed |

### Limits (on purpose, for a demo)

- The host is a player's browser (Relay, no dedicated server). **If the host leaves, the room ends.**
  Host migration is out of scope.
- Two seats per room; a third player is refused at connection approval. The Relay allocation
  keeps one spare slot so a returning guest can connect before Relay drops its old connection.

## Run it

- Unity **6000.3.9f1**, with the Web Build Support module.
- Open `Assets/_Project/Main.unity` and press Play. *Play vs Bot* works offline.
- Online play needs the project linked to a Unity Cloud project with **Relay** enabled
  (Edit > Project Settings > Services).
- Two players in the Editor: Window > Multiplayer > Multiplayer Play Mode, or build WebGL and
  open two tabs.
- Tests: Window > General > Test Runner > EditMode.
- Build: menu **UTTT > Build WebGL** (output in `Builds/WebGL`, Brotli with decompression fallback).

## Credits

- Base project, art and sounds: [Code Monkey](https://unitycodemonkey.com/), *Multiplayer Tic-Tac-Toe* course.
- Remix, rules, networking, UI and tests: Nikolas Raposo.

MIT License (see `LICENSE`).
