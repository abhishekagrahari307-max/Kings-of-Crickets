# Review of the earlier pasted Step 1 draft

The draft was a useful outline. These are the problems found in it, all fixed in this repo.

## Account migration (`migrateP1`)
| Problem | Effect | Fix |
|---|---|---|
| Wrong email domain for sign-in | No Phase 1 player could log in | Uses `@players.kingsofcricket.app` (same as P1 `config.js`) |
| Read `cards.user_id` / `cards.card_id` | Columns don't exist, so 0 cards were copied | Uses `owner`, `card_key`, `level` |
| Signed in with the service-role key | Wrong key for password grant; leaks admin power into a login path | Sign-in uses the anon key. Service role is optional and only reads data. |
| `rp ?? 1000` | Every migrated player started at 1000 RP | Defaults to 0 like P1 |
| Not idempotent / no transaction | Double taps could duplicate coins | One transaction plus ledger idempotency keys |

## Database schema
- Enums did not match Phase 1: rarity, roles (`bat/bowl/ar`) and style (`pace/spin`) were different. They are now aligned with `gamedata.json`.
- Tours had no `unlock`, `overs` or `ai`, so the server could not enforce level locks or difficulty. Those columns are added.
- There was no wallet ledger: balances were edited in place. The repo now has an append-only `wallet_transactions` table with `balance_after`, a CHECK that balances are ≥ 0, and an audit.

## WebSocket server
- **Not authoritative.** The client sent results, so anyone could send "6 every ball". Now the server owns the RNG and the client sends only intents.
- **Trusted `userId` from the message, with no auth.** The server now verifies the P1 token and derives the user from it.
- **`match_events` was inserted before the `matches` row.** That is a foreign-key failure on the first ball. The match row is now created first, and events are persisted before each broadcast.
- Added the following, none of which the draft had:
  - Turn and phase enforcement
  - Rate limits
  - Reconnect/resume
  - Timeouts
  - Abandonment
  - A single-payout guarantee

## C# gameplay: rules mismatches with Phase 1
- **Timing zones:** 5 instead of 6. Phase 1 uses: very early, early, good, perfect, late, very late. The repo has 6.
- **Shots:** had *Cut* instead of *Hook*. The repo uses the Phase 1 shot list.
- **Deliveries:** 6 delivery types instead of Phase 1's 8.
- **Extras:** wides and no-balls were missing. They are now implemented exactly as in P1 `rules.js`.
- **Ratings:** player card ratings were ignored. Batting and bowling ratings and card level now affect outcomes exactly like `rules.js`.
- **Missed swing:** the ball counted twice. It now counts once.

The result is 27,126 seeded checks against the JS rules with 0 mismatches.

## C# implementation bugs
- The timing meter was not synced to the ball's flight, so the visuals disagreed with the judged timing. The meter is now driven by ball progress `p`.
- In the AI bowling marker, the delta accumulated every frame, so the marker drifted off the pitch. It now uses an absolute position.
- The HUD added a listener before its null-check, which caused a NullReferenceException on scene load. The order is fixed.
- The ball was moved with `transform.position` on a Rigidbody, which breaks collisions. The ball is now a kinematic Rigidbody moved with `Rigidbody.MovePosition` in `FixedUpdate`.
- `GetComponent<T>() ?? AddComponent<T>()` never adds, because Unity's fake null defeats `??`. The repo uses `TryGetComponent` or an explicit `== null`.
