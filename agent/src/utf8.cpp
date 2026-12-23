#include "logwatcher/utf8.hpp"

#include <cstddef>
#include <string_view>

namespace logwatcher {

namespace {

constexpr std::string_view kReplacement = "\uFFFD";

struct Character {
    std::size_t length; // in bytes
    bool valid;
};

// Looks at the character that `text` starts with. An invalid one ends before the first byte that
// can't belong to it, because that byte may start a good character.
Character read_character(std::string_view text)
{
    const auto byte = [text](std::size_t i) { return static_cast<unsigned char>(text[i]); };
    const unsigned char first = byte(0);

    // The first byte says how many follow. Some also limit the second one, to rule out characters
    // that are written longer than needed, halves of a UTF-16 pair and numbers past U+10FFFF.
    std::size_t length = 0;
    unsigned char lowest = 0x80;
    unsigned char highest = 0xBF;
    if (first < 0x80) {
        return {1, true};
    }
    if (first >= 0xC2 && first <= 0xDF) {
        length = 2;
    } else if (first >= 0xE0 && first <= 0xEF) {
        length = 3;
        lowest = first == 0xE0 ? 0xA0 : 0x80;
        highest = first == 0xED ? 0x9F : 0xBF;
    } else if (first >= 0xF0 && first <= 0xF4) {
        length = 4;
        lowest = first == 0xF0 ? 0x90 : 0x80;
        highest = first == 0xF4 ? 0x8F : 0xBF;
    } else {
        return {1, false};
    }

    for (std::size_t i = 1; i < length; ++i) {
        if (i == text.size() || byte(i) < lowest || byte(i) > highest) {
            return {i, false};
        }
        lowest = 0x80;
        highest = 0xBF;
    }
    return {length, true};
}

} // namespace

std::string to_valid_utf8(std::string text)
{
    std::string result;
    std::size_t copied = 0;
    for (std::size_t i = 0; i < text.size();) {
        const auto [length, valid] = read_character(std::string_view(text).substr(i));
        if (!valid) {
            result.append(text, copied, i - copied).append(kReplacement);
            copied = i + length;
        }
        i += length;
    }

    // Almost every line is fine as it is
    if (copied == 0) {
        return text;
    }
    return result.append(text, copied);
}

std::string to_utf8(const std::filesystem::path& path)
{
    const auto text = path.u8string();
    return {text.begin(), text.end()};
}

std::filesystem::path to_path(const std::string& utf8)
{
    return std::u8string(utf8.begin(), utf8.end());
}

} // namespace logwatcher
