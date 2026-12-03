// Kings of Cricket server configuration (environment variables only — never commit secrets).
export interface Config {
  port: number;
  databaseUrl: string;
  p1Url: string;               // Phase 1 Supabase URL
  p1AnonKey: string;           // publishable/anon key (password sign-in + token checks)
  p1ServiceRoleKey: string;    // server-only: read Phase 1 profiles/cards during migration
  rulesetVersion: string;
  corsOrigins: string[];
  adminToken?: string;         // enables /v1/admin/* when set (header x-admin-token); leave empty in production unless needed
  seasonScheduler?: boolean;   // automatic season reset loop (default on)
  dbSchema?: string;           // DB_SCHEMA: put every Phase 2 table in this schema (e.g. share the P1 Supabase DB)
  dbPoolMax?: number;          // PG_POOL_MAX (default 10; use 5 on Supabase Free)
}

export function loadConfig(env: NodeJS.ProcessEnv = process.env): Config {
  const need = (k: string) => { const v = env[k]; if (!v) throw new Error(`Missing env ${k}`); return v; };
  return {
    port: Number(env.PORT || 8090),
    databaseUrl: need("DATABASE_URL"),
    p1Url: (env.P1_SUPABASE_URL || "https://qznlpynwpaxegnlxhfyf.supabase.co").replace(/\/$/, ""),
    p1AnonKey: env.P1_SUPABASE_ANON_KEY || "sb_publishable_ppn8ec-ypQu9zi1IQifZew_M5-Zg8fi",
    p1ServiceRoleKey: env.P1_SUPABASE_SERVICE_ROLE_KEY || "",
    rulesetVersion: env.RULESET_VERSION || "p1-2.0.1",
    corsOrigins: (env.CORS_ORIGINS || "").split(",").map(s => s.trim()).filter(Boolean),
    adminToken: env.ADMIN_TOKEN && env.ADMIN_TOKEN.length >= 24 ? env.ADMIN_TOKEN : undefined,
    seasonScheduler: env.SEASON_SCHEDULER !== "0",
    dbSchema: (env.DB_SCHEMA || "").trim() || undefined,
    dbPoolMax: env.PG_POOL_MAX ? Math.max(2, Math.min(50, Number(env.PG_POOL_MAX) || 10)) : undefined,
  };
}
