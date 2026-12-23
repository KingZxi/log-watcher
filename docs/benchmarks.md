# Benchmarks

Measured on 23 December 2026 on a 4-core cloud machine (Intel Xeon, 2.3 GHz), with everything running in Docker as in `compose.yaml` and nothing tuned.

## Searching 1 million lines

The goal for v1: a search over 24 hours and 1 million lines takes less than 500 ms.

The lines come from the log generator, which makes up the logs of a small web shop. Every search covers the full 24 hours and returns the newest 100 matches. The times are what Postgres reports. "First" is right after a restart with nothing in memory, and "again" is once the data has been read before.

| Search | First | Again |
| --- | ---: | ---: |
| No filters | 0.6 ms | 0.2 ms |
| Errors only | 13 ms | 2 ms |
| Text in some lines (`timeout`) | 44 ms | 31 ms |
| Text in most lines (`answered`) | 0.1 ms | 0.3 ms |
| Text in one line (`products/4242 answered`) | 223 ms | 54 ms |
| Text in no line (`zebra`) | 82 ms | 5 ms |
| Text in no line, made of common words (`answered 500`) | 163 ms | 34 ms |
| One app, errors only, with text (`basket`) | 7 ms | 2 ms |
| A page from 23 hours ago | 0.5 ms | 0.2 ms |
| Text that the index can't help with (`---`) | 263 ms | 204 ms |

The million lines take up 178 MB, plus 156 MB for the indexes.

### How it stays fast

Text search uses a trigram index: Postgres stores every group of three letters with the lines that it's in, so it only has to look at lines that have all the groups of the search text. This is the plan for `zebra` on one of the two days, shortened:

```
Bitmap Heap Scan on logs_20261222 (actual rows=0.00 loops=1)
  Recheck Cond: (message ~~* '%zebra%'::text)
  ->  Bitmap Index Scan on logs_20261222_message_idx (actual rows=0.00 loops=1)
        Index Cond: (message ~~* '%zebra%'::text)
```

For text that is in many lines, Postgres reads from the newest line backwards instead and stops after 100 matches. It chooses between the two by itself.

`---` has no letters or digits, so there are no groups to look up and every line is read. That time grows with the number of lines, which is why a search is stopped after 5 seconds.

Going back through the pages doesn't get slower. A page starts from the last line of the one before it, instead of counting how many lines to skip.

## Repeat it

```
docker compose up -d --wait
docker compose run --rm api keys add shop
dotnet run -c Release --project tools/loggen -- --key lw_... --lines 1000000
docker compose exec -T postgres psql -U logwatcher < docs/benchmarks/search.sql
```
