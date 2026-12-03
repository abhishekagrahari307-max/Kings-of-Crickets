# Stage 2.6: Clubs + Chat, Kings Cup, League Seasons

Migration `server/migrations/003_clubs_leagues_cup.sql` runs automatically at boot unless `AUTO_MIGRATE=0`.

Every route needs `Authorization: Bearer <Phase 1 access token>`, the same token used by `/v1/me`. Errors are JSON in the form `{ "error": "<code>" }` with the HTTP status shown below.

`GET /v1/config` → `features` now includes `clubsApi`, `clubChat`, `kingsCup`, `seasons` and `ranked`.

---

## 1. Clubs (`/v1/clubs`)

| Method | Path | Body | Who | Notes |
|---|---|---|---|---|
| GET | `/v1/clubs?q=` | – | any | Top 50 clubs by season points. `q` searches name/tag. |
| GET | `/v1/clubs/mine` | – | member | Club, members, and `myRole`. Returns `404 not_in_club` if you have no club. |
| GET | `/v1/clubs/:id` | – | any | Club and members. |
| POST | `/v1/clubs` | `{name, tag?, logo?, description?}` | no club | **Costs 1000 coins** (ledger). Name must match `^[A-Za-z0-9 _-]{3,24}$` and is unique ignoring case. Logo ≤ 8 chars, description ≤ 120. |
| PATCH | `/v1/clubs/mine` | `{description?, logo?, isOpen?, minLevel?}` | owner/admin | |
| POST | `/v1/clubs/:id/join` | – | no club | `club_closed` if `isOpen=false`, `level_too_low` below `minLevel`, `club_full` at 30. |
| POST | `/v1/clubs/leave` | – | member | If the owner leaves, the highest-RP admin takes over (or a member if there is no admin). An empty club is deleted. |
| POST | `/v1/clubs/members/:userId/role` | `{role: "admin"\|"member"\|"owner"}` | owner | `owner` hands the club over; the old owner becomes admin. |
| POST | `/v1/clubs/members/:userId/kick` | – | owner, or admin → member | |
| GET | `/v1/clubs/mine/messages?before=&limit=` | – | member | `{clubId, messages}`: the latest `limit` messages (≤ 100, default 50), oldest → newest. `before` = a message id, for loading older pages. |
| POST | `/v1/clubs/mine/messages` | `{body}` | member | ≤ 200 chars, **3 per 10 s** (`429 slow_down`). Delivered live over WS. |

Membership writes are rate-limited to 30 per user per minute.

**Club points:** a ranked win adds +15 to your club; a 3rd tour win adds +10. Club points reset to 0 at every season end.

**Error codes:**

| Code | Status |
|---|---|
| `already_in_club` | 409 |
| `club_name_taken` | 409 |
| `club_full` | 409 |
| `club_not_found` | 404 |
| `not_in_club` | 404 (`/mine`) / 409 |
| `not_a_member` | 404 |
| `club_closed` | 403 |
| `level_too_low` | 403 |
| `not_allowed` | 403 |
| `slow_down` | 429 |
| `insufficient_coins` | 402 |

## 2. Kings Cup (`/v1/cup`)

The cup is a server-persisted 8-team knockout: QF → SF → Final. In Phase 1 it lived in localStorage.

| Method | Path | Notes |
|---|---|---|
| GET | `/v1/cup` | `{cup, titles, rules}`. `cup` is the active cup, or the last one, or null. It has `id, status (active/won/eliminated), round 1-3, roundName, bracket, rewardClaimed, pendingMatchId`. |
| POST | `/v1/cup/start` | Draws a new seeded bracket. `409 cup_active` if one is already running. |
| GET | `/v1/cup/next` | `{cupId, round, roundName, stadium, name, short, strength}`. `404 no_active_cup` if there is none. |
| POST | `/v1/cup/forfeit` | Gives up the cup (status becomes eliminated). `409 cup_match_in_progress` while a cup match is live. |

**Playing a round:** open the WS and send `{ "type": "JOIN_MATCH", "mode": "cup" }`.
- The server picks the opponent and stadium.
- Each match is 2 overs. AI strength is 60, 68 and 76 for the three rounds.
- The other ties in the bracket are simulated deterministically from the cup seed.

**Results:**
- A win advances you.
- A loss, a tie or abandoning the match eliminates you.
- Winning the Final pays **300 coins + 5 gems** once (`reward_claimed`) and adds `profiles.cup_titles + 1`.
- Every cup match also pays Quick-match rewards: 100 coins on a win, 30 on a loss.

## 3. League seasons (`/v1/league`)

| Method | Path | Notes |
|---|---|---|
| GET | `/v1/league` | `{season {id,name,startsAt,endsAt,msLeft}, leagues [{…league, seasonReward}], me {rp, rank, league, nextLeague, rpToNext, seasonReward}, top [100 × {rank,userId,username,level,rp,club,league…}]}` |
| GET | `/v1/league/history` | My past seasons: `{seasonId, name, endedAt, finalRp, tier, coins, gems, newRp}`. |

**Ranked:** send `JOIN_MATCH` with `"mode": "ranked"`.
- The fee is taken from your league table (100 to 2500).
- A win pays the fee × 2 and +25 RP.
- A loss costs −15 RP, but never below 0.
- A tie refunds the fee.

**Automatic season reset:** a scheduler runs every minute. It closes a season once `ends_at` has passed.
- Rewards go only to players with at least one completed ranked match in that season. They are based on the league reached:

| League | Min RP | Season reward |
|---|---|---|
| Beginner | 0 | 200 coins |
| Amateur | 200 | 400 coins |
| Professional | 500 | 800 coins + 5 gems |
| Champion | 900 | 1500 coins + 10 gems |
| Master | 1400 | 2500 coins + 20 gems |
| Legend | 2000 | 4000 coins + 35 gems |
| God | 3000 | 6000 coins + 50 gems |

- **Soft reset:** `rp = floor(rp / 2)`. All club points go to 0.
- A summary (top players and top clubs) is stored in `seasons.summary` and pushed to every connected socket.
- The next season, "Season N", starts back-to-back and lasts **42 days**.
- Season 1, "Season 1 — Kings Rising", runs 1 Dec 2026 → 1 Feb 2027 (IST).
- **Safe to run twice:** the close takes Postgres advisory lock 727002, and the reward rows in `season_rewards_claimed` are unique per (season, user). Several instances or a double tick never pay twice. The test suite checks this with 3 concurrent ticks.

**Admin:** `POST /v1/admin/seasons/close-now` with header `x-admin-token: $ADMIN_TOKEN`.
- It ends the current season immediately. Use it for testing or for an emergency.
- The route exists only when `ADMIN_TOKEN` is set (≥ 24 chars). A wrong token returns 403.

> These design values are **NEW in Phase 2**, because Phase 1 had no season payouts: the reward table, the soft reset, the 42-day length and the cup prize. They live in `server/src/modules/rules/progression.ts`. Change them there; no migration is needed.

## 4. WebSocket additions

| Direction | Message | Notes |
|---|---|---|
| C → S | `JOIN_MATCH {mode: "ranked"}` | League fee charged; ranked rewards. |
| C → S | `JOIN_MATCH {mode: "cup"}` | Plays your next cup round (`no_active_cup` error if none). |
| S → C | `CLUB_MESSAGE {clubId, message: {id, userId, username, kind, body, createdAt}}` | Sent to every online member of the club. `kind` is `chat`, or `system` for joins, leaves, kicks and role changes. |
| S → C | `SEASON_ENDED {seasonId, name, endedAt, rewarded, coinsTotal, gemsTotal, topPlayers, topClubs}` | Broadcast to everyone. Refresh `/v1/me` and `/v1/league`. |
| S → C | `MATCH_END.rewards[userId]` | Now includes `rpDelta`, `clubPoints` and `cup` (`{cupId, status, round, roundName, championReward}`). |

## 5. New env vars

| Var | Default | Purpose |
|---|---|---|
| `ADMIN_TOKEN` | unset | Enables the admin route. Use a long random value; Render generates one. |
| `SEASON_SCHEDULER` | `1` | Set to `0` on extra instances or workers that shouldn't run the season loop. It is safe either way thanks to the lock. |

## 6. Deploy

**Free:** see [server/DEPLOY_FREE.md](../server/DEPLOY_FREE.md). It uses Render Free, Supabase with `DB_SCHEMA=koc_p2` and UptimeRobot.

- **Render (recommended):** the repo-root `render.yaml` is a Blueprint. Use New → Blueprint → pick the repo. It creates:
  - Web service `kings-of-cricket-server`: Docker, `rootDir: server`, Singapore region, plan `0.5c-512mb`, 1 instance, health check `/v1/health`.
  - Postgres `kings-of-cricket-db`: plan `0.1c-256mb`, pg 17, wired to `DATABASE_URL`.
  - After the first deploy, set **`P1_SUPABASE_SERVICE_ROLE_KEY`** in the dashboard. It is marked `sync:false` and is never committed.
  - The free plan sleeps and drops WebSockets, so use a paid instance for real players.
- **Local / VPS:** `docker compose up --build` starts Postgres 16 and the server on `:8090`.
- **Railway / Fly:** build `server/Dockerfile` (`CMD node dist/src/index.js`), expose 8090, add a Postgres and set the env vars from `server/.env.example`.
- **Supabase Postgres** works as `DATABASE_URL`. Use the *Session pooler* URI, port 5432, not the transaction pooler.
- **Vercel** can't host this server, because it holds WebSocket rooms. Keep Vercel for the Phase 1 web game.

Keep **one instance** until a Redis room registry exists. Match rooms live in memory.
