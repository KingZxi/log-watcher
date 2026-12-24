#include "logwatcher/redactor.hpp"

#include <utility>

namespace logwatcher {

namespace {

using nlohmann::json;

constexpr auto kRedacted = "[redacted]";

} // namespace

Redactor::Redactor(std::vector<Pattern> extra_patterns)
    // The name of an attribute that has a secret as its value, such as "password" or "accessToken"
    : secret_name_(R"((?i)(?:password|passwd|pwd|secret|token|api[_-]?key|authorization|cookie)$)")
{
    // postgres://user:password@server
    rules_.push_back({Pattern(R"((://[^\s:/@]*:)[^\s/@]+(?=@))"), "$1[redacted]"});

    // Authorization: Basic dXNlcjpwYXNz
    rules_.push_back(
        {Pattern(R"((?i)\b(authorization["']?\s*[:=]\s*["']?|cookie["']?\s*[:=]\s*["']?)[^"']+)"),
         "$1[redacted]"});

    // password=hunter2, "api_key": "123" and also the \"token\": \"123\" of JSON inside JSON.
    // The closing quote can be missing, because a long line is cut.
    rules_.push_back({Pattern(R"((?ix)
        ( (?:password|passwd|pwd|secret|token|api[_-]?key) \\?["']? \s*[:=]\s* )
        (?: " (?:[^"\\]|\\.)*+ "?
          | ' [^']*+ '?
          | \\" (?:[^"\\]|\\[^"])*+ (?:\\")?
          | [^\s,;&"']+ ))"),
                      "$1[redacted]"});

    // Bearer 7f9c2ba4e88f827d
    rules_.push_back({Pattern(R"((?i)\b(bearer\s+)(?=[^\s"',]*\d)[^\s"',]{8,})"), "$1[redacted]"});

    // Tokens that are easy to recognise: JSON web tokens, and the keys of Log Watcher, GitHub,
    // Stripe and AWS
    rules_.push_back({Pattern(R"((?x)
        \b (?: eyJ[\w-]+\.[\w-]+\.[\w-]*
             | (?:lw|gh[opsur]|github_pat|[rs]k_(?:live|test))_\w[\w-]{15,}
             | A[KS]IA[A-Z0-9]{16} ))"),
                      kRedacted});

    // The first part makes sure that it only starts at the beginning of a word. Trying every letter
    // of a very long word would take seconds.
    rules_.push_back({Pattern(R"((?<![\w.+-])[\w.+-]+@(?:[\w-]+\.)+\p{L}{2,})"), "[email]"});

    for (auto& pattern : extra_patterns) {
        rules_.push_back({std::move(pattern), kRedacted});
    }
}

void Redactor::redact(Entry& entry) const
{
    entry.message = redact(std::move(entry.message));
    entry.level = redact(std::move(entry.level));
    entry.attributes = redact(std::as_const(entry.attributes));
}

std::string Redactor::redact(std::string text) const
{
    for (const auto& [pattern, replacement] : rules_) {
        auto replaced = pattern.replace(text, replacement);
        if (!replaced) {
            // Losing a line is better than sending something that nobody has agreed to
            return "[redacted, because it took too long to check]";
        }
        text = std::move(*replaced);
    }
    return text;
}

json Redactor::redact(const json& value) const
{
    if (value.is_string()) {
        return redact(value.get<std::string>());
    }
    if (value.is_array()) {
        auto result = json::array();
        for (const auto& item : value) {
            result.push_back(redact(item));
        }
        return result;
    }
    if (value.is_object()) {
        auto result = json::object();
        for (const auto& [name, item] : value.items()) {
            result[redact(name)] = secret_name_.match(name) ? json(kRedacted) : redact(item);
        }
        return result;
    }
    return value;
}

} // namespace logwatcher
