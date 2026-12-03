// Kings of Cricket — one authoritative match. The server owns the RNG (mulberry32, seed kept secret until the end),
// the clock and the score. Clients only send intents (BOWL_ACTION / BAT_ACTION); every ball result is decided here
// and broadcast as a CANONICAL_EVENT after it has been persisted.
import * as R from "../rules/rules";
import { MatchEngine, Side } from "../rules/matchEngine";

export type Mode = "quick" | "tour" | "practice" | "private" | "ranked" | "cup";
export type Phase = "waiting" | "await_bowl" | "runup" | "in_flight" | "result" | "ended";

export interface Seat {
  side: 1 | 2; userId: string | null; username: string; connected: boolean; rtt: number;
  send: (msg: object) => void; owned?: Record<string, number>; lineup?: string[];
}

export interface Timings { runupMs: number; resultPauseMs: number; leaveGraceMs: number; bowlTimeoutMs: number; disconnectMs: number; }
export const DEFAULT_TIMINGS: Timings = { runupMs: 1100, resultPauseMs: 1400, leaveGraceMs: 300, bowlTimeoutMs: 30_000, disconnectMs: 120_000 };

export interface MatchPersistence {
  appendEvent(matchId: string, seq: number, type: string, payload: object): Promise<void>;
  finish(room: MatchRoom, outcome: { winnerSide: 0 | 1 | 2 | null; abandonedBy?: 1 | 2 }): Promise<Record<string, object>>; // userId → rewards
}

export interface RoomOptions {
  id: string; mode: Mode; overs: number; difficulty: R.Difficulty; stadium: string; seed: number; aiStrength: number;
  roomCode?: string; timings?: Partial<Timings>; maxWickets?: number;
  fee?: number; cupId?: string; opponentName?: string;
}

interface BallInFlight {
  d: R.Delivery; field: R.FieldSetting; releasedAt: number; durationMs: number; bowlerSide: 1 | 2; resolved: boolean;
}

const TIMING_TOLERANCE = 0.15;     // how far a client's reported p may differ from the server's latency-compensated estimate

export class MatchRoom {
  readonly seats: Seat[] = [];
  engine!: MatchEngine;
  phase: Phase = "waiting";
  seq = 0;
  private rng: R.Rng;
  private t: Timings;
  private ball: BallInFlight | null = null;
  private timers = new Set<NodeJS.Timeout>();
  private aiField: R.FieldSetting = "balanced";
  private queue: Promise<void> = Promise.resolve();
  endedAt = 0;
  rewards: Record<string, object> = {};

  constructor(public opts: RoomOptions, private store: MatchPersistence) {
    this.rng = R.mulberry32(opts.seed);
    this.t = { ...DEFAULT_TIMINGS, ...(opts.timings || {}) };
  }

  get id() { return this.opts.id; }
  get vsAI() { return this.opts.mode !== "private"; }
  seatOf(userId: string) { return this.seats.find(s => s.userId === userId) || null; }

  addSeat(seat: Omit<Seat, "side">): Seat {
    const s: Seat = { ...seat, side: (this.seats.length + 1) as 1 | 2 };
    this.seats.push(s);
    return s;
  }

  private broadcast(msg: object) { for (const s of this.seats) if (s.userId && s.connected) s.send({ matchId: this.id, ...msg }); }
  private sendTo(side: 1 | 2, msg: object) { const s = this.seats[side - 1]; if (s?.userId && s.connected) s.send({ matchId: this.id, ...msg }); }
  private later(ms: number, fn: () => void) { const h = setTimeout(() => { this.timers.delete(h); fn(); }, ms); this.timers.add(h); }
  private clearTimers() { for (const h of this.timers) clearTimeout(h); this.timers.clear(); }
  /** Serialize all state changes (network messages and timers) so a ball can never resolve twice. */
  private run(fn: () => Promise<void> | void) { this.queue = this.queue.then(fn).catch(e => console.error(`[room ${this.id}]`, e)); return this.queue; }

  teamOf(seat: Seat): Side {
    const players = seat.userId ? R.userTeam(seat.owned || {}, seat.lineup || []) : R.aiTeam(this.opts.aiStrength, (this.opts.seed % 1_000_000_000) + 1);
    return { name: seat.username, short: seat.username.slice(0, 3).toUpperCase(), players, userId: seat.userId };
  }

  /** Both seats filled → toss and first ball. */
  start(): Promise<void> {
    return this.run(async () => {
      const side1BatsFirst = this.opts.mode === "practice" ? true : this.rng() < 0.5;
      this.engine = new MatchEngine({
        overs: this.opts.overs, difficulty: this.opts.difficulty, side1: this.teamOf(this.seats[0]), side2: this.teamOf(this.seats[1]),
        side1BatsFirst, battingOnly: this.opts.mode === "practice", maxWickets: this.opts.maxWickets,
      });
      await this.persist("MATCH_START", { side1BatsFirst, overs: this.opts.overs, mode: this.opts.mode });
      for (const s of this.seats) if (s.userId) s.send({
        type: "MATCH_STARTED", matchId: this.id, you: s.side, mode: this.opts.mode, overs: this.opts.overs, stadium: this.opts.stadium,
        sides: this.seats.map(x => ({ side: x.side, name: x.username, ai: !x.userId, lineup: this.teamFor(x.side).players.map(p => ({ key: p.key, level: p.level })) })),
        snapshot: this.engine.snapshot(),
      });
      this.nextBall();
    });
  }

  private teamFor(side: 1 | 2) { return this.engine.side(side); }

  private nextBall() {
    if (this.engine.matchOver) return;
    const bowlSide = this.engine.bowlSide, bowler = this.seats[bowlSide - 1];
    if (!bowler.userId) {
      // AI bowler. Field policy = Phase 1 nextBall(): re-chosen at the start of each over.
      if (this.engine.cur.balls % 6 === 0) {
        const ctx = this.engine.context("balanced");
        this.aiField = ctx.balls >= (ctx.overs - 2) * 6 ? "defend" : R.wpick<R.FieldSetting>(this.rng, [["balanced", 60], ["attack", 25], ["defend", 15]]);
      }
      this.phase = "runup";
      const d = R.planBallAI(this.engine.context(this.aiField), this.rng);
      this.broadcast({ type: "RUNUP", bowlerSide: bowlSide, field: this.aiField, snapshot: this.engine.snapshot() });
      this.later(this.t.runupMs, () => this.run(() => this.release(d, this.aiField, bowlSide)));
    } else {
      this.phase = "await_bowl";
      this.broadcast({ type: "AWAIT_BOWL", bowlerSide: bowlSide, bowler: { key: this.engine.bowler.key, name: this.engine.bowler.n, style: this.engine.bowler.style }, snapshot: this.engine.snapshot() });
      const seqAtWait = this.seq;
      // AFK protection: bowl a stock ball for the player after the timeout.
      this.later(this.t.bowlTimeoutMs, () => this.run(() => {
        if (this.phase === "await_bowl" && this.seq === seqAtWait)
          return this.doBowl(bowlSide, { line: "off", length: "good", pace: "medium", variation: this.engine.bowler.style === "spin" ? "offspin" : "stock", field: "balanced" });
      }));
    }
  }

  // ---------------- intents ----------------
  onBowl(userId: string, msg: any) {
    return this.run(() => {
      const seat = this.seatOf(userId);
      if (!seat || this.phase !== "await_bowl" || seat.side !== this.engine.bowlSide) return this.reject(seat, "not_your_turn");
      const v = msg || {};
      if (!R.LINES.includes(v.line) || !R.LENGTHS.includes(v.length) || !R.PACES.includes(v.pace) || !R.VARIATIONS.includes(v.variation))
        return this.reject(seat, "invalid_delivery");
      const field: R.FieldSetting = R.FIELDS.includes(v.field) ? v.field : "balanced";
      return this.doBowl(seat.side, { line: v.line, length: v.length, pace: v.pace, variation: v.variation, field });
    });
  }

  private async doBowl(side: 1 | 2, v: { line: R.Line; length: R.Length; pace: R.Pace; variation: R.Variation; field: R.FieldSetting }) {
    this.phase = "runup";
    const d = R.makeUserDelivery(v, this.engine.bowler, this.rng);
    this.broadcast({ type: "RUNUP", bowlerSide: side, field: v.field, snapshot: this.engine.snapshot() });
    this.later(this.t.runupMs, () => this.run(() => this.release(d, v.field, side)));
  }

  onBat(userId: string, msg: any, now = Date.now()) {
    return this.run(() => {
      const seat = this.seatOf(userId);
      const b = this.ball;
      if (!seat || this.phase !== "in_flight" || !b || b.resolved || seat.side !== this.engine.batSide) return this.reject(seat, "not_your_turn");
      if (b.d.extra) return this.reject(seat, "no_shot_on_extra");
      const v = msg || {};
      if (!R.SHOTS.includes(v.shot) || typeof v.p !== "number" || !Number.isFinite(v.p)) return this.reject(seat, "invalid_shot");
      // Latency-compensated timing: never trust the client's p beyond a small tolerance.
      const est = (now - b.releasedAt - seat.rtt) / b.durationMs;
      const p = Math.min(est + TIMING_TOLERANCE, Math.max(est - TIMING_TOLERANCE, v.p));
      const frontFoot = v.frontFoot !== false, power = v.power === true;
      const ctx = this.engine.context(b.field, frontFoot, power);
      if (p > R.AUTO_LEAVE_P) return this.resolve(R.resolveBat("defend", "leave", b.d, ctx, this.rng), { shot: "defend", timing: "leave", p, frontFoot, power });
      const timing = R.classifyTiming(p, ctx);
      return this.resolve(R.resolveBat(v.shot, timing, b.d, ctx, this.rng), { shot: v.shot, timing, p, frontFoot, power });
    });
  }

  onPing(userId: string, rttMs: number) {
    const s = this.seatOf(userId);
    if (s && Number.isFinite(rttMs) && rttMs >= 0 && rttMs < 5000) s.rtt = Math.round(s.rtt * 0.7 + rttMs * 0.3);
  }

  private reject(seat: Seat | null, code: string) { if (seat?.userId) seat.send({ type: "ERROR", matchId: this.id, code }); }

  // ---------------- ball lifecycle ----------------
  private async release(d: R.Delivery, field: R.FieldSetting, bowlerSide: 1 | 2) {
    if (this.engine.matchOver) return;
    const durationMs = R.ballDurationMs(d, this.opts.difficulty);
    this.ball = { d, field, releasedAt: Date.now(), durationMs, bowlerSide, resolved: false };
    this.phase = "in_flight";
    const seqAtRelease = this.seq;
    this.broadcast({ type: "BALL_RELEASED", seq: this.seq, durationMs, timingWindows: R.timingWindows(this.engine.context(field)), delivery: { line: d.line, length: d.length, pace: d.pace, variation: d.variation, extra: d.extra ?? null }, field });
    const batter = this.seats[this.engine.batSide - 1];
    const guard = (fn: () => Promise<void> | void) => () => this.run(() => { if (this.ball && !this.ball.resolved && this.seq === seqAtRelease) return fn(); });

    if (d.extra) {
      // Phase 1: wides / no-balls are decided at release — no shot.
      this.later(durationMs, guard(() => this.resolve(R.resolveExtra(d, this.rng), { shot: null, timing: null })));
    } else if (!batter.userId) {
      // AI batter plays at p = .96 (Phase 1).
      this.later(durationMs * R.AI_SWING_P, guard(() => {
        const o = R.resolveBowl(d, this.engine.context(field), this.rng);
        return this.resolve(o, { shot: aiShot(o, d), timing: null });
      }));
    } else {
      // Human batter: auto-leave after p > 1.2 (+ their measured latency).
      this.later(durationMs * R.AUTO_LEAVE_P + batter.rtt + this.t.leaveGraceMs, guard(() =>
        this.resolve(R.resolveBat("defend", "leave", d, this.engine.context(field), this.rng), { shot: "defend", timing: "leave", frontFoot: true, power: false })));
    }
  }

  private async resolve(o: R.Outcome, info: { shot: R.Shot | null; timing: R.Timing | null; p?: number; frontFoot?: boolean; power?: boolean }) {
    if (!this.ball || this.ball.resolved) return;
    this.ball.resolved = true;
    this.phase = "result";
    const before = { innings: this.engine.inningsNo, striker: this.engine.striker.p.key, bowler: this.engine.bowler.key };
    const res = this.engine.apply(o);
    const payload = { ...before, delivery: this.ball.d, field: this.ball.field, ...info, outcome: o, snapshot: this.engine.snapshot(), overComplete: res.overComplete };
    const seq = this.seq;
    await this.persist("BALL", payload);                      // persisted BEFORE it is announced
    this.broadcast({ type: "CANONICAL_EVENT", seq, event: "BALL", ...payload });
    this.ball = null;

    if (res.inningsOver) {
      const done = this.engine.endInnings();
      await this.persist("INNINGS_END", { innings: before.innings, snapshot: this.engine.snapshot() });
      if (done) return this.finish(this.engine.winner());
      this.broadcast({ type: "INNINGS_BREAK", target: this.engine.target, snapshot: this.engine.snapshot() });
      this.later(this.t.resultPauseMs * 2, () => this.run(() => this.nextBall()));
      return;
    }
    this.later(this.t.resultPauseMs, () => this.run(() => this.nextBall()));
  }

  private async persist(type: string, payload: object) {
    const seq = this.seq++;
    await this.store.appendEvent(this.id, seq, type, payload);
  }

  private async finish(winnerSide: 0 | 1 | 2 | null, abandonedBy?: 1 | 2) {
    if (this.phase === "ended") return;
    this.phase = "ended";
    this.clearTimers();
    this.endedAt = Date.now();
    this.rewards = await this.store.finish(this, { winnerSide, abandonedBy });
    await this.persist("MATCH_END", { winnerSide, abandonedBy: abandonedBy ?? null });
    for (const s of this.seats) if (s.userId && s.connected) s.send({
      type: "MATCH_END", matchId: this.id, winnerSide, abandonedBy: abandonedBy ?? null, you: s.side,
      result: winnerSide === null ? "none" : winnerSide === 0 ? "tie" : winnerSide === s.side ? "win" : "loss",
      rewards: this.rewards[s.userId] || {}, seed: this.opts.seed,   // seed revealed only now → anyone can audit the match
      snapshot: this.engine?.snapshot(),
    });
  }

  /** Explicit, serialized abandon; unlike a network drop it cannot be undone by reconnecting. */
  abandon(userId: string) {
    return this.run(async () => {
      const seat = this.seatOf(userId);
      if (!seat || this.phase === "ended") return;
      await this.finish(this.vsAI || !this.engine ? null : seat.side === 1 ? 2 : 1, seat.side);
    });
  }

  // ---------------- connection lifecycle ----------------
  disconnected(userId: string) {
    const s = this.seatOf(userId); if (!s) return;
    s.connected = false;
    this.broadcast({ type: "OPPONENT_DISCONNECTED", side: s.side });
    this.later(this.t.disconnectMs, () => this.run(() => {
      if (!s.connected && this.phase !== "ended") {
        const other = s.side === 1 ? 2 : 1;
        return this.finish(this.vsAI ? null : other, s.side);
      }
    }));
  }

  resume(userId: string, send: (m: object) => void) {
    const s = this.seatOf(userId); if (!s) return false;
    s.connected = true; s.send = send;
    send({ type: "RESUMED", matchId: this.id, you: s.side, mode: this.opts.mode, stadium: this.opts.stadium, overs: this.opts.overs, phase: this.phase, snapshot: this.engine?.snapshot(),
      ball: this.ball ? { delivery: { ...this.ball.d, quality: undefined }, durationMs: this.ball.durationMs, timingWindows: R.timingWindows(this.engine.context(this.ball.field)), elapsedMs: Date.now() - this.ball.releasedAt } : null });
    this.broadcast({ type: "OPPONENT_RECONNECTED", side: s.side });
    return true;
  }

  dispose() { this.clearTimers(); }
}

function aiShot(o: R.Outcome, d: R.Delivery): R.Shot {
  // presentation hint only (no RNG use, so it can never shift the seeded stream)
  if (o.boundary === "SIX") return "loft";
  if (o.boundary === "FOUR") return d.line === "off" ? "cover" : d.line === "leg" ? "pull" : "straight";
  return o.runs > 0 ? "straight" : "defend";
}
