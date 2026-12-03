-- Kings of Cricket — Phase 2 / Stage 2.6: clubs + chat, league seasons with automatic reset, server-side Kings Cup.
-- Runs inside the migrator's transaction. Needs PostgreSQL 12+ (ALTER TYPE … ADD VALUE inside a transaction;
-- the new value is only USED by later transactions, never in this file).

alter type match_mode add value if not exists 'cup';

-- ---------- clubs (tables from 001, extended to Phase 1 parity) ----------
alter table clubs
  add column if not exists logo        text not null default '🏏',
  add column if not exists description text not null default '' check (char_length(description) <= 120),
  add column if not exists points      int  not null default 0 check (points >= 0),   -- season club league (P1: tour win +10, ranked win +15)
  add column if not exists min_level   int  not null default 1 check (min_level between 1 and 999),
  add column if not exists is_open     boolean not null default true;
-- P1 name rule: 3–24 of letters, digits, space, _ and -
alter table clubs add constraint clubs_name_chars check (name ~ '^[A-Za-z0-9 _-]{3,24}$');
create index if not exists clubs_points on clubs (points desc, created_at);

create table club_messages (
  id         bigserial primary key,
  club_id    uuid not null references clubs(id) on delete cascade,
  user_id    uuid references users(id) on delete set null,      -- null = system message
  username   text not null,
  kind       text not null default 'chat' check (kind in ('chat', 'system')),
  body       text not null check (char_length(body) between 1 and 200),
  created_at timestamptz not null default now()
);
create index club_messages_feed on club_messages (club_id, id desc);
create index club_messages_rate on club_messages (user_id, created_at desc);

-- ---------- league seasons ----------
create table seasons (
  id         serial primary key,
  name       text not null check (char_length(name) between 3 and 48),
  starts_at  timestamptz not null,
  ends_at    timestamptz not null,
  status     text not null default 'active' check (status in ('active', 'closed')),
  summary    jsonb,                                        -- written at close: players rewarded, top clubs, …
  closed_at  timestamptz,
  constraint seasons_window check (ends_at > starts_at)
);
create unique index seasons_one_active on seasons ((true)) where status = 'active';   -- never two live seasons

create table season_rewards_claimed (
  season_id     int  not null references seasons(id) on delete cascade,
  user_id       uuid not null references users(id) on delete cascade,
  final_rp      int  not null,
  tier          text not null,
  coins_awarded int  not null check (coins_awarded >= 0),
  gems_awarded  int  not null check (gems_awarded >= 0),
  new_rp        int  not null,
  claimed_at    timestamptz not null default now(),
  primary key (season_id, user_id)
);

-- Season 1 mirrors Phase 1 (`SEASON = {name: "Season 1 — Kings Rising", ends: "2027-01-31"}`), end of day IST.
insert into seasons (name, starts_at, ends_at)
values ('Season 1 — Kings Rising', '2026-12-01 00:00:00+05:30', '2027-02-01 00:00:00+05:30');

-- ---------- Kings Cup (8-team knockout: QF → SF → Final) ----------
create table cup_tournaments (
  id               uuid primary key default gen_random_uuid(),
  user_id          uuid not null references users(id) on delete cascade,
  status           text not null default 'active' check (status in ('active', 'champion', 'eliminated')),
  current_round    smallint not null default 1 check (current_round between 1 and 3),   -- 1 = QF, 2 = SF, 3 = Final
  seed             bigint not null,                    -- bracket draw + AI-vs-AI ties are reproducible
  bracket          jsonb not null,
  pending_match_id uuid references matches(id),        -- the user's live cup match (one at a time)
  reward_claimed   boolean not null default false,
  created_at       timestamptz not null default now(),
  updated_at       timestamptz not null default now(),
  finished_at      timestamptz
);
create unique index cup_one_active_per_user on cup_tournaments (user_id) where status = 'active';
create index cup_by_user on cup_tournaments (user_id, created_at desc);

alter table matches add column if not exists cup_id uuid references cup_tournaments(id);
alter table profiles add column if not exists cup_titles int not null default 0 check (cup_titles >= 0);

-- ---------- lock down like 001 ----------
do $$
declare t text;
begin
  foreach t in array array['club_messages', 'seasons', 'season_rewards_claimed', 'cup_tournaments'] loop
    execute format('alter table %I enable row level security', t);
    if exists (select 1 from pg_roles where rolname = 'anon') then
      execute format('revoke all on table %I from anon, authenticated', t);
    end if;
  end loop;
end $$;
