// Playspace tab (C# 5), made from scratch: space drag, reset, gravity, fix floor, hide the boundary, and a
// marker at the real centre of your playspace.
//
// The native driver computes raw controller deltas. Moving the standing and seated origins by
// those deltas makes the world follow the hand. A temporary chaperone preview keeps room setup intact.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Valve.VR;

namespace OscStats
{
    public class Playspace
    {
        public volatile string Status = "";
        public volatile bool Moved;              // the space is offset from where it started
        int wantReset, wantGoToCenter;
        public void RequestGoToCenter() { Interlocked.Exchange(ref wantGoToCenter, 1); }
        volatile bool wantFixFloor;
        public void RequestReset() { Interlocked.Exchange(ref wantReset, 1); }
        volatile bool wantHeightCal;
        // bed height: a controller lying on the bed -> its height above the real floor
        public void RequestBedMeasure() { wantBedMeasure = true; bedMeasureAt = DateTime.Now.AddSeconds(3); }
        volatile bool wantBedMeasure; DateTime bedMeasureAt;
        public double MeasuredBed = double.NaN;      // set after a measurement; the window saves it and clears it
        public volatile int CalibratedHeightCentimeters = -1;
        int pendingMeasuredHeight = -1;
        internal int TakeMeasuredHeight() { return Interlocked.Exchange(ref pendingMeasuredHeight, -1); }
        internal void ApplySavedStandingHeight(int previous, int current)
        {
            lock (floorRequestLock)
            {
                // A manual edit or a completed capture can be ahead of the saved configuration.
                if (CalibratedHeightCentimeters == previous) CalibratedHeightCentimeters = current;
            }
        }

        internal bool SetStandingHeight(int centimeters)
        {
            lock (floorRequestLock)
            {
                if (FloorCalibrationActive) return false;
                CalibratedHeightCentimeters = Math.Max(50, Math.Min(250, centimeters));
                Interlocked.Exchange(ref pendingMeasuredHeight, -1);
                return true;
            }
        }
        internal static string FormatFloorOffset(double playerHeightOffset)
        {
            return (-playerHeightOffset).ToString("+0.00;−0.00;0.00") + " m";
        }
        internal static double ManualFloorOffset(Config config)
        {
            return config.AutoHeightCalibration ? 0 : config.SpaceHeight;
        }
        DateTime calibrationListenAt, floorCaptureDeadline, standUntil, standDeadline;
        const double ControllerFloorOffset = 0.04, MaxFloorCorrection = 0.25;
        bool heightStandPhase;
        double pendingFloorY;
        readonly object floorRequestLock = new object();
        List<double> heightSamples = new List<double>();
        readonly FloorPairCapture floorPair = new FloorPairCapture();
        public volatile string FixFloorStatus = "";
        public volatile bool FloorCalibrationActive, FloorTriggerDetected, FloorStandPhase;
        public volatile bool FloorUsesBothControllers;
        public volatile int FloorCalibrationProgress;

        public void RequestFloorCalibration(bool measureHeight, bool useBothControllers)
        {
            lock (floorRequestLock)
            {
                wantHeightCal = measureHeight; wantFixFloor = !measureHeight;
                heightStandPhase = false;
                heightSamples.Clear(); calibrationListenAt = DateTime.Now.AddSeconds(2);
                floorCaptureDeadline = calibrationListenAt.AddSeconds(20);
                floorPair.Reset();
                FloorUsesBothControllers = useBothControllers;
                FloorCalibrationActive = true; FloorTriggerDetected = FloorStandPhase = false; FloorCalibrationProgress = 0;
                FixFloorStatus = useBothControllers ? "Place both controllers flat on the floor" : "Place a controller on the floor — wait 2 seconds";
                Engine.Log((measureHeight ? "Height calibration" : "Fix floor") + " armed using " +
                    (useBothControllers ? "both controllers." : "a controller trigger."));
            }
        }

        Thread thread;
        volatile bool running;
        Func<Config> getConfig;
        VrOverlay vr;

        HmdMatrix34_t baseZ, baseSeated;
        bool haveBase, haveSeated, preview;
        HmdQuad_t[] baseBounds;
        readonly double[] offset = new double[3];
        readonly double[] dragDelta = new double[3];
        readonly double[] controllerToRoomRaw = new double[9];
        readonly SpaceDragDriver driver = new SpaceDragDriver();
        double vy;                              // falling speed (gravity)
        bool driverReady, wasLeft, wasRight, suppressDrag, roomSetup;
        int playspaceRevision;
        long nextDriverProbe, nextRoomCheck;
        ETrackedControllerRole activeHand;
        ulong marker;
        readonly OverlayTexture markerTex = new OverlayTexture();
        bool markerShown;

        public void Start(VrOverlay vrOverlay, Func<Config> cfg)
        {
            if (running) return;
            vr = vrOverlay; getConfig = cfg;
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "Playspace" };
            thread.Start();
        }

        public void Stop()
        {
            running = false;
            if (thread != null) thread.Join(1000);
            thread = null;
        }

        void Loop()
        {
            Stopwatch clock = Stopwatch.StartNew();
            double last = clock.Elapsed.TotalSeconds;
            TrackedDevicePose_t[] poses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
            while (running)
            {
                double now = clock.Elapsed.TotalSeconds;
                double dt = Math.Min(0.1, now - last); last = now;
                try
                {
                    if (!vr.Connected || OpenVR.ChaperoneSetup == null)
                    {
                        CancelPairedFloorCapture("SteamVR disconnected");
                        InvalidateBase();
                        driverReady = roomSetup = false;
                        nextDriverProbe = nextRoomCheck = 0;
                        marker = 0; markerShown = false;
                        Status = "SteamVR isn't running";
                        Thread.Sleep(200);
                        continue;
                    }
                    Config c = getConfig();
                    Tick(c, dt, clock.ElapsedMilliseconds, poses);
                    if (haveBase) UpdateMarker(c);
                }
                catch (Exception e)
                {
                    if (Status != "Playspace error: " + e.Message) Engine.Log("Playspace error: " + e.Message);
                    Status = "Playspace error: " + e.Message;
                    try { ClearPreview(); } catch { }
                    InvalidateBase();
                    Thread.Sleep(200);
                }
                int elapsed = (int)((clock.Elapsed.TotalSeconds - now) * 1000);
                Thread.Sleep(Math.Max(1, (activeHand != ETrackedControllerRole.Invalid || falling ? 11 : 50) - elapsed));
            }
            CancelPairedFloorCapture("SteamVR disconnected");
            driver.Dispose();
            try { if (vr.Connected) ClearPreview(); } catch { }
            try { if (marker != 0 && vr.Connected) OpenVR.Overlay.DestroyOverlay(marker); } catch { }
            InvalidateBase();
            driverReady = roomSetup = false;
            nextDriverProbe = nextRoomCheck = 0;
            marker = 0; markerShown = false;
        }

        bool falling;

        void Tick(Config c, double dt, long now, TrackedDevicePose_t[] poses)
        {
            int revision = vr.PlayspaceRevision;
            if (revision != playspaceRevision)
            {
                playspaceRevision = revision;
                DragDebug("playspace changed by SteamVR: clearing preview and drag (offset " + Vec(offset) + ")");
                nextRoomCheck = 0;
                ClearPreview();
                InvalidateBase();
                suppressDrag = true;
            }
            if (now >= nextRoomCheck)
            {
                nextRoomCheck = now + 500;
                roomSetup = OpenVR.Applications.GetApplicationProcessId("openvr.tool.steamvr_room_setup") != 0;
            }
            if (roomSetup)
            {
                CancelPairedFloorCapture("SteamVR Room Setup is open");
                ClearPreview();
                InvalidateBase();
                if (markerShown) { OpenVR.Overlay.HideOverlay(marker); markerShown = false; }
                Status = "Finish SteamVR Room Setup to use the playspace controls";
                return;
            }
            if (!haveBase) CaptureBase();
            if (!haveBase) return;

            bool resetFromBinding = vr.ConsumeSpaceReset();
            bool changed = Interlocked.Exchange(ref wantReset, 0) != 0 || resetFromBinding;
            if (changed)
            {
                CancelPairedFloorCapture("playspace was reset");
                Array.Clear(offset, 0, offset.Length);
                vy = 0;
                driver.Dispose();
                suppressDrag = true;
                vr.ReleaseSpaceDrag();
                Engine.Log("Playspace reset.");
                DragDebug("reset (" + (resetFromBinding ? "keybind" : "button") + ")");
            }
            if (Interlocked.Exchange(ref wantGoToCenter, 0) != 0 && GoToCenter(poses)) changed = true;
            // Keep the configured height and bed adjustment when resetting drag.
            double newHeight = ManualFloorOffset(c) - (c.BedOn ? c.BedHeight : 0);
            if (Math.Abs(newHeight - height) > 0.0001) { height = newHeight; changed = true; }
            if (changed) Apply();
            if (wantBedMeasure && DateTime.Now >= bedMeasureAt) { wantBedMeasure = false; MeasureBed(poses); }
            else if (wantBedMeasure) FixFloorStatus = "Put a controller flat on the bed… " + Math.Ceiling((bedMeasureAt - DateTime.Now).TotalSeconds) + " s";
            UpdateFloorRequest(poses);

            ETrackedControllerRole hand = SelectHand(c.DragEnabled && !FloorCalibrationActive);
            bool tracked = false;
            changed = false;
            if (hand != ETrackedControllerRole.Invalid)
            {
                if (hand != activeHand || driverReady || now >= nextDriverProbe)
                {
                    uint device = OpenVR.System.GetTrackedDeviceIndexForControllerRole(hand);
                    if (device < poses.Length)
                    {
                        OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
                        if (poses[device].bPoseIsValid)
                            SetControllerBasis(poses[device].mDeviceToAbsoluteTracking);
                        else device = OpenVR.k_unTrackedDeviceIndexInvalid;
                    }
                    driverReady = driver.Sample(device, c.DragSensitivity, controllerToRoomRaw, dragDelta, out tracked);
                    nextDriverProbe = now + 500;
                    if (tracked)
                    {
                        for (int axis = 0; axis < 3; axis++)
                        {
                            offset[axis] += dragDelta[axis];
                            changed |= dragDelta[axis] != 0;
                        }
                        vy = dt > 0 ? RotT(baseZ, dragDelta)[1] / dt : 0;
                    }
                }
                if (!tracked) vy = 0;
            }
            else
            {
                driver.Dispose();
                if (c.DragEnabled && now >= nextDriverProbe)
                {
                    driverReady = driver.Sample(OpenVR.k_unTrackedDeviceIndexInvalid, 1, null, dragDelta, out tracked);
                    driver.Dispose();
                    nextDriverProbe = now + 1000;
                }
            }
            DebugDragTick(hand, tracked, now);
            activeHand = hand;

            // Gravity follows the standing origin's up axis.
            falling = false;
            double verticalOffset = RotT(baseZ, offset)[1];
            if (hand == ETrackedControllerRole.Invalid && c.GravityOn && verticalOffset < -0.0005 && !FloorCalibrationActive)
            {
                vy += c.Gravity * dt;
                double fall = Math.Min(-verticalOffset, vy * dt);
                offset[0] += baseZ.m1 * fall; offset[1] += baseZ.m5 * fall; offset[2] += baseZ.m9 * fall;
                if (fall == -verticalOffset) vy = 0;
                falling = true; changed = true;
            }
            else if (hand == ETrackedControllerRole.Invalid) vy = 0;

            if (changed) Apply();
            Moved = Math.Abs(offset[0]) + Math.Abs(offset[1]) + Math.Abs(offset[2]) > 0.001;
            if (c.DragEnabled && !driverReady)
                Status = SpaceDragDriver.Installed ? "Restart SteamVR or enable the OSC Stats add-on" : "Install from Options → Tracking drivers";
            else if (hand != ETrackedControllerRole.Invalid)
                Status = tracked ? (hand == ETrackedControllerRole.LeftHand ? "Dragging (left hand)" : "Dragging (right hand)") : "Waiting for controller tracking";
            else
                Status = falling ? "Falling…" :
                    Moved ? string.Format("Moved {0:F2} m from the real space", Math.Sqrt(offset[0] * offset[0] + offset[1] * offset[1] + offset[2] * offset[2])) : "In your real space";
        }

        ETrackedControllerRole SelectHand(bool enabled)
        {
            bool left = vr.DragLeftHeld, right = vr.DragRightHeld;
            ETrackedControllerRole hand = ETrackedControllerRole.Invalid;
            if (!left && !right) suppressDrag = false;
            if (enabled && !suppressDrag)
            {
                if (right && (!wasRight || !left)) hand = ETrackedControllerRole.RightHand;
                else if (left && (!wasLeft || !right)) hand = ETrackedControllerRole.LeftHand;
                else if (left && right) hand = activeHand == ETrackedControllerRole.Invalid ? ETrackedControllerRole.RightHand : activeHand;
            }
            wasLeft = left;
            wasRight = right;
            return hand;
        }

        // Go to center: moves you to the center of the playspace (like a drag), without changing the saved center
        // or boundary. Reset space undoes it.
        bool GoToCenter(TrackedDevicePose_t[] poses)
        {
            // standing p = R^T (raw - t0 - total); moving the zero pose by R * (p.x, 0, p.z) puts you at x = z = 0
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseRawAndUncalibrated, 0, poses);
            if (!poses[0].bPoseIsValid) { Status = "Go to center: the headset isn't tracking"; return false; }
            HmdMatrix34_t raw = poses[0].mDeviceToAbsoluteTracking;
            double[] total = Total();
            double[] p = RotT(baseZ, new double[] { raw.m3 - baseZ.m3 - total[0], raw.m7 - baseZ.m7 - total[1], raw.m11 - baseZ.m11 - total[2] });
            double px = p[0], pz = p[2];
            offset[0] += baseZ.m0 * px + baseZ.m2 * pz;
            offset[1] += baseZ.m4 * px + baseZ.m6 * pz;
            offset[2] += baseZ.m8 * px + baseZ.m10 * pz;
            CancelPairedFloorCapture("you moved to the playspace center");
            vy = 0;
            suppressDrag = true;
            vr.ReleaseSpaceDrag();
            Engine.Log(string.Format("Moved to the playspace center ({0:F2} m).", Math.Sqrt(px * px + pz * pz)));
            return true;
        }

        void SetControllerBasis(HmdMatrix34_t controllerToStanding)
        {
            SetBasisRow(0, baseZ.m0, baseZ.m1, baseZ.m2, controllerToStanding);
            SetBasisRow(3, baseZ.m4, baseZ.m5, baseZ.m6, controllerToStanding);
            SetBasisRow(6, baseZ.m8, baseZ.m9, baseZ.m10, controllerToStanding);
        }

        void SetBasisRow(int row, double x, double y, double z, HmdMatrix34_t controller)
        {
            controllerToRoomRaw[row] = x * controller.m0 + y * controller.m4 + z * controller.m8;
            controllerToRoomRaw[row + 1] = x * controller.m1 + y * controller.m5 + z * controller.m9;
            controllerToRoomRaw[row + 2] = x * controller.m2 + y * controller.m6 + z * controller.m10;
        }

        void CaptureBase()
        {
            CVRChaperoneSetup cs = OpenVR.ChaperoneSetup;
            if (OpenVR.Chaperone.GetCalibrationState() >= ChaperoneCalibrationState.Error)
            {
                Status = "SteamVR needs Room Setup";
                return;
            }
            cs.RevertWorkingCopy();
            HmdMatrix34_t z = new HmdMatrix34_t();
            if (!cs.GetWorkingStandingZeroPoseToRawTrackingPose(ref z)) { Status = "SteamVR has no playspace set up (run Room Setup)"; return; }
            HmdQuad_t[] b;
            cs.GetWorkingCollisionBoundsInfo(out b);
            baseZ = z; baseBounds = b ?? new HmdQuad_t[0];
            haveSeated = cs.GetWorkingSeatedZeroPoseToRawTrackingPose(ref baseSeated);
            // Older builds wrote drag to the live chaperone. Restore their saved room before using a preview.
            if (LoadBackup(out z, out b))
            {
                cs.SetWorkingStandingZeroPoseToRawTrackingPose(ref z);
                cs.SetWorkingCollisionBoundsInfo(b);
                CommitLive(cs);
                baseZ = z; baseBounds = b;
                File.Delete(BackupFile);
                Engine.Log("Playspace: restored the room setup from the previous version's backup.");
            }
            haveBase = true;
            DragDebug("captured the room: zero pose at " + Pos(baseZ) + ", " + baseBounds.Length + " boundary quads");
        }

        void InvalidateBase()
        {
            haveBase = haveSeated = preview = falling = Moved = false;
            Array.Clear(offset, 0, offset.Length);
            height = vy = 0;
            activeHand = ETrackedControllerRole.Invalid;
            driver.Dispose();
        }

        static readonly string BackupFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OSC Stats\playspace_backup.txt");

        static bool LoadBackup(out HmdMatrix34_t z, out HmdQuad_t[] bounds)
        {
            z = new HmdMatrix34_t();
            bounds = null;
            try
            {
                if (!File.Exists(BackupFile)) return false;
                string[] lines = File.ReadAllLines(BackupFile);
                if (lines.Length == 0 || (lines.Length - 1) % 4 != 0) return false;
                float[] m = ReadCoordinates(lines[0], 12);
                z = new HmdMatrix34_t { m0 = m[0], m1 = m[1], m2 = m[2], m3 = m[3], m4 = m[4], m5 = m[5], m6 = m[6], m7 = m[7], m8 = m[8], m9 = m[9], m10 = m[10], m11 = m[11] };
                int nq = (lines.Length - 1) / 4;
                HmdQuad_t[] b = new HmdQuad_t[nq];
                for (int i = 0; i < nq; i++)
                {
                    HmdVector3_t[] c = new HmdVector3_t[4];
                    for (int k = 0; k < 4; k++) { float[] v = ReadCoordinates(lines[1 + i * 4 + k], 3); c[k] = new HmdVector3_t { v0 = v[0], v1 = v[1], v2 = v[2] }; }
                    b[i] = new HmdQuad_t { vCorners0 = c[0], vCorners1 = c[1], vCorners2 = c[2], vCorners3 = c[3] };
                }
                bounds = b;
                return true;
            }
            catch { return false; }
        }

        static float[] ReadCoordinates(string line, int count)
        {
            float[] values = Array.ConvertAll(line.Split(' '), x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture));
            if (values.Length != count || Array.Exists(values, x => float.IsNaN(x) || float.IsInfinity(x)))
                throw new FormatException("Invalid playspace backup");
            return values;
        }

        void Apply()
        {
            CVRChaperoneSetup cs = OpenVR.ChaperoneSetup;
            double[] total = Total();
            if (Math.Abs(total[0]) + Math.Abs(total[1]) + Math.Abs(total[2]) < 0.00001)
            {
                ClearPreview();
                return;
            }
            HmdMatrix34_t z = Translate(baseZ, total);
            cs.SetWorkingStandingZeroPoseToRawTrackingPose(ref z);
            if (haveSeated)
            {
                HmdMatrix34_t seated = Translate(baseSeated, total);
                cs.SetWorkingSeatedZeroPoseToRawTrackingPose(ref seated);
            }
            if (baseBounds.Length > 0)
            {
                // a corner at standing point p (base): raw = baseZ * p; new standing = Z^-1 * raw = p - R^T * offset
                double[] shift = RotT(baseZ, total);
                HmdQuad_t[] nb = new HmdQuad_t[baseBounds.Length];
                for (int i = 0; i < nb.Length; i++)
                {
                    HmdQuad_t q = baseBounds[i];
                    q.vCorners0 = Shift(q.vCorners0, shift); q.vCorners1 = Shift(q.vCorners1, shift);
                    q.vCorners2 = Shift(q.vCorners2, shift); q.vCorners3 = Shift(q.vCorners3, shift);
                    nb[i] = q;
                }
                cs.SetWorkingCollisionBoundsInfo(nb);
            }
            preview = true;
            cs.ShowWorkingSetPreview();
            debugIntended = z; debugHaveIntended = true; debugWatchUntil = Environment.TickCount + 3000;
        }

        static HmdMatrix34_t Translate(HmdMatrix34_t transform, double[] delta)
        {
            transform.m3 += (float)delta[0];
            transform.m7 += (float)delta[1];
            transform.m11 += (float)delta[2];
            return transform;
        }

        // drag offset + height adjustment (raising you by h moves the zero pose by R * (0, -h, 0))
        double height;
        double[] Total()
        {
            return new[] { offset[0] - baseZ.m1 * height, offset[1] - baseZ.m5 * height, offset[2] - baseZ.m9 * height };
        }

        void ClearPreview()
        {
            if (!preview) return;
            DragDebug("preview cleared (back to the real room)");
            debugHaveIntended = false; debugWatchUntil = Environment.TickCount + 3000;
            CVRChaperoneSetup cs = OpenVR.ChaperoneSetup;
            cs.HideWorkingSetPreview();
            cs.RevertWorkingCopy();
            preview = false;
        }

        static void CommitLive(CVRChaperoneSetup cs)
        {
            if (cs.CommitWorkingCopy(EChaperoneConfigFile.Live)) return;
            cs.RevertWorkingCopy();
            throw new InvalidOperationException("SteamVR rejected the floor change. Finish Room Setup and try again.");
        }

        // ---- TEMP Space Drag debug log (remove before release) ----
        internal static void DragDebug(string s) { Engine.Log("[drag debug] " + s); }
        static string Vec(double[] v) { return string.Format(System.Globalization.CultureInfo.InvariantCulture, "({0:F3}, {1:F3}, {2:F3})", v[0], v[1], v[2]); }
        static string Pos(HmdMatrix34_t m) { return Vec(new double[] { m.m3, m.m7, m.m11 }); }
        ETrackedControllerRole debugHand = ETrackedControllerRole.Invalid;
        bool debugTracked, debugDriverReady = true, debugHaveIntended;
        HmdMatrix34_t debugIntended;
        int debugWatchUntil, debugNextLog;
        readonly TrackedDevicePose_t[] debugRaw = new TrackedDevicePose_t[1], debugStanding = new TrackedDevicePose_t[1];

        void DebugDragTick(ETrackedControllerRole hand, bool tracked, long now)
        {
            if (hand != debugHand)
            {
                DragDebug(hand == ETrackedControllerRole.Invalid ? "drag released (offset " + Vec(offset) + ")" :
                    "drag started: " + hand + " (held L=" + vr.DragLeftHeld + " R=" + vr.DragRightHeld + ")");
                debugHand = hand;
                debugWatchUntil = Environment.TickCount + 3000;
            }
            else if (hand == ETrackedControllerRole.Invalid && (vr.DragLeftHeld || vr.DragRightHeld) && suppressDrag && unchecked(Environment.TickCount - debugNextLog) >= 0)
                { DragDebug("button held but drag is suppressed until it's released"); debugNextLog = Environment.TickCount + 1000; }
            if (hand != ETrackedControllerRole.Invalid && tracked != debugTracked) { DragDebug(tracked ? "controller tracked" : "controller NOT tracked (driver sees no pose)"); debugTracked = tracked; }
            if (driverReady != debugDriverReady) { DragDebug(driverReady ? "driver connected" : "driver NOT answering"); debugDriverReady = driverReady; }
            bool watch = hand != ETrackedControllerRole.Invalid || unchecked(Environment.TickCount - debugWatchUntil) < 0;
            if (!watch || unchecked(Environment.TickCount - debugNextLog) < 0) return;
            debugNextLog = Environment.TickCount + 250;
            // where SteamVR really has the standing zero pose: raw = Z * standing, so Z.t = raw.t - raw.R * standing.R^T * standing.t
            string actual = "unknown (headset not tracking)";
            double miss = -1;
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseRawAndUncalibrated, 0, debugRaw);
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, debugStanding);
            if (debugRaw[0].bPoseIsValid && debugStanding[0].bPoseIsValid)
            {
                HmdMatrix34_t r = debugRaw[0].mDeviceToAbsoluteTracking, s = debugStanding[0].mDeviceToAbsoluteTracking;
                double[] st = RotT(s, new double[] { s.m3, s.m7, s.m11 });
                double[] z = { r.m3 - (r.m0 * st[0] + r.m1 * st[1] + r.m2 * st[2]), r.m7 - (r.m4 * st[0] + r.m5 * st[1] + r.m6 * st[2]), r.m11 - (r.m8 * st[0] + r.m9 * st[1] + r.m10 * st[2]) };
                actual = Vec(z);
                HmdMatrix34_t want = debugHaveIntended ? debugIntended : baseZ;
                miss = Math.Sqrt((z[0] - want.m3) * (z[0] - want.m3) + (z[1] - want.m7) * (z[1] - want.m7) + (z[2] - want.m11) * (z[2] - want.m11));
            }
            DragDebug(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0} offset {1} | wanted zero pose {2} | SteamVR has {3} | off by {4} | preview={5}",
                hand == ETrackedControllerRole.Invalid ? "idle" : hand.ToString(), Vec(offset), Pos(debugHaveIntended ? debugIntended : baseZ), actual,
                miss < 0 ? "?" : miss.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + " m", preview));
        }
        // ---- end TEMP ----

        static double[] RotT(HmdMatrix34_t m, double[] v)
        {
            return new[] { m.m0 * v[0] + m.m4 * v[1] + m.m8 * v[2], m.m1 * v[0] + m.m5 * v[1] + m.m9 * v[2], m.m2 * v[0] + m.m6 * v[1] + m.m10 * v[2] };
        }
        static HmdVector3_t Shift(HmdVector3_t p, double[] s)
        {
            return new HmdVector3_t { v0 = (float)(p.v0 - s[0]), v1 = (float)(p.v1 - s[1]), v2 = (float)(p.v2 - s[2]) };
        }

        void UpdateFloorRequest(TrackedDevicePose_t[] poses)
        {
            lock (floorRequestLock)
            {
                bool height = wantHeightCal;
                if (!wantFixFloor && !height) return;
                DateTime now = DateTime.Now;

                if (heightStandPhase)
                {
                    FloorTriggerDetected = false; FloorStandPhase = true;
                    FloorCalibrationProgress = Math.Max(0, Math.Min(100, (int)Math.Round((1 - Math.Max(0, (standUntil - now).TotalSeconds) / 3.0) * 100)));
                    OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
                    if (poses[0].bPoseIsValid)
                    {
                        double tall = poses[0].mDeviceToAbsoluteTracking.m7 + RotT(baseZ, Total())[1] - pendingFloorY + 0.11;
                        if (tall >= 0.71 && tall <= 2.51) heightSamples.Add(tall);
                        if (heightSamples.Count > 8) heightSamples.RemoveAt(0);
                    }
                    if (now < standUntil)
                    {
                        FixFloorStatus = "Floor captured — stand up straight… " + Math.Ceiling((standUntil - now).TotalSeconds) + " s";
                        return;
                    }
                    if (heightSamples.Count >= 6 && Spread(heightSamples) <= 0.04)
                    {
                        double measured = Median(heightSamples);
                        if (!CommitFloor(pendingFloorY)) return;
                        CalibratedHeightCentimeters = Math.Min(250, (int)Math.Round(measured * 100));
                        Interlocked.Exchange(ref pendingMeasuredHeight, CalibratedHeightCentimeters);
                        wantHeightCal = false; heightStandPhase = false;
                        FloorCalibrationActive = FloorStandPhase = false; FloorCalibrationProgress = 100;
                        FixFloorStatus = string.Format("Your height: about {0:F2} m · floor calibrated", measured);
                        if (vr != null && vr.Connected) vr.ShowCalibrationMessage("Height calibrated: " + measured.ToString("0.00") + " m");
                        Engine.Log("Height calibration: " + FixFloorStatus + ".");
                        return;
                    }
                    if (now >= standDeadline)
                    {
                        wantHeightCal = false; heightStandPhase = false;
                        FloorCalibrationActive = FloorStandPhase = false; FloorCalibrationProgress = 0;
                        FixFloorStatus = "Headset was moving or lost tracking: stand straight and try again";
                    }
                    else FixFloorStatus = "Hold still while headset height settles…";
                    return;
                }

                if (now < calibrationListenAt)
                {
                    vr.CalibrationClickPressed = false;
                    double remaining = (calibrationListenAt - now).TotalSeconds;
                    FloorTriggerDetected = false;
                    FloorCalibrationProgress = FloorUsesBothControllers ? 0 : Math.Max(0, Math.Min(100, (int)Math.Round((2.0 - remaining) / 2.0 * 100)));
                    FixFloorStatus = FloorUsesBothControllers ? "Place both controllers flat on the floor" :
                        "Place a controller on the floor — trigger ready in " + Math.Max(0, remaining).ToString("0.0") + " s";
                    return;
                }

                double sample;
                if (FloorUsesBothControllers)
                {
                    vr.CalibrationClickPressed = false;
                    FloorTriggerDetected = false;
                    if (!TryCaptureControllerPair(poses, now, out sample)) return;
                }
                else
                {
                    if (!vr.CalibrationClickPressed)
                    {
                        FloorTriggerDetected = false;
                        FloorCalibrationProgress = 50;
                        FixFloorStatus = "Place a controller on the floor, then click its trigger";
                        return;
                    }
                    vr.CalibrationClickPressed = false;
                    if (!TryControllerFloorSample(poses, out sample))
                    {
                        wantFixFloor = wantHeightCal = false;
                        FloorCalibrationActive = FloorTriggerDetected = false; FloorCalibrationProgress = 0;
                        FixFloorStatus = "Controller floor position wasn't detected — put it flat on the floor and try again";
                        return;
                    }
                    FloorTriggerDetected = true;
                }
                FloorCalibrationProgress = 100;
                pendingFloorY = sample;
                if (height)
                {
                    heightStandPhase = true; heightSamples.Clear();
                    FloorTriggerDetected = false; FloorStandPhase = true; FloorCalibrationProgress = 0;
                    standUntil = now.AddSeconds(3); standDeadline = standUntil.AddSeconds(2);
                    FixFloorStatus = "Floor captured — stand up straight… 3 s";
                    if (vr != null && vr.Connected) vr.ShowCalibrationMessage("Stand up straight");
                }
                else if (CommitFloor(pendingFloorY))
                {
                    wantFixFloor = false;
                    FloorCalibrationActive = FloorTriggerDetected = false; FloorCalibrationProgress = 100;
                    FixFloorStatus = string.Format("Floor moved {0} {1:F1} cm", pendingFloorY > 0 ? "up" : "down", Math.Abs(pendingFloorY) * 100);
                    if (vr != null && vr.Connected) vr.ShowCalibrationMessage("Floor calibrated");
                    Engine.Log("Fix floor" + (FloorUsesBothControllers ? " (both controllers)" : "") + ": " + FixFloorStatus + ".");
                }
            }
        }

        bool TryCaptureControllerPair(TrackedDevicePose_t[] poses, DateTime now, out double floorY)
        {
            floorY = double.NaN;
            if (now >= floorCaptureDeadline)
            {
                wantFixFloor = wantHeightCal = false;
                FloorCalibrationActive = false; FloorCalibrationProgress = 0;
                FixFloorStatus = "Both controllers were not steady on the floor in time. Start floor calibration again.";
                Engine.Log("Fix floor (both controllers): capture timed out.");
                return false;
            }
            var system = OpenVR.System;
            uint left = system.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.LeftHand);
            uint right = system.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.RightHand);
            system.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
            FloorPairCapture.Result result = floorPair.Observe(poses, left, right, RotT(baseZ, Total())[1], now, out floorY);
            FloorCalibrationProgress = floorPair.Progress;
            if (result == FloorPairCapture.Result.Ready) return true;
            FixFloorStatus = result == FloorPairCapture.Result.Tracking ? "Waiting for both controllers to have valid tracking" :
                result == FloorPairCapture.Result.Place ? "Place both controllers flat on the same floor" : "Keep both controllers still on the floor…";
            return false;
        }

        void CancelPairedFloorCapture(string reason)
        {
            lock (floorRequestLock)
            {
                if (!FloorUsesBothControllers || !FloorCalibrationActive) return;
                wantFixFloor = wantHeightCal = heightStandPhase = false;
                FloorCalibrationActive = FloorStandPhase = FloorTriggerDetected = false;
                FloorCalibrationProgress = 0;
                floorPair.Reset();
                FixFloorStatus = "Floor capture stopped: " + reason + ".";
                Engine.Log(FixFloorStatus);
            }
        }

        internal sealed class FloorPairCapture
        {
            internal enum Result { Tracking, Place, Hold, Ready }
            const double MaxHeightDifference = 0.03;
            const double MaxMotion = 0.015;
            const double SteadySeconds = 1;
            HmdVector3_t leftAnchor, rightAnchor;
            uint leftDevice, rightDevice;
            DateTime firstSample, lastSample;
            double sum;
            int count;
            public int Progress { get; private set; }

            public void Reset() { count = 0; sum = 0; Progress = 0; }

            internal Result Observe(TrackedDevicePose_t[] poses, uint left, uint right, double offsetY, DateTime now, out double floorY)
            {
                floorY = double.NaN;
                if (left == right || !Tracked(poses, left) || !Tracked(poses, right)) { Reset(); return Result.Tracking; }
                HmdVector3_t leftPosition = Position(poses[left].mDeviceToAbsoluteTracking, offsetY);
                HmdVector3_t rightPosition = Position(poses[right].mDeviceToAbsoluteTracking, offsetY);
                if (!(Math.Abs(leftPosition.v1) <= MaxFloorCorrection && Math.Abs(rightPosition.v1) <= MaxFloorCorrection &&
                      Math.Abs(leftPosition.v1 - rightPosition.v1) <= MaxHeightDifference)) { Reset(); return Result.Place; }

                if (count > 0 && (left != leftDevice || right != rightDevice || now < lastSample || (now - lastSample).TotalSeconds > 0.25 ||
                    Moved(leftAnchor, leftPosition) || Moved(rightAnchor, rightPosition))) Reset();
                if (count == 0)
                {
                    leftAnchor = leftPosition; rightAnchor = rightPosition;
                    leftDevice = left; rightDevice = right;
                    firstSample = now;
                }
                lastSample = now;
                sum += (leftPosition.v1 + rightPosition.v1) * 0.5;
                count++;
                double steady = (now - firstSample).TotalSeconds / SteadySeconds;
                Progress = (int)Math.Min(100, steady * 100);
                if (steady < 1) return Result.Hold;
                floorY = sum / count;
                return Result.Ready;
            }

            static bool Tracked(TrackedDevicePose_t[] poses, uint index)
            {
                return index < poses.Length && poses[index].bDeviceIsConnected && poses[index].bPoseIsValid &&
                    poses[index].eTrackingResult == ETrackingResult.Running_OK;
            }

            static HmdVector3_t Position(HmdMatrix34_t pose, double offsetY)
            { return new HmdVector3_t { v0 = pose.m3, v1 = (float)(pose.m7 + offsetY - ControllerFloorOffset), v2 = pose.m11 }; }

            static bool Moved(HmdVector3_t a, HmdVector3_t b)
            {
                float x = a.v0 - b.v0, y = a.v1 - b.v1, z = a.v2 - b.v2;
                return !(x * x + y * y + z * z <= MaxMotion * MaxMotion);
            }
        }

        bool CommitFloor(double floorY)
        {
            try { MoveFloor(floorY); return true; }
            catch (Exception e) { wantFixFloor = wantHeightCal = heightStandPhase = false; FloorCalibrationActive = FloorTriggerDetected = FloorStandPhase = false; FloorCalibrationProgress = 0; FixFloorStatus = e.Message; Engine.Log("Playspace calibration failed: " + e.Message); return false; }
        }

        bool TryControllerFloorSample(TrackedDevicePose_t[] poses, out double floorY)
        {
            floorY = double.NaN;
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
            double lowest = double.MaxValue;
            foreach (ETrackedControllerRole role in new[] { ETrackedControllerRole.LeftHand, ETrackedControllerRole.RightHand })
            {
                uint idx = OpenVR.System.GetTrackedDeviceIndexForControllerRole(role);
                if (idx < poses.Length && poses[idx].bPoseIsValid)
                    lowest = Math.Min(lowest, poses[idx].mDeviceToAbsoluteTracking.m7);
            }
            if (lowest == double.MaxValue) return false;
            double shiftY = RotT(baseZ, Total())[1];
            floorY = lowest + shiftY - ControllerFloorOffset;
            return Math.Abs(floorY) <= MaxFloorCorrection;
        }

        static double Median(List<double> values)
        {
            double[] copy = values.ToArray(); Array.Sort(copy); int n = copy.Length;
            return n % 2 == 0 ? (copy[n / 2 - 1] + copy[n / 2]) / 2 : copy[n / 2];
        }

        static double Spread(List<double> values)
        {
            double min = double.MaxValue, max = double.MinValue;
            foreach (double v in values) { min = Math.Min(min, v); max = Math.Max(max, v); }
            return max - min;
        }

        // new standing = old standing - (0, floorY, 0): Z' = Z * T(0, floorY, 0) -> position += R * (0, floorY, 0)
        void MoveFloor(double floorY)
        {
            CVRChaperoneSetup cs = OpenVR.ChaperoneSetup;
            ClearPreview();
            cs.RevertWorkingCopy();
            HmdMatrix34_t floor = Translate(baseZ, new[] { baseZ.m1 * floorY, baseZ.m5 * floorY, baseZ.m9 * floorY });
            cs.SetWorkingStandingZeroPoseToRawTrackingPose(ref floor);
            try
            {
                CommitLive(cs);
                baseZ = floor;
            }
            finally { Apply(); }
        }

        void MeasureBed(TrackedDevicePose_t[] poses)
        {
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
            double lowest = double.MaxValue;
            foreach (ETrackedControllerRole role in new[] { ETrackedControllerRole.LeftHand, ETrackedControllerRole.RightHand })
            {
                uint idx = OpenVR.System.GetTrackedDeviceIndexForControllerRole(role);
                if (idx < poses.Length && poses[idx].bPoseIsValid) lowest = Math.Min(lowest, poses[idx].mDeviceToAbsoluteTracking.m7);
            }
            if (lowest == double.MaxValue) { FixFloorStatus = "No controller found: turn one on and try again"; return; }
            double bed = lowest + RotT(baseZ, Total())[1] - ControllerFloorOffset;
            if (bed < 0.1 || bed > 1.5) { FixFloorStatus = string.Format("That's {0:F2} m above the floor: put the controller flat on the bed and try again", bed); return; }
            MeasuredBed = Math.Round(bed, 2);
            FixFloorStatus = string.Format("Bed height: {0:F2} m", bed);
            Engine.Log("Playspace: " + FixFloorStatus + ".");
        }

        // ---- marker at the real centre of the playspace (where the original standing origin is)
        void UpdateMarker(Config c)
        {
            if (!c.MarkCenter)
            {
                if (markerShown && marker != 0) { OpenVR.Overlay.HideOverlay(marker); markerShown = false; }
                return;
            }
            if (marker == 0)
            {
                if (VrOverlay.CreateFrontFacingOverlay(VrOverlay.AppKey + ".center", "OSC Stats playspace centre", ref marker) != EVROverlayError.None) { marker = 0; return; }
                OpenVR.Overlay.SetOverlayWidthInMeters(marker, 0.6f);
                using (System.Drawing.Bitmap b = MarkerImage()) markerTex.Upload(marker, b);
            }
            // the real centre in the current standing space: Z^-1 * baseZ * 0 = -R^T * offset; lying flat on the floor
            double[] p = RotT(baseZ, Total());
            HmdMatrix34_t m = new HmdMatrix34_t();
            m.m0 = 1; m.m1 = 0; m.m2 = 0; m.m3 = (float)-p[0];
            m.m4 = 0; m.m5 = 0; m.m6 = 1; m.m7 = (float)(-p[1] + 0.005);
            m.m8 = 0; m.m9 = -1; m.m10 = 0; m.m11 = (float)-p[2];
            OpenVR.Overlay.SetOverlayTransformAbsolute(marker, ETrackingUniverseOrigin.TrackingUniverseStanding, ref m);
            if (!markerShown) { OpenVR.Overlay.ShowOverlay(marker); markerShown = true; }
        }

        static System.Drawing.Bitmap MarkerImage()
        {
            System.Drawing.Bitmap b = new System.Drawing.Bitmap(256, 256, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(b))
            using (System.Drawing.Pen ring = new System.Drawing.Pen(System.Drawing.Color.FromArgb(200, Theme.Accent), 10))
            using (System.Drawing.Pen cross = new System.Drawing.Pen(System.Drawing.Color.FromArgb(200, Theme.Accent), 6))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(System.Drawing.Color.Transparent);
                g.DrawEllipse(ring, 14, 14, 228, 228);
                g.DrawLine(cross, 128, 70, 128, 186); g.DrawLine(cross, 70, 128, 186, 128);
            }
            return b;
        }

        // ---- the boundary visual (SteamVR setting: collisionBounds / CollisionBoundsFadeDistance; 0 = never shown)
        public static float BoundaryFade()
        {
            EVRSettingsError err = EVRSettingsError.None;
            float v = OpenVR.Settings.GetFloat("collisionBounds", "CollisionBoundsFadeDistance", ref err);
            return err == EVRSettingsError.None ? v : -1;
        }
        public static void SetBoundaryFade(float v)
        {
            EVRSettingsError err = EVRSettingsError.None;
            OpenVR.Settings.SetFloat("collisionBounds", "CollisionBoundsFadeDistance", v, ref err);
        }
    }
}
