import { Pool, PoolClient } from "pg";

export type Db = Pool;

export interface PoolOptions {
  /** Postgres schema for every Phase 2 table (DB_SCHEMA). Empty = the default search_path (public).
   *  Lets Phase 2 share the Phase 1 Supabase database without touching its public tables. */
  schema?: string;
  /** Max connections (PG_POOL_MAX). Keep it small on Supabase Free (the session pooler allows ~15). */
  max?: number;
}

export const SCHEMA_RE = /^[a-z_][a-z0-9_]{0,40}$/;

export function createPool(url: string, opts: PoolOptions = {}): Pool {
  const ssl = /sslmode=require|supabase\.(co|com)/.test(url) ? { rejectUnauthorized: false } : undefined;
  const schema = opts.schema || "";
  if (schema && !SCHEMA_RE.test(schema)) throw new Error(`Invalid DB_SCHEMA "${schema}" (lowercase letters, digits, _)`);
  const pool = new Pool({
    connectionString: url, max: opts.max ?? 10, ssl, keepAlive: true,
    // Only this schema (+ pg_catalog, always implicit): an unqualified name can never resolve to a Phase 1 table.
    // pg-pool awaits onConnect before handing out a new connection, so every connection is pinned before first use.
    // (A SET in the session pooler is fine: Supabase session mode keeps one server connection per client.)
    ...(schema ? { onConnect: async (c: PoolClient) => { await c.query(`set search_path to "${schema}"`); } } : {}),
  } as any);
  pool.on("error", e => console.error("[db] idle client error", e.message));   // e.g. pooler restart — pg reconnects on next use
  (pool as any).kocSchema = schema;
  return pool;
}

/** Schema the pool was created with ("" = default). */
export const poolSchema = (db: Pool): string => (db as any).kocSchema || "";

/** Run fn inside a transaction; rolls back on any error. */
export async function tx<T>(db: Pool, fn: (c: PoolClient) => Promise<T>): Promise<T> {
  const c = await db.connect();
  try {
    await c.query("begin");
    const r = await fn(c);
    await c.query("commit");
    return r;
  } catch (e) {
    await c.query("rollback").catch(() => undefined);
    throw e;
  } finally {
    c.release();
  }
}
