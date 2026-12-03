# Kings of Cricket — Phase 2 (Unity client + authoritative server)

Phase 1 (web, v2.0.1) is still live at https://kingsofcricket.vercel.app and does not change.
This repo is Phase 2: a Unity 6 Android client and a Node/TypeScript server that owns every match result.
- **Step 1:** rules parity, server matches, P1 migration.
- **Step 2:** clubs + chat, server-side Kings Cup, league seasons with automatic reset, and the Mixamo/Blender 3D animation pipeline.

```
kings-of-cricket-unity/
├── client/                      Unity 6 project (URP, Android, IL2CPP ARM64)
│   └── Assets/_Project/
│       ├── Editor/KocProjectSetup.cs     menu "Kings of Cricket ▸ 1. Setup Project / 2. Build Android APK"
│       ├── Editor/Animation/             Mixamo FBX import rules + "3. Build Cricketer Animator"
│       ├── Art/Characters/               drop Cricketer.fbx + clips here (optional; empty = procedural cricketers)
│       ├── Resources/Data/gamedata.json  70 cards + 10 tours, exported from Phase 1 (single source of truth)
│       └── Scripts/
│           ├── Rules/        C# port of Phase 1 rules.js + engine.js (27,126-check parity, 0 mismatches)
│           ├── Gameplay/     bowling, batting (6-zone timing meter), ball physics, fielding, camera
│           ├── World/        procedural stadium, cricketers and materials; World/Animation = rigged Humanoid driver
│           ├── UI/           boot, home, match HUD (uGUI built in code)
│           ├── Networking/   SupabaseClient + KocApi (Phase 1 RPCs), GameServerClient (Phase 2 WS), ServerApi (clubs/cup/league REST)
│           └── Core/         config, session, state machine, MiniJson, scene flow
├── server/                      Node 20 + TypeScript + PostgreSQL
│   ├── migrations/              001 schema (ledger, matches, events, …), 002 catalog seed, 003 clubs/chat/seasons/cup
│   ├── src/modules/rules/       TS port of the same rules (4,000-case parity)
│   ├── src/modules/match/       MatchRoom (authoritative), WS gateway, replay verifier, rewards
│   ├── src/modules/economy/     double-entry style wallet ledger (idempotent, never negative)
│   ├── src/modules/auth/        Phase 1 token verification + one-time account migration
│   ├── src/modules/{clubs,cup,league}/  Stage 2.6 routes, chat, cup bracket, season scheduler
│   └── tests/                   parity + end-to-end (real Postgres, real WS)
├── render.yaml / docker-compose.yml   Render Blueprint / local Postgres + server
├── tools/                       data export, parity vectors, C# parity runner, Unity compile check
└── docs/                        setup, protocol, migration, review of the earlier draft code
```

## Quick start

**Server** (Node 20+, PostgreSQL 14+):
```bash
cd server
npm install
cp .env.example .env              # set DATABASE_URL
npm run build && npm run start:local
# → [migrate] applied 001_init_phase2.sql, 002_seed_catalog.sql, 003_clubs_leagues_cup.sql
# → [koc] server listening on :8090
curl localhost:8090/v1/config
npm test                          # 21 tests: rules parity + end-to-end + Stage 2.6 on embedded Postgres
# or, from the repo root: docker compose up --build
```

**Unity client** (Unity 6, Android Build Support): see [docs/UNITY_SETUP.md](docs/UNITY_SETUP.md).
In short: create a new **Universal 3D** project, copy `client/Assets/_Project` into it, then use
**Kings of Cricket ▸ 1. Setup Project**, press Play, and finally **Kings of Cricket ▸ 2. Build Android APK**.

## What is verified
| Check | Result |
|---|---|
| C# rules vs Phase 1 JS (seeded vectors, every ball type and outcome) | `PARITY OK — 27126 checks, 0 mismatches` |
| All Unity C# compiled against UnityEngine/UnityEditor reference DLLs | 0 errors, 0 warnings |
| TS server rules vs Phase 1 JS | 4,000 seeded cases plus 300 full AI-vs-AI matches |
| Server end-to-end (embedded PostgreSQL 17, real HTTP + WebSocket) | 21/21 pass |
| Production Docker-style boot (`npm ci --omit=dev`, `node dist/src/index.js`, migrations 001–003) | OK |

The end-to-end tests cover:
- Migrations
- Ledger idempotency under 20 parallel requests
- Never-negative balances
- P1 migration through both paths (anon sign-in and service role)
- WS auth rejection
- A full vs-AI match with a cheating client (clamped)
- Tour lock and fee
- A private 1v1 with turn enforcement and a mid-match reconnect

- Stage 2.6:
  - Clubs: cost, a 40-player join race ending at exactly 30 members, roles, kick, owner hand-over, chat rate limit.
  - Ranked rewards.
  - Cup: deterministic draw, WS cup matches, champion paid once, abandon eliminates.
  - Season reset: paid once to ranked players only, soft reset, club points zeroed, next season opened, 3 concurrent ticks close it only once.

Every finished match is re-played from its seed and must reproduce every stored ball.

**Not verifiable here:** opening the project in the Unity Editor, creating scenes, and building the APK. All three need a local Unity 6 install. The Editor script does all of it with one menu click.

## Docs
- [docs/UNITY_SETUP.md](docs/UNITY_SETUP.md): Unity install, project setup, APK build, CI build
- [docs/SERVER.md](docs/SERVER.md): env vars, database, deploy (Docker/Render/Railway/Fly), endpoints
- [docs/PROTOCOL.md](docs/PROTOCOL.md): WebSocket messages, anti-cheat model, reconnects
- [server/DEPLOY_FREE.md](server/DEPLOY_FREE.md): **free deploy** (Render Free + Supabase + UptimeRobot), step by step
- [docs/API_STAGE_2_6.md](docs/API_STAGE_2_6.md): clubs + chat, Kings Cup, league seasons, admin, deploy
- [docs/ANIMATION_MIXAMO.md](docs/ANIMATION_MIXAMO.md): Mixamo/Blender characters and clips → animated cricketers
- [docs/MIGRATION_P1.md](docs/MIGRATION_P1.md): moving Phase 1 accounts (coins, gems, cards, tours)
- [docs/REVIEW_OF_DRAFT_CODE.md](docs/REVIEW_OF_DRAFT_CODE.md): bugs found in the earlier pasted Step 1 code and how they were fixed
