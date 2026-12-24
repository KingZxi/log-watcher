#include "logwatcher/pattern.hpp"

#include <gtest/gtest.h>

#include <stdexcept>

namespace logwatcher {

TEST(Pattern, ReturnsItsNamedGroups)
{
    const Pattern pattern(R"((\d+) (?<second>\w+)(?: (?<third>\w+))? (?<last>.*))");

    const auto groups = pattern.match("1 two four five");

    ASSERT_TRUE(groups);
    ASSERT_EQ(groups->size(), 3);
    EXPECT_EQ(groups->at(0).name, "last");
    EXPECT_EQ(groups->at(0).text, "five");
    EXPECT_EQ(groups->at(1).name, "second");
    EXPECT_EQ(groups->at(1).text, "two");
    EXPECT_EQ(groups->at(2).name, "third");
    EXPECT_EQ(groups->at(2).text, "four");
}

TEST(Pattern, LeavesOutGroupsThatAreNotInTheMatch)
{
    const Pattern pattern(R"(one(?: (?<two>two))?)");

    const auto groups = pattern.match("one");

    ASSERT_TRUE(groups);
    EXPECT_TRUE(groups->empty());
    EXPECT_FALSE(pattern.match("two"));
}

TEST(Pattern, CountsCharactersAndNotBytes)
{
    const Pattern pattern("^(?<drink>....)$");

    ASSERT_TRUE(pattern.match("café"));
    EXPECT_EQ(pattern.match("café")->at(0).text, "café");
}

TEST(Pattern, ReplacesEveryMatch)
{
    const Pattern pattern(R"((\w)=\d)");

    EXPECT_EQ(pattern.replace("a=1 b=2 c", "$1=a number"), "a=a number b=a number c");
    EXPECT_EQ(pattern.replace("", "x"), "");
}

TEST(Pattern, ReplacingCanMakeTheTextMuchLonger)
{
    EXPECT_EQ(Pattern("a").replace(std::string(1000, 'a'), "bcd")->size(), 3000);
}

TEST(Pattern, MistakeSaysWhatIsWrongAndWhere)
{
    try {
        const Pattern pattern("(?<time>.*");
        FAIL() << "this pattern shouldn't work";
    } catch (const std::invalid_argument& error) {
        EXPECT_STREQ(error.what(), "missing closing parenthesis at character 11");
    }
}

TEST(Pattern, GivesUpWhenItTakesTooLong)
{
    // Each extra letter doubles the number of ways to try this one
    const Pattern pattern("^(a+)+$");

    EXPECT_TRUE(pattern.match(std::string(100, 'a')));
    EXPECT_FALSE(pattern.match(std::string(100, 'a') + "b"));
    EXPECT_FALSE(pattern.replace(std::string(100, 'a') + "b", ""));
}

} // namespace logwatcher
