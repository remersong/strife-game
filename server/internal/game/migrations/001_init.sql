CREATE EXTENSION IF NOT EXISTS postgis;

CREATE TABLE teams (
    id         uuid PRIMARY KEY DEFAULT uuidv7(),
    name       text NOT NULL,
    join_code  text NOT NULL UNIQUE,
    created_at timestamptz NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX teams_name ON teams (lower(name));

-- Only the latest position is kept, to reject teleporting. There is
-- deliberately no location history.
CREATE TABLE accounts (
    id         uuid PRIMARY KEY DEFAULT uuidv7(),
    handle     text NOT NULL,
    team_id    uuid REFERENCES teams,
    last_lat   float8,
    last_lng   float8,
    last_seen  timestamptz,
    created_at timestamptz NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX accounts_handle ON accounts (lower(handle));
CREATE INDEX accounts_team ON accounts (team_id);

CREATE TABLE sessions (
    token_hash bytea PRIMARY KEY, -- SHA-256; the token itself is never stored
    account_id uuid NOT NULL REFERENCES accounts ON DELETE CASCADE,
    expires_at timestamptz NOT NULL
);

-- An area is a part of the world map that can be switched on.
CREATE TABLE areas (
    id       bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    name     text NOT NULL UNIQUE,
    timezone text NOT NULL,
    open     boolean NOT NULL DEFAULT false,
    boundary geography(MultiPolygon, 4326) NOT NULL
);
CREATE INDEX areas_boundary ON areas USING gist (boundary);

-- H3 cells at game.ZoneResolution. Only cells with landmarks have a row.
CREATE TABLE zones (
    h3      bigint PRIMARY KEY,
    area_id bigint NOT NULL REFERENCES areas
);
CREATE INDEX zones_area ON zones (area_id);

CREATE TABLE sites (
    id   bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    zone bigint NOT NULL REFERENCES zones,
    kind smallint NOT NULL CHECK (kind IN (0, 1)), -- 0 block, 1 city
    name text NOT NULL,
    loc  geography(Point, 4326) NOT NULL
);
CREATE INDEX sites_zone ON sites (zone);
CREATE UNIQUE INDEX sites_one_city ON sites (zone) WHERE kind = 1;

CREATE TABLE rounds (
    id        bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    area_id   bigint NOT NULL REFERENCES areas,
    number    int NOT NULL,
    starts_at timestamptz NOT NULL,
    ends_at   timestamptz NOT NULL CHECK (ends_at > starts_at),
    config    jsonb NOT NULL, -- frozen, so tuning never changes a live round
    UNIQUE (area_id, number)
);

-- Everything below is keyed by round, so a reset is just a new round. A site
-- with no row is still unclaimed and at full strength.
CREATE TABLE site_states (
    round_id bigint NOT NULL REFERENCES rounds,
    site_id  bigint NOT NULL REFERENCES sites,
    owner    uuid REFERENCES teams,
    troops   int NOT NULL CHECK (troops >= 0),
    as_of    timestamptz NOT NULL,
    since    timestamptz NOT NULL,
    PRIMARY KEY (round_id, site_id)
);

CREATE TABLE carries (
    round_id   bigint NOT NULL REFERENCES rounds,
    account_id uuid NOT NULL REFERENCES accounts,
    batches    jsonb NOT NULL,
    PRIMARY KEY (round_id, account_id)
);

CREATE TABLE team_banks (
    round_id bigint NOT NULL REFERENCES rounds,
    team_id  uuid NOT NULL REFERENCES teams,
    held_us  bigint NOT NULL,
    PRIMARY KEY (round_id, team_id)
);

CREATE TABLE crate_drops (
    round_id  bigint NOT NULL REFERENCES rounds,
    zone      bigint NOT NULL REFERENCES zones,
    last_slot bigint NOT NULL,
    PRIMARY KEY (round_id, zone)
);

CREATE TABLE crates (
    id         bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    round_id   bigint NOT NULL REFERENCES rounds,
    site_id    bigint NOT NULL REFERENCES sites, -- crates land at landmarks only
    claimed_by uuid[] NOT NULL DEFAULT '{}',
    done       boolean NOT NULL DEFAULT false
);
CREATE INDEX crates_active ON crates (round_id, site_id) WHERE NOT done;

-- One row per accepted action. request_id makes retries on bad signal safe.
CREATE TABLE actions (
    account_id uuid NOT NULL REFERENCES accounts,
    request_id uuid NOT NULL,
    round_id   bigint NOT NULL REFERENCES rounds,
    at         timestamptz NOT NULL,
    result     jsonb NOT NULL,
    PRIMARY KEY (account_id, request_id)
);
