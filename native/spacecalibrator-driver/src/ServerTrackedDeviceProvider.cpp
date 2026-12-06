#include "ServerTrackedDeviceProvider.h"
#include "Logging.h"
#include "InterfaceHookInjector.h"

#include <cmath>

// the layout OSC Stats reads (src/Calibration.cs)
static_assert(sizeof(protocol::Request) == 88, "Request must be 88 bytes");
static_assert(sizeof(protocol::Response) == 8, "Response must be 8 bytes");
static_assert(sizeof(vr::DriverPose_t) == 280, "DriverPose_t must be 280 bytes");
static_assert(sizeof(protocol::PoseSample) == 296, "PoseSample must be 296 bytes");
static_assert(offsetof(protocol::PoseMemory, samples) == 8, "samples start after the index");

vr::EVRInitError ServerTrackedDeviceProvider::Init(vr::IVRDriverContext *pDriverContext)
{
	TRACE("ServerTrackedDeviceProvider::Init()");
	VR_INIT_SERVER_DRIVER_CONTEXT(pDriverContext);

	QueryPerformanceFrequency(&frequency);
	for (auto &tf : transforms)
	{
		tf = DeviceTransform();
		tf.translation = tf.targetTranslation = { 0, 0, 0 };
		tf.rotation = tf.targetRotation = { 1, 0, 0, 0 };
		tf.scale = tf.targetScale = 1.0;
		tf.lastStep.QuadPart = 0;
	}

	OpenPoseMemory();
	InjectHooks(this, pDriverContext);
	server.Run();

	return vr::VRInitError_None;
}

void ServerTrackedDeviceProvider::Cleanup()
{
	TRACE("ServerTrackedDeviceProvider::Cleanup()");
	server.Stop();
	DisableHooks();
	ClosePoseMemory();
	VR_CLEANUP_SERVER_DRIVER_CONTEXT();
}

void ServerTrackedDeviceProvider::OpenPoseMemory()
{
	const uint64_t size = sizeof(protocol::PoseMemory);
	poseMapping = CreateFileMappingA(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE,
		(DWORD)(size >> 32), (DWORD)(size & 0xFFFFFFFF), OPENVR_SPACECALIBRATOR_SHMEM_NAME);
	if (!poseMapping)
	{
		LOG("CreateFileMapping failed for the pose memory. Error: %d", GetLastError());
		return;
	}
	poseMemory = (protocol::PoseMemory *)MapViewOfFile(poseMapping, FILE_MAP_ALL_ACCESS, 0, 0, (SIZE_T)size);
	if (!poseMemory)
	{
		LOG("MapViewOfFile failed for the pose memory. Error: %d", GetLastError());
		CloseHandle(poseMapping);
		poseMapping = nullptr;
		return;
	}
	poseMemory->index = 0;
	LOG("Pose memory ready (%llu bytes)", (unsigned long long)size);
}

void ServerTrackedDeviceProvider::ClosePoseMemory()
{
	if (poseMemory) UnmapViewOfFile(poseMemory);
	if (poseMapping) CloseHandle(poseMapping);
	poseMemory = nullptr;
	poseMapping = nullptr;
}

// called with lock held
void ServerTrackedDeviceProvider::PublishRawPose(uint32_t openVRID, const vr::DriverPose_t &pose)
{
	if (!poseMemory) return;
	uint64_t next = poseMemory->index + 1;
	auto &sample = poseMemory->samples[next % protocol::PoseSlots];
	LARGE_INTEGER now;
	QueryPerformanceCounter(&now);
	sample.sampleTime = now.QuadPart;
	sample.openVRID = (int32_t)openVRID;
	sample.pose = pose;
	MemoryBarrier();
	poseMemory->index = next;   // the reader takes everything up to this index
}

inline vr::HmdQuaternion_t operator*(const vr::HmdQuaternion_t &lhs, const vr::HmdQuaternion_t &rhs) {
	return {
		(lhs.w * rhs.w) - (lhs.x * rhs.x) - (lhs.y * rhs.y) - (lhs.z * rhs.z),
		(lhs.w * rhs.x) + (lhs.x * rhs.w) + (lhs.y * rhs.z) - (lhs.z * rhs.y),
		(lhs.w * rhs.y) + (lhs.y * rhs.w) + (lhs.z * rhs.x) - (lhs.x * rhs.z),
		(lhs.w * rhs.z) + (lhs.z * rhs.w) + (lhs.x * rhs.y) - (lhs.y * rhs.x)
	};
}

inline vr::HmdVector3d_t quaternionRotateVector(const vr::HmdQuaternion_t& quat, const double(&vector)[3]) {
	vr::HmdQuaternion_t vectorQuat = { 0.0, vector[0], vector[1] , vector[2] };
	vr::HmdQuaternion_t conjugate = { quat.w, -quat.x, -quat.y, -quat.z };
	auto rotatedVectorQuat = quat * vectorQuat * conjugate;
	return { rotatedVectorQuat.x, rotatedVectorQuat.y, rotatedVectorQuat.z };
}

static vr::HmdQuaternion_t normalized(const vr::HmdQuaternion_t &q)
{
	double n = std::sqrt(q.w * q.w + q.x * q.x + q.y * q.y + q.z * q.z);
	if (n < 1e-12) return { 1, 0, 0, 0 };
	return { q.w / n, q.x / n, q.y / n, q.z / n };
}

void ServerTrackedDeviceProvider::SetDeviceTransform(const protocol::SetDeviceTransform &newTransform)
{
	if (newTransform.openVRID >= vr::k_unMaxTrackedDeviceCount) return;
	std::lock_guard<std::mutex> guard(lock);
	auto &tf = transforms[newTransform.openVRID];

	if (!newTransform.enabled)
	{
		tf.enabled = false;
		tf.quash = false;
		tf.lerping = false;
		return;
	}

	vr::HmdVector3d_t translation = newTransform.updateTranslation ? newTransform.translation : tf.targetTranslation;
	vr::HmdQuaternion_t rotation = newTransform.updateRotation ? normalized(newTransform.rotation) : tf.targetRotation;
	double scale = newTransform.updateScale ? newTransform.scale : tf.targetScale;

	tf.targetTranslation = translation;
	tf.targetRotation = rotation;
	tf.targetScale = scale;
	if (newTransform.lerp && tf.enabled)
	{
		if (!tf.lerping) tf.lastStep.QuadPart = 0;
		tf.lerping = true;
	}
	else
	{
		tf.translation = translation;
		tf.rotation = rotation;
		tf.scale = scale;
		tf.lerping = false;
	}
	tf.enabled = true;
	tf.quash = newTransform.quash;
}

// OSC Stats: moves the applied offset toward the target (about 95% of the way in 0.75 s)
static void StepLerp(vr::HmdVector3d_t &t, vr::HmdQuaternion_t &q, double &s,
	const vr::HmdVector3d_t &tt, vr::HmdQuaternion_t tq, double ts, double alpha, bool &done)
{
	for (int i = 0; i < 3; i++) t.v[i] += (tt.v[i] - t.v[i]) * alpha;
	s += (ts - s) * alpha;
	double dot = q.w * tq.w + q.x * tq.x + q.y * tq.y + q.z * tq.z;
	if (dot < 0) { tq = { -tq.w, -tq.x, -tq.y, -tq.z }; dot = -dot; }
	q = normalized({ q.w + (tq.w - q.w) * alpha, q.x + (tq.x - q.x) * alpha, q.y + (tq.y - q.y) * alpha, q.z + (tq.z - q.z) * alpha });

	double dx = tt.v[0] - t.v[0], dy = tt.v[1] - t.v[1], dz = tt.v[2] - t.v[2];
	if (dx * dx + dy * dy + dz * dz < 1e-8 && dot > 1.0 - 1e-9 && std::fabs(ts - s) < 1e-6)
	{
		t = tt; q = tq; s = ts;
		done = true;
	}
}

bool ServerTrackedDeviceProvider::HandleDevicePoseUpdated(uint32_t openVRID, vr::DriverPose_t &pose)
{
	if (openVRID >= vr::k_unMaxTrackedDeviceCount) return true;
	std::lock_guard<std::mutex> guard(lock);
	PublishRawPose(openVRID, pose);

	auto &tf = transforms[openVRID];
	if (tf.enabled)
	{
		if (tf.lerping)
		{
			LARGE_INTEGER now;
			QueryPerformanceCounter(&now);
			double dt = tf.lastStep.QuadPart == 0 ? 0.0 : (double)(now.QuadPart - tf.lastStep.QuadPart) / (double)frequency.QuadPart;
			if (dt > 0.1) dt = 0.1;
			tf.lastStep = now;
			double alpha = 1.0 - std::exp(-dt / 0.25);
			bool done = false;
			StepLerp(tf.translation, tf.rotation, tf.scale, tf.targetTranslation, tf.targetRotation, tf.targetScale, alpha, done);
			if (done) tf.lerping = false;
		}

		pose.qWorldFromDriverRotation = tf.rotation * pose.qWorldFromDriverRotation;

		pose.vecPosition[0] *= tf.scale;
		pose.vecPosition[1] *= tf.scale;
		pose.vecPosition[2] *= tf.scale;

		vr::HmdVector3d_t rotatedTranslation = quaternionRotateVector(tf.rotation, pose.vecWorldFromDriverTranslation);
		pose.vecWorldFromDriverTranslation[0] = rotatedTranslation.v[0] + tf.translation.v[0];
		pose.vecWorldFromDriverTranslation[1] = rotatedTranslation.v[1] + tf.translation.v[1];
		pose.vecWorldFromDriverTranslation[2] = rotatedTranslation.v[2] + tf.translation.v[2];

		if (tf.quash) pose.vecWorldFromDriverTranslation[1] += 9000.0;
	}
	return true;
}
