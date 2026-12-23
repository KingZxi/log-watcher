#pragma once

#include <string>

namespace logwatcher {

// Replaces everything that isn't valid UTF-8 with U+FFFD, the question mark in a diamond.
std::string to_valid_utf8(std::string text);

} // namespace logwatcher
