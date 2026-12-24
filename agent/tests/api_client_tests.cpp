#include "logwatcher/api_client.hpp"

#include "fake_api.hpp"

#include <gtest/gtest.h>

#include <atomic>
#include <future>

namespace logwatcher {

namespace {

using testing::FakeApi;
using Result = Answer::Result;
using namespace std::chrono_literals;

const std::string kBatch = R"({"host":"laptop","lines":[{"message":"Hello"}]})";

bool keep_waiting()
{
    return true;
}

Answer send(const FakeApi& api, std::string_view batch = kBatch)
{
    return ApiClient(api.url(), "lw_key").send(batch, keep_waiting);
}

} // namespace

TEST(ApiClient, SendsTheBatchZippedAndWithItsKey)
{
    const FakeApi api;

    const auto answer = send(api);

    EXPECT_EQ(answer.result, Result::kSaved);
    ASSERT_EQ(api.batches().size(), 1);
    EXPECT_EQ(api.batches().at(0), nlohmann::json::parse(kBatch));
    const auto request = api.last_request();
    EXPECT_EQ(request.get_header_value("Authorization"), "Bearer lw_key");
    EXPECT_EQ(request.get_header_value("Content-Type"), "application/json");
    EXPECT_EQ(request.get_header_value("Content-Encoding"), "gzip");
}

TEST(ApiClient, SendsLargeBatchesOverTheSameConnection)
{
    const FakeApi api;
    const nlohmann::json batch = {
        {"lines", nlohmann::json::array({{{"message", std::string(900'000, 'a')}}})}};
    ApiClient client(api.url() + "/", "lw_key");

    EXPECT_EQ(client.send(batch.dump(), keep_waiting).result, Result::kSaved);
    const auto first_port = api.last_request().remote_port;
    EXPECT_EQ(client.send(batch.dump(), keep_waiting).result, Result::kSaved);

    EXPECT_EQ(api.batches().at(1), batch);
    EXPECT_EQ(api.last_request().remote_port, first_port);
}

TEST(ApiClient, KnowsWhenABatchIsRefused)
{
    const FakeApi api([](const auto&, auto& response) {
        FakeApi::refuse(400, "The host needs between 1 and 255 characters.", response);
    });

    const auto answer = send(api);

    EXPECT_EQ(answer.result, Result::kRefused);
    EXPECT_EQ(answer.problem, "the answer is 400: The host needs between 1 and 255 characters.");
}

TEST(ApiClient, WaitsAsLongAsTheApiAsks)
{
    const FakeApi api([](const auto&, auto& response) {
        response.set_header("Retry-After", "7");
        FakeApi::refuse(429, "Too many logs are waiting to be saved.", response);
    });

    const auto answer = send(api);

    EXPECT_EQ(answer.result, Result::kNotNow);
    EXPECT_EQ(answer.retry_after, 7s);
}

TEST(ApiClient, OtherAnswersAreWorthAnotherTry)
{
    for (const int status : {301, 400, 401, 404, 500, 503}) {
        const FakeApi api([status](const auto&, auto& response) {
            response.status = status;
            response.set_content("<h1>Something in between</h1>", "text/html");
        });

        const auto answer = send(api);

        EXPECT_EQ(answer.result, Result::kNotNow) << status;
        EXPECT_EQ(answer.problem, "the answer is " + std::to_string(status));
    }
}

TEST(ApiClient, AnotherWebsiteIsNotTheApi)
{
    const FakeApi api([](const auto&, auto& response) {
        response.set_content("<h1>Welcome!</h1>", "text/html");
    });

    const auto answer = send(api);

    EXPECT_EQ(answer.result, Result::kNotNow);
    EXPECT_EQ(answer.problem, "the answer isn't from Log Watcher");
}

TEST(ApiClient, SaysWhyItCannotConnect)
{
    std::string url;
    {
        const FakeApi api;
        url = api.url();
    }

    const auto answer = ApiClient(url, "lw_key").send(kBatch, keep_waiting);

    EXPECT_EQ(answer.result, Result::kNotNow);
    EXPECT_NE(answer.problem, "");
}

TEST(ApiClient, StopsWaitingWhenAskedTo)
{
    std::promise<void> arrived;
    std::promise<void> finished;
    const FakeApi api([&, gate = finished.get_future().share()](const auto&, auto&) {
        arrived.set_value();
        gate.wait();
    });
    std::atomic<bool> stop = false;
    auto answer = std::async(std::launch::async, [&] {
        return ApiClient(api.url(), "lw_key").send(kBatch, [&] { return !stop; });
    });
    arrived.get_future().wait();

    stop = true;

    EXPECT_EQ(answer.wait_for(10s), std::future_status::ready);
    finished.set_value();
    EXPECT_EQ(answer.get().result, Result::kNotNow);
}

} // namespace logwatcher
