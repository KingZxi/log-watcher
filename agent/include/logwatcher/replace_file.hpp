#pragma once

#include <filesystem>
#include <string_view>

namespace logwatcher {

// Replaces the content of a file in one go. After a crash or a power cut, the file has either all
// of the old content or all of the new. Throws std::system_error if it didn't work.
void replace_file(const std::filesystem::path& path, std::string_view content);

} // namespace logwatcher
