#include "logwatcher/state_file.hpp"

#include "temporary_directory.hpp"

#include <gtest/gtest.h>

#include <limits>

namespace logwatcher {

namespace {

using testing::append;
using testing::TemporaryDirectory;

} // namespace

TEST(StateFile, IsEmptyTheFirstTime)
{
    const TemporaryDirectory directory;

    const auto state = StateFile(directory / "shop.json").load();

    EXPECT_TRUE(state.checkpoints.empty());
    EXPECT_FALSE(state.unconfirmed);
}

TEST(StateFile, LoadsWhatWasSavedLast)
{
    const TemporaryDirectory directory;
    const StateFile file(directory / "shop.json");
    file.save({.checkpoints = {{.file_id = "1:2", .offset = 3, .fingerprint = 4}},
               .unconfirmed = std::nullopt});
    constexpr auto kLargest = std::numeric_limits<std::uint64_t>::max();

    file.save({.checkpoints = {{.file_id = "1:2", .offset = 10, .fingerprint = kLargest},
                               {.file_id = "1:3", .offset = 0, .fingerprint = 5}},
               .unconfirmed = Batch{.id = "a-b-c",
                                    .begin = 10,
                                    .end = {.file_id = "1:2", .offset = 20, .fingerprint = 6}}});
    const auto state = file.load();

    ASSERT_EQ(state.checkpoints.size(), 2);
    EXPECT_EQ(state.checkpoints[0].file_id, "1:2");
    EXPECT_EQ(state.checkpoints[0].offset, 10);
    EXPECT_EQ(state.checkpoints[0].fingerprint, kLargest);
    EXPECT_EQ(state.checkpoints[1].file_id, "1:3");
    ASSERT_TRUE(state.unconfirmed);
    EXPECT_EQ(state.unconfirmed->id, "a-b-c");
    EXPECT_EQ(state.unconfirmed->begin, 10);
    EXPECT_EQ(state.unconfirmed->end.file_id, "1:2");
    EXPECT_EQ(state.unconfirmed->end.offset, 20);
    EXPECT_EQ(state.unconfirmed->end.fingerprint, 6);
}

TEST(StateFile, DamagedFileIsAnErrorAndNotAFreshStart)
{
    const TemporaryDirectory directory;
    append(directory / "damaged.json", "{ \"checkpoints\": [");
    append(directory / "other.json", "{ \"name\": \"something else\" }");

    EXPECT_THROW(StateFile(directory / "damaged.json").load(), std::runtime_error);
    EXPECT_THROW(StateFile(directory / "other.json").load(), std::runtime_error);
}

TEST(StateFile, SavingInAMissingDirectoryIsAnError)
{
    const TemporaryDirectory directory;

    EXPECT_THROW(StateFile(directory / "missing" / "shop.json").save({}), std::system_error);
}

} // namespace logwatcher
