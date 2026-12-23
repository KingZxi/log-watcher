#include "logwatcher/utf8.hpp"

#include <gtest/gtest.h>

namespace logwatcher {

TEST(ToValidUtf8, KeepsGoodText)
{
    EXPECT_EQ(to_valid_utf8(""), "");
    EXPECT_EQ(to_valid_utf8("plain text"), "plain text");
    EXPECT_EQ(to_valid_utf8("1 byte, é is 2, € is 3 and 😀 is 4"),
              "1 byte, é is 2, € is 3 and 😀 is 4");
}

TEST(ToValidUtf8, ReplacesOnlyTheBrokenPart)
{
    // From an app that writes Latin-1
    EXPECT_EQ(to_valid_utf8("caf\xE9 au lait"), "caf\uFFFD au lait");
    // The first bytes of € and 😀, followed by something else
    EXPECT_EQ(to_valid_utf8("\xE2\x82é"), "\uFFFDé");
    EXPECT_EQ(to_valid_utf8("smile \xF0\x9F\x98"), "smile \uFFFD");
    EXPECT_EQ(to_valid_utf8("\x80 text"), "\uFFFD text");
}

TEST(ToValidUtf8, ReplacesCharactersThatAreNotAllowed)
{
    // A slash that is written with two bytes, half of a UTF-16 pair and a number past U+10FFFF
    EXPECT_EQ(to_valid_utf8("\xC0\xAF"), "\uFFFD\uFFFD");
    EXPECT_EQ(to_valid_utf8("\xED\xA0\x80"), "\uFFFD\uFFFD\uFFFD");
    EXPECT_EQ(to_valid_utf8("\xF4\x90\x80\x80"), "\uFFFD\uFFFD\uFFFD\uFFFD");
}

TEST(Utf8, PathsCanHaveAnyCharacter)
{
    const std::filesystem::path path(u8"café/日志.log");

    EXPECT_EQ(to_utf8(path), "café/日志.log");
    EXPECT_EQ(to_path("café/日志.log"), path);
}

} // namespace logwatcher
