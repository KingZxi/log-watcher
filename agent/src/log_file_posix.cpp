#include "logwatcher/log_file.hpp"

#include "logwatcher/utf8.hpp"

#include <cerrno>
#include <system_error>

#include <fcntl.h>
#include <sys/stat.h>
#include <unistd.h>

namespace logwatcher {

namespace {

[[noreturn]] void throw_error(int error, const std::string& what)
{
    throw std::system_error(error, std::generic_category(), what);
}

struct stat get_status(std::intptr_t handle)
{
    struct stat status = {};
    if (::fstat(static_cast<int>(handle), &status) != 0) {
        throw_error(errno, "can't read file details");
    }
    return status;
}

} // namespace

std::optional<LogFile> LogFile::open(const std::filesystem::path& path)
{
    // Without O_NONBLOCK, opening a pipe waits until something writes to it
    const int descriptor = ::open(path.c_str(), O_RDONLY | O_CLOEXEC | O_NONBLOCK);
    if (descriptor < 0) {
        const int error = errno;
        if (error == ENOENT) {
            return std::nullopt;
        }
        throw_error(error, "can't open " + to_utf8(path));
    }

    LogFile file(descriptor);
    const auto status = get_status(descriptor);
    if (!S_ISREG(status.st_mode)) {
        return std::nullopt;
    }

    // The number of the drive isn't part of it, because that can be another one after a reboot
    file.id_ = std::to_string(status.st_ino);
    return file;
}

std::uint64_t LogFile::size() const
{
    return static_cast<std::uint64_t>(get_status(handle_).st_size);
}

std::size_t LogFile::read_some(std::uint64_t offset, std::span<char> buffer) const
{
    while (true) {
        const auto count = ::pread(static_cast<int>(handle_), buffer.data(), buffer.size(),
                                   static_cast<off_t>(offset));
        if (count >= 0) {
            return static_cast<std::size_t>(count);
        }
        if (errno != EINTR) {
            throw_error(errno, "can't read file");
        }
    }
}

void LogFile::close() noexcept
{
    ::close(static_cast<int>(handle_));
}

} // namespace logwatcher
