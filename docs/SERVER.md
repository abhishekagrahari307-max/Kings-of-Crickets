# Phase 2 server

Node 20, TypeScript, Express, ws and PostgreSQL. There is no ORM: the SQL is explicit and every money change goes through the ledger.

## Environment
| Var | Required | Notes |
|---|---|---|
| `DATABASE_URL` | yes | Phase 2 Postgres. For Supabase, use the **Session pooler** URI. SSL is enabled automatically for `supabase.co`/`sslmode`. |
| `PORT` | no | Default 8090. Render sets it automatically. |
| `DB_SCHEMA` | no | Puts every Phase 2 table in this schema, e.g. `koc_p2`. This lets the server share the Phase 1 Supabase database without touching its `public` tables. |
| `PG_POOL_MAX` | no | Max DB connections, default 10. Use 5 on Supabase Free. |
| `P1_SUPABASE_URL`, `P1_SUPABASE_ANON_KEY` | no | Default to the live Phase 1 project. Used to verify player tokens and for username/password migration. |
| `P1_SUPABASE_SERVICE_ROLE_KEY` | no | **Server only.** Lets migration read `profiles`/`cards` directly. Without it, migration uses `rpc/get_me` with the player's own token. |
| `RULESET_VERSION` | no | Stored on every match. Default `p1-2.0.1`. |
| `CORS_ORIGINS` | no | Comma-separated web origins. |
| `ADMIN_TOKEN` | no | ≥ 24 chars. Enables `POST /v1/admin/seasons/close-now` (header `x-admin-token`). |
| `SEASON_SCHEDULER` | no | `0` disables the automatic season-reset loop on this instance. |
| `AUTO_MIGRATE` | no | `0` disables migrations at boot. Otherwise pending files in `migrations/` are applied in order, once each (tracked in `schema_migrations`). |

## Run locally
```bash
npm install && cp .env.example .env
npm run build && npm run start:local
npm test        # downloads nothing; embedded-postgres ships the binaries
```

## Deploy
**Free ($0):** Render Free web service + Supabase + UptimeRobot. Step by step in [server/DEPLOY_FREE.md](../server/DEPLOY_FREE.md).

The Dockerfile is included and works on Render, Railway, Fly.io or any VPS. It is multi-stage, runs as a non-root user, and starts with `CMD node dist/src/index.js`.
- **Render (one click):** the repo-root `render.yaml` is a Blueprint. Use New → Blueprint and pick the repo.
  - It creates the server (Docker, Singapore region, plan `0.5c-512mb`, 1 instance, health check `/v1/health`) and the Postgres database, wired as `DATABASE_URL`.
  - `ADMIN_TOKEN` is generated for you.
  - Afterwards, add `P1_SUPABASE_SERVICE_ROLE_KEY` in the dashboard (`sync:false`; it's never committed).
- **Local with Docker:** `docker compose up --build` from the repo root starts Postgres 16 and the server on :8090.
- **Railway/Fly:** Same idea. Expose 8090. WebSockets work on all three.
- **Not Vercel:** Vercel serverless functions can't hold WebSocket rooms. Vercel stays for the Phase 1 web game.

Run **one instance** for now. Rooms live in memory. Horizontal scaling later needs sticky sessions keyed by matchId, or a Redis room registry (planned for the ranked/matchmaking step).

## HTTP endpoints
| Method | Path | Auth | Purpose |
|---|---|---|---|
| GET | `/v1/health` | none | DB ping |
| GET | `/v1/config` | none | Ruleset, formats, tours (unlock/fee/reward/overs/ai), reward table, feature flags |
| POST | `/v1/auth/migrate-p1` | Bearer P1 token **or** `{username,password}` | One-time copy of a Phase 1 account. Idempotent. 10/min/IP. |
| GET | `/v1/me` | Bearer P1 token | Phase 2 profile, wallet balances, cards, tour progress |
| * | `/v1/clubs…`, `/v1/cup…`, `/v1/league…` | Bearer P1 token | Clubs + chat, Kings Cup, league seasons. See [API_STAGE_2_6.md](API_STAGE_2_6.md). |
| POST | `/v1/admin/seasons/close-now` | `x-admin-token` | Ends the current season now (only when `ADMIN_TOKEN` is set) |
| WS | `/v1/ws` | `?token=` or first msg `AUTH` | Matches, see [PROTOCOL.md](PROTOCOL.md) |

## Database (migrations/001_init_phase2.sql)

**Accounts and economy**
- `users`: `p1_legacy_user_id` (unique) links the account to Phase 1.
- `profiles`
- `wallets`: `balance >= 0` is enforced by CHECK.
- `wallet_transactions`:
  - Append-only; every row stores `balance_after`.
  - `idempotency_key` is unique, so a retried request is never paid twice.
  - `LedgerService.audit()` checks that the sum of transactions equals the wallet balance.

**Catalog and progress**
- `player_definitions`: the 70 cards.
- `inventory_items`
- `tours`
- `tour_progress`

**Matches**
- `matches`:
  - `seed` stays secret until the match ends.
  - `ruleset_version`
  - `room_code` is unique while a room is open.
- `match_players`
- `match_events`: every ball, `(match_id, seq)` unique, written **before** it is broadcast.

**Clubs, cup and seasons** (`migrations/003_clubs_leagues_cup.sql`):
- `clubs`: now with tag, logo, `is_open`, `min_level` and season `points`.
- `club_members`: each user is in at most one club.
- `club_messages`
- `seasons`: exactly one is `active`; `ends_at > starts_at`.
- `season_rewards_claimed`: unique `(season, user)`, so a season never pays twice.
- `cup_tournaments`: status active/won/eliminated, `current_round` 1–3, `bracket_json`, `reward_claimed`. Each user has at most one active cup.
- `matches.cup_id`
- `profiles.cup_titles`

RLS is enabled and anon/authenticated access is revoked. Only the server's DB user touches these tables.

## Rewards
These match Phase 1 `finish_match` exactly.

| Mode | Coins and gems | XP |
|---|---|---|
| Quick | 100 win / 30 loss / 60 tie | 60 win / 25 loss / 40 tie |
| Tour | Win pays the stadium reward; the 3rd win pays +50 gems; a tie refunds the fee | 60 win / 25 loss / 40 tie |
| Practice | `min(200, runs/2)` coins | 15 |
| Private 1v1 | none (prevents collusion farming) | 60 win / 25 loss / 40 tie |
| Ranked | Win pays the fee × 2 and +25 RP (club +15); a loss costs −min(15, RP); a tie refunds the fee | 60 / 25 / 40 |
| Kings Cup | Quick rewards each round; the champion gets **+300 coins + 5 gems** once (NEW) | 60 / 25 / 40 |
| Season end | Coins and gems by league (200 coins … 6000 coins + 50 gems) for ranked players, then RP ÷ 2 (NEW) | – |

Level-ups work like P1 `add_xp`: each level costs `150 + level×100` XP and pays +10 gems.
Ledger keys follow the pattern `match:{id}:reward:{user}:{currency}`, so a match can never pay twice.
