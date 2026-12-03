// Kings of Cricket — match persistence + rewards (Phase 1 reward table, paid through the ledger).
import crypto from "node:crypto";
import { Pool, PoolClient } from "pg";
import { tx } from "../../db/pool";
import { LedgerService } from "../economy/ledger.service";
import { MatchPersistence, MatchRoom, Mode } from "./matchRoom";
import * as R from "../rules/rules";
import { CupService } from "../cup/cup.service";
import { ClubsService } from "../clubs/clubs.service";
import { CLUB_RULES, RANKED } from "../rules/progression";

export interface TourRow { id: string; unlock: number; fee: number; reward: number; overs: number; ai: number; }

export class MatchService implements MatchPersistence {
  constructor(private db: Pool, private ledger: LedgerService, private rulesetVersion: string, private cups?: CupService) {}

  newSeed() { return crypto.randomBytes(4).readUInt32LE(0); }

  async tour(id: string): Promise<TourRow | null> {
    const r = await this.db.query("select id, unlock, fee, reward, overs, ai from tours where id = $1", [id]);
    return r.rows[0] || null;
  }

  async playerData(userId: string) {
    const p = await this.db.query("select u.username, p.level, p.rp, p.lineup from users u join profiles p on p.user_id = u.id where u.id = $1", [userId]);
    const c = await this.db.query("select card_key, level from inventory_items where user_id = $1", [userId]);
    const owned: Record<string, number> = {};
    for (const r of c.rows) owned[r.card_key] = r.level;
    return { username: p.rows[0]?.username ?? "Player", level: p.rows[0]?.level ?? 1, rp: p.rows[0]?.rp ?? 0, lineup: p.rows[0]?.lineup ?? [], owned };
  }

  /**
   * Creates the matches row (and charges a tour entry fee) BEFORE any event is written,
   * so match_events never violates its foreign key.
   */
  async createMatch(o: { mode: Mode; overs: number; stadium: string; difficulty: R.Difficulty; seed: number; createdBy: string; roomCode?: string; fee?: number; cupId?: string }) {
    return tx(this.db, async c => {
      const r = await c.query(
        `insert into matches(mode, status, overs, stadium, difficulty, seed, ruleset_version, room_code, created_by, cup_id)
         values ($1, 'created', $2, $3, $4, $5, $6, $7, $8, $9) returning id`,
        [o.mode, o.overs, o.stadium, o.difficulty, o.seed, this.rulesetVersion, o.roomCode ?? null, o.createdBy, o.cupId ?? null]);
      const id: string = r.rows[0].id;
      if (o.cupId) {
        if (!this.cups) throw new Error("cup service not configured");
        await this.cups.bindMatchIn(c, o.cupId, o.createdBy, id);   // one live cup match at a time
      }
      if (o.fee && o.fee > 0)
        await this.ledger.applyIn(c, { userId: o.createdBy, currency: "coins", amount: -o.fee, reason: "match_fee", refType: "match", refId: id, idempotencyKey: `match:${id}:fee:${o.createdBy}` });
      return id;
    });
  }

  async markLive(room: MatchRoom) {
    await tx(this.db, async c => {
      await c.query("update matches set status = 'live', started_at = now() where id = $1", [room.id]);
      for (const s of room.seats) {
        const team = room.engine.side(s.side);
        await c.query(
          `insert into match_players(match_id, side, user_id, is_ai, team_name, lineup) values ($1,$2,$3,$4,$5,$6)
           on conflict (match_id, side) do update set lineup = excluded.lineup`,
          [room.id, s.side, s.userId, !s.userId, team.name, JSON.stringify(team.players.map(p => ({ key: p.key, level: p.level })))]);
      }
    });
  }

  async appendEvent(matchId: string, seq: number, type: string, payload: object) {
    await this.db.query("insert into match_events(match_id, seq, type, payload) values ($1, $2, $3, $4)", [matchId, seq, type, JSON.stringify(payload)]);
  }

  async finish(room: MatchRoom, out: { winnerSide: 0 | 1 | 2 | null; abandonedBy?: 1 | 2 }) {
    const rewards: Record<string, object> = {};
    const e = room.engine;
    await tx(this.db, async c => {
      const status = out.abandonedBy && (room.vsAI || !e) ? "abandoned" : "completed";
      const result = { winnerSide: out.winnerSide, abandonedBy: out.abandonedBy ?? null, innings: e?.inn.map(i => ({ batSide: i.batSide, score: i.score, wkts: i.wkts, balls: i.balls, fours: i.fours, sixes: i.sixes })) ?? [] };
      await c.query("update matches set status = $2, result = $3, completed_at = now() where id = $1", [room.id, status, JSON.stringify(result)]);

      for (const s of room.seats) {
        const outcome = out.abandonedBy === s.side ? "abandoned" : out.winnerSide === null ? null : out.winnerSide === 0 ? "tie" : out.winnerSide === s.side ? "win" : "loss";
        await c.query("update match_players set outcome = $3 where match_id = $1 and side = $2", [room.id, s.side, outcome === null ? null : outcome]);
        if (s.userId && room.opts.cupId && (status === "abandoned" || out.abandonedBy === s.side)) {
          const cup = await this.cups?.recordResultIn(c, room.opts.cupId, room.id, s.userId, "abandoned");
          rewards[s.userId] = { coins: 0, gems: 0, xp: 0, cup };
        }
        if (!s.userId || status === "abandoned" || out.abandonedBy === s.side) continue;

        const myInn = e.inn.find(i => i.batSide === s.side);
        const oppInn = e.inn.find(i => i.batSide !== s.side);
        let coins = 0, gems = 0, xp = 0, rpDelta = 0, clubPoints = 0, cup: object | null = null;
        const res = room.opts.mode === "practice" ? "none" : outcome;
        if (room.opts.mode === "practice") { coins = Math.min(200, Math.floor((myInn?.score ?? 0) / 2)); xp = 15; }
        else {
          xp = res === "win" ? 60 : res === "loss" ? 25 : 40;
          if (room.opts.mode === "quick" || room.opts.mode === "cup") coins = res === "win" ? 100 : res === "loss" ? 30 : 60;   // P1: cup matches pay Quick rewards
          if (room.opts.mode === "ranked") {
            // P1 finish_match ranked branch. The fee actually charged is read back from the ledger.
            const fee = await this.chargedFee(c, room.id, s.userId);
            const rpNow = (await c.query("select rp from profiles where user_id = $1", [s.userId])).rows[0]?.rp ?? 0;
            if (res === "win") { coins = fee * RANKED.coinMult; rpDelta = RANKED.winRp; clubPoints = CLUB_RULES.rankedWinPoints; }
            else if (res === "loss") rpDelta = -Math.min(RANKED.lossRp, rpNow);
            else coins = fee;
          }
          if (room.opts.mode === "cup" && room.opts.cupId) {
            const score = myInn && oppInn ? `${myInn.score}/${myInn.wkts} – ${oppInn.score}/${oppInn.wkts}` : undefined;
            cup = await this.cups?.recordResultIn(c, room.opts.cupId, room.id, s.userId, res as "win" | "loss" | "tie", score) ?? null;
          }
          if (room.opts.mode === "tour") {
            const t = await this.tour(room.opts.stadium);
            if (t && res === "win") {
              coins = t.reward; clubPoints = CLUB_RULES.tourWinPoints;
              const tp = await c.query(
                `insert into tour_progress(user_id, tour_id, wins, played, completed) values ($1, $2, 1, 1, false)
                 on conflict (user_id, tour_id) do update set wins = tour_progress.wins + 1, played = tour_progress.played + 1, updated_at = now()
                 returning wins`, [s.userId, t.id]);
              if (tp.rows[0].wins === 3) { gems = 50; await c.query("update tour_progress set completed = true where user_id = $1 and tour_id = $2", [s.userId, t.id]); }
            } else if (t) {
              await c.query(`insert into tour_progress(user_id, tour_id, wins, played) values ($1, $2, 0, 1)
                             on conflict (user_id, tour_id) do update set played = tour_progress.played + 1, updated_at = now()`, [s.userId, t.id]);
              if (res === "tie") coins = t.fee;   // refund on a tie (Phase 1)
            }
          }
          // private (friend) matches: XP only, no coins — keeps the economy closed to collusion farming
        }
        const key = (cur: string) => `match:${room.id}:reward:${s.userId}:${cur}`;
        if (coins > 0) await this.ledger.applyIn(c, { userId: s.userId, currency: "coins", amount: coins, reason: "match_reward", refType: "match", refId: room.id, idempotencyKey: key("coins") });
        if (gems > 0) await this.ledger.applyIn(c, { userId: s.userId, currency: "gems", amount: gems, reason: "tour_complete", refType: "match", refId: room.id, idempotencyKey: key("gems") });

        const top = myInn ? Math.max(0, ...myInn.order.map(b => b.runs)) : 0;
        // Phase 1 add_xp(): xp is progress inside the current level; a level-up costs 150 + level*100 xp and pays 10 gems
        const prof = (await c.query("select level, xp from profiles where user_id = $1 for update", [s.userId])).rows[0];
        const lv = levelUp(prof?.level ?? 1, (prof?.xp ?? 0) + xp);
        if (lv.ups > 0) await this.ledger.applyIn(c, { userId: s.userId, currency: "gems", amount: lv.ups * 10, reason: "level_up", refType: "match", refId: room.id, idempotencyKey: key("levelup-gems") });
        await c.query(
          `update profiles set xp = $2, level = $12,
             matches = matches + $3, wins = wins + $4, losses = losses + $5, ties = ties + $6,
             runs = runs + $7, sixes = sixes + $8, fours = fours + $9, wickets = wickets + $10, best_score = greatest(best_score, $11),
             rp = greatest(0, rp + $13), updated_at = now()
           where user_id = $1`,
          [s.userId, lv.xp, res === "none" ? 0 : 1, res === "win" ? 1 : 0, res === "loss" ? 1 : 0, res === "tie" ? 1 : 0,
           myInn?.score ?? 0, myInn?.sixes ?? 0, myInn?.fours ?? 0, oppInn?.wkts ?? 0, top, lv.level, rpDelta]);
        await ClubsService.addPointsIn(c, s.userId, clubPoints);
        rewards[s.userId] = { coins, gems: gems + lv.ups * 10, xp, level: lv.level, levelUps: lv.ups, rpDelta, clubPoints, ...(cup ? { cup } : {}) };
      }
    });
    return rewards;
  }

  /** Entry fee actually debited for this match (0 if none). */
  private async chargedFee(c: PoolClient, matchId: string, userId: string): Promise<number> {
    const r = await c.query("select amount from wallet_transactions where idempotency_key = $1", [`match:${matchId}:fee:${userId}`]);
    return r.rowCount ? -Number(r.rows[0].amount) : 0;
  }
}

/** Same as Phase 1 `add_xp`: returns the new level, the remaining in-level xp and the number of level-ups. */
export function levelUp(level: number, xp: number) {
  let ups = 0;
  while (xp >= 150 + level * 100) { xp -= 150 + level * 100; level++; ups++; }
  return { level, xp, ups };
}
