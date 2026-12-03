// Kings of Cricket — Phase 2 game server entry point.
//   GET  /v1/config            public game config (tours, formats, ruleset)
//   POST /v1/auth/migrate-p1   one-time, idempotent copy of a Phase 1 account
//   GET  /v1/me                Phase 2 profile, wallet, cards
//   /v1/clubs, /v1/cup, /v1/league   clubs + chat, Kings Cup, league seasons (see docs/API_STAGE_2_6.md)
//   WS   /v1/ws                authoritative matches: JOIN_MATCH, BOWL_ACTION, BAT_ACTION → CANONICAL_EVENT
// Env: DATABASE_URL, DB_SCHEMA, PG_POOL_MAX, PORT, P1_SUPABASE_URL, P1_SUPABASE_ANON_KEY, P1_SUPABASE_SERVICE_ROLE_KEY (optional, server only)
import { loadConfig } from "./config";
import { createPool } from "./db/pool";
import { migrate } from "./db/migrate";
import { createApp } from "./app";

async function main() {
  const cfg = loadConfig();
  const db = createPool(cfg.databaseUrl, { schema: cfg.dbSchema, max: cfg.dbPoolMax });
  if (process.env.AUTO_MIGRATE !== "0") await migrate(db);
  const { server, ws, seasons } = createApp(cfg, db);
  if (cfg.seasonScheduler) seasons.startScheduler(60_000);     // automatic league season reset
  server.listen(cfg.port, "0.0.0.0", () => console.log(`[koc] server listening on :${cfg.port} (ruleset ${cfg.rulesetVersion})`));
  const stop = () => { console.log("[koc] shutting down"); seasons.stopScheduler(); ws.close(); server.close(() => db.end().then(() => process.exit(0))); };
  process.on("SIGTERM", stop); process.on("SIGINT", stop);
}

main().catch(e => { console.error(e); process.exit(1); });
