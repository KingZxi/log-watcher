#include "logwatcher/log.hpp"

#include <chrono>
#include <format>
#include <iostream>

namespace logwatcher {

namespace {

void write(std::string_view level, std::string_view message)
{
    const auto now = std::chrono::floor<std::chrono::seconds>(std::chrono::system_clock::now());

    // In one piece, so that lines from different threads don't get mixed
    std::cerr << std::format("{:%FT%TZ} {}: {}\n", now, level, message);
}

} // namespace

void log_info(std::string_view message)
{
    write("info", message);
}

void log_warning(std::string_view message)
{
    write("warning", message);
}

} // namespace logwatcher
