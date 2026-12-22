create extension if not exists pg_trgm;

-- One partition per UTC day, so a time-range search only reads the days it needs
-- and old logs are removed by dropping a table instead of deleting rows.
create table logs (
    timestamp   timestamptz not null,
    id          uuid        not null default uuidv7(),
    received_at timestamptz not null default now(),
    severity    smallint    not null, -- LogSeverity in LogWatcher.Core
    source      text        not null,
    host        text        not null,
    message     text        not null,
    attributes  jsonb,

    -- Postgres needs the partition column in the key
    primary key (timestamp, id)
) partition by range (timestamp);

create index logs_source_timestamp_idx on logs (source, timestamp);

-- Trigrams match any part of a word, so "timeout" finds ConnectionTimeoutException.
-- Full-text search would only match whole words.
create index logs_message_trgm_idx on logs using gin (message gin_trgm_ops);
