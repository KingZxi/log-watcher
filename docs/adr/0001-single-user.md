# 1. Log Watcher is single-user in v1

Date: 2026-12-15

## Status

Accepted

## Context

Log Watcher is built to watch my own projects. Supporting several users or teams (multi-tenancy) would mean a `tenant_id` on every row, filtering on it in every query, per-tenant API keys and retention, and some kind of login for the UI.

Adding a tenant column to a large partitioned table later is painful, so this is worth deciding now rather than drifting into it.

## Decision

v1 is single-user. There is no tenant concept in the schema, API or UI.

- Each log source gets its own API key, so sources can be revoked individually.
- The search UI has no login while it only runs locally. Authentication gets added when it's deployed publicly (Azure milestone).

## Consequences

- Simpler schema, indexes and queries, and less to build before v1 is useful.
- If it ever needs to support other people, it needs a migration that adds `tenant_id` and backfills it. Because old partitions are dropped after the retention period (14 days), only recent partitions would need backfilling.
