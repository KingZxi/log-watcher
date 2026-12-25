# Architecture decision records

Short notes on the decisions that shaped Log Watcher, why they were made and what they cost.

| # | Decision | Status |
| --- | --- | --- |
| [1](0001-single-user.md) | Log Watcher is single-user in v1 | Accepted |
| [2](0002-partition-logs-by-day.md) | Partition logs by day | Accepted |
| [3](0003-write-logs-with-copy.md) | Write logs with COPY | Accepted |
| [4](0004-queue-in-memory-confirm-after-saving.md) | Queue logs in memory and confirm them after saving | Accepted |
| [5](0005-recognise-repeated-batches.md) | Recognise repeated batches by their id | Accepted |
| [6](0006-search-with-trigrams.md) | Search with trigrams and page by position | Accepted |
| [7](0007-search-page-without-javascript.md) | Search page without JavaScript | Accepted |
| [8](0008-look-at-logs-every-second.md) | Look at log files every second | Accepted |
| [9](0009-save-the-batch-before-sending-it.md) | Save the batch before sending it | Accepted |
| [10](0010-check-for-problems-in-the-api.md) | Check for problems in the API | Accepted |
