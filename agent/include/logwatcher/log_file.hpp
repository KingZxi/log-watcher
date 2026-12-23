#pragma once

#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <optional>
#include <span>
#include <string>

namespace logwatcher {

// A log file that is open for reading. It never gets in the way of the app that writes it:
// the app can still write to the file, rename it and delete it, on Windows as well.
class LogFile {
public:
    // Returns std::nullopt if there's no file at this path.
    // Throws std::system_error if there is one, but it can't be opened.
    static std::optional<LogFile> open(const std::filesystem::path& path);

    LogFile(LogFile&& other) noexcept;
    LogFile& operator=(LogFile&& other) noexcept;
    ~LogFile();

    // Tells the files in a directory apart. A file keeps its id when it's renamed. Once it's
    // deleted, the system can give the same id to a new file.
    const std::string& id() const { return id_; }

    std::uint64_t size() const;

    // Fills `buffer` with what is in the file from `offset` on.
    // Returns the number of bytes, which is only less than the buffer can hold at the end of the
    // file.
    std::size_t read(std::uint64_t offset, std::span<char> buffer) const;

private:
    // A file descriptor on Linux, and a HANDLE on Windows. Both use -1 for no file.
    using Handle = std::intptr_t;
    static constexpr Handle kNone = -1;

    explicit LogFile(Handle handle) : handle_(handle) {}

    std::size_t read_some(std::uint64_t offset, std::span<char> buffer) const;
    void close() noexcept;

    Handle handle_;
    std::string id_;
};

} // namespace logwatcher
