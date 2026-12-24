#include "logwatcher/log_follower.hpp"

#include "logwatcher/hash.hpp"
#include "logwatcher/log.hpp"
#include "logwatcher/utf8.hpp"

#include <algorithm>
#include <array>
#include <set>
#include <string_view>
#include <utility>

namespace logwatcher {

namespace {

namespace fs = std::filesystem;

fs::path get_directory(const fs::path& path)
{
    return path.has_parent_path() ? path.parent_path() : fs::path(".");
}

Checkpoint make_checkpoint(const LogFile& file, std::uint64_t offset)
{
    std::array<char, 256> bytes{};
    const auto count = std::min<std::uint64_t>(offset, bytes.size());
    const auto read = file.read(offset - count, std::span(bytes).first(count));
    return {.file_id = file.id(),
            .offset = offset,
            .fingerprint = hash(std::string_view(bytes.data(), read))};
}

// False if the file was emptied, or if it's another file that got the same id
bool still_matches(const LogFile& file, const Checkpoint& checkpoint)
{
    return checkpoint.offset <= file.size() &&
           make_checkpoint(file, checkpoint.offset).fingerprint == checkpoint.fingerprint;
}

using NameView = std::basic_string_view<fs::path::value_type>;

// Whether a file name matches a pattern in which * stands for any text
bool matches(NameView name, NameView pattern)
{
    if (pattern.empty()) {
        return name.empty();
    }
    if (pattern.front() == '*') {
        return matches(name, pattern.substr(1)) ||
               (!name.empty() && matches(name.substr(1), pattern));
    }
    return !name.empty() && name.front() == pattern.front() &&
           matches(name.substr(1), pattern.substr(1));
}

} // namespace

LogFollower::LogFollower(fs::path path, std::vector<Checkpoint> checkpoints)
    : path_(std::move(path)), old_checkpoints_(std::move(checkpoints))
{
}

void LogFollower::scan(TimePoint now)
{
    now_ = now;

    std::set<std::string> found;
    bool complete = true;
    const auto report_incomplete = [&](const std::system_error& error) {
        complete = false;
        report(error);
    };

    try {
        if (!old_checkpoints_.empty()) {
            continue_old_files();
        }
        for (const auto& path : find_paths()) {
            try {
                if (auto file = LogFile::open(path)) {
                    found.insert(file->id());
                    if (find(file->id()) == nullptr) {
                        const auto checkpoint = make_checkpoint(*file, 0);
                        follow(std::move(*file), checkpoint);
                    }
                }
            } catch (const std::system_error& error) {
                report_incomplete(error);
            }
        }
    } catch (const std::system_error& error) {
        report_incomplete(error);
    }

    if (complete) {
        for (const auto& old : old_checkpoints_) {
            log_warning("a log file is gone, and was read up to byte " +
                        std::to_string(old.offset) + ": " + to_utf8(path_));
        }
        old_checkpoints_.clear();
    }

    for (auto& followed : files_) {
        // If the scan isn't complete, a file that wasn't found may still be there
        followed.has_path = found.contains(followed.file.id()) || (followed.has_path && !complete);
        try {
            check_size(followed);
        } catch (const std::system_error& error) {
            report(error);
        }
    }
    std::erase_if(files_, [this](const FollowedFile& followed) {
        return is_finished(followed) && followed.confirmed.offset == followed.size;
    });
}

std::optional<Chunk> LogFollower::next()
{
    for (auto& followed : files_) {
        const auto begin = followed.reader.offset();
        try {
            if (auto chunk = read_chunk(followed)) {
                followed.read = chunk->end;
                return chunk;
            }
        } catch (const std::system_error& error) {
            // Try these lines again after the next scan, and don't let it hold up the other files
            followed.reader = LineReader(begin);
            report(error);
        }
    }
    return std::nullopt;
}

std::optional<Chunk> LogFollower::read_chunk(FollowedFile& followed) const
{
    Chunk chunk{.begin = followed.reader.offset()};
    std::size_t bytes = 0;
    while (chunk.lines.size() < kMaxLines && bytes < kMaxBytes) {
        auto line = followed.reader.next(followed.file);
        if (!line && is_finished(followed)) {
            line = followed.reader.finish();
        }
        if (!line) {
            break;
        }
        bytes += line->text.size();
        chunk.lines.push_back(std::move(*line));
    }

    if (chunk.lines.empty()) {
        return std::nullopt;
    }
    chunk.end = make_checkpoint(followed.file, chunk.lines.back().end);
    return chunk;
}

std::optional<Chunk> LogFollower::read_again(std::uint64_t begin, const Checkpoint& end)
{
    const auto* followed = find(end.file_id);
    try {
        if (followed == nullptr || !still_matches(followed->file, end)) {
            return std::nullopt;
        }

        Chunk chunk{.begin = begin, .end = end};
        LineReader reader(begin);
        while (reader.offset() < end.offset) {
            auto line = reader.next(followed->file);
            if (!line) {
                line = reader.finish();
            }
            if (!line) {
                return std::nullopt;
            }
            chunk.lines.push_back(std::move(*line));
        }
        return reader.offset() == end.offset ? std::optional(std::move(chunk)) : std::nullopt;
    } catch (const std::system_error& error) {
        report(error);
        return std::nullopt;
    }
}

void LogFollower::confirm(const Chunk& chunk)
{
    auto* followed = find(chunk.end.file_id);
    try {
        // If the log was emptied while the chunk was on its way, there are new lines in that place
        if (followed == nullptr || !still_matches(followed->file, chunk.end)) {
            return;
        }
    } catch (const std::system_error& error) {
        report(error);
        return;
    }

    followed->confirmed = chunk.end;
    if (followed->reader.offset() < chunk.end.offset) {
        followed->reader = LineReader(chunk.end.offset);
        followed->read = chunk.end;
    }
}

std::vector<Checkpoint> LogFollower::checkpoints() const
{
    auto checkpoints = old_checkpoints_;
    for (const auto& followed : files_) {
        checkpoints.push_back(followed.confirmed);
    }
    return checkpoints;
}

std::vector<fs::path> LogFollower::find_paths() const
{
    // A log that's gone is normal, but without its directory something else is wrong
    const auto directory = get_directory(path_);
    if (!fs::is_directory(directory)) {
        throw fs::filesystem_error("can't find the directory of a log", directory,
                                   std::make_error_code(std::errc::not_a_directory));
    }

    const auto pattern = path_.filename();
    if (pattern.native().find('*') == fs::path::string_type::npos) {
        return {path_};
    }

    std::vector<fs::path> paths;
    for (const auto& entry : fs::directory_iterator(directory)) {
        if (matches(entry.path().filename().native(), pattern.native())) {
            paths.push_back(entry.path());
        }
    }
    std::ranges::sort(paths);
    return paths;
}

void LogFollower::follow(LogFile file, const Checkpoint& checkpoint)
{
    const auto size = file.size();
    files_.push_back({.file = std::move(file),
                      .reader = LineReader(checkpoint.offset),
                      .read = checkpoint,
                      .confirmed = checkpoint,
                      .size = size,
                      .last_change = now_,
                      .has_path = true});
}

void LogFollower::continue_old_files()
{
    // A file can have any name by now, if it was renamed while the agent wasn't running
    std::map<std::string, LogFile> files;
    for (const auto& entry : fs::directory_iterator(get_directory(path_))) {
        try {
            auto file = LogFile::open(entry.path());
            if (file && std::ranges::find(old_checkpoints_, file->id(), &Checkpoint::file_id) !=
                            old_checkpoints_.end()) {
                files.emplace(file->id(), std::move(*file));
            }
        } catch (const std::system_error&) {
            // Most likely not a log of this app. If it is, the scan finds out as well and reports
            // it.
        }
    }

    // The directory has them in any order, but the checkpoints are from old to new
    for (const auto& old : std::exchange(old_checkpoints_, {})) {
        try {
            const auto file = files.find(old.file_id);
            if (file != files.end() && still_matches(file->second, old)) {
                follow(std::move(file->second), old);
                continue;
            }
        } catch (const std::system_error& error) {
            report(error);
        }
        old_checkpoints_.push_back(old);
    }
}

void LogFollower::check_size(FollowedFile& followed)
{
    const auto size = followed.file.size();
    if (size == followed.size) {
        return;
    }

    followed.size = size;
    followed.last_change = now_;
    if (size < followed.reader.position() || !still_matches(followed.file, followed.read)) {
        log_info("the log was emptied, so reading it from the start: " + to_utf8(path_));
        followed.reader = LineReader();
        followed.read = make_checkpoint(followed.file, 0);
        followed.confirmed = followed.read;
    }
}

bool LogFollower::is_finished(const FollowedFile& followed) const
{
    return !followed.has_path && now_ - followed.last_change >= kGracePeriod;
}

void LogFollower::report(const std::system_error& error)
{
    const auto [reported, is_new] = reported_.try_emplace(error.what(), now_);
    if (is_new || now_ - reported->second >= std::chrono::minutes(10)) {
        reported->second = now_;
        log_warning(error.what());
    }
}

LogFollower::FollowedFile* LogFollower::find(const std::string& file_id)
{
    const auto followed =
        std::ranges::find(files_, file_id, [](const FollowedFile& file) { return file.file.id(); });
    return followed == files_.end() ? nullptr : &*followed;
}

} // namespace logwatcher
