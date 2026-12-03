// Kings of Cricket — league seasons: standings, leaderboard and the AUTOMATIC season reset
// (Phase 1 audit: "League Season Reset was not automatic").
//
// Closing a season (one transaction, guarded by an advisory lock, every payout idempotent):
//   1. everyone who completed ≥1 ranked match in the season window gets the reward for their final league
//   2. every player's RP is soft-reset (resetRp)
//   3. club league points are recorded in the summary and reset to 0
//   4. the season is closed and the next one opens (SEASON_LENGTH_DAYS), catching up if the server was down
import { Pool, PoolClient } from "pg";
import { LedgerService } from "../economy/ledger.service";
import { Notifier, nullNotifier } from "../clubs/clubs.service";
import { LEAGUES, SEASON_LENGTH_DAYS, SEASON_REWARDS, leagueFor, resetRp } from "../rules/progression";

const SEASON_LOCK = 727002;

export class SeasonService {
  private timer: NodeJS.Timeout | null = null;
  constructor(private db: Pool, private ledger: LedgerService, private notify: () => Notifier = () => nullNotifier) {}

  async current() {
    const r = await this.db.query("select id, name, starts_at, ends_at from seasons where status = 'active'");
    const s = r.rows[0];
    return s ? { id: s.id, name: s.name, startsAt: s.starts_at, endsAt: s.ends_at, msLeft: Math.max(0, new Date(s.ends_at).getTime() - Date.now()) } : null;
  }

  async leaderboard(limit = 100) {
    const r = await this.db.query(
      `select u.id as "userId", u.username, p.avatar, p.country, p.level, p.rp, p.wins, p.matches, c.name as club
         from profiles p join users u on u.id = p.user_id
         left join club_members m on m.user_id = u.id left join clubs c on c.id = m.club_id
        where not u.banned
        order by p.rp desc, p.wins desc, u.created_at limit $1`, [Math.min(200, Math.max(1, limit))]);
    return r.rows.map((x, i) => ({ rank: i + 1, ...x, league: leagueFor(x.rp).id }));
  }

  async standing(userId: string) {
    const r = await this.db.query(
      `select p.rp, (select 1 + count(*)::int from profiles q join users v on v.id = q.user_id where not v.banned and q.rp > p.rp) as rank
         from profiles p where p.user_id = $1`, [userId]);
    const rp = r.rows[0]?.rp ?? 0, L = leagueFor(rp), next = LEAGUES[LEAGUES.indexOf(L) + 1];
    return { rp, rank: r.rows[0]?.rank ?? null, league: L, nextLeague: next ?? null, rpToNext: next ? next.min - rp : 0, seasonReward: SEASON_REWARDS[L.id] };
  }

  async overview(userId: string) {
    return {
      season: await this.current(),
      leagues: LEAGUES.map(l => ({ ...l, seasonReward: SEASON_REWARDS[l.id] })),
      me: await this.standing(userId),
      top: await this.leaderboard(100),
    };
  }

  async history(userId: string) {
    const r = await this.db.query(
      `select s.id as "seasonId", s.name, s.ends_at as "endedAt", x.final_rp as "finalRp", x.tier, x.coins_awarded as coins, x.gems_awarded as gems, x.new_rp as "newRp"
         from season_rewards_claimed x join seasons s on s.id = x.season_id where x.user_id = $1 order by s.id desc`, [userId]);
    return r.rows;
  }

  // ---------------- automatic reset ----------------
  /** Run every minute. Safe with several server instances: only the lock holder works, payouts are idempotent. */
  startScheduler(everyMs = 60_000) {
    this.stopScheduler();
    const run = () => this.tick().catch(e => console.error("[season] tick failed", e));
    this.timer = setInterval(run, everyMs);
    setTimeout(run, 3_000).unref?.();
    this.timer.unref?.();
  }
  stopScheduler() { if (this.timer) clearInterval(this.timer); this.timer = null; }

  /** Closes every season whose end has passed. Returns the closed seasons' summaries. */
  async tick(now = new Date()): Promise<object[]> {
    const closed: object[] = [];
    for (let i = 0; i < 12; i++) {                         // catch up at most 12 seasons per tick
      const c = await this.db.connect();
      let summary: object | null = null;
      try {
        await c.query("begin");
        const got = (await c.query("select pg_try_advisory_xact_lock($1) as ok", [SEASON_LOCK])).rows[0].ok;
        if (got) summary = await this.closeIfDue(c, now);
        await c.query("commit");
      } catch (e) { await c.query("rollback").catch(() => undefined); throw e; }
      finally { c.release(); }
      if (!summary) break;
      closed.push(summary);
      this.notify().toAll({ type: "SEASON_ENDED", ...summary });
    }
    return closed;
  }

  private async closeIfDue(c: PoolClient, now: Date) {
    const s = (await c.query("select * from seasons where status = 'active' for update")).rows[0];
    if (!s) {   // no season at all (fresh DB without the seed row): open one
      await c.query("insert into seasons(name, starts_at, ends_at) values ('Season 1', $1, $1::timestamptz + make_interval(days => $2))", [now, SEASON_LENGTH_DAYS]);
      return null;
    }
    if (new Date(s.ends_at) > now) return null;

    // 1) rewards for ranked participants, by final league
    const players = (await c.query(
      `select p.user_id, p.rp from profiles p
        where exists (select 1 from match_players mp join matches m on m.id = mp.match_id
                       where mp.user_id = p.user_id and m.mode = 'ranked' and m.status = 'completed'
                         and m.completed_at >= $1 and m.completed_at < $2)`, [s.starts_at, s.ends_at])).rows;
    let rewarded = 0, coinsTotal = 0, gemsTotal = 0;
    for (const p of players) {
      const L = leagueFor(p.rp), rw = SEASON_REWARDS[L.id] ?? { coins: 0, gems: 0 };
      const ins = await c.query(
        `insert into season_rewards_claimed(season_id, user_id, final_rp, tier, coins_awarded, gems_awarded, new_rp)
         values ($1, $2, $3, $4, $5, $6, $7) on conflict do nothing returning user_id`,
        [s.id, p.user_id, p.rp, L.id, rw.coins, rw.gems, resetRp(p.rp)]);
      if (!ins.rowCount) continue;
      const key = (cur: string) => `season:${s.id}:${p.user_id}:${cur}`;
      if (rw.coins > 0) await this.ledger.applyIn(c, { userId: p.user_id, currency: "coins", amount: rw.coins, reason: "season_reward", refType: "season", refId: String(s.id), idempotencyKey: key("coins") });
      if (rw.gems > 0) await this.ledger.applyIn(c, { userId: p.user_id, currency: "gems", amount: rw.gems, reason: "season_reward", refType: "season", refId: String(s.id), idempotencyKey: key("gems") });
      rewarded++; coinsTotal += rw.coins; gemsTotal += rw.gems;
    }

    // 2) leaderboard snapshot, then soft RP reset for everyone
    const topPlayers = (await c.query(
      `select u.username, p.rp from profiles p join users u on u.id = p.user_id where not u.banned order by p.rp desc, p.wins desc limit 10`)).rows;
    await c.query("update profiles set rp = floor(rp / 2.0)::int, updated_at = now() where rp > 0");

    // 3) club league
    const topClubs = (await c.query("select id, name, points from clubs where points > 0 order by points desc, created_at limit 10")).rows;
    await c.query("update clubs set points = 0 where points > 0");

    // 4) close and open the next season (back-to-back, no gap)
    const summary = { seasonId: s.id, name: s.name, endedAt: s.ends_at, rewarded, coinsTotal, gemsTotal, topPlayers, topClubs };
    await c.query("update seasons set status = 'closed', closed_at = now(), summary = $2 where id = $1", [s.id, JSON.stringify(summary)]);
    const nextNo = (await c.query("select count(*)::int + 1 as n from seasons")).rows[0].n;
    await c.query(
      "insert into seasons(name, starts_at, ends_at) values ($1, $2, $2::timestamptz + make_interval(days => $3))",
      [`Season ${nextNo}`, s.ends_at, SEASON_LENGTH_DAYS]);
    console.log(`[season] closed "${s.name}": ${rewarded} players rewarded (${coinsTotal} coins, ${gemsTotal} gems)`);
    return summary;
  }

  /** Admin/testing: end the active season now and run the reset. */
  async closeNow() {
    await this.db.query("update seasons set ends_at = greatest(starts_at + interval '1 second', now()) where status = 'active'");
    return this.tick(new Date(Date.now() + 1000));
  }
}
