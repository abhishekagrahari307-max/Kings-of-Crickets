# Deploy the Phase 2 backend: Render + Supabase

## What is included

This checkout includes the extracted Node/TypeScript backend, Dockerfile and migrations 001–003. The Unity client and parity reference vectors have since been restored under `client/` and `tools/parity/`. No APK is included. Phase 1 on Vercel is not redeployed by this setup.

The backend needs a persistent single process for in-memory match rooms and WebSockets. Do not deploy it as Vercel Functions or scale it to multiple instances.

## 1. Supabase connection (secret)

In your intended Supabase project, open **Connect** and copy the **Session pooler** PostgreSQL URI, port **5432**. Substitute the database password locally; URL-encode special characters in it. Do not paste the password into chat, commit it, or place it in the client.

- Do not use the IPv6-only direct connection if the host cannot reach IPv6.
- Do not use the transaction pooler on port 6543: this app uses session state.
- The Blueprint sets `DB_SCHEMA=koc_p2` to isolate Phase 2 tables from existing Phase 1 tables in `public`.
- Verify the target database before deployment. Boot runs migrations and writes Phase 2 tables and seed data. Back up existing data first.
- Do not reset a shared database password without checking which other applications use it.

## 2. Render Blueprint (recommended)

1. Open Render Dashboard → **New → Blueprint**.
2. Connect `abhishekagrahari307-max/Kings-of-Crickets`.
3. Select branch **`arena/4cc8dde5-kings-of-crickets`** and Blueprint path **`render.yaml`**. The uploaded ZIP alone on `main` is not deployable source.
4. Review the proposed service: Docker, Singapore, Free plan, one instance. If Free is unavailable, stop rather than accepting a paid plan unintentionally.
5. Enter `DATABASE_URL` in Render's secret environment-variable field when prompted. Do not use a Supabase API key in place of the PostgreSQL URI.
6. Apply the Blueprint and inspect build/deploy logs. Automatic redeploy is off to avoid interrupting matches with every push.

Expected migration messages include `using schema "koc_p2"`, migrations 001–003 on first boot, then `server listening`. Later boots skip applied migrations.

### Manual Web Service alternative

| Setting | Value |
| --- | --- |
| Repository | `abhishekagrahari307-max/Kings-of-Crickets` |
| Branch | `arena/4cc8dde5-kings-of-crickets` |
| Root directory | `server` |
| Runtime | Docker |
| Dockerfile path | `./Dockerfile` (relative to root directory) |
| Docker context | `.` (relative to root directory) |
| Region / plan | Singapore / Free, if available |
| Health check | `/v1/health` |
| Instances | 1 |

Set `DATABASE_URL` (secret), `DB_SCHEMA=koc_p2`, `PG_POOL_MAX=5` and `CORS_ORIGINS=https://kingsofcricket.vercel.app`. Do not set `PORT`; Render supplies it.

### Optional environment variables

- `P1_SUPABASE_URL` and `P1_SUPABASE_ANON_KEY`: defaults in the supplied source point at the original Phase 1 project. Override **both** if using a different authentication project. The publishable key is not a service-role secret.
- `P1_SUPABASE_SERVICE_ROLE_KEY`: optional, server-only secret. Leave unset unless privileged Phase 1 migration reads are needed. The server also supports migration using the player's token.
- `ADMIN_TOKEN`: optional random secret of at least 24 characters; leaving it unset disables admin routes.

## 3. Verify deployment

Replace YOUR-SERVICE with the exact hostname Render assigns:

```bash
curl --fail --show-error https://YOUR-SERVICE.onrender.com/v1/health
curl --fail --show-error https://YOUR-SERVICE.onrender.com/v1/config
```

Health should return `{"ok":true}`. Config should contain 10 tours, `wsPath: "/v1/ws"` and season information. A healthy HTTP endpoint alone does not verify player authentication, migration or a complete match: test those with a real Phase 1 account and client before launch.

Send the public Render service URL back to Arena for follow-up verification; do not send secrets.

## 4. Unity follow-up

The restored Unity source is configured to use `wss://kings-of-cricket-server.onrender.com/v1/ws`. REST derives its base from that setting. Deploy backend v0.3.0 before testing the new abandon flow, then follow `docs/UNITY_SETUP.md` and `docs/LAUNCH_CHECKLIST.md`. Never ship service-role keys in the APK.

## Free hosting limitations

Free services may sleep after inactivity, have cold starts and be restarted or suspended under current provider limits. Monitoring does not guarantee 24/7 uptime or bypass provider policies. Optional HTTP monitoring should target `/v1/health`. Check current Render and Supabase plan limits in their dashboards before launch.

All in-progress rooms are in memory: a restart or deploy interrupts matches. Persistent wallets and profiles remain in PostgreSQL. Deploy at quiet times. Use an appropriately provisioned persistent host for a reliable production launch.

## Local checks

```bash
cd server
npm ci
npm run build
npm test
npm audit --omit=dev
```

Integration tests use disposable embedded PostgreSQL and a fake Phase 1 service, not your live database. The restored reference vectors allow all parity tests to run. Local checks are not a live deployment or a Unity APK validation.
