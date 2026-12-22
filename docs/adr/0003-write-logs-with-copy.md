# 3. Write logs with COPY

Date: 2026-12-22

## Status

Accepted

## Context

Logs arrive in batches of hundreds or thousands of lines, and writing them is the most frequent thing Log Watcher does. Each line is only ever inserted. Nothing updates it afterwards.

I timed 100,000 lines written in batches of 5,000, on one connection to Postgres 18 in Docker on the same machine:

| | Binary `COPY` | Batched `INSERT` |
| --- | --- | --- |
| With every index | 7 s | 14 s |
| Without the trigram index | 1.2 s | 7 s |

## Decision

`LogWriter` uses Npgsql's binary `COPY`. There is no Entity Framework in the write path, because change tracking has nothing to do for rows that never change.

## Consequences

- Writes are about twice as fast as inserts, and most of the time left goes on the trigram index. That index is what makes searching for part of a word fast, so it's worth the cost at this scale.
- `COPY` saves the whole batch or none of it, so `LogWriter` fixes anything Postgres would refuse before sending it. It removes NUL characters, replaces broken emoji, and stores a line with an impossible timestamp under the time it arrived, keeping the original in `attributes`.
- `COPY` can't skip duplicates the way `insert ... on conflict do nothing` can. Batches that are sent twice have to be caught another way.
