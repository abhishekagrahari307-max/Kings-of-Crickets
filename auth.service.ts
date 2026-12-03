// Kings of Cricket — maps a Phase 1 identity to a Phase 2 user, migrating once (idempotent).
import { Pool } from "pg";
import { tx } from "../../db/pool";
import { LedgerService } from "../economy/ledger.service";
import { P1Client, P1Snapshot, P1User } from "./p1.client";

export interface GameUser { id: string; username: string; p1Id: string; }
export interface MigrationResult { user: GameUser; migrated: boolean; cards: number; coins: number; gems: number; }

export class AuthService {
  constructor(private db: Pool, private p1: P1Client, private ledger: LedgerService) {}

  async findByP1(p1Id: string): Promise<GameUser | null> {
    const r = await this.db.query("select id, username, p1_legacy_user_id from users where p1_legacy_user_id = $1 and not banned", [p1Id]);
    return r.rowCount ? { id: r.rows[0].id, username: r.rows[0].username, p1Id } : null;
  }

  /** Token → Phase 2 user (migrates on first use). */
  async authenticate(token: string): Promise<GameUser> {
    const p1u = await this.p1.verifyToken(token);
    const existing = await this.findByP1(p1u.id);
    if (existing) return existing;
    return (await this.migrate(p1u, token)).user;
  }

  /** One-time copy of a Phase 1 account. Re-running never double-credits (ledger idempotency keys). */
  async migrate(p1u: P1User, accessToken: string): Promise<MigrationResult> {
    const existing = await this.findByP1(p1u.id);
    if (existing) {
      const m = await this.db.query("select migrated_at from users where id = $1", [existing.id]);
      if (m.rows[0].migrated_at) return { user: existing, migrated: false, cards: 0, coins: 0, gems: 0 };
    }
    const snap: P1Snapshot = await this.p1.snapshot(p1u, accessToken);
    return tx(this.db, async c => {
      const u = await c.query(
        `insert into users(p1_legacy_user_id, username) values ($1, $2)
         on conflict (p1_legacy_user_id) do update set username = excluded.username returning id, username, migrated_at`,
        [p1u.id, snap.username]);
      const user: GameUser = { id: u.rows[0].id, username: u.rows[0].username, p1Id: p1u.id };
      if (u.rows[0].migrated_at) return { user, migrated: false, cards: 0, coins: 0, gems: 0 };

      await c.query(
        `insert into profiles(user_id, avatar, country, level, xp, rp, trophies, matches, wins, losses, ties, runs, sixes, fours, wickets, best_score, lineup)
         values ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17) on conflict (user_id) do nothing`,
        [user.id, snap.avatar, snap.country, snap.level, snap.xp, snap.rp, snap.trophies, snap.matches, snap.wins, snap.losses, snap.ties,
         snap.runs, snap.sixes, snap.fours, snap.wickets, snap.best_score, snap.lineup]);

      for (const cur of ["coins", "gems"] as const) {
        const amount = snap[cur];
        if (amount > 0) await this.ledger.applyIn(c, { userId: user.id, currency: cur, amount, reason: "p1_migration", refType: "p1_user", refId: p1u.id, idempotencyKey: `p1-migrate:${p1u.id}:${cur}` });
      }
      let cards = 0;
      for (const card of snap.cards) {
        const r = await c.query(
          `insert into inventory_items(user_id, card_key, level, source)
           select $1, $2, $3, 'p1_migration' where exists (select 1 from player_definitions where card_key = $2)
           on conflict (user_id, card_key) do update set level = greatest(inventory_items.level, excluded.level)`,
          [user.id, card.key, card.level]);
        cards += r.rowCount ?? 0;
      }
      for (const [tour, wins] of Object.entries(snap.tours)) {
        const w = Math.max(0, Math.trunc(Number(wins) || 0));
        await c.query(
          `insert into tour_progress(user_id, tour_id, wins, played, completed)
           select $1, $2, $3, $3, $3 >= 3 where exists (select 1 from tours where id = $2) on conflict do nothing`, [user.id, tour, w]);
      }
      await c.query("update users set migrated_at = now() where id = $1", [user.id]);
      return { user, migrated: true, cards, coins: snap.coins, gems: snap.gems };
    });
  }
}
