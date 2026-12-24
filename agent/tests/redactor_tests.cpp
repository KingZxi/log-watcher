#include "logwatcher/redactor.hpp"

#include <gtest/gtest.h>

#include <ostream>

namespace logwatcher {

namespace {

using nlohmann::json;

struct Example {
    std::string text;
    std::string expected;

    friend void PrintTo(const Example& example, std::ostream* out) { *out << example.text; }
};

std::string redact(std::string text)
{
    Entry entry{.message = std::move(text)};
    Redactor().redact(entry);
    return entry.message;
}

class RedactorTest : public ::testing::TestWithParam<Example> {};

} // namespace

TEST_P(RedactorTest, Redacts)
{
    EXPECT_EQ(redact(GetParam().text), GetParam().expected);
}

INSTANTIATE_TEST_SUITE_P(
    Emails, RedactorTest,
    ::testing::Values(Example{"Sent to ada.lovelace+shop@mail.example.com, again",
                              "Sent to [email], again"},
                      Example{"<zoë@example.com> and b@example.org", "<[email]> and [email]"},
                      Example{"Installed react@19.2.0", "Installed react@19.2.0"},
                      Example{"root@localhost logged in", "root@localhost logged in"}));

INSTANTIATE_TEST_SUITE_P(
    Secrets, RedactorTest,
    ::testing::Values(
        Example{"password=hunter2 user=ada", "password=[redacted] user=ada"},
        Example{"Host=db;Password=hunter2;Port=5432", "Host=db;Password=[redacted];Port=5432"},
        Example{"PWD: 'two words', next", "PWD: [redacted], next"},
        Example{R"({"password":"with \" quote","id":7})", R"({"password":[redacted],"id":7})"},
        Example{R"("{\"token\":\"abc\",\"id\":7}")", R"("{\"token\":[redacted],\"id\":7}")"},
        Example{R"({"client_secret": "the line ends her)", R"({"client_secret": [redacted])"},
        Example{"GET /orders?api_key=abc&page=2", "GET /orders?api_key=[redacted]&page=2"},
        Example{"X-Api-Key: abc", "X-Api-Key: [redacted]"},
        Example{"Used 500 tokens: 300 in, 200 out", "Used 500 tokens: 300 in, 200 out"},
        Example{"The password is wrong", "The password is wrong"}));

INSTANTIATE_TEST_SUITE_P(
    Tokens, RedactorTest,
    ::testing::Values(
        Example{"Authorization: Basic dXNlcjpwYXNz", "Authorization: [redacted]"},
        Example{R"({"Cookie":"a=1; b=2","id":7})", R"({"Cookie":"[redacted]","id":7})"},
        Example{"Using bearer 7f9c2ba4e88f827d now", "Using bearer [redacted] now"},
        Example{"Bearer was not authenticated", "Bearer was not authenticated"},
        Example{"Got eyJhbGciOiJub25lIn0.eyJzdWIiOiI3In0.c2ln back", "Got [redacted] back"},
        Example{"Key lw_0123456789abcdefghij is revoked", "Key [redacted] is revoked"},
        Example{"Connecting to postgres://shop:hunter2@db:5432/shop",
                "Connecting to postgres://shop:[redacted]@db:5432/shop"}));

TEST(Redactor, ChecksAttributesAndTheirNames)
{
    Entry entry{.message = "Signed in"};
    entry.attributes = json::parse(R"({
        "user": { "email": "ada@example.com", "accessToken": "abc", "Password": 1234 },
        "to": ["b@example.org", 7],
        "ada@example.com": true,
        "tokens": 12
    })");

    Redactor().redact(entry);

    EXPECT_EQ(entry.message, "Signed in");
    EXPECT_EQ(entry.attributes, json::parse(R"({
        "user": { "email": "[email]", "accessToken": "[redacted]", "Password": "[redacted]" },
        "to": ["[email]", 7],
        "[email]": true,
        "tokens": 12
    })"));
}

TEST(Redactor, UsesExtraPatterns)
{
    std::vector<Pattern> patterns;
    patterns.emplace_back(R"(\b\d{4} \d{4} \d{4} \d{4}\b)");
    Entry entry{.message = "Paid with 1234 5678 1234 5678 by ada@example.com"};

    Redactor(std::move(patterns)).redact(entry);

    EXPECT_EQ(entry.message, "Paid with [redacted] by [email]");
}

TEST(Redactor, RemovesWhatItCannotCheck)
{
    std::vector<Pattern> patterns;
    patterns.emplace_back("^(a+)+$");
    Entry entry{.message = std::string(100, 'a') + "b"};

    Redactor(std::move(patterns)).redact(entry);

    EXPECT_EQ(entry.message, "[redacted, because it took too long to check]");
}

TEST(Redactor, LongLinesAreNoProblem)
{
    const std::string letters(128 * 1024, 'a');
    std::string words;
    while (words.size() < letters.size()) {
        words += "token-secret.a@";
    }

    EXPECT_EQ(redact(letters), letters);
    EXPECT_EQ(redact(words), words);
}

} // namespace logwatcher
