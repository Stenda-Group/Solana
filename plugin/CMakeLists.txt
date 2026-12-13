cmake_minimum_required(VERSION 3.21)
project(LeonidaOnline CXX)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded")  # no VC++ redistributable needed
set(VICEHOOK ${CMAKE_CURRENT_SOURCE_DIR}/../external/vicehook)
add_library(LeonidaOnline SHARED LeonidaOnline.cpp)
set_target_properties(LeonidaOnline PROPERTIES SUFFIX ".asi")
target_include_directories(LeonidaOnline PRIVATE ${VICEHOOK}/sdk/inc)
target_link_libraries(LeonidaOnline PRIVATE ${VICEHOOK}/build/ViceHook.lib ws2_32)
target_compile_definitions(LeonidaOnline PRIVATE NOMINMAX WIN32_LEAN_AND_MEAN _CRT_SECURE_NO_WARNINGS)
target_compile_options(LeonidaOnline PRIVATE /W4 /utf-8 /EHsc)

# The self-check of rendezvous.h (STUN, addresses): tools\build-online.ps1 runs it.
add_executable(rendezvous_test rendezvous_test.cpp)
target_link_libraries(rendezvous_test PRIVATE ws2_32)
target_compile_definitions(rendezvous_test PRIVATE NOMINMAX WIN32_LEAN_AND_MEAN _CRT_SECURE_NO_WARNINGS)
target_compile_options(rendezvous_test PRIVATE /W4 /utf-8 /EHsc)
