#pragma once

#include <string>
#include <string_view>

namespace logwatcher {

// Makes a text smaller. Log lines look a lot like each other, so it's usually about ten times.
std::string gzip(std::string_view text);

} // namespace logwatcher
