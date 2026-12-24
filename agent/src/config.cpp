#include "logwatcher/config.hpp"

#include "logwatcher/utf8.hpp"

#include <algorithm>
#include <cstdlib>
#include <fstream>
#include <initializer_list>
#include <stdexcept>
#include <string_view>

#include <nlohmann/json.hpp>

namespace logwatcher {

namespace {

namespace fs = std::filesystem;
using nlohmann::json;

// Part of the config file, and what to call it in an error message
struct Section {
    const json& values;
    std::string name;

    [[noreturn]] void fail(const std::string& problem) const
    {
        throw ConfigError((name.empty() ? "" : name + ": ") + problem);
    }

    // A misspelled setting would otherwise be ignored without a word
    void allow_only(std::initializer_list<std::string_view> settings) const
    {
        if (!values.is_object()) {
            fail("this has to be an object with settings");
        }
        for (const auto& [setting, value] : values.items()) {
            if (std::ranges::find(settings, setting) == settings.end()) {
                fail("there's no setting called \"" + setting + "\"");
            }
        }
    }

    std::string get(const std::string& setting) const
    {
        const auto value = values.find(setting);
        if (value == values.end()) {
            fail("\"" + setting + "\" is missing");
        }
        if (!value->is_string() || value->get_ref<const std::string&>().empty()) {
            fail("\"" + setting + "\" has to be a text");
        }
        return value->get<std::string>();
    }
};

std::string read_url(const Section& section)
{
    auto url = section.get("url");
    if (!url.starts_with("http://") && !url.starts_with("https://")) {
        section.fail("\"url\" has to start with http:// or https://");
    }
    return url;
}

std::string read_key_file(const Section& section, const fs::path& path)
{
    std::ifstream file(path);
    std::string key;
    if (!std::getline(file, key) || key.empty()) {
        section.fail("there's no key in " + to_utf8(path));
    }
    if (key.ends_with('\r')) {
        key.pop_back();
    }
    return key;
}

// Keys can stay out of the config file: they can be in a file of their own, and "$SHOP_KEY" is the
// value of that environment variable.
std::string read_key(const Section& section, const fs::path& directory)
{
    const bool has_file = section.values.contains("keyFile");
    if (has_file && section.values.contains("key")) {
        section.fail("there can't be a \"key\" and a \"keyFile\"");
    }

    auto key = has_file ? read_key_file(section, directory / to_path(section.get("keyFile")))
                        : section.get("key");
    if (!has_file && key.starts_with('$')) {
        const auto name = key.substr(1);
        const char* value = std::getenv(name.c_str());
        if (value == nullptr || *value == '\0') {
            section.fail("the environment variable " + name + " isn't set");
        }
        key = value;
    }

    // Most likely the line ending of a file that the key was copied from
    if (key.find_first_of(" \t\r\n") != std::string::npos) {
        section.fail("there's a space or a line ending in the key");
    }
    return key;
}

Pattern make_pattern(const Section& section, const std::string& name, const std::string& expression)
{
    try {
        return Pattern(expression);
    } catch (const std::invalid_argument& error) {
        section.fail(name + " can't be used: " + error.what());
    }
}

std::optional<Pattern> read_pattern(const Section& section)
{
    if (!section.values.contains("pattern")) {
        return std::nullopt;
    }
    return make_pattern(section, "\"pattern\"", section.get("pattern"));
}

std::vector<Pattern> read_redact(const Section& section)
{
    const auto expressions = section.values.value("redact", json::array());
    if (!expressions.is_array()) {
        section.fail("\"redact\" has to be a list");
    }

    std::vector<Pattern> patterns;
    for (std::size_t i = 0; i < expressions.size(); ++i) {
        const auto name = "redact[" + std::to_string(i) + "]";
        if (!expressions[i].is_string()) {
            section.fail(name + " has to be a text");
        }
        patterns.push_back(make_pattern(section, name, expressions[i]));
    }
    return patterns;
}

} // namespace

Config read_config(const fs::path& path)
{
    std::ifstream file(path);
    if (!file) {
        throw ConfigError("can't open the file");
    }

    json root;
    try {
        constexpr bool kThrow = true;
        constexpr bool kIgnoreComments = true;
        root = json::parse(file, nullptr, kThrow, kIgnoreComments);
    } catch (const json::parse_error& error) {
        throw ConfigError(error.what());
    }

    const Section settings{root, ""};
    settings.allow_only({"url", "host", "stateDirectory", "logs", "redact"});

    const auto directory = path.parent_path();
    Config config{
        .url = read_url(settings),
        .host = settings.get("host"),
        .state_directory = directory / to_path(settings.get("stateDirectory")),
        .logs = {},
        .redact = read_redact(settings),
    };

    if (config.host.size() > 255) {
        settings.fail("\"host\" is too long");
    }

    const auto logs = root.find("logs");
    if (logs == root.end() || !logs->is_array() || logs->empty()) {
        settings.fail("\"logs\" has to be a list with at least one log");
    }
    for (std::size_t i = 0; i < logs->size(); ++i) {
        const Section log{logs->at(i), "logs[" + std::to_string(i) + "]"};
        log.allow_only({"path", "key", "keyFile", "pattern"});
        const auto log_path = (directory / to_path(log.get("path"))).lexically_normal();
        if (std::ranges::find(config.logs, log_path, &LogConfig::path) != config.logs.end()) {
            log.fail("this log is in the list twice");
        }
        config.logs.push_back({
            .path = log_path,
            .key = read_key(log, directory),
            .pattern = read_pattern(log),
        });
    }
    return config;
}

} // namespace logwatcher
