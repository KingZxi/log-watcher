-- The batches that are already saved. If a sender doesn't get our answer it sends the batch again,
-- and finding the id here is how we know not to save the lines twice.
create table ingested_batches (
    source      text        not null,
    batch_id    uuid        not null,
    received_at timestamptz not null,

    -- Includes the source, so an app can't get another app's batches skipped by using its ids
    primary key (source, batch_id)
);
