#pragma once

#include <cstdint>
#include <string_view>

namespace logwatcher {

// A small hash that gives the same result everywhere (FNV-1a), which std::hash doesn't promise.
constexpr std::uint64_t hash(std::string_view bytes)
{
    std::uint64_t result = 0xcbf29ce484222325;
    for (const char byte : bytes) {
        result ^= static_cast<unsigned char>(byte);
        result *= 0x100000001b3;
    }
    return result;
}

} // namespace logwatcher
