# Log Watcher

[![CI](https://github.com/KingZxi/log-watcher/actions/workflows/ci.yml/badge.svg)](https://github.com/KingZxi/log-watcher/actions/workflows/ci.yml)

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
src/            .NET services (API, storage and search page)
tests/          unit and integration tests
docker/         settings for the containers that docker compose starts
tools/          log generator for demos and speed tests
docs/           architecture notes and decision records
```

## Running locally

Needs Docker with Compose v2. This starts everything, with a made-up web shop that writes a log:

```
docker compose --profile demo up -d
```

Open http://localhost:5165 to search it. The page can only be opened on the same machine, because there's no login.

Without `--profile demo`, there's no shop and the only logs are Log Watcher's own. To change ports, passwords, the time zone of the page or how long logs are kept (14 days), copy `.env.example` to `.env` and edit it.

Each app that sends logs needs its own API key:

```
docker compose run --rm api keys add my-app
```

`keys list` shows them all, and `keys revoke <id>` stops one from working. With `--to <file>` behind it, `keys add` writes the key to a file instead.

Then send some logs with the key it printed:

```
curl localhost:5164/api/ingest \
  -H "Authorization: Bearer lw_..." \
  -H "Content-Type: application/json" \
  -d '{ "host": "laptop", "lines": [{ "level": "info", "message": "Hello" }] }'
```

It answers `{"saved":1}` once the line is in the database, and then it's on the search page as well.

If there's no answer, send the same batch again. Give each batch its own `"batchId"` (any UUID) and it's only saved once, however many times it's sent.

To send a lot of made-up lines (needs the .NET 10 SDK), use the log generator. This sends 10,000 of them, spread over the last 24 hours, and `--help` shows what else it can do:

```
dotnet run --project tools/loggen -- --key lw_...
```

The full API is described at `/openapi/v1.json`. `/health` says whether the API is running, and `/ready` whether it can reach the database as well.

## Monitoring

```
docker compose --profile demo --profile monitoring up -d
```

This also starts Grafana at http://localhost:3000, with a dashboard that shows how many lines are saved per second, how long saving and searching take, and how full the queue is. Under it are the latest requests. Click one to see where the time went, down to the queries in the database.

The API and the page measure this with OpenTelemetry. To send it somewhere else, set the standard `OTEL_EXPORTER_OTLP_*` variables in `compose.yaml`. Without them, nothing is measured.

## Watching log files

The agent follows log files and sends every new line. It reads its settings from `logwatcher.json`, or from another file with `--config`:

```json
{
  "url": "http://localhost:5164",
  "host": "laptop",
  "stateDirectory": "state",
  "logs": [
    { "path": "/var/log/shop/app-*.log", "key": "$SHOP_KEY" },
    {
      "path": "/var/log/nginx/error.log",
      "key": "$NGINX_KEY",
      "pattern": "^(?<time>\\S+ \\S+) \\[(?<level>\\w+)\\] (?<message>.*)$"
    }
  ]
}
```

- `path` can have a `*` in the file name, for apps that start a new file every day. A log that is renamed, such as `app.log` to `app.log.1`, is followed without it.
- `key` is the API key of the app. With a `$` in front, it's read from that environment variable. To read it from a file, use `keyFile` instead.
- `stateDirectory` is where the agent remembers what it has sent. Keep it, because without it every log is sent again from the start.
- JSON lines from Serilog, the .NET console logger, Pino and others are understood by themselves. For other logs, `pattern` is a regular expression with groups called `time`, `level` and `message`. Any other named groups can be found under the line as well. A time without a time zone is in the zone of the machine.

Before a line leaves the machine, email addresses, passwords, tokens and keys are taken out. To take out more, add your own patterns, for example `"redact": ["customer \\d+"]`.

To run it in Docker, give it the config and the logs, and a volume for its state. Paths in the config are the ones inside the container, with `/var/lib/logwatcher` as `stateDirectory`:

```
docker build -t logwatcher-agent agent
docker run -d --network host -e SHOP_KEY \
  -v ./logwatcher.json:/etc/logwatcher/logwatcher.json:ro \
  -v /var/log/shop:/var/log/shop:ro \
  -v logwatcher-state:/var/lib/logwatcher \
  logwatcher-agent
```

If the API is away, the agent keeps trying and catches up later. How it makes sure that every line arrives once is in [ADR 9](docs/adr/0009-save-the-batch-before-sending-it.md), and what it can't do is in [ADR 8](docs/adr/0008-look-at-logs-every-second.md).

## Building

.NET services (needs the .NET 10 SDK, and Docker running for the database tests):

```
dotnet build
dotnet test
```

To run the API and the search page outside Docker, start only the database first:

```
docker compose up -d postgres
dotnet run --project src/LogWatcher.Api
dotnet run --project src/LogWatcher.Web
```

C++ agent, on Linux (needs CMake 3.25+, Ninja and the packages `libcurl4-openssl-dev`, `nlohmann-json3-dev` and `libpcre2-dev`):

```
cd agent
cmake --preset debug
cmake --build --preset debug
ctest --preset debug
```

On Windows, use `windows` instead of `debug`. It needs Visual Studio, and the environment variable `VCPKG_ROOT` set to where [vcpkg](https://vcpkg.io) is. The libraries are downloaded by themselves.

## License

MIT
