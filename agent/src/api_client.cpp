#include "logwatcher/api_client.hpp"

#include "logwatcher/gzip.hpp"

#include <array>
#include <new>
#include <optional>
#include <stdexcept>

#include <curl/curl.h>
#include <nlohmann/json.hpp>

namespace logwatcher {

namespace {

using nlohmann::json;

constexpr long kConnectTimeout = 10; // seconds
constexpr long kTimeout = 30;

// A normal answer is a few hundred bytes
constexpr std::size_t kMaxAnswerLength = 64 * 1024;

// curl_global_init isn't safe to call from more than one thread, but a static variable is.
void start_curl()
{
    static const CURLcode result = curl_global_init(CURL_GLOBAL_DEFAULT);
    if (result != CURLE_OK) {
        throw std::runtime_error(std::string("can't start libcurl: ") + curl_easy_strerror(result));
    }
}

template <typename T> void set_option(CURL* handle, CURLoption option, T value)
{
    if (const auto result = curl_easy_setopt(handle, option, value); result != CURLE_OK) {
        throw std::runtime_error(std::string("can't set up libcurl: ") +
                                 curl_easy_strerror(result));
    }
}

std::size_t read_answer(char* data, std::size_t size, std::size_t count, void* target)
{
    auto& answer = *static_cast<std::string*>(target);
    if (answer.size() + size * count > kMaxAnswerLength) {
        return 0; // stops the request
    }
    answer.append(data, size * count);
    return size * count;
}

int check_progress(void* keep_waiting, curl_off_t, curl_off_t, curl_off_t, curl_off_t) noexcept
{
    // Anything but zero stops the request
    return (*static_cast<const std::function<bool()>*>(keep_waiting))() ? 0 : 1;
}

// The API explains a mistake in "detail", or only in "title" if there's nothing to add.
std::optional<std::string> read_problem(const std::string& body)
{
    constexpr bool kThrow = false;
    const auto problem = json::parse(body, nullptr, kThrow);
    if (problem.is_object()) {
        for (const auto* field : {"detail", "title"}) {
            const auto text = problem.find(field);
            if (text != problem.end() && text->is_string()) {
                return text->get<std::string>();
            }
        }
    }
    return std::nullopt;
}

bool says_saved(const std::string& body)
{
    constexpr bool kThrow = false;
    const auto answer = json::parse(body, nullptr, kThrow);
    return answer.is_object() && answer.contains("saved");
}

Answer read_result(long status, const std::string& body)
{
    // Another website can answer 200 as well, if the address is wrong
    if (status == 200) {
        return says_saved(body) ? Answer{.result = Answer::Result::kSaved}
                                : Answer{.problem = "the answer isn't from Log Watcher"};
    }

    const auto problem = read_problem(body);
    const auto description =
        "the answer is " + std::to_string(status) + (problem ? ": " + *problem : "");

    // Anything in between can also say 400, about something else than the lines in the batch
    if (status == 413 || (status == 400 && problem)) {
        return {.result = Answer::Result::kRefused, .problem = description};
    }
    return {.problem = description};
}

} // namespace

void ApiClient::Free::operator()(void* handle) const
{
    curl_easy_cleanup(handle);
}

void ApiClient::Free::operator()(curl_slist* headers) const
{
    curl_slist_free_all(headers);
}

ApiClient::ApiClient(const std::string& url, const std::string& key)
{
    start_curl();
    handle_.reset(curl_easy_init());
    if (handle_ == nullptr) {
        throw std::bad_alloc();
    }

    for (const auto& header :
         {"Authorization: Bearer " + key, std::string("Content-Type: application/json"),
          std::string("Content-Encoding: gzip"),
          // Without this, libcurl asks for permission first if the batch is large
          std::string("Expect:")}) {
        auto* longer = curl_slist_append(headers_.get(), header.c_str());
        if (longer == nullptr) {
            throw std::bad_alloc();
        }
        headers_.release();
        headers_.reset(longer);
    }

    auto* handle = handle_.get();
    set_option(handle, CURLOPT_URL,
               (url + (url.ends_with('/') ? "api/ingest" : "/api/ingest")).c_str());
    set_option(handle, CURLOPT_PROTOCOLS_STR, "http,https");
    set_option(handle, CURLOPT_HTTPHEADER, headers_.get());
    set_option(handle, CURLOPT_POST, 1L);
    set_option(handle, CURLOPT_CONNECTTIMEOUT, kConnectTimeout);
    set_option(handle, CURLOPT_TIMEOUT, kTimeout);
    set_option(handle, CURLOPT_WRITEFUNCTION, &read_answer);
    set_option(handle, CURLOPT_XFERINFOFUNCTION, &check_progress);
    set_option(handle, CURLOPT_NOPROGRESS, 0L);
    // Signals are for the whole process, so they don't mix with threads
    set_option(handle, CURLOPT_NOSIGNAL, 1L);
}

Answer ApiClient::send(std::string_view batch, const std::function<bool()>& keep_waiting)
{
    auto* handle = handle_.get();
    const auto zipped = gzip(batch);
    std::string body;
    std::array<char, CURL_ERROR_SIZE> error{};
    set_option(handle, CURLOPT_POSTFIELDS, zipped.data());
    set_option(handle, CURLOPT_POSTFIELDSIZE_LARGE, static_cast<curl_off_t>(zipped.size()));
    set_option(handle, CURLOPT_WRITEDATA, &body);
    set_option(handle, CURLOPT_XFERINFODATA, &keep_waiting);
    set_option(handle, CURLOPT_ERRORBUFFER, error.data());

    const auto result = curl_easy_perform(handle);
    set_option(handle, CURLOPT_ERRORBUFFER, nullptr);
    if (result != CURLE_OK) {
        return {.problem = error.front() != '\0' ? error.data() : curl_easy_strerror(result)};
    }

    long status = 0;
    curl_off_t retry_after = 0;
    curl_easy_getinfo(handle, CURLINFO_RESPONSE_CODE, &status);
    curl_easy_getinfo(handle, CURLINFO_RETRY_AFTER, &retry_after);
    auto answer = read_result(status, body);
    answer.retry_after = std::chrono::seconds(retry_after);
    return answer;
}

} // namespace logwatcher
