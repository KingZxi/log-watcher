#pragma once

#include <httplib.h>
#include <nlohmann/json.hpp>

#include <functional>
#include <mutex>
#include <string>
#include <thread>
#include <utility>
#include <vector>

namespace logwatcher::testing {

// Takes the place of the real API. Remembers the batches that arrive, and answers what a test
// wants.
class FakeApi {
public:
    using Handler = std::function<void(const nlohmann::json& batch, httplib::Response&)>;

    static void save(const nlohmann::json& batch, httplib::Response& response)
    {
        response.set_content(nlohmann::json{{"saved", batch.at("lines").size()}}.dump(),
                             "application/json");
    }

    static void refuse(int status, const std::string& detail, httplib::Response& response)
    {
        response.status = status;
        response.set_content(nlohmann::json{{"title", "Problem"}, {"detail", detail}}.dump(),
                             "application/problem+json");
    }

    // On port 0 it picks a free one
    explicit FakeApi(Handler handler = save, int port = 0) : handler_(std::move(handler))
    {
        // Unzips the batch by itself
        server_.Post("/api/ingest",
                     [this](const httplib::Request& request, httplib::Response& response) {
                         const auto batch = nlohmann::json::parse(request.body);
                         {
                             const std::lock_guard lock(mutex_);
                             batches_.push_back(batch);
                             last_request_ = request;
                         }
                         handler_(batch, response);
                     });
        port_ = port == 0 ? server_.bind_to_any_port("127.0.0.1") : port;
        if (port != 0 && !server_.bind_to_port("127.0.0.1", port)) {
            throw std::runtime_error("can't use this port again");
        }
        thread_ = std::thread([this] { server_.listen_after_bind(); });
        server_.wait_until_ready();
    }

    ~FakeApi()
    {
        server_.stop();
        thread_.join();
    }

    FakeApi(const FakeApi&) = delete;
    FakeApi& operator=(const FakeApi&) = delete;

    int port() const { return port_; }
    std::string url() const { return "http://127.0.0.1:" + std::to_string(port_); }

    std::vector<nlohmann::json> batches() const
    {
        const std::lock_guard lock(mutex_);
        return batches_;
    }

    httplib::Request last_request() const
    {
        const std::lock_guard lock(mutex_);
        return last_request_;
    }

private:
    Handler handler_;
    httplib::Server server_;
    int port_ = 0;
    mutable std::mutex mutex_;
    std::vector<nlohmann::json> batches_;
    httplib::Request last_request_;
    std::thread thread_;
};

} // namespace logwatcher::testing
