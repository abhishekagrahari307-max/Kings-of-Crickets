# Moving Phase 1 accounts to Phase 2

Phase 1 keeps running unchanged. A player's first Phase 2 login copies their account once.

## How the client triggers it
The first authenticated Phase 2 request (WebSocket `AUTH` or `GET /v1/me`) migrates automatically. You can also call it explicitly:
Pick one of these:
- `POST /v1/auth/migrate-p1` with `Authorization: Bearer <P1 access token>` (the player is already logged in to Phase 1 in the app).
- `POST /v1/auth/migrate-p1` with body `{"username":"…","password":"…"}`. The server signs in to Phase 1 with the **anon key** as `username@players.kingsofcricket.app`, the same synthetic email Phase 1 uses.

Response: `{ userId, migrated: true|false, imported: { coins, gems, cards, … } }`. `migrated:false` means the account was already copied; nothing is copied twice.

## What is copied
The copy runs as one DB transaction.

| Phase 1 | Phase 2 |
|---|---|
| auth user id | `users.p1_legacy_user_id` (unique) |
| username, country, level, xp, stats, lineup | `profiles`. `rp` defaults to **0** when Phase 1 has none, not 1000. |
| coins, gems | Ledger credits with keys `p1-migrate:{p1Id}:coins` / `:gems` |
| `cards(owner, card_key, level)` | `inventory_items`. Unknown card keys are skipped. |
| tours `{stadium: wins}` | `tour_progress` |

## Data sources
- **With** `P1_SUPABASE_SERVICE_ROLE_KEY` (server env only): the server reads `profiles?id=eq.{id}` and `cards?owner=eq.{id}` directly.
- **Without** it: the server calls `rpc/get_me` with the player's own token, the same call the web game makes.

## After migration
Phase 2 balances are separate from Phase 1, so spending in one does not change the other.
To fully switch over later, freeze Phase 1 rewards (make `finish_match` return 0) and show a "Download the app" banner.
