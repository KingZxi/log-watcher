# 4. Queue logs in memory and confirm them after saving

Date: 2026-12-22

## Status

Accepted

## Context

Saving many small batches one by one is slow, so something has to sit between the requests and the database and group them. The usual answer is a message broker such as RabbitMQ or Azure Service Bus. That's another service to run, secure and monitor, for a project that has to start with one command on a laptop.

The simple alternative is a queue in memory, but whatever is in it is lost if the API crashes.

## Decision

v1 uses a bounded `System.Threading.Channels` queue inside the API, and a background worker that saves everything waiting in one go.

A request is only answered once its lines are committed to Postgres. Until then the sender still has them, so a crash loses nothing: the sender gets no answer and sends the batch again.

## Consequences

- One process to run, and no broker to look after.
- The queue has a fixed size. When it's full the API answers `429 Too Many Requests`, and the sender waits and tries again. A slow database can't make the API run out of memory.
- A request holds its lines in memory for as long as it's open, so the number of open requests has the same limit as the queue. The rest are turned away before they're read.
- Each request stays open while its lines are saved, usually for a few milliseconds.
- A batch can be saved and the answer still get lost on the way back, so senders will sometimes repeat a batch. The API has to recognise repeats.
- Service Bus can replace the queue later. The worker only needs something to take batches from.
