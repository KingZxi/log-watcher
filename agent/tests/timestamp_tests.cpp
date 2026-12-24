#include "logwatcher/timestamp.hpp"

#include <gtest/gtest.h>

#include <cstdlib>
#include <ctime>
#include <ostream>

namespace logwatcher {

namespace {

struct Example {
    std::string text;
    std::string expected;

    friend void PrintTo(const Example& example, std::ostream* out) { *out << example.text; }
};

std::string parse_to_string(std::string_view text)
{
    const auto time = parse_timestamp(text);
    return time ? to_string(*time) : "no time";
}

class TimestampTest : public ::testing::TestWithParam<Example> {};

} // namespace

TEST_P(TimestampTest, IsUnderstood)
{
    EXPECT_EQ(parse_to_string(GetParam().text), GetParam().expected);
}

INSTANTIATE_TEST_SUITE_P(
    Formats, TimestampTest,
    ::testing::Values(Example{"2026-12-23T15:27:53.551704Z", "2026-12-23T15:27:53.551704Z"},
                      Example{"2026-12-23T15:27:53.5517046Z", "2026-12-23T15:27:53.551704Z"},
                      Example{"2026-12-23T15:27:53Z", "2026-12-23T15:27:53.000000Z"},
                      Example{"2026-12-23 15:27:53,551 UTC", "2026-12-23T15:27:53.551000Z"},
                      Example{"2026-12-23 15:27:53.551 +01:00", "2026-12-23T14:27:53.551000Z"},
                      Example{"2026-12-23T15:27-0530", "2026-12-23T20:57:00.000000Z"},
                      Example{"2026/12/31 23:30:00-01", "2027-01-01T00:30:00.000000Z"},
                      Example{"23/Dec/2026:15:27:53 +0000", "2026-12-23T15:27:53.000000Z"},
                      Example{" 2028-02-29T00:00:00Z ", "2028-02-29T00:00:00.000000Z"}));

INSTANTIATE_TEST_SUITE_P(Mistakes, TimestampTest,
                         ::testing::Values(Example{"", "no time"}, Example{"yesterday", "no time"},
                                           Example{"2026-12-23", "no time"},
                                           Example{"15:27:53", "no time"},
                                           Example{"2026-02-29T00:00:00Z", "no time"},
                                           Example{"2026-12-23T24:00:00Z", "no time"},
                                           Example{"2026-12-23T15:27:53.Z", "no time"},
                                           Example{"2026-12-23T15:27:53Z and more", "no time"},
                                           Example{"2026-12-23T15:27:53 CET", "no time"},
                                           Example{"0001-01-01T00:00:00Z", "no time"}));

TEST(Timestamp, WithoutAZoneItIsLocalTime)
{
    // A time zone that's two hours ahead. The sign is the other way around here.
#ifdef _WIN32
    _putenv_s("TZ", "XYZ-2");
    _tzset();
#else
    setenv("TZ", "XYZ-2", 1);
    tzset();
#endif

    EXPECT_EQ(parse_to_string("2026-12-23 15:27:53.551"), "2026-12-23T13:27:53.551000Z");
}

TEST(Timestamp, UnixTimeCanHaveAnyUnit)
{
    constexpr auto kExpected = "2026-12-23T15:27:53.500000Z";

    for (const double number : {1798039673.5, 1798039673500.0, 1798039673500000.0}) {
        ASSERT_TRUE(parse_unix_time(number)) << number;
        EXPECT_EQ(to_string(*parse_unix_time(number)), kExpected);
    }
    EXPECT_FALSE(parse_unix_time(12.5));
    EXPECT_FALSE(parse_unix_time(-1));
    EXPECT_FALSE(parse_unix_time(1e300));
}

} // namespace logwatcher
