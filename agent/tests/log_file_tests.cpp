#include "logwatcher/log_file.hpp"

#include "temporary_directory.hpp"

#include <gtest/gtest.h>

#include <array>

namespace logwatcher {

namespace {

using testing::append;
using testing::TemporaryDirectory;

std::string read_all(const LogFile& file)
{
    std::string text(static_cast<std::size_t>(file.size()), '\0');
    text.resize(file.read(0, text));
    return text;
}

} // namespace

TEST(LogFile, MissingFileIsNotAnError)
{
    const TemporaryDirectory directory;

    EXPECT_FALSE(LogFile::open(directory / "app.log"));
    EXPECT_FALSE(LogFile::open(directory / "missing" / "app.log"));
}

TEST(LogFile, ReadsFromAnyPlaceUntilTheEnd)
{
    const TemporaryDirectory directory;
    append(directory / "app.log", "one\ntwo\n");
    const auto file = LogFile::open(directory / "app.log");
    ASSERT_TRUE(file);

    std::array<char, 6> buffer{};
    EXPECT_EQ(file->read(0, buffer), 6);
    EXPECT_EQ(std::string_view(buffer.data(), 6), "one\ntw");
    EXPECT_EQ(file->read(4, buffer), 4);
    EXPECT_EQ(std::string_view(buffer.data(), 4), "two\n");
    EXPECT_EQ(file->read(8, buffer), 0);
    EXPECT_EQ(file->read(100, buffer), 0);
}

TEST(LogFile, SeesWhatIsWrittenAfterItWasOpened)
{
    const TemporaryDirectory directory;
    append(directory / "app.log", "one\n");
    const auto file = LogFile::open(directory / "app.log");
    ASSERT_TRUE(file);

    append(directory / "app.log", "two\n");

    EXPECT_EQ(file->size(), 8);
    EXPECT_EQ(read_all(*file), "one\ntwo\n");
}

TEST(LogFile, AppCanRenameTheFileWhileItIsOpen)
{
    const TemporaryDirectory directory;
    append(directory / "app.log", "old\n");
    const auto file = LogFile::open(directory / "app.log");
    ASSERT_TRUE(file);

    std::filesystem::rename(directory / "app.log", directory / "app.log.1");
    append(directory / "app.log", "new\n");
    append(directory / "app.log.1", "late\n");

    EXPECT_EQ(read_all(*file), "old\nlate\n");
    EXPECT_EQ(LogFile::open(directory / "app.log.1")->id(), file->id());
    EXPECT_NE(LogFile::open(directory / "app.log")->id(), file->id());
}

TEST(LogFile, AppCanDeleteTheFileWhileItIsOpen)
{
    const TemporaryDirectory directory;
    append(directory / "app.log", "old\n");
    const auto file = LogFile::open(directory / "app.log");
    ASSERT_TRUE(file);

    EXPECT_TRUE(std::filesystem::remove(directory / "app.log"));
    append(directory / "app.log", "new\n");

    EXPECT_EQ(read_all(*file), "old\n");
    EXPECT_EQ(read_all(*LogFile::open(directory / "app.log")), "new\n");
}

} // namespace logwatcher
