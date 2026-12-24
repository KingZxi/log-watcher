# 9. Save the batch before sending it

Date: 2026-12-23

## Status

Accepted

## Context

The agent has to continue in the right place after a restart. If it saves its place before the API has answered, a crash loses lines. If it saves it afterwards, a crash in between sends lines twice.

The API skips a batch if it already has one with the same id ([ADR 5](0005-recognise-repeated-batches.md)). That only helps if the agent sends exactly the same lines again with the same id, also after it was killed.

## Decision

Before the agent sends a batch, it saves which part of which file is in it, and the id it will have. After a restart it reads that part again and sends it with that id, before anything else.

The place and the batch are in one small JSON file for each log. It's written next to the old one and then renamed over it, so there's always a complete one, even if the power goes out.

There is never more than one batch on its way for each log. If the API is away, the agent tries again after a second, then two, up to 30, and the log file itself is the buffer.

## Consequences

- Every line arrives exactly once, whether the agent, the API or both stop at a bad moment. In a test, 294,400 lines arrived once each while the agent was killed 19 times and the API was gone for 30 seconds.
- The lines themselves aren't saved a second time, so an outage takes no extra disk space or memory. The logs have to be there until the API is back.
- Each batch waits until the state file is on the disk. That takes a few milliseconds for up to 500 lines.
- If the disk is full, the agent keeps sending and says that a restart can repeat lines. Logs matter most when something is wrong.
- A batch that the API refuses (400 or 413) would be refused again, so it goes into the `refused` directory and the next one is sent.
