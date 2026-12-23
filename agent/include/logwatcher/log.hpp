#pragma once

#include <string_view>

namespace logwatcher {

// The agent's own log, which goes to the standard error output.
void log_info(std::string_view message);
void log_warning(std::string_view message);

} // namespace logwatcher
