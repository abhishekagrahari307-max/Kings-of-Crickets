# Kings of Cricket — Phase 2 backend

Authoritative Node/TypeScript game server with PostgreSQL, HTTP APIs, WebSocket matches, clubs/chat, Kings Cup and league seasons.

The backend was extracted from the uploaded `koc-server-github.zip`. The Unity client and parity reference vectors were **not** included. The existing Phase 1 Vercel website is not changed by this project.

## Deploy

Use the root [`render.yaml`](render.yaml) Blueprint on branch `arena/4cc8dde5-kings-of-crickets`. It configures one Docker web service on Render Free (subject to provider availability) and isolates Phase 2 tables in `koc_p2`.

**Deployment requires a Supabase Session pooler `DATABASE_URL`, entered only in Render's secret settings.** Migrations run on startup; review the target database before deploying.

See **[the deployment guide](server/DEPLOY_FREE.md)** for Blueprint/manual setup, environment variables, smoke checks and hosting limitations. The backend cannot run as a persistent WebSocket server on Vercel Functions.

## Develop and test

Node 20+ is required.

```bash
cd server
npm ci
npm run build
npm test
cp .env.example .env
# Edit .env locally with your development DATABASE_URL.
npm run start:local
```

Tests use disposable embedded PostgreSQL and a fake Phase 1 authentication service. Missing parity reference vectors cause three parity checks to skip; they do not count as passes.

- Health: `GET /v1/health`
- Public config: `GET /v1/config`
- Matches: WebSocket `/v1/ws`
- APIs: `/v1/me`, `/v1/auth/migrate-p1`, `/v1/clubs`, `/v1/cup`, `/v1/league`

Keep `.env`, database passwords and service-role keys out of Git and client builds. A local passing build is not a live deployment; deployment must also be verified on the assigned hosting URL.
