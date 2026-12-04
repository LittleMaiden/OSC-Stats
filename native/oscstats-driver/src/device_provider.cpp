#include "device_provider.h"

#include <algorithm>
#include <cmath>

namespace
{
using Clock = std::chrono::steady_clock;

constexpr wchar_t pipeName[] = LR"(\\.\pipe\OscStatsSpaceDrag)";
constexpr uint32_t protocolVersion = 2;
constexpr auto sampleTimeout = std::chrono::milliseconds(100);

struct DragRequest
{
    uint32_t version;
    uint32_t device;
    double sensitivity;
    double controllerToRoomRaw[3][3];
};

struct DragResponse
{
    uint32_t version = protocolVersion;
    uint32_t tracking = 0;
    double delta[3]{};
};

static_assert(sizeof(DragRequest) == 88 && sizeof(DragResponse) == 32);

template<class Operation>
bool PipeIo(HANDLE pipe, HANDLE ioEvent, HANDLE stopEvent, DWORD size, Operation operation)
{
    ResetEvent(ioEvent);
    OVERLAPPED overlapped{};
    overlapped.hEvent = ioEvent;
    DWORD transferred = 0;
    if (!operation(overlapped, transferred))
    {
        if (GetLastError() != ERROR_IO_PENDING)
            return false;

        HANDLE events[] = { stopEvent, ioEvent };
        if (WaitForMultipleObjects(2, events, FALSE, INFINITE) != WAIT_OBJECT_0 + 1)
        {
            CancelIoEx(pipe, &overlapped);
            GetOverlappedResult(pipe, &overlapped, &transferred, TRUE);
            return false;
        }
        if (!GetOverlappedResult(pipe, &overlapped, &transferred, FALSE))
            return false;
    }
    return size == 0 || transferred == size;
}
}

vr::EVRInitError OscStatsDeviceProvider::Init(vr::IVRDriverContext* context)
{
    VR_INIT_SERVER_DRIVER_CONTEXT(context);
    stopEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (!stopEvent)
    {
        VR_CLEANUP_SERVER_DRIVER_CONTEXT();
        return vr::VRInitError_Driver_Failed;
    }
    try
    {
        controlThread = std::thread(&OscStatsDeviceProvider::ControlThread, this);
    }
    catch (...)
    {
        Cleanup();
        return vr::VRInitError_Driver_Failed;
    }
    return vr::VRInitError_None;
}

void OscStatsDeviceProvider::ControlThread()
{
    HANDLE ioEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (!ioEvent) return;

    while (WaitForSingleObject(stopEvent, 0) == WAIT_TIMEOUT)
    {
        HANDLE pipe = CreateNamedPipeW(pipeName, PIPE_ACCESS_DUPLEX | FILE_FLAG_OVERLAPPED,
            PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE | PIPE_REJECT_REMOTE_CLIENTS, 1, 256, 256, 0, nullptr);
        if (pipe == INVALID_HANDLE_VALUE)
        {
            WaitForSingleObject(stopEvent, 500);
            continue;
        }

        bool connected = PipeIo(pipe, ioEvent, stopEvent, 0, [&](OVERLAPPED& io, DWORD&) {
            return ConnectNamedPipe(pipe, &io) || GetLastError() == ERROR_PIPE_CONNECTED;
        });
        if (connected) ServeDrag(pipe, ioEvent);
        CloseHandle(pipe);
    }
    CloseHandle(ioEvent);
}

void OscStatsDeviceProvider::ServeDrag(HANDLE pipe, HANDLE ioEvent)
{
    uint32_t lastDevice = vr::k_unTrackedDeviceIndexInvalid;
    ControllerSample previous;
    auto lastRequest = Clock::time_point{};

    while (WaitForSingleObject(stopEvent, 0) == WAIT_TIMEOUT)
    {
        DragRequest request{};
        if (!PipeIo(pipe, ioEvent, stopEvent, sizeof(request), [&](OVERLAPPED& io, DWORD& count) {
            return ReadFile(pipe, &request, sizeof(request), &count, &io);
        })) return;

        DragResponse response;
        ControllerSample sample;
        const auto now = Clock::now();
        if (request.version == protocolVersion && request.device > vr::k_unTrackedDeviceIndex_Hmd &&
            request.device < vr::k_unMaxTrackedDeviceCount && std::isfinite(request.sensitivity))
        {
            bool validBasis = true;
            for (const auto& row : request.controllerToRoomRaw)
                for (double component : row)
                    validBasis = validBasis && std::isfinite(component) && std::abs(component) <= 1.01;
            if (validBasis)
            {
                std::lock_guard<std::mutex> lock(sampleMutex);
                if (now - sampledAt <= sampleTimeout)
                    sample = samples[request.device];
            }
        }

        response.tracking = sample.valid ? 1 : 0;
        if (sample.valid && previous.valid && request.device == lastDevice &&
            sample.trackingGeneration == previous.trackingGeneration && now - lastRequest <= sampleTimeout)
        {
            double displacement[3];
            for (int axis = 0; axis < 3; ++axis)
                displacement[axis] = sample.position[axis] - previous.position[axis];
            // Re-anchor after a discontinuous tracking correction.
            if (std::hypot(displacement[0], displacement[1], displacement[2]) <= 0.5)
            {
                const double sensitivity = std::clamp(request.sensitivity, 0.1, 12.0);
                // Controllers on another driver can have a different raw coordinate system.
                // Convert the delta through the controller's axes into the room's raw axes.
                double local[3]{};
                for (int axis = 0; axis < 3; ++axis)
                    for (int row = 0; row < 3; ++row)
                        local[axis] += sample.rotation[row][axis] * displacement[row];
                for (int row = 0; row < 3; ++row)
                    for (int axis = 0; axis < 3; ++axis)
                        response.delta[row] += request.controllerToRoomRaw[row][axis] * local[axis] * sensitivity;
            }
        }
        previous = sample;
        lastDevice = request.device;
        lastRequest = now;

        if (!PipeIo(pipe, ioEvent, stopEvent, sizeof(response), [&](OVERLAPPED& io, DWORD& count) {
            return WriteFile(pipe, &response, sizeof(response), &count, &io);
        })) return;
    }
}

const char* const* OscStatsDeviceProvider::GetInterfaceVersions()
{
    return vr::k_InterfaceVersions;
}

void OscStatsDeviceProvider::RunFrame()
{
    vr::TrackedDevicePose_t raw[vr::k_unMaxTrackedDeviceCount]{};
    vr::VRServerDriverHost()->GetRawTrackedDevicePoses(0.0f, raw, vr::k_unMaxTrackedDeviceCount);

    std::lock_guard<std::mutex> lock(sampleMutex);
    for (uint32_t id = 1; id < vr::k_unMaxTrackedDeviceCount; ++id)
    {
        ControllerSample& sample = samples[id];
        const auto& pose = raw[id];
        bool valid = pose.bDeviceIsConnected && pose.bPoseIsValid && pose.eTrackingResult == vr::TrackingResult_Running_OK;
        for (int axis = 0; axis < 3; ++axis)
        {
            sample.position[axis] = pose.mDeviceToAbsoluteTracking.m[axis][3];
            valid = valid && std::isfinite(sample.position[axis]);
            for (int column = 0; column < 3; ++column)
            {
                sample.rotation[axis][column] = pose.mDeviceToAbsoluteTracking.m[axis][column];
                valid = valid && std::isfinite(sample.rotation[axis][column]);
            }
        }
        if (sample.valid && !valid) ++sample.trackingGeneration;
        sample.valid = valid;
    }
    sampledAt = Clock::now();
}

void OscStatsDeviceProvider::Cleanup()
{
    if (stopEvent) SetEvent(stopEvent);
    if (controlThread.joinable()) controlThread.join();
    if (stopEvent) CloseHandle(stopEvent);
    stopEvent = nullptr;
    VR_CLEANUP_SERVER_DRIVER_CONTEXT();
}
