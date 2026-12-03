// Kings of Cricket — HTTP app + WebSocket wiring (index.ts just starts it).
import http from "node:http";
import express from "express";
import { Pool } from "pg";
import { Config } from "./config";
import { LedgerService } from "./modules/economy/ledger.service";
import { P1Client, P1Error } from "./modules/auth/p1.client";
import { AuthService } from "./modules/auth/auth.service";
import { migrateP1Controller } from "./modules/auth/migrateP1.controller";
import { MatchService } from "./modules/match/match.service";
import { WsGateway } from "./modules/match/ws.gateway";
import { Timings } from "./modules/match/matchRoom";
import * as R from "./modules/rules/rules";
import gamedata from "./data/gamedata.json";
import { ClubsService, Notifier } from "./modules/clubs/clubs.service";
import { clubsRouter } from "./modules/clubs/clubs.controller";
import { CupService } from "./modules/cup/cup.service";
import { cupRouter } from "./modules/cup/cup.controller";
import { SeasonService } from "./modules/league/season.service";
import { adminRouter, leagueRouter } from "./modules/league/league.controller";
import { errorHandler } from "./http/common";
import { CLUB_RULES, CUP, LEAGUES, RANKED, SEASON_REWARDS } from "./modules/rules/progression";

export function createApp(cfg: Config, db: Pool, opts: { fetchImpl?: typeof fetch; timings?: Partial<Timings> } = {}) {
  const ledger = new LedgerService(db);
  const p1 = new P1Client(cfg, opts.fetchImpl);
  const auth = new AuthService(db, p1, ledger);
  const cups = new CupService(db, ledger);
  const matches = new MatchService(db, ledger, cfg.rulesetVersion, cups);
  let gateway: WsGateway | null = null;                       // created below; services push through it lazily
  const notifier = (): Notifier => gateway ?? { toUsers: () => undefined, toAll: () => undefined };
  const clubs = new ClubsService(db, ledger, notifier);
  const seasons = new SeasonService(db, ledger, notifier);

  const app = express();
  app.disable("x-powered-by");
  app.set("trust proxy", 1);
  app.use(express.json({ limit: "16kb" }));
  app.use((req, res, next) => {
    const origin = req.headers.origin;
    if (origin && cfg.corsOrigins.includes(origin)) {
      res.setHeader("access-control-allow-origin", origin);
      res.setHeader("access-control-allow-headers", "authorization, content-type");
      res.setHeader("access-control-allow-methods", "GET, POST, PATCH, OPTIONS");
    }
    if (req.method === "OPTIONS") return res.sendStatus(204);
    next();
  });

  app.get(["/health", "/v1/health"], async (_req, res) => {
    try { await db.query("select 1"); res.json({ ok: true }); } catch { res.status(503).json({ ok: false }); }
  });

  app.get("/v1/config", async (_req, res) => {
    const tours = (await db.query("select id, city, team, short, unlock, fee, reward, overs, ai, colors from tours order by sort")).rows;
    res.json({
      game: "Kings of Cricket", serverVersion: "0.3.0", ruleset: cfg.rulesetVersion, dataVersion: (gamedata as any).version,
      minClientVersion: "2.1.0", wsPath: "/v1/ws", serverTime: Date.now(),
      formats: [{ id: "f2", overs: 2 }, { id: "f5", overs: 5 }, { id: "f10", overs: 10 }, { id: "t10", overs: 10 }, { id: "t20", overs: 20 }, { id: "odi", overs: 50 }],
      timing: { autoLeaveP: R.AUTO_LEAVE_P, aiSwingP: R.AI_SWING_P },
      rewards: { quick: { win: 100, loss: 30, tie: 60 }, tourThreeWinGems: 50, practiceMax: 200 },
      tours,
      leagues: LEAGUES.map(l => ({ ...l, seasonReward: SEASON_REWARDS[l.id] })),
      ranked: RANKED, clubs: CLUB_RULES, cup: CUP,
      season: await seasons.current(),
      features: { authoritativeMatches: true, privateRooms: true, ranked: true, clubsApi: true, clubChat: true, kingsCup: true, seasons: true, explicitAbandon: true },
    });
  });

  app.post("/v1/auth/migrate-p1", migrateP1Controller(auth, p1));

  // Phase 2 profile/wallet/cards for the Unity client (Bearer = Phase 1 access token)
  app.get("/v1/me", async (req, res) => {
    try {
      const token = (req.headers.authorization || "").replace(/^Bearer\s+/i, "");
      const u = await auth.authenticate(token);
      const p = (await db.query("select * from profiles where user_id = $1", [u.id])).rows[0];
      const cards = (await db.query("select card_key as key, level from inventory_items where user_id = $1 order by card_key", [u.id])).rows;
      const tours = (await db.query("select tour_id, wins, played, completed from tour_progress where user_id = $1", [u.id])).rows;
      const club = (await db.query("select c.id, c.name, c.tag, c.logo, m.role from club_members m join clubs c on c.id = m.club_id where m.user_id = $1", [u.id])).rows[0] ?? null;
      res.json({ id: u.id, username: u.username, profile: p, wallet: await ledger.balances(u.id), cards, tours, club, league: await seasons.standing(u.id) });
    } catch (e: any) {
      if (e instanceof P1Error) return res.status(e.status).json({ error: e.code });
      console.error("[me]", e); res.status(500).json({ error: "server_error" });
    }
  });

  app.use("/v1/clubs", clubsRouter(auth, clubs));
  app.use("/v1/cup", cupRouter(auth, cups));
  app.use("/v1/league", leagueRouter(auth, seasons));
  if (cfg.adminToken) app.use("/v1/admin", adminRouter(cfg.adminToken, seasons));
  app.use((_req, res) => res.status(404).json({ error: "not_found" }));
  app.use(errorHandler);

  const server = http.createServer(app);
  const ws = new WsGateway(server, auth, matches, opts.timings, cups);
  gateway = ws;
  return { app, server, ws, ledger, auth, matches, clubs, cups, seasons };
}
