# 8. Look at log files every second

Date: 2026-12-23

## Status

Accepted

## Context

The agent has to notice new lines, and also that a log was renamed, emptied or replaced by a new one. Systems can tell a program about changes to files: Linux with inotify, Windows with `ReadDirectoryChangesW`. Those are two different pieces of code, they can miss changes when a lot happens at once, and they don't work on network drives and some Docker volumes.

A name isn't enough to recognise a log either. After a rotation `app.log` is a different file, and the old one, with lines that may not be sent yet, is now called `app.log.1`.

## Decision

The agent looks at each log once a second. It recognises files by the id that the system gives them (the inode on Linux, the file id on Windows), and keeps a renamed or deleted file open until nothing has been written to it for 10 seconds.

A system can give the id of a deleted file to a new one. So the agent also remembers a hash of the last 256 bytes before the place where it stopped. If those changed, it's another file, or the same one after it was emptied, and it starts at the beginning.

## Consequences

- The same code runs on Linux, on Windows and in Docker, and it's the same code that finds the place again after a restart.
- A line is on its way within about a second. That's fine for searching logs.
- Looking costs next to nothing: one check for each file, and only new bytes are read.
- Some tools copy a log and then empty it (`copytruncate` in logrotate). Lines that are written after the last look and before the log is emptied are lost. No agent can avoid that, so it's better to rotate by renaming.
- A log that is created and renamed again between two looks is never found. That only happens if the agent isn't running while a log is rotated more than once.
