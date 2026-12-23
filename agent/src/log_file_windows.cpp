#include "logwatcher/log_file.hpp"

#include "logwatcher/utf8.hpp"

#include <algorithm>
#include <cstdio>
#include <system_error>

#include <windows.h>

namespace logwatcher {

namespace {

HANDLE to_windows(std::intptr_t handle)
{
    return reinterpret_cast<HANDLE>(handle);
}

[[noreturn]] void throw_error(DWORD error, const std::string& what)
{
    throw std::system_error(static_cast<int>(error), std::system_category(), what);
}

std::string get_id(HANDLE handle)
{
    FILE_ID_INFO info{};
    if (!::GetFileInformationByHandleEx(handle, FileIdInfo, &info, sizeof(info))) {
        throw_error(::GetLastError(), "can't read file details");
    }

    std::string id = std::to_string(info.VolumeSerialNumber) + ":";
    for (const unsigned char byte : info.FileId.Identifier) {
        char hex[3];
        std::snprintf(hex, sizeof(hex), "%02x", byte);
        id += hex;
    }
    return id;
}

} // namespace

std::optional<LogFile> LogFile::open(const std::filesystem::path& path)
{
    // By default nobody can rename or delete a file while it's open. These flags allow it.
    const HANDLE handle = ::CreateFileW(path.c_str(), GENERIC_READ,
                                        FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                                        nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (handle == INVALID_HANDLE_VALUE) {
        const DWORD error = ::GetLastError();
        if (error == ERROR_FILE_NOT_FOUND || error == ERROR_PATH_NOT_FOUND) {
            return std::nullopt;
        }
        throw_error(error, "can't open " + to_utf8(path));
    }

    LogFile file(reinterpret_cast<Handle>(handle));
    file.id_ = get_id(handle);
    return file;
}

std::uint64_t LogFile::size() const
{
    LARGE_INTEGER size{};
    if (!::GetFileSizeEx(to_windows(handle_), &size)) {
        throw_error(::GetLastError(), "can't read file details");
    }
    return static_cast<std::uint64_t>(size.QuadPart);
}

std::size_t LogFile::read_some(std::uint64_t offset, std::span<char> buffer) const
{
    OVERLAPPED position{};
    position.Offset = static_cast<DWORD>(offset);
    position.OffsetHigh = static_cast<DWORD>(offset >> 32);

    constexpr std::size_t kMostAtOnce = 1024 * 1024 * 1024;
    const auto wanted = static_cast<DWORD>(std::min(buffer.size(), kMostAtOnce));
    DWORD count = 0;
    if (!::ReadFile(to_windows(handle_), buffer.data(), wanted, &count, &position)) {
        const DWORD error = ::GetLastError();
        if (error != ERROR_HANDLE_EOF) {
            throw_error(error, "can't read file");
        }
    }
    return count;
}

void LogFile::close() noexcept
{
    ::CloseHandle(to_windows(handle_));
}

} // namespace logwatcher
