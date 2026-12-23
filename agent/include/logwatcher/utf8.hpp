#pragma once

#include <filesystem>
#include <string>

namespace logwatcher {

// Replaces everything that isn't valid UTF-8 with U+FFFD, the question mark in a diamond.
std::string to_valid_utf8(std::string text);

// Paths have their own encoding on Windows, which not every character fits in.
std::string to_utf8(const std::filesystem::path& path);
std::filesystem::path to_path(const std::string& utf8);

} // namespace logwatcher
