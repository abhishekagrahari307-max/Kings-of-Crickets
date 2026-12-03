// Kings of Cricket — authoritative match state (mirror of Unity MatchEngine.cs / Phase 1 Engine).
import { battingOrder, BallContext, Difficulty, FieldSetting, Outcome, outcomeLabel, Player } from "./rules";

export interface Side { name: string; short: string; players: Player[]; userId: string | null; }
export interface BatterLine { p: Player; runs: number; balls: number; fours: number; sixes: number; out: boolean; how: string; }
export interface BowlerLine { p: Player; balls: number; runs: number; wkts: number; }
export interface Innings {
  batSide: 1 | 2; score: number; wkts: number; balls: number; wides: number; noballs: number; fours: number; sixes: number;
  order: BatterLine[]; bowling: Record<string, BowlerLine>; thisOver: string[];
}
export interface MatchConfig { overs: number; difficulty: Difficulty; side1: Side; side2: Side; side1BatsFirst: boolean; maxWickets?: number; battingOnly?: boolean; }

export class MatchEngine {
  inn: Innings[] = [];
  cur!: Innings;
  inningsNo = 0;
  target: number | null = null;
  striker!: BatterLine; nonStriker!: BatterLine;
  bowler!: Player; lastBowler: Player | null = null;
  inningsOver = false; matchOver = false;
  private nextIn = 2;

  constructor(public cfg: MatchConfig) { this.startInnings(1); }

  side(n: 1 | 2) { return n === 1 ? this.cfg.side1 : this.cfg.side2; }
  get batSide(): 1 | 2 { return this.cur.batSide; }
  get bowlSide(): 1 | 2 { return this.cur.batSide === 1 ? 2 : 1; }
  get maxWickets() { const m = Math.min(10, this.cur.order.length - 1); return this.cfg.maxWickets ? Math.min(this.cfg.maxWickets, m) : m; }

  startInnings(n: number) {
    this.inningsNo = n;
    const batSide: 1 | 2 = (n === 1) === this.cfg.side1BatsFirst ? 1 : 2;
    const order = battingOrder(this.side(batSide).players).map(p => ({ p, runs: 0, balls: 0, fours: 0, sixes: 0, out: false, how: "" }));
    this.cur = { batSide, score: 0, wkts: 0, balls: 0, wides: 0, noballs: 0, fours: 0, sixes: 0, order, bowling: {}, thisOver: [] };
    this.inn.push(this.cur);
    this.striker = order[0]; this.nonStriker = order[1]; this.nextIn = 2;
    this.lastBowler = null; this.bowler = this.chooseBowler();
    this.inningsOver = false;
  }

  chooseBowler(): Player {
    const squad = this.side(this.bowlSide).players, maxOv = Math.max(1, Math.ceil(this.cfg.overs / 5));
    const bc = (p: Player) => this.cur.bowling[p.key]?.balls ?? 0;
    let c = squad.filter(p => p.role !== "bat" && bc(p) < maxOv * 6 && p !== this.lastBowler);
    if (!c.length) c = squad.filter(p => p !== this.lastBowler);
    // stable sort, same as Phase 1
    return [...c].sort((a, b) => (bc(a) - bc(b)) || (b.bo - a.bo))[0];
  }

  context(field: FieldSetting, frontFoot = true, power = false): BallContext {
    return { striker: this.striker.p, bowler: this.bowler, field, frontFoot, power, diff: this.cfg.difficulty,
      overs: this.cfg.overs, balls: this.cur.balls, score: this.cur.score, target: this.target };
  }

  apply(o: Outcome) {
    const c = this.cur, bat = this.striker;
    const bc = c.bowling[this.bowler.key] ??= { p: this.bowler, balls: 0, runs: 0, wkts: 0 };
    let legal = true;
    if (o.extra === "wide") { c.wides++; c.score += 1; bc.runs += 1; legal = false; }
    else if (o.extra === "noball") { c.noballs++; c.score += 1 + o.runs; bc.runs += 1 + o.runs; bat.runs += o.runs; bat.balls++; legal = false; }
    else { c.score += o.runs; bat.runs += o.runs; bat.balls++; bc.runs += o.runs; c.balls++; bc.balls++; }
    if (o.boundary === "FOUR") { c.fours++; bat.fours++; }
    if (o.boundary === "SIX") { c.sixes++; bat.sixes++; }
    let dismissed: BatterLine | null = null;
    if (o.wicket) { bat.out = true; bat.how = o.howOut; c.wkts++; bc.wkts++; dismissed = bat; }
    const total = o.extra === "wide" ? 1 : o.extra === "noball" ? 1 + o.runs : o.runs;
    c.thisOver.push(outcomeLabel(o));
    if (total % 2 === 1) this.swap();
    if (o.wicket && c.wkts < this.maxWickets && this.nextIn < c.order.length) {
      if (this.striker.out) this.striker = c.order[this.nextIn++]; else this.nonStriker = c.order[this.nextIn++];
    }
    let overComplete = false;
    if (legal && c.balls % 6 === 0 && c.balls > 0) {
      overComplete = true; this.swap(); c.thisOver = [];
      this.lastBowler = this.bowler; this.bowler = this.chooseBowler();
    }
    this.inningsOver = c.wkts >= this.maxWickets || c.balls >= this.cfg.overs * 6 || (this.target !== null && c.score >= this.target);
    return { overComplete, inningsOver: this.inningsOver, dismissed };
  }

  private swap() { const t = this.striker; this.striker = this.nonStriker; this.nonStriker = t; }

  /** Returns true when the match is over. */
  endInnings(): boolean {
    if (this.inningsNo === 1 && !this.cfg.battingOnly) { this.target = this.cur.score + 1; this.startInnings(2); return false; }
    this.matchOver = true; return true;
  }

  /** Winner side (1|2), 0 for a tie, null while in progress. */
  winner(): 0 | 1 | 2 | null {
    if (!this.matchOver) return null;
    const s = (n: 1 | 2) => this.inn.find(i => i.batSide === n)?.score ?? 0;
    return s(1) > s(2) ? 1 : s(2) > s(1) ? 2 : 0;
  }

  snapshot() {
    const c = this.cur;
    return {
      innings: this.inningsNo, batSide: c.batSide, score: c.score, wkts: c.wkts, balls: c.balls, overs: this.cfg.overs, target: this.target,
      striker: { key: this.striker.p.key, name: this.striker.p.n, runs: this.striker.runs, balls: this.striker.balls },
      nonStriker: { key: this.nonStriker.p.key, name: this.nonStriker.p.n, runs: this.nonStriker.runs, balls: this.nonStriker.balls },
      bowler: { key: this.bowler.key, name: this.bowler.n, style: this.bowler.style }, thisOver: [...c.thisOver],
      scores: this.inn.map(i => ({ batSide: i.batSide, score: i.score, wkts: i.wkts, balls: i.balls })),
      matchOver: this.matchOver,
    };
  }
}
