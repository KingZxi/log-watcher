#include "logwatcher/config.hpp"

#include "temporary_directory.hpp"

#include <gtest/gtest.h>

#include <cstdlib>

namespace logwatcher {

namespace {

using testing::append;
using testing::TemporaryDirectory;

class ConfigTest : public ::testing::Test {
protected:
    Config read(std::string_view text) const
    {
        std::filesystem::remove(directory_ / "logwatcher.json");
        append(directory_ / "logwatcher.json", text);
        return read_config(directory_ / "logwatcher.json");
    }

    std::string read_error(std::string_view text) const
    {
        try {
            read(text);
        } catch (const ConfigError& error) {
            return error.what();
        }
        return "no error";
    }

    TemporaryDirectory directory_;
};

} // namespace

TEST_F(ConfigTest, ReadsEverySetting)
{
    const auto config = read(R"({
        // Comments are fine
        "url": "http://localhost:5164",
        "host": "laptop",
        "stateDirectory": "state",
        "logs": [
            { "path": "shop/app-*.log", "key": "lw_one" },
            { "path": "café.log", "key": "lw_two", "pattern": "^(?<level>\\w+) (?<message>.*)$" }
        ],
        "redact": ["customer \\d+"]
    })");

    EXPECT_EQ(config.url, "http://localhost:5164");
    EXPECT_EQ(config.host, "laptop");
    EXPECT_EQ(config.state_directory, directory_ / "state");
    ASSERT_EQ(config.logs.size(), 2);
    EXPECT_EQ(config.logs[0].path, directory_ / "shop/app-*.log");
    EXPECT_EQ(config.logs[0].key, "lw_one");
    EXPECT_FALSE(config.logs[0].pattern);
    EXPECT_EQ(config.logs[1].path, directory_ / std::filesystem::path(u8"café.log"));
    ASSERT_TRUE(config.logs[1].pattern);
    EXPECT_TRUE(config.logs[1].pattern->match("INFO Coffee is ready"));
    ASSERT_EQ(config.redact.size(), 1);
    EXPECT_TRUE(config.redact[0].match("Hello customer 7"));
}

TEST_F(ConfigTest, KeyCanComeFromTheEnvironment)
{
#ifdef _WIN32
    _putenv_s("LOGWATCHER_TEST_KEY", "lw_secret");
#else
    setenv("LOGWATCHER_TEST_KEY", "lw_secret", 1);
#endif

    const auto config = read(R"({ "url": "http://localhost", "host": "laptop",
        "stateDirectory": "state", "logs": [{ "path": "a.log", "key": "$LOGWATCHER_TEST_KEY" }] })");

    EXPECT_EQ(config.logs.at(0).key, "lw_secret");
}

TEST_F(ConfigTest, KeyCanComeFromAFile)
{
    const std::string text = R"({ "url": "http://localhost", "host": "laptop",
        "stateDirectory": "state", "logs": [{ "path": "a.log", "keyFile": "shop.key" }] })";
    EXPECT_NE(read_error(text).find("there's no key in "), std::string::npos);

    append(directory_ / "shop.key", "lw_secret\r\n");

    EXPECT_EQ(read(text).logs.at(0).key, "lw_secret");

    std::filesystem::remove(directory_ / "shop.key");
    append(directory_ / "shop.key", "lw_secret \n");
    EXPECT_NE(read_error(text).find("there's a space"), std::string::npos);
}

TEST_F(ConfigTest, SaysWhatIsMissing)
{
    EXPECT_EQ(read_error("{}"), "\"url\" is missing");
    EXPECT_EQ(read_error(R"({ "url": "localhost:5164" })"),
              "\"url\" has to start with http:// or https://");
}

TEST_F(ConfigTest, SaysWhichLogIsWrong)
{
    const std::string start = R"({ "url": "http://localhost", "host": "laptop",
        "stateDirectory": "state", "logs": )";

    EXPECT_EQ(read_error(start + "[] }"), "\"logs\" has to be a list with at least one log");
}

TEST_F(ConfigTest, ReadsWhatToRedact)
{
    const std::string start = R"({ "url": "http://localhost", "host": "laptop",
        "stateDirectory": "state", "logs": [{ "path": "a.log", "key": "lw_one" }], "redact": )";

    EXPECT_EQ(read_error(start + R"("a" })"), "\"redact\" has to be a list");
    EXPECT_EQ(read_error(start + R"(["a", 1] })"), "redact[1] has to be a text");
    EXPECT_EQ(read_error(start + R"(["a", "b(c"] })"),
              "redact[1] can't be used: missing closing parenthesis at character 4");
}

TEST_F(ConfigTest, SaysWhereTheFileStopsBeingJson)
{
    const auto error = read_error("{\n  \"url\" \"http://localhost\"\n}");

    EXPECT_NE(error.find("line 2"), std::string::npos) << error;
}

TEST_F(ConfigTest, MissingFileIsAnError)
{
    EXPECT_THROW(read_config(directory_ / "missing.json"), ConfigError);
}

struct Mistake {
    std::string log;
    std::string error;

    friend void PrintTo(const Mistake& mistake, std::ostream* out) { *out << mistake.log; }
};

class ConfigMistakeTest : public ConfigTest, public ::testing::WithParamInterface<Mistake> {};

TEST_P(ConfigMistakeTest, IsExplained)
{
    EXPECT_EQ(
        read_error(R"({ "url": "http://localhost", "host": "laptop", "stateDirectory": "state",
                  "logs": [{ "path": "a.log", "key": "lw_one" }, )" +
                   GetParam().log + "] }"),
        "logs[1]: " + GetParam().error);
}

INSTANTIATE_TEST_SUITE_P(
    Logs, ConfigMistakeTest,
    ::testing::Values(
        Mistake{R"({ "path": "b.log" })", R"("key" is missing)"},
        Mistake{R"({ "path": 1, "key": "lw_one" })", R"("path" has to be a text)"},
        Mistake{R"({ "path": "", "key": "lw_one" })", R"("path" has to be a text)"},
        Mistake{R"({ "path": "b.log", "kye": "lw_one" })", R"(there's no setting called "kye")"},
        Mistake{R"({ "path": "b.log", "key": "lw_one", "pattern": "a(b" })",
                R"("pattern" can't be used: missing closing parenthesis at character 4)"},
        Mistake{R"("a.log")", "this has to be an object with settings"},
        Mistake{R"({ "path": "./a.log", "key": "lw_two" })", "this log is in the list twice"},
        Mistake{R"({ "path": "b.log", "key": "lw_two\n" })",
                "there's a space or a line ending in the key"},
        Mistake{R"({ "path": "b.log", "key": "lw_two", "keyFile": "shop.key" })",
                R"(there can't be a "key" and a "keyFile")"},
        Mistake{R"({ "path": "b.log", "key": "$LOGWATCHER_TEST_MISSING" })",
                "the environment variable LOGWATCHER_TEST_MISSING isn't set"}));

} // namespace logwatcher
