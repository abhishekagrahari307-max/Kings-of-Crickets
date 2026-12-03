// Kings of Cricket — result verification. Re-runs a finished match from its secret seed and the recorded
// player inputs; every ball must reproduce exactly the stored outcome. Used by tests and for disputes/anti-cheat.
import * as R from "../rules/rules";
import { MatchEngine, Side } from "../rules/matchEngine";

export interface StoredEvent { seq: number; type: string; payload: any; }
export interface ReplayInput {
  seed: number; mode: string; overs: number; difficulty: R.Difficulty; maxWickets?: number;
  side1: Side; side2: Side; events: StoredEvent[];
}

export function verifyMatch(m: ReplayInput): { ok: boolean; balls: number; mismatch?: string } {
  const rng = R.mulberry32(m.seed);
  const start = m.events.find(e => e.type === "MATCH_START");
  if (!start) return { ok: false, balls: 0, mismatch: "no MATCH_START" };
  const side1BatsFirst = m.mode === "practice" ? true : rng() < 0.5;
  if (side1BatsFirst !== start.payload.side1BatsFirst) return { ok: false, balls: 0, mismatch: "toss" };
  const e = new MatchEngine({ overs: m.overs, difficulty: m.difficulty, side1: m.side1, side2: m.side2, side1BatsFirst, battingOnly: m.mode === "practice", maxWickets: m.maxWickets });
  let aiField: R.FieldSetting = "balanced", balls = 0;
  for (const ev of m.events.filter(x => x.type === "BALL")) {
    const p = ev.payload;
    const bowlerIsAI = !e.side(e.bowlSide).userId, batterIsAI = !e.side(e.batSide).userId;
    let d: R.Delivery;
    if (bowlerIsAI) {
      if (e.cur.balls % 6 === 0) {
        const ctx = e.context("balanced");
        aiField = ctx.balls >= (ctx.overs - 2) * 6 ? "defend" : R.wpick<R.FieldSetting>(rng, [["balanced", 60], ["attack", 25], ["defend", 15]]);
      }
      d = R.planBallAI(e.context(aiField), rng);
    } else d = R.makeUserDelivery(p.delivery, e.bowler, rng);
    const field: R.FieldSetting = bowlerIsAI ? aiField : p.field;
    let o: R.Outcome;
    if (d.extra) o = R.resolveExtra(d, rng);
    else if (batterIsAI) o = R.resolveBowl(d, e.context(field), rng);
    else {
      const ctx = e.context(field, p.frontFoot !== false, p.power === true);
      o = p.timing === "leave" ? R.resolveBat("defend", "leave", d, ctx, rng) : R.resolveBat(p.shot, R.classifyTiming(p.p, ctx), d, ctx, rng);
    }
    const same = canon(o) === canon(p.outcome) && d.line === p.delivery.line && d.length === p.delivery.length && (d.extra ?? null) === (p.delivery.extra ?? null);
    if (!same) return { ok: false, balls, mismatch: `ball seq ${ev.seq}: replay ${JSON.stringify(o)} vs stored ${JSON.stringify(p.outcome)}` };
    balls++;
    if (e.apply(o).inningsOver) e.endInnings();
  }
  return { ok: e.matchOver, balls, mismatch: e.matchOver ? undefined : "match not finished in replay" };
}

/** Key-order independent JSON (PostgreSQL jsonb does not keep key order). */
function canon(v: any): string {
  if (v === null || typeof v !== "object") return JSON.stringify(v ?? null);
  if (Array.isArray(v)) return "[" + v.map(canon).join(",") + "]";
  return "{" + Object.keys(v).filter(k => v[k] !== undefined).sort().map(k => JSON.stringify(k) + ":" + canon(v[k])).join(",") + "}";
}
