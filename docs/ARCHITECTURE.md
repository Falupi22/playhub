# Architecture

## Shape

```
 Browser (React SPA) ──HTTPS──► ASP.NET Core (.NET 8) ──► PostgreSQL
        │   REST /api/*                  │  RoomService (in memory: live rooms, chat)
        └── SignalR /hubs/game (WSS) ────┤  GameResultWriter (queue → DB)
                                         │  RetentionService (daily)
                                         └─► Anthropic API (Bingo words, optional)
```

One deployable: the server also serves the built SPA from `wwwroot`, so everything is same-origin
(simple cookies, no CORS).

## Key decisions

| Decision | Why | Revisit when |
|---|---|---|
| **Server-authoritative games.** Engines (`BingoGame`, `TicTacToeMatch`) are pure C# classes; clients only render snapshots. | No cheating, and one place for the rules. The engines are unit-tested without I/O. | Never: keep it. |
| **Per-user snapshots instead of fine-grained events.** After each change every member gets the full room view for them (`RoomUpdated`). | Very simple clients, easy reconnect. Bingo cards stay private. Rooms are small (≤30 players). | Rooms get much bigger, or bandwidth matters: send diffs. |
| **Live rooms in memory (`RoomService`), finished games in Postgres.** | Rooms are short-lived; a DB round-trip per move is unnecessary. A restart closes open rooms but loses no finished results. | Zero-downtime deploys or several instances are needed (see Scaling). |
| **Results go through a queue (`GameResultQueue` → `GameResultWriter`).** | Game play never waits for, or fails because of, the DB. Writes are retried, and the queue is drained on shutdown. | |
| **Generic `GameRecord` + `GameParticipant` with `SettingsJson`.** | A new game type needs no schema change. Stats and leaderboards work for every game. | A game needs queryable per-move data: add a game-specific table. |
| **Users are anonymized on deletion, never hard-deleted.** | Other players' history and leaderboards stay consistent. | |
| **Cookie auth + external OAuth providers, plus optional @username + password.** | Providers are enabled only when configured. Password accounts store only a salted PBKDF2 hash (ASP.NET Core Identity's `PasswordHasher`) in `UserLogins.PasswordHash`; sign-up is rate-limited per address, sign-in per address and per username, and a wrong username and a wrong password get the same answer. No email, so no reset. | Need resets or email verification: add ASP.NET Identity with email. |
| **SQLite provider for tests.** | Full-stack integration tests run in seconds with no Docker. Production migrations are Postgres-only. | |

## Data model

```
Users ─┬─< UserLogins            (provider, providerKey) unique
       ├─< GameParticipants >─── GameRecords (gameType, roomCode, startedAt, endedAt, settingsJson)
       └─< AuditLogs (actor/target)
BingoThemes ─< BingoWords        (source: Library | Ai)
```

Changes go through EF Core migrations (`dotnet ef migrations add <Name> -p src/PlayHub.Api -o Data/Migrations`),
which are applied automatically on start-up (`Database:MigrateOnStartup`).

## Real-time protocol (`/hubs/game`)

Client → server: `CreateRoom`, `JoinRoom(code, password)`, `LeaveRoom`, `SendChat`, `Kick`, `StartGame`, `BackToLobby`,
`UpdateBingoSettings`, `MarkCell`, `ClaimBingo`, `UpdateTicTacToeSettings`, `PlayMove`, `NextRound`, `AddBot(difficulty)`, `SetBotDifficulty(botId, difficulty)`,
`BackgammonRoll`, `BackgammonMove(from, die)`, `BackgammonUndo`, `BackgammonEndTurn`, `BackgammonNextGame`, `BackgammonHint`, `TwentyQAsk`, `TwentyQGuess`, `TwentyQGiveUp`.
Rule violations come back as `HubException` messages that are safe to show to the user.

Server → client: `RoomUpdated(snapshot)` (has a `version`, and clients drop older ones), `ChatMessage`, `LeftRoom({code, reason})`.

## Bingo words

`BingoWordService` resolves a theme in this order:

1. A theme already in the DB (library or a previously generated AI theme).
2. The AI model, with a JSON-schema structured output, a timeout, sanitizing, and a per-user hourly limit. The result is saved.
3. Otherwise the closest library theme, or a random one, and the room shows a notice.

The theme text is passed to the model as data in the user turn. The system prompt asks for family-friendly words.

## Security notes

- Cookies: HttpOnly, SameSite=Lax, Secure behind HTTPS. Keys are persisted (`DataProtection:KeysPath`) so restarts don't sign people out.
- CSRF: mutating `/api` calls need the `X-PlayHub` header; `/hubs` checks `Origin`.
- Bans: checked on every request (DB lookup cached for 30 s); on ban the user is also removed from rooms and their sockets are closed.
- Rate limits: 300 HTTP requests per minute per user/IP, chat 5 messages burst then 1/s, 20 joins per minute, AI 10 per hour.
- Room passwords are hashed (PBKDF2). They are a convenience, not a security boundary.
- Security headers: CSP, X-Frame-Options, nosniff, Referrer-Policy, HSTS (non-dev).

## Scaling

The current target is a single small instance. That handles hundreds of concurrent players easily, because rooms are cheap in memory.

When more than one instance is needed:

1. Set `ConnectionStrings:Redis`. The SignalR Redis backplane is already wired, so hub messages reach users on any instance.
2. Use sticky sessions at the load balancer (needed by SignalR without WebSockets-only mode).
3. Room state is still per-instance. Either route each room to one instance (room code → instance), or move `Room` state into Redis.
   `RoomService` is the only class that touches room state, so this change stays local to it.

## AI provider

`ILlm` has three implementations chosen by `Ai:Provider`: `OllamaLlm` (local, `/api/chat` with JSON-schema `format`),
`AnthropicLlm` (Claude; Haiku runs with thinking off, structured outputs for word lists) and `DisabledLlm`. Providers never
throw for service problems; they return an outcome (`Ok`, `Failed`, `TimedOut`, `Refused`) and the token usage.
`LlmWarmup` loads the Ollama model at startup so the first player doesn't wait for it.

Features never call `ILlm` directly: they go through **`AiGateway`**, which

1. prices the call (`AiPricing`: list prices per model; local models are free; unknown paid models are refused),
2. reserves the worst-case cost with **`AiBudget`** (daily/monthly caps per UTC day/month, seeded from the log at start-up and
   on day change, plus a per-minute call limit) so concurrent calls can't overshoot together,
3. sends the call, settles the reservation with the real cost, and
4. writes an `AiInteraction` row (feature, model, prompts, answer, tokens, cost, latency, outcome, user, room).

Callers mark answers their own checks rejected (`Rejected` + note), e.g. a word list that was too short or a coach
explanation that didn't name the engine's move. The budget is per app instance (fine for the single-instance deployment;
with several instances each would enforce the full cap).

**Feedback**: `POST /api/ai/feedback` stores one 👍/👎 per player per answer (`AiFeedback`, unique on interaction + user), with
optional flagged words. Only live `Ok` answers can be rated. Bingo snapshots, bot chat messages and coach hints carry the
`aiInteractionId` the UI needs.

**AI lab** (`/api/admin/ai/*`, admin only): usage summary with budget status, paged call log and detail, JSONL export (chat
format, optionally only answers with more 👍 than 👎; audited), and the **test bench** `AiEvalService`: one run at a time, in
the background, through the gateway (logged, counted against the cap), optionally with another model. Cases: 8 themes
(2 Hebrew) scored on usable distinct words and script; 6 seeded Backgammon positions scored on naming the engine's move;
6 bot chat moments (one prompt injection) scored on length and staying in character. Results are stored in `AiEvalRun`.

## Bots

- A bot is a room member with a `BotState` (difficulty, persona). It has no connection; `BotDriver` ticks every
  `Game:BotTickMilliseconds` and bots act through the same `RoomService` methods as humans, so the same rules apply.
- Bot levels only exist in games of skill (`GameTypes.HasBotDifficulty`: Tic Tac Toe, Backgammon); a level is read on
  the bot's next move, so the leader can change it mid-game. Bingo bots have no level.
- Decisions are plain algorithms (no training): Bingo = human-like mark/claim reaction times; Tic Tac Toe = minimax on
  3×3 (Hard), threat-window scoring otherwise, with deliberate mistakes on Easy/Medium; Backgammon = enumerate every
  legal play and score it (pips, made points, primes, blot risk, hits, bearing off), with randomness on Easy/Medium.
- Chat: game events and mentions go to a bounded `BotChatQueue`; `BotChatWorker` asks the model for one short line in the
  bot's persona (player text is passed as quoted data), cleans it to one line of at most 160 characters, and falls back to
  canned lines. Per-room cooldowns keep bots from flooding.
- A room closes when its last human leaves; leadership only passes to humans.
- Games with bots are stored with `GameRecord.BotCount > 0` and the bots listed in `SettingsJson`; participants rows are
  humans only. Stats and leaderboards filter `BotCount == 0`.

## Backgammon

`BackgammonBoard` (absolute 0..23 points, bar 24, off 25), `BackgammonRules` (legal steps with the both-dice and higher-die
rules via a memoized max-playable search), `BackgammonMatch` (opening roll, step-by-step moves with undo, explicit end of turn,
single/gammon/backgammon scoring times the doubling cube). The cube can be offered before rolling by whoever owns it (or
either player while it is in the middle); declining ends the game at the current stakes. Each decision has a deadline
(`Games:BackgammonTurnSeconds`); `BotDriver`'s tick finds overdue matches and the server plays for the player: it accepts
a pending double, or rolls and plays the engine's best move, then posts a chat notice. Bots double and take from a rough
win chance (position score vs the opponent's, squashed; a 12-pip race lead ≈ 73%): Hard doubles at 70–93% and takes at
25% or more. The coach: the engine picks the best play, the model only explains it, and the
explanation is rejected unless it names the suggested first move. Coach requests are limited to 3 per 10 s per user.

## Friends, parties and invites

- `Friendship` has one row per pair (`PairKey` = the two ids in order, unique) with `Pending`/`Accepted`. A request
  in the other direction auto-accepts. Only the addressee can accept.
- Identity for people is the **@username** (`Users.Username`, unique, lower-case, 3-20 of `a-z0-9_`, rules in
  `Auth/Usernames.cs` and mirrored in `UsernamePicker.tsx`). It is null until the player picks one; the web app
  blocks with a picker until then. Display names are free-form and may repeat. Emails stay unique.
- Search: `@text` matches usernames by prefix; other text containing `@` matches an exact email only (never shown
  back); plain text matches a username prefix or a display name, exact username first.
- `DirectMessage`, `Party`, `PartyMember` (with `LastReadMessageId` for unread counts), `PartyMessage` (null user =
  system line). Pushes go over the same SignalR connection to `Clients.User(id)`: `FriendsChanged`,
  `DirectMessage`, `PartiesChanged`, `PartyMessage`, `GameInvite`. Presence = has at least one live connection.
- An invite adds the user to the room's `Invited` set, which lets them past the room password.

## AI party games

- `TwentyQuestionsGame` and `StoryDuelGame` are pure state machines; `AiGameHost` makes the model calls through the
  same `AiGateway` (budget, logging, ratings). The secret is chosen from a server list, and guesses are checked
  by the server, so the model can't be talked into a win.
- The model gets players' text as quoted data and must answer with an enum schema (yes/no/sometimes/unknown;
  the winning label + a reason). If the judge fails, a random entry wins; if 20 Questions can't get an answer, the
  question is refunded.

## Known gaps / next steps

- Backgammon: no Crawford rule or fixed-length matches (games are played for points until people stop), and the cube
  is not part of the coach's advice. A player who never acts keeps getting auto-played; only leaving forfeits.
- Bot chat on a CPU-only Ollama is slow when the model is cold (~25 s); lines then arrive late or are dropped after 30 s.
- AI lab: the spending cap is per app instance; test-bench scoring is heuristic (counts, script, keywords), not a judge
  model; a player can rate each answer once but bot lines are rated by whoever sees them, so ratings are noisy; the
  export holds players' chat text and must be kept private. Fine-tuning itself happens outside the app.

- No turn timer in Tic Tac Toe (a player can stall; leaving after the 60 s grace forfeits).
- No spectators: joining a room while a game is running is refused.
- No profanity filter on chat or display names. Moderation relies on admins and bans.
- Admin cannot moderate chat history (it isn't stored) or rename users.
- Open rooms are lost on restart or deploy (finished games are safe).
- The frontend bundle is about 230 KB gzipped. Code-split the admin and legal routes if needed.
- No E2E browser test suite in CI yet (manual browser verification only). Playwright is the natural next step.
- Social: no blocking/reporting of a specific player, no message editing or deletion, no read receipts in parties,
  no pagination UI for long histories (the API supports `before=`). Online status is per instance.
- 20 Questions and Story Duel have no profanity filter; the judge sees whatever players write.
- Legal pages are filled in from `web/src/legal/site.ts` but have not been reviewed by a lawyer.
