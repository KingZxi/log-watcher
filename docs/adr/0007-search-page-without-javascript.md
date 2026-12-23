# 7. Search page without JavaScript

Date: 2026-12-23

## Status

Accepted

## Context

The search page is made with Blazor, which can work in a few ways:

- **Interactive on the server.** Every open tab keeps a connection to the server, which remembers the state of the page and sends changes to the browser.
- **Interactive in the browser.** The app is downloaded and runs there. It needs an API for searching.
- **Static.** The server makes the HTML for each request and is done with it.

The page has a form and a list of results. Log lines come from outside and can contain anything, so they can't be trusted.

## Decision

The page is static. The form puts the filters in the address, and the server answers with the results.

The headers of the page forbid all scripts.

## Consequences

- A search can be bookmarked and shared, and the back button works.
- Nothing is lost when the server restarts or the laptop goes to sleep, because there's no connection to lose.
- If a log line ever got onto the page as HTML, the browser still wouldn't run it.
- The browser's time zone isn't known to the server, so times are in the time zone of the server. The page says which one that is.
- Live tail needs new lines to appear by themselves. That part will be interactive when it's added, and the headers will have to allow Blazor's own script.
