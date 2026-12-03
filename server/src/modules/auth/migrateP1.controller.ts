// POST /v1/auth/migrate-p1
//   Authorization: Bearer <Phase 1 access token>      (preferred — Unity already holds a P1 session)
//   or JSON { "username": "...", "password": "..." }  (signs in with the ANON key + synthetic P1 email)
// Idempotent: calling it again returns the same Phase 2 user without re-crediting coins/gems/cards.
import { Request, Response } from "express";
import { AuthService } from "./auth.service";
import { P1Client, P1Error } from "./p1.client";
import { LedgerError } from "../economy/ledger.service";

const hits = new Map<string, number[]>();
function rateLimited(ip: string, max = 10, windowMs = 60_000) {
  const now = Date.now();
  const arr = (hits.get(ip) || []).filter(t => now - t < windowMs);
  arr.push(now); hits.set(ip, arr);
  if (hits.size > 10_000) hits.clear();
  return arr.length > max;
}

export function migrateP1Controller(auth: AuthService, p1: P1Client) {
  return async (req: Request, res: Response) => {
    try {
      if (rateLimited(req.ip || "?")) return res.status(429).json({ error: "rate_limited" });
      let token = (req.headers.authorization || "").replace(/^Bearer\s+/i, "").trim();
      let user;
      if (token) user = await p1.verifyToken(token);
      else {
        const { username, password } = req.body || {};
        if (typeof username !== "string" || typeof password !== "string") return res.status(400).json({ error: "missing_credentials" });
        const s = await p1.signIn(username, password);
        token = s.accessToken; user = s.user;
      }
      const r = await auth.migrate(user, token);
      res.json({ userId: r.user.id, username: r.user.username, migrated: r.migrated, imported: { cards: r.cards, coins: r.coins, gems: r.gems } });
    } catch (e: any) {
      if (e instanceof P1Error) return res.status(e.status).json({ error: e.code });
      if (e instanceof LedgerError) return res.status(409).json({ error: e.code });
      console.error("[migrate-p1]", e);
      res.status(500).json({ error: "server_error" });
    }
  };
}
