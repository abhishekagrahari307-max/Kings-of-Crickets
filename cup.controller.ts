// Kings of Cricket — /v1/cup routes. The matches themselves are played over WS: { type: "JOIN_MATCH", mode: "cup" }.
//   GET  /v1/cup           active (or last) cup with the full bracket, titles, rules
//   POST /v1/cup/start     new 8-team cup (409 cup_active)
//   POST /v1/cup/forfeit   give up the active cup (409 cup_match_in_progress while its match runs)
//   GET  /v1/cup/next      the next opponent (404 no_active_cup)
import { Router } from "express";
import { AuthService } from "../auth/auth.service";
import { RateLimiter, h, limit, requireUser } from "../../http/common";
import { CupService } from "./cup.service";

export function cupRouter(auth: AuthService, cups: CupService) {
  const r = Router();
  const writes = new RateLimiter(20, 60_000);
  r.use(requireUser(auth));
  r.get("/", h(async (req, res) => { res.json(await cups.current(req.user.id)); }));
  r.get("/next", h(async (req, res) => { res.json(await cups.nextOpponent(req.user.id)); }));
  r.post("/start", limit(writes, q => q.user.id), h(async (req, res) => { res.status(201).json(await cups.start(req.user.id)); }));
  r.post("/forfeit", limit(writes, q => q.user.id), h(async (req, res) => { res.json(await cups.forfeit(req.user.id)); }));
  return r;
}
