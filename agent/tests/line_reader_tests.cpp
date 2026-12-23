#include "logwatcher/line_reader.hpp"

#include "temporary_directory.hpp"

#include <gtest/gtest.h>

#include <vector>

namespace logwatcher {

namespace {

using testing::append;
using testing::TemporaryDirectory;

class LineReaderTest : public ::testing::Test {
protected:
    LineReaderTest() { write(""); }

    void write(std::string_view text) { append(directory_ / "app.log", text); }

    LogFile open() const { return LogFile::open(directory_ / "app.log").value(); }

private:
    TemporaryDirectory directory_;
};

std::vector<std::string> read_all(LineReader& reader, const LogFile& file)
{
    std::vector<std::string> lines;
    while (auto line = reader.next(file)) {
        lines.push_back(std::move(line->text));
    }
    return lines;
}

using Lines = std::vector<std::string>;

} // namespace

TEST_F(LineReaderTest, ReadsLinesWithEitherLineEnding)
{
    write("one\ntwo\r\n\nfour\n");
    LineReader reader;

    EXPECT_EQ(read_all(reader, open()), (Lines{"one", "two", "", "four"}));
}

TEST_F(LineReaderTest, HalfWrittenLineWaitsUntilItIsComplete)
{
    const auto file = open();
    LineReader reader;

    write("one\ntw");
    EXPECT_EQ(read_all(reader, file), Lines{"one"});
    EXPECT_EQ(reader.offset(), 4);

    write("o");
    EXPECT_EQ(read_all(reader, file), Lines{});

    write("\nthree\n");
    EXPECT_EQ(read_all(reader, file), (Lines{"two", "three"}));
    EXPECT_EQ(reader.offset(), 14);
}

TEST_F(LineReaderTest, ContinuesWhereAnotherReaderStopped)
{
    write("one\r\ntwo\nthree\n");
    const auto file = open();
    LineReader first;
    const auto line = first.next(file);
    ASSERT_TRUE(line);

    LineReader second(line->end);

    EXPECT_EQ(read_all(second, file), (Lines{"two", "three"}));
}

TEST_F(LineReaderTest, FinishReturnsALastLineWithoutLineEnding)
{
    write("one\ntwo");
    LineReader reader;
    EXPECT_EQ(read_all(reader, open()), Lines{"one"});

    const auto line = reader.finish();

    ASSERT_TRUE(line);
    EXPECT_EQ(line->text, "two");
    EXPECT_EQ(line->end, 7);
    EXPECT_FALSE(reader.finish());
}

TEST_F(LineReaderTest, ReadsLinesAcrossReads)
{
    // The file is read in pieces, and these lines don't line up with them
    Lines expected;
    std::string text;
    for (int i = 0; i < 50'000; ++i) {
        expected.push_back("Line " + std::to_string(i));
        text += expected.back() + "\n";
    }
    write(text);
    LineReader reader;

    EXPECT_EQ(read_all(reader, open()), expected);
}

TEST_F(LineReaderTest, CutsLinesThatAreTooLong)
{
    constexpr std::size_t kLength = 1'000'000;
    write(std::string(kLength, 'a') + "\nnext\n");
    const auto file = open();
    LineReader reader;

    const auto line = reader.next(file);

    ASSERT_TRUE(line);
    EXPECT_EQ(line->text, std::string(LineReader::kMaxLineLength, 'a'));
    EXPECT_EQ(line->length, kLength);
    EXPECT_EQ(read_all(reader, file), Lines{"next"});
}

TEST_F(LineReaderTest, ReplacesWhatIsNotText)
{
    write("caf\xE9 café\n");
    LineReader reader;

    EXPECT_EQ(read_all(reader, open()), Lines{"caf\uFFFD café"});
}

TEST_F(LineReaderTest, SkipsTheGapAfterAFileWasEmptied)
{
    write(std::string(300'000, '\0') + "after\n");
    LineReader reader;

    const auto line = reader.next(open());

    ASSERT_TRUE(line);
    EXPECT_EQ(line->text, "after");
    EXPECT_EQ(line->length, 5);
    EXPECT_EQ(line->end, 300'006);
}

TEST_F(LineReaderTest, SkipsTheMarkerAtTheStartOfAFile)
{
    write("\uFEFFone\n\uFEFFtwo\n");
    LineReader reader;

    EXPECT_EQ(read_all(reader, open()), (Lines{"one", "\uFEFFtwo"}));
}

} // namespace logwatcher
