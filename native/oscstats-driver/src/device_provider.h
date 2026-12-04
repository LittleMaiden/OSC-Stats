#pragma once

#include <Windows.h>
#include <chrono>
#include <cstdint>
#include <mutex>
#include <thread>
#include "openvr_driver.h"

class OscStatsDeviceProvider : public vr::IServerTrackedDeviceProvider
{
public:
    vr::EVRInitError Init(vr::IVRDriverContext* context) override;
    const char* const* GetInterfaceVersions() override;
    void RunFrame() override;
    bool ShouldBlockStandbyMode() override { return false; }
    void EnterStandby() override {}
    void LeaveStandby() override {}
    void Cleanup() override;

private:
    struct ControllerSample
    {
        double position[3]{};
        double rotation[3][3]{};
        bool valid = false;
        uint64_t trackingGeneration = 0;
    };

    void ControlThread();
    void ServeDrag(HANDLE pipe, HANDLE ioEvent);

    HANDLE stopEvent = nullptr;
    std::thread controlThread;
    std::mutex sampleMutex;
    ControllerSample samples[vr::k_unMaxTrackedDeviceCount]{};
    std::chrono::steady_clock::time_point sampledAt{};
};
