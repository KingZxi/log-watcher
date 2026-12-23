#include "logwatcher/line_reader.hpp"

#include "logwatcher/utf8.hpp"

#include <algorithm>
#include <utility>

namespace logwatcher {

namespace {

constexpr std::size_t kBytesAtOnce = 64 * 1024;
constexpr std::string_view kByteOrderMark = "\uFEFF";

} // namespace

std::optional<Line> LineReader::next(const LogFile& file)
{
    while (true) {
        const auto rest = std::string_view(buffer_).substr(used_);
        const auto line_ending = rest.find('\n');
        add(rest.substr(0, line_ending));

        if (line_ending != std::string_view::npos) {
            used_ += line_ending + 1;
            return take(position_ - (buffer_.size() - used_));
        }

        std::string piece(kBytesAtOnce, '\0');
        piece.resize(file.read(position_, piece));
        buffer_ = std::move(piece);
        used_ = 0;
        position_ += buffer_.size();
        if (buffer_.empty()) {
            return std::nullopt;
        }
    }
}

std::optional<Line> LineReader::finish()
{
    if (start_ == position_) {
        return std::nullopt;
    }
    return take(position_);
}

void LineReader::add(std::string_view part)
{
    // If an app keeps its place in a log file that was emptied, the file starts with a gap of
    // zeros, which can be as long as the file used to be. They're never part of the text.
    while (!part.empty()) {
        const auto piece = part.substr(0, part.find('\0'));
        length_ += piece.size();
        text_ += piece.substr(0, kMaxLineLength - text_.size());

        part.remove_prefix(piece.size());
        part.remove_prefix(std::min(part.find_first_not_of('\0'), part.size()));
    }
}

Line LineReader::take(std::uint64_t end)
{
    if (text_.ends_with('\r')) {
        text_.pop_back();
        --length_;
    }
    if (start_ == 0 && text_.starts_with(kByteOrderMark)) {
        text_.erase(0, kByteOrderMark.size());
        length_ -= kByteOrderMark.size();
    }

    start_ = end;
    return {.text = to_valid_utf8(std::exchange(text_, {})),
            .end = end,
            .length = std::exchange(length_, 0)};
}

} // namespace logwatcher
