#include "logwatcher/cli.hpp"

#include <gtest/gtest.h>

using logwatcher::parse_cli;

TEST(ParseCli, UsesDefaultsWithNoArguments)
{
    std::string error;
    const auto options = parse_cli({}, error);

    ASSERT_TRUE(options.has_value());
    EXPECT_EQ(options->config_path, "logwatcher.yaml");
    EXPECT_FALSE(options->show_version);
    EXPECT_FALSE(options->show_help);
}

TEST(ParseCli, ReadsConfigPath)
{
    std::string error;
    const auto options = parse_cli({"--config", "/etc/logwatcher/agent.yaml"}, error);

    ASSERT_TRUE(options.has_value());
    EXPECT_EQ(options->config_path, "/etc/logwatcher/agent.yaml");
}

TEST(ParseCli, AcceptsShortFlags)
{
    std::string error;
    const auto options = parse_cli({"-c", "agent.yaml", "-v"}, error);

    ASSERT_TRUE(options.has_value());
    EXPECT_EQ(options->config_path, "agent.yaml");
    EXPECT_TRUE(options->show_version);
}

TEST(ParseCli, FailsWhenConfigValueIsMissing)
{
    std::string error;
    const auto options = parse_cli({"--config"}, error);

    EXPECT_FALSE(options.has_value());
    EXPECT_EQ(error, "missing value for --config");
}

TEST(ParseCli, FailsOnUnknownArgument)
{
    std::string error;
    const auto options = parse_cli({"--nope"}, error);

    EXPECT_FALSE(options.has_value());
    EXPECT_EQ(error, "unknown argument: --nope");
}
