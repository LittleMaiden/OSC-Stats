cmake_minimum_required(VERSION 3.20)
project(oscstats_driver LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

if(NOT OPENVR_SDK)
    set(OPENVR_SDK "$ENV{OPENVR_SDK}" CACHE PATH "OpenVR SDK root")
endif()
if(NOT OPENVR_SDK)
    set(OPENVR_SDK "${CMAKE_BINARY_DIR}/openvr")
    set(header "${OPENVR_SDK}/headers/openvr_driver.h")
    set(header_sha "1036efe998d63e82d1d3db2b32a2f58df4a8eeaf5280f50aaf28220ff60a40ab")
    if(EXISTS "${header}")
        file(SHA256 "${header}" cached_sha)
    endif()
    if(NOT cached_sha STREQUAL header_sha)
        file(MAKE_DIRECTORY "${OPENVR_SDK}/headers")
        file(DOWNLOAD
            "https://raw.githubusercontent.com/ValveSoftware/openvr/0924064316de3effbcd1acf1e309182a2deb1c05/headers/openvr_driver.h"
            "${header}"
            EXPECTED_HASH "SHA256=${header_sha}"
            TLS_VERIFY ON
        )
    endif()
endif()

add_library(driver_oscstats SHARED
    src/hmd_driver_factory.cpp
    src/device_provider.cpp
    src/device_provider.h
)

target_include_directories(driver_oscstats PRIVATE
    "${OPENVR_SDK}/headers"
)

target_compile_definitions(driver_oscstats PRIVATE WIN32_LEAN_AND_MEAN NOMINMAX)
set_property(TARGET driver_oscstats PROPERTY MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

install(TARGETS driver_oscstats RUNTIME DESTINATION bin/win64)
install(FILES oscstats/driver.vrdrivermanifest DESTINATION .)
