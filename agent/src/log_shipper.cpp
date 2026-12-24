#include "logwatcher/log_shipper.hpp"

#include "logwatcher/hash.hpp"
#include "logwatcher/log.hpp"
#include "logwatcher/replace_file.hpp"
#include "logwatcher/utf8.hpp"

#include <algorithm>
#include <condition_variable>
#include <format>
#include <mutex>
#include <random>
#include <utility>

namespace logwatcher {

namespace {

namespace fs = std::filesystem;
using nlohmann::json;
using Clock = LogFollower::TimePoint::clock;
using std::chrono::milliseconds;

// Batches that the API refuses are kept, so that somebody can look at them. Not without a limit,
// because a full disk is worse.
constexpr std::ptrdiff_t kMaxRefusedBatches = 100;

// Even if the API asks for more
constexpr std::chrono::minutes kLongestPause{5};

// The log's own name makes it easy to find, and the hash is there because two directories can have
// a log with the same name.
fs::path get_state_path(const fs::path& log, const fs::path& state_directory)
{
    auto name = to_utf8(log.stem());
    std::ranges::replace(name, '*', '_');
    return state_directory /
           to_path(std::format("{}-{:016x}.json", name, hash(to_utf8(fs::absolute(log)))));
}

// A random UUID
std::string make_batch_id()
{
    std::random_device random;
    std::uniform_int_distribution<std::uint64_t> any;
    const auto high = any(random);
    const auto low = any(random);
    return std::format("{:08x}-{:04x}-4{:03x}-{:04x}-{:012x}", high >> 32, high >> 16 & 0xFFFF,
                       high & 0xFFF, 0x8000 | (low >> 48 & 0x3FFF), low & 0xFFFF'FFFF'FFFF);
}

// Somewhere between half and all of it, so that agents that failed together don't all come back at
// the same moment
milliseconds shorten_a_bit(milliseconds delay)
{
    std::random_device random;
    return milliseconds(std::uniform_int_distribution(delay.count() / 2, delay.count())(random));
}

void sleep(milliseconds duration, const std::stop_token& stop)
{
    std::mutex mutex;
    std::unique_lock lock(mutex);
    std::condition_variable_any().wait_for(lock, stop, duration, [] { return false; });
}

json to_json(Entry entry)
{
    json line = {{"message", std::move(entry.message)}};
    if (entry.time) {
        line["timestamp"] = to_string(*entry.time);
    }
    if (!entry.level.empty()) {
        line["level"] = std::move(entry.level);
    }
    if (!entry.attributes.empty()) {
        line["attributes"] = std::move(entry.attributes);
    }
    return line;
}

} // namespace

LogShipper::LogShipper(LogConfig log, const Config& config, const Redactor& redactor, Timing timing)
    : name_(to_utf8(log.path)), host_(config.host),
      refused_directory_(config.state_directory / "refused"), timing_(timing), redactor_(redactor),
      client_(config.url, log.key), parser_(std::move(log.pattern)),
      state_file_(get_state_path(log.path, config.state_directory)), state_(state_file_.load()),
      follower_(log.path, state_.checkpoints)
{
}

void LogShipper::run(const std::stop_token& stop)
{
    look_for_changes();
    log_info((follower_.checkpoints().empty() ? "waiting for " : "watching ") + name_);
    if (state_.unconfirmed) {
        send_unconfirmed(stop);
    }

    while (!stop.stop_requested()) {
        if (const auto chunk = follower_.next()) {
            deliver(*chunk, make_batch_id(), stop);
            look_for_changes();
        } else {
            pause(timing_.poll, stop);
        }
    }
    save_state();
}

// Has to happen regularly, also when there's a lot to send or while the API is away. If the log is
// renamed twice between two looks, the one in the middle is never found.
void LogShipper::look_for_changes()
{
    const auto now = Clock::now();
    if (now < next_look_) {
        return;
    }

    next_look_ = now + timing_.poll;
    follower_.scan(now);
    if (!saving_works_ || follower_.checkpoints() != state_.checkpoints) {
        save_state();
    }
}

// The agent stopped while this batch was on its way, so it may or may not be saved. With the same
// id and the same lines, sending it again does no harm.
void LogShipper::send_unconfirmed(const std::stop_token& stop)
{
    const auto batch = std::exchange(state_.unconfirmed, std::nullopt);
    if (const auto chunk = follower_.read_again(batch->begin, batch->end)) {
        deliver(*chunk, batch->id, stop);
    } else {
        log_warning("can't read the last batch again, because the log has changed: " + name_);
    }
}

void LogShipper::deliver(const Chunk& chunk, const std::string& id, const std::stop_token& stop)
{
    // Without any text in it, there's nothing to send
    if (const auto body = make_body(chunk, id)) {
        state_.unconfirmed = Batch{.id = id, .begin = chunk.begin, .end = chunk.end};
        save_state();
        if (!send(*body, id, stop)) {
            return;
        }
    }

    follower_.confirm(chunk);
    state_.unconfirmed.reset();
}

std::optional<std::string> LogShipper::make_body(const Chunk& chunk, const std::string& id)
{
    auto lines = json::array();
    for (const auto& line : chunk.lines) {
        if (auto entry = parser_.parse(line)) {
            redactor_.redact(*entry);
            lines.push_back(to_json(std::move(*entry)));
        }
    }
    if (lines.empty()) {
        return std::nullopt;
    }

    const json batch = {{"batchId", id}, {"host", host_}, {"lines", std::move(lines)}};
    return batch.dump(-1, ' ', false, json::error_handler_t::replace);
}

// Keeps trying until the API has an answer. Returns false if the agent has to stop before that.
bool LogShipper::send(const std::string& body, const std::string& id, const std::stop_token& stop)
{
    const auto keep_waiting = [&] {
        look_for_changes();
        return !stop.stop_requested();
    };
    auto delay = timing_.first_retry;
    std::string last_problem;
    while (!stop.stop_requested()) {
        const auto answer = client_.send(body, keep_waiting);
        if (answer.result == Answer::Result::kSaved) {
            if (!last_problem.empty()) {
                log_info("sending works again: " + name_);
            }
            return true;
        }
        if (answer.result == Answer::Result::kRefused) {
            log_warning("the API refused a batch, " + answer.problem + ": " + name_);
            set_aside(body, id);
            return true;
        }
        if (stop.stop_requested()) {
            break;
        }

        if (answer.problem != last_problem) {
            log_warning("can't send now, will keep trying, " + answer.problem + ": " + name_);
            last_problem = answer.problem;
        }
        const auto asked = std::min<milliseconds>(answer.retry_after, kLongestPause);
        pause(std::max(shorten_a_bit(delay), asked), stop);
        delay = std::min(delay * 2, timing_.longest_retry);
    }
    return false;
}

void LogShipper::set_aside(const std::string& body, const std::string& id)
{
    try {
        fs::create_directories(refused_directory_);
        if (std::ranges::distance(fs::directory_iterator(refused_directory_),
                                  fs::directory_iterator()) >= kMaxRefusedBatches) {
            log_warning("too many refused batches, so this one isn't kept: " +
                        to_utf8(refused_directory_));
            return;
        }

        const auto path = refused_directory_ / (id + ".json");
        replace_file(path, body);
        log_warning("the refused batch is in " + to_utf8(path));
    } catch (const std::system_error& error) {
        log_warning(std::string("can't keep the refused batch: ") + error.what());
    }
}

void LogShipper::save_state()
{
    state_.checkpoints = follower_.checkpoints();
    try {
        state_file_.save(state_);
        saving_works_ = true;
    } catch (const std::system_error& error) {
        // Most likely the disk is full, which is when logs matter most. So keep sending them.
        if (saving_works_) {
            log_warning(std::string("can't save which lines are sent, so some will be sent twice "
                                    "if the agent restarts now: ") +
                        error.what());
        }
        saving_works_ = false;
    }
}

void LogShipper::pause(milliseconds duration, const std::stop_token& stop)
{
    const auto end = Clock::now() + duration;
    while (!stop.stop_requested() && Clock::now() < end) {
        const auto rest = std::chrono::ceil<milliseconds>(end - Clock::now());
        sleep(std::min(rest, timing_.poll), stop);
        look_for_changes();
    }
}

} // namespace logwatcher
