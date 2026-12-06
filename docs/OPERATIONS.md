# Operations: recovery, backups and retention

Sized for the current plan: one small host, low traffic, a short outage is acceptable.

## Targets

| | Target | How |
|---|---|---|
| **RPO** (max data loss) | 24 h | Nightly `pg_dump`. Only finished games, accounts and audit entries live in the DB. |
| **RTO** (time to restore) | about 1 h | Re-create the host from git + `.env`, restore the latest dump. |
| Live rooms | Not recoverable | Kept in memory by design. Players simply create a new room. |

## What needs backing up

| Item | Where | Backed up by |
|---|---|---|
| Database | `db` volume | `backup` service → `./backups` |
| `.env` (secrets) | host | **You**: store a copy in a password manager. |
| Cookie encryption keys | `keys` volume | Not required. If lost, users just sign in again. |
| Code & config | git | git remote |

## Backups

The `backup` compose service (see `ops/backup/backup-loop.sh`):

- runs a backup on start-up and then daily at `BACKUP_HOUR_UTC` (default 03:00 UTC);
- writes `pg_dump` custom-format archives to `./backups/daily`, and copies Sunday's backup to `./backups/weekly`;
- checks every archive is readable (`pg_restore --list`) before keeping it;
- keeps the newest `BACKUP_KEEP_DAILY` (7) daily and `BACKUP_KEEP_WEEKLY` (4) weekly files, so the oldest backup is about 30 days old.

**Off-site copy (do this before real users arrive).** Backups on the same disk as the database don't survive losing the host.
Sync `./backups` to object storage once a day, for example with `rclone sync ./backups remote:playhub-backups` in a cron job,
or with your provider's volume snapshots. Then delete remote objects older than 30 days so the retention promise in the Privacy Policy holds.

Check backups: `docker compose logs backup` and `ls -lh backups/daily`.

## Restore

```bash
docker compose stop app
./ops/backup/restore.sh backups/daily/playhub-YYYYMMDDTHHMMSSZ.dump
docker compose start app
curl -fsS http://localhost:8080/health/ready
```

**Rehearse a restore** into a throw-away database at least once per quarter (and after schema changes):

```bash
docker run --rm -d --name restore-test -e POSTGRES_PASSWORD=x postgres:16-alpine
docker cp backups/daily/<file>.dump restore-test:/tmp/b.dump
docker exec restore-test sh -c 'sleep 3; createdb -U postgres t && pg_restore -U postgres -d t /tmp/b.dump && psql -U postgres -d t -c "select count(*) from \"GameRecords\""'
docker rm -f restore-test
```

## Disaster recovery: host lost

1. Provision a new host with Docker. Clone the repository.
2. Restore `.env` from the password manager.
3. `docker compose up -d db` and wait until it is healthy.
4. Copy the latest off-site dump into `./backups/` and run `./ops/backup/restore.sh <file>`.
5. `docker compose up -d --build`, then point DNS and the TLS proxy at the new host.
6. Smoke test: `/health/ready`, sign in, create a room.

## Health & monitoring

- `GET /health/live`: the process is up (use for restarts).
- `GET /health/ready`: the database is reachable (use for load-balancer and uptime checks).
- Minimum monitoring: an external uptime check on `/health/ready` with alerting, plus disk-space alerts (backups grow).
- Logs go to stdout (`docker compose logs app`). Configure the Docker log driver to cap size (already set for `app` in docker-compose.yml: 5 × 10 MB). Combined with low traffic, this keeps logs within the 14 days stated in the Privacy Policy.

## Data retention

Enforced by `RetentionService` (daily, configurable in `.env`):

| Data | Kept | Setting |
|---|---|---|
| Game history (games + participants) | 730 days | `Retention__GameHistoryDays` |
| Admin audit log | 365 days | `Retention__AuditLogDays` |
| AI-generated Bingo themes | 180 days after creation | `Retention__AiThemeDays` |
| AI call log, ratings, test-bench runs | 90 days | `Retention__AiLogDays` |
| Accounts | until the user deletes them (anonymized immediately) | (none) |
| Room chat | never stored, in memory only while the room is open (last 100 messages) | (none) |
| Private messages and party chat | 365 days | `Retention__ChatMessageDays` |
| Contact-form messages | 365 days | `Retention__ContactMessageDays` |
| Friendships, parties | until removed, or the account is deleted | (none) |
| Backups | about 30 days (7 daily + 4 weekly) | `BACKUP_KEEP_*` |
| Server logs | 14 days | Docker log rotation (to configure) |

If you change these values, update the Privacy Policy (`web/src/legal/PrivacyPage.tsx`) to match.

## Railway

The repo has a `railway.json` (Dockerfile build, health check on `/health/ready`, one replica).

1. New project, then **Deploy from GitHub repo** (push PlayHub to GitHub first), then **+ New > Database > PostgreSQL**.
2. On the app service, set the variables:
   - `DATABASE_URL` = `${{Postgres.DATABASE_URL}}` (a reference to the database service). The app converts it.
   - `Auth__Google__ClientId`, `Auth__Google__ClientSecret` (and/or Microsoft/GitHub), `Auth__AdminEmails__0`.
   - AI: `Ai__Provider=Anthropic`, `Ai__AnthropicApiKey`, `Ai__Model=claude-haiku-5-5`, `Ai__DailyBudgetUsd`,
     `Ai__MonthlyBudgetUsd`. Ollama is not available on Railway; `Ai__Provider=None` turns AI off.
   - Optional, for contact form emails: `Contact__ResendApiKey` and `Contact__NotifyEmail` (the portfolio's names
     `RESEND_API_KEY`, `CONTACT_TO` and `CONTACT_FROM` work too). Without a verified domain in Resend, the "to" address
     must be the one the Resend account was created with. Check with Admin → Inbox → "Send a test email".
   - Do **not** set `DataProtection__KeysPath`: without it the sign-in keys are stored in Postgres, so deploys
     don't sign everyone out and no volume is needed.
   - `PORT` is set by Railway and the app listens on it.
3. **Settings > Networking > Generate domain** (or add your own), then register the OAuth redirect URIs on that
   domain: `https://<domain>/signin-google` etc. TLS is terminated by Railway; the app trusts its forwarded headers.
4. Keep **one replica**: rooms live in memory. More replicas need Redis (`ConnectionStrings__Redis`) and sticky sessions.
5. The web app's link to the portfolio is built in. To change it, set `VITE_PORTFOLIO_URL` as a build variable.

**Backups on Railway:** the `backup` service from docker compose does not run there. Turn on Railway's Postgres
backups (a paid-plan feature) or run `pg_dump` against `DATABASE_PUBLIC_URL` from a scheduled job or your machine.
Restore works as described above with `pg_restore` against that URL. Test a restore before relying on it.

## Deploying a new version

```bash
git pull
docker compose up -d --build app     # migrations run automatically on start
```

Players in open rooms are disconnected and their rooms are lost (finished games are already saved).
Deploy at a quiet time. A dump is taken by the backup job daily; for risky migrations, take one first:
`docker compose exec backup sh -c 'pg_dump -Fc -f /backups/pre-deploy.dump'`.

## AI spending (Claude)

- Caps: `Ai__DailyBudgetUsd` and `Ai__MonthlyBudgetUsd` (UTC). When reached, AI pauses and the fallbacks take over until
  the next day/month; nothing else breaks. Watch spending in Admin → AI lab.
- The in-app cap only counts this app's calls. Also set a monthly spend limit (and an alert) in the Anthropic Console.
- Restoring an old backup also restores the AI log, so spending already made after that backup is not counted again for
  the rest of the day/month. The Console limit covers that gap.
- Rotate the API key in the Console if it leaks; it is only read from the environment (`Ai__AnthropicApiKey`).

## AI model (Ollama)

The AI features are optional; when the model is down, the app keeps working with fallbacks (library themes, canned bot
lines, template coach hints) and logs a warning.

- Production with Docker: run Ollama on the host (or another machine) and set `Ai__OllamaUrl`. `host.docker.internal`
  works on Docker Desktop; on Linux add `extra_hosts: ["host.docker.internal:host-gateway"]` to the `app` service.
- Ollama needs about 3 GB of RAM for `gemma4:e2b`. On a small server, prefer `Ai__Provider=Anthropic` or `None`.
- Nothing from Ollama needs backing up: generated themes are stored in Postgres.
