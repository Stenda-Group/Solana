cmake_minimum_required(VERSION 3.21)
project(SolanaPresence CXX)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded")  # no VC++ redistributable needed
set(VICEHOOK ${CMAKE_CURRENT_SOURCE_DIR}/../external/vicehook)

# The hero played, for the Discord card (app\Presence.cs reads what it writes).
add_library(SolanaPresence SHARED SolanaPresence.cpp)
set_target_properties(SolanaPresence PROPERTIES SUFFIX ".asi")
target_include_directories(SolanaPresence PRIVATE ${VICEHOOK}/sdk/inc)
target_link_libraries(SolanaPresence PRIVATE ${VICEHOOK}/build/ViceHook.lib)
target_compile_definitions(SolanaPresence PRIVATE NOMINMAX WIN32_LEAN_AND_MEAN _CRT_SECURE_NO_WARNINGS)
target_compile_options(SolanaPresence PRIVATE /W4 /utf-8 /EHsc)

# LarpMoreBetter 0.9's interface over an ultrawide screen; its check maps a real larp.exe (not run by default).
add_library(SolanaWide SHARED SolanaWide.cpp)
set_target_properties(SolanaWide PROPERTIES SUFFIX ".asi")
add_executable(SolanaWide_test EXCLUDE_FROM_ALL SolanaWide_test.cpp)
foreach(t SolanaWide SolanaWide_test)
    target_compile_definitions(${t} PRIVATE NOMINMAX WIN32_LEAN_AND_MEAN _CRT_SECURE_NO_WARNINGS UNICODE _UNICODE)
    target_compile_options(${t} PRIVATE /W4 /utf-8 /EHsc)
endforeach()
