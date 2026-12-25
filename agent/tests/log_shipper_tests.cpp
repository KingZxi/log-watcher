#include "logwatcher/log_shipper.hpp"

#include "fake_api.hpp"
#include "temporary_directory.hpp"

#include <gtest/gtest.h>

#include <algorithm>
#include <atomic>
#include <future>
#include <set>
#include <thread>

namespace logwatcher {

namespace {

namespace fs = std::filesystem;
using nlohmann::json;
using testing::append;
using testing::FakeApi;
using testing::TemporaryDirectory;
using namespace std::chrono_literals;
using Lines = std::vector<std::string>;

class LogShipperTest : public ::testing::Test {
protected:
    // An agent that runs until it's destroyed
    class Agent {
    public:
        Agent(const LogShipperTest& test, const std::string& url)
            : shipper_({.path = test.directory_ / "app.log", .key = "lw_key", .pattern = {}},
                       {.url = url,
                        .host = "laptop",
                        .state_directory = test.directory_ / "state",
                        .logs = {},
                        .redact = {}},
                       test.redactor_, {.poll = 5ms, .first_retry = 5ms, .longest_retry = 20ms}),
              thread_([this](const std::stop_token& stop) { shipper_.run(stop); })
        {
        }

    private:
        LogShipper shipper_;
        std::jthread thread_;
    };

    LogShipperTest() { fs::create_directory(directory_ / "state"); }

    void write(std::string_view text) const { append(directory_ / "app.log", text); }

    // Like the real API, this only counts a batch once if it's sent again
    static Lines get_lines(const FakeApi& api)
    {
        Lines lines;
        std::set<std::string> ids;
        for (const auto& batch : api.batches()) {
            if (!ids.insert(batch.at("batchId")).second) {
                continue;
            }
            for (const auto& line : batch.at("lines")) {
                lines.push_back(line.at("message"));
            }
        }
        return lines;
    }

    static bool wait_until(const std::function<bool()>& is_true)
    {
        // Doesn't ask again once it's true, because the agent keeps changing its files
        for (int i = 0; i < 2'000; ++i) {
            if (is_true()) {
                return true;
            }
            std::this_thread::sleep_for(5ms);
        }
        return false;
    }

    static bool wait_for_lines(const FakeApi& api, std::size_t count)
    {
        return wait_until([&] { return get_lines(api).size() >= count; });
    }

    // Waits until the agent has found the current log, which is when it's in the state file
    bool wait_until_found() const
    {
        const auto id = LogFile::open(directory_ / "app.log")->id();
        return wait_until([&] {
            for (const auto& entry : fs::directory_iterator(directory_ / "state")) {
                try {
                    const auto state = StateFile(entry.path()).load();
                    if (std::ranges::find(state.checkpoints, id, &Checkpoint::file_id) !=
                        state.checkpoints.end()) {
                        return true;
                    }
                } catch (const std::runtime_error&) {
                    // The agent is writing it at this moment
                }
            }
            return false;
        });
    }

    TemporaryDirectory directory_;
    Redactor redactor_;
};

} // namespace

TEST_F(LogShipperTest, SendsWhatTheLinesSay)
{
    const FakeApi api;
    write(R"({"time":"2026-12-23T15:27:53Z","level":"warn","msg":"Hi ada@example.com","id":7})"
          "\n\nplain text\n");

    const Agent agent(*this, api.url());

    ASSERT_TRUE(wait_for_lines(api, 2));
    const auto batch = api.batches().at(0);
    EXPECT_EQ(batch.at("host"), "laptop");
    EXPECT_EQ(batch.at("batchId").get<std::string>().size(), 36);
    EXPECT_EQ(batch.at("lines"), json::parse(R"([
        { "timestamp": "2026-12-23T15:27:53.000000Z", "level": "warn", "message": "Hi [email]",
          "attributes": { "id": 7 } },
        { "message": "plain text" }
    ])"));
}

TEST_F(LogShipperTest, SendsTheSameBatchUntilItIsSaved)
{
    std::atomic<int> requests = 0;
    const FakeApi api([&](const auto& batch, auto& response) {
        if (++requests < 4) {
            FakeApi::refuse(503, "The logs couldn't be saved.", response);
        } else {
            FakeApi::save(batch, response);
        }
    });
    write("one\n");

    const Agent agent(*this, api.url());
    ASSERT_TRUE(wait_until([&] { return requests == 4; }));
    write("two\n");
    ASSERT_TRUE(wait_for_lines(api, 2));

    const auto batches = api.batches();
    ASSERT_EQ(batches.size(), 5);
    EXPECT_EQ(batches.at(1), batches.at(0));
    EXPECT_EQ(batches.at(3), batches.at(0));
    EXPECT_EQ(get_lines(api), (Lines{"one", "two"}));
}

TEST_F(LogShipperTest, CatchesUpOnceTheApiIsBack)
{
    auto api = std::make_unique<FakeApi>();
    const auto port = api->port();
    const Agent agent(*this, api->url());
    write("one\n");
    ASSERT_TRUE(wait_for_lines(*api, 1));

    // While the API is away, the app keeps writing and starts a new log twice
    api.reset();
    write("two\n");
    fs::rename(directory_ / "app.log", directory_ / "app.log.1");
    write("three\n");
    ASSERT_TRUE(wait_until_found());
    fs::rename(directory_ / "app.log.1", directory_ / "app.log.2");
    fs::rename(directory_ / "app.log", directory_ / "app.log.1");
    write("four\n");
    api = std::make_unique<FakeApi>(FakeApi::save, port);

    ASSERT_TRUE(wait_for_lines(*api, 3));
    EXPECT_EQ(get_lines(*api), (Lines{"two", "three", "four"}));
}

TEST_F(LogShipperTest, RemembersLogsThatWereRenamedWhileTheApiWasAway)
{
    auto api = std::make_unique<FakeApi>();
    const auto url = api->url();
    const auto port = api->port();
    api.reset();
    {
        const Agent agent(*this, url);
        for (const auto* line : {"one\n", "two\n", "three\n"}) {
            std::error_code ignored;
            fs::rename(directory_ / "app.log.1", directory_ / "app.log.2", ignored);
            fs::rename(directory_ / "app.log", directory_ / "app.log.1", ignored);
            write(line);
            ASSERT_TRUE(wait_until_found());
        }
    }

    api = std::make_unique<FakeApi>(FakeApi::save, port);
    const Agent agent(*this, url);

    ASSERT_TRUE(wait_for_lines(*api, 3));
    EXPECT_EQ(get_lines(*api), (Lines{"one", "two", "three"}));
}

TEST_F(LogShipperTest, WatchesTheLogWhileItWaitsForAnAnswer)
{
    std::promise<void> finished;
    std::atomic<bool> first = true;
    const FakeApi api([&, gate = finished.get_future().share()](const auto& batch, auto& response) {
        if (first.exchange(false)) {
            gate.wait();
        }
        FakeApi::save(batch, response);
    });
    write("one\n");
    const Agent agent(*this, api.url());
    ASSERT_TRUE(wait_for_lines(api, 1));

    // This is a second log that's only there until the agent has found it
    fs::rename(directory_ / "app.log", directory_ / "app.log.1");
    write("two\n");
    ASSERT_TRUE(wait_until_found());
    fs::rename(directory_ / "app.log", directory_ / "app.log.2");
    write("three\n");
    finished.set_value();

    ASSERT_TRUE(wait_for_lines(api, 3));
    EXPECT_EQ(get_lines(api), (Lines{"one", "two", "three"}));
}

TEST_F(LogShipperTest, ContinuesWhereItWasAfterARestart)
{
    const FakeApi api;
    write("one\n");
    {
        const Agent agent(*this, api.url());
        ASSERT_TRUE(wait_for_lines(api, 1));
    }

    write("two\n");
    const Agent agent(*this, api.url());

    ASSERT_TRUE(wait_for_lines(api, 2));
    EXPECT_EQ(get_lines(api), (Lines{"one", "two"}));
}

TEST_F(LogShipperTest, SendsTheSameBatchAgainIfItStoppedBeforeTheAnswer)
{
    std::promise<void> arrived;
    std::promise<void> finished;
    std::atomic<bool> first = true;
    const FakeApi api([&, gate = finished.get_future().share()](const auto& batch, auto& response) {
        if (first.exchange(false)) {
            arrived.set_value();
            gate.wait();
        }
        FakeApi::save(batch, response);
    });
    write("one\ntwo\n");
    {
        const Agent agent(*this, api.url());
        arrived.get_future().wait();
    }
    finished.set_value();

    write("three\n");
    const Agent agent(*this, api.url());

    ASSERT_TRUE(wait_for_lines(api, 3));
    const auto batches = api.batches();
    ASSERT_EQ(batches.size(), 3);
    EXPECT_EQ(batches.at(1), batches.at(0));
    EXPECT_EQ(batches.at(2).at("lines").size(), 1);
}

TEST_F(LogShipperTest, SetsARefusedBatchAsideAndGoesOn)
{
    const FakeApi api([](const json& batch, auto& response) {
        if (batch.at("lines").at(0).at("message") == "bad") {
            FakeApi::refuse(400, "This isn't right.", response);
        } else {
            FakeApi::save(batch, response);
        }
    });
    const Agent agent(*this, api.url());
    write("bad\n");
    ASSERT_TRUE(wait_for_lines(api, 1));

    write("good\n");
    ASSERT_TRUE(wait_for_lines(api, 2));

    const auto bad = api.batches().at(0);
    std::ifstream file(directory_ / "state" / "refused" /
                       (bad.at("batchId").get<std::string>() + ".json"));
    EXPECT_EQ(json::parse(file), bad);
}

TEST_F(LogShipperTest, KeepsSendingIfItCannotSaveItsPlace)
{
    const FakeApi api;
    fs::remove(directory_ / "state");
    write("one\n");

    const Agent agent(*this, api.url());

    EXPECT_TRUE(wait_for_lines(api, 1));
}

} // namespace logwatcher
