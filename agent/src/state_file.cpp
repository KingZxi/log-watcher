#include "logwatcher/state_file.hpp"

#include "logwatcher/replace_file.hpp"
#include "logwatcher/utf8.hpp"

#include <fstream>
#include <stdexcept>

#include <nlohmann/json.hpp>

namespace logwatcher {

using nlohmann::json;

namespace {

json to_json(const Checkpoint& checkpoint)
{
    return {{"file", checkpoint.file_id},
            {"offset", checkpoint.offset},
            {"fingerprint", checkpoint.fingerprint}};
}

Checkpoint to_checkpoint(const json& value)
{
    return {.file_id = value.at("file"),
            .offset = value.at("offset"),
            .fingerprint = value.at("fingerprint")};
}

} // namespace

State StateFile::load() const
{
    if (!std::filesystem::exists(path_)) {
        return {};
    }

    try {
        std::ifstream file(path_);
        const auto root = json::parse(file);

        State state;
        for (const auto& checkpoint : root.at("checkpoints")) {
            state.checkpoints.push_back(to_checkpoint(checkpoint));
        }
        if (const auto& batch = root.at("unconfirmed"); !batch.is_null()) {
            state.unconfirmed = Batch{.id = batch.at("id"),
                                      .begin = batch.at("begin"),
                                      .end = to_checkpoint(batch.at("end"))};
        }
        return state;
    } catch (const json::exception& error) {
        throw std::runtime_error("can't use " + to_utf8(path_) + " (" + error.what() +
                                 "). Delete it to send the whole log again.");
    }
}

void StateFile::save(const State& state) const
{
    json root = {{"checkpoints", json::array()}, {"unconfirmed", nullptr}};
    for (const auto& checkpoint : state.checkpoints) {
        root["checkpoints"].push_back(to_json(checkpoint));
    }
    if (const auto& batch = state.unconfirmed) {
        root["unconfirmed"] = {
            {"id", batch->id}, {"begin", batch->begin}, {"end", to_json(batch->end)}};
    }
    replace_file(path_, root.dump(2) + "\n");
}

} // namespace logwatcher
