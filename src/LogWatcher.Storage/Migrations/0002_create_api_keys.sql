-- Each app that sends logs has its own key, and the key decides which source its logs belong to.
-- An app can have two keys for a while, so a key can be replaced without a gap.
create table api_keys (
    id         int         generated always as identity primary key,
    source     text        not null,
    key_hash   bytea       not null unique, -- SHA-256. The key itself is never stored.
    created_at timestamptz not null default now(),
    revoked_at timestamptz
);
