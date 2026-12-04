#include <cstring>
#include "device_provider.h"
#include "openvr_driver.h"

#if defined(_WIN32)
#define OSCSTATS_DRIVER_EXPORT extern "C" __declspec(dllexport)
#else
#define OSCSTATS_DRIVER_EXPORT extern "C" __attribute__((visibility("default")))
#endif

static OscStatsDeviceProvider provider;

OSCSTATS_DRIVER_EXPORT void* HmdDriverFactory(const char* interfaceName, int* returnCode)
{
    if (0 == std::strcmp(vr::IServerTrackedDeviceProvider_Version, interfaceName))
        return &provider;

    if (returnCode)
        *returnCode = vr::VRInitError_Init_InterfaceNotFound;
    return nullptr;
}
