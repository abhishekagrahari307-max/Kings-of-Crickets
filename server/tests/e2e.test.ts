// End-to-end: real PostgreSQL (embedded), real HTTP + WebSocket server, fake Phase 1 Supabase.
// Covers migration (idempotent), ledger, authoritative vs-AI match, anti-cheat timing clamp, private 1v1 room,
// turn enforcement, reconnect/resume, tour fee + lock, and seed-based result verification of every finished match.
import { test, before, after } from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import path from "node:path";
import fs from "node:fs";
import { AddressInfo } from "node:net";
import express from "express";
import { Pool } from "pg";
import WebSocket from "ws";
import { createApp } from "../src/app";
import { migrate } from "../src/db/migrate";
import { Config } from "../src/config";
import { LedgerService } from "../src/modules/economy/ledger.service";
import { verifyMatch } from "../src/modules/match/replay";
import { levelUp } from "../src/modules/match/match.service";
import * as R from "../src/modules/rules/rules";

// embedded-postgres is ESM-only; keep a real dynamic import (tsc would turn `import()` into require under CommonJS)
const esmImport = new Function("s", "return import(s)") as (s: string) => Promise<any>;

const ANON = "anon-test-key", SERVICE = "service-test-key";
const ALICE = "11111111-1111-4111-8111-111111111111", BOB = "22222222-2222-4222-8222-222222222222";
let pg: any, db: Pool, p1Server: http.Server, sys: ReturnType<typeof createApp>, base = "", wsBase = "";
const p1Calls: { path: string; apikey: string }[] = [];

function fakeP1() {
  const app = express(); app.use(express.json());
  const users: Record<string, any> = {
    "tok-alice": { id: ALICE, email: "alice@players.kingsofcricket.app", user_metadata: { username: "alice" } },
    "tok-bob": { id: BOB, email: "bob@players.kingsofcricket.app", user_metadata: { username: "bob" } },
  };
  const bearer = (req: any) => String(req.headers.authorization || "").replace("Bearer ", "");
  app.use((req, _res, next) => { p1Calls.push({ path: req.path, apikey: String(req.headers.apikey) }); next(); });
  app.get("/auth/v1/user", (req, res) => { const u = users[bearer(req)]; u ? res.json(u) : res.status(401).json({ msg: "bad jwt" }); });
  app.post("/auth/v1/token", (req, res) => {
    if (req.headers.apikey !== ANON) return res.status(401).json({ error: "sign-in must use the anon key" });
    if (req.body.email === "alice@players.kingsofcricket.app" && req.body.password === "secret1") return res.json({ access_token: "tok-alice", user: users["tok-alice"] });
    res.status(400).json({ error: "invalid_grant" });
  });
  const starters = R.STARTERS;
  app.post("/rest/v1/rpc/get_me", (req, res) => {
    if (bearer(req) !== "tok-alice") return res.status(401).json({});
    res.json({ id: ALICE, username: "alice", level: 3, xp: 40, coins: 1500, gems: 50, rp: null, lineup: starters, tours: { mumbai: 2 },
      cards: starters.map(k => ({ key: k, level: 2 })).concat([{ key: "c999", level: 1 }]) });
  });
  app.get("/rest/v1/profiles", (req, res) => {
    if (req.headers.apikey !== SERVICE) return res.status(401).json([]);
    res.json([{ id: BOB, username: "bob", level: 1, xp: 0, coins: 900, gems: 5, rp: 30, lineup: [], tours: {} }]);
  });
  app.get("/rest/v1/cards", (req, res) => {
    if (req.headers.apikey !== SERVICE || req.query.owner !== `eq.${BOB}`) return res.status(401).json([]);
    res.json(starters.map(k => ({ card_key: k, level: 1 })));
  });
  return app;
}

const cfg = (p1Url: string, service = ""): Config => ({ port: 0, databaseUrl: "", p1Url, p1AnonKey: ANON, p1ServiceRoleKey: service, rulesetVersion: "p1-2.0.1", corsOrigins: [] });

before(async () => { try { await setup(); } catch (e) { console.error("[setup]", e); throw e; } }, { timeout: 120_000 });

async function setup() {
  const dir = path.join(process.env.HOME || "/tmp", ".cache", "koc-test-pg");
  fs.rmSync(dir, { recursive: true, force: true });
  const EmbeddedPostgres = (await esmImport("embedded-postgres")).default;
  pg = new EmbeddedPostgres({ databaseDir: dir, user: "postgres", password: "postgres", port: 54329, persistent: false, initdbFlags: ["--locale=C.UTF-8", "--lc-messages=C", "--encoding=UTF8"], onLog: (m: unknown) => process.env.PG_LOG && console.error("[pglog]", String(m)), onError: (e: unknown) => console.error("[pg]", String(e)) });
  await pg.initialise(); await pg.start();
  await pg.createDatabase("koc");
  db = new Pool({ connectionString: "postgres://postgres:postgres@127.0.0.1:54329/koc" });
  await migrate(db, path.join(__dirname, "../../migrations"), () => undefined);
  p1Server = http.createServer(fakeP1()).listen(0);
  const p1Url = `http://127.0.0.1:${(p1Server.address() as AddressInfo).port}`;
  sys = createApp(cfg(p1Url, ""), db, { timings: { runupMs: 15, resultPauseMs: 15, leaveGraceMs: 30, bowlTimeoutMs: 400, disconnectMs: 4000 } });
  await new Promise<void>(r => sys.server.listen(0, "127.0.0.1", () => r()));
  const port = (sys.server.address() as AddressInfo).port;
  base = `http://127.0.0.1:${port}`; wsBase = `ws://127.0.0.1:${port}/v1/ws`;
  (globalThis as any).__p1Url = p1Url;
}

after(async () => {
  sys?.ws.close(); sys?.server.close(); p1Server?.close();
  await db?.end(); await pg?.stop();
});

// ---------------- helpers ----------------
async function post(p: string, body: any, headers: Record<string, string> = {}) {
  const r = await fetch(base + p, { method: "POST", headers: { "content-type": "application/json", ...headers }, body: JSON.stringify(body) });
  return { status: r.status, body: await r.json() as any };
}

class Bot {
  ws!: WebSocket; msgs: any[] = []; waiters: { pred: (m: any) => boolean; res: (m: any) => void }[] = [];
  side = 0; matchId = ""; cheatOnce = false; cheated: number | null = null; leaveAll = false;
  constructor(public token: string, public name: string) {}
  connect(withToken = true) {
    this.ws = new WebSocket(withToken ? `${wsBase}?token=${this.token}` : wsBase);
    this.ws.on("message", raw => { const m = JSON.parse(raw.toString()); this.msgs.push(m); this.onMsg(m); this.waiters = this.waiters.filter(w => (w.pred(m) ? (w.res(m), false) : true)); });
    return new Promise<void>(r => this.ws.on("open", () => r()));
  }
  wait(pred: (m: any) => boolean, ms = 60_000): Promise<any> {
    const hit = this.msgs.find(pred); if (hit) return Promise.resolve(hit);
    return new Promise((res, rej) => { const t = setTimeout(() => rej(new Error(`${this.name}: timeout`)), ms); this.waiters.push({ pred, res: m => { clearTimeout(t); res(m); } }); });
  }
  send(m: any) { this.ws.send(JSON.stringify(m)); }
  onMsg(m: any) {
    if (m.type === "MATCH_STARTED" || m.type === "RESUMED") { this.side = m.you; this.matchId = m.matchId; }
    if (m.type === "AWAIT_BOWL" && m.bowlerSide === this.side)
      this.send({ type: "BOWL_ACTION", matchId: m.matchId, line: R.pick(Math.random, R.LINES), length: R.pick(Math.random, R.LENGTHS), pace: "fast", variation: "swing", field: "attack" });
    if (m.type === "BALL_RELEASED" && !m.delivery.extra && this.side && this.batting(m) && !this.leaveAll) {
      if (this.cheatOnce) {             // claims a perfect p=1.0 instantly at release
        this.cheatOnce = false; this.cheated = m.seq;
        this.send({ type: "BAT_ACTION", matchId: m.matchId, shot: "loft", p: 1.0, frontFoot: true, power: true });
      } else setTimeout(() => this.send({ type: "BAT_ACTION", matchId: m.matchId, shot: R.pick(Math.random, R.SHOTS), p: 0.95 + Math.random() * 0.1, frontFoot: Math.random() < .5, power: false }), m.durationMs * 0.97);
    }
  }
  lastSnapshotBatSide = 0;
  batting(_m: any) { const snap = [...this.msgs].reverse().find(x => x.snapshot)?.snapshot; return snap && snap.batSide === this.side; }
}

async function verifyStored(matchId: string) {
  const m = (await db.query("select * from matches where id = $1", [matchId])).rows[0];
  const players = (await db.query("select * from match_players where match_id = $1 order by side", [matchId])).rows;
  const events = (await db.query("select seq, type, payload from match_events where match_id = $1 order by seq", [matchId])).rows;
  const side = (p: any) => ({ name: p.team_name, short: "X", userId: p.user_id, players: p.lineup.map((c: any) => R.cardToPlayer(c.key, c.level)) });
  return { m, events, v: verifyMatch({ seed: Number(m.seed), mode: m.mode, overs: m.overs, difficulty: m.difficulty, side1: side(players[0]), side2: side(players[1]), events }) };
}

// ---------------- tests ----------------
test("level-up matches Phase 1 add_xp (150 + level*100, +10 gems each)", () => {
  assert.deepEqual(levelUp(1, 249), { level: 1, xp: 249, ups: 0 });
  assert.deepEqual(levelUp(1, 250), { level: 2, xp: 0, ups: 1 });
  assert.deepEqual(levelUp(1, 250 + 350 + 10), { level: 3, xp: 10, ups: 2 });
});

test("GET /v1/config lists the 10 tours with unlock/overs/ai", async () => {
  const r = await (await fetch(base + "/v1/config")).json() as any;
  assert.equal(r.tours.length, 10);
  assert.ok(r.tours.every((t: any) => t.unlock >= 1 && t.overs >= 1 && t.ai > 0));
  assert.equal(r.wsPath, "/v1/ws");
});

test("ledger: idempotent, never negative, audit clean", async () => {
  const u = (await db.query("insert into users(username) values ('ledgertest') returning id")).rows[0].id;
  const L = new LedgerService(db);
  const a = await L.apply({ userId: u, currency: "coins", amount: 500, reason: "test", idempotencyKey: "t:1" });
  const b = await L.apply({ userId: u, currency: "coins", amount: 500, reason: "test", idempotencyKey: "t:1" });
  assert.equal(a.balanceAfter, 500); assert.equal(b.duplicate, true); assert.equal(b.balanceAfter, 500);
  await assert.rejects(L.apply({ userId: u, currency: "coins", amount: -501, reason: "spend", idempotencyKey: "t:2" }), /insufficient_coins/);
  await assert.rejects(L.apply({ userId: u, currency: "coins", amount: 7, reason: "x", idempotencyKey: "t:1" }), /idempotency/);
  // 20 concurrent identical requests pay exactly once
  await Promise.all(Array.from({ length: 20 }, () => L.apply({ userId: u, currency: "gems", amount: 10, reason: "race", idempotencyKey: "t:race" })));
  assert.equal((await L.balances(u)).gems, 10);
  assert.deepEqual(await L.audit(), []);
});

test("migrate-p1: username/password uses ANON key, imports once, rp defaults to 0", async () => {
  const bad = await post("/v1/auth/migrate-p1", { username: "alice", password: "nope" });
  assert.equal(bad.status, 401);
  const r1 = await post("/v1/auth/migrate-p1", { username: "alice", password: "secret1" });
  assert.equal(r1.status, 200, JSON.stringify(r1.body));
  assert.equal(r1.body.migrated, true);
  assert.equal(r1.body.imported.cards, 11, "unknown card c999 skipped");
  const r2 = await post("/v1/auth/migrate-p1", {}, { authorization: "Bearer tok-alice" });
  assert.equal(r2.body.migrated, false); assert.equal(r2.body.userId, r1.body.userId);
  const me = await (await fetch(base + "/v1/me", { headers: { authorization: "Bearer tok-alice" } })).json() as any;
  assert.equal(me.wallet.coins, 1500); assert.equal(me.wallet.gems, 50);
  assert.equal(me.profile.rp, 0); assert.equal(me.profile.level, 3);
  assert.equal(me.cards.length, 11); assert.equal(me.tours[0].wins, 2);
  assert.ok(p1Calls.filter(c => c.path === "/auth/v1/token").every(c => c.apikey === ANON), "service role never used for sign-in");
});

test("migrate-p1: service-role path reads cards.owner/card_key/level", async () => {
  const sys2 = createApp(cfg((globalThis as any).__p1Url, SERVICE), db);
  await new Promise<void>(r => sys2.server.listen(0, "127.0.0.1", () => r()));
  const r = await fetch(`http://127.0.0.1:${(sys2.server.address() as AddressInfo).port}/v1/auth/migrate-p1`, { method: "POST", headers: { authorization: "Bearer tok-bob", "content-type": "application/json" }, body: "{}" });
  const body = await r.json() as any;
  sys2.ws.close(); sys2.server.close();
  assert.equal(r.status, 200, JSON.stringify(body));
  assert.equal(body.imported.cards, 11); assert.equal(body.imported.coins, 900);
  const rp = (await db.query("select p.rp from profiles p join users u on u.id = p.user_id where u.p1_legacy_user_id = $1", [BOB])).rows[0].rp;
  assert.equal(rp, 30);
});

test("ws: rejects bad tokens and unauthenticated actions", async () => {
  const b = new Bot("tok-evil", "evil"); await b.connect();
  const e = await b.wait(m => m.type === "ERROR");
  assert.equal(e.code, "invalid_token");
  const c = new Bot("x", "anon"); await c.connect(false);
  c.send({ type: "JOIN_MATCH", mode: "quick" });
  assert.equal((await c.wait(m => m.type === "ERROR")).code, "unauthenticated");
  c.ws.close();
});

test("ws: authoritative quick match vs AI — cheat clamped, persisted, rewarded once, replay-verified", async () => {
  const a = new Bot("tok-alice", "alice"); a.cheatOnce = true;
  await a.connect();
  await a.wait(m => m.type === "AUTH_OK");
  a.send({ type: "JOIN_MATCH", mode: "quick", overs: 1, difficulty: "hard" });
  const started = await a.wait(m => m.type === "MATCH_STARTED");
  assert.equal(started.sides[1].ai, true);
  assert.equal(started.seed, undefined, "seed must stay secret during the match");
  const end = await a.wait(m => m.type === "MATCH_END", 120_000);
  const events = a.msgs.filter(m => m.type === "CANONICAL_EVENT");
  assert.ok(events.length >= 6);
  for (let i = 1; i < events.length; i++) assert.ok(events[i].seq > events[i - 1].seq);
  assert.notEqual(a.cheated, null, "cheat attempt was exercised");
  const ev = events.find(e => e.seq === a.cheated);
  assert.ok(ev, "cheat ball resolved");
  assert.equal(ev.timing, "vearly", "p=1.0 sent at release must be clamped to the server clock");
  const { m, events: stored, v } = await verifyStored(started.matchId);
  assert.equal(m.status, "completed");
  assert.equal(stored.filter((e: any) => e.type === "BALL").length, events.length);
  assert.ok(v.ok, v.mismatch);
  assert.equal(Number(m.seed), end.seed);
  const coins = (end.rewards as any).coins;
  assert.ok([100, 30, 60].includes(coins));
  const me = await (await fetch(base + "/v1/me", { headers: { authorization: "Bearer tok-alice" } })).json() as any;
  assert.equal(me.wallet.coins, 1500 + coins);
  assert.equal(me.profile.matches, 1);
  assert.deepEqual(await sys.ledger.audit(), []);
  a.send({ type: "LEAVE" }); a.ws.close();
});

test("ws: tour lock + entry fee charged through the ledger", async () => {
  const a = new Bot("tok-alice", "alice2"); await a.connect(); await a.wait(m => m.type === "AUTH_OK");
  const tours = (await db.query("select id, unlock, fee from tours order by sort")).rows;
  const locked = tours.find((t: any) => t.unlock > 3);
  a.send({ type: "JOIN_MATCH", mode: "tour", stadium: locked.id });
  assert.equal((await a.wait(m => m.type === "ERROR")).code, "stadium_locked");
  const before = (await sys.ledger.balances((await sys.auth.findByP1(ALICE))!.id)).coins;
  const open = tours.find((t: any) => t.unlock <= 3 && t.fee > 0) || tours[0];
  a.leaveAll = true;    // just let balls go by
  a.send({ type: "JOIN_MATCH", mode: "tour", stadium: open.id });
  const st = await a.wait(m => m.type === "MATCH_STARTED");
  const after = (await sys.ledger.balances((await sys.auth.findByP1(ALICE))!.id)).coins;
  assert.equal(after, before - open.fee);
  const fee = (await db.query("select amount from wallet_transactions where ref_id = $1 and reason = 'match_fee'", [st.matchId])).rows;
  assert.equal(fee.length, 1); assert.equal(Number(fee[0].amount), -open.fee);
  a.ws.close();   // abandon: no reward, room finishes after disconnect timeout
});

test("ws: private 1v1 room — turn enforcement, resume after disconnect, both see identical results", async () => {
  // wait for alice's abandoned tour match to be closed by the disconnect timer
  await new Promise(r => setTimeout(r, 4500));
  const a = new Bot("tok-alice", "alice3"), b = new Bot("tok-bob", "bob");
  await a.connect(); await b.connect();
  await a.wait(m => m.type === "AUTH_OK"); await b.wait(m => m.type === "AUTH_OK");
  a.send({ type: "JOIN_MATCH", mode: "private", roomCode: "KING1", overs: 1 });
  await a.wait(m => m.type === "WAITING_FOR_OPPONENT");
  b.send({ type: "JOIN_MATCH", mode: "private", roomCode: "KING1" });
  const sa = await a.wait(m => m.type === "MATCH_STARTED"), sb = await b.wait(m => m.type === "MATCH_STARTED");
  assert.equal(sa.matchId, sb.matchId); assert.notEqual(sa.you, sb.you);
  // whoever is bowling first cannot bat
  const firstBowl = await a.wait(m => m.type === "AWAIT_BOWL");
  const bowlerBot = firstBowl.bowlerSide === a.side ? a : b;
  bowlerBot.send({ type: "BAT_ACTION", matchId: sa.matchId, shot: "loft", p: 1 });
  assert.equal((await bowlerBot.wait(m => m.type === "ERROR" && m.code === "not_your_turn")).code, "not_your_turn");
  // batter drops and reconnects mid-match
  const batterBot = bowlerBot === a ? b : a;
  await batterBot.wait(m => m.type === "CANONICAL_EVENT");
  batterBot.ws.close();
  await new Promise(r => setTimeout(r, 300));
  const again = new Bot(batterBot.token, batterBot.name + "-re"); await again.connect();
  const ok = await again.wait(m => m.type === "AUTH_OK");
  assert.equal(ok.activeMatchId, sa.matchId);
  again.send({ type: "RESUME" });
  const resumed = await again.wait(m => m.type === "RESUMED");
  assert.equal(resumed.you, batterBot.side);
  const endA = await (bowlerBot).wait(m => m.type === "MATCH_END", 120_000);
  const endB = await again.wait(m => m.type === "MATCH_END", 120_000);
  assert.equal(endA.winnerSide, endB.winnerSide);
  if (endA.winnerSide) assert.notEqual(endA.result, endB.result);
  assert.equal((endA.rewards as any).coins, 0, "friend matches pay XP only");
  const { v } = await verifyStored(sa.matchId);
  assert.ok(v.ok, v.mismatch);
  a.ws.close(); b.ws.close(); again.ws.close();
});
