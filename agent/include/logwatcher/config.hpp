#pragma once

#include "logwatcher/pattern.hpp"

#include <filesystem>
#include <optional>
#include <stdexcept>
#include <string>
#include <vector>

namespace logwatcher {

struct LogConfig {
    // Where the log is. The file name can have a * for any text.
    std::filesystem::path path;
    // The API key of the app that writes it
    std::string key;
    // How to read lines that aren't JSON
    std::optional<Pattern> pattern;
};

struct Config {
    std::string url;
    // The name of this machine, which is shown with every line
    std::string host;
    // Where the agent remembers what it has sent
    std::filesystem::path state_directory;
    std::vector<LogConfig> logs;
    // What to take out of the lines, on top of what the agent always takes out
    std::vector<Pattern> redact;
};

// The message says what is wrong with the file, and where.
class ConfigError : public std::runtime_error {
public:
    using std::runtime_error::runtime_error;
};

// Reads the config file. Paths in it are relative to the directory it's in.
// Throws ConfigError if it can't be read, or if something in it is missing or misspelled.
Config read_config(const std::filesystem::path& path);

} // namespace logwatcher
