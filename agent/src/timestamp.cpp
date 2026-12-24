#include "logwatcher/timestamp.hpp"

#include <algorithm>
#include <array>
#include <cmath>
#include <ctime>
#include <format>

namespace logwatcher {

namespace {

using namespace std::chrono;

struct Fields {
    int year = 0;
    int month = 0;
    int day = 0;
    int hour = 0;
    int minute = 0;
    int second = 0;
    microseconds fraction{0};
    // How far ahead of UTC the clock is, if the text says so
    std::optional<minutes> offset = {};
};

// Reads a text from start to end. Every function returns false if the text goes on with something
// else, and stays where it is.
class Scanner {
public:
    explicit Scanner(std::string_view text) : rest_(text) {}

    bool is_done() const { return rest_.empty(); }

    bool skip_one_of(std::string_view characters)
    {
        if (rest_.empty() || characters.find(rest_.front()) == std::string_view::npos) {
            return false;
        }
        rest_.remove_prefix(1);
        return true;
    }

    bool skip(std::string_view text)
    {
        if (!rest_.starts_with(text)) {
            return false;
        }
        rest_.remove_prefix(text.size());
        return true;
    }

    bool read_number(std::size_t digits, int& number)
    {
        if (count_digits() < digits) {
            return false;
        }
        number = 0;
        for (const char digit : rest_.substr(0, digits)) {
            number = number * 10 + (digit - '0');
        }
        rest_.remove_prefix(digits);
        return true;
    }

    bool read_month_name(int& month)
    {
        constexpr std::array<std::string_view, 12> kNames = {
            "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"};
        const auto name = std::ranges::find(kNames, rest_.substr(0, 3));
        if (name == kNames.end()) {
            return false;
        }
        month = static_cast<int>(name - kNames.begin()) + 1;
        rest_.remove_prefix(3);
        return true;
    }

    // Reads the part of a second. Anything smaller than a microsecond is dropped.
    bool read_fraction(microseconds& fraction)
    {
        const auto digits = count_digits();
        if (digits == 0) {
            return false;
        }
        int count = 0;
        for (std::size_t i = 0; i < 6; ++i) {
            count = count * 10 + (i < digits ? rest_[i] - '0' : 0);
        }
        fraction = microseconds(count);
        rest_.remove_prefix(digits);
        return true;
    }

private:
    std::size_t count_digits() const
    {
        return std::min(rest_.find_first_not_of("0123456789"), rest_.size());
    }

    std::string_view rest_;
};

bool read_date(Scanner& scanner, Fields& fields)
{
    return scanner.read_number(4, fields.year) && scanner.skip_one_of("-/") &&
           scanner.read_number(2, fields.month) && scanner.skip_one_of("-/") &&
           scanner.read_number(2, fields.day) && scanner.skip_one_of("T ");
}

bool read_date_of_request(Scanner& scanner, Fields& fields)
{
    return scanner.read_number(2, fields.day) && scanner.skip("/") &&
           scanner.read_month_name(fields.month) && scanner.skip("/") &&
           scanner.read_number(4, fields.year) && scanner.skip(":");
}

bool read_time(Scanner& scanner, Fields& fields)
{
    return scanner.read_number(2, fields.hour) && scanner.skip(":") &&
           scanner.read_number(2, fields.minute) &&
           (!scanner.skip(":") || scanner.read_number(2, fields.second)) &&
           (!scanner.skip_one_of(".,") || scanner.read_fraction(fields.fraction));
}

bool read_zone(Scanner& scanner, Fields& fields)
{
    scanner.skip(" ");
    if (scanner.is_done()) {
        return true;
    }
    if (scanner.skip("Z") || scanner.skip("UTC") || scanner.skip("GMT")) {
        fields.offset = minutes(0);
        return scanner.is_done();
    }

    const bool is_ahead = scanner.skip("+");
    if (!is_ahead && !scanner.skip("-")) {
        return false;
    }
    int hour = 0;
    int minute = 0;
    if (!scanner.read_number(2, hour)) {
        return false;
    }
    scanner.skip(":");
    if (!scanner.is_done() && !scanner.read_number(2, minute)) {
        return false;
    }
    const auto offset = hours(hour) + minutes(minute);
    fields.offset = is_ahead ? offset : -offset;
    return scanner.is_done();
}

std::optional<Timestamp> to_timestamp(const Fields& fields)
{
    const auto date = year(fields.year) / fields.month / fields.day;
    // 60 is a leap second
    if (!date.ok() || fields.hour > 23 || fields.minute > 59 || fields.second > 60) {
        return std::nullopt;
    }
    if (fields.offset) {
        return sys_days(date) + hours(fields.hour) + minutes(fields.minute) +
               seconds(fields.second) + fields.fraction - *fields.offset;
    }

    std::tm local{};
    local.tm_year = fields.year - 1900;
    local.tm_mon = fields.month - 1;
    local.tm_mday = fields.day;
    local.tm_hour = fields.hour;
    local.tm_min = fields.minute;
    local.tm_sec = fields.second;
    local.tm_isdst = -1; // find out whether it's summer time
    return sys_seconds(seconds(std::mktime(&local))) + fields.fraction;
}

// A time long before or after now is a mistake, or not a time at all.
std::optional<Timestamp> if_likely(std::optional<Timestamp> time)
{
    const bool is_likely =
        time && *time >= sys_days(year(2000) / 1 / 1) && *time < sys_days(year(2200) / 1 / 1);
    return is_likely ? time : std::nullopt;
}

} // namespace

std::optional<Timestamp> parse_timestamp(std::string_view text)
{
    constexpr std::string_view kSpaces = " \t";
    text.remove_prefix(std::min(text.find_first_not_of(kSpaces), text.size()));
    text = text.substr(0, text.find_last_not_of(kSpaces) + 1);

    for (const auto read_any_date : {read_date, read_date_of_request}) {
        Scanner scanner(text);
        Fields fields;
        if (read_any_date(scanner, fields) && read_time(scanner, fields) &&
            read_zone(scanner, fields)) {
            return if_likely(to_timestamp(fields));
        }
    }
    return std::nullopt;
}

std::optional<Timestamp> parse_unix_time(double number)
{
    // As seconds, 100 billion is the year 5138. As milliseconds it's 1973.
    constexpr double kTooManySeconds = 1e11;
    for (const double per_second : {1.0, 1e3, 1e6, 1e9}) {
        const double value = number / per_second;
        if (value >= 0 && value < kTooManySeconds) {
            return if_likely(Timestamp(microseconds(std::llround(value * 1e6))));
        }
    }
    return std::nullopt;
}

std::string to_string(Timestamp time)
{
    return std::format("{:%FT%T}Z", time);
}

} // namespace logwatcher
