#pragma once

#include "logwatcher/line_reader.hpp"
#include "logwatcher/pattern.hpp"
#include "logwatcher/timestamp.hpp"

#include <optional>
#include <string>

#include <nlohmann/json.hpp>

namespace logwatcher {

// What a line from a log says.
struct Entry {
    std::string message;
    std::optional<Timestamp> time = {};
    // As the app wrote it, such as "warn" or "Information". Empty if the line doesn't have one.
    std::string level = {};
    // Everything else
    nlohmann::json attributes = nlohmann::json::object();
};

// Finds the time, the level and the message in the lines of a log. JSON is recognised by itself.
class LineParser {
public:
    // The pattern is for lines that aren't JSON. Its groups called time, level and message say what
    // is what, and any other named groups become attributes.
    explicit LineParser(std::optional<Pattern> pattern = std::nullopt)
        : pattern_(std::move(pattern))
    {
    }

    // Returns std::nullopt for a line without any text. Pass the lines in the order that they're
    // in, because some belong to the one above.
    std::optional<Entry> parse(const Line& line);

private:
    Entry parse_text(const std::string& text);

    std::optional<Pattern> pattern_;

    // From the last line that matched the pattern
    std::optional<Timestamp> last_time_;
    std::string last_level_;
};

} // namespace logwatcher
