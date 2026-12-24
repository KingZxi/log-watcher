#include "logwatcher/log_follower.hpp"

#include "temporary_directory.hpp"

#include <gtest/gtest.h>

#include <algorithm>

namespace logwatcher {

namespace {

namespace fs = std::filesystem;
using testing::append;
using testing::TemporaryDirectory;
using namespace std::chrono_literals;
using Lines = std::vector<std::string>;

class LogFollowerTest : public ::testing::Test {
protected:
    LogFollower follow(const std::string& name, std::vector<Checkpoint> checkpoints = {}) const
    {
        return LogFollower(directory_ / name, std::move(checkpoints));
    }

    // Scans, and then reads and confirms everything there is
    Lines read(LogFollower& follower, std::chrono::seconds time_passed = 1s)
    {
        now_ += time_passed;
        follower.scan(now_);

        Lines lines;
        while (const auto chunk = follower.next()) {
            for (const auto& line : chunk->lines) {
                lines.push_back(line.text);
            }
            follower.confirm(*chunk);
        }
        return lines;
    }

    TemporaryDirectory directory_;
    LogFollower::TimePoint now_{};
};

} // namespace

TEST_F(LogFollowerTest, ReadsWhatIsThereAndThenWhatIsAdded)
{
    append(directory_ / "app.log", "one\ntwo\n");
    auto follower = follow("app.log");
    EXPECT_EQ(read(follower), (Lines{"one", "two"}));
    EXPECT_EQ(read(follower), Lines{});

    append(directory_ / "app.log", "three\n");

    EXPECT_EQ(read(follower), Lines{"three"});
}

TEST_F(LogFollowerTest, WaitsForAFileThatDoesNotExistYet)
{
    auto follower = follow("app.log");
    EXPECT_EQ(read(follower), Lines{});

    append(directory_ / "app.log", "one\n");

    EXPECT_EQ(read(follower), Lines{"one"});
}

TEST_F(LogFollowerTest, RenamingTheLogLosesAndRepeatsNothing)
{
    append(directory_ / "app.log", "one\n");
    auto follower = follow("app.log");
    EXPECT_EQ(read(follower), Lines{"one"});

    // The app writes a line that isn't read yet, starts a new file, and then writes to both
    append(directory_ / "app.log", "two\n");
    fs::rename(directory_ / "app.log", directory_ / "app.log.1");
    append(directory_ / "app.log", "four\n");
    append(directory_ / "app.log.1", "three\n");
    EXPECT_EQ(read(follower), (Lines{"two", "three", "four"}));

    append(directory_ / "app.log.1", "late\n");
    EXPECT_EQ(read(follower, 5s), Lines{"late"});
}

TEST_F(LogFollowerTest, LogThatIsGoneIsClosedOnceNothingWritesToIt)
{
    append(directory_ / "app.log", "one\nunfinished");
    auto follower = follow("app.log");
    EXPECT_EQ(read(follower), Lines{"one"});

    fs::remove(directory_ / "app.log");
    EXPECT_EQ(read(follower, LogFollower::kGracePeriod - 1s), Lines{});
    EXPECT_EQ(follower.checkpoints().size(), 1);

    // The last line will never get its line ending now
    EXPECT_EQ(read(follower), Lines{"unfinished"});
    EXPECT_EQ(read(follower), Lines{});
    EXPECT_TRUE(follower.checkpoints().empty());
}

TEST_F(LogFollowerTest, EmptiedLogIsReadFromTheStart)
{
    append(directory_ / "app.log", "one\ntwo\n");
    auto follower = follow("app.log");
    EXPECT_EQ(read(follower), (Lines{"one", "two"}));

    fs::resize_file(directory_ / "app.log", 0);
    append(directory_ / "app.log", "three\n");
    EXPECT_EQ(read(follower), Lines{"three"});

    // Now it's already longer than it was by the time of the next scan
    fs::resize_file(directory_ / "app.log", 0);
    append(directory_ / "app.log", "four\nfive\nsix\n");
    EXPECT_EQ(read(follower), (Lines{"four", "five", "six"}));
}

TEST_F(LogFollowerTest, StarMatchesEveryFileOfAnAppThatStartsANewOneEachDay)
{
    append(directory_ / "app-0102.log", "second\n");
    append(directory_ / "app-0101.log", "first\n");
    append(directory_ / "other.log", "other\n");
    append(directory_ / "app-0101.log.gz", "zipped\n");
    auto follower = follow("app-*.log");
    EXPECT_EQ(read(follower), (Lines{"first", "second"}));

    append(directory_ / "app-0103.log", "third\n");

    EXPECT_EQ(read(follower), Lines{"third"});
}

TEST_F(LogFollowerTest, ContinuesAfterARestart)
{
    append(directory_ / "app.log", "one\n");
    auto before = follow("app.log");
    EXPECT_EQ(read(before), Lines{"one"});
    append(directory_ / "app.log", "two\n");

    auto after = follow("app.log", before.checkpoints());

    EXPECT_EQ(read(after), Lines{"two"});
}

TEST_F(LogFollowerTest, FinishesALogThatWasRenamedDuringARestart)
{
    append(directory_ / "app.log", "one\n");
    auto before = follow("app.log");
    EXPECT_EQ(read(before), Lines{"one"});
    append(directory_ / "app.log", "two\n");
    fs::rename(directory_ / "app.log", directory_ / "app.log.1");
    append(directory_ / "app.log", "three\n");

    auto after = follow("app.log", before.checkpoints());

    EXPECT_EQ(read(after), (Lines{"two", "three"}));
}

TEST_F(LogFollowerTest, ReadsTheOldestLogFirstAfterARestart)
{
    // The directory can have the files in any order, so try both ways around
    auto follower = follow("app-*.log");
    for (const auto* name : {"app-1.log", "app-2.log"}) {
        append(directory_ / name, std::string("start of ") + name + "\n");
        read(follower);
    }
    auto checkpoints = follower.checkpoints();
    append(directory_ / "app-1.log", "one\n");
    append(directory_ / "app-2.log", "two\n");

    auto same_order = follow("app-*.log", checkpoints);
    EXPECT_EQ(read(same_order), (Lines{"one", "two"}));

    std::ranges::reverse(checkpoints);
    auto other_order = follow("app-*.log", checkpoints);
    EXPECT_EQ(read(other_order), (Lines{"two", "one"}));
}

TEST_F(LogFollowerTest, NewLogWithTheIdOfAnOldOneIsReadFromTheStart)
{
    append(directory_ / "app.log", "old one\nold two\n");
    auto before = follow("app.log");
    EXPECT_EQ(read(before), (Lines{"old one", "old two"}));
    auto checkpoints = before.checkpoints();

    // Systems do this when they feel like it, so change the id by hand
    append(directory_ / "new.log", "new one\nnew two\nnew three\n");
    checkpoints.at(0).file_id = LogFile::open(directory_ / "new.log")->id();
    auto after = follow("new.log", checkpoints);

    EXPECT_EQ(read(after), (Lines{"new one", "new two", "new three"}));
}

TEST_F(LogFollowerTest, LinesThatWereNotConfirmedComeAgainAfterARestart)
{
    append(directory_ / "app.log", "one\ntwo\n");
    auto before = follow("app.log");
    before.scan(now_);
    const auto sent = before.next();
    ASSERT_TRUE(sent);

    auto after = follow("app.log", before.checkpoints());

    EXPECT_EQ(read(after), (Lines{"one", "two"}));
}

TEST_F(LogFollowerTest, ReadsAChunkAgain)
{
    append(directory_ / "app.log", "one\ntwo\n");
    auto before = follow("app.log");
    before.scan(now_);
    const auto sent = before.next();
    ASSERT_TRUE(sent);
    append(directory_ / "app.log", "three\n");

    auto after = follow("app.log", before.checkpoints());
    after.scan(now_);
    const auto again = after.read_again(sent->begin, sent->end);

    ASSERT_TRUE(again);
    EXPECT_EQ(again->lines.size(), 2);
    EXPECT_EQ(again->lines.at(1).text, "two");
    after.confirm(*again);
    EXPECT_EQ(read(after), Lines{"three"});

    fs::resize_file(directory_ / "app.log", 0);
    append(directory_ / "app.log", "four\nfive\nsix\n");
    EXPECT_FALSE(after.read_again(sent->begin, sent->end));
}

TEST_F(LogFollowerTest, EmptyingTheLogWhileAChunkIsOnItsWaySkipsNothing)
{
    append(directory_ / "app.log", "one\ntwo\n");
    auto follower = follow("app.log");
    follower.scan(now_);
    const auto sent = follower.next();
    ASSERT_TRUE(sent);

    fs::resize_file(directory_ / "app.log", 0);
    append(directory_ / "app.log", "three\nfour\nfive\n");
    follower.scan(now_);
    follower.confirm(*sent);

    EXPECT_EQ(read(follower), (Lines{"three", "four", "five"}));
}

TEST_F(LogFollowerTest, SplitsALotOfLinesIntoChunks)
{
    std::string text;
    for (int i = 0; i < 1'200; ++i) {
        text += "Line " + std::to_string(i) + "\n";
    }
    append(directory_ / "app.log", text);
    append(directory_ / "large.log", std::string(100'000, 'a') + "\n" + std::string(100'000, 'b') +
                                         "\n" + std::string(100'000, 'c') + "\nlast\n");

    std::vector<std::size_t> sizes;
    for (const auto* name : {"app.log", "large.log"}) {
        auto follower = follow(name);
        follower.scan(now_);
        while (const auto chunk = follower.next()) {
            sizes.push_back(chunk->lines.size());
        }
    }

    EXPECT_EQ(sizes, (std::vector<std::size_t>{500, 500, 200, 3, 1}));
}

TEST_F(LogFollowerTest, KeepsItsPlaceIfTheDirectoryIsMissingAfterARestart)
{
    std::vector<Checkpoint> checkpoints;
    fs::create_directory(directory_ / "logs");
    append(directory_ / "logs" / "app.log", "one\n");
    {
        auto before = follow("logs/app.log");
        EXPECT_EQ(read(before), Lines{"one"});
        checkpoints = before.checkpoints();
    }

    // Like a drive that isn't there yet
    fs::rename(directory_ / "logs", directory_ / "away");
    auto after = follow("logs/app.log", checkpoints);
    EXPECT_EQ(read(after), Lines{});
    EXPECT_EQ(after.checkpoints(), checkpoints);

    fs::rename(directory_ / "away", directory_ / "logs");
    append(directory_ / "logs" / "app.log", "two\n");
    EXPECT_EQ(read(after), Lines{"two"});
}

// Windows doesn't let anyone rename a directory while a file in it is open
#ifndef _WIN32
TEST_F(LogFollowerTest, KeepsItsPlaceWhenTheDirectoryIsAwayForAWhile)
{
    fs::create_directory(directory_ / "logs");
    append(directory_ / "logs" / "app.log", "one\n");
    auto follower = follow("logs/app.log");
    EXPECT_EQ(read(follower), Lines{"one"});

    fs::rename(directory_ / "logs", directory_ / "away");
    EXPECT_EQ(read(follower, 60s), Lines{});
    fs::rename(directory_ / "away", directory_ / "logs");
    append(directory_ / "logs" / "app.log", "two\n");

    EXPECT_EQ(read(follower), Lines{"two"});
}
#endif

} // namespace logwatcher
