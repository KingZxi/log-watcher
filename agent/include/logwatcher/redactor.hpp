#pragma once

#include "logwatcher/line_parser.hpp"
#include "logwatcher/pattern.hpp"

#include <string>
#include <vector>

namespace logwatcher {

// Takes private data out of log lines, before they leave this machine: email addresses, passwords,
// tokens and keys, and whatever the config adds.
class Redactor {
public:
    explicit Redactor(std::vector<Pattern> extra_patterns = {});

    void redact(Entry& entry) const;

private:
    struct Rule {
        Pattern pattern;
        std::string replacement;
    };

    std::string redact(std::string text) const;
    nlohmann::json redact(const nlohmann::json& value) const;

    std::vector<Rule> rules_;
    Pattern secret_name_;
};

} // namespace logwatcher
