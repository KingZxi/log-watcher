#pragma once

#include "logwatcher/api_client.hpp"
#include "logwatcher/config.hpp"
#include "logwatcher/line_parser.hpp"
#include "logwatcher/log_follower.hpp"
#include "logwatcher/redactor.hpp"
#include "logwatcher/state_file.hpp"

#include <chrono>
#include <filesystem>
#include <optional>
#include <stop_token>
#include <string>

namespace logwatcher {

struct Timing {
    // How often to look for new lines
    std::chrono::milliseconds poll{1'000};
    // How long to wait before trying again. It doubles every time, up to the longest one.
    std::chrono::milliseconds first_retry{1'000};
    std::chrono::milliseconds longest_retry{30'000};
};

// Sends everything that's written to one log to the API, in order and without losing or repeating a
// line. There's never more than one batch on its way.
class LogShipper {
public:
    // Continues where it was before a restart. Throws std::runtime_error if it can't.
    LogShipper(LogConfig log, const Config& config, const Redactor& redactor, Timing timing = {});

    // Returns once it's asked to stop.
    void run(const std::stop_token& stop);

private:
    void look_for_changes();
    void send_unconfirmed(const std::stop_token& stop);
    void deliver(const Chunk& chunk, const std::string& id, const std::stop_token& stop);
    std::optional<std::string> make_body(const Chunk& chunk, const std::string& id);
    bool send(const std::string& body, const std::string& id, const std::stop_token& stop);
    void set_aside(const std::string& body, const std::string& id);
    void save_state();
    void pause(std::chrono::milliseconds duration, const std::stop_token& stop);

    std::string name_;
    std::string host_;
    std::filesystem::path refused_directory_;
    Timing timing_;
    const Redactor& redactor_;
    ApiClient client_;
    LineParser parser_;
    StateFile state_file_;
    State state_;
    bool saving_works_ = true;
    LogFollower follower_;
    LogFollower::TimePoint next_look_{};
};

} // namespace logwatcher
