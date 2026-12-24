cmake_minimum_required(VERSION 3.25)

project(logwatcher_agent
    VERSION 0.1.0
    DESCRIPTION "Log Watcher agent: tails log files and ships them to the ingestion API"
    LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
set(CMAKE_EXPORT_COMPILE_COMMANDS ON)

option(LOGWATCHER_BUILD_TESTS "Build the agent unit tests" ON)
option(LOGWATCHER_SANITIZERS "Build with AddressSanitizer and UBSan" OFF)

if(MSVC)
    set(LOGWATCHER_WARNINGS /W4 /permissive-)
    # Text in the code is UTF-8, as it already is for the other compilers
    add_compile_options(/utf-8)
else()
    set(LOGWATCHER_WARNINGS -Wall -Wextra -Wpedantic -Wshadow -Wconversion)
endif()

if(LOGWATCHER_SANITIZERS AND NOT MSVC)
    add_compile_options(-fsanitize=address,undefined -fno-omit-frame-pointer)
    add_link_options(-fsanitize=address,undefined)
endif()

configure_file(src/version.hpp.in ${CMAKE_CURRENT_BINARY_DIR}/generated/logwatcher/version.hpp @ONLY)

find_package(CURL 7.85 REQUIRED)
find_package(ZLIB REQUIRED)
find_package(nlohmann_json 3.11 REQUIRED)
if(WIN32)
    find_package(PCRE2 CONFIG REQUIRED COMPONENTS 8BIT)
    set(LOGWATCHER_PCRE2 PCRE2::8BIT)
else()
    # Debian and Ubuntu leave out the CMake package
    find_package(PkgConfig REQUIRED)
    pkg_check_modules(PCRE2 REQUIRED IMPORTED_TARGET libpcre2-8)
    set(LOGWATCHER_PCRE2 PkgConfig::PCRE2)
endif()

if(WIN32)
    set(LOGWATCHER_SYSTEM windows)
else()
    set(LOGWATCHER_SYSTEM posix)
endif()

add_library(agent_core
    src/api_client.cpp
    src/cli.cpp
    src/config.cpp
    src/gzip.cpp
    src/line_parser.cpp
    src/line_reader.cpp
    src/log.cpp
    src/log_file.cpp
    src/log_file_${LOGWATCHER_SYSTEM}.cpp
    src/log_follower.cpp
    src/log_shipper.cpp
    src/pattern.cpp
    src/redactor.cpp
    src/replace_file_${LOGWATCHER_SYSTEM}.cpp
    src/state_file.cpp
    src/timestamp.cpp
    src/utf8.cpp)
target_include_directories(agent_core PUBLIC
    include
    ${CMAKE_CURRENT_BINARY_DIR}/generated)
target_link_libraries(agent_core
    PUBLIC nlohmann_json::nlohmann_json
    PRIVATE CURL::libcurl ZLIB::ZLIB ${LOGWATCHER_PCRE2})
target_compile_options(agent_core PRIVATE ${LOGWATCHER_WARNINGS})
if(WIN32)
    target_compile_definitions(agent_core PRIVATE
        # Keeps windows.h from adding what isn't needed, such as macros called min and max
        NOMINMAX WIN32_LEAN_AND_MEAN
        # Visual Studio warns about standard functions like getenv
        _CRT_SECURE_NO_WARNINGS)
endif()

add_executable(logwatcher-agent src/main.cpp)
target_link_libraries(logwatcher-agent PRIVATE agent_core)
target_compile_options(logwatcher-agent PRIVATE ${LOGWATCHER_WARNINGS})
install(TARGETS logwatcher-agent)

if(LOGWATCHER_BUILD_TESTS)
    enable_testing()
    add_subdirectory(tests)
endif()
