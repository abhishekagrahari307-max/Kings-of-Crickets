# WebSocket protocol (`/v1/ws`)

All messages are JSON objects with a `type`. Limits: max frame 4 KB, max 20 messages/s per socket, ping every 20 s.

## Authentication
Connect with `wss://host/v1/ws?token=<P1 access token>`, or send `{"type":"AUTH","token":"…"}` within 10 s.
The server verifies the token with Phase 1 Supabase Auth (cached for 60 s) and maps it to the migrated Phase 2 user.
It never trusts a `userId` sent by the client.

→ `{"type":"AUTH_OK","userId","username","activeMatchId"}`. If `activeMatchId` is set, send `RESUME`.

On failure the server sends `ERROR invalid_token` and closes with code 4001. If the Phase 1 account has not been copied yet, the first successful authentication migrates it automatically (same code path as `POST /v1/auth/migrate-p1`).

## Client → server
| type | fields |
|---|---|
| `JOIN_MATCH` | `mode`: `quick`\|`tour`\|`practice`\|`private`\|`ranked`\|`cup`, `stadium`, `overs`, `difficulty` (`easy`/`normal`/`hard`), `roomCode` (private only, 4–8 A–Z/0–9) |
| `BOWL_ACTION` | `matchId`, `line`, `length`, `pace`, `variation`, `field` |
| `BAT_ACTION` | `matchId`, `shot`, `p` (meter progress when swung), `frontFoot`, `power` |
| `RESUME` | none |
| `PING` | `t` (client ms) → `PONG {t, serverTime}` |
| `RTT` | `rttMs` (the client reports its round-trip time; the server uses it for latency compensation) |
| `LEAVE` | Leaves a finished match |

Server-controlled values:
- **Tour:** fee, overs and AI strength come from the `tours` table, and the level lock is enforced.
- **Private:** the first player creates the room (`WAITING_FOR_OPPONENT`); the second player with the same code starts it.
- **Ranked** (Stage 2.6): the league fee comes from your RP. The match is 3 overs, and the bot's strength depends on your league.
- **Cup** (Stage 2.6): plays your next Kings Cup round. Start the cup first with `POST /v1/cup/start`. The match is 2 overs, the opponent and stadium come from the bracket, and AI strength is 60/68/76. See [API_STAGE_2_6.md](API_STAGE_2_6.md).

## Server → client
| type | when |
|---|---|
| `MATCH_STARTED` | `matchId`, `you` (side 1/2), `mode`, `overs`, `stadium`, `sides[]` (name, lineup, `ai`), `side1BatsFirst`. The seed is **not** included. |
| `RUNUP` | Bowler is running in. Includes `bowlerSide`, `field`, `snapshot`. |
| `AWAIT_BOWL` | Human bowler must choose (30 s timeout, then the server bowls a default). Includes `bowlerSide`, `bowler`, `snapshot`. |
| `BALL_RELEASED` | `seq`, `durationMs`, `delivery {line,length,pace,variation,extra}`, `field`. The client animates the ball over `durationMs`. |
| `CANONICAL_EVENT` | The authoritative ball result: `seq`, `delivery`, `shot`, `timing`, `outcome {runs,wicket,howOut,boundary,extra}`, `snapshot`, `overComplete`. |
| `INNINGS_BREAK` | `target`, `snapshot` |
| `MATCH_END` | `winnerSide`, `result` (`win`/`loss`/`tie`, or `none` in practice), `rewards` (per user: `coins, gems, xp, rpDelta, clubPoints, cup`), `seed` (revealed now, so anyone can verify), `abandonedBy` |
| `RESUMED` | Full state after a reconnect: `phase`, `snapshot`, pending ball |
| `OPPONENT_DISCONNECTED` / `OPPONENT_RECONNECTED` | PvP |
| `CLUB_MESSAGE` | `clubId`, `message {id, userId, username, kind: chat\|system, body, createdAt}`. Sent to online club members, at any time, even outside a match. |
| `SEASON_ENDED` | `seasonId, name, endedAt, rewarded, coinsTotal, gemsTotal, topPlayers, topClubs`. Broadcast to everyone; refresh `/v1/me` and `/v1/league`. |
| `ERROR` | `code`. One of the following: `not_your_turn`, `invalid_delivery`, `invalid_shot`, `no_shot_on_extra`, `no_active_match`, `stadium_locked`, `unknown_stadium`, `insufficient_coins`, `no_active_cup`, `cup_match_in_progress`, `invalid_room_code`, `rate_limited`, `unauthenticated` |

## Anti-cheat model
1. **The server owns the RNG.** Each match uses a 32-bit seed. The seed is secret during play and revealed in `MATCH_END`. All randomness (toss, AI plans, outcomes, extras) comes from it, in order.
2. **Clients send only intents.** The client never sends runs, wickets or scores.
3. **Timing is clamped to the server clock.** The server records when it released the ball. The accepted `p` is limited to `p ≤ elapsed/duration + 0.15 + RTT/duration`.
   - A client that claims a perfect swing instantly gets `vearly` timing.
   - After `p > 1.2` (plus latency grace) the server auto-leaves.
   - The e2e test checks this with a cheating bot.
4. **Turn and phase checks.** Only the batting seat may bat, only during `in_flight`, and once per ball. Only the bowling seat may bowl, only during `await_bowl`. After 30 s idle the server bowls a stock ball for the player.
5. **Persist, then broadcast.** Each ball is inserted into `match_events` before anyone sees it.
6. **Replay verification.** `replay.ts` re-runs a match from its seed and the stored inputs, and every outcome must match. Tests run this on every finished match. Use it for disputes too.
7. **Single payout.** Rewards are ledger entries with unique idempotency keys, written in one transaction with the match status change.

## Reconnects
A disconnected seat is held for **120 s**. The match keeps going: a ball already in flight resolves normally, and an unplayed ball counts as a leave (auto-leave).
On reconnect the client sends `AUTH`, then `RESUME`, and receives `RESUMED` with the full state.
If the player does not return in time, the match ends as `abandoned`: the leaver gets nothing and a PvP opponent gets the win.
`GameServerClient` (Unity) reconnects automatically with backoff.


## v0.3.0 Unity integration additions

- Authenticated `{ "type": "ABANDON" }` explicitly ends the caller's current match. The operation is serialized and idempotent. It returns the ordinary `MATCH_END`; AI-match abandonment pays no match reward and cup abandonment eliminates. A waiting private room can be cancelled safely before an innings exists. `LEAVE` still only clears an already-ended association.
- `BALL_RELEASED` and `RESUMED.ball` include `timingWindows` with `vearly`, `early`, `perfectStart`, `perfectEnd`, `late`, `vlate`. Clients render these values; the server remains authoritative on classification.
- `RESUMED` includes `mode`, `stadium`, `overs` so a restored client uses the correct venue/format. `ball.elapsedMs` is used for timing-meter reconstruction.
- Deploy v0.3.0 before using the corresponding Unity client. Online outcomes are rendered by `ServerMatchController`; the offline `MatchEngine` does not submit results or rewards.
