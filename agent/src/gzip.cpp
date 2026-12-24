#include "logwatcher/gzip.hpp"

#include <new>
#include <stdexcept>

// Lets the input be const, which it isn't by default because of very old compilers
#define ZLIB_CONST
#include <zlib.h>

namespace logwatcher {

std::string gzip(std::string_view text)
{
    constexpr int kWindowBits = 15 + 16; // the largest window, and 16 asks for the gzip format
    constexpr int kMemoryLevel = 8;      // the default
    z_stream stream{};
    if (deflateInit2(&stream, Z_DEFAULT_COMPRESSION, Z_DEFLATED, kWindowBits, kMemoryLevel,
                     Z_DEFAULT_STRATEGY) != Z_OK) {
        throw std::bad_alloc();
    }

    std::string result(deflateBound(&stream, static_cast<uLong>(text.size())), '\0');
    stream.next_in = reinterpret_cast<const Bytef*>(text.data());
    stream.avail_in = static_cast<uInt>(text.size());
    stream.next_out = reinterpret_cast<Bytef*>(result.data());
    stream.avail_out = static_cast<uInt>(result.size());
    const int status = deflate(&stream, Z_FINISH);
    result.resize(stream.total_out);
    deflateEnd(&stream);

    if (status != Z_STREAM_END) {
        throw std::runtime_error("can't compress a batch");
    }
    return result;
}

} // namespace logwatcher
