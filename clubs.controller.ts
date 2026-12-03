// Kings of Cricket — /v1/clubs routes (Bearer = Phase 1 access token). Realtime chat arrives over WS as CLUB_MESSAGE.
//   GET    /v1/clubs?q=               top 50 clubs (search by name/tag)
//   GET    /v1/clubs/mine             my club + members (404 not_in_club)
//   GET    /v1/clubs/:id              one club + members
//   POST   /v1/clubs                  { name, tag?, logo?, description? }   costs 1000 coins (P1)
//   PATCH  /v1/clubs/mine             { description?, logo?, isOpen?, minLevel? }   owner/admin
//   POST   /v1/clubs/:id/join
//   POST   /v1/clubs/leave
//   POST   /v1/clubs/members/:userId/role   { role: "admin" | "member" | "owner" }   owner only
//   POST   /v1/clubs/members/:userId/kick                                         owner, or admin → member
//   GET    /v1/clubs/mine/messages?before=&limit=
//   POST   /v1/clubs/mine/messages    { body }   max 200 chars, 3 per 10 s (P1)
import { Router } from "express";
import { AuthService } from "../auth/auth.service";
import { AppError, RateLimiter, h, limit, requireUser } from "../../http/common";
import { ClubsService } from "./clubs.service";

export function clubsRouter(auth: AuthService, clubs: ClubsService) {
  const r = Router();
  const writes = new RateLimiter(30, 60_000);          // membership/admin actions per user per minute
  r.use(requireUser(auth));

  r.get("/", h(async (req, res) => { res.json({ clubs: await clubs.list(String(req.query.q ?? "")) }); }));
  r.get("/mine", h(async (req, res) => {
    const m = await clubs.membership(req.user.id);
    if (!m) throw new AppError("not_in_club", 404);
    res.json({ ...(await clubs.get(m.clubId)), myRole: m.role });
  }));
  r.get("/mine/messages", h(async (req, res) => { res.json(await clubs.messages(req.user.id, req.query.before, req.query.limit)); }));
  r.post("/mine/messages", h(async (req, res) => { res.status(201).json({ message: await clubs.send(req.user.id, req.body?.body) }); }));
  r.patch("/mine", limit(writes, q => q.user.id), h(async (req, res) => { res.json(await clubs.update(req.user.id, req.body || {})); }));
  r.post("/", limit(writes, q => q.user.id), h(async (req, res) => { res.status(201).json(await clubs.create(req.user.id, req.body || {})); }));
  r.post("/leave", limit(writes, q => q.user.id), h(async (req, res) => { res.json(await clubs.leave(req.user.id)); }));
  r.post("/members/:userId/role", limit(writes, q => q.user.id), h(async (req, res) => { res.json(await clubs.setRole(req.user.id, req.params.userId, req.body?.role)); }));
  r.post("/members/:userId/kick", limit(writes, q => q.user.id), h(async (req, res) => { res.json(await clubs.kick(req.user.id, req.params.userId)); }));
  r.get("/:id", h(async (req, res) => { res.json(await clubs.get(req.params.id)); }));
  r.post("/:id/join", limit(writes, q => q.user.id), h(async (req, res) => { res.json(await clubs.join(req.user.id, req.params.id)); }));
  return r;
}
