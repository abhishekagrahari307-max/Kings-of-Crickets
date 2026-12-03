// Kings of Cricket — clubs, roles and club chat (Phase 1 rules, server-authoritative, paid through the ledger).
import { Pool, PoolClient } from "pg";
import { tx } from "../../db/pool";
import { AppError, cleanText } from "../../http/common";
import { LedgerService } from "../economy/ledger.service";
import { CLUB_RULES } from "../rules/progression";

/** Pushes realtime messages to whichever of these users are online (implemented by the WS gateway). */
export interface Notifier { toUsers(userIds: string[], msg: object): void; toAll(msg: object): void; }
export const nullNotifier: Notifier = { toUsers: () => undefined, toAll: () => undefined };

export type ClubRole = "owner" | "admin" | "member";
export interface ClubMessage { id: number; userId: string | null; username: string; kind: "chat" | "system"; body: string; createdAt: string; }

const NAME_RE = /^[A-Za-z0-9 _-]{3,24}$/;

export class ClubsService {
  constructor(private db: Pool, private ledger: LedgerService, private notify: () => Notifier = () => nullNotifier) {}

  // ---------------- reads ----------------
  async list(q?: string) {
    const term = cleanText(q, 24);
    const r = await this.db.query(
      `select c.id, c.name, c.tag, c.logo, c.description, c.points, c.min_level as "minLevel", c.is_open as "isOpen",
              (select count(*)::int from club_members m where m.club_id = c.id) as members
         from clubs c
        where ($1 = '' or c.name ilike '%' || $1 || '%' or c.tag ilike $1 || '%')
        order by c.points desc, c.created_at
        limit 50`, [term]);
    return r.rows.map(x => ({ ...x, maxMembers: CLUB_RULES.maxMembers }));
  }

  async get(clubId: string) {
    if (!isUuid(clubId)) throw new AppError("club_not_found", 404);
    const c = await this.db.query(
      `select c.id, c.name, c.tag, c.logo, c.description, c.points, c.min_level as "minLevel", c.is_open as "isOpen",
              c.owner_id as "ownerId", c.created_at as "createdAt",
              (select 1 + count(*)::int from clubs x where x.points > c.points) as rank
         from clubs c where c.id = $1`, [clubId]);
    if (!c.rowCount) throw new AppError("club_not_found", 404);
    const m = await this.db.query(
      `select u.id as "userId", u.username, m.role, p.level, p.rp, p.avatar, m.joined_at as "joinedAt"
         from club_members m join users u on u.id = m.user_id join profiles p on p.user_id = u.id
        where m.club_id = $1
        order by case m.role when 'owner' then 0 when 'admin' then 1 else 2 end, p.rp desc`, [clubId]);
    return { club: { ...c.rows[0], maxMembers: CLUB_RULES.maxMembers }, members: m.rows };
  }

  async membership(userId: string, c: Pool | PoolClient = this.db, lock = false): Promise<{ clubId: string; role: ClubRole } | null> {
    const r = await c.query(`select club_id as "clubId", role from club_members where user_id = $1 ${lock ? "for update" : ""}`, [userId]);
    return r.rows[0] || null;
  }

  async memberIds(clubId: string, c: Pool | PoolClient = this.db): Promise<string[]> {
    return (await c.query("select user_id from club_members where club_id = $1", [clubId])).rows.map(r => r.user_id);
  }

  // ---------------- membership ----------------
  async create(userId: string, input: { name?: unknown; tag?: unknown; logo?: unknown; description?: unknown }) {
    const name = cleanText(input.name, 40);
    if (!NAME_RE.test(name)) throw new AppError("invalid_club_name");
    let tag = cleanText(input.tag, 8).toUpperCase();
    if (!tag) tag = (name.replace(/[^A-Za-z0-9]/g, "").toUpperCase() + "KC").slice(0, 4);
    if (!/^[A-Z0-9]{2,5}$/.test(tag)) throw new AppError("invalid_club_tag");
    const logo = cleanText(input.logo, 8) || "🏏";
    const description = cleanText(input.description, 120);

    const res = await tx(this.db, async c => {
      if (await this.membership(userId, c)) throw new AppError("already_in_club", 409);
      const dupe = await c.query("select 1 from clubs where lower(name) = lower($1)", [name]);
      if (dupe.rowCount) throw new AppError("club_name_taken", 409);
      const ins = await c.query(
        "insert into clubs(name, tag, owner_id, logo, description) values ($1, $2, $3, $4, $5) returning id", [name, tag, userId, logo, description]);
      const clubId: string = ins.rows[0].id;
      await c.query("insert into club_members(club_id, user_id, role) values ($1, $2, 'owner')", [clubId, userId]);
      // P1: creating a club costs 1000 coins. Rolls the whole thing back if the player can't afford it.
      await this.ledger.applyIn(c, { userId, currency: "coins", amount: -CLUB_RULES.createCost, reason: "club_create", refType: "club", refId: clubId, idempotencyKey: `club:${clubId}:create` });
      const msg = await this.systemIn(c, clubId, `${await this.nameOf(c, userId)} created the club`);
      return { clubId, msg };
    }).catch(e => { if (e?.code === "23505") throw new AppError(String(e.constraint || "").includes("name") ? "club_name_taken" : "already_in_club", 409); throw e; });
    this.push([userId], res.clubId, res.msg);
    return this.get(res.clubId);
  }

  async join(userId: string, clubId: string) {
    if (!isUuid(clubId)) throw new AppError("club_not_found", 404);
    const msg = await tx(this.db, async c => {
      // lock the club row so two players can't both take the 30th seat
      const club = await c.query("select id, is_open, min_level from clubs where id = $1 for update", [clubId]);
      if (!club.rowCount) throw new AppError("club_not_found", 404);
      if (await this.membership(userId, c)) throw new AppError("already_in_club", 409);
      if (!club.rows[0].is_open) throw new AppError("club_closed", 403);
      const lvl = (await c.query("select level from profiles where user_id = $1", [userId])).rows[0]?.level ?? 1;
      if (lvl < club.rows[0].min_level) throw new AppError("level_too_low", 403);
      const n = (await c.query("select count(*)::int as n from club_members where club_id = $1", [clubId])).rows[0].n;
      if (n >= CLUB_RULES.maxMembers) throw new AppError("club_full", 409);
      await c.query("insert into club_members(club_id, user_id, role) values ($1, $2, 'member')", [clubId, userId]);
      return this.systemIn(c, clubId, `${await this.nameOf(c, userId)} joined the club`);
    }).catch(e => { if (e?.code === "23505") throw new AppError("already_in_club", 409); throw e; });
    this.push(await this.memberIds(clubId), clubId, msg);
    return this.get(clubId);
  }

  /** P1 leave_club: if the owner leaves, the highest-RP admin (else member) takes over; an empty club is deleted. */
  async leave(userId: string) {
    const out = await tx(this.db, async c => {
      const m = await this.membership(userId, c, true);
      if (!m) throw new AppError("not_in_club", 409);
      await c.query("select 1 from clubs where id = $1 for update", [m.clubId]);
      await c.query("delete from club_members where user_id = $1", [userId]);
      const name = await this.nameOf(c, userId);
      if (m.role === "owner") {
        const next = await c.query(
          `select m.user_id from club_members m join profiles p on p.user_id = m.user_id where m.club_id = $1
            order by (m.role = 'admin') desc, p.rp desc, m.joined_at limit 1`, [m.clubId]);
        if (!next.rowCount) { await c.query("delete from clubs where id = $1", [m.clubId]); return { clubId: m.clubId, deleted: true, msg: null }; }
        await c.query("update clubs set owner_id = $2 where id = $1", [m.clubId, next.rows[0].user_id]);
        await c.query("update club_members set role = 'owner' where user_id = $1", [next.rows[0].user_id]);
        const msg = await this.systemIn(c, m.clubId, `${name} left — ${await this.nameOf(c, next.rows[0].user_id)} is the new owner`);
        return { clubId: m.clubId, deleted: false, msg };
      }
      return { clubId: m.clubId, deleted: false, msg: await this.systemIn(c, m.clubId, `${name} left the club`) };
    });
    if (out.msg) this.push(await this.memberIds(out.clubId), out.clubId, out.msg);
    return { left: out.clubId, clubDeleted: out.deleted };
  }

  /** Owner: promote/demote (admin|member) or hand over ownership ("owner"). */
  async setRole(actorId: string, targetId: string, role: unknown) {
    if (role !== "admin" && role !== "member" && role !== "owner") throw new AppError("invalid_role");
    if (actorId === targetId) throw new AppError("invalid_target");
    const out = await tx(this.db, async c => {
      const a = await this.membership(actorId, c, true);
      if (!a) throw new AppError("not_in_club", 409);
      if (a.role !== "owner") throw new AppError("not_allowed", 403);
      const t = await this.membership(targetId, c, true);
      if (!t || t.clubId !== a.clubId) throw new AppError("not_a_member", 404);
      if (role === "owner") {
        await c.query("update club_members set role = 'admin' where user_id = $1", [actorId]);
        await c.query("update club_members set role = 'owner' where user_id = $1", [targetId]);
        await c.query("update clubs set owner_id = $2 where id = $1", [a.clubId, targetId]);
      } else await c.query("update club_members set role = $2 where user_id = $1", [targetId, role]);
      const verb = role === "owner" ? "is now the owner" : role === "admin" ? "was promoted to admin" : "is now a member";
      return { clubId: a.clubId, msg: await this.systemIn(c, a.clubId, `${await this.nameOf(c, targetId)} ${verb}`) };
    });
    this.push(await this.memberIds(out.clubId), out.clubId, out.msg);
    return this.get(out.clubId);
  }

  /** Owner may remove anyone; admins may remove members only. */
  async kick(actorId: string, targetId: string) {
    if (actorId === targetId) throw new AppError("invalid_target");
    const out = await tx(this.db, async c => {
      const a = await this.membership(actorId, c, true);
      if (!a) throw new AppError("not_in_club", 409);
      const t = await this.membership(targetId, c, true);
      if (!t || t.clubId !== a.clubId) throw new AppError("not_a_member", 404);
      const allowed = a.role === "owner" || (a.role === "admin" && t.role === "member");
      if (!allowed) throw new AppError("not_allowed", 403);
      await c.query("delete from club_members where user_id = $1", [targetId]);
      return { clubId: a.clubId, msg: await this.systemIn(c, a.clubId, `${await this.nameOf(c, targetId)} was removed from the club`) };
    });
    this.push([...(await this.memberIds(out.clubId)), targetId], out.clubId, out.msg);
    return this.get(out.clubId);
  }

  /** Owner/admin: description, logo, open/closed, minimum level. */
  async update(actorId: string, input: { description?: unknown; logo?: unknown; isOpen?: unknown; minLevel?: unknown }) {
    const m = await this.membership(actorId);
    if (!m) throw new AppError("not_in_club", 409);
    if (m.role === "member") throw new AppError("not_allowed", 403);
    const sets: string[] = [], vals: unknown[] = [m.clubId];
    if (input.description !== undefined) { vals.push(cleanText(input.description, 120)); sets.push(`description = $${vals.length}`); }
    if (input.logo !== undefined) { vals.push(cleanText(input.logo, 8) || "🏏"); sets.push(`logo = $${vals.length}`); }
    if (input.isOpen !== undefined) { vals.push(input.isOpen === true); sets.push(`is_open = $${vals.length}`); }
    if (input.minLevel !== undefined) {
      const n = Math.trunc(Number(input.minLevel));
      if (!Number.isFinite(n) || n < 1 || n > 999) throw new AppError("invalid_min_level");
      vals.push(n); sets.push(`min_level = $${vals.length}`);
    }
    if (sets.length) await this.db.query(`update clubs set ${sets.join(", ")} where id = $1`, vals);
    return this.get(m.clubId);
  }

  // ---------------- chat ----------------
  async messages(userId: string, before?: unknown, limit?: unknown): Promise<{ clubId: string; messages: ClubMessage[] }> {
    const m = await this.membership(userId);
    if (!m) throw new AppError("not_in_club", 409);
    const lim = Math.min(100, Math.max(1, Math.trunc(Number(limit)) || 50));
    const b = Math.trunc(Number(before));
    const r = await this.db.query(
      `select id, user_id, username, kind, body, created_at from club_messages
        where club_id = $1 and ($2::bigint is null or id < $2) order by id desc limit $3`,
      [m.clubId, Number.isFinite(b) && b > 0 ? b : null, lim]);
    return { clubId: m.clubId, messages: r.rows.reverse().map(rowToMsg) };
  }

  /** P1 send_club_message: members only, max 200 chars, at most 3 messages per 10 s. */
  async send(userId: string, bodyIn: unknown): Promise<ClubMessage> {
    const body = cleanText(bodyIn, CLUB_RULES.chatMax);
    if (!body) throw new AppError("empty_message");
    const out = await tx(this.db, async c => {
      const m = await this.membership(userId, c);
      if (!m) throw new AppError("not_in_club", 409);
      // serialize this user's sends so the burst check can't be raced from two sockets/devices
      await c.query("select pg_advisory_xact_lock(hashtext($1))", ["chat:" + userId]);
      const recent = (await c.query(
        "select count(*)::int as n from club_messages where user_id = $1 and created_at > now() - make_interval(secs => $2)",
        [userId, CLUB_RULES.chatWindowMs / 1000])).rows[0].n;
      if (recent >= CLUB_RULES.chatBurst) throw new AppError("slow_down", 429);
      const r = await c.query(
        "insert into club_messages(club_id, user_id, username, kind, body) values ($1, $2, $3, 'chat', $4) returning id, user_id, username, kind, body, created_at",
        [m.clubId, userId, await this.nameOf(c, userId), body]);
      return { clubId: m.clubId, msg: rowToMsg(r.rows[0]) };
    });
    this.push(await this.memberIds(out.clubId), out.clubId, out.msg);
    return out.msg;
  }

  /** Club league points (P1: tour win +10, ranked win +15). Call inside the match-finish transaction. */
  static async addPointsIn(c: PoolClient, userId: string, points: number) {
    if (points <= 0) return;
    await c.query("update clubs set points = points + $2 where id = (select club_id from club_members where user_id = $1)", [userId, points]);
  }

  // ---------------- helpers ----------------
  private async systemIn(c: PoolClient, clubId: string, body: string): Promise<ClubMessage> {
    const r = await c.query(
      "insert into club_messages(club_id, user_id, username, kind, body) values ($1, null, 'Club', 'system', $2) returning id, user_id, username, kind, body, created_at",
      [clubId, body.slice(0, 200)]);
    return rowToMsg(r.rows[0]);
  }

  private async nameOf(c: PoolClient, userId: string): Promise<string> {
    return (await c.query("select username from users where id = $1", [userId])).rows[0]?.username ?? "Player";
  }

  private push(userIds: string[], clubId: string, message: ClubMessage) {
    this.notify().toUsers(userIds, { type: "CLUB_MESSAGE", clubId, message });
  }
}

function rowToMsg(r: any): ClubMessage {
  return { id: Number(r.id), userId: r.user_id, username: r.username, kind: r.kind, body: r.body, createdAt: new Date(r.created_at).toISOString() };
}
export function isUuid(s: unknown): s is string {
  return typeof s === "string" && /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(s);
}
