include(FetchContent)

# Use an installed GoogleTest if there is one, otherwise download it.
FetchContent_Declare(
    googletest
    URL https://github.com/google/googletest/archive/refs/tags/v1.15.2.tar.gz
    DOWNLOAD_EXTRACT_TIMESTAMP TRUE
    FIND_PACKAGE_ARGS NAMES GTest)
set(gtest_force_shared_crt ON CACHE BOOL "" FORCE)
set(INSTALL_GTEST OFF CACHE BOOL "" FORCE)
FetchContent_MakeAvailable(googletest)

add_executable(agent_tests
    cli_tests.cpp)
target_link_libraries(agent_tests PRIVATE agent_core GTest::gtest_main)

include(GoogleTest)
gtest_discover_tests(agent_tests)
