#pragma once

#include <memory>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

// PCRE2 declares these for every character size, and its header needs to know which one to use.
// That stays in pattern.cpp.
struct pcre2_real_code_8;
struct pcre2_real_match_context_8;

namespace logwatcher {

// A regular expression, in the syntax that Perl, .NET and most other languages share.
class Pattern {
public:
    struct Group {
        std::string name;
        std::string text;
    };

    // Throws std::invalid_argument, with a message that says what is wrong and where.
    explicit Pattern(const std::string& expression);

    // Returns the named groups that are part of the match, or std::nullopt if there's no match.
    // The text has to be valid UTF-8. An expression that takes far too long counts as no match.
    std::optional<std::vector<Group>> match(std::string_view text) const;

    // Replaces every match. In the replacement, $1 is the text of the first group.
    // Returns std::nullopt if it takes far too long.
    std::optional<std::string> replace(std::string_view text, std::string_view replacement) const;

private:
    struct Free {
        void operator()(pcre2_real_code_8* code) const;
        void operator()(pcre2_real_match_context_8* limits) const;
    };

    struct GroupNumber {
        std::string name;
        std::size_t number;
    };

    std::unique_ptr<pcre2_real_code_8, Free> code_;
    std::unique_ptr<pcre2_real_match_context_8, Free> limits_;
    std::vector<GroupNumber> groups_;
};

} // namespace logwatcher
