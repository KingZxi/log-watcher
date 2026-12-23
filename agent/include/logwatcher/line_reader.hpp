#pragma once

#include "logwatcher/log_file.hpp"

#include <cstddef>
#include <cstdint>
#include <optional>
#include <string>
#include <string_view>

namespace logwatcher {

// A line from a log file, without the line ending. The text is always valid UTF-8 without zeros.
struct Line {
    std::string text;
    // Where the next line starts in the file
    std::uint64_t end = 0;
    // How many bytes the line had. It's more than the text has if the line was too long.
    std::uint64_t length = 0;
};

// Reads a file line by line, also while something is still writing to it.
class LineReader {
public:
    // Longer lines are cut, so that a file without line endings can't fill up the memory.
    static constexpr std::size_t kMaxLineLength = 128 * 1024;

    // Starts reading at `offset`, which has to be the start of a line.
    explicit LineReader(std::uint64_t offset = 0) : position_(offset), start_(offset) {}

    // Returns the next line, or std::nullopt if there isn't a complete one yet. A line that is only
    // half written stays in the reader, so call this again when the file has grown.
    std::optional<Line> next(const LogFile& file);

    // Returns what is left without a line ending. For a file that nothing writes to anymore.
    std::optional<Line> finish();

    // Where the next line starts
    std::uint64_t offset() const { return start_; }

    // How far the file has been read
    std::uint64_t position() const { return position_; }

private:
    void add(std::string_view part);
    Line take(std::uint64_t end);

    // The last piece of the file that was read, and how much of it is used
    std::string buffer_;
    std::size_t used_ = 0;
    std::uint64_t position_;

    // The line so far
    std::string text_;
    std::uint64_t length_ = 0;
    std::uint64_t start_;
};

} // namespace logwatcher
