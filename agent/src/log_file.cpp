#include "logwatcher/log_file.hpp"

#include <utility>

// The parts that differ per system are in log_file_posix.cpp and log_file_windows.cpp

namespace logwatcher {

LogFile::LogFile(LogFile&& other) noexcept
    : handle_(std::exchange(other.handle_, kNone)), id_(std::move(other.id_))
{
}

LogFile& LogFile::operator=(LogFile&& other) noexcept
{
    std::swap(handle_, other.handle_);
    std::swap(id_, other.id_);
    return *this;
}

LogFile::~LogFile()
{
    if (handle_ != kNone) {
        close();
    }
}

std::size_t LogFile::read(std::uint64_t offset, std::span<char> buffer) const
{
    std::size_t total = 0;
    while (total < buffer.size()) {
        const std::size_t count = read_some(offset + total, buffer.subspan(total));
        if (count == 0) {
            break;
        }
        total += count;
    }
    return total;
}

} // namespace logwatcher
