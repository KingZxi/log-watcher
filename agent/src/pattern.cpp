#include "logwatcher/pattern.hpp"

#include <array>
#include <cstdint>
#include <new>
#include <span>
#include <stdexcept>

#define PCRE2_CODE_UNIT_WIDTH 8
#include <pcre2.h>

namespace logwatcher {

namespace {

// Some expressions try so many ways to match a line that they never seem to finish. These limits
// are far more than a normal one needs, and stop the others in a fraction of a second.
constexpr std::uint32_t kMaxSteps = 1'000'000;
constexpr std::uint32_t kMaxMemory = 20 * 1024; // in KB

PCRE2_SPTR to_pcre2(std::string_view text)
{
    return reinterpret_cast<PCRE2_SPTR>(text.data());
}

template <typename T> T get_info(const pcre2_code* code, std::uint32_t what)
{
    T value{};
    pcre2_pattern_info(code, what, &value);
    return value;
}

} // namespace

void Pattern::Free::operator()(pcre2_code* code) const
{
    pcre2_code_free(code);
}

void Pattern::Free::operator()(pcre2_match_context* limits) const
{
    pcre2_match_context_free(limits);
}

Pattern::Pattern(const std::string& expression) : limits_(pcre2_match_context_create(nullptr))
{
    int error = 0;
    PCRE2_SIZE position = 0;
    code_.reset(pcre2_compile(to_pcre2(expression), expression.size(), PCRE2_UTF | PCRE2_UCP,
                              &error, &position, nullptr));
    if (code_ == nullptr) {
        std::array<char, 256> message{};
        pcre2_get_error_message(error, reinterpret_cast<PCRE2_UCHAR*>(message.data()),
                                message.size());
        throw std::invalid_argument(std::string(message.data()) + " at character " +
                                    std::to_string(position + 1));
    }

    if (limits_ == nullptr) {
        throw std::bad_alloc();
    }
    pcre2_set_match_limit(limits_.get(), kMaxSteps);
    pcre2_set_heap_limit(limits_.get(), kMaxMemory);

    // The table has an entry of the same size for each name: two bytes for the number of the group,
    // then the name with a zero behind it.
    const std::size_t count = get_info<std::uint32_t>(code_.get(), PCRE2_INFO_NAMECOUNT);
    const std::size_t size = get_info<std::uint32_t>(code_.get(), PCRE2_INFO_NAMEENTRYSIZE);
    const std::span table(get_info<PCRE2_SPTR>(code_.get(), PCRE2_INFO_NAMETABLE), count * size);
    for (std::size_t i = 0; i < count; ++i) {
        const auto entry = table.subspan(i * size, size);
        groups_.push_back({.name = reinterpret_cast<const char*>(entry.data() + 2),
                           .number = static_cast<std::size_t>(entry[0] << 8 | entry[1])});
    }
}

std::optional<std::vector<Pattern::Group>> Pattern::match(std::string_view text) const
{
    const std::unique_ptr<pcre2_match_data, decltype(&pcre2_match_data_free)> data(
        pcre2_match_data_create_from_pattern(code_.get(), nullptr), &pcre2_match_data_free);
    if (data == nullptr) {
        throw std::bad_alloc();
    }

    const int matched = pcre2_match(code_.get(), to_pcre2(text), text.size(), 0, PCRE2_NO_UTF_CHECK,
                                    data.get(), limits_.get());
    if (matched < 0) {
        return std::nullopt;
    }

    // Each group has a begin and an end
    const std::span places(pcre2_get_ovector_pointer(data.get()),
                           std::size_t{2} * pcre2_get_ovector_count(data.get()));
    std::vector<Group> groups;
    for (const auto& [name, number] : groups_) {
        const auto begin = places[2 * number];
        const auto end = places[2 * number + 1];
        if (begin != PCRE2_UNSET) {
            groups.push_back({.name = name, .text = std::string(text.substr(begin, end - begin))});
        }
    }
    return groups;
}

std::optional<std::string> Pattern::replace(std::string_view text,
                                            std::string_view replacement) const
{
    // If the result doesn't fit, PCRE2 says how much room it needs
    std::string result(text.size() + 256, '\0');
    while (true) {
        PCRE2_SIZE size = result.size() + 1; // a string has room for a zero at the end
        const int replaced = pcre2_substitute(
            code_.get(), to_pcre2(text), text.size(), 0,
            PCRE2_NO_UTF_CHECK | PCRE2_SUBSTITUTE_GLOBAL | PCRE2_SUBSTITUTE_OVERFLOW_LENGTH,
            nullptr, limits_.get(), to_pcre2(replacement), replacement.size(),
            reinterpret_cast<PCRE2_UCHAR*>(result.data()), &size);
        if (replaced >= 0) {
            result.resize(size);
            return result;
        }
        if (replaced != PCRE2_ERROR_NOMEMORY || size <= result.size() + 1) {
            return std::nullopt;
        }
        result.resize(size);
    }
}

} // namespace logwatcher
