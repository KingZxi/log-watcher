#include "logwatcher/replace_file.hpp"

#include "logwatcher/utf8.hpp"

#include <cerrno>
#include <system_error>

#include <fcntl.h>
#include <unistd.h>

namespace logwatcher {

namespace {

[[noreturn]] void throw_last_error(const std::string& what)
{
    throw std::system_error(errno, std::generic_category(), what);
}

class Descriptor {
public:
    Descriptor(const std::filesystem::path& path, int flags)
        : value_(::open(path.c_str(), flags | O_CLOEXEC, S_IRUSR | S_IWUSR))
    {
        if (value_ < 0) {
            throw_last_error("can't open " + to_utf8(path));
        }
    }

    ~Descriptor() { ::close(value_); }

    Descriptor(const Descriptor&) = delete;
    Descriptor& operator=(const Descriptor&) = delete;

    void write(std::string_view content) const
    {
        while (!content.empty()) {
            const auto count = ::write(value_, content.data(), content.size());
            if (count >= 0) {
                content.remove_prefix(static_cast<std::size_t>(count));
            } else if (errno != EINTR) {
                throw_last_error("can't write file");
            }
        }
    }

    // Waits until everything is on the disk itself
    void sync() const
    {
        if (::fsync(value_) != 0) {
            throw_last_error("can't write file to disk");
        }
    }

private:
    int value_;
};

} // namespace

void replace_file(const std::filesystem::path& path, std::string_view content)
{
    auto temporary = path;
    temporary += ".tmp";
    {
        const Descriptor file(temporary, O_WRONLY | O_CREAT | O_TRUNC);
        file.write(content);
        file.sync();
    }
    std::filesystem::rename(temporary, path);

    // The new name is part of the directory, which has to be on the disk as well
    const Descriptor directory(path.has_parent_path() ? path.parent_path() : ".",
                               O_RDONLY | O_DIRECTORY);
    directory.sync();
}

} // namespace logwatcher
