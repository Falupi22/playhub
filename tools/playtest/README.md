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
   dotnet run -- --url https://playhub-tf.up.railway.app --players 7 --cycles 1 --ai-calls 20 --cleanup
   ```
   It asks before touching a non-local site; `--yes` skips the question.

**Cost control:** `--ai-calls` caps every action that makes the server call Claude:
- a bot chat reply, 1 call;
- a 20 Questions question or guess, 1 call each;
- a Story Duel game, 6 calls;
- a coach hint, 1 call;
- a custom Bingo theme, 1 call.

One full cycle needs about 17. With Claude Haiku 5.5 ($0.10 / $0.50 per million input / output tokens) each call costs a small fraction of a cent, so 20 calls cost about 1–2 cents. When the limit is reached, the AI steps are skipped and marked "skipped" in the report. The server's own daily and monthly caps (`Ai__DailyBudgetUsd`, `Ai__MonthlyBudgetUsd`) still apply on top.

**Test accounts:**
- **Names and passwords:** the accounts are `@pt_ana` … `@pt_gil`, shown as "Ana (test)" and so on. Passwords are generated once and kept in `playtest-accounts.<host>.json` in this folder. That file is ignored by git; keep it private.
- **On the live site:** their games appear on the live leaderboards and games log.
- **Cleaning up:** `--cleanup` deletes the accounts at the end. Their games stay, anonymized, so other players' results remain correct.
- **Another set:** use `--prefix` to pick a different username prefix.

## Options

Run `dotnet run -- --help`.
