#pragma once

#include "logwatcher/line_reader.hpp"
#include "logwatcher/log_file.hpp"

#include <chrono>
#include <cstdint>
#include <filesystem>
#include <map>
#include <optional>
#include <string>
#include <system_error>
#include <vector>

namespace logwatcher {

// How far a file has been sent, to continue there after a restart.
struct Checkpoint {
    std::string file_id;
    std::uint64_t offset = 0;
    // A hash of the last bytes before the offset. If they changed, it's a new file with an old id.
    std::uint64_t fingerprint = 0;

    bool operator==(const Checkpoint&) const = default;
};

// Some lines that follow each other in a file.
struct Chunk {
    std::uint64_t begin = 0;
    // The place behind the last line
    Checkpoint end = {};
    std::vector<Line> lines = {};
};

// Follows a log while the app writes to it, also when the app starts a new file. Files are
// recognised by their id and not by their name, so renaming app.log to app.log.1 doesn't lose or
// repeat a line.
class LogFollower {
public:
    using TimePoint = std::chrono::steady_clock::time_point;

    static constexpr std::size_t kMaxLines = 500;
    static constexpr std::size_t kMaxBytes = 256 * 1024;

    // How long a renamed or deleted file is kept open. The app may still write its last lines.
    static constexpr std::chrono::seconds kGracePeriod{10};

    // The file name can have a * for any text, for apps that start a new file every day. If an app
    // copies old logs instead of renaming them, make sure that the copies don't match.
    explicit LogFollower(std::filesystem::path path, std::vector<Checkpoint> checkpoints = {});

    // Looks for files that are new, renamed, emptied or gone. Call this regularly.
    void scan(TimePoint now);

    // Returns the next lines, or std::nullopt if everything has been read.
    std::optional<Chunk> next();

    // Returns the lines of an earlier chunk again, or std::nullopt if they're not there anymore.
    std::optional<Chunk> read_again(std::uint64_t begin, const Checkpoint& end);

    // Call this once a chunk has been delivered, so that the checkpoints move past it.
    void confirm(const Chunk& chunk);

    // One for each file, including those from before a restart that haven't been found yet
    std::vector<Checkpoint> checkpoints() const;

private:
    struct FollowedFile {
        LogFile file;
        LineReader reader;
        // The place behind the last chunk that was read, and behind the last that was confirmed
        Checkpoint read;
        Checkpoint confirmed;
        std::uint64_t size;
        TimePoint last_change;
        // False once the file is deleted, or has a name that doesn't match
        bool has_path;
    };

    std::vector<std::filesystem::path> find_paths() const;
    void follow(LogFile file, const Checkpoint& checkpoint);
    void continue_old_files();
    void check_size(FollowedFile& followed);
    std::optional<Chunk> read_chunk(FollowedFile& followed) const;
    bool is_finished(const FollowedFile& followed) const;
    void report(const std::system_error& error);
    FollowedFile* find(const std::string& file_id);

    std::filesystem::path path_;
    // From before the restart, until their files are found
    std::vector<Checkpoint> old_checkpoints_;
    // Oldest first
    std::vector<FollowedFile> files_;
    TimePoint now_;
    // When each problem was last logged, because most of them come back with every scan
    std::map<std::string, TimePoint> reported_;
};

} // namespace logwatcher
