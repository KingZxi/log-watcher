#pragma once

#include <chrono>
#include <functional>
#include <memory>
#include <string>
#include <string_view>

// From libcurl. Its header stays in api_client.cpp.
struct curl_slist;

namespace logwatcher {

// What the API said about a batch.
struct Answer {
    enum class Result {
        kSaved,
        // The API understood the batch and doesn't want it, now or later
        kRefused,
        // Anything else, such as no connection, a wrong key or too many requests. Try it again.
        kNotNow,
    };

    Result result = Result::kNotNow;
    // What went wrong, if it isn't saved
    std::string problem = {};
    // How long the API wants us to wait
    std::chrono::seconds retry_after{0};
};

// Sends batches to the API. Keeps the connection open in between, and is for one thread.
class ApiClient {
public:
    ApiClient(const std::string& url, const std::string& key);

    // Sends a batch, written as JSON, and waits for the answer. Calls `keep_waiting` at least once
    // a second in the meantime, and gives up if that returns false.
    Answer send(std::string_view batch, const std::function<bool()>& keep_waiting);

private:
    struct Free {
        void operator()(void* handle) const;
        void operator()(curl_slist* headers) const;
    };

    std::unique_ptr<curl_slist, Free> headers_;
    std::unique_ptr<void, Free> handle_;
};

} // namespace logwatcher
