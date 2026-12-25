# 10. Check for problems in the API

Date: 2026-12-24

## Status

Accepted

## Context

Searching logs only helps if somebody looks. Some problems should be noticed without that: an app that stopped logging, one that logs a lot of errors, or a website that's down.

Prometheus and Grafana can send alerts as well, but they're optional here, and what an app logs is in Postgres and not in Prometheus.

## Decision

The API checks a list of rules from its settings every 15 seconds. A rule only says whether something is wrong right now, or that it's too early to say. An alert starts when it's wrong, and ends by itself when it's fine again.

Alerts are rows in Postgres. A unique index allows one open alert for each rule, so checking again or running two copies of the API doesn't repeat it.

An app that never logged anything isn't quiet, but not set up yet. After a restart, the API first waits as long as an app is allowed to be quiet, because the agents need time to catch up. An alert that was open stays open in the meantime.

## Consequences

- The rules are in a settings file, so changing one means restarting the API. That fits a system for one person ([ADR 1](0001-single-user.md)).
- If a check fails, for example because the database is away, nothing changes. Not knowing isn't the same as fine.
- If the API itself is down, nobody gets an alert. Something outside has to watch it, for example by asking for `/health`.
- A value that keeps going back and forth over its limit gives a new alert every time.
