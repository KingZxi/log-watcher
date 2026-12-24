#include "logwatcher/cli.hpp"
#include "logwatcher/config.hpp"
#include "logwatcher/log.hpp"
#include "logwatcher/log_shipper.hpp"
#include "logwatcher/redactor.hpp"
#include "logwatcher/version.hpp"

#include <atomic>
#include <chrono>
#include <csignal>
#include <exception>
#include <filesystem>
#include <iostream>
#include <string>
#include <thread>
#include <utility>
#include <vector>

namespace logwatcher {

namespace {

// Set when the agent has to stop: with Ctrl+C, by the system or Docker, or because of an error.
std::atomic<bool> should_stop = false;
static_assert(std::atomic<bool>::is_always_lock_free, "a signal handler can't use a lock");

void handle_signal(int)
{
    should_stop = true;
}

// Sends every log in the config, each on a thread of its own, until the agent is asked to stop.
// Returns false if something went wrong.
bool ship_logs(Config config)
{
    std::filesystem::create_directories(config.state_directory);
    const Redactor redactor(std::move(config.redact));
    std::vector<LogShipper> shippers;
    for (auto& log : config.logs) {
        shippers.emplace_back(std::move(log), config, redactor);
    }

    std::signal(SIGINT, handle_signal);
    std::signal(SIGTERM, handle_signal);
    std::atomic<bool> failed = false;
    std::vector<std::jthread> threads;
    for (auto& shipper : shippers) {
        threads.emplace_back([&](const std::stop_token& stop) {
            try {
                shipper.run(stop);
            } catch (const std::exception& error) {
                // Something unexpected. Whatever starts the agent can start it again.
                log_warning(std::string("stopping because of an error: ") + error.what());
                failed = true;
                should_stop = true;
            }
        });
    }

    while (!should_stop) {
        std::this_thread::sleep_for(std::chrono::milliseconds(100));
    }
    log_info("stopping");
    for (auto& thread : threads) {
        thread.request_stop();
    }
    threads.clear(); // waits for them
    return !failed;
}

} // namespace

} // namespace logwatcher

int main(int argc, char* argv[])
{
    const std::vector<std::string> args(argv + 1, argv + argc);

    std::string error;
    const auto options = logwatcher::parse_cli(args, error);
    if (!options) {
        std::cerr << "error: " << error << "\n\n" << logwatcher::usage();
        return 2;
    }

    if (options->show_help) {
        std::cout << logwatcher::usage();
        return 0;
    }

    if (options->show_version) {
        std::cout << "logwatcher-agent " << logwatcher::kVersion << '\n';
        return 0;
    }

    try {
        return logwatcher::ship_logs(logwatcher::read_config(options->config_path)) ? 0 : 1;
    } catch (const logwatcher::ConfigError& config_error) {
        std::cerr << "error: " << options->config_path << ": " << config_error.what() << '\n';
        return 2;
    } catch (const std::exception& other_error) {
        std::cerr << "error: " << other_error.what() << '\n';
        return 1;
    }
}
