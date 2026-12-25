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

## Saving 1 million lines

The log generator sends the same made-up lines, on the same kind of machine two days later. A line only counts once the API has confirmed that it's in the database. Every line also goes into the text index, which is most of the work.

| How | Lines per second |
| --- | ---: |
| Straight to the API, 8 batches of 500 lines at once | 43,000 to 47,000 |
| Through one agent, from a log file of 169 MB | 19,000 |

- **Postgres is the limit.** It keeps one core busy, while the API uses a third of one. The API saves whatever is waiting in one go, about 2,000 lines at a time in this test. Half of those saves took less than 45 ms, and 95% less than 95 ms.
- **The agent is slower because it's careful.** It sends one batch at a time for each log and writes down its place in between, so that it can stop at any moment without losing a line or sending one twice. That's still plenty: a day of lines from an app that writes 5 a second takes less than half a minute.
- **Memory stays flat.** The API used 160 MB while saving, out of the 512 MB it's allowed. The agent used less than 5 MB.
- **It depends on the day.** A cloud machine shares its processor with others. On the two days before, the same test gave 27,000 to 35,000 lines per second.

## Repeat it

```
docker compose up -d --wait
docker compose run --rm api keys add shop
dotnet run -c Release --project tools/loggen -- --key lw_... --lines 1000000
docker compose exec -T postgres psql -U logwatcher < docs/benchmarks/search.sql
```

With `--profile monitoring` as well, the dashboard shows how long the saves took. For the agent, give the log generator `--file` instead of `--key`, and point an agent at that file.
