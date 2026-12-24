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

add_executable(agent_tests
    cli_tests.cpp
    config_tests.cpp
    line_parser_tests.cpp
    line_reader_tests.cpp
    log_file_tests.cpp
    log_follower_tests.cpp
    pattern_tests.cpp
    redactor_tests.cpp
    state_file_tests.cpp
    timestamp_tests.cpp
    utf8_tests.cpp)
target_link_libraries(agent_tests PRIVATE agent_core GTest::gtest_main)

include(GoogleTest)
gtest_discover_tests(agent_tests)
