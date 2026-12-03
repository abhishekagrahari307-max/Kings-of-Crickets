// Kings of Cricket — WebSocket gateway at /v1/ws.
// Auth: Phase 1 access token (?token=… or first message {type:"AUTH", token}) verified with Supabase Auth.
// Client → server: AUTH, JOIN_MATCH, BOWL_ACTION, BAT_ACTION, PING, RESUME, LEAVE
// Server → client: AUTH_OK, MATCH_STARTED, RUNUP, AWAIT_BOWL, BALL_RELEASED, CANONICAL_EVENT, INNINGS_BREAK, MATCH_END,
//                  WAITING_FOR_OPPONENT, RESUMED, OPPONENT_DISCONNECTED/RECONNECTED, PONG, ERROR
import { IncomingMessage, Server } from "node:http";
import { WebSocket, WebSocketServer } from "ws";
import { AuthService, GameUser } from "../auth/auth.service";
import { MatchRoom, Mode, Timings } from "./matchRoom";
import { MatchService } from "./match.service";
import { LedgerError } from "../economy/ledger.service";
import * as R from "../rules/rules";
import crypto from "node:crypto";
import { CupService } from "../cup/cup.service";
import { Notifier } from "../clubs/clubs.service";
import { CUP, RANKED, leagueFor, rankedBotStrength } from "../rules/progression";
import { AppError } from "../../http/common";

interface Conn { ws: WebSocket; user: GameUser | null; alive: boolean; msgTimes: number[]; }

export class WsGateway implements Notifier {
  readonly wss: WebSocketServer;
  readonly rooms = new Map<string, MatchRoom>();
  private byUser = new Map<string, string>();          // userId → active room id
  private openRooms = new Map<string, string>();       // private room code → room id
  private sockets = new Map<string, Set<WebSocket>>(); // userId → open authenticated sockets (chat/season push)
  private heartbeat: NodeJS.Timeout;

  constructor(server: Server, private auth: AuthService, private matches: MatchService, private timings: Partial<Timings> = {}, private cups?: CupService) {
    this.wss = new WebSocketServer({ server, path: "/v1/ws", maxPayload: 4096 });
    this.wss.on("connection", (ws, req) => this.onConnection(ws, req));
    this.heartbeat = setInterval(() => {
      for (const ws of this.wss.clients) {
        const c = (ws as any).__conn as Conn | undefined;
        if (c && !c.alive) { ws.terminate(); continue; }
        if (c) c.alive = false;
        ws.ping();
      }
      // drop finished rooms after 5 minutes
      for (const [id, r] of this.rooms) if (r.phase === "ended" && Date.now() - r.endedAt > 300_000) this.dropRoom(id);
    }, 20_000);
  }

  close() {
    clearInterval(this.heartbeat);
    for (const r of this.rooms.values()) r.dispose();
    for (const c of this.wss.clients) c.terminate();     // wss.close() alone leaves open sockets (and the process) alive
    this.wss.close();
  }

  /** Notifier: realtime push to whichever of these users are connected. */
  toUsers(userIds: string[], msg: object) {
    const data = JSON.stringify(msg);
    for (const id of new Set(userIds)) for (const ws of this.sockets.get(id) || []) if (ws.readyState === WebSocket.OPEN) ws.send(data);
  }
  toAll(msg: object) { this.toUsers([...this.sockets.keys()], msg); }

  private send(ws: WebSocket, msg: object) { if (ws.readyState === WebSocket.OPEN) ws.send(JSON.stringify(msg)); }

  private onConnection(ws: WebSocket, req: IncomingMessage) {
    const conn: Conn = { ws, user: null, alive: true, msgTimes: [] };
    (ws as any).__conn = conn;
    ws.on("pong", () => { conn.alive = true; });
    const authTimer = setTimeout(() => { if (!conn.user) { this.send(ws, { type: "ERROR", code: "auth_timeout" }); ws.close(4001, "auth_timeout"); } }, 10_000);
    const token = new URL(req.url || "/", "http://x").searchParams.get("token");
    if (token) this.doAuth(conn, token).finally(() => clearTimeout(authTimer));

    ws.on("message", async raw => {
      const now = Date.now();
      conn.msgTimes = conn.msgTimes.filter(t => now - t < 1000); conn.msgTimes.push(now);
      if (conn.msgTimes.length > 20) return this.send(ws, { type: "ERROR", code: "rate_limited" });
      let msg: any;
      try { msg = JSON.parse(raw.toString()); } catch { return this.send(ws, { type: "ERROR", code: "bad_json" }); }
      if (!msg || typeof msg.type !== "string") return this.send(ws, { type: "ERROR", code: "bad_message" });
      try {
        if (msg.type === "AUTH") { await this.doAuth(conn, msg.token); clearTimeout(authTimer); return; }
        if (msg.type === "PING") return this.send(ws, { type: "PONG", t: msg.t, serverTime: Date.now() });
        if (!conn.user) return this.send(ws, { type: "ERROR", code: "unauthenticated" });
        const userId = conn.user.id;
        const room = this.roomOf(userId);
        switch (msg.type) {
          case "JOIN_MATCH": return await this.join(conn, msg);
          case "RESUME":
            if (room) { room.resume(userId, this.seatSend(ws)); this.tagSeat(room, userId, ws); }
            else this.send(ws, { type: "ERROR", code: "no_active_match" });
            return;
          case "RTT": room?.onPing(userId, Number(msg.rttMs)); return;
          case "BOWL_ACTION": if (!room || msg.matchId !== room.id) return this.send(ws, { type: "ERROR", code: "no_active_match" }); return await room.onBowl(userId, msg);
          case "BAT_ACTION": if (!room || msg.matchId !== room.id) return this.send(ws, { type: "ERROR", code: "no_active_match" }); return await room.onBat(userId, msg);
          case "ABANDON":
            if (room) await room.abandon(userId);
            else this.send(ws, { type: "ERROR", code: "no_active_match" });
            return;
          case "LEAVE": if (room && room.phase === "ended") this.byUser.delete(userId); return;
          default: return this.send(ws, { type: "ERROR", code: "unknown_type" });
        }
      } catch (e: any) {
        if (e instanceof LedgerError || e instanceof AppError) return this.send(ws, { type: "ERROR", code: e.code });
        console.error("[ws]", e);
        this.send(ws, { type: "ERROR", code: e?.code || "server_error" });
      }
    });

    ws.on("close", () => {
      clearTimeout(authTimer);
      if (!conn.user) return;
      const set = this.sockets.get(conn.user.id);
      if (set) { set.delete(ws); if (!set.size) this.sockets.delete(conn.user.id); }
      const room = this.roomOf(conn.user.id);
      const seat = room?.seatOf(conn.user.id);
      // only the socket currently bound to the seat counts (an old socket closing after a resume is ignored)
      if (room && seat && (seat as any).__ws === ws && room.phase !== "ended") room.disconnected(conn.user.id);
    });
  }

  private async doAuth(conn: Conn, token: unknown) {
    if (conn.user) return;
    try {
      if (typeof token !== "string") throw Object.assign(new Error(), { code: "invalid_token" });
      conn.user = await this.auth.authenticate(token);
      const set = this.sockets.get(conn.user.id) || new Set<WebSocket>();
      set.add(conn.ws); this.sockets.set(conn.user.id, set);
      const active = this.roomOf(conn.user.id);
      this.send(conn.ws, { type: "AUTH_OK", userId: conn.user.id, username: conn.user.username, activeMatchId: active && active.phase !== "ended" ? active.id : null });
    } catch (e: any) {
      this.send(conn.ws, { type: "ERROR", code: e?.code || "invalid_token" });
      conn.ws.close(4001, "unauthorized");
    }
  }

  private roomOf(userId: string) { const id = this.byUser.get(userId); return id ? this.rooms.get(id) || null : null; }

  private dropRoom(id: string) {
    const r = this.rooms.get(id); if (!r) return;
    r.dispose(); this.rooms.delete(id);
    for (const s of r.seats) if (s.userId && this.byUser.get(s.userId) === id) this.byUser.delete(s.userId);
    if (r.opts.roomCode && this.openRooms.get(r.opts.roomCode) === id) this.openRooms.delete(r.opts.roomCode);
  }

  private seatSend(ws: WebSocket) {
    const fn = (m: object) => this.send(ws, m);
    (fn as any).__ws = ws;
    return fn;
  }

  private async join(conn: Conn, msg: any) {
    const user = conn.user!;
    const existing = this.roomOf(user.id);
    if (existing && existing.phase !== "ended") { existing.resume(user.id, this.seatSend(conn.ws)); this.tagSeat(existing, user.id, conn.ws); return; }

    const mode: Mode = ["quick", "tour", "practice", "private", "ranked", "cup"].includes(msg.mode) ? msg.mode : "quick";
    const difficulty: R.Difficulty = ["easy", "normal", "hard"].includes(msg.difficulty) ? msg.difficulty : "normal";
    const pd = await this.matches.playerData(user.id);
    const seat = { userId: user.id, username: pd.username, connected: true, rtt: 0, send: this.seatSend(conn.ws), owned: pd.owned, lineup: pd.lineup };

    if (mode === "private") {
      const code = String(msg.roomCode || "").toUpperCase();
      if (!/^[A-Z0-9]{4,8}$/.test(code)) return this.send(conn.ws, { type: "ERROR", code: "invalid_room_code" });
      const openId = this.openRooms.get(code);
      const open = openId ? this.rooms.get(openId) : undefined;
      if (open && open.phase === "waiting" && open.seats.length === 1) {
        if (open.seats[0].userId === user.id) return;
        open.addSeat(seat); this.tagSeat(open, user.id, conn.ws);
        this.byUser.set(user.id, open.id); this.openRooms.delete(code);
        await open.start();
        await this.matches.markLive(open);
        return;
      }
      const overs = clampInt(msg.overs, 1, 20, 2);
      const seed = this.matches.newSeed();
      const id = await this.matches.createMatch({ mode, overs, stadium: stadiumOr(msg.stadium), difficulty, seed, createdBy: user.id, roomCode: code });
      const room = new MatchRoom({ id, mode, overs, difficulty, stadium: stadiumOr(msg.stadium), seed, aiStrength: 66, roomCode: code, timings: this.timings }, this.matches);
      room.addSeat(seat); this.tagSeat(room, user.id, conn.ws);
      this.rooms.set(id, room); this.byUser.set(user.id, id); this.openRooms.set(code, id);
      return this.send(conn.ws, { type: "WAITING_FOR_OPPONENT", matchId: id, roomCode: code });
    }

    // vs AI
    let overs = clampInt(msg.overs, 1, 50, 2), stadium = stadiumOr(msg.stadium), fee = 0;
    let aiStrength = difficulty === "easy" ? 58 : difficulty === "hard" ? 76 : 66;
    let cupId: string | undefined, oppName = aiName(stadium);
    if (mode === "tour") {
      const t = await this.matches.tour(stadium);
      if (!t) return this.send(conn.ws, { type: "ERROR", code: "unknown_stadium" });
      if (pd.level < t.unlock) return this.send(conn.ws, { type: "ERROR", code: "stadium_locked" });
      overs = t.overs; fee = t.fee; aiStrength = t.ai;
    }
    if (mode === "practice") { const t = await this.matches.tour(stadium); aiStrength = t?.ai ?? 60; }
    if (mode === "ranked") {
      // P1: 3 overs, fee by league, bot strength 60 + leagueIndex*5 + 0..4
      overs = RANKED.overs; fee = leagueFor(pd.rp).fee;
      aiStrength = rankedBotStrength(pd.rp, crypto.randomInt(0, 1_000_000) / 1_000_000);
      oppName = BOT_NAMES[crypto.randomInt(0, BOT_NAMES.length)];
    }
    if (mode === "cup") {
      if (!this.cups) return this.send(conn.ws, { type: "ERROR", code: "cup_unavailable" });
      const opp = await this.cups.nextOpponent(user.id);      // throws no_active_cup / cup_match_in_progress
      overs = CUP.overs; stadium = opp.stadium; aiStrength = opp.strength; cupId = opp.cupId; oppName = opp.name;
    }
    const seed = this.matches.newSeed();
    const id = await this.matches.createMatch({ mode, overs, stadium, difficulty, seed, createdBy: user.id, fee, cupId });
    const room = new MatchRoom({ id, mode, overs, difficulty, stadium, seed, aiStrength, timings: this.timings, fee, cupId, opponentName: oppName,
      maxWickets: typeof msg.maxWickets === "number" && mode === "practice" ? clampInt(msg.maxWickets, 1, 10, 10) : undefined }, this.matches);
    room.addSeat(seat); this.tagSeat(room, user.id, conn.ws);
    room.addSeat({ userId: null, username: oppName, connected: false, rtt: 0, send: () => undefined });
    this.rooms.set(id, room); this.byUser.set(user.id, id);
    await room.start();
    await this.matches.markLive(room);
  }

  private tagSeat(room: MatchRoom, userId: string, ws: WebSocket) { const s = room.seatOf(userId); if (s) (s as any).__ws = ws; }
}

function clampInt(v: any, lo: number, hi: number, d: number) { const n = Math.trunc(Number(v)); return Number.isFinite(n) ? Math.min(hi, Math.max(lo, n)) : d; }
function stadiumOr(s: any) { return R.STADIUMS.some(x => x.id === s) ? s : R.STADIUMS[0].id; }
function aiName(stadium: string) { return R.STADIUMS.find(x => x.id === stadium)?.team || "AI XI"; }
const BOT_NAMES = ["Rahul_47", "KingKohliFan", "SixerSam", "ThalaFan07", "GoldenArm", "SpinWizard", "Boom_Boom", "CoverDriveKid", "YorkerKing", "HelicopterShot"];
