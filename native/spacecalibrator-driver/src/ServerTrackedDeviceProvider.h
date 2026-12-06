#pragma once

#include "IPCServer.h"

#include <openvr_driver.h>
#include <mutex>

class ServerTrackedDeviceProvider : public vr::IServerTrackedDeviceProvider
{
public:
	////// Start vr::IServerTrackedDeviceProvider functions

	/** initializes the driver. This will be called before any other methods are called. */
	virtual vr::EVRInitError Init(vr::IVRDriverContext *pDriverContext) override;

	/** cleans up the driver right before it is unloaded */
	virtual void Cleanup() override;

	/** Returns the version of the ITrackedDeviceServerDriver interface used by this driver */
	virtual const char * const *GetInterfaceVersions() { return vr::k_InterfaceVersions; }

	/** Allows the driver do to some work in the main loop of the server. */
	virtual void RunFrame() { }

	/** Returns true if the driver wants to block Standby mode. */
	virtual bool ShouldBlockStandbyMode() { return false; }

	/** Called when the system is entering Standby mode. The driver should switch itself into whatever sort of low-power
	* state it has. */
	virtual void EnterStandby() { }

	/** Called when the system is leaving Standby mode. The driver should switch itself back to
	full operation. */
	virtual void LeaveStandby() { }

	////// End vr::IServerTrackedDeviceProvider functions

	ServerTrackedDeviceProvider() : server(this) { }
	void SetDeviceTransform(const protocol::SetDeviceTransform &newTransform);
	bool HandleDevicePoseUpdated(uint32_t openVRID, vr::DriverPose_t &pose);

private:
	IPCServer server;
	std::mutex lock;

	// OSC Stats: raw poses for the app (protocol 4)
	HANDLE poseMapping = nullptr;
	protocol::PoseMemory *poseMemory = nullptr;
	void OpenPoseMemory();
	void ClosePoseMemory();
	void PublishRawPose(uint32_t openVRID, const vr::DriverPose_t &pose);

	struct DeviceTransform
	{
		bool enabled = false;
		bool quash = false;
		vr::HmdVector3d_t translation;
		vr::HmdQuaternion_t rotation;
		double scale;

		// OSC Stats: lerp blends translation / rotation / scale toward these
		bool lerping = false;
		vr::HmdVector3d_t targetTranslation;
		vr::HmdQuaternion_t targetRotation;
		double targetScale;
		LARGE_INTEGER lastStep;
	};

	DeviceTransform transforms[vr::k_unMaxTrackedDeviceCount];
	LARGE_INTEGER frequency;
};
