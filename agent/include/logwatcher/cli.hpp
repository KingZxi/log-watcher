#pragma once

#include <optional>
#include <string>
#include <vector>

namespace logwatcher {

struct CliOptions {
    std::string config_path = "logwatcher.yaml";
    bool show_version = false;
    bool show_help = false;
};

// Parses command line arguments (excluding argv[0]).
// Returns std::nullopt and fills `error` when the arguments are invalid.
std::optional<CliOptions> parse_cli(const std::vector<std::string>& args, std::string& error);

std::string usage();

} // namespace logwatcher
