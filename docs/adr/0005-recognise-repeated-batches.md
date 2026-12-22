# 5. Recognise repeated batches by their id

Date: 2026-12-22

## Status

Accepted

## Context

A sender keeps a batch until the API confirms that it's saved ([ADR 4](0004-queue-in-memory-confirm-after-saving.md)). If the connection drops after the save but before the answer arrives, the sender can't tell and has to send the batch again. Without a check, those lines would be in the logs twice.

`COPY` can't skip rows that already exist ([ADR 3](0003-write-logs-with-copy.md)). Comparing the lines themselves wouldn't work either, because an app can write the same message twice in the same millisecond and mean it.

## Decision

The sender gives each batch a UUID and uses the same one when it sends the batch again.

The worker saves the ids in `ingested_batches`, in the same transaction as the lines. An id that is already there means the batch is skipped, and the answer is `200` with `"saved": 0`, so the sender knows it can let go of it.

Ids are kept for as long as the logs are, and then deleted.

## Consequences

- An id can't be saved without its lines or the other way round, even if the API or Postgres stops halfway.
- If two copies of the API get the same batch at the same time, the second waits for the first one's transaction and then skips it.
- The sender has to keep the id with the batch, on disk, until it gets an answer. That's a job for the agent.
- An id belongs to a source, so an app can't get another app's batches skipped.
- The id is optional, which keeps trying the API with curl easy. A batch without one is saved every time it's sent.
