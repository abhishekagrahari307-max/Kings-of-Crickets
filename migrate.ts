// Applies migrations/*.sql in order, once each (tracked in schema_migrations).
import fs from "node:fs";
import path from "node:path";
import { Pool } from "pg";
import { createPool, poolSchema } from "./pool";

export async function migrate(db: Pool, dir = path.join(__dirname, "../../../migrations"), log = console.log) {
  const schema = poolSchema(db);
  if (schema) {
    // must exist before anything is created: with a missing schema Postgres would have nowhere to put the tables
    await db.query(`create schema if not exists "${schema}"`);
    const r = await db.query("select current_schema() as s");
    if (r.rows[0].s !== schema) throw new Error(`[migrate] search_path is "${r.rows[0].s}", expected "${schema}"`);
    log(`[migrate] using schema "${schema}"`);
  }
  await db.query("create table if not exists schema_migrations (name text primary key, applied_at timestamptz not null default now())");
  const done = new Set((await db.query("select name from schema_migrations")).rows.map(r => r.name));
  for (const f of fs.readdirSync(dir).filter(f => f.endsWith(".sql")).sort()) {
    if (done.has(f)) continue;
    const sql = fs.readFileSync(path.join(dir, f), "utf8");
    // one transaction per file: the SQL and its schema_migrations row commit together (or not at all),
    // and a lock stops two booting instances from applying the same file twice
    const c = await db.connect();
    try {
      await c.query("begin");
      await c.query("select pg_advisory_xact_lock(727001)");
      const again = await c.query("select 1 from schema_migrations where name = $1", [f]);
      if (!again.rowCount) {
        await c.query(sql);
        await c.query("insert into schema_migrations(name) values ($1)", [f]);
        log(`[migrate] applied ${f}`);
      }
      await c.query("commit");
    } catch (e) {
      await c.query("rollback").catch(() => undefined);
      throw new Error(`[migrate] ${f} failed: ${(e as Error).message}`);
    } finally { c.release(); }
  }
}

if (require.main === module) {
  const url = process.env.DATABASE_URL;
  if (!url) { console.error("DATABASE_URL missing"); process.exit(1); }
  const db = createPool(url, { schema: process.env.DB_SCHEMA, max: 2 });
  migrate(db).then(() => db.end()).catch(e => { console.error(e); process.exit(1); });
}
