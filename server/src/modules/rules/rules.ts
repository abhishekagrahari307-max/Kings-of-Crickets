// Kings of Cricket — authoritative rules (TypeScript port of Phase 1 engine.js/rules.js).
// Same string ids as Phase 1. Verified bit-for-bit against tools/parity/vectors.json (tests/parity.test.ts),
// exactly like the Unity C# port, so client and server always agree on a seeded ball.
import gamedata from "../../data/gamedata.json";

export type Shot = "defend" | "straight" | "cover" | "pull" | "hook" | "sweep" | "loft";
export type Timing = "vearly" | "early" | "good" | "perfect" | "late" | "vlate" | "leave";
export type Line = "off" | "middle" | "leg";
export type Length = "yorker" | "full" | "good" | "short" | "bouncer";
export type Pace = "slow" | "medium" | "fast";
export type Variation = "stock" | "slower" | "swing" | "offspin" | "legspin" | "arm";
export type FieldSetting = "attack" | "balanced" | "defend";
export type Extra = "wide" | "noball" | null;
export type HowOut = "" | "bowled" | "caught" | "lbw";
export type Difficulty = "easy" | "normal" | "hard";
export type Role = "bat" | "bowl" | "ar";

export const SHOTS: Shot[] = ["defend", "straight", "cover", "pull", "hook", "sweep", "loft"];
export const LINES: Line[] = ["off", "middle", "leg"];
export const LENGTHS: Length[] = ["yorker", "full", "good", "short", "bouncer"];
export const PACES: Pace[] = ["slow", "medium", "fast"];
export const VARIATIONS: Variation[] = ["stock", "slower", "swing", "offspin", "legspin", "arm"];
export const FIELDS: FieldSetting[] = ["attack", "balanced", "defend"];

export interface Player { key: string; n: string; b: number; bo: number; role: Role; style: "pace" | "spin"; ability: string | null; rarity: string; level: number; }
export interface Delivery { line: Line; length: Length; pace: Pace; variation: Variation; quality: number; extra?: Extra; }
export interface Outcome { runs: number; wicket: boolean; howOut: HowOut; boundary: "FOUR" | "SIX" | null; extra: Extra; }
export interface BallContext {
  striker: Player; bowler: Player; field: FieldSetting; frontFoot: boolean; power: boolean; diff: Difficulty;
  overs: number; balls: number; score: number; target: number | null;
}

// ---------------- RNG ----------------
export type Rng = () => number;
export function mulberry32(a: number): Rng {
  return function () {
    a |= 0; a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
export const chance = (r: Rng, p: number) => r() < p;
export const pick = <T>(r: Rng, a: T[]) => a[Math.floor(r() * a.length)];
export function wpick<T>(r: Rng, items: [T, number][]): T {
  let t = 0; for (const [, w] of items) t += w;
  let x = r() * t;
  for (const [v, w] of items) { x -= w; if (x <= 0) return v; }
  return items[items.length - 1][0];
}
const clamp = (v: number, a: number, b: number) => Math.max(a, Math.min(b, v));

// ---------------- cards ----------------
interface CardDef { key: string; name: string; role: Role; style?: "pace" | "spin"; rarity: string; country: string; ability: string | null; attrs: Record<string, number>; ovr: number; }
export const CATALOG: CardDef[] = (gamedata as any).catalog;
export const CARD_BY_KEY: Record<string, CardDef> = Object.fromEntries(CATALOG.map(c => [c.key, c]));
export const STARTERS: string[] = (gamedata as any).starters;
export const STADIUMS: any[] = (gamedata as any).stadiums;

export function cardRatings(card: CardDef, level = 1) {
  const a: Record<string, number> = {};
  for (const k in card.attrs) a[k] = Math.min(99, card.attrs[k] + (level - 1));
  const bat = card.role === "bowl" ? 32 + Math.round(((a.acc2 || 50) - 50) / 5) : Math.round(.35 * a.bat + .2 * a.pow + .3 * a.tim + .15 * a.acc);
  const bowl = card.role === "bat" ? 30 : Math.round(.4 * a.bwl + .2 * (card.style === "spin" ? a.spn : a.pace) + .15 * a.swg + .25 * a.acc2);
  return { bat, bowl, ovr: Math.round(card.ovr + (level - 1)) };
}

export function cardToPlayer(key: string, level = 1): Player | null {
  const c = CARD_BY_KEY[key]; if (!c) return null;
  const r = cardRatings(c, level);
  return { key, n: c.name, b: r.bat, bo: r.bowl, role: c.role, style: c.style || "pace", ability: c.ability, rarity: c.rarity, level };
}

export function battingOrder(players: Player[]) {
  const w: Record<Role, number> = { bat: 0, ar: 1, bowl: 2 };
  return [...players].sort((a, b) => (w[a.role] - w[b.role]) || (b.b - a.b));
}

export function aiTeam(strength: number, seed: number): Player[] {
  let s = seed;
  const rand = () => { s = (s * 1103515245 + 12345) % 2147483648; return s / 2147483648; };
  const pool = [...CATALOG].sort((a, b) => Math.abs(a.ovr - strength) - Math.abs(b.ovr - strength)).slice(0, 32);
  const pickRole = (roles: Role[], n: number) => {
    const out: CardDef[] = []; const cand = pool.filter(c => roles.includes(c.role));
    while (out.length < n && cand.length) { const i = Math.floor(rand() * cand.length); out.push(cand.splice(i, 1)[0]); }
    return out;
  };
  const cards = [...pickRole(["bat"], 6), ...pickRole(["ar"], 1), ...pickRole(["bowl"], 4)];
  while (cards.length < 11) { const c = pool[Math.floor(rand() * pool.length)]; if (!cards.includes(c)) cards.push(c); }
  return cards.map(c => cardToPlayer(c.key, Math.max(1, Math.min(10, 1 + Math.round((strength - c.ovr) / 2))))!);
}

/** User XI from owned cards (key → level) and a saved lineup; tops up with best owned cards, then starters. */
export function userTeam(owned: Record<string, number>, lineup: string[] = []): Player[] {
  const keys: string[] = [];
  for (const k of lineup) if (owned[k] && !keys.includes(k)) keys.push(k);
  const byStrength = Object.keys(owned).sort((a, b) => ((CARD_BY_KEY[b]?.ovr ?? 0) + owned[b]) - ((CARD_BY_KEY[a]?.ovr ?? 0) + owned[a]));
  for (const k of byStrength) { if (keys.length >= 11) break; if (!keys.includes(k)) keys.push(k); }
  for (const k of STARTERS) { if (keys.length >= 11) break; if (!keys.includes(k)) keys.push(k); }
  return keys.slice(0, 11).map(k => cardToPlayer(k, owned[k] || 1)).filter(Boolean) as Player[];
}

// ---------------- delivery ----------------
const lastOvers = (c: BallContext) => c.balls >= (c.overs - 2) * 6;

export function computeQuality(b: { line: Line; length: Length; pace: Pace; variation: Variation }, skill: number) {
  let q = ({ yorker: .78, good: .72, full: .32, short: .46, bouncer: .55 } as Record<Length, number>)[b.length];
  q += b.line === "middle" ? .08 : b.line === "off" ? .04 : -.04;
  q += b.pace === "fast" ? .04 : b.pace === "medium" ? 0 : -.02;
  if (b.variation === "slower" || b.variation === "arm") q += .03;
  if (b.variation === "swing" && (b.length === "good" || b.length === "full")) q += .05;
  q += (skill - 70) / 300;
  return clamp(q, .05, .97);
}

const diffQ = (d: Difficulty) => d === "easy" ? -.08 : d === "hard" ? .08 : 0;
const diffT = (d: Difficulty) => d === "easy" ? 1.2 : d === "hard" ? .86 : 1;

export function planBallAI(c: BallContext, r: Rng): Delivery {
  const spin = c.bowler.style === "spin", death = lastOvers(c);
  const b: Delivery = {
    line: wpick<Line>(r, [["off", 45], ["middle", 35], ["leg", 20]]),
    length: spin ? wpick<Length>(r, [["full", 30], ["good", 50], ["short", 15], ["yorker", 5]])
      : wpick<Length>(r, [["good", 34], ["full", 16], ["short", 16], ["yorker", death ? 28 : 14], ["bouncer", death ? 6 : 12]]),
    pace: spin ? "slow" : wpick<Pace>(r, [["fast", 45], ["medium", 40], ["slow", 15]]),
    variation: spin ? wpick<Variation>(r, [["offspin", 45], ["legspin", 40], ["arm", 15]]) : wpick<Variation>(r, [["stock", 60], ["slower", death ? 25 : 15], ["swing", death ? 15 : 25]]),
    quality: 0,
  };
  b.quality = computeQuality(b, c.bowler.bo) + diffQ(c.diff);
  const x = r();
  b.extra = x < .035 ? "wide" : x < .06 ? "noball" : null;
  if (b.extra === "wide") b.line = "leg";
  return b;
}

export function rollUserExtra(b: { line: Line; length: Length; pace: Pace; variation: Variation }, r: Rng): Extra {
  const wideP = .02 + (b.length === "bouncer" ? .04 : 0) + (b.variation === "swing" ? .03 : 0) + (b.line === "leg" ? .02 : 0);
  const nbP = .015 + (b.length === "yorker" ? .025 : 0) + (b.pace === "fast" ? .01 : 0);
  const x = r();
  return x < wideP ? "wide" : x < wideP + nbP ? "noball" : null;
}

/** Player-bowled delivery (Phase 1 bowlNow): spinners forced slow + spin variations, then extras roll. */
export function makeUserDelivery(sel: { line: Line; length: Length; pace: Pace; variation: Variation }, bowler: Player, r: Rng): Delivery {
  const spin = bowler.style === "spin";
  const spinVar = sel.variation === "offspin" || sel.variation === "legspin" || sel.variation === "arm";
  const b: Delivery = {
    line: sel.line, length: sel.length, pace: spin ? "slow" : sel.pace,
    variation: spin ? (spinVar ? sel.variation : "offspin") : (spinVar ? "stock" : sel.variation), quality: 0,
  };
  b.quality = computeQuality(b, bowler.bo);
  b.extra = rollUserExtra(b, r);
  return b;
}

export function ballDurationMs(b: Delivery, d: Difficulty) {
  let t = b.pace === "fast" ? 680 : b.pace === "slow" ? 1080 : 860;
  if (b.variation === "slower") t *= 1.22;
  return t * diffT(d);
}

// ---------------- timing ----------------
export function timingWindows(c: BallContext) {
  let a = .88, b = 1.02;
  if (c.striker.ability === "Timing Master") { a -= .03; b += .03; }
  if (c.bowler.ability === "Mystery Spin" && c.bowler.style === "spin") { a += .02; b -= .02; }
  if (c.diff === "hard") { a += .015; b -= .015; }
  if (c.diff === "easy") { a -= .02; b += .02; }
  return { vearly: .64, early: .77, perfectStart: a, perfectEnd: b, late: 1.10, vlate: 1.16 };
}
export function classifyTiming(p: number, c: BallContext): Timing {
  const w = timingWindows(c);
  if (p < w.vearly) return "vearly";
  if (p < w.early) return "early";
  if (p < w.perfectStart) return "good";
  if (p <= w.perfectEnd) return "perfect";
  if (p <= w.late) return "good";
  if (p <= w.vlate) return "late";
  return "vlate";
}
export const AUTO_LEAVE_P = 1.2;
export const AI_SWING_P = .96;

// ---------------- outcomes ----------------
type Table = { 4: number; 6: number; 2: number; 1: number; 0: number; W: number };
const BAT_TABLE: Record<Shot, Table> = {
  defend: { 4: 0, 6: 0, 2: 2, 1: 10, 0: 84, W: 4 },
  straight: { 4: 42, 6: 8, 2: 14, 1: 22, 0: 10, W: 4 },
  cover: { 4: 44, 6: 5, 2: 15, 1: 22, 0: 9, W: 5 },
  pull: { 4: 36, 6: 16, 2: 8, 1: 16, 0: 9, W: 15 },
  hook: { 4: 28, 6: 26, 2: 6, 1: 12, 0: 10, W: 18 },
  sweep: { 4: 30, 6: 10, 2: 10, 1: 22, 0: 16, W: 12 },
  loft: { 4: 16, 6: 52, 2: 3, 1: 6, 0: 3, W: 20 },
};

const runsOutcome = (k: number): Outcome => ({ runs: k, wicket: false, howOut: "", boundary: k === 4 ? "FOUR" : k === 6 ? "SIX" : null, extra: null });
const outOutcome = (h: HowOut): Outcome => ({ runs: 0, wicket: true, howOut: h, boundary: null, extra: null });

function finalize(t: Table, r: Rng): Outcome {
  for (const k of [4, 6, 2, 1, 0, "W"] as (keyof Table)[]) t[k] = Math.max(.5, t[k]);
  const k = wpick<number | "W">(r, [[4, t[4]], [6, t[6]], [2, t[2]], [1, t[1]], [0, t[0]], ["W", t.W]]);
  return k === "W" ? outOutcome("") : runsOutcome(k as number);
}

function howOutFor(ball: Delivery, shot: Shot, r: Rng): HowOut {
  if (shot === "loft" || shot === "hook" || shot === "pull") return wpick<HowOut>(r, [["caught", 80], ["bowled", 10], ["lbw", 10]]);
  if (ball.length === "yorker") return wpick<HowOut>(r, [["bowled", 55], ["lbw", 35], ["caught", 10]]);
  if (ball.line === "leg") return wpick<HowOut>(r, [["caught", 75], ["bowled", 25]]);
  return wpick<HowOut>(r, [["caught", 55], ["bowled", 28], ["lbw", 17]]);
}

export function resolveExtra(ball: Delivery, r: Rng): Outcome {
  if (ball.extra === "wide") return { runs: 0, wicket: false, howOut: "", boundary: null, extra: "wide" };
  return { runs: wpick<number>(r, [[0, 55], [1, 35], [2, 10]]), wicket: false, howOut: "", boundary: null, extra: "noball" };
}

function bowlerAbility(t: Table, ball: Delivery, c: BallContext) {
  const ab = c.bowler.ability;
  if (ab === "Yorker King" && ball.length === "yorker") t.W *= 1.4;
  if (ab === "Swing Wizard" && ball.length === "good") t.W *= 1.25;
  if (ab === "Bouncer Beast" && ball.length === "bouncer") t.W *= 1.35;
  if (ab === "Death Specialist" && lastOvers(c)) { t[4] *= .8; t[6] *= .8; }
}
function fieldEffect(t: Table, f: FieldSetting) {
  if (f === "attack") { t.W *= 1.25; t[4] *= 1.15; t[1] *= .85; }
  if (f === "defend") { t.W *= .8; t[4] *= .75; t[6] *= .9; t[1] *= 1.25; t[2] *= 1.2; }
}

export function resolveBat(shot: Shot, timing: Timing, ball: Delivery, c: BallContext, r: Rng): Outcome {
  const bat = c.striker, bowl = c.bowler;
  if (timing === "leave") {
    let bw = 0;
    if (ball.line === "middle" && (ball.length === "good" || ball.length === "full")) bw = .22;
    if (ball.length === "yorker") bw = .32;
    if (ball.line === "off" && ball.length === "good") bw = .06;
    if (chance(r, bw)) return outOutcome(ball.length === "yorker" ? "bowled" : wpick<HowOut>(r, [["bowled", 60], ["lbw", 40]]));
    return runsOutcome(0);
  }
  if (timing === "vlate") {
    if (ball.line !== "leg" && (ball.length === "good" || ball.length === "yorker" || ball.length === "full") && chance(r, .55))
      return outOutcome(wpick<HowOut>(r, [["bowled", 60], ["lbw", 40]]));
    if (chance(r, .12)) return outOutcome("caught");
    return runsOutcome(0);
  }
  if (timing === "vearly") {
    const x = wpick<number>(r, [[0, 70], [1, 14], [-1, bat.ability === "Anchor" ? 9 : 13], [2, 3]]);
    if (x === -1) return outOutcome(wpick<HowOut>(r, [["caught", 70], ["bowled", 30]]));
    return { runs: x, wicket: false, howOut: "", boundary: null, extra: null };
  }
  const t: Table = { ...BAT_TABLE[shot] };
  const add = (k: keyof Table, v: number) => { t[k] = Math.max(0, t[k] + v); };
  const mul = (k: keyof Table, v: number) => { t[k] *= v; };
  if (timing === "good") { add(4, -12); add(6, -5); add(2, 4); add(1, 8); add(0, 2); add("W", 2); }
  if (timing === "early" || timing === "late") { mul(4, .4); mul(6, .3); mul(2, .6); mul(1, .85); add(0, 10); mul("W", 2.1); }
  const L = ball.length;
  if (L === "full") { add(4, 8); add(6, 6); add("W", -2); if (shot === "pull" || shot === "hook") add("W", 7); }
  if (L === "yorker") { add(4, -10); add(6, -7); add("W", 4); if (shot === "straight") add(1, 6); }
  if (L === "short" || L === "bouncer") {
    if (shot === "pull" || shot === "hook") { add(4, 7); add(6, L === "bouncer" && shot === "hook" ? 12 : 7); }
    if (shot === "straight" || shot === "cover" || shot === "sweep") { add(4, -8); add(0, 8); add("W", 6); }
  }
  if (L === "good" && shot === "loft") add("W", 5);
  if (ball.line === "off" && shot === "cover") add(4, 6);
  if (ball.line === "leg" && (shot === "pull" || shot === "sweep")) add(4, 6);
  if (ball.line === "middle" && shot === "straight") add(4, 6);
  if (ball.line === "off" && (shot === "pull" || shot === "sweep")) add("W", 4);
  if (bowl.style === "spin") { if (shot === "sweep") add(4, 6); if (shot === "loft") add(6, 4); if (ball.variation === "legspin") add("W", 2); }
  if (ball.variation === "slower" && timing !== "perfect") { add(0, 6); add("W", 3); }
  if (ball.variation === "swing" && (L === "good" || L === "full")) add("W", 3);
  const wantFront = L === "yorker" || L === "full" || L === "good";
  if (c.frontFoot !== wantFront) { add("W", 3); mul(4, .8); mul(6, .8); } else mul(4, 1.08);
  if (c.power && shot !== "defend") { mul(6, 1.45); mul(4, 1.15); mul("W", 1.5); mul(1, .7); }
  if (ball.quality > .8) { add("W", 4); add(4, -6); }
  {
    const g = clamp((bowl.bo - bat.b) / 100, -.35, .45);
    mul("W", clamp(1 + g * 2.6, .45, 2.4)); mul(4, clamp(1 - g * 1.6, .45, 1.5)); mul(6, clamp(1 - g * 1.9, .4, 1.6)); mul(0, 1 + Math.max(0, g));
  }
  if (bat.ability === "Six Machine" && shot === "loft") mul(6, 1.35);
  if (bat.ability === "Anchor") mul("W", .75);
  if (bat.ability === "Finisher" && lastOvers(c)) { mul(4, 1.25); mul(6, 1.25); }
  if (bat.ability === "Gap Finder" && shot !== "loft") { mul(2, 1.2); mul(4, 1.2); }
  bowlerAbility(t, ball, c);
  fieldEffect(t, c.field);
  const o = finalize(t, r);
  if (o.wicket) o.howOut = howOutFor(ball, shot, r);
  return o;
}

export function resolveBowl(ball: Delivery, c: BallContext, r: Rng): Outcome {
  const bat = c.striker, bowl = c.bowler, q = ball.quality;
  const t: Table = { 0: 20 + q * 30, 1: 26, 2: 8, 4: 16 - q * 10, 6: 8 - q * 5, W: 6 + q * 12 };
  {
    const g = clamp((bat.b - bowl.bo) / 100, -.4, .45);
    t[4] *= clamp(1 + g * 2.4, .4, 2.1); t[6] *= clamp(1 + g * 2.8, .35, 2.3); t.W *= clamp(1 - g * 1.9, .4, 1.8); t[0] *= clamp(1 - g, .6, 1.4);
  }
  const L = ball.length;
  if (L === "full") { t[4] += 10; t[6] += 8; t[0] -= 8; }
  if (L === "short" && ball.line === "leg") { t[4] += 6; t[6] += 6; }
  if (L === "bouncer") { t[0] += 6; t.W += 2; t[6] += 3; }
  if (L === "yorker") { t[0] += 8; t.W += 3; t[4] -= 8; }
  if (L === "short" && ball.line === "off") t[0] += 4;
  if (ball.variation === "slower") { if (chance(r, .25)) t[4] += 6; else { t.W += 3; t[0] += 5; } }
  if (ball.variation === "swing" && (L === "good" || L === "full")) t.W += 3;
  if (ball.variation === "legspin") { t.W += 3; t[4] += 2; }
  if (ball.variation === "arm" && ball.line !== "leg") t.W += 2;
  if (c.target) {
    const need = c.target - c.score, left = c.overs * 6 - c.balls, rr = need / Math.max(1, left);
    if (rr > 1.5) { t[4] += 8; t[6] += 8; t.W += 5; } else if (rr < .7) { t.W -= 2; t[1] += 6; }
  }
  if (lastOvers(c) && !c.target) { t[4] += 4; t[6] += 4; t.W += 2; }
  if (bat.ability === "Anchor") t.W *= .75;
  if (bat.ability === "Finisher" && lastOvers(c)) { t[4] *= 1.25; t[6] *= 1.25; }
  bowlerAbility(t, ball, c);
  fieldEffect(t, c.field);
  const o = finalize(t, r);
  if (o.wicket) {
    o.howOut = wpick<HowOut>(r, [["bowled", 40], ["caught", 42], ["lbw", 18]]);
    if (o.howOut === "lbw" && ball.line === "leg") o.howOut = "caught";
  }
  return o;
}

export const outcomeLabel = (o: Outcome) => o.wicket ? "W" : o.extra === "wide" ? "wd" : o.extra === "noball" ? "nb" : String(o.runs);
