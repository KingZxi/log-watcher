-- Warnings and worse are a small part of the logs, but what people look for most. Without this,
-- finding the few errors of a quiet app means reading through everything it logged.
create index logs_warnings_idx on logs (timestamp, id) where severity >= 4; -- LogSeverity.Warning
