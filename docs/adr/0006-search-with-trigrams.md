# 6. Search with trigrams and page by position

Date: 2026-12-23

## Status

Accepted

## Context

A search has a time range, and can have an app, a level and some text. Results are shown newest first, a page at a time, while new logs keep coming in.

Postgres has two ways to index text:

- **Full-text search** splits a message into words. It's made for articles, and in logs it misses a lot: searching for "timeout" doesn't find `ConnectionTimeoutException`.
- **Trigrams** split it into groups of three characters, so any part of a word can be found. The index is large, about the size of the logs themselves.

The usual way to get page 50 is to skip the first 49 with `offset`. Postgres still has to read those, and every new line that comes in pushes the rest down, so lines show up twice.

## Decision

- Text is searched with `ilike` on the trigram index. `%` and `_` are escaped, so they're searched for as typed.
- A page starts after the timestamp and id of the last line on the page before it.
- Warnings and worse get a small index of their own.
- A search is stopped after 5 seconds.

## Consequences

I timed this on 840,000 lines spread over 14 days:

| Search over all 14 days | Time |
| --- | --- |
| Errors only | 10 ms (70 ms without the small index) |
| Rare text | 2 ms |
| Text that isn't there | 1 ms |
| A page 12 days back | 1 ms |

- A search needs at least three characters. Shorter ones can't use the index, so they're refused.
- Text without three letters or digits in a row, such as `---`, can't use the index either and took 500 ms. The time limit is there for those.
- There are no page numbers, only "older". For logs, narrowing the time range is more useful than jumping to page 50.
