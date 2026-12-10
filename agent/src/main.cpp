#include "logwatcher/cli.hpp"
#include "logwatcher/version.hpp"

#include <iostream>
#include <string>
#include <vector>

int main(int argc, char* argv[])
{
    const std::vector<std::string> args(argv + 1, argv + argc);

    std::string error;
    const auto options = logwatcher::parse_cli(args, error);
    if (!options) {
        std::cerr << "error: " << error << "\n\n" << logwatcher::usage();
        return 2;
    }

    if (options->show_help) {
        std::cout << logwatcher::usage();
        return 0;
    }

    if (options->show_version) {
        std::cout << "logwatcher-agent " << logwatcher::kVersion << '\n';
        return 0;
    }

    std::cout << "logwatcher-agent " << logwatcher::kVersion
              << " (config: " << options->config_path << ")\n"
              << "Tailing is not implemented yet.\n";
    return 0;
}
