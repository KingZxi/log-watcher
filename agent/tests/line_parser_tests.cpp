#include "logwatcher/line_parser.hpp"

#include <gtest/gtest.h>

namespace logwatcher {

namespace {

using nlohmann::json;

Line make_line(std::string text)
{
    const auto length = text.size();
    return {.text = std::move(text), .end = length, .length = length};
}

Entry parse(std::string text)
{
    return LineParser().parse(make_line(std::move(text))).value();
}

std::string get_time(const Entry& entry)
{
    return entry.time ? to_string(*entry.time) : "no time";
}

} // namespace

TEST(LineParser, ReadsJson)
{
    const auto entry =
        parse(R"({"time":"2026-12-23T15:27:53Z","level":"warn","msg":"Disk is full",)"
              R"("disk":"/dev/sda1","used":0.99,"tags":["a","b"]})");

    EXPECT_EQ(get_time(entry), "2026-12-23T15:27:53.000000Z");
    EXPECT_EQ(entry.level, "warn");
    EXPECT_EQ(entry.message, "Disk is full");
    EXPECT_EQ(entry.attributes,
              json::parse(R"({"disk":"/dev/sda1","used":0.99,"tags":["a","b"]})"));
}

TEST(LineParser, ReadsTheConsoleLogOfDotNet)
{
    const auto entry =
        parse(R"({"Timestamp":"2026-12-23 15:27:53Z ","EventId":14,"LogLevel":"Information",)"
              R"("Category":"Microsoft.Hosting.Lifetime","Message":"Application started."})");

    EXPECT_EQ(get_time(entry), "2026-12-23T15:27:53.000000Z");
    EXPECT_EQ(entry.level, "Information");
    EXPECT_EQ(entry.message, "Application started.");
    EXPECT_EQ(entry.attributes,
              json::parse(R"({"EventId":14,"Category":"Microsoft.Hosting.Lifetime"})"));
}

TEST(LineParser, ReadsSerilogAndFillsInTheMessage)
{
    const auto entry = parse(
        R"({"@t":"2026-12-23T15:27:53.5517046Z","@l":"Error","@x":"System.TimeoutException",)"
        R"("@mt":"Order {OrderId,5} of {Customer} for {Price:0.00} failed {{again}} {@Items} {Shop}",)"
        R"("OrderId":7,"Customer":"Ada","Price":9.5,"Items":[1,2]})");

    EXPECT_EQ(get_time(entry), "2026-12-23T15:27:53.551704Z");
    EXPECT_EQ(entry.level, "Error");
    EXPECT_EQ(entry.message, "Order 7 of Ada for 9.5 failed {again} [1,2] {Shop}");
    EXPECT_EQ(entry.attributes,
              json::parse(R"({"exception":"System.TimeoutException","OrderId":7,"Customer":"Ada",)"
                          R"("Price":9.5,"Items":[1,2]})"));
}

TEST(LineParser, SerilogLeavesOutTheLevelOfNormalLines)
{
    EXPECT_EQ(parse(R"({"@t":"2026-12-23T15:27:53Z","@mt":"Hello"})").level, "Information");
    EXPECT_EQ(parse(R"({"message":"Hello"})").level, "");
}

TEST(LineParser, ReadsTheNumbersThatPinoWrites)
{
    const auto entry = parse(R"({"level":30,"time":1798039673500,"msg":"Listening"})");

    EXPECT_EQ(get_time(entry), "2026-12-23T15:27:53.500000Z");
    EXPECT_EQ(entry.level, "30");
    EXPECT_EQ(entry.message, "Listening");
}

TEST(LineParser, KeepsFieldsThatOnlyLookLikeTheRightOnes)
{
    const auto entry = parse(R"({"message":"Next level","level":3,"time":12.5})");

    EXPECT_EQ(get_time(entry), "no time");
    EXPECT_EQ(entry.level, "");
    EXPECT_EQ(entry.attributes, json::parse(R"({"level":3,"time":12.5})"));
}

TEST(LineParser, JsonWithoutAMessageIsShownAsItIs)
{
    const std::string text = R"({"level":"info","user":"Ada","message":{"id":7}})";

    const auto entry = parse(text);

    EXPECT_EQ(entry.level, "info");
    EXPECT_EQ(entry.message, text);
    EXPECT_TRUE(entry.attributes.empty());
}

TEST(LineParser, AnythingElseIsText)
{
    const std::string nested =
        R"({"message":"deep","a":)" + std::string(100, '[') + std::string(100, ']') + "}";

    for (const auto& text : {std::string("Hello"), std::string("{ not json"), std::string("[1]"),
                             std::string(R"({"message":"cut o)"), std::string("{}{}"), nested}) {
        const auto entry = parse(text);

        EXPECT_EQ(entry.message, text);
        EXPECT_EQ(entry.level, "");
        EXPECT_TRUE(entry.attributes.empty());
    }
}

TEST(LineParser, ReadsTextWithAPattern)
{
    LineParser parser(
        Pattern(R"(^(?<time>\S+ \S+ \S+) \[(?<level>\w+)\] \((?<thread>\d+)\) (?<message>.*))"));

    const auto entry =
        parser.parse(make_line("2026-12-23 15:27:53.551 +00:00 [WRN] (12) Disk is full")).value();

    EXPECT_EQ(get_time(entry), "2026-12-23T15:27:53.551000Z");
    EXPECT_EQ(entry.level, "WRN");
    EXPECT_EQ(entry.message, "Disk is full");
    EXPECT_EQ(entry.attributes, json::parse(R"({"thread":"12"})"));
}

TEST(LineParser, LinesThatDoNotMatchBelongToTheOneAbove)
{
    LineParser parser(Pattern(R"(^(?<time>\S+Z) (?<level>\w+) (?<message>.*))"));
    parser.parse(make_line("2026-12-23T15:27:53Z ERROR It broke"));

    const auto entry = parser.parse(make_line("   at Shop.Pay()")).value();

    EXPECT_EQ(get_time(entry), "2026-12-23T15:27:53.000000Z");
    EXPECT_EQ(entry.level, "ERROR");
    EXPECT_EQ(entry.message, "   at Shop.Pay()");
}

TEST(LineParser, KeepsATimeThatItCannotRead)
{
    LineParser parser(Pattern(R"(^(?<time>\S+) (?<message>.*))"));

    const auto entry = parser.parse(make_line("15:27:53 Hello")).value();

    EXPECT_EQ(get_time(entry), "no time");
    EXPECT_EQ(entry.message, "Hello");
    EXPECT_EQ(entry.attributes, json::parse(R"({"time":"15:27:53"})"));
}

TEST(LineParser, SkipsBlankLines)
{
    EXPECT_FALSE(LineParser().parse(make_line("")));
    EXPECT_FALSE(LineParser().parse(make_line(" \t ")));
}

TEST(LineParser, SaysHowLongALineWasThatWasCut)
{
    const auto entry =
        LineParser().parse({.text = "The start", .end = 5'000'000, .length = 5'000'000}).value();

    EXPECT_EQ(entry.attributes, json::parse(R"({"original_length":5000000})"));
}

} // namespace logwatcher
