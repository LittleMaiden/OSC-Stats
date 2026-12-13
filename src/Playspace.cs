// Playspace tab (C# 5), made from scratch: space drag, reset, gravity, fix floor, hide the boundary, and a
// marker at the real centre of your playspace.
//
// Space Drag works like OpenVR Advanced Settings' (its behavior, not its code): the drag hand is read in SteamVR's raw
// tracking space, and moving the standing and seated origins by its steps makes the world follow the hand. The moved
// playspace is a chaperone preview, shown once for the whole session, so the saved room setup stays intact.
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
        int wantReset, wantGoToCenter, wantRecenter;
        public void RequestGoToCenter() { Interlocked.Exchange(ref wantGoToCenter, 1); }
        // Recenter: moves the saved playspace so where you stand now becomes its center (height unchanged).
        public void RequestRecenter() { Interlocked.Exchange(ref wantRecenter, 1); }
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
        readonly double[] lastHand = new double[3];   // the drag hand in the saved room's axes, last tick
        bool haveLastHand;
        uint lastHandDevice;
        double vy;                              // falling speed (gravity)
        bool wasLeft, wasRight, suppressDrag, roomSetup;
        // Saved floor fix (Playspace > "Restore floor on SteamVR start"): the floor's height is saved after each fix and put
        // back a few seconds after SteamVR starts, and again whenever SteamVR resets the room (a Quest re-detecting its floor).
        bool floorCheckDue, floorSaveCleared; long floorCheckAt = -1, roomSetupSince = -1;
        double lastSavedFloor = double.NaN;   // this run's latest save (the config can lag behind the window saving it)
        internal sealed class FloorSave { public double Meters; }
        FloorSave pendingFloorSave;   // the window saves it (Meters = NaN clears it)
        internal FloorSave TakeFloorSave() { return Interlocked.Exchange(ref pendingFloorSave, null); }
        int playspaceRevision, zeroPoseRevision, roomCommitRevision;
        // the drag preview's recent zero poses (fast drags move it every tick, and the check can see a slightly older one)
        readonly double[][] appliedZ = new double[32][];
        readonly int[] appliedAt = new int[32];
        int appliedNext;
        readonly TrackedDevicePose_t[] checkRaw = new TrackedDevicePose_t[1], checkStanding = new TrackedDevicePose_t[1];

        // Whether SteamVR's standing zero pose is still the one OSC Stats set (the preview's, or the room's when there's
        // no preview). Measured from the headset: raw = Z * standing, so Z.t = raw.t - raw.R * standing.R^T * standing.t.
        // miss is -1 when the headset isn't tracking (then it's assumed unchanged).
        bool SteamVrKeepsOurZeroPose(out double miss)
        {
            miss = -1;
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseRawAndUncalibrated, 0, checkRaw);
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, checkStanding);
            if (!checkRaw[0].bPoseIsValid || !checkStanding[0].bPoseIsValid) return true;
            HmdMatrix34_t r = checkRaw[0].mDeviceToAbsoluteTracking, s = checkStanding[0].mDeviceToAbsoluteTracking;
            double[] st = RotT(s, new double[] { s.m3, s.m7, s.m11 });
            double zx = r.m3 - (r.m0 * st[0] + r.m1 * st[1] + r.m2 * st[2]);
            double zy = r.m7 - (r.m4 * st[0] + r.m5 * st[1] + r.m6 * st[2]);
            double zz = r.m11 - (r.m8 * st[0] + r.m9 * st[1] + r.m10 * st[2]);
            miss = Dist(zx, zy, zz, baseZ.m3, baseZ.m7, baseZ.m11);
            if (preview)
            {
                // the newest preview pose, or any shown in the last second
                int newest = (appliedNext + appliedZ.Length - 1) % appliedZ.Length;
                if (appliedZ[newest] != null) miss = Dist(zx, zy, zz, appliedZ[newest][0], appliedZ[newest][1], appliedZ[newest][2]);
                for (int i = 0; i < appliedZ.Length && miss >= 0.02; i++)
                    if (appliedZ[i] != null && unchecked(Environment.TickCount - appliedAt[i]) < 1000)
                        miss = Math.Min(miss, Dist(zx, zy, zz, appliedZ[i][0], appliedZ[i][1], appliedZ[i][2]));
            }
            return miss < 0.02;
        }

        static double Dist(double ax, double ay, double az, double bx, double by, double bz)
        {
            return Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by) + (az - bz) * (az - bz));
        }
        long nextRoomCheck;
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
                        floorCheckDue = false; floorCheckAt = roomSetupSince = -1;
                        roomSetup = false;
                        nextRoomCheck = 0;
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
                bool fast = activeHand != ETrackedControllerRole.Invalid || falling;
                if (fast != fineTimer) { if (fast) timeBeginPeriod(1); else timeEndPeriod(1); fineTimer = fast; }   // steady 8 ms ticks
                Thread.Sleep(Math.Max(1, (fast ? 8 : 50) - elapsed));
            }
            if (fineTimer) { timeEndPeriod(1); fineTimer = false; }
            CancelPairedFloorCapture("SteamVR disconnected");
            try { if (vr.Connected) ClearPreview(); } catch { }
            try { if (marker != 0 && vr.Connected) OpenVR.Overlay.DestroyOverlay(marker); } catch { }
            InvalidateBase();
            roomSetup = false;
            nextRoomCheck = 0;
            marker = 0; markerShown = false;
        }

        bool falling, fineTimer;
        [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
        [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);
        // SteamVR takes a live playspace write in well under a frame (tested at 80+ a second), so the drag writes every tick
        const int CommitInterval = 7;

        // Drag smoothing: a One Euro filter on the hand (Casiez et al. 2012). Slow, small hand movements, where tracking
        // jitter shows most once multiplied by the sensitivity, are smoothed a lot; fast movements barely lag.
        const double SmoothMinCutoff = 1.2, SmoothBeta = 8, SmoothDerivativeCutoff = 1.0;   // Hz, 1/m, Hz
        readonly double[] smoothHand = new double[3], smoothSpeed = new double[3];

        double[] SmoothHand(double[] hand, double dt, bool restart)
        {
            if (restart || dt <= 0)
            {
                Array.Copy(hand, smoothHand, 3);
                Array.Clear(smoothSpeed, 0, 3);
                return (double[])hand.Clone();
            }
            var result = new double[3];
            for (int axis = 0; axis < 3; axis++)
            {
                double speed = (hand[axis] - smoothHand[axis]) / dt;
                smoothSpeed[axis] += Alpha(SmoothDerivativeCutoff, dt) * (speed - smoothSpeed[axis]);
                double cutoff = SmoothMinCutoff + SmoothBeta * Math.Abs(smoothSpeed[axis]);
                smoothHand[axis] += Alpha(cutoff, dt) * (hand[axis] - smoothHand[axis]);
                result[axis] = smoothHand[axis];
            }
            return result;
        }

        static double Alpha(double cutoff, double dt)
        {
            double tau = 1 / (2 * Math.PI * cutoff);
            return 1 / (1 + tau / dt);
        }

        Config cfg = new Config();
        int dragWritesAtStart;

        void Tick(Config c, double dt, long now, TrackedDevicePose_t[] poses)
        {
            cfg = c;
            ControllerCatalog.Refresh(now);
            foreach (uint d in FloorDevices()) ControllerCatalog.Prefetch(ControllerCatalog.ShapeFor(c.PlayspaceController, d));
            int revision = vr.PlayspaceRevision;
            if (revision != playspaceRevision)
            {
                playspaceRevision = revision;
                nextRoomCheck = 0;
                ClearPreview();
                InvalidateBase();
                suppressDrag = true;
                zeroPoseRevision = vr.ZeroPoseRevision;
            }
            int commitRevision = vr.RoomCommitRevision;
            if (commitRevision != roomCommitRevision)
            {
                roomCommitRevision = commitRevision;
                if (haveBase && !LiveRoomIsOurs())
                {
                    // someone else saved a new room (Room Setup, another app): that's the real room now, so the backup
                    // of the old one is dropped instead of being put back
                    if (backupWritten) { try { File.Delete(BackupFile); } catch { } backupWritten = false; }
                    preview = commitPending = false;
                    InvalidateBase();
                    suppressDrag = true;
                    vr.ReleaseSpaceDrag();
                    zeroPoseRevision = vr.ZeroPoseRevision;
                }
            }
            int zeroRevision = vr.ZeroPoseRevision;
            if (zeroRevision != zeroPoseRevision)
            {
                zeroPoseRevision = zeroRevision;
                // Newer SteamVR sends zero-pose resets while the drag preview changes, and sometimes drops the preview for
                // a moment (you'd flick back to your real space). Never let go of the drag for them: if SteamVR isn't
                // showing OSC Stats' playspace, show it again. Only Room Setup or a universe change starts over.
                double miss = -1;
                if (haveBase && !SteamVrKeepsOurZeroPose(out miss) && now >= reshowPausedUntil)
                {
                    // guard: if SteamVR keeps dropping it (more than 5 times in 3 s), stop fighting it for 5 s
                    if (now - reshowWindowStart > 3000) { reshowWindowStart = now; reshowCount = 0; }
                    if (++reshowCount > 5)
                    {
                        reshowPausedUntil = now + 5000;
                        Engine.Log("Playspace: SteamVR keeps dropping the drag preview; waiting 5 s before showing it again.");
                    }
                    else Apply();
                }
            }
            if (now >= nextRoomCheck)
            {
                nextRoomCheck = now + 500;
                roomSetup = OpenVR.Applications.GetApplicationProcessId("openvr.tool.steamvr_room_setup") != 0;
            }
            if (!roomSetup) roomSetupSince = -1;
            if (roomSetup)
            {
                // Only a Room Setup that stays open (a real one, not a moment's flicker some headsets cause) clears the saved floor.
                if (roomSetupSince < 0) roomSetupSince = now;
                else if (now - roomSetupSince >= 3000 && !floorSaveCleared && !(double.IsNaN(lastSavedFloor) && double.IsNaN(c.SavedFloorHeight)))
                {
                    floorSaveCleared = true; lastSavedFloor = double.NaN;
                    Interlocked.Exchange(ref pendingFloorSave, new FloorSave { Meters = double.NaN });
                    Engine.Log("Playspace: Room Setup is open, so the saved floor fix was cleared.");
                }
                CancelPairedFloorCapture("SteamVR Room Setup is open");
                ClearPreview();
                InvalidateBase();
                if (markerShown) { OpenVR.Overlay.HideOverlay(marker); markerShown = false; }
                Status = "Paused while SteamVR Room Setup is open";
                return;
            }
            if (!haveBase) CaptureBase();
            if (!haveBase) return;
            if (!preview) Apply();

            bool resetFromBinding = vr.ConsumeSpaceReset();
            bool changed = Interlocked.Exchange(ref wantReset, 0) != 0 || resetFromBinding;
            if (changed)
            {
                CancelPairedFloorCapture("playspace was reset");
                Array.Clear(offset, 0, offset.Length);
                vy = 0;
                haveLastHand = false;
                suppressDrag = true;
                vr.ReleaseSpaceDrag();
                Engine.Log("Playspace reset.");
            }
            if (Interlocked.Exchange(ref wantRecenter, 0) != 0 && Recenter(poses)) changed = true;
            if (Interlocked.Exchange(ref wantGoToCenter, 0) != 0 && GoToCenter(poses)) changed = true;
            // Keep the configured height and bed adjustment when resetting drag.
            double newHeight = ManualFloorOffset(c) - (c.BedOn ? c.BedHeight : 0);
            if (Math.Abs(newHeight - height) > 0.0001) { height = newHeight; changed = true; }
            if (changed) Apply();
            if (wantBedMeasure && DateTime.Now >= bedMeasureAt) { wantBedMeasure = false; MeasureBed(poses); }
            else if (wantBedMeasure) FixFloorStatus = "Put a controller flat on the bed… " + Math.Ceiling((bedMeasureAt - DateTime.Now).TotalSeconds) + " s";
            CheckSavedFloor(c, now);
            UpdateFloorRequest(poses);

            // A chosen drag controller is used directly, whatever tracking system it's from; only its own hand's
            // drag button moves it. Auto detect: whichever hand's button is held, with SteamVR's controller for that hand.
            uint chosen = ControllerCatalog.Device(c.PlayspaceController, ETrackedControllerRole.Invalid);
            bool chosenMissing = !string.IsNullOrEmpty(c.PlayspaceController) && chosen == OpenVR.k_unTrackedDeviceIndexInvalid;
            ETrackedControllerRole chosenSide = chosenMissing || string.IsNullOrEmpty(c.PlayspaceController) ? ETrackedControllerRole.Invalid : ControllerCatalog.Side(chosen);
            ETrackedControllerRole hand = SelectHand(c.DragEnabled && !FloorCalibrationActive, chosenSide);
            bool tracked = false;
            changed = false;
            if (hand != ETrackedControllerRole.Invalid)
            {
                // Like OpenVR Advanced Settings: read the hand in SteamVR's raw space, which the drag never moves, in the
                // saved room's axes. Each step of the hand moves the playspace the same way, so the world follows the hand.
                uint device = chosen != OpenVR.k_unTrackedDeviceIndexInvalid ? chosen : OpenVR.System.GetTrackedDeviceIndexForControllerRole(hand);
                OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseRawAndUncalibrated, 0, poses);
                tracked = device < poses.Length && poses[device].bPoseIsValid;
                if (tracked)
                {
                    HmdMatrix34_t m = poses[device].mDeviceToAbsoluteTracking;
                    double[] local = RotT(baseZ, new double[] { m.m3 - baseZ.m3, m.m7 - baseZ.m7, m.m11 - baseZ.m11 });
                    bool continuing = haveLastHand && device == lastHandDevice && hand == activeHand;
                    local = SmoothHand(local, dt, !continuing);
                    if (continuing)
                    {
                        double[] step = { local[0] - lastHand[0], local[1] - lastHand[1], local[2] - lastHand[2] };
                        double length = Math.Sqrt(step[0] * step[0] + step[1] * step[1] + step[2] * step[2]);
                        // a jump this big is a tracking glitch, not a hand movement
                        if (length > 0 && length < 0.5)
                        {
                            double k = c.DragSensitivity;
                            double[] move = Rot(baseZ, new[] { step[0] * k, step[1] * k, step[2] * k });
                            for (int axis = 0; axis < 3; axis++) offset[axis] += move[axis];
                            vy = dt > 0 ? step[1] * k / dt : 0;
                            changed = true;
                        }
                    }
                    Array.Copy(local, lastHand, 3); lastHandDevice = device; haveLastHand = true;
                }
                else { haveLastHand = false; vy = 0; }
            }
            else haveLastHand = false;
            if (hand != activeHand)
            {
                if (hand != ETrackedControllerRole.Invalid)
                {
                    uint used = chosen != OpenVR.k_unTrackedDeviceIndexInvalid ? chosen : OpenVR.System.GetTrackedDeviceIndexForControllerRole(hand);
                    dragWritesAtStart = writes;
                    DebugLog.Write(DebugLog.Playspace, "Drag start: " + (hand == ETrackedControllerRole.LeftHand ? "left" : "right") + " button, device " + used +
                        " (" + ControllerCatalog.ShapeFor("", used) + "), controller setting \"" + ControllerCatalog.Label(c.PlayspaceController) + "\"" +
                        (chosenMissing ? " (not connected: auto)" : "") + ", sensitivity " + c.DragSensitivity + (previewFallback ? ", preview fallback" : "") + ".");
                }
                else if (activeHand != ETrackedControllerRole.Invalid)
                    DebugLog.Write(DebugLog.Playspace, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Drag stop: {0} writes, now {1:F3} m from the real space{2}.", writes - dragWritesAtStart,
                        Math.Sqrt(offset[0] * offset[0] + offset[1] * offset[1] + offset[2] * offset[2]), tracked ? "" : " (controller lost tracking)"));
            }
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
            FlushCommit();
            Moved = Math.Abs(offset[0]) + Math.Abs(offset[1]) + Math.Abs(offset[2]) > 0.001;
            if (hand != ETrackedControllerRole.Invalid)
                Status = tracked ? (hand == ETrackedControllerRole.LeftHand ? "Dragging (left hand)" : "Dragging (right hand)") : "Waiting for controller tracking";
            else
                Status = falling ? "Falling…" :
                    Moved ? string.Format("Moved {0:F2} m from the real space", Math.Sqrt(offset[0] * offset[0] + offset[1] * offset[1] + offset[2] * offset[2])) : "In your real space";
            if (chosenMissing && hand == ETrackedControllerRole.Invalid) Status += " · drag controller not connected, using either hand";
        }

        ETrackedControllerRole SelectHand(bool enabled, ETrackedControllerRole only)
        {
            bool left = vr.DragLeftHeld && only != ETrackedControllerRole.RightHand, right = vr.DragRightHeld && only != ETrackedControllerRole.LeftHand;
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

        // Recenter: moves the saved playspace itself (its center, the boundary and the seated origin) so its center is
        // where you're standing now, and saves that to SteamVR like Room Setup would. Facing direction and floor height
        // stay the same, and any drag is kept on top of the new center.
        bool Recenter(TrackedDevicePose_t[] poses)
        {
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseRawAndUncalibrated, 0, poses);
            if (!poses[0].bPoseIsValid) { Status = "Recenter: the headset isn't tracking"; return false; }
            HmdMatrix34_t raw = poses[0].mDeviceToAbsoluteTracking;
            // where you really stand in the saved room's own coordinates: p = R^T (raw - t0)
            double[] p = RotT(baseZ, new double[] { raw.m3 - baseZ.m3, raw.m7 - baseZ.m7, raw.m11 - baseZ.m11 });
            double px = p[0], pz = p[2];
            // move the room's origin there (horizontally only): t0' = t0 + R (px, 0, pz)
            double[] delta = Rot(baseZ, new[] { px, 0, pz });
            HmdMatrix34_t z = Translate(baseZ, delta);
            HmdMatrix34_t seated = haveSeated ? Translate(baseSeated, delta) : baseSeated;
            // Written straight over the working copy (the preview stays shown) and saved. The boundary is stored relative
            // to the center, so it's shifted back to stay on your real walls.
            CVRChaperoneSetup cs = OpenVR.ChaperoneSetup;
            CancelPairedFloorCapture("playspace was recentered");
            cs.SetWorkingStandingZeroPoseToRawTrackingPose(ref z);
            if (haveSeated) cs.SetWorkingSeatedZeroPoseToRawTrackingPose(ref seated);
            HmdQuad_t[] bounds = baseBounds;
            if (baseBounds.Length > 0)
            {
                double[] shift = RotT(baseZ, delta);
                bounds = new HmdQuad_t[baseBounds.Length];
                for (int i = 0; i < bounds.Length; i++)
                {
                    HmdQuad_t q = baseBounds[i];
                    q.vCorners0 = Shift(q.vCorners0, shift); q.vCorners1 = Shift(q.vCorners1, shift);
                    q.vCorners2 = Shift(q.vCorners2, shift); q.vCorners3 = Shift(q.vCorners3, shift);
                    bounds[i] = q;
                }
                cs.SetWorkingCollisionBoundsInfo(bounds);
            }
            CommitLive(cs, "recenter");
            baseZ = z; baseBounds = bounds;
            if (haveSeated) baseSeated = seated;
            if (backupWritten) WriteBackup(baseZ, baseBounds);   // the recentered room is now the real one
            vy = 0;
            haveLastHand = false;
            suppressDrag = true;
            vr.ReleaseSpaceDrag();
            Engine.Log(string.Format("Playspace recentered: the center moved {0:F2} m to where you're standing.", Math.Sqrt(px * px + pz * pz)));
            return true;   // re-applies any drag offset on top of the new center
        }

        void CaptureBase()
        {
            // Works with whatever space SteamVR is using. Room Setup is up to you and never required: without a saved
            // room, the standing space SteamVR is using right now (from your headset's own tracking) is the base.
            CVRChaperoneSetup cs = OpenVR.ChaperoneSetup;
            cs.RevertWorkingCopy();
            HmdMatrix34_t z = new HmdMatrix34_t();
            if (!cs.GetWorkingStandingZeroPoseToRawTrackingPose(ref z) || !IsPose(z)) z = CurrentStandingZeroPose();
            HmdQuad_t[] b;
            if (!cs.GetWorkingCollisionBoundsInfo(out b)) b = null;
            baseZ = z; baseBounds = b ?? new HmdQuad_t[0];
            haveSeated = cs.GetWorkingSeatedZeroPoseToRawTrackingPose(ref baseSeated);
            DebugLog.Write(DebugLog.Playspace, "Base captured: chaperone " + OpenVR.Chaperone.GetCalibrationState() + ", standing zero " + DebugLog.Pose(z) +
                ", " + baseBounds.Length + " boundary walls, seated origin " + (haveSeated ? "set" : "none") + ".");
            // A backup left behind means OSC Stats (or an older build) stopped while you were moved: put the real room back.
            if (LoadBackup(out z, out b))
            {
                cs.SetWorkingStandingZeroPoseToRawTrackingPose(ref z);
                cs.SetWorkingCollisionBoundsInfo(b);
                CommitLive(cs, "restore real room from backup");
                baseZ = z; baseBounds = b;
                File.Delete(BackupFile);
                backupWritten = false;
                Engine.Log("Playspace: restored your real room from the backup (OSC Stats had stopped while you were moved).");
            }
            floorCheckDue = true; floorCheckAt = -1;   // SteamVR started or reset the room: check the floor once it settles
            haveBase = true;
        }

        static bool IsPose(HmdMatrix34_t m)
        {
            double c0 = m.m0 * m.m0 + m.m4 * m.m4 + m.m8 * m.m8, c1 = m.m1 * m.m1 + m.m5 * m.m5 + m.m9 * m.m9;
            return Math.Abs(c0 - 1) < 0.05 && Math.Abs(c1 - 1) < 0.05;
        }

        // The standing zero pose SteamVR is using now: the inverse of raw zero -> standing, or the raw origin
        static HmdMatrix34_t CurrentStandingZeroPose()
        {
            HmdMatrix34_t r = OpenVR.System.GetRawZeroPoseToStandingAbsoluteTrackingPose();
            if (!IsPose(r))
                return new HmdMatrix34_t { m0 = 1, m5 = 1, m10 = 1 };
            // inverse of [R | t] is [R^T | -R^T t]
            return new HmdMatrix34_t
            {
                m0 = r.m0, m1 = r.m4, m2 = r.m8, m3 = -(r.m0 * r.m3 + r.m4 * r.m7 + r.m8 * r.m11),
                m4 = r.m1, m5 = r.m5, m6 = r.m9, m7 = -(r.m1 * r.m3 + r.m5 * r.m7 + r.m9 * r.m11),
                m8 = r.m2, m9 = r.m6, m10 = r.m10, m11 = -(r.m2 * r.m3 + r.m6 * r.m7 + r.m10 * r.m11)
            };
        }

        void InvalidateBase()
        {
            haveBase = haveSeated = preview = falling = Moved = false;
            Array.Clear(offset, 0, offset.Length);
            height = vy = 0;
            activeHand = ETrackedControllerRole.Invalid;
            haveLastHand = false;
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

        // Only the standing origin is ever written to the preview, like OpenVR Advanced Settings in standing mode. SteamVR
        // answers a changed seated origin or boundary with zero-pose resets that drop the preview (and writing them again
        // looped: you flickered between the dragged and the real space). The boundary is stored relative to the standing
        // origin, so it moves with the dragged world; Reset space puts it back.
        long reshowWindowStart, reshowPausedUntil;
        int reshowCount;

        // The moved playspace is written straight into SteamVR's live playspace. A chaperone preview isn't used any more:
        // current SteamVR drops it about 5 times a second (each time with a zero-pose reset), which flicked you back to
        // your real space. Your real room is backed up before the first move and put back by Reset space, on exit, and on
        // the next start after a crash. The drag writes every tick (about 120 a second).
        bool backupWritten, commitPending;
        int lastCommit;

        void Apply()
        {
            double[] total = Total();
            HmdMatrix34_t z = Translate(baseZ, total);
            bool atBase = Math.Abs(total[0]) + Math.Abs(total[1]) + Math.Abs(total[2]) < 0.00001;
            preview = true;   // OSC Stats' playspace is in effect
            appliedZ[appliedNext] = new double[] { z.m3, z.m7, z.m11 };
            appliedAt[appliedNext] = Environment.TickCount;
            appliedNext = (appliedNext + 1) % appliedZ.Length;
            if (atBase && !backupWritten) { commitPending = false; return; }   // SteamVR already has the real room
            if (unchecked(Environment.TickCount - lastCommit) < CommitInterval) { commitPending = true; return; }
            Commit(z, atBase);
        }

        void Commit(HmdMatrix34_t z, bool atBase)
        {
            CVRChaperoneSetup cs = OpenVR.ChaperoneSetup;
            if (!atBase && !backupWritten)
            {
                WriteBackup(baseZ, baseBounds);
                backupWritten = true;
            }
            cs.SetWorkingStandingZeroPoseToRawTrackingPose(ref z);
            CommitLive(cs, atBase ? "back to the real room" : "drag");
            lastCommit = Environment.TickCount;
            commitPending = false;
            if (atBase && backupWritten)
            {
                try { File.Delete(BackupFile); } catch { }
                backupWritten = false;
            }
        }

        // Zero poses OSC Stats saved in the last few seconds. SteamVR answers each commit with "room setup committed",
        // which must not be taken for a new room (that was the drag flicking back and forth).
        readonly double[][] ownCommits = new double[64][];
        readonly int[] ownCommitAt = new int[64];
        int ownCommitNext;

        void RecordOwnCommit(HmdMatrix34_t z)
        {
            ownCommits[ownCommitNext] = new double[] { z.m0, z.m1, z.m2, z.m3, z.m4, z.m5, z.m6, z.m7, z.m8, z.m9, z.m10, z.m11 };
            ownCommitAt[ownCommitNext] = Environment.TickCount;
            ownCommitNext = (ownCommitNext + 1) % ownCommits.Length;
        }

        bool LiveRoomIsOurs()
        {
            CVRChaperoneSetup cs = OpenVR.ChaperoneSetup;
            cs.RevertWorkingCopy();
            HmdMatrix34_t z = new HmdMatrix34_t();
            if (!cs.GetWorkingStandingZeroPoseToRawTrackingPose(ref z)) return false;
            double[] live = { z.m0, z.m1, z.m2, z.m3, z.m4, z.m5, z.m6, z.m7, z.m8, z.m9, z.m10, z.m11 };
            for (int i = 0; i < ownCommits.Length; i++)
            {
                double[] o = ownCommits[i];
                if (o == null || unchecked(Environment.TickCount - ownCommitAt[i]) > 5000) continue;
                bool same = true;
                for (int k = 0; k < 12 && same; k++) same = Math.Abs(o[k] - live[k]) < 0.001;
                if (same) return true;
            }
            return false;
        }

        // a commit that was held back by the 30-a-second limit
        void FlushCommit()
        {
            if (commitPending && haveBase && unchecked(Environment.TickCount - lastCommit) >= CommitInterval) Apply();
        }

        static void WriteBackup(HmdMatrix34_t z, HmdQuad_t[] bounds)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var lines = new List<string>();
            float[] m = { z.m0, z.m1, z.m2, z.m3, z.m4, z.m5, z.m6, z.m7, z.m8, z.m9, z.m10, z.m11 };
            lines.Add(string.Join(" ", Array.ConvertAll(m, v => v.ToString("R", ci))));
            foreach (HmdQuad_t q in bounds)
                foreach (HmdVector3_t c in new[] { q.vCorners0, q.vCorners1, q.vCorners2, q.vCorners3 })
                    lines.Add(c.v0.ToString("R", ci) + " " + c.v1.ToString("R", ci) + " " + c.v2.ToString("R", ci));
            Directory.CreateDirectory(Path.GetDirectoryName(BackupFile));
            File.WriteAllLines(BackupFile, lines.ToArray());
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
            CVRChaperoneSetup cs = OpenVR.ChaperoneSetup;
            if (backupWritten) Commit(baseZ, true);   // put the real room back and remove the backup
            if (previewFallback) { cs.HideWorkingSetPreview(); previewFallback = false; DebugLog.Write(DebugLog.Playspace, "Preview fallback cleared."); }
            cs.RevertWorkingCopy();
            preview = commitPending = false;
        }

        // Every playspace change is applied; none is turned down. SteamVR sometimes won't take a live write (often when no
        // room was ever saved, e.g. a Quest over Virtual Desktop or Steam Link): then the room data it wants (play area
        // size, seated origin) is filled in and the change written again, and if SteamVR still refuses, the change is
        // shown as a chaperone preview, which SteamVR uses the same way. Live writes are tried again every 3 s.
        bool previewFallback;
        int nextLiveRetry, writes;

        void CommitLive(CVRChaperoneSetup cs, string what)
        {
            HmdMatrix34_t z = new HmdMatrix34_t();
            bool hasZero = cs.GetWorkingStandingZeroPoseToRawTrackingPose(ref z);
            if (hasZero) RecordOwnCommit(z);
            writes++;
            if (!previewFallback || unchecked(Environment.TickCount - nextLiveRetry) >= 0)
            {
                if (cs.CommitWorkingCopy(EChaperoneConfigFile.Live))
                {
                    if (previewFallback)
                    {
                        previewFallback = false;
                        cs.HideWorkingSetPreview();
                        DebugLog.Write(DebugLog.Playspace, what + ": SteamVR takes live writes again; preview fallback off.");
                    }
                    return;
                }
                float w = 0, h = 0;
                bool area = cs.GetWorkingPlayAreaSize(ref w, ref h) && w > 0 && h > 0;
                HmdMatrix34_t seated = new HmdMatrix34_t();
                bool hasSeated = cs.GetWorkingSeatedZeroPoseToRawTrackingPose(ref seated) && IsPose(seated);
                if (!previewFallback)
                    DebugLog.Write(DebugLog.Playspace, what + ": SteamVR refused the live write (chaperone " + OpenVR.Chaperone.GetCalibrationState() +
                        ", play area " + (area ? DebugLog.F(w) + " x " + DebugLog.F(h) : "none") + ", seated origin " + (hasSeated ? "set" : "none") +
                        ", standing zero " + (hasZero ? DebugLog.Pose(z) : "none") + "). Filling in the missing room data and writing again.");
                if (!area) cs.SetWorkingPlayAreaSize(2, 2);
                if (!hasSeated && hasZero) cs.SetWorkingSeatedZeroPoseToRawTrackingPose(ref z);
                if (cs.CommitWorkingCopy(EChaperoneConfigFile.Live))
                {
                    DebugLog.Write(DebugLog.Playspace, what + ": live write accepted with the filled-in room data.");
                    if (previewFallback) { previewFallback = false; cs.HideWorkingSetPreview(); }
                    return;
                }
                if (!previewFallback)
                {
                    DebugLog.Write(DebugLog.Playspace, what + ": still refused; applying it as a chaperone preview (live write retried every 3 s).");
                    Engine.Log("Playspace: SteamVR won't save this change, so OSC Stats applies it as a preview instead.");
                }
                previewFallback = true;
                nextLiveRetry = Environment.TickCount + 3000;
            }
            cs.ShowWorkingSetPreview();
        }

        static double[] Rot(HmdMatrix34_t m, double[] v)
        {
            return new[] { m.m0 * v[0] + m.m1 * v[1] + m.m2 * v[2], m.m4 * v[0] + m.m5 * v[1] + m.m6 * v[2], m.m8 * v[0] + m.m9 * v[1] + m.m10 * v[2] };
        }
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
                        if (tall > 0) heightSamples.Add(tall);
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
                        DebugLog.Write(DebugLog.Calibration, "Height: " + heightSamples.Count + " samples, median " + DebugLog.F(measured) + " m, spread " + DebugLog.F(Spread(heightSamples)) + " m.");
                        if (!CommitFloor(pendingFloorY)) return;
                        CalibratedHeightCentimeters = Math.Max(1, Math.Min(250, (int)Math.Round(measured * 100)));
                        Interlocked.Exchange(ref pendingMeasuredHeight, CalibratedHeightCentimeters);
                        wantHeightCal = false; heightStandPhase = false;
                        FloorCalibrationActive = FloorStandPhase = false; FloorCalibrationProgress = 100;
                        FixFloorStatus = string.Format("Your height: about {0:F2} m · floor calibrated", measured);
                        if (vr != null && vr.Connected) vr.ShowCalibrationMessage("Height calibrated: " + measured.ToString("0.00") + " m");
                        Engine.Log("Height calibration: " + FixFloorStatus + ".");
                        return;
                    }
                    if (now >= standDeadline && heightSamples.Count > 0)
                    {
                        // not perfectly still: use what was measured instead of turning it down
                        double measured = Median(heightSamples);
                        DebugLog.Write(DebugLog.Calibration, "Height: headset not fully still (spread " + DebugLog.F(Spread(heightSamples)) + " m over " +
                            heightSamples.Count + " samples); using the median " + DebugLog.F(measured) + " m.");
                        if (!CommitFloor(pendingFloorY)) return;
                        CalibratedHeightCentimeters = Math.Max(1, Math.Min(250, (int)Math.Round(measured * 100)));
                        Interlocked.Exchange(ref pendingMeasuredHeight, CalibratedHeightCentimeters);
                        wantHeightCal = false; heightStandPhase = false;
                        FloorCalibrationActive = FloorStandPhase = false; FloorCalibrationProgress = 100;
                        FixFloorStatus = string.Format("Your height: about {0:F2} m · floor calibrated", measured);
                        if (vr != null && vr.Connected) vr.ShowCalibrationMessage("Height calibrated: " + measured.ToString("0.00") + " m");
                        Engine.Log("Height calibration: " + FixFloorStatus + ".");
                    }
                    else if (now >= standDeadline)
                    {
                        // the headset gave no height at all: the floor is still done
                        DebugLog.Write(DebugLog.Calibration, "Height: no headset height samples (headset not tracking); floor applied without a height.");
                        if (!CommitFloor(pendingFloorY)) return;
                        wantHeightCal = false; heightStandPhase = false;
                        FloorCalibrationActive = FloorStandPhase = false; FloorCalibrationProgress = 100;
                        FixFloorStatus = "Floor calibrated · the headset's height couldn't be read";
                        Engine.Log("Height calibration: " + FixFloorStatus + ".");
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
            if (now >= floorCaptureDeadline && floorPair.Partial(out floorY))
            {
                DebugLog.Write(DebugLog.Calibration, "Floor (both controllers): not fully steady in time; using the average so far, " + DebugLog.F(floorY) + " m.");
                return true;
            }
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
            double leftLift = left < poses.Length ? ControllerCatalog.Lift(ControllerCatalog.ShapeFor(cfg.PlayspaceController, left), poses[left].mDeviceToAbsoluteTracking) : ControllerCatalog.DefaultLift;
            double rightLift = right < poses.Length ? ControllerCatalog.Lift(ControllerCatalog.ShapeFor(cfg.PlayspaceController, right), poses[right].mDeviceToAbsoluteTracking) : ControllerCatalog.DefaultLift;
            FloorPairCapture.Result result = floorPair.Observe(poses, left, right, RotT(baseZ, Total())[1], leftLift, rightLift, now, out floorY);
            FloorCalibrationProgress = floorPair.Progress;
            if (result == FloorPairCapture.Result.Ready)
            {
                DebugLog.Write(DebugLog.Calibration, "Floor (both controllers): devices " + left + " / " + right + ", model lifts " + DebugLog.F(leftLift) + " / " +
                    DebugLog.F(rightLift) + " m, floor " + DebugLog.F(floorY) + " m from the current floor.");
                return true;
            }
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
            const double MaxMotion = 0.015;
            const double SteadySeconds = 1;
            HmdVector3_t leftAnchor, rightAnchor;
            uint leftDevice, rightDevice;
            DateTime firstSample, lastSample;
            double sum;
            int count;
            public int Progress { get; private set; }

            public void Reset() { count = 0; sum = 0; Progress = 0; }
            // what was captured so far, for when time runs out
            public bool Partial(out double floorY) { floorY = count > 0 ? sum / count : double.NaN; return count > 0; }

            internal Result Observe(TrackedDevicePose_t[] poses, uint left, uint right, double offsetY, double leftLift, double rightLift, DateTime now, out double floorY)
            {
                floorY = double.NaN;
                if (left == right || !Tracked(poses, left) || !Tracked(poses, right)) { Reset(); return Result.Tracking; }
                HmdVector3_t leftPosition = Position(poses[left].mDeviceToAbsoluteTracking, offsetY, leftLift);
                HmdVector3_t rightPosition = Position(poses[right].mDeviceToAbsoluteTracking, offsetY, rightLift);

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

            static HmdVector3_t Position(HmdMatrix34_t pose, double offsetY, double lift)
            { return new HmdVector3_t { v0 = pose.m3, v1 = (float)(pose.m7 + offsetY - lift), v2 = pose.m11 }; }

            static bool Moved(HmdVector3_t a, HmdVector3_t b)
            {
                float x = a.v0 - b.v0, y = a.v1 - b.v1, z = a.v2 - b.v2;
                return !(x * x + y * y + z * z <= MaxMotion * MaxMotion);
            }
        }

        bool CommitFloor(double floorY)
        {
            try { MoveFloor(floorY); return true; }
            catch (Exception e) { wantFixFloor = wantHeightCal = heightStandPhase = false; FloorCalibrationActive = FloorTriggerDetected = FloorStandPhase = false; FloorCalibrationProgress = 0; FixFloorStatus = e.Message; Engine.Log("Playspace calibration failed: " + e.Message); DebugLog.Write(DebugLog.Calibration, "Floor write failed: " + e); return false; }
        }

        bool TryControllerFloorSample(TrackedDevicePose_t[] poses, out double floorY)
        {
            floorY = double.NaN;
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
            double lowest = LowestControllerPoint(poses);
            if (lowest == double.MaxValue) return false;
            double shiftY = RotT(baseZ, Total())[1];
            floorY = lowest + shiftY;
            DebugLog.Write(DebugLog.Calibration, "Floor (one controller): floor is " + DebugLog.F(floorY) + " m from the current floor.");
            return true;
        }

        // The floor controller(s): the chosen one when it's connected (any tracking system), else SteamVR's two hands
        List<uint> FloorDevices()
        {
            var list = new List<uint>();
            uint chosen = ControllerCatalog.Device(cfg.PlayspaceController, ETrackedControllerRole.Invalid);
            if (chosen != OpenVR.k_unTrackedDeviceIndexInvalid) { list.Add(chosen); return list; }
            foreach (ETrackedControllerRole role in new[] { ETrackedControllerRole.LeftHand, ETrackedControllerRole.RightHand })
            {
                uint idx = OpenVR.System.GetTrackedDeviceIndexForControllerRole(role);
                if (idx < OpenVR.k_unMaxTrackedDeviceCount && !list.Contains(idx)) list.Add(idx);
            }
            return list;
        }

        // Lowest point of the floor controller(s) in standing space, from each one's 3D model lying the way it is
        double LowestControllerPoint(TrackedDevicePose_t[] poses)
        {
            double lowest = double.MaxValue;
            foreach (uint idx in FloorDevices())
            {
                if (idx >= poses.Length || !poses[idx].bPoseIsValid) continue;
                HmdMatrix34_t pose = poses[idx].mDeviceToAbsoluteTracking;
                string model = ControllerCatalog.ShapeFor(cfg.PlayspaceController, idx);
                double lift = ControllerCatalog.Lift(model, pose);
                DebugLog.Write(DebugLog.Calibration, "Floor controller: device " + idx + ", model " + model + ", lift " + DebugLog.F(lift) + " m, " + DebugLog.Pose(pose));
                lowest = Math.Min(lowest, pose.m7 - lift);
            }
            return lowest;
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

        // The standing origin's height along its own up axis, in SteamVR's raw space: what a floor fix changes.
        static double FloorHeight(HmdMatrix34_t z) { return z.m1 * z.m3 + z.m5 * z.m7 + z.m9 * z.m11; }

        // Saves the floor's height now (after a fix); the window writes it to the config.
        void SaveFloorFix()
        {
            double height = FloorHeight(baseZ);
            lastSavedFloor = height; floorSaveCleared = false;
            Interlocked.Exchange(ref pendingFloorSave, new FloorSave { Meters = height });
            DebugLog.Write(DebugLog.Calibration, "Floor fix saved: standing origin " + DebugLog.F(height) + " m up.");
        }

        // A few seconds after SteamVR starts or resets the room (tracking settles first): if the floor isn't where the
        // last fix put it, move it back there.
        void CheckSavedFloor(Config c, long now)
        {
            if (!floorCheckDue || FloorCalibrationActive || !haveBase) return;
            if (floorCheckAt < 0) { floorCheckAt = now + 3000; return; }
            if (now < floorCheckAt) return;
            floorCheckDue = false;
            double saved = floorSaveCleared ? double.NaN : !double.IsNaN(lastSavedFloor) ? lastSavedFloor : c.SavedFloorHeight;
            if (!c.RestoreFloor || double.IsNaN(saved)) return;
            double move = saved - FloorHeight(baseZ);
            if (Math.Abs(move) < 0.005) return;
            MoveFloor(move);
            FixFloorStatus = "Restored your saved floor (" + (move * 100).ToString("+0.0;−0.0;0.0", System.Globalization.CultureInfo.InvariantCulture) + " cm).";
            Engine.Log("Playspace: restored your saved floor (moved " + DebugLog.F(move) + " m).");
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
                DebugLog.Write(DebugLog.Calibration, "Floor: moving the standing origin " + DebugLog.F(floorY) + " m along its up axis. Old " + DebugLog.Pose(baseZ) + ", new " + DebugLog.Pose(floor));
                CommitLive(cs, "fix floor");
                baseZ = floor;
                SaveFloorFix();
                if (backupWritten) WriteBackup(baseZ, baseBounds);
            }
            finally { Apply(); }
        }

        void MeasureBed(TrackedDevicePose_t[] poses)
        {
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
            double lowest = LowestControllerPoint(poses);
            if (lowest == double.MaxValue) { FixFloorStatus = "No controller found: turn one on and try again"; return; }
            double bed = lowest + RotT(baseZ, Total())[1];
            DebugLog.Write(DebugLog.Calibration, "Bed: measured " + DebugLog.F(bed) + " m above the floor.");
            bed = Math.Max(0, Math.Min(1.5, bed));   // the bed height setting's range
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
