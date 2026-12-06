# PlayHub

Real-time multiplayer **Bingo** and **Tic Tac Toe** in the browser, on phones, tablets and desktops.
A rewrite of two old WinForms/TCP projects ([simpleonlinebingo](https://github.com/Falupi22/simpleonlinebingo),
[simpleonlinebingoserver](https://github.com/Falupi22/simpleonlinebingoserver),
[theultimatetictactoe](https://github.com/Falupi22/theultimatetictactoe)) as one modern web app.

> **Status: proof of concept.** It is functional and tested (see *Quality checks*), but it is not production-hardened.
> See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md#known-gaps--next-steps) for the gaps.

## Features

| Area | What you get |
|---|---|
| Sign-in | SSO with Google, Microsoft and/or GitHub (each enabled by config), or a @username and password (salted PBKDF2 hash, rate-limited, no email reset; `Auth__PasswordLogin=false` turns it off). Users are stored in the DB. Dev-only password-less login for local work. |
| Rooms | 6-character room code, optional name, optional password (hashed). Public room list, join by code or invite link. One leader per room; leadership passes on if they leave. Leader can remove players. |
| Bingo | Up to 30 players, starts with 2+. Leader picks **any theme**: words come from the AI model (local Ollama or Claude) or, if unavailable, from a built-in library of 12 themes. 3×3 / 4×4 / 5×5 cards, "line" or "full card", draw speed 2–20 s. Cards are private; marks and BINGO claims are verified by the server. Podium (top 3) + full standings at the end. |
| Tic Tac Toe | 2 players, any board from 3×3 to 20×20 and 3–8 in a row (presets: Classic, the original "Ultimate" 10×10/4, Gomoku 15×15/5). Rounds alternate who starts; running score. Leaving forfeits. |
| Backgammon | 2 players (or you vs a bot). Standard rules: hits, the bar, bearing off, gammons (2 points) and backgammons (3); both-dice and higher-die rules enforced by the server; undo within your turn. Match score across games. **Doubling cube** (offer before rolling; accept doubles the stakes, decline loses the game at the current stakes). **Turn clock**: 60 s per decision (`Games:BackgammonTurnSeconds`, 0 = off); when it runs out the server plays for you (accepts a pending double, or rolls and plays the best move). **AI coach**: the engine finds the best play and the AI model explains it in plain words. |
| Bots | The room leader can add bots to any game; in Tic Tac Toe and Backgammon they have a level (Easy / Medium / Hard) that the leader can change at any time from the bot's badge. Bingo is pure luck, so its bots have no level. "Play vs bot" starts one in a click. Bots are rule-based, not trained: minimax on 3×3 Tic Tac Toe, threat scoring on big boards, a position evaluator for Backgammon, human-like reaction times for Bingo. Each bot has a persona and chats through the AI model (canned lines without it). Games with bots appear in the games log but **never count in stats or leaderboards**. |
| Real time | ASP.NET Core SignalR (WebSockets, falls back automatically). Auto-reconnect keeps your seat for 60 s. |
| AI party games | **20 Questions**: the AI keeps a secret from a built-in list and answers yes/no; players share 20 questions and guesses are checked by the server. **Story Duel**: everyone, the AI included, writes the next line of a story; an AI judge picks the best line each round without seeing names. Playable solo or with up to 8 people. Both need the AI model and pause when it's off or over budget. |
| Friends & parties | Every player picks a unique one-word **@username** after their first sign-in (checked live, "already taken" shown while typing). Find players by @username, display name or exact email; friendship needs the other side to accept. Private chat with unread counts, live. Parties (up to 12 friends) with their own chat that persists between games. Invite friends or a whole party into a room; invitees skip the room password. |
| Chat | Per-room chat, rate limited, kept only in memory. Private and party messages are stored (365 days). |
| Contact | Contact form (honeypot + 3 per hour), stored in the admin Inbox, optional email alert through Resend (set `RESEND_API_KEY` and `CONTACT_TO`, or `Contact__ResendApiKey` and `Contact__NotifyEmail`; Admin → Inbox shows whether alerts are on and can send a test email), plus a link to the maker's portfolio. |
| History & stats | Games log (all / mine), personal stats per game, leaderboards (all time / 30 days / 7 days). |
| Admin | Overview, user search, ban/unban (takes effect immediately), audit log, AI lab, contact Inbox. |
| Privacy | Privacy policy, terms, cookie notice; download-my-data and delete-my-account. |

## Tech stack

- **Frontend:** React 19, TypeScript, Vite 6, Mantine 8, TanStack Query 5, React Router 7, `@microsoft/signalr`.
- **Backend:** .NET 8 (ASP.NET Core minimal APIs + SignalR), EF Core 8.
- **Database:** PostgreSQL 16. SQLite is supported for tests and zero-dependency runs.
- **Optional:** Redis (SignalR backplane, only for more than one server instance), Anthropic API (AI Bingo words).

## Run it locally

Prerequisites: .NET 8 SDK, Node 20+, Docker.

```bash
# 1. Database (Postgres on localhost:5440)
docker compose -f docker-compose.dev.yml up -d

# 2. API on http://localhost:5080 (applies migrations and seeds themes on start)
cd server
dotnet run --project src/PlayHub.Api

# 3. Web app on http://localhost:5317 (proxies /api and /hubs to the API)
cd web
npm install
npm run dev
```

Open http://localhost:5317 and use **Dev sign-in**. Tick "Sign in as admin" to see the admin page.
To play against yourself, open a second browser profile or a private window and sign in with another name.

### Play-test with simulated players

`tools/playtest` signs up to 7 test players who befriend each other, chat, form a party and play every game together and
against bots, then writes a pass/fail report. See [tools/playtest/README.md](tools/playtest/README.md), including how to run it
against production with a cap on AI usage.

### Enable real SSO locally

Create OAuth apps and set the redirect URI to `http://localhost:5317/signin-<provider>`, then:

```bash
cd server/src/PlayHub.Api
dotnet user-secrets init
dotnet user-secrets set "Auth:Google:ClientId" "..."
dotnet user-secrets set "Auth:Google:ClientSecret" "..."
# same for Auth:Microsoft:* and Auth:GitHub:*
dotnet user-secrets set "Auth:AdminEmails:0" "you@example.com"
```

### AI (Bingo themes, bot chat, Backgammon coach)

In development the app uses a local [Ollama](https://ollama.com) at `http://localhost:11434` with `gemma4:e2b`
(`appsettings.Development.json`). Pull the model once with `ollama pull gemma4:e2b`; the server preloads it at startup.
On a CPU-only machine the first answer takes ~25 s, later ones ~3 s (chat) to ~15 s (25 theme words).

To use Claude instead (paid per use; production default, `claude-haiku-5-5`):

```bash
dotnet user-secrets set "Ai:Provider" "Anthropic"
dotnet user-secrets set "Ai:AnthropicApiKey" "<your key>"
```

`Ai:Provider=None` turns AI off. Every AI feature has a fallback: library themes, canned bot lines, template coach hints.
Generated themes are saved and reused, so each new theme costs one API call. Users are limited to 10 new AI themes per hour (`Ai:MaxRequestsPerUserPerHour`).

**Spending limit.** Every call is priced before it is sent (worst case: estimated prompt tokens + the output-token limit)
and refused if it could take today's or this month's spending over `Ai:DailyBudgetUsd` (default $0.50) or
`Ai:MonthlyBudgetUsd` (default $5). Refused calls use the fallback and are logged as `OverBudget`. `Ai:MaxCallsPerMinute`
(default 60) caps bursts. The app refuses to start with a Claude model it has no price for (set `Ai:InputUsdPerMTok` and
`Ai:OutputUsdPerMTok` to use one). As a second safety net, also set a monthly spend limit in the Anthropic Console.

**AI lab (Admin → AI lab).** Every call is logged (prompts, answer, tokens, cost, time, outcome). Players rate AI answers
with 👍/👎 and can flag Bingo words that don't fit. The admin page shows spending against the caps, per-feature stats, the
call log, a **test bench** (20 fixed cases scored automatically, runnable against any priced model to compare), and a
JSONL **export** of well-rated answers in chat format for fine-tuning.

## Deploy (single host)

```bash
cp .env.example .env        # fill in Postgres password, OAuth apps, admin email, optional AI key
docker compose up -d --build
```

This runs the app (port 8080), Postgres, and a nightly backup job. Put a TLS reverse proxy in front of it (for example Caddy or nginx), or use a PaaS that terminates TLS.
Register the OAuth redirect URIs as `https://<your-domain>/signin-google`, `/signin-microsoft` and `/signin-github`.
For **Railway**, see the Railway section of [docs/OPERATIONS.md](docs/OPERATIONS.md) (`railway.json` is included).
Recovery, backups and retention are described in [docs/OPERATIONS.md](docs/OPERATIONS.md).

The legal pages (Privacy, Terms, Cookies, Accessibility) take the operator, contact email, country and minimum age from `web/src/legal/site.ts`. Update them there, and have the pages reviewed by a lawyer before the site serves a real audience.

## Quality checks

```bash
cd server && dotnet test        # 87 tests: game engines, AI games, social, AI budget, full SignalR/HTTP integration
cd web && npm test              # 21 Vitest tests: client state, game panels, contact form, page smoke tests
cd web && npm run build         # strict TypeScript + production build
```

## Project layout

```
server/
  src/PlayHub.Api/
    Auth/          SSO, username + password, cookie auth, ban checks, CSRF/origin guard
    Data/          EF Core model, migrations, seeding
    Endpoints/     REST: profile, stats, games log, leaderboard, admin
    Games/Bingo/   Bingo engine, theme words (DB → AI → library)
    Games/TicTacToe/
    Rooms/         RoomService (live state), GameHub (SignalR), result writer
    Ops/           Retention job
  tests/PlayHub.Tests/
web/src/
  api/           typed REST client + TanStack Query hooks
  realtime/      SignalR client (single connection, snapshot store)
  games/         Bingo & Tic Tac Toe UI
  pages/, legal/, components/
ops/backup/      backup loop + restore script
docs/            architecture, operations
```
