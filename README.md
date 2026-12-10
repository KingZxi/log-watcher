# Log Watcher

Self-hosted log monitoring for my own projects.

A small C++ agent tails log files and ships them to an ASP.NET Core ingestion API. The API queues batches in memory, a background worker bulk-inserts them into a time-partitioned PostgreSQL table, and a Blazor page lets you search everything in one place.

> Work in progress. v1 is being built milestone by milestone.

## Planned v1

- C++ agent: tails files, handles rotation, batches and retries
- ASP.NET Core ingestion API with a bounded `System.Threading.Channels` queue
- .NET worker writing to PostgreSQL with binary `COPY`
- Daily partitions with automatic retention (14 days)
- Blazor search page (time range, source, level, free text)
- Everything runs with `docker compose up`
- CI on GitHub Actions

Later: Azure deployment with Terraform, Azure Service Bus, alerting (uptime and "gone quiet" checks) and live tail.

## Repository layout

```
agent/          C++ log agent
src/            .NET services (API, storage, web UI)
tests/          unit and integration tests
deploy/compose/ docker compose setup
docs/           architecture notes and decision records
```

## License

MIT
