-- Kings of Cricket — Phase 2 database (PostgreSQL 15+ / Supabase).
-- Separate from the live Phase 1 project: Phase 1 stays live until the release gates pass.
-- Only the game server connects (DATABASE_URL). On Supabase, RLS is enabled with NO client policies,
-- so the anon/publishable key can never read or write these tables directly.
-- Fixes vs the first draft: enums match Phase 1 exactly (rarity incl. legendary/mythical, roles bat/bowl/ar,
-- styles pace/spin), tours carry unlock/overs/ai, every currency change goes through an idempotent ledger,
-- match rows exist before their events (FK), balances can never go negative.

-- (runs inside the migrator's transaction)

-- ---------- enums (identical to Phase 1 rules.js) ----------
create type card_rarity as enum ('common', 'rare', 'epic', 'legendary', 'mythical');
create type card_role   as enum ('bat', 'bowl', 'ar');
create type bowl_style  as enum ('pace', 'spin');
create type currency    as enum ('coins', 'gems', 'tokens', 'season_points');
create type match_mode  as enum ('quick', 'practice', 'tour', 'ranked', 'challenge', 'private', 'club');
create type match_status as enum ('created', 'live', 'completed', 'abandoned', 'void');
create type club_role   as enum ('owner', 'admin', 'member');

-- ---------- identity ----------
create table users (
  id                 uuid primary key default gen_random_uuid(),
  p1_legacy_user_id  uuid unique,                    -- Phase 1 auth.users.id (Supabase project qznlpynwpaxegnlxhfyf)
  username           text not null,
  created_at         timestamptz not null default now(),
  migrated_at        timestamptz,
  banned             boolean not null default false,
  constraint users_username_format check (username ~ '^[A-Za-z0-9_]{3,16}$')
);
create unique index users_username_lower on users (lower(username));

create table profiles (
  user_id     uuid primary key references users(id) on delete cascade,
  avatar      text not null default '🏏',
  country     text not null default 'IN',
  level       int  not null default 1  check (level between 1 and 999),
  xp          int  not null default 0  check (xp >= 0),
  rp          int  not null default 0  check (rp >= 0),       -- ranked points (Phase 1 default 0)
  trophies    int  not null default 0,
  matches     int  not null default 0,
  wins        int  not null default 0,
  losses      int  not null default 0,
  ties        int  not null default 0,
  runs        int  not null default 0,
  sixes       int  not null default 0,
  fours       int  not null default 0,
  wickets     int  not null default 0,
  best_score  int  not null default 0,
  lineup      text[] not null default '{}',
  updated_at  timestamptz not null default now()
);

-- ---------- economy (virtual, non-redeemable currency only) ----------
create table wallets (
  user_id    uuid not null references users(id) on delete cascade,
  currency   currency not null,
  balance    bigint not null default 0 check (balance >= 0),
  updated_at timestamptz not null default now(),
  primary key (user_id, currency)
);

create table wallet_transactions (
  id               bigint generated always as identity primary key,
  user_id          uuid not null references users(id) on delete cascade,
  currency         currency not null,
  amount           bigint not null check (amount <> 0),
  balance_after    bigint not null check (balance_after >= 0),
  reason           text not null,                   -- e.g. p1_migration, match_reward, match_fee, pack_purchase
  ref_type         text,
  ref_id           text,
  idempotency_key  text not null unique,            -- same key twice = same transaction, never double-paid
  created_at       timestamptz not null default now()
);
create index wallet_tx_user on wallet_transactions (user_id, created_at desc);

-- ---------- cards ----------
create table player_definitions (
  card_key  text primary key check (card_key ~ '^c[0-9]{3}$'),   -- c001 … c070 (fictional players)
  name      text not null,
  role      card_role not null,
  style     bowl_style not null default 'pace',
  rarity    card_rarity not null,
  country   text not null,
  ability   text,
  attrs     jsonb not null,
  ovr       int not null check (ovr between 1 and 99)
);

create table inventory_items (
  id          uuid primary key default gen_random_uuid(),
  user_id     uuid not null references users(id) on delete cascade,
  card_key    text not null references player_definitions(card_key),
  level       int  not null default 1 check (level between 1 and 10),
  source      text not null default 'unknown',
  acquired_at timestamptz not null default now(),
  unique (user_id, card_key)                        -- Phase 1 model: one copy per card, upgraded by level
);

-- ---------- stadium tours ----------
create table tours (
  id      text primary key,                         -- stadium id from Phase 1 (mumbai, …)
  sort    int  not null,
  city    text not null,
  team    text not null,
  short   text not null,
  unlock  int  not null check (unlock >= 1),        -- player level required
  fee     int  not null check (fee >= 0),
  reward  int  not null check (reward >= 0),
  overs   int  not null check (overs between 1 and 50),
  ai      int  not null check (ai between 1 and 99), -- AI team strength
  colors  jsonb not null default '{}'
);

create table tour_progress (
  user_id    uuid not null references users(id) on delete cascade,
  tour_id    text not null references tours(id),
  wins       int  not null default 0 check (wins >= 0),
  played     int  not null default 0 check (played >= 0),
  completed  boolean not null default false,
  updated_at timestamptz not null default now(),
  primary key (user_id, tour_id)
);

-- ---------- matches (server-authoritative) ----------
create table matches (
  id              uuid primary key default gen_random_uuid(),
  mode            match_mode not null,
  status          match_status not null default 'created',
  overs           int not null check (overs between 1 and 50),
  stadium         text references tours(id),
  difficulty      text not null default 'normal' check (difficulty in ('easy', 'normal', 'hard')),
  seed            bigint not null,                  -- mulberry32 seed: the whole match can be replayed/audited
  ruleset_version text not null,
  room_code       text,
  created_by      uuid references users(id),
  result          jsonb,
  created_at      timestamptz not null default now(),
  started_at      timestamptz,
  completed_at    timestamptz
);
create index matches_status on matches (status, created_at desc);
create unique index matches_open_room on matches (room_code) where status in ('created', 'live') and room_code is not null;

create table match_players (
  match_id  uuid not null references matches(id) on delete cascade,
  side      smallint not null check (side in (1, 2)),
  user_id   uuid references users(id),              -- null = AI side
  is_ai     boolean not null default false,
  team_name text not null,
  lineup    jsonb not null,                         -- [{key, level}] frozen at match start
  outcome   text check (outcome in ('win', 'loss', 'tie', 'abandoned')),
  primary key (match_id, side),
  constraint match_players_ai check (is_ai = (user_id is null))
);
create index match_players_user on match_players (user_id);

create table match_events (
  id         bigint generated always as identity primary key,
  match_id   uuid not null references matches(id) on delete cascade,
  seq        int  not null check (seq >= 0),
  type       text not null,                         -- BALL, INNINGS_END, MATCH_END, …
  payload    jsonb not null,
  created_at timestamptz not null default now(),
  unique (match_id, seq)
);

-- ---------- clubs ----------
create table clubs (
  id         uuid primary key default gen_random_uuid(),
  name       text not null,
  tag        text not null check (tag ~ '^[A-Z0-9]{2,5}$'),
  owner_id   uuid not null references users(id),
  trophies   int not null default 0,
  created_at timestamptz not null default now(),
  constraint clubs_name_len check (char_length(name) between 3 and 24)
);
create unique index clubs_name_lower on clubs (lower(name));

create table club_members (
  club_id   uuid not null references clubs(id) on delete cascade,
  user_id   uuid not null unique references users(id) on delete cascade,   -- one club per player
  role      club_role not null default 'member',
  joined_at timestamptz not null default now(),
  primary key (club_id, user_id)
);

-- ---------- lock down (Supabase: no direct client access) ----------
do $$
declare t text;
begin
  foreach t in array array['users','profiles','wallets','wallet_transactions','player_definitions','inventory_items',
                           'tours','tour_progress','matches','match_players','match_events','clubs','club_members']
  loop
    execute format('alter table %I enable row level security', t);
    if exists (select 1 from pg_roles where rolname = 'anon') then
      execute format('revoke all on table %I from anon', t);
    end if;
    if exists (select 1 from pg_roles where rolname = 'authenticated') then
      execute format('revoke all on table %I from authenticated', t);
    end if;
  end loop;
end $$;
