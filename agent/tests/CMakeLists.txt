include(FetchContent)

# Use an installed GoogleTest if there is one, otherwise download it.
FetchContent_Declare(
    googletest
    GIT_REPOSITORY https://github.com/google/googletest.git
    GIT_TAG 063de7e9578f82b369302001269680b4b1553359 # v1.18.0
    FIND_PACKAGE_ARGS NAMES GTest)
set(gtest_force_shared_crt ON CACHE BOOL "" FORCE)
set(INSTALL_GTEST OFF CACHE BOOL "" FORCE)
FetchContent_MakeAvailable(googletest)

# A web server that takes the place of the API. It only needs zlib, to unzip what the agent sends.
FetchContent_Declare(
    httplib
    GIT_REPOSITORY https://github.com/yhirose/cpp-httplib.git
    GIT_TAG 573302761d94ac186b892938e112fec4e337f6da) # v0.72.0
foreach(library IN ITEMS OPENSSL BROTLI ZSTD)
    set(HTTPLIB_USE_${library}_IF_AVAILABLE OFF)
endforeach()
set(HTTPLIB_REQUIRE_ZLIB ON)
FetchContent_MakeAvailable(httplib)

add_executable(agent_tests
    api_client_tests.cpp
    cli_tests.cpp
    config_tests.cpp
    line_parser_tests.cpp
    line_reader_tests.cpp
    log_file_tests.cpp
    log_follower_tests.cpp
    log_shipper_tests.cpp
    pattern_tests.cpp
    redactor_tests.cpp
    state_file_tests.cpp
    timestamp_tests.cpp
    utf8_tests.cpp)
target_link_libraries(agent_tests PRIVATE agent_core GTest::gtest_main httplib::httplib)

include(GoogleTest)
gtest_discover_tests(agent_tests)
