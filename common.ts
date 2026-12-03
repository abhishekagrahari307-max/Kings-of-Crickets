// Kings of Cricket — shared HTTP helpers: typed errors, Bearer auth, async handlers, small in-memory rate limits.
import { NextFunction, Request, RequestHandler, Response } from "express";
import { AuthService, GameUser } from "../modules/auth/auth.service";
import { P1Error } from "../modules/auth/p1.client";
import { LedgerError } from "../modules/economy/ledger.service";

/** Expected, user-facing failure: `code` is stable and the clients translate it. */
export class AppError extends Error {
  constructor(public code: string, public status = 400) { super(code); }
}

export interface AuthedRequest extends Request { user: GameUser; }

/** Resolves the Phase 1 Bearer token to the Phase 2 user (auto-migrates on first use). */
export function requireUser(auth: AuthService): RequestHandler {
  return (req, _res, next) => {
    const token = (req.headers.authorization || "").replace(/^Bearer\s+/i, "").trim();
    if (!token) return next(new AppError("unauthenticated", 401));
    auth.authenticate(token).then(u => { (req as AuthedRequest).user = u; next(); }, next);
  };
}

/** Wrap an async route so thrown errors reach errorHandler. */
export const h = (fn: (req: AuthedRequest, res: Response) => Promise<unknown>): RequestHandler =>
  (req, res, next) => { fn(req as AuthedRequest, res).catch(next); };

const LEDGER_STATUS: Record<string, number> = { insufficient_coins: 402, insufficient_gems: 402, idempotency_conflict: 409 };

export function errorHandler(err: any, _req: Request, res: Response, _next: NextFunction) {
  if (err instanceof AppError) return res.status(err.status).json({ error: err.code });
  if (err instanceof P1Error) return res.status(err.status).json({ error: err.code });
  if (err instanceof LedgerError) return res.status(LEDGER_STATUS[err.code] ?? 409).json({ error: err.code });
  if (err?.type === "entity.parse.failed") return res.status(400).json({ error: "bad_json" });
  if (err?.code === "23505") return res.status(409).json({ error: "conflict" });        // unique violation that slipped past a check
  console.error("[http]", err);
  res.status(500).json({ error: "server_error" });
}

/** Sliding-window limiter keyed by anything (user id, ip, …). Single-instance only — fine for now. */
export class RateLimiter {
  private hits = new Map<string, number[]>();
  constructor(private max: number, private windowMs: number) {}
  hit(key: string): boolean {
    const now = Date.now();
    const arr = (this.hits.get(key) || []).filter(t => now - t < this.windowMs);
    arr.push(now); this.hits.set(key, arr);
    if (this.hits.size > 50_000) this.hits.clear();
    return arr.length > this.max;
  }
}

export function limit(rl: RateLimiter, keyOf: (req: AuthedRequest) => string): RequestHandler {
  return (req, _res, next) => (rl.hit(keyOf(req as AuthedRequest)) ? next(new AppError("rate_limited", 429)) : next());
}

/** Plain text for chat/club fields: trims, strips control chars and zero-width/bidi-override characters. */
export function cleanText(v: unknown, max: number): string {
  if (typeof v !== "string") return "";
  return v.replace(/[\u0000-\u001f\u007f\u200b-\u200f\u202a-\u202e\u2066-\u2069]/g, "").replace(/\s+/g, " ").trim().slice(0, max);
}
