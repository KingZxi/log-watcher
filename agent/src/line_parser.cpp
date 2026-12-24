#include "logwatcher/line_parser.hpp"

#include <algorithm>
#include <initializer_list>
#include <string_view>
#include <utility>

namespace logwatcher {

namespace {

using nlohmann::json;

// The API reads JSON up to 64 levels deep, and refuses the whole batch if there are more
constexpr int kMaxDepth = 32;

constexpr std::size_t kMaxMessageLength = 64 * 1024;

std::optional<json> parse_object(const std::string& text)
{
    if (text[text.find_first_not_of(" \t")] != '{') {
        return std::nullopt;
    }

    bool too_deep = false;
    const auto check_depth = [&too_deep](int depth, json::parse_event_t, json&) {
        too_deep = too_deep || depth > kMaxDepth;
        return !too_deep;
    };
    constexpr bool kThrow = false;
    auto object = json::parse(text, check_depth, kThrow);
    return object.is_object() && !too_deep ? std::optional(std::move(object)) : std::nullopt;
}

bool is_same_name(std::string_view left, std::string_view right)
{
    const auto to_lower = [](char letter) {
        return letter >= 'A' && letter <= 'Z' ? static_cast<char>(letter - 'A' + 'a') : letter;
    };
    return std::ranges::equal(left, right, {}, to_lower, to_lower);
}

// Takes the first of these fields that can be converted out of the object.
template <typename Convert>
auto take(json& object, std::initializer_list<std::string_view> names, Convert convert)
{
    for (const auto name : names) {
        for (auto field = object.begin(); field != object.end(); ++field) {
            if (!is_same_name(field.key(), name)) {
                continue;
            }
            if (auto value = convert(*field)) {
                object.erase(field);
                return value;
            }
        }
    }
    return decltype(convert(object)){};
}

std::optional<std::string> to_text(const json& value)
{
    const auto* text = value.get_ptr<const std::string*>();
    return text != nullptr && !text->empty() ? std::optional(*text) : std::nullopt;
}

std::optional<Timestamp> to_time(const json& value)
{
    if (const auto text = to_text(value)) {
        return parse_timestamp(*text);
    }
    return value.is_number() ? parse_unix_time(value.get<double>()) : std::nullopt;
}

std::optional<std::string> to_level(const json& value)
{
    // Pino, a library for Node.js, writes 10 for trace up to 60 for fatal
    if (value.is_number_integer() && value >= 10 && value <= 60) {
        return value.dump();
    }
    return to_text(value);
}

// The name in a placeholder like {Id}, {@Order} or {Price,8:0.00}
std::string_view get_name(std::string_view placeholder)
{
    placeholder.remove_prefix(std::min(placeholder.find_first_not_of("{@$"), placeholder.size()));
    return placeholder.substr(0, placeholder.find_first_of(",:}"));
}

// Serilog keeps the message and its values apart: "Order {Id} paid", with an Id of 7. This fills in
// the values, without the formatting that a value can have, as in "{Price:0.00}".
std::string fill_in(std::string_view message, const json& values)
{
    std::string result;
    while (!message.empty() && result.size() < kMaxMessageLength) {
        const auto brace = std::min(message.find_first_of("{}"), message.size());
        result += message.substr(0, brace);
        message.remove_prefix(brace);

        if (message.starts_with("{{") || message.starts_with("}}")) {
            result += message.front();
            message.remove_prefix(2);
            continue;
        }

        // From one brace to the other. Anything that isn't a value stays as it is.
        const auto placeholder = message.substr(0, message.find('}')).size() + 1;
        const auto part = message.substr(0, placeholder);
        message.remove_prefix(part.size());
        const auto value = values.find(get_name(part));
        if (value == values.end()) {
            result += part;
        } else {
            result += value->is_string() ? value->get<std::string>() : value->dump();
        }
    }
    return result;
}

std::optional<Entry> parse_json(const std::string& text)
{
    auto fields = parse_object(text);
    if (!fields) {
        return std::nullopt;
    }

    Entry entry;
    entry.time = take(*fields, {"@t", "timestamp", "@timestamp", "time", "ts"}, to_time);
    entry.level =
        take(*fields, {"@l", "level", "loglevel", "severity", "levelname"}, to_level).value_or("");

    auto message = take(*fields, {"@m", "message", "msg"}, to_text);
    const auto serilog_message = take(*fields, {"@mt"}, to_text);
    if (serilog_message) {
        if (!message) {
            message = fill_in(*serilog_message, *fields);
        }
        if (entry.level.empty()) {
            // Serilog leaves it out if it's this one, because most lines have it
            entry.level = "Information";
        }
    }
    if (!message) {
        entry.message = text;
        return entry;
    }

    entry.message = std::move(*message);
    if (auto exception = take(*fields, {"@x"}, to_text)) {
        fields->emplace("exception", std::move(*exception));
    }
    entry.attributes = std::move(*fields);
    return entry;
}

} // namespace

std::optional<Entry> LineParser::parse(const Line& line)
{
    if (line.text.find_first_not_of(" \t") == std::string::npos) {
        return std::nullopt;
    }

    auto entry = parse_json(line.text);
    if (entry) {
        last_time_.reset();
        last_level_.clear();
    } else {
        entry = parse_text(line.text);
    }

    if (line.length > LineReader::kMaxLineLength) {
        entry->attributes["original_length"] = line.length;
    }
    return entry;
}

Entry LineParser::parse_text(const std::string& text)
{
    auto groups = pattern_ ? pattern_->match(text) : std::nullopt;
    if (!groups) {
        // With a pattern, this line belongs to the one above. Most likely it's from a stack trace.
        return {.message = text, .time = last_time_, .level = last_level_};
    }

    Entry entry{.message = text};
    for (auto& [name, value] : *groups) {
        if (name == "message") {
            entry.message = value.empty() ? text : std::move(value);
        } else if (name == "level") {
            entry.level = std::move(value);
        } else if (const auto time = name == "time" ? parse_timestamp(value) : std::nullopt) {
            entry.time = time;
        } else {
            entry.attributes[name] = std::move(value);
        }
    }
    last_time_ = entry.time;
    last_level_ = entry.level;
    return entry;
}

} // namespace logwatcher
