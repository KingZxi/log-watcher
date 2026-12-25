-- What went wrong, and when. An alert without an end is still going on.
create table alerts (
    id         int         generated always as identity primary key,
    rule       text        not null, -- what was checked, such as "quiet: shop"
    message    text        not null,
    started_at timestamptz not null,
    ended_at   timestamptz
);

-- A problem that goes on is found again by every check, and by every copy of the app.
-- This keeps it to one alert.
create unique index alerts_open_idx on alerts (rule) where ended_at is null;
