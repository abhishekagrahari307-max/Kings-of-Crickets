// Kings of Cricket — minimal client for the LIVE Phase 1 Supabase project (auth + data reads).
// Uses the publishable/anon key for sign-in and token checks; the service-role key (optional, server-only)
// is used ONLY to read profiles/cards during migration. Nothing is ever written to Phase 1.
import { Config } from "../../config";

export interface P1User { id: string; email: string; username: string; }
export interface P1Snapshot {
  id: string; username: string; avatar: string; country: string; level: number; xp: number; coins: number; gems: number; rp: number;
  trophies: number; matches: number; wins: number; losses: number; ties: number; runs: number; sixes: number; fours: number;
  wickets: number; best_score: number; lineup: string[]; tours: Record<string, number>; cards: { key: string; level: number }[];
}

export const P1_EMAIL_DOMAIN = "players.kingsofcricket.app";   // Phase 1 js/config.js PLAYER_EMAIL_DOMAIN
export const emailFor = (username: string) => `${username.trim().toLowerCase()}@${P1_EMAIL_DOMAIN}`;

export class P1Error extends Error { constructor(public code: string, public status = 400) { super(code); } }

export class P1Client {
  private cache = new Map<string, { user: P1User; until: number }>();
  constructor(private cfg: Config, private fetchImpl: typeof fetch = fetch) {}

  private async req(path: string, init: RequestInit & { key?: string; token?: string } = {}) {
    const headers: Record<string, string> = { apikey: init.key || this.cfg.p1AnonKey, "content-type": "application/json" };
    headers.authorization = `Bearer ${init.token || init.key || this.cfg.p1AnonKey}`;
    const res = await this.fetchImpl(this.cfg.p1Url + path, { ...init, headers: { ...headers, ...(init.headers as any) } });
    const text = await res.text();
    let body: any = null; try { body = text ? JSON.parse(text) : null; } catch { body = text; }
    return { ok: res.ok, status: res.status, body };
  }

  /** Validates a Phase 1 access token with Supabase Auth (works for HS256 and asymmetric signing keys). */
  async verifyToken(token: string): Promise<P1User> {
    if (!token || token.length > 4096) throw new P1Error("invalid_token", 401);
    const hit = this.cache.get(token);
    if (hit && hit.until > Date.now()) return hit.user;
    const r = await this.req("/auth/v1/user", { method: "GET", token });
    if (!r.ok || !r.body?.id) throw new P1Error("invalid_token", 401);
    const email: string = r.body.email || "";
    const user = { id: r.body.id, email, username: r.body.user_metadata?.username || email.split("@")[0] };
    this.cache.set(token, { user, until: Date.now() + 60_000 });
    if (this.cache.size > 5000) this.cache.clear();
    return user;
  }

  /** Username + password sign-in exactly like the web game (synthetic email, ANON key — never the service role). */
  async signIn(username: string, password: string): Promise<{ accessToken: string; user: P1User }> {
    if (!/^[A-Za-z0-9_]{3,16}$/.test(username || "") || !password) throw new P1Error("invalid_credentials", 401);
    const r = await this.req("/auth/v1/token?grant_type=password", { method: "POST", body: JSON.stringify({ email: emailFor(username), password }) });
    if (!r.ok || !r.body?.access_token) throw new P1Error("invalid_credentials", 401);
    const u = r.body.user;
    return { accessToken: r.body.access_token, user: { id: u.id, email: u.email, username: u.user_metadata?.username || username } };
  }

  /** Reads the player's Phase 1 profile + cards. */
  async snapshot(user: P1User, accessToken: string): Promise<P1Snapshot> {
    if (this.cfg.p1ServiceRoleKey) {
      const key = this.cfg.p1ServiceRoleKey;
      const p = await this.req(`/rest/v1/profiles?id=eq.${encodeURIComponent(user.id)}&select=*`, { method: "GET", key });
      if (!p.ok || !Array.isArray(p.body) || !p.body.length) throw new P1Error("p1_profile_not_found", 404);
      const c = await this.req(`/rest/v1/cards?owner=eq.${encodeURIComponent(user.id)}&select=card_key,level`, { method: "GET", key });
      if (!c.ok || !Array.isArray(c.body)) throw new P1Error("p1_cards_unavailable", 502);
      return normalize(p.body[0], c.body.map((x: any) => ({ key: x.card_key, level: x.level })));
    }
    // No service key configured: use the player's own token and the public get_me() RPC (least privilege).
    const r = await this.req("/rest/v1/rpc/get_me", { method: "POST", token: accessToken, body: "{}" });
    if (!r.ok || !r.body?.id) throw new P1Error("p1_profile_not_found", 404);
    return normalize(r.body, (r.body.cards || []).map((x: any) => ({ key: x.key, level: x.level })));
  }
}

function normalize(p: any, cards: { key: string; level: number }[]): P1Snapshot {
  const n = (v: any, d = 0) => (typeof v === "number" && Number.isFinite(v) ? Math.trunc(v) : d);
  return {
    id: p.id, username: p.username, avatar: p.avatar || "🏏", country: p.country || "IN",
    level: Math.max(1, n(p.level, 1)), xp: Math.max(0, n(p.xp)), coins: Math.max(0, n(p.coins)), gems: Math.max(0, n(p.gems)),
    rp: Math.max(0, n(p.rp, 0)),                          // Phase 1 default is 0 (not 1000)
    trophies: n(p.trophies), matches: n(p.matches), wins: n(p.wins), losses: n(p.losses), ties: n(p.ties), runs: n(p.runs),
    sixes: n(p.sixes), fours: n(p.fours), wickets: n(p.wickets), best_score: n(p.best_score),
    lineup: Array.isArray(p.lineup) ? p.lineup.filter((k: any) => typeof k === "string") : [],
    tours: p.tours && typeof p.tours === "object" ? p.tours : {},
    cards: cards.filter(c => typeof c.key === "string").map(c => ({ key: c.key, level: Math.min(10, Math.max(1, n(c.level, 1))) })),
  };
}
