// Kings of Cricket — progression rules for leagues, ranked, clubs, Kings Cup and seasons.
// Values marked P1 are copied from Phase 1 js/rules.js / schema.sql. Values marked NEW are Phase 2 design
// decisions (Phase 1 had no automatic season reset and no cup prize) — tune them here, nowhere else.
import gamedata from "../../data/gamedata.json";

export interface League { id: string; name: string; min: number; fee: number; }

/** P1 LEAGUES (Beginner 0 … God 3000) with their ranked entry fee. */
export const LEAGUES: League[] = (gamedata as any).leagues;
export const leagueFor = (rp: number): League => { let L = LEAGUES[0]; for (const l of LEAGUES) if (rp >= l.min) L = l; return L; };
export const leagueIndex = (rp: number) => LEAGUES.indexOf(leagueFor(rp));

/** P1 RANKED: 3 overs, win +25 RP and fee×2 coins, loss −min(15, rp), tie refunds the fee. */
export const RANKED = { overs: 3, winRp: 25, lossRp: 15, coinMult: 2 };
/** P1 matchmaking bot strength: 60 + leagueIndex×5 + random 0..4. */
export const rankedBotStrength = (rp: number, rand01: number) => 60 + leagueIndex(rp) * 5 + Math.floor(rand01 * 5);

/** P1 CLUB_RULES. */
export const CLUB_RULES = { createCost: 1000, maxMembers: 30, tourWinPoints: 10, rankedWinPoints: 15, chatMax: 200, chatBurst: 3, chatWindowMs: 10_000 };

/** P1 Kings Cup: 3 knockout rounds, 2 overs, the user's opponent strength per round, each match pays Quick rewards. */
export const CUP = {
  overs: 2,
  roundStrength: [60, 68, 76] as const,
  roundNames: ["Quarter-final", "Semi-final", "Final"] as const,
  /** NEW: champion prize on top of the three Quick rewards (P1 only counted titles). */
  championReward: { coins: 300, gems: 5 },
};

/**
 * NEW: end-of-season rewards by final league. Only players who completed at least one ranked match in the
 * season are paid. Roughly: one good ranked win at that league's fee, plus gems from Professional up.
 */
export const SEASON_REWARDS: Record<string, { coins: number; gems: number }> = {
  beginner: { coins: 200, gems: 0 },
  amateur: { coins: 400, gems: 0 },
  professional: { coins: 800, gems: 5 },
  champion: { coins: 1500, gems: 10 },
  master: { coins: 2500, gems: 20 },
  legend: { coins: 4000, gems: 35 },
  god: { coins: 6000, gems: 50 },
};

/** NEW: soft reset — keep half of your RP (rounded down), so top players restart one or two leagues lower. */
export const resetRp = (rp: number) => Math.floor(Math.max(0, rp) / 2);

/** NEW: length of every season after Season 1. */
export const SEASON_LENGTH_DAYS = 42;
