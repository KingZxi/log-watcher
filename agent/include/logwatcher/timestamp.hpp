#pragma once

#include <chrono>
#include <optional>
#include <string>
#include <string_view>

namespace logwatcher {

using Timestamp = std::chrono::sys_time<std::chrono::microseconds>;

// Understands the ways that apps write the time in their logs:
//   2026-12-23T15:27:53.551Z      and the many variations of it
//   2026/12/23 15:27:53           nginx, for errors
//   23/Dec/2026:15:27:53 +0000    nginx and Apache, for requests
// Without a time zone, it's taken as the local time of this machine.
std::optional<Timestamp> parse_timestamp(std::string_view text);

// A number of seconds, milliseconds, microseconds or nanoseconds since 1970. How big it is shows
// which one.
std::optional<Timestamp> parse_unix_time(double number);

// For example 2026-12-23T15:27:53.551000Z
std::string to_string(Timestamp time);

} // namespace logwatcher
