#include "logwatcher/replace_file.hpp"

#include "logwatcher/utf8.hpp"

#include <system_error>

#include <windows.h>

namespace logwatcher {

namespace {

[[noreturn]] void throw_last_error(const std::string& what)
{
    const DWORD error = ::GetLastError();
    throw std::system_error(static_cast<int>(error), std::system_category(), what);
}

class Handle {
public:
    explicit Handle(const std::filesystem::path& path)
        : value_(::CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS,
                               FILE_ATTRIBUTE_NORMAL, nullptr))
    {
        if (value_ == INVALID_HANDLE_VALUE) {
            throw_last_error("can't open a file to save the state");
        }
    }

    ~Handle() { ::CloseHandle(value_); }

    Handle(const Handle&) = delete;
    Handle& operator=(const Handle&) = delete;

    void write(std::string_view content) const
    {
        DWORD written = 0;
        if (!::WriteFile(value_, content.data(), static_cast<DWORD>(content.size()), &written,
                         nullptr)) {
            throw_last_error("can't write file");
        }
    }

    // Waits until everything is on the disk itself
    void sync() const
    {
        if (!::FlushFileBuffers(value_)) {
            throw_last_error("can't write file to disk");
        }
    }

private:
    HANDLE value_;
};

} // namespace

void replace_file(const std::filesystem::path& path, std::string_view content)
{
    auto temporary = path;
    temporary += ".tmp";
    {
        const Handle file(temporary);
        file.write(content);
        file.sync();
    }

    if (!::MoveFileExW(temporary.c_str(), path.c_str(),
                       MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH)) {
        throw_last_error("can't replace " + to_utf8(path));
    }
}

} // namespace logwatcher
