#pragma once

#include "logwatcher/log_follower.hpp"

#include <cstdint>
#include <filesystem>
#include <optional>
#include <string>
#include <vector>

namespace logwatcher {

// Which lines are in a batch, and the id it's sent with.
struct Batch {
    std::string id;
    std::uint64_t begin = 0;
    Checkpoint end = {};
};

// What the agent has to remember about a log, to continue after a restart.
struct State {
    std::vector<Checkpoint> checkpoints;
    // The batch that is on its way. It's saved before it's sent, so after a crash the agent can
    // send exactly the same batch again. The API knows it by its id, and doesn't save it twice.
    std::optional<Batch> unconfirmed;
};

class StateFile {
public:
    explicit StateFile(std::filesystem::path path) : path_(std::move(path)) {}

    // Returns an empty state if there's no file yet. Throws std::runtime_error if there is one, but
    // it can't be used. Starting over would send everything twice.
    State load() const;

    void save(const State& state) const;

private:
    std::filesystem::path path_;
};

} // namespace logwatcher
