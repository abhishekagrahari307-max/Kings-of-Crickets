// Kings of Cricket — wallet ledger. The ONLY code path that changes a balance.
// • idempotent: the same idempotency_key returns the original transaction instead of paying twice
// • atomic: wallet row locked FOR UPDATE, balance + ledger row written in one transaction
// • safe: balances can never go below zero (CHECK constraint + explicit error)
// Virtual, non-redeemable currency only.
import { Pool, PoolClient } from "pg";
import { tx } from "../../db/pool";

export type Currency = "coins" | "gems" | "tokens" | "season_points";
export const CURRENCIES: Currency[] = ["coins", "gems", "tokens", "season_points"];

export interface LedgerEntry {
  userId: string; currency: Currency; amount: number; reason: string; idempotencyKey: string;
  refType?: string; refId?: string;
}
export interface LedgerResult { transactionId: number; balanceAfter: number; duplicate: boolean; }

export class LedgerError extends Error { constructor(public code: string, msg?: string) { super(msg || code); } }

export class LedgerService {
  constructor(private db: Pool) {}

  /** Apply one entry inside an existing transaction (use for multi-step operations). */
  async applyIn(c: PoolClient, e: LedgerEntry): Promise<LedgerResult> {
    if (!Number.isSafeInteger(e.amount) || e.amount === 0) throw new LedgerError("invalid_amount");
    if (!CURRENCIES.includes(e.currency)) throw new LedgerError("invalid_currency");
    if (!e.idempotencyKey || e.idempotencyKey.length > 200) throw new LedgerError("invalid_idempotency_key");

    const prev = await c.query("select id, user_id, currency, amount, balance_after from wallet_transactions where idempotency_key = $1", [e.idempotencyKey]);
    if (prev.rowCount) {
      const p = prev.rows[0];
      if (p.user_id !== e.userId || p.currency !== e.currency || Number(p.amount) !== e.amount)
        throw new LedgerError("idempotency_conflict", "idempotency key reused with different parameters");
      return { transactionId: Number(p.id), balanceAfter: Number(p.balance_after), duplicate: true };
    }

    await c.query("insert into wallets(user_id, currency, balance) values ($1, $2, 0) on conflict do nothing", [e.userId, e.currency]);
    const w = await c.query("select balance from wallets where user_id = $1 and currency = $2 for update", [e.userId, e.currency]);
    const after = Number(w.rows[0].balance) + e.amount;
    if (after < 0) throw new LedgerError(e.currency === "gems" ? "insufficient_gems" : `insufficient_${e.currency}`);

    // Concurrent duplicate requests: the unique index on idempotency_key makes the loser fail; we re-read below.
    const ins = await c.query(
      `insert into wallet_transactions(user_id, currency, amount, balance_after, reason, ref_type, ref_id, idempotency_key)
       values ($1, $2, $3, $4, $5, $6, $7, $8) on conflict (idempotency_key) do nothing returning id`,
      [e.userId, e.currency, e.amount, after, e.reason, e.refType ?? null, e.refId ?? null, e.idempotencyKey]);
    if (!ins.rowCount) {
      const again = await c.query("select id, balance_after from wallet_transactions where idempotency_key = $1", [e.idempotencyKey]);
      return { transactionId: Number(again.rows[0].id), balanceAfter: Number(again.rows[0].balance_after), duplicate: true };
    }
    await c.query("update wallets set balance = $3, updated_at = now() where user_id = $1 and currency = $2", [e.userId, e.currency, after]);
    return { transactionId: Number(ins.rows[0].id), balanceAfter: after, duplicate: false };
  }

  apply(e: LedgerEntry): Promise<LedgerResult> {
    return tx(this.db, c => this.applyIn(c, e));
  }

  async balances(userId: string): Promise<Record<Currency, number>> {
    const r = await this.db.query("select currency, balance from wallets where user_id = $1", [userId]);
    const out = { coins: 0, gems: 0, tokens: 0, season_points: 0 } as Record<Currency, number>;
    for (const row of r.rows) out[row.currency as Currency] = Number(row.balance);
    return out;
  }

  /** Audit: wallet balance must equal the sum of its ledger rows. Returns mismatches (should be empty). */
  async audit(): Promise<{ user_id: string; currency: string; balance: number; ledger: number }[]> {
    const r = await this.db.query(`
      select w.user_id, w.currency, w.balance, coalesce(sum(t.amount), 0) as ledger
      from wallets w left join wallet_transactions t on t.user_id = w.user_id and t.currency = w.currency
      group by w.user_id, w.currency, w.balance having w.balance <> coalesce(sum(t.amount), 0)`);
    return r.rows.map(x => ({ ...x, balance: Number(x.balance), ledger: Number(x.ledger) }));
  }
}
