// Kings of Cricket — server-persisted 8-team Kings Cup (replaces Phase 1's localStorage bracket).
//
// Phase 1 rules kept: 3 knockout rounds (QF, SF, Final), 2 overs, the user's opponent plays at strength 60/68/76 by
// round, each cup match pays Quick-match rewards, anything but a win knocks you out.
// Phase 2 adds: a real 8-team bracket (the other ties are simulated with the same match engine, seeded → reproducible),
// one active cup per player, abandoning a cup match counts as a loss, and a champion prize (CUP.championReward).
import crypto from "node:crypto";
import { Pool, PoolClient } from "pg";
import { tx } from "../../db/pool";
import { AppError } from "../../http/common";
import { LedgerService } from "../economy/ledger.service";
import * as R from "../rules/rules";
import { MatchEngine } from "../rules/matchEngine";
import { CUP } from "../rules/progression";

export interface CupTeam { slot: number; name: string; short: string; stadium: string | null; strength: number; user?: true; }
export interface CupTie { a: number; b: number; winner: number | null; score?: string; matchId?: string; simulated?: boolean; }
export interface Bracket { teams: CupTeam[]; rounds: CupTie[][]; }
export type CupResult = "win" | "loss" | "tie" | "abandoned";

export interface CupOpponent { cupId: string; round: number; roundName: string; stadium: string; name: string; short: string; strength: number; }

export class CupService {
  constructor(private db: Pool, private ledger: LedgerService) {}

  // ---------------- reads ----------------
  /** The active cup, or the most recent finished one, plus the player's title count. */
  async current(userId: string) {
    const r = await this.db.query(
      `select * from cup_tournaments where user_id = $1 order by (status = 'active') desc, created_at desc limit 1`, [userId]);
    const titles = (await this.db.query("select cup_titles from profiles where user_id = $1", [userId])).rows[0]?.cup_titles ?? 0;
    return { cup: r.rows[0] ? view(r.rows[0]) : null, titles, rules: { overs: CUP.overs, roundStrength: CUP.roundStrength, championReward: CUP.championReward } };
  }

  // ---------------- lifecycle ----------------
  async start(userId: string) {
    const seed = crypto.randomBytes(4).readUInt32LE(0);
    const name = (await this.db.query("select username from users where id = $1", [userId])).rows[0]?.username ?? "You";
    const bracket = drawBracket(seed, name);
    try {
      await this.db.query("insert into cup_tournaments(user_id, seed, bracket) values ($1, $2, $3)", [userId, seed, JSON.stringify(bracket)]);
    } catch (e: any) {
      if (e?.code === "23505") throw new AppError("cup_active", 409);       // cup_one_active_per_user
      throw e;
    }
    return this.current(userId);
  }

  /** Give up the active cup (not allowed while its match is being played). The rest of the bracket is simulated. */
  async forfeit(userId: string) {
    await tx(this.db, async c => {
      const cup = (await c.query("select * from cup_tournaments where user_id = $1 and status = 'active' for update", [userId])).rows[0];
      if (!cup) throw new AppError("no_active_cup", 404);
      if (cup.pending_match_id && await this.isLive(c, cup.pending_match_id)) throw new AppError("cup_match_in_progress", 409);
      const b: Bracket = cup.bracket;
      const round = cup.current_round - 1, ut = userTie(b, round);
      ut.winner = ut.a === userSlot(b) ? ut.b : ut.a; ut.score = "forfeit";
      completeRound(b, round, Number(cup.seed));
      simulateRest(b, round + 1, Number(cup.seed));
      await c.query(
        "update cup_tournaments set status = 'eliminated', bracket = $2, pending_match_id = null, updated_at = now(), finished_at = now() where id = $1",
        [cup.id, JSON.stringify(b)]);
    });
    return this.current(userId);
  }

  /** Who the player meets next. Throws if there is no active cup or its match is already running. */
  async nextOpponent(userId: string): Promise<CupOpponent> {
    const cup = (await this.db.query("select * from cup_tournaments where user_id = $1 and status = 'active'", [userId])).rows[0];
    if (!cup) throw new AppError("no_active_cup", 404);
    if (cup.pending_match_id && await this.isLive(this.db, cup.pending_match_id)) throw new AppError("cup_match_in_progress", 409);
    const b: Bracket = cup.bracket, round = cup.current_round;
    const t = userTie(b, round - 1), opp = b.teams[t.a === userSlot(b) ? t.b : t.a];
    return { cupId: cup.id, round, roundName: CUP.roundNames[round - 1], stadium: opp.stadium!, name: opp.name, short: opp.short, strength: CUP.roundStrength[round - 1] };
  }

  /**
   * Called inside MatchService.createMatch's transaction: binds the new match to the cup. The row lock + condition
   * make two simultaneous JOIN_MATCH requests impossible (the second one fails with cup_match_in_progress).
   */
  async bindMatchIn(c: PoolClient, cupId: string, userId: string, matchId: string) {
    const r = await c.query(
      `update cup_tournaments set pending_match_id = $3, updated_at = now()
        where id = $1 and user_id = $2 and status = 'active'
          and (pending_match_id is null or not exists (select 1 from matches m where m.id = pending_match_id and m.status in ('created', 'live')))
        returning id`, [cupId, userId, matchId]);
    if (!r.rowCount) throw new AppError("cup_match_in_progress", 409);
  }

  /**
   * Records the user's cup match result inside the match-finish transaction. Idempotent: only the cup's current
   * pending match can move it, exactly once. Returns what happened (for MATCH_END), or null if nothing changed.
   */
  async recordResultIn(c: PoolClient, cupId: string, matchId: string, userId: string, result: CupResult, score?: string) {
    const cup = (await c.query("select * from cup_tournaments where id = $1 for update", [cupId])).rows[0];
    if (!cup || cup.status !== "active" || cup.pending_match_id !== matchId) return null;
    const b: Bracket = cup.bracket, seed = Number(cup.seed);
    const round = cup.current_round - 1, me = userSlot(b), t = userTie(b, round);
    const won = result === "win";
    t.winner = won ? me : (t.a === me ? t.b : t.a);
    t.matchId = matchId; t.score = score ?? result;
    completeRound(b, round, seed);

    let status: "active" | "champion" | "eliminated" = "active", nextRound = cup.current_round, prize: { coins: number; gems: number } | null = null;
    if (!won) { status = "eliminated"; simulateRest(b, round + 1, seed); }
    else if (round === 2) {
      status = "champion";
      prize = CUP.championReward;
      const key = (cur: string) => `cup:${cupId}:champion:${cur}`;
      if (prize.coins > 0) await this.ledger.applyIn(c, { userId, currency: "coins", amount: prize.coins, reason: "cup_champion", refType: "cup", refId: cupId, idempotencyKey: key("coins") });
      if (prize.gems > 0) await this.ledger.applyIn(c, { userId, currency: "gems", amount: prize.gems, reason: "cup_champion", refType: "cup", refId: cupId, idempotencyKey: key("gems") });
      await c.query("update profiles set cup_titles = cup_titles + 1 where user_id = $1", [userId]);
    } else { pairNextRound(b, round); nextRound = cup.current_round + 1; }

    await c.query(
      `update cup_tournaments set status = $2, current_round = $3, bracket = $4, pending_match_id = null, reward_claimed = $5,
              updated_at = now(), finished_at = case when $2 = 'active' then null else now() end where id = $1`,
      [cupId, status, nextRound, JSON.stringify(b), status === "champion"]);
    return { cupId, status, round: nextRound, roundName: CUP.roundNames[nextRound - 1], championReward: prize };
  }

  private async isLive(c: Pool | PoolClient, matchId: string) {
    return !!(await c.query("select 1 from matches where id = $1 and status in ('created', 'live')", [matchId])).rowCount;
  }
}

// ---------------- bracket logic (pure, deterministic) ----------------
export function drawBracket(seed: number, userName: string): Bracket {
  const rng = R.mulberry32(seed);
  const stadiums = shuffle([...R.STADIUMS], rng).slice(0, 7);
  const entries: Omit<CupTeam, "slot">[] = [
    { name: userName, short: userName.slice(0, 3).toUpperCase(), stadium: null, strength: 0, user: true },
    ...stadiums.map(s => ({ name: s.team as string, short: s.short as string, stadium: s.id as string, strength: clamp(s.ai, 58, 82) })),
  ];
  const teams = shuffle(entries, rng).map((t, slot) => ({ ...t, slot }));
  const qf: CupTie[] = [0, 2, 4, 6].map(i => ({ a: i, b: i + 1, winner: null }));
  return { teams, rounds: [qf] };
}

const userSlot = (b: Bracket) => b.teams.findIndex(t => t.user);
function userTie(b: Bracket, round: number): CupTie {
  const me = userSlot(b), t = b.rounds[round]?.find(x => x.a === me || x.b === me);
  if (!t) throw new AppError("cup_state_invalid", 500);
  return t;
}

/** Simulate every undecided tie of a round (AI vs AI). */
function completeRound(b: Bracket, round: number, seed: number) {
  const rng = R.mulberry32((seed + (round + 1) * 7919) >>> 0);
  for (const t of b.rounds[round]) {
    if (t.winner !== null) continue;
    const A = b.teams[t.a], B = b.teams[t.b];
    const r = simulateAI(A.strength, B.strength, rng, (seed ^ (t.a * 131 + round * 17)) >>> 0);
    t.winner = r.aWins ? t.a : t.b; t.score = `${A.short} ${r.a} – ${B.short} ${r.b}`; t.simulated = true;
  }
}

function pairNextRound(b: Bracket, round: number) {
  const prev = b.rounds[round], next: CupTie[] = [];
  for (let i = 0; i < prev.length; i += 2) next.push({ a: prev[i].winner!, b: prev[i + 1].winner!, winner: null });
  b.rounds[round + 1] = next;
}

/** After elimination: play the remaining rounds out so the bracket shows a champion. */
function simulateRest(b: Bracket, fromRound: number, seed: number) {
  for (let r = fromRound; r < 3; r++) {
    if (!b.rounds[r]) pairNextRound(b, r - 1);
    completeRound(b, r, seed);
  }
}

/** One 2-over AI-vs-AI match with the real engine. Ties: fewer wickets lost wins, then a seeded coin flip. */
export function simulateAI(sa: number, sb: number, rng: R.Rng, teamSeed: number) {
  const e = new MatchEngine({
    overs: CUP.overs, difficulty: "normal", side1BatsFirst: rng() < 0.5,
    side1: { name: "A", short: "A", players: R.aiTeam(sa, teamSeed + 1), userId: null },
    side2: { name: "B", short: "B", players: R.aiTeam(sb, teamSeed + 2), userId: null },
  });
  let guard = 0;
  while (!e.matchOver && guard++ < 2000) {
    const ctx = e.context("balanced");
    const d = R.planBallAI(ctx, rng);
    const o = d.extra ? R.resolveExtra(d, rng) : R.resolveBowl(d, ctx, rng);
    if (e.apply(o).inningsOver) e.endInnings();
  }
  const ia = e.inn.find(i => i.batSide === 1)!, ib = e.inn.find(i => i.batSide === 2)!;
  let aWins = ia.score > ib.score;
  if (ia.score === ib.score) aWins = ia.wkts !== ib.wkts ? ia.wkts < ib.wkts : rng() < 0.5;
  return { aWins, a: `${ia.score}/${ia.wkts}`, b: `${ib.score}/${ib.wkts}` };
}

function shuffle<T>(a: T[], rng: R.Rng): T[] {
  for (let i = a.length - 1; i > 0; i--) { const j = Math.floor(rng() * (i + 1)); [a[i], a[j]] = [a[j], a[i]]; }
  return a;
}
const clamp = (v: number, lo: number, hi: number) => Math.max(lo, Math.min(hi, v));

function view(row: any) {
  return {
    id: row.id, status: row.status, round: row.current_round, roundName: CUP.roundNames[row.current_round - 1],
    bracket: row.bracket as Bracket, rewardClaimed: row.reward_claimed, pendingMatchId: row.pending_match_id,
    createdAt: row.created_at, finishedAt: row.finished_at,
  };
}
