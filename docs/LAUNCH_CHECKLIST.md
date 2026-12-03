# Phase 2 integration and launch checklist

## Implemented in this branch

- Live TLS endpoint in `AppConfig.cs`; REST base derived automatically.
- Home navigation for Clubs, Kings Cup and League; guest login gate.
- Clubs search/create/join/leave, role changes, owner hand-over, kick and editable settings. Destructive actions have confirmation; duplicate mutations are gated.
- Chat: 200-character compose, send errors/rate limits, deduplicated history and older-message paging, refresh on `CLUB_MESSAGE`.
- Cup: actual server bracket/status/rewards, start, next round/resume and confirmed forfeit. It never invents a local bracket or reward.
- League: season dates, standing, fee, rewards, leaderboard/history and ranked navigation; refresh on `SEASON_ENDED`.
- `/v1/me` is the Phase 2 profile/wallet source after the server's idempotent account import. JWT refresh precedes authenticated REST/WS connections. Account changes and stale page responses are guarded.
- Signed-in Quick/Tour/Practice/Ranked/Cup matches use `ServerMatchController` and canonical snapshots. Offline/guest simulation never submits a result or earns account rewards.
- Online presentation reuses the 3D stadium, cricketers, ball and existing batting/bowling HUD. Server timing windows and elapsed time are restored on reconnect. Online replay and cosmetic shot-angle controls are not authoritative scoring inputs.
- WebSocket transport: bounded retries, generation-based stale socket guards, complete-message UTF-8 decoding, shared main-thread event delivery and explicit logout cleanup.
- Server v0.3.0 adds serialized, idempotent `ABANDON`, safe cancellation of waiting rooms and timing-window metadata. Cup abandonment eliminates immediately; other live AI abandonment pays no rewards. Private-match abandonment awards the opponent according to the existing rules.
- Optional Mixamo pipeline and all source/reference-vector tooling restored from the archive.

## Verified in Arena

- [x] TypeScript build.
- [x] 25 backend tests pass, 0 fail, 0 skipped (embedded PostgreSQL, fake Phase 1 authentication, real HTTP/WebSocket).
- [x] Restored 4,000 seeded parity cases, rating/team checks and 300 simulated matches are exercised by the suite.
- [x] Explicit-abandon tests cover quick, cup, repeated requests and a waiting private room; reconnect test checks timing metadata.
- [x] 71 client/server source contract guards.
- [x] All 39 C# source files (including the standalone rules runner) parse without syntax errors.
- [x] Production dependency audit reports no known vulnerabilities at check time.

These checks do **not** prove Unity API compatibility, rendered layout, mobile input, frame rate or a working APK. No Unity/.NET SDK or Docker executable is available here; a Docker image was not rebuilt locally. The earlier v0.2.0 Render Docker build was successful, but that does not validate this updated v0.3.0 image.

## 1. Deploy updated backend (required)

1. Render → `kings-of-cricket-server` → **Manual Deploy → Deploy latest commit** from `arena/4cc8dde5-kings-of-crickets`.
2. Keep the existing working `DATABASE_URL`, `DB_SCHEMA=koc_p2`, `PG_POOL_MAX=5`, one instance and `/v1/health` check. No new secret or migration is required for this update.
3. Deploy at a quiet time: restarting the single process interrupts in-memory matches.
4. Verify:
   - `/v1/health` returns `{"ok":true}`.
   - `/v1/config` reports `serverVersion: "0.3.0"` and `features.explicitAbandon: true`.
5. Rotate the previously exposed Render deploy hook if not already done. Never post the replacement.

Render automatic service redeploy is disabled. A Git push/PR update alone does not redeploy the backend. Do not merge a PR merely to fix environment credentials. Free hosting may sleep/restart; it has no always-on guarantee.

## 2. Create/import the Unity project (required)

1. Install Unity 6 with Android Build Support, SDK/NDK and OpenJDK.
2. Create a **Universal 3D** project in Unity Hub, close it, then copy this branch's `client/Assets/_Project` into its `Assets` directory.
3. Reopen and wait for import/compilation. Resolve any Console errors before continuing; static parsing in Arena is not a substitute.
4. Run **Kings of Cricket → 1. Setup Project**. This creates scenes and settings.
5. Open `01_Boot` for the full application; `03_Match` alone is an offline test scene.
6. Procedural players work without FBX files. Optional art: follow `ANIMATION_MIXAMO.md`, then run **3. Build Cricketer Animator**. No licensed third-party models or clips are supplied.

## 3. Editor/device acceptance (not yet performed)

Use dedicated test accounts. Live login may import account data, creating Phase 2 rows; clubs/ranked/tours spend real Phase 2 test-account balances. The test suite uses a fake Phase 1 service and does not replace these checks.

- [ ] Zero Unity Console errors after import and scene setup.
- [ ] Guest offline match completes without server rewards.
- [ ] Existing-account login and restore succeed; `/v1/me` wallet/cards/level appear correctly; repeat login does not re-import coins.
- [ ] Quick and tour matches use server snapshots; fees, rewards, profile refresh and history are correct.
- [ ] Two accounts create/join a club, exchange live chat, page history, trigger the rate limit, manage roles and leave safely.
- [ ] Cup start/bracket/round progression/elimination/champion rewards match persisted state.
- [ ] League entry fee, RP changes, leaderboard/history and season refresh work.
- [ ] Background/disconnect during batting and bowling, reconnect, return Home and logout/account switching do not duplicate matches/rewards.
- [ ] Quit confirmation is visible/cancellable; confirmed abandon ends the server match. Test `ABANDON` only after deploying v0.3.0.
- [ ] Slow/cold server and lost-network errors are recoverable; no indefinite loading spinner.
- [ ] Scroll views, text, keyboard, chat selection, touch timing and buttons work on the target phone aspect ratio. Check notch/safe-area overlap.
- [ ] Review the current refresh-token persistence (`PlayerPrefs`) before a public production release; use platform-backed secure storage if persistent credentials are required.
- [ ] Run **2. Build Android APK** and install `Builds/KingsOfCricket.apk`; verify IL2CPP ARM64/TLS on device.

## 4. Public release gates

- [ ] Real player/device acceptance above passes.
- [ ] Backup/recovery and monitoring are configured; no backup was performed by this change.
- [ ] Review database TLS verification, rate limits, privacy policy and account deletion before public launch.
- [ ] Use private signing-key storage; generate a signed AAB and complete Play Store requirements if publishing there.
- [ ] Explicitly review any paid hosting choice; this branch does not upgrade plans.

Unity-only shop, cards/team editing, friends and challenges are still placeholders linking conceptually to Phase 1 features. This integration is not a claim that every feature in the full blueprint is finished.
