# 2. Partition logs by day

Date: 2026-12-22

## Status

Accepted

## Context

Logs arrive constantly, are nearly always searched by time range, and are deleted after 14 days. In one big table, that daily delete would touch millions of rows, leave dead rows for vacuum to clean up, and slow down everything else while it runs.

## Decision

The `logs` table is range-partitioned on `timestamp`, with one partition per UTC day, such as `logs_20261222`.

- Partitions are created ahead of time by `PartitionManager`.
- The primary key is `(timestamp, id)`, because Postgres requires the partition column in the key. `id` is a UUIDv7, so lines with the same timestamp still have a stable order for paging.
- There is no default partition. If rows for a day had already landed in it, creating that day's partition would fail.

## Consequences

- Deleting a day of logs means dropping one table, which is quick and leaves nothing to vacuum.
- A search over a few hours only reads the partitions for those days.
- A row with no matching partition is rejected, and with `COPY` that fails the whole batch. The writer has to check timestamps before it inserts.
- Something has to create new partitions every day. The maintenance job (next step) will make them a week ahead, so a missed run isn't an outage.
- A search with no time range has to look in every partition.
