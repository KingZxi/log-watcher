# Log Watcher

[![CI](https://github.com/KingZxi/log-watcher/actions/workflows/ci.yml/badge.svg)](https://github.com/KingZxi/log-watcher/actions/workflows/ci.yml)

Self-hosted log search for my own projects. A small C++ agent follows log files on Windows and Linux and sends every line to an ASP.NET Core API, which saves them in PostgreSQL. It saves at least 27,000 lines a second and searches a million lines in under 0.3 seconds, on a 4-core machine ([benchmarks](docs/benchmarks.md)). Crash any part of it while logs are coming in, and every line still arrives, once.

![Searching for failed payments and opening an error](docs/images/search.gif)

## How it works

```mermaid
flowchart LR
    logs[(Log files)] --> agent[Agent<br/>C++]
    agent -- zipped batches --> api[API and worker<br/>ASP.NET Core]
    api -- COPY --> db[(PostgreSQL)]
    db --> page[Search page<br/>Blazor]
```

1. The **agent** follows each log, also when it's renamed or emptied. It reads the time and the level of every line, takes out passwords and other private data, and sends the lines in batches.
2. The **API** puts each batch in a queue in memory, and only answers once it's saved. When the queue is full, it says so, and the agent tries again later.
3. The **worker** runs next to it and saves everything that's waiting in one go. A batch that's sent twice is recognised by its id and saved once.
4. The **database** keeps each day in its own partition, so deleting old logs (after 14 days) takes no time.
5. The **search page** finds text, apps, levels and times, and works without JavaScript.

Why it's built this way is in the [decision records](docs/adr/README.md).

## Where to look

| Topic | What there is | Where |
| --- | --- | --- |
| C# and .NET | Queue with back-pressure, a worker that finishes its work before it stops, API keys, OpenAPI | [src/LogWatcher.Api](src/LogWatcher.Api) |
| PostgreSQL | Partitions by day, bulk `COPY`, trigram index, paging by position | [src/LogWatcher.Storage](src/LogWatcher.Storage), [benchmarks](docs/benchmarks.md) |
| Blazor | Search page that works without JavaScript | [src/LogWatcher.Web](src/LogWatcher.Web) |
| C++ | Following files through renames on Linux and Windows, retries, continuing after a crash | [agent](agent) |
| Docker | Small images that don't run as root, and a stack that sets itself up | [compose.yaml](compose.yaml) |
| Testing | Tests against a real Postgres, killing the API while it saves, sanitizers for C++ | [tests](tests), [agent/tests](agent/tests) |
| CI and releases | Three compilers, CodeQL, the whole demo started and searched on every change, images and a Windows program for each version | [.github/workflows](.github/workflows) |
| Monitoring | Metrics and traces with OpenTelemetry, shown in Grafana | [src/LogWatcher.Telemetry](src/LogWatcher.Telemetry), [docker/grafana](docker/grafana) |

## Quick start

Needs Docker with Compose v2. This starts everything, with a made-up web shop that writes a log:

```
git clone https://github.com/KingZxi/log-watcher.git
cd log-watcher
docker compose --profile demo up -d
```

Open http://localhost:5165 to search it. The page can only be opened on the same machine, because there's no login.

Without `--profile demo`, there's no shop and the only logs are Log Watcher's own. To change ports, passwords, the time zone of the page or how long logs are kept, copy `.env.example` to `.env` and edit it.

## Sending your own logs

Each app that sends logs needs its own API key:

```
docker compose run --rm api keys add my-app
```

`keys list` shows them all, and `keys revoke <id>` stops one from working. With `--to <file>` behind it, `keys add` writes the key to a file instead.

Give that key to the [agent](#watching-log-files), which sends every new line of a log file. An app can also send its logs by itself:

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

On Windows, download it from the [latest release](https://github.com/KingZxi/log-watcher/releases/latest) and start it with `logwatcher-agent --config logwatcher.json`.

To run it in Docker, give it the config and the logs, and a volume for its state. Paths in the config are the ones inside the container, with `/var/lib/logwatcher` as `stateDirectory`:

```
docker run -d --network host -e SHOP_KEY \
  -v ./logwatcher.json:/etc/logwatcher/logwatcher.json:ro \
  -v /var/log/shop:/var/log/shop:ro \
  -v logwatcher-state:/var/lib/logwatcher \
  ghcr.io/kingzxi/log-watcher-agent
```

If the API is away, the agent keeps trying and catches up later. How it makes sure that every line arrives once is in [ADR 9](docs/adr/0009-save-the-batch-before-sending-it.md), and what it can't do is in [ADR 8](docs/adr/0008-look-at-logs-every-second.md).

## Monitoring

```
docker compose --profile demo --profile monitoring up -d
```

This also starts Grafana at http://localhost:3000, with a dashboard that shows how many lines are saved per second, how long saving and searching take, and how full the queue is. Under it are the latest requests. Click one to see where the time went, down to the queries in the database.

![The Grafana dashboard](docs/images/dashboard.png)

The API and the page measure this with OpenTelemetry. To send it somewhere else, set the standard `OTEL_EXPORTER_OTLP_*` variables in `compose.yaml`. Without them, nothing is measured.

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

C++ agent, on Linux (needs CMake 3.25+, Ninja and the packages `libcurl4-openssl-dev`, `nlohmann-json3-dev`, `libpcre2-dev` and `zlib1g-dev`):

```
cd agent
cmake --preset debug
cmake --build --preset debug
ctest --preset debug
```

On Windows, use `windows` instead of `debug`. It needs Visual Studio, and the environment variable `VCPKG_ROOT` set to where [vcpkg](https://vcpkg.io) is. The libraries are downloaded by themselves.

## What's next

- Alerts, for a site that's down or an app that has gone quiet
- New lines showing up on the page by themselves
- A public demo on Azure, set up with Terraform

## License

MIT
