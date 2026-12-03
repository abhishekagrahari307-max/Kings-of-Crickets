// Kings of Cricket — /v1/league routes + admin season control.
//   GET  /v1/league            season (ends/time left), leagues with season rewards, my standing, top 100
//   GET  /v1/league/history    my past season results/rewards
//   POST /v1/admin/seasons/close-now   header x-admin-token: $ADMIN_TOKEN   (only exists when ADMIN_TOKEN is set)
import crypto from "node:crypto";
import { Router } from "express";
import { AuthService } from "../auth/auth.service";
import { AppError, h, requireUser } from "../../http/common";
import { SeasonService } from "./season.service";

export function leagueRouter(auth: AuthService, seasons: SeasonService) {
  const r = Router();
  r.use(requireUser(auth));
  r.get("/", h(async (req, res) => { res.json(await seasons.overview(req.user.id)); }));
  r.get("/history", h(async (req, res) => { res.json({ seasons: await seasons.history(req.user.id) }); }));
  return r;
}

export function adminRouter(adminToken: string, seasons: SeasonService) {
  const r = Router();
  const expected = Buffer.from(adminToken);
  r.use((req, _res, next) => {
    const got = Buffer.from(String(req.headers["x-admin-token"] || ""));
    const ok = got.length === expected.length && crypto.timingSafeEqual(got, expected);
    next(ok ? undefined : new AppError("forbidden", 403));
  });
  r.post("/seasons/close-now", h(async (_req, res) => { res.json({ closed: await seasons.closeNow(), current: await seasons.current() }); }));
  return r;
}
