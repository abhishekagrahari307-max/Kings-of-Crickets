// Test harness: embedded PostgreSQL + fake Phase 1 Supabase (dynamic users) + the real app + a WS bot.
import http from "node:http";
import path from "node:path";
import fs from "node:fs";
import { AddressInfo } from "node:net";
import crypto from "node:crypto";
import express from "express";
import { Pool } from "pg";
import WebSocket from "ws";
import { createApp } from "../../src/app";
import { migrate } from "../../src/db/migrate";
import { Config } from "../../src/config";
import { Timings } from "../../src/modules/match/matchRoom";
import * as R from "../../src/modules/rules/rules";

const esmImport = new Function("s", "return import(s)") as (s: string) => Promise<any>;
export const ANON = "anon-test-key";

export interface FakeUser { username: string; coins?: number; gems?: number; level?: number; rp?: number; }

export interface Stack {
  db: Pool; sys: ReturnType<typeof createApp>; base: string; wsBase: string;
  /** Register a Phase 1 user; returns the bearer token. */
  user(u: FakeUser): string;
  api(method: string, p: string, token?: string, body?: unknown, headers?: Record<string, string>): Promise<{ status: number; body: any }>;
  stop(): Promise<void>;
}

export async function startStack(o: { pgPort: number; timings?: Partial<Timings>; adminToken?: string }): Promise<Stack> {
  const dir = path.join(process.env.HOME || "/tmp", ".cache", `koc-test-pg-${o.pgPort}`);
  fs.rmSync(dir, { recursive: true, force: true });
  const EmbeddedPostgres = (await esmImport("embedded-postgres")).default;
  const pg = new EmbeddedPostgres({
    databaseDir: dir, user: "postgres", password: "postgres", port: o.pgPort, persistent: false,
    initdbFlags: ["--locale=C.UTF-8", "--lc-messages=C", "--encoding=UTF8"], onLog: () => undefined,
    onError: (e: unknown) => process.env.PG_LOG && console.error("[pg]", String(e)),
  });
  await pg.initialise(); await pg.start(); await pg.createDatabase("koc");
  const db = new Pool({ connectionString: `postgres://postgres:postgres@127.0.0.1:${o.pgPort}/koc`, max: 20 });
  await migrate(db, path.join(__dirname, "../../../migrations"), () => undefined);

  // ---- fake Phase 1 ----
  const users = new Map<string, FakeUser & { id: string }>();
  const p1 = express(); p1.use(express.json());
  const bearer = (req: any) => String(req.headers.authorization || "").replace("Bearer ", "");
  p1.get("/auth/v1/user", (req, res) => {
    const u = users.get(bearer(req));
    u ? res.json({ id: u.id, email: `${u.username}@players.kingsofcricket.app`, user_metadata: { username: u.username } }) : res.status(401).json({ msg: "bad jwt" });
  });
  p1.post("/rest/v1/rpc/get_me", (req, res) => {
    const u = users.get(bearer(req)); if (!u) return res.status(401).json({});
    res.json({ id: u.id, username: u.username, level: u.level ?? 1, xp: 0, coins: u.coins ?? 1500, gems: u.gems ?? 50, rp: u.rp ?? 0,
      lineup: R.STARTERS, tours: {}, cards: R.STARTERS.map(k => ({ key: k, level: 1 })) });
  });
  const p1Server = http.createServer(p1).listen(0);
  const p1Url = `http://127.0.0.1:${(p1Server.address() as AddressInfo).port}`;

  const cfg: Config = { port: 0, databaseUrl: "", p1Url, p1AnonKey: ANON, p1ServiceRoleKey: "", rulesetVersion: "p1-2.0.1", corsOrigins: [], adminToken: o.adminToken, seasonScheduler: false };
  const sys = createApp(cfg, db, { timings: { runupMs: 10, resultPauseMs: 10, leaveGraceMs: 30, bowlTimeoutMs: 400, disconnectMs: 1500, ...(o.timings || {}) } });
  await new Promise<void>(r => sys.server.listen(0, "127.0.0.1", () => r()));
  const port = (sys.server.address() as AddressInfo).port;
  const base = `http://127.0.0.1:${port}`;

  return {
    db, sys, base, wsBase: `ws://127.0.0.1:${port}/v1/ws`,
    user(u) { const token = "tok-" + u.username; users.set(token, { ...u, id: crypto.randomUUID() }); return token; },
    async api(method, p, token, body, headers = {}) {
      const r = await fetch(base + p, {
        method, headers: { "content-type": "application/json", ...(token ? { authorization: `Bearer ${token}` } : {}), ...headers },
        body: body === undefined ? undefined : JSON.stringify(body),
      });
      return { status: r.status, body: await r.json().catch(() => null) };
    },
    async stop() {
      sys.seasons.stopScheduler(); sys.ws.close(); sys.server.close(); p1Server.close();
      await db.end(); await pg.stop();
    },
  };
}

/** Honest WS client that plays every ball it is asked to (bowls random deliveries, swings near-perfectly). */
export class Bot {
  ws!: WebSocket; msgs: any[] = []; side = 0; matchId = "";
  private waiters: { pred: (m: any) => boolean; res: (m: any) => void }[] = [];
  constructor(public stack: Stack, public token: string, public name: string, public autoplay = true) {}
  async connect() {
    this.ws = new WebSocket(`${this.stack.wsBase}?token=${this.token}`);
    this.ws.on("message", raw => {
      const m = JSON.parse(raw.toString()); this.msgs.push(m); this.onMsg(m);
      this.waiters = this.waiters.filter(w => (w.pred(m) ? (w.res(m), false) : true));
    });
    await new Promise<void>(r => this.ws.on("open", () => r()));
    await this.wait(m => m.type === "AUTH_OK");
    return this;
  }
  wait(pred: (m: any) => boolean, ms = 90_000): Promise<any> {
    const hit = this.msgs.find(pred); if (hit) return Promise.resolve(hit);
    return new Promise((res, rej) => {
      const t = setTimeout(() => rej(new Error(`${this.name}: timeout waiting`)), ms);
      this.waiters.push({ pred, res: m => { clearTimeout(t); res(m); } });
    });
  }
  send(m: any) { this.ws.send(JSON.stringify(m)); }
  close() { this.ws.close(); }
  private batting() { const snap = [...this.msgs].reverse().find(x => x.snapshot)?.snapshot; return snap && snap.batSide === this.side; }
  private onMsg(m: any) {
    if (m.type === "MATCH_STARTED" || m.type === "RESUMED") { this.side = m.you; this.matchId = m.matchId; }
    if (!this.autoplay) return;
    if (m.type === "AWAIT_BOWL" && m.bowlerSide === this.side)
      this.send({ type: "BOWL_ACTION", matchId: m.matchId, line: R.pick(Math.random, R.LINES), length: R.pick(Math.random, R.LENGTHS), pace: "fast", variation: "swing", field: "attack" });
    if (m.type === "BALL_RELEASED" && !m.delivery.extra && this.side && this.batting())
      setTimeout(() => this.send({ type: "BAT_ACTION", matchId: m.matchId, shot: R.pick(Math.random, R.SHOTS), p: 0.97, frontFoot: true, power: false }), m.durationMs * 0.97);
  }
}
