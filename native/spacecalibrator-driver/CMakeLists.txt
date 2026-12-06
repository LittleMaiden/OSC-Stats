# pushrax's OpenVR-SpaceCalibrator driver (MIT), extended to protocol 4 for OSC Stats. Build with build-driver.bat.
cmake_minimum_required(VERSION 3.20)
project(spacecalibrator_driver LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

add_library(driver_01spacecalibrator SHARED
    src/dllmain.cpp
    src/Hooking.cpp
    src/InterfaceHookInjector.cpp
    src/IPCServer.cpp
    src/Logging.cpp
    src/OpenVR-SpaceCalibratorDriver.cpp
    src/ServerTrackedDeviceProvider.cpp
)

target_include_directories(driver_01spacecalibrator PRIVATE lib/openvr lib/MinHook/include)
target_compile_definitions(driver_01spacecalibrator PRIVATE NDEBUG _WINDOWS _USRDLL OPENVRSPACECALIBRATORDRIVER_EXPORTS NOMINMAX)
target_link_libraries(driver_01spacecalibrator PRIVATE "${CMAKE_SOURCE_DIR}/lib/MinHook/lib/libMinHook-x64-v141-md.lib")
# static C++ runtime: nothing to install, and no clash with the runtime DLLs SteamVR loads.
# (The prebuilt MinHook library asks for the DLL runtime; it only needs memcpy / memset, which the static one has.)
set_property(TARGET driver_01spacecalibrator PROPERTY MSVC_RUNTIME_LIBRARY "MultiThreaded")
target_link_options(driver_01spacecalibrator PRIVATE /NODEFAULTLIB:msvcrt.lib)
