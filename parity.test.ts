// Server rules must match the Phase 1 engine bit-for-bit (same vectors the Unity C# port passes).
import { test } from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import * as R from "../src/modules/rules/rules";
import { MatchEngine } from "../src/modules/rules/matchEngine";

// vectors live in the monorepo (tools/parity). In a server-only checkout the vector tests are skipped, not failed.
const vectorsPath = [path.join(__dirname, "../../../tools/parity/vectors.json"), path.join(__dirname, "../../tests/fixtures/vectors.json")]
  .find(p => fs.existsSync(p));
if (!vectorsPath) console.warn("[parity] vectors.json not found (server-only checkout) — skipping parity tests");
const V = vectorsPath ? JSON.parse(fs.readFileSync(vectorsPath, "utf8")) : { ratings: [], teams: [], cases: [] };
const P = (kl: string) => { const [k, l] = kl.split(":"); return R.cardToPlayer(k, +l)!; };

test("card ratings (70 cards x levels 1/5/10)", { skip: !vectorsPath }, () => {
  for (const r of V.ratings) { const p = R.cardToPlayer(r.key, r.level)!; assert.equal(p.b, r.b, r.key); assert.equal(p.bo, r.bo, r.key); }
});

test("AI teams and batting order", { skip: !vectorsPath }, () => {
  for (const t of V.teams) {
    const team = R.aiTeam(t.strength, t.seed);
    assert.deepEqual(team.map(p => p.key + ":" + p.level), t.keys);
    assert.deepEqual(R.battingOrder(team).map(p => p.key), t.order);
  }
});

test("4000 seeded ball cases (bat, bowl, plan, timing, extras)", { skip: !vectorsPath }, () => {
  let n = 0;
  for (const c of V.cases) {
    const x = c.ctx;
    const ctx: R.BallContext = { striker: P(x.striker), bowler: P(x.bowler), field: x.field, frontFoot: x.foot === "front", power: x.power,
      diff: x.diff, overs: x.overs, balls: x.balls, score: x.score, target: x.target };
    const rng = R.mulberry32(c.seed);
    const tag = `${c.kind}#${c.seed}`;
    const same = (o: R.Outcome, js: any) => {
      assert.equal(o.wicket, js.wicket, tag); assert.equal(o.runs, js.runs, tag);
      assert.equal(o.howOut || "", js.howOut || "", tag); assert.equal(o.boundary, js.boundary ?? null, tag);
    };
    if (c.kind === "bat") { assert.equal(R.computeQuality(c.ball, ctx.bowler.bo), c.ball.quality); same(R.resolveBat(c.shot, c.timing, c.ball, ctx, rng), c.o); }
    else if (c.kind === "bowl") same(R.resolveBowl(c.ball, ctx, rng), c.o);
    else if (c.kind === "plan") {
      const b = R.planBallAI(ctx, rng);
      assert.deepEqual({ ...b, extra: b.extra ?? null }, { ...c.plan, extra: c.plan.extra ?? null }, tag);
      assert.equal(R.ballDurationMs(b, ctx.diff), c.dur, tag);
    } else if (c.kind === "timing") {
      const ps = [.6, .65, .7, .76, .8, .87, .9, .95, 1.0, 1.03, 1.05, 1.1, 1.12, 1.15, 1.17, 1.2];
      assert.deepEqual(ps.map(p => R.classifyTiming(p, ctx)), c.timings, tag);
    } else assert.equal(R.rollUserExtra(c.ball, rng), c.extra, tag);
    n++;
  }
  assert.equal(n, 4000);
});

test("300 full AI-vs-AI matches finish with consistent totals", () => {
  const rng = R.mulberry32(7);
  for (let m = 0; m < 300; m++) {
    const e = new MatchEngine({ overs: [1, 2, 5, 20][m % 4], difficulty: "normal", side1BatsFirst: m % 2 === 0,
      side1: { name: "A", short: "A", players: R.aiTeam(60, 1000 + m), userId: null }, side2: { name: "B", short: "B", players: R.aiTeam(80, 5000 + m), userId: null } });
    let guard = 0;
    while (!e.matchOver && guard++ < 2000) {
      const ctx = e.context("balanced");
      const d = R.planBallAI(ctx, rng);
      const o = d.extra ? R.resolveExtra(d, rng) : R.resolveBowl(d, ctx, rng);
      if (e.apply(o).inningsOver) e.endInnings();
    }
    assert.ok(e.matchOver, "match finished");
    for (const i of e.inn) {
      assert.ok(i.balls <= e.cfg.overs * 6);
      const batRuns = i.order.reduce((s, b) => s + b.runs, 0);
      assert.equal(i.score, batRuns + i.wides + i.noballs, "score = bat runs + extras");
    }
  }
});
