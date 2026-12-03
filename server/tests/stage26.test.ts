// Stage 2.6 end-to-end: clubs + roles + realtime chat, ranked (RP + club points), server Kings Cup, automatic season reset.
// Real PostgreSQL, real HTTP + WebSocket, fake Phase 1 auth.
import { test, before, after } from "node:test";
import assert from "node:assert/strict";
import { Bot, Stack, startStack } from "./support/harness";
import { tx } from "../src/db/pool";
import { CLUB_RULES, CUP, SEASON_REWARDS } from "../src/modules/rules/progression";
import { drawBracket } from "../src/modules/cup/cup.service";

const ADMIN = "admin-token-for-tests-0123456789";
let S: Stack;
const uid = async (token: string) => (await S.api("GET", "/v1/me", token)).body.id as string;
const wallet = async (token: string) => (await S.api("GET", "/v1/me", token)).body.wallet as { coins: number; gems: number };

before(async () => { S = await startStack({ pgPort: 54340, adminToken: ADMIN }); }, { timeout: 120_000 });
after(async () => { await S?.stop(); });

// ------------------------------------------------------------------ clubs
test("clubs: create costs 1000 coins (rolled back if unaffordable), P1 name rules, one club per player", async () => {
  const carol = S.user({ username: "carol", coins: 1500 });
  const poor = S.user({ username: "poorpete", coins: 500 });
  assert.equal((await S.api("POST", "/v1/clubs", carol, { name: "ab" })).body.error, "invalid_club_name");
  assert.equal((await S.api("POST", "/v1/clubs", carol, { name: "Bad$Name" })).body.error, "invalid_club_name");
  const r = await S.api("POST", "/v1/clubs", carol, { name: "Lucknow Lions", logo: "🦁", description: "Play daily!" });
  assert.equal(r.status, 201, JSON.stringify(r.body));
  assert.equal(r.body.club.tag, "LUCK");
  assert.equal(r.body.members.length, 1); assert.equal(r.body.members[0].role, "owner");
  assert.equal((await wallet(carol)).coins, 500);
  assert.equal((await S.api("POST", "/v1/clubs", carol, { name: "Second Club" })).body.error, "already_in_club");

  const p = await S.api("POST", "/v1/clubs", poor, { name: "Pete Club" });
  assert.equal(p.status, 402); assert.equal(p.body.error, "insufficient_coins");
  const list = (await S.api("GET", "/v1/clubs?q=pete", poor)).body.clubs;
  assert.equal(list.length, 0, "club insert rolled back with the failed payment");
  assert.equal((await wallet(poor)).coins, 500);

  const rich = S.user({ username: "richie", coins: 5000 });
  assert.equal((await S.api("POST", "/v1/clubs", rich, { name: "lucknow LIONS" })).body.error, "club_name_taken");
  assert.equal((await wallet(rich)).coins, 5000);
});

test("clubs: realtime chat, P1 rate limit (3 per 10 s), roles, kick, owner hand-over and empty-club delete", async () => {
  const carol = "tok-carol";
  const dave = S.user({ username: "dave" }), erin = S.user({ username: "erin", level: 4 });
  const club = (await S.api("GET", "/v1/clubs/mine", carol)).body.club;
  assert.equal((await S.api("POST", `/v1/clubs/${club.id}/join`, dave)).status, 200);
  assert.equal((await S.api("POST", `/v1/clubs/${club.id}/join`, erin)).status, 200);
  assert.equal((await S.api("POST", `/v1/clubs/${club.id}/join`, erin)).body.error, "already_in_club");

  const daveWs = await new Bot(S, dave, "dave-ws", false).connect();
  const sent = await S.api("POST", "/v1/clubs/mine/messages", carol, { body: "  Hello\u0007 team!\u202e  " });
  assert.equal(sent.status, 201); assert.equal(sent.body.message.body, "Hello team!");
  const push = await daveWs.wait(m => m.type === "CLUB_MESSAGE" && m.message.kind === "chat");
  assert.equal(push.message.body, "Hello team!"); assert.equal(push.message.username, "carol");

  await S.api("POST", "/v1/clubs/mine/messages", carol, { body: "two" });
  await S.api("POST", "/v1/clubs/mine/messages", carol, { body: "three" });
  const fourth = await S.api("POST", "/v1/clubs/mine/messages", carol, { body: "four" });
  assert.equal(fourth.status, 429); assert.equal(fourth.body.error, "slow_down");
  const feed = (await S.api("GET", "/v1/clubs/mine/messages?limit=50", dave)).body.messages;
  assert.deepEqual(feed.filter((m: any) => m.kind === "chat").map((m: any) => m.body), ["Hello team!", "two", "three"]);
  assert.ok(feed.some((m: any) => m.kind === "system" && /dave joined/.test(m.body)));
  for (let i = 1; i < feed.length; i++) assert.ok(feed[i].id > feed[i - 1].id, "ascending order");
  const longMsg = await S.api("POST", "/v1/clubs/mine/messages", dave, { body: "x".repeat(500) });
  assert.equal(longMsg.body.message.body.length, CLUB_RULES.chatMax);

  const erinId = await uid(erin), daveId = await uid(dave), carolId = await uid(carol);
  assert.equal((await S.api("POST", `/v1/clubs/members/${erinId}/kick`, dave)).body.error, "not_allowed");
  assert.equal((await S.api("POST", `/v1/clubs/members/${daveId}/role`, carol, { role: "admin" })).status, 200);
  assert.equal((await S.api("POST", `/v1/clubs/members/${carolId}/kick`, dave)).body.error, "not_allowed", "admin can't kick the owner");
  assert.equal((await S.api("POST", `/v1/clubs/members/${erinId}/kick`, dave)).status, 200);
  assert.equal((await S.api("POST", "/v1/clubs/mine/messages", erin, { body: "hi?" })).body.error, "not_in_club");
  assert.equal((await S.api("PATCH", "/v1/clubs/mine", dave, { minLevel: 5, isOpen: true })).body.club.minLevel, 5);
  assert.equal((await S.api("POST", `/v1/clubs/${club.id}/join`, erin)).body.error, "level_too_low");

  const left = await S.api("POST", "/v1/clubs/leave", carol);
  assert.equal(left.body.clubDeleted, false);
  const after1 = (await S.api("GET", `/v1/clubs/${club.id}`, dave)).body;
  assert.equal(after1.club.ownerId, daveId, "admin inherits ownership");
  assert.equal(after1.members[0].role, "owner");
  assert.equal((await S.api("POST", "/v1/clubs/leave", dave)).body.clubDeleted, true);
  assert.equal((await S.api("GET", `/v1/clubs/${club.id}`, dave)).status, 404);
  daveWs.close();
});

test("clubs: 40 players racing for seats → exactly 30 members", async () => {
  const owner = S.user({ username: "seatowner", coins: 2000 });
  const club = (await S.api("POST", "/v1/clubs", owner, { name: "Full House" })).body.club;
  const tokens = Array.from({ length: 40 }, (_, i) => S.user({ username: `racer${String(i).padStart(2, "0")}` }));
  for (const t of tokens) await uid(t);                                // migrate first so the race is only about seats
  const res = await Promise.all(tokens.map(t => S.api("POST", `/v1/clubs/${club.id}/join`, t)));
  assert.equal(res.filter(r => r.status === 200).length, CLUB_RULES.maxMembers - 1);
  assert.ok(res.filter(r => r.status !== 200).every(r => r.body.error === "club_full"));
  assert.equal((await S.api("GET", `/v1/clubs/${club.id}`, owner)).body.members.length, CLUB_RULES.maxMembers);
});

// ------------------------------------------------------------------ ranked
test("ranked vs AI: league fee, P1 rewards, RP change and club points (+15 on a win)", async () => {
  const frank = S.user({ username: "frank", coins: 3000 });
  await S.api("POST", "/v1/clubs", frank, { name: "Frank Club" });
  const before = await wallet(frank);                                   // 2000 after the club
  const b = await new Bot(S, frank, "frank").connect();
  b.send({ type: "JOIN_MATCH", mode: "ranked" });
  const st = await b.wait(m => m.type === "MATCH_STARTED");
  assert.equal(st.overs, 3);
  assert.equal(st.sides[1].ai, true);
  const end = await b.wait(m => m.type === "MATCH_END", 180_000);
  const r = end.rewards;
  const fee = 100;                                                      // Beginner league (rp 0)
  const expect = end.result === "win" ? { coins: fee * 2, rp: 25, club: 15 } : end.result === "loss" ? { coins: 0, rp: 0, club: 0 } : { coins: fee, rp: 0, club: 0 };
  assert.equal(r.coins, expect.coins); assert.equal(r.rpDelta, expect.rp); assert.equal(r.clubPoints, expect.club);
  const me = (await S.api("GET", "/v1/me", frank)).body;
  assert.equal(me.wallet.coins, before.coins - fee + r.coins);
  assert.equal(me.profile.rp, expect.rp);
  assert.equal((await S.api("GET", "/v1/clubs/mine", frank)).body.club.points, expect.club);
  b.close();
});

// ------------------------------------------------------------------ Kings Cup
test("cup: 8-team draw is deterministic and contains the player once", () => {
  const a = drawBracket(12345, "me"), b = drawBracket(12345, "me");
  assert.deepEqual(a, b);
  assert.equal(a.teams.length, 8); assert.equal(a.teams.filter(t => t.user).length, 1);
  assert.equal(new Set(a.teams.map(t => t.name)).size, 8);
  assert.equal(a.rounds[0].length, 4);
});

test("cup over WS: start, one active cup, can't forfeit mid-match, QF result advances or eliminates with a full bracket", async () => {
  const gina = S.user({ username: "gina" });
  const s = await S.api("POST", "/v1/cup/start", gina);
  assert.equal(s.status, 201); assert.equal(s.body.cup.round, 1);
  assert.equal((await S.api("POST", "/v1/cup/start", gina)).body.error, "cup_active");
  const next = (await S.api("GET", "/v1/cup/next", gina)).body;
  assert.equal(next.strength, CUP.roundStrength[0]); assert.equal(next.roundName, "Quarter-final");

  const b = await new Bot(S, gina, "gina").connect();
  b.send({ type: "JOIN_MATCH", mode: "cup" });
  const st = await b.wait(m => m.type === "MATCH_STARTED");
  assert.equal(st.overs, CUP.overs); assert.equal(st.stadium, next.stadium); assert.equal(st.sides[1].name, next.name);
  assert.equal((await S.api("POST", "/v1/cup/forfeit", gina)).body.error, "cup_match_in_progress");
  const end = await b.wait(m => m.type === "MATCH_END", 180_000);
  assert.ok([100, 30, 60].includes(end.rewards.coins), "cup matches pay Quick rewards (P1)");
  assert.ok(end.rewards.cup, "MATCH_END carries the cup outcome");

  const cup = (await S.api("GET", "/v1/cup", gina)).body.cup;
  assert.ok(cup.bracket.rounds[0].every((t: any) => t.winner !== null), "all quarter-finals decided");
  if (end.result === "win") {
    assert.equal(cup.status, "active"); assert.equal(cup.round, 2);
    assert.equal(cup.bracket.rounds[1].length, 2);
    assert.equal((await S.api("GET", "/v1/cup/next", gina)).body.strength, CUP.roundStrength[1]);
  } else {
    assert.equal(cup.status, "eliminated", "P1: anything but a win knocks you out");
    assert.equal(cup.bracket.rounds.length, 3);
    assert.ok(cup.bracket.rounds[2][0].winner !== null, "rest of the bracket simulated to a champion");
  }
  b.close();
});

test("cup: champion prize paid once, titles counted, replays ignored; abandoning a cup match eliminates", async () => {
  const hank = S.user({ username: "hank" });
  await S.api("POST", "/v1/cup/start", hank);
  const hankId = await uid(hank);
  const w0 = await wallet(hank);
  const cupId = (await S.db.query("select id from cup_tournaments where user_id = $1 and status = 'active'", [hankId])).rows[0].id;
  let lastMatch = "";
  for (let round = 1; round <= 3; round++) {
    await tx(S.db, async c => {
      const m = (await c.query(`insert into matches(mode, status, overs, difficulty, seed, ruleset_version, created_by, cup_id)
                                values ('cup', 'live', 2, 'normal', 1, 'test', $1, $2) returning id`, [hankId, cupId])).rows[0].id;
      await S.sys.cups.bindMatchIn(c, cupId, hankId, m);
      const r = await S.sys.cups.recordResultIn(c, cupId, m, hankId, "win", "test");
      assert.ok(r);
      lastMatch = m;
    });
  }
  const cup = (await S.api("GET", "/v1/cup", hank)).body;
  assert.equal(cup.cup.status, "champion"); assert.equal(cup.titles, 1); assert.equal(cup.cup.rewardClaimed, true);
  const replay = await tx(S.db, c => S.sys.cups.recordResultIn(c, cupId, lastMatch, hankId, "win"));
  assert.equal(replay, null, "a finished cup can't pay twice");
  const w1 = await wallet(hank);
  assert.equal(w1.coins - w0.coins, CUP.championReward.coins); assert.equal(w1.gems - w0.gems, CUP.championReward.gems);

  // abandon: start a new cup, join its match, disconnect for good
  await S.api("POST", "/v1/cup/start", hank);
  const b = await new Bot(S, hank, "hank", false).connect();
  b.send({ type: "JOIN_MATCH", mode: "cup" });
  await b.wait(m => m.type === "MATCH_STARTED");
  b.close();
  let status = "active";
  for (let i = 0; i < 40 && status === "active"; i++) {
    await new Promise(r => setTimeout(r, 250));
    status = (await S.api("GET", "/v1/cup", hank)).body.cup.status;
  }
  assert.equal(status, "eliminated");
  assert.deepEqual(await S.sys.ledger.audit(), []);
});

// ------------------------------------------------------------------ seasons
test("season reset: rewards by final league for ranked players only, soft RP reset, club points reset, next season opens, never pays twice", async () => {
  const ivy = S.user({ username: "ivy", rp: 950 }), jack = S.user({ username: "jack", rp: 2100 }), kim = S.user({ username: "kim", rp: 30 });
  const [ivyId, jackId, kimId] = [await uid(ivy), await uid(jack), await uid(kim)];
  await S.db.query("update seasons set starts_at = now() - interval '2 days' where status = 'active'");
  for (const u of [ivyId, jackId]) {               // one completed ranked match each in the season window
    const m = (await S.db.query(`insert into matches(mode, status, overs, difficulty, seed, ruleset_version, created_by, completed_at)
                                 values ('ranked', 'completed', 3, 'normal', 1, 'test', $1, now()) returning id`, [u])).rows[0].id;
    await S.db.query("insert into match_players(match_id, side, user_id, is_ai, team_name, lineup) values ($1, 1, $2, false, 'x', '[]')", [m, u]);
  }
  const frankClubPts = (await S.db.query("select coalesce(sum(points), 0)::int as p from clubs")).rows[0].p;
  // everyone with a completed ranked match this season (ivy, jack, and frank from the ranked test) gets paid
  const participants = (await S.db.query(
    `select count(distinct mp.user_id)::int as n from match_players mp join matches m on m.id = mp.match_id
      where mp.user_id is not null and m.mode = 'ranked' and m.status = 'completed'`)).rows[0].n;
  assert.equal(participants, 3);
  const w = { ivy: await wallet(ivy), jack: await wallet(jack), kim: await wallet(kim) };
  const listener = await new Bot(S, kim, "kim-ws", false).connect();

  assert.deepEqual(await S.sys.seasons.tick(), [], "nothing closes before ends_at");
  assert.equal((await S.api("POST", "/v1/admin/seasons/close-now", undefined, {}, { "x-admin-token": "wrong" })).status, 403);
  const closed = await S.api("POST", "/v1/admin/seasons/close-now", undefined, {}, { "x-admin-token": ADMIN });
  assert.equal(closed.status, 200, JSON.stringify(closed.body));
  assert.equal(closed.body.closed.length, 1);
  assert.equal(closed.body.current.name, "Season 2");
  const pushed = await listener.wait(m => m.type === "SEASON_ENDED");
  assert.equal(pushed.name, "Season 1 — Kings Rising");

  const d = { ivy: await wallet(ivy), jack: await wallet(jack), kim: await wallet(kim) };
  assert.deepEqual([d.ivy.coins - w.ivy.coins, d.ivy.gems - w.ivy.gems], [SEASON_REWARDS.champion.coins, SEASON_REWARDS.champion.gems]);
  assert.deepEqual([d.jack.coins - w.jack.coins, d.jack.gems - w.jack.gems], [SEASON_REWARDS.legend.coins, SEASON_REWARDS.legend.gems]);
  assert.deepEqual(d.kim, w.kim, "no ranked match → no season reward");
  const rp = async (t: string) => (await S.api("GET", "/v1/me", t)).body.profile.rp;
  assert.deepEqual([await rp(ivy), await rp(jack), await rp(kim)], [475, 1050, 15]);
  assert.equal((await S.db.query("select coalesce(sum(points), 0)::int as p from clubs")).rows[0].p, 0);
  const summary = (await S.db.query("select summary from seasons where status = 'closed'")).rows[0].summary;
  assert.equal(summary.rewarded, participants);
  if (frankClubPts > 0) assert.ok(summary.topClubs.length > 0);
  const hist = (await S.api("GET", "/v1/league/history", ivy)).body.seasons;
  assert.equal(hist[0].tier, "champion"); assert.equal(hist[0].newRp, 475);

  // three instances ticking at once after Season 2 ends → exactly one close, one active season
  await S.db.query("update seasons set starts_at = now() - interval '2 minutes', ends_at = now() - interval '1 minute' where status = 'active'");
  const runs = await Promise.all([S.sys.seasons.tick(), S.sys.seasons.tick(), S.sys.seasons.tick()]);
  assert.equal(runs.flat().length, 1);
  const seasons = (await S.db.query("select name, status from seasons order by id")).rows;
  assert.deepEqual(seasons.map(s => s.status), ["closed", "closed", "active"]);
  assert.equal((await S.db.query("select count(*)::int as n from season_rewards_claimed")).rows[0].n, participants);
  assert.deepEqual(await S.sys.ledger.audit(), []);

  const league = (await S.api("GET", "/v1/league", ivy)).body;
  assert.equal(league.season.name, "Season 3");
  // Season 2 closed exactly once despite 3 concurrent ticks: 475 → 237 (three resets would give 59)
  assert.equal(league.me.rp, 237);
  assert.equal(league.me.league.id, "amateur");
  assert.equal(league.me.rpToNext, 500 - 237);
  assert.equal(league.leagues.length, 7);
  assert.ok(league.top.length > 0 && league.top[0].rank === 1);
  listener.close();
});

test("WS ABANDON: quick match ends without rewards and repeats never pay", async () => {
  const token = S.user({ username: "quitquick", coins: 1500 });
  const bot = await new Bot(S, token, "quit-quick", false).connect();
  try {
    bot.send({ type: "JOIN_MATCH", mode: "quick", overs: 2 });
    await bot.wait(m => m.type === "MATCH_STARTED");
    bot.send({ type: "ABANDON" });
    const end = await bot.wait(m => m.type === "MATCH_END");
    assert.equal(end.abandonedBy, 1);
    assert.deepEqual(end.rewards, {});
    assert.equal((await wallet(token)).coins, 1500);
    bot.send({ type: "ABANDON" });
    bot.send({ type: "PING", t: 1234567 });
    await bot.wait(m => m.type === "PONG" && m.t === 1234567);
    assert.equal((await wallet(token)).coins, 1500);
    const status = await S.db.query("select status from matches where id = $1", [end.matchId]);
    assert.equal(status.rows[0].status, "abandoned");
  } finally { bot.close(); }
});

test("WS ABANDON: cup round eliminates immediately and next cup can start", async () => {
  const token = S.user({ username: "quitcup", coins: 1500 });
  assert.equal((await S.api("POST", "/v1/cup/start", token)).status, 201);
  const bot = await new Bot(S, token, "quit-cup", false).connect();
  try {
    bot.send({ type: "JOIN_MATCH", mode: "cup" });
    await bot.wait(m => m.type === "MATCH_STARTED");
    bot.send({ type: "ABANDON" });
    await bot.wait(m => m.type === "MATCH_END");
    assert.equal((await S.api("GET", "/v1/cup", token)).body.cup.status, "eliminated");
    assert.equal((await wallet(token)).coins, 1500);
    assert.equal((await S.api("POST", "/v1/cup/start", token)).status, 201);
  } finally { bot.close(); }
});

test("WS ABANDON: waiting private room closes safely without an innings or rewards", async () => {
  const token = S.user({ username: "quitwaiting", coins: 1500 });
  const bot = await new Bot(S, token, "quit-waiting", false).connect();
  try {
    bot.send({ type: "JOIN_MATCH", mode: "private", roomCode: "QUITWAIT", overs: 2 });
    await bot.wait(m => m.type === "WAITING_FOR_OPPONENT");
    bot.send({ type: "ABANDON" });
    const end = await bot.wait(m => m.type === "MATCH_END");
    assert.deepEqual(end.rewards, {});
    assert.equal((await wallet(token)).coins, 1500);
  } finally { bot.close(); }
});

test("WS timing guide survives reconnect with canonical snapshot", async () => {
  const token = S.user({ username: "timingguide" });
  const bot = await new Bot(S, token, "timing-guide", false).connect();
  let resumed: Bot | undefined;
  try {
    bot.send({ type: "JOIN_MATCH", mode: "practice", overs: 1 });
    await bot.wait(m => m.type === "MATCH_STARTED");
    const ball = await bot.wait(m => m.type === "BALL_RELEASED");
    assert.equal(ball.timingWindows.vearly, .64);
    assert.equal(ball.timingWindows.early, .77);
    assert.ok(ball.timingWindows.perfectStart < ball.timingWindows.perfectEnd);
    bot.close();
    resumed = await new Bot(S, token, "timing-resumed", false).connect();
    resumed.send({ type: "RESUME" });
    const state = await resumed.wait(m => m.type === "RESUMED");
    assert.equal(state.snapshot.batSide, 1);
    if (state.ball) assert.equal(state.ball.timingWindows.vearly, .64);
    resumed.send({ type: "ABANDON" });
    await resumed.wait(m => m.type === "MATCH_END");
  } finally { bot.close(); resumed?.close(); }
});
