# PlayHub play-test

Simulated players (up to 7) that use PlayHub the way people do, all at the same time:

- **Accounts:** sign up and sign in with a @username and password.
- **Friends:** find each other by @username, send, accept, decline and remove friend requests.
- **Chat:** private messages, a party with its chat, invites to rooms, room chat, and talking to bots by name and when alone with one.
- **Every game:**
  - **Bingo:** a password room, a party invite, bots, a theme, marking and claiming, a player leaving mid-game, the podium, and leadership passing on.
  - **Tic Tac Toe:** 3×3 and 4×4 between players, including a dropped connection mid-match, and against Easy, Medium and Hard bots.
  - **Backgammon:** full games between players and against a bot, with doubling, undo and a coach hint.
  - **20 Questions and Story Duel**, with several players.
- **History:** the games log, stats and leaderboards.

Each step is a pass/fail check. A Markdown report lists every check, the failures, and how long chat messages take to reach the other players.

It isn't part of the server build or the Docker image.

## Run it locally

Start PlayHub as usual (backend on 5080, `npx vite` on 5317), then:

```
cd tools/playtest
dotnet run -- --url http://localhost:5317 --players 7 --cycles 1 --ai-calls 60
```

- `--minutes 180` repeats the whole scenario for 3 hours instead of `--cycles`.
- Locally the AI is your Ollama, so `--ai-calls` can be generous.

## Run it against production

1. **Deploy first:** the live site must have the username + password sign-in (`Auth__PasswordLogin` is on by default).
2. **Run one cycle:**
   ```
   dotnet run -- --url https://playhub-tf.up.railway.app --players 7 --cycles 1 --ai-calls 10 --cleanup
   ```
   It asks before touching a non-local site; `--yes` skips the question.

**Cost control:** `--ai-calls` (default 10) caps every Claude call the run causes:

| What | Calls |
|---|---|
| A bot answering a chat message | 1 |
| Bots' own comments during a game (a won round, a hit) | counted as they happen; a bot game first reserves an estimate (Bingo 4, Tic Tac Toe 3, Backgammon 10) and is skipped if it doesn't fit |
| A 20 Questions question or guess | 1 each |
| A Story Duel game | 6 |
| A Backgammon coach hint | 1 |
| A custom Bingo theme | 1 |

What doesn't fit is skipped and marked "skipped" in the report, which also shows how many calls were used. Bingo still runs without bots.

| `--ai-calls` | What runs | Approximate cost with Claude Haiku 5.5 |
|---|---|---|
| `0` | Everything without AI: friends, chats, party, Bingo without bots, Tic Tac Toe and Backgammon between players | $0 |
| `10` (default) | Plus Bingo and Tic Tac Toe with bots, and talking to bots | under 1 cent |
| `40` | Plus Backgammon against a bot, Story Duel and 20 Questions | about 1–2 cents |

Each call is a short prompt to Claude Haiku 5.5 ($0.10 / $0.50 per million input / output tokens). On top of that, the server's own daily and monthly caps (`Ai__DailyBudgetUsd`, `Ai__MonthlyBudgetUsd`) stop all AI use when reached. For a test run you can lower the daily cap in Railway first, for example to `0.05`.

**Test accounts:**
- **Names and passwords:** the accounts are `@pt_ana` … `@pt_gil`, shown as "Ana (test)" and so on. Passwords are generated once and kept in `playtest-accounts.<host>.json` in this folder. That file is ignored by git; keep it private.
- **On the live site:** their games appear on the live leaderboards and games log.
- **Cleaning up:** `--cleanup` deletes the accounts at the end. Their games stay, anonymized, so other players' results remain correct.
- **Another set:** use `--prefix` to pick a different username prefix.

## Options

Run `dotnet run -- --help`.
