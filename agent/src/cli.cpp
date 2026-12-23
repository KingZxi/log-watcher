#include "logwatcher/cli.hpp"

namespace logwatcher {

std::optional<CliOptions> parse_cli(const std::vector<std::string>& args, std::string& error)
{
    CliOptions options;

    auto next = args.begin();
    while (next != args.end()) {
        const std::string& arg = *next++;

        if (arg == "-h" || arg == "--help") {
            options.show_help = true;
        } else if (arg == "-v" || arg == "--version") {
            options.show_version = true;
        } else if (arg == "-c" || arg == "--config") {
            if (next == args.end()) {
                error = "missing value for " + arg;
                return std::nullopt;
            }
            options.config_path = *next++;
        } else {
            error = "unknown argument: " + arg;
            return std::nullopt;
        }
    }

    return options;
}

std::string usage()
{
    return "Usage: logwatcher-agent [options]\n"
           "\n"
           "Options:\n"
           "  -c, --config <path>  Config file (default: logwatcher.json)\n"
           "  -v, --version        Print the version and exit\n"
           "  -h, --help           Show this help\n";
}

} // namespace logwatcher
