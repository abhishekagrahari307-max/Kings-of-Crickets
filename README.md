# Kings of Cricket — Unity client + authoritative backend

Phase 2 source restored from the uploaded archives and integrated with the deployed Render backend. The existing Phase 1 Vercel game remains unchanged.

## Included

- `client/Assets/_Project/`: Unity 6 URP source, procedural stadium/players, optional Mixamo import pipeline, offline guest play and authoritative online match presentation.
- Clubs: search/create/join/leave, membership and role management, settings, paginated chat and live WebSocket notifications.
- Kings Cup: persisted bracket, next-round play/resume, confirmed forfeits and server-issued rewards.
- League: standing, entry fee, leaderboard, season dates/rewards, history and ranked match navigation.
- `server/`: Node/TypeScript + PostgreSQL, authoritative HTTP/WebSocket APIs, migrations, wallet ledger and tests.
- `render.yaml`: single-instance Render service, isolated `koc_p2` schema and secret `DATABASE_URL` prompt.

The Unity client uses `wss://kings-of-cricket-server.onrender.com/v1/ws`; REST derives the HTTPS base from that setting. Authentication uses the existing Phase 1 identity. First authenticated use imports the account once; subsequent Phase 2 wallet/profile progress is read from `/v1/me`, not overwritten with Phase 1 balances.

## Next launch steps

**Read [LAUNCH_CHECKLIST.md](docs/LAUNCH_CHECKLIST.md).** The updated backend is version **0.3.0** and needs a manual Render redeploy before using the new explicit-abandon flow. Pushing source is not a live deployment.

Import `client/Assets/_Project` into a **Unity 6 Universal 3D** project, run **Kings of Cricket → 1. Setup Project**, open `01_Boot`, and test in the Editor. Build with **2. Build Android APK**. See [UNITY_SETUP.md](docs/UNITY_SETUP.md).

Unity Editor, Android SDK/NDK and .NET SDK are not installed in the Arena workspace. Unity semantic compilation, rendering, input, IL2CPP, APK creation, real player login/migration and on-device tests are **not verified here**. The source tree is not itself a ready-made Unity Hub project; create the URP project as documented. Team/card upgrades, shop, friends and challenges remain Phase 1 web-app features; their Unity screens are not implemented in this scope.

## Validation

```bash
cd server
npm ci
npm test                          # real disposable PostgreSQL + HTTP/WS; includes restored parity vectors
npm audit --omit=dev
cd ..
node tools/check-client-contracts.cjs
python -m pip install -r tools/requirements-validation.txt
python tools/check_csharp_syntax.py
```

The client contract and syntax checks are useful guards, **not** a Unity compilation or gameplay acceptance test. The scripts can be run locally or from your own CI; no GitHub Actions workflow is enabled by this change.

With a .NET 8 SDK, pure C# rules parity can also be checked:

```bash
dotnet run --project tools/rules-test -- .
```

See [server/DEPLOY_FREE.md](server/DEPLOY_FREE.md) for Render/Supabase deployment. Never commit `.env`, database passwords, service-role keys or Android signing keys.

## Source bundles

```bash
python tools/export_source.py
```

Produces `exports/koc-source.zip` and a file-delimited `exports/koc-source.txt`, excluding dependencies, Unity caches and `.env` files (except the sample `.env.example`). Review bundles before sharing. No APK is included.
