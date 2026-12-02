// Playspace tab (C# 5), made from scratch: space drag, reset, gravity, fix floor, hide the boundary, and a
// marker at the real centre of your playspace.
//
// How it moves you: SteamVR's "standing zero pose" says where the standing space sits in raw tracking space
// (raw = Z * standing). Dragging adds your hand's movement to Z's position, so the world follows your hand.
// The boundary (chaperone) stays at its real place in the room: its corners are re-placed as Z changes.
// Changes go to SteamVR's live chaperone; Reset (and closing OSC Stats or SteamVR) puts the original back.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Valve.VR;

namespace OscStats
{
    public class Playspace
    {
        public volatile string Status = "";
        public volatile bool Moved;              // the space is offset from where it started
        volatile bool wantReset, wantFixFloor;
        public void RequestReset() { wantReset = true; }
        public void RequestFixFloor() { BeginFloorRequest(AutoHeightCalibration); }
        // height calibration: a controller on the floor, you standing up straight -> floor fixed and your height measured
        public void RequestHeightCal() { BeginFloorRequest(true); }
        volatile bool wantHeightCal;
        // bed height: a controller lying on the bed -> its height above the real floor
        public void RequestBedMeasure() { wantBedMeasure = true; bedMeasureAt = DateTime.Now.AddSeconds(3); }
        volatile bool wantBedMeasure; DateTime bedMeasureAt;
        public double MeasuredBed = double.NaN;      // set after a measurement; the window saves it and clears it
        public volatile int CalibratedHeightCentimeters = -1;
        DateTime triggerHeldAt, standUntil, standDeadline;
        uint floorController = OpenVR.k_unTrackedDeviceIndexInvalid;
        bool heightStandPhase;
        double pendingFloorY;
        readonly object floorRequestLock = new object();
        List<double> floorSamples = new List<double>(), heightSamples = new List<double>();
        readonly Dictionary<uint, int> triggerAxes = new Dictionary<uint, int>();
        public volatile string FixFloorStatus = "";
        public volatile bool FloorCalibrationActive, FloorTriggerDetected, FloorStandPhase;
        public volatile bool AutoHeightCalibration;
        public volatile int FloorCalibrationProgress;

        void BeginFloorRequest(bool height)
        {
            lock (floorRequestLock)
            {
                wantHeightCal = height; wantFixFloor = !height;
                floorController = OpenVR.k_unTrackedDeviceIndexInvalid; heightStandPhase = false;
                floorSamples.Clear(); heightSamples.Clear();
                FloorCalibrationActive = true; FloorTriggerDetected = FloorStandPhase = false; FloorCalibrationProgress = 0;
                FixFloorStatus = "Put a controller on the floor, then hold its trigger for 3 seconds";
            }
        }

        Thread thread;
        volatile bool running;
        Func<Config> getConfig;
        VrOverlay vr;

        // the original zero pose and boundary (in the original standing space)
        HmdMatrix34_t baseZ; bool haveBase;
        HmdQuad_t[] baseBounds;
        double[] offset = new double[3];        // added to Z's position (raw tracking space, metres)
        double vy;                              // falling speed (gravity)
        double[] lastHand; string lastHandSide;
        ulong marker;
        readonly OverlayTexture markerTex = new OverlayTexture();
        bool markerShown;

        public void Start(VrOverlay vrOverlay, Func<Config> cfg)
        {
            vr = vrOverlay; getConfig = cfg;
            if (running) return;
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "Playspace" };
            thread.Start();
        }

        // SteamVR closing / app quitting: put the original space back
        public void Stop()
        {
            running = false;
            if (thread != null) thread.Join(1000);
            thread = null;
        }

        void Loop()
        {
            DateTime last = DateTime.Now;
            TrackedDevicePose_t[] poses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
            while (running)
            {
                DateTime now = DateTime.Now;
                double dt = Math.Min(0.1, (now - last).TotalSeconds); last = now;
                try
                {
                    if (!vr.Connected || OpenVR.ChaperoneSetup == null) { haveBase = false; Thread.Sleep(200); continue; }
                    Config c = getConfig();
                    Tick(c, dt, poses);
                    UpdateMarker(c);
                }
                catch (Exception e) { Status = "Playspace error: " + e.Message; Thread.Sleep(500); }
                Thread.Sleep(dragging || falling ? 11 : 50);   // ~90 Hz while moving
            }
            try { if (haveBase && vr.Connected) Restore(); } catch { }
            try { if (marker != 0 && vr.Connected) OpenVR.Overlay.DestroyOverlay(marker); } catch { }
            marker = 0;
        }

        bool dragging, falling;

        void Tick(Config c, double dt, TrackedDevicePose_t[] poses)
        {
            AutoHeightCalibration = c.AutoHeightCalibration;
            if (!haveBase) CaptureBase();
            if (!haveBase) return;

            if (wantReset) { wantReset = false; offset = new double[3]; vy = 0; Apply(); Status = "Space reset"; Engine.Log("Playspace reset."); }
            // height adjustment (Playspace tab): applied whenever it changes
            // bed mode lowers you by the bed's height, so lying on the bed puts you on the game's floor
            double wantHeight = c.SpaceHeight - (c.BedOn ? c.BedHeight : 0);
            if (Math.Abs(wantHeight - height) > 0.0001) { height = wantHeight; Apply(); }
            if (wantBedMeasure && DateTime.Now >= bedMeasureAt) { wantBedMeasure = false; MeasureBed(poses); }
            else if (wantBedMeasure) FixFloorStatus = "Put a controller flat on the bed… " + Math.Ceiling((bedMeasureAt - DateTime.Now).TotalSeconds) + " s";
            UpdateFloorRequest(poses);
            if (vr.ResetSpacePressed) { vr.ResetSpacePressed = false; wantReset = true; }

            // ---- space drag: the held hand's movement (raw tracking space) moves the world with it
            string side = c.DragEnabled ? (vr.DragRightHeld ? "right" : vr.DragLeftHeld ? "left" : null) : null;
            bool changed = false;
            if (side != null)
            {
                uint idx = OpenVR.System.GetTrackedDeviceIndexForControllerRole(side == "right" ? ETrackedControllerRole.RightHand : ETrackedControllerRole.LeftHand);
                OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseRawAndUncalibrated, 0, poses);
                if (idx < poses.Length && poses[idx].bPoseIsValid)
                {
                    HmdMatrix34_t m = poses[idx].mDeviceToAbsoluteTracking;
                    double[] hand = { m.m3, m.m7, m.m11 };
                    if (lastHand != null && lastHandSide == side)
                    {
                        double s = c.DragSensitivity;
                        double[] d = { (hand[0] - lastHand[0]) * s, (hand[1] - lastHand[1]) * s, (hand[2] - lastHand[2]) * s };
                        for (int i = 0; i < 3; i++) offset[i] += d[i];
                        if (dt > 0) vy = d[1] / dt;   // keep the vertical speed for gravity after letting go
                        changed = true;
                    }
                    lastHand = hand; lastHandSide = side;
                }
                dragging = true;
            }
            else { lastHand = null; dragging = false; }

            // ---- gravity: when you're above the floor (dragged up), fall back down to it
            falling = false;
            if (!dragging && c.GravityOn && offset[1] < -0.0005)
            {
                vy += c.Gravity * dt;                 // offset.y < 0 = you're raised; gravity pushes it back to 0
                offset[1] += vy * dt;
                if (offset[1] >= 0) { offset[1] = 0; vy = 0; }
                falling = true; changed = true;
            }
            else if (!dragging) vy = 0;

            if (changed) Apply();
            Moved = Math.Abs(offset[0]) + Math.Abs(offset[1]) + Math.Abs(offset[2]) > 0.001;
            if (!wantReset && !Status.StartsWith("Playspace error"))
                Status = dragging ? "Dragging (" + side + " hand)" : falling ? "Falling…" :
                         Moved ? string.Format("Moved {0:F2} m from the real space", Math.Sqrt(offset[0] * offset[0] + offset[1] * offset[1] + offset[2] * offset[2])) : "In your real space";
        }

        void CaptureBase()
        {
            CVRChaperoneSetup cs = OpenVR.ChaperoneSetup;
            cs.RevertWorkingCopy();
            HmdMatrix34_t z = new HmdMatrix34_t();
            if (!cs.GetWorkingStandingZeroPoseToRawTrackingPose(ref z)) { Status = "SteamVR has no playspace set up (run Room Setup)"; return; }
            HmdQuad_t[] b;
            cs.GetWorkingCollisionBoundsInfo(out b);
            baseZ = z; baseBounds = b ?? new HmdQuad_t[0];
            offset = new double[3]; vy = 0;
            haveBase = true;
            Status = "In your real space";
            // SteamVR closed while the space was moved last time: put the real one back from the backup
            if (LoadBackup(ref baseZ, ref baseBounds)) { Apply(); Engine.Log("Playspace: put your real space back (it was still moved from last time)."); }
        }

        // ---- backup of the real space while it's moved (so a crash or SteamVR closing can't leave it moved)
        static readonly string BackupFile = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OSC Stats\playspace_backup.txt");
        bool backedUp;

        void SaveBackup()
        {
            try
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                float[] zz = { baseZ.m0, baseZ.m1, baseZ.m2, baseZ.m3, baseZ.m4, baseZ.m5, baseZ.m6, baseZ.m7, baseZ.m8, baseZ.m9, baseZ.m10, baseZ.m11 };
                sb.AppendLine(string.Join(" ", Array.ConvertAll(zz, f => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture))));
                foreach (HmdQuad_t q in baseBounds)
                    foreach (HmdVector3_t v in new[] { q.vCorners0, q.vCorners1, q.vCorners2, q.vCorners3 })
                        sb.AppendLine(v.v0.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " " + v.v1.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " " + v.v2.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(BackupFile));
                System.IO.File.WriteAllText(BackupFile, sb.ToString());
                backedUp = true;
            }
            catch { }
        }

        void DeleteBackup() { try { System.IO.File.Delete(BackupFile); } catch { } backedUp = false; }

        static bool LoadBackup(ref HmdMatrix34_t z, ref HmdQuad_t[] bounds)
        {
            try
            {
                if (!System.IO.File.Exists(BackupFile)) return false;
                string[] lines = System.IO.File.ReadAllLines(BackupFile);
                Func<string, float[]> nums = l => Array.ConvertAll(l.Split(' '), x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture));
                float[] m = nums(lines[0]);
                if (m.Length != 12) return false;
                z = new HmdMatrix34_t { m0 = m[0], m1 = m[1], m2 = m[2], m3 = m[3], m4 = m[4], m5 = m[5], m6 = m[6], m7 = m[7], m8 = m[8], m9 = m[9], m10 = m[10], m11 = m[11] };
                int nq = (lines.Length - 1) / 4;
                HmdQuad_t[] b = new HmdQuad_t[nq];
                for (int i = 0; i < nq; i++)
                {
                    HmdVector3_t[] c = new HmdVector3_t[4];
                    for (int k = 0; k < 4; k++) { float[] v = nums(lines[1 + i * 4 + k]); c[k] = new HmdVector3_t { v0 = v[0], v1 = v[1], v2 = v[2] }; }
                    b[i] = new HmdQuad_t { vCorners0 = c[0], vCorners1 = c[1], vCorners2 = c[2], vCorners3 = c[3] };
                }
                bounds = b;
                System.IO.File.Delete(BackupFile);
                return true;
            }
            catch { return false; }
        }

        // Z = base with the offset added to its position; the boundary re-placed so it stays put in the room
        void Apply()
        {
            CVRChaperoneSetup cs = OpenVR.ChaperoneSetup;
            double[] total = Total();
            HmdMatrix34_t z = baseZ;
            z.m3 = (float)(baseZ.m3 + total[0]); z.m7 = (float)(baseZ.m7 + total[1]); z.m11 = (float)(baseZ.m11 + total[2]);
            cs.SetWorkingStandingZeroPoseToRawTrackingPose(ref z);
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
            if (!cs.CommitWorkingCopy(EChaperoneConfigFile.Live)) throw new InvalidOperationException("SteamVR rejected the playspace change; wait for Room Setup to finish and try again");
            bool moved = Math.Abs(total[0]) + Math.Abs(total[1]) + Math.Abs(total[2]) > 0.0005;
            if (moved && !backedUp) SaveBackup();
            else if (!moved && backedUp) DeleteBackup();
        }

        // drag offset + height adjustment (raising you by h moves the zero pose by R * (0, -h, 0))
        double height;
        double[] Total()
        {
            return new[] { offset[0] - baseZ.m1 * height, offset[1] - baseZ.m5 * height, offset[2] - baseZ.m9 * height };
        }

        void Restore()
        {
            offset = new double[3]; vy = 0; height = 0;
            Apply();
        }

        static double[] RotT(HmdMatrix34_t m, double[] v)
        {
            return new[] { m.m0 * v[0] + m.m4 * v[1] + m.m8 * v[2], m.m1 * v[0] + m.m5 * v[1] + m.m9 * v[2], m.m2 * v[0] + m.m6 * v[1] + m.m10 * v[2] };
        }
        static HmdVector3_t Shift(HmdVector3_t p, double[] s)
        {
            return new HmdVector3_t { v0 = (float)(p.v0 - s[0]), v1 = (float)(p.v1 - s[1]), v2 = (float)(p.v2 - s[2]) };
        }

        // The first controller whose trigger is held becomes the calibration controller.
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
                        CalibratedHeightCentimeters = (int)Math.Round(measured * 100);
                        wantHeightCal = false; heightStandPhase = false;
                        FloorCalibrationActive = FloorStandPhase = false; FloorCalibrationProgress = 100;
                        FixFloorStatus = string.Format("Your height: about {0:F2} m · floor calibrated", measured);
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

                if (floorController == OpenVR.k_unTrackedDeviceIndexInvalid)
                {
                    floorController = TriggeredController();
                    if (floorController == OpenVR.k_unTrackedDeviceIndexInvalid)
                    {
                        FloorTriggerDetected = false; FloorCalibrationProgress = 0;
                        FixFloorStatus = "Put the controller you want to use on the floor, then hold its trigger for 3 seconds";
                        return;
                    }
                    triggerHeldAt = now; floorSamples.Clear();
                    FloorTriggerDetected = true;
                    try { OpenVR.System.TriggerHapticPulse(floorController, 0, 1200); } catch { }
                }

                if (!TriggerHeld(floorController))
                {
                    floorController = OpenVR.k_unTrackedDeviceIndexInvalid; floorSamples.Clear();
                    FloorTriggerDetected = false; FloorCalibrationProgress = 0;
                    FixFloorStatus = "Trigger released — hold it continuously for 3 seconds to try again";
                    return;
                }

                double sample;
                if (TryControllerFloorSample(poses, floorController, out sample))
                {
                    floorSamples.Add(sample); if (floorSamples.Count > 8) floorSamples.RemoveAt(0);
                }
                double held = (now - triggerHeldAt).TotalSeconds;
                FloorTriggerDetected = true; FloorCalibrationProgress = Math.Max(0, Math.Min(100, (int)Math.Round(held / 3.0 * 100)));
                FixFloorStatus = "Keep trigger held and controller still… " + Math.Max(0, 3 - held).ToString("0.0") + " s";
                if (held < 3) return;
                if (floorSamples.Count < 6) { FixFloorStatus = "Keep holding — waiting for controller tracking…"; return; }
                if (Spread(floorSamples) > 0.025) { FixFloorStatus = "Keep holding — controller must stay still on the floor…"; return; }

                pendingFloorY = Median(floorSamples);
                try { OpenVR.System.TriggerHapticPulse(floorController, 0, 2000); } catch { }
                floorController = OpenVR.k_unTrackedDeviceIndexInvalid;
                if (height)
                {
                    heightStandPhase = true; heightSamples.Clear();
                    FloorTriggerDetected = false; FloorStandPhase = true; FloorCalibrationProgress = 0;
                    standUntil = now.AddSeconds(3); standDeadline = standUntil.AddSeconds(2);
                    FixFloorStatus = "Floor captured — release the trigger and stand up straight… 3 s";
                }
                else if (CommitFloor(pendingFloorY))
                {
                    wantFixFloor = false;
                    FloorCalibrationActive = FloorTriggerDetected = false; FloorCalibrationProgress = 100;
                    FixFloorStatus = string.Format("Floor moved {0} {1:F1} cm", pendingFloorY > 0 ? "up" : "down", Math.Abs(pendingFloorY) * 100);
                    Engine.Log("Fix floor: " + FixFloorStatus + ".");
                }
            }
        }

        bool CommitFloor(double floorY)
        {
            try { MoveFloor(floorY); return true; }
            catch (Exception e) { wantFixFloor = wantHeightCal = heightStandPhase = false; FloorCalibrationActive = FloorTriggerDetected = FloorStandPhase = false; FloorCalibrationProgress = 0; FixFloorStatus = e.Message; Engine.Log("Playspace calibration failed: " + e.Message); return false; }
        }

        uint TriggeredController()
        {
            foreach (ETrackedControllerRole role in new[] { ETrackedControllerRole.LeftHand, ETrackedControllerRole.RightHand })
            {
                uint idx = OpenVR.System.GetTrackedDeviceIndexForControllerRole(role);
                if (idx < OpenVR.k_unMaxTrackedDeviceCount && TriggerHeld(idx)) return idx;
            }
            return OpenVR.k_unTrackedDeviceIndexInvalid;
        }

        bool TriggerHeld(uint device)
        {
            VRControllerState_t state = new VRControllerState_t();
            if (!OpenVR.System.GetControllerState(device, ref state, (uint)Marshal.SizeOf(typeof(VRControllerState_t)))) return false;
            ulong mask = 1UL << (int)EVRButtonId.k_EButton_SteamVR_Trigger;
            if ((state.ulButtonPressed & mask) != 0) return true;
            int axis;
            if (!triggerAxes.TryGetValue(device, out axis))
            {
                axis = -1;
                for (int i = 0; i < 5; i++)
                {
                    ETrackedPropertyError error = ETrackedPropertyError.TrackedProp_Success;
                    int type = OpenVR.System.GetInt32TrackedDeviceProperty(device, (ETrackedDeviceProperty)((int)ETrackedDeviceProperty.Prop_Axis0Type_Int32 + i), ref error);
                    if (error == ETrackedPropertyError.TrackedProp_Success && type == (int)EVRControllerAxisType.k_eControllerAxis_Trigger) { axis = i; break; }
                }
                triggerAxes[device] = axis;
            }
            return axis >= 0 && Axis(state, axis).x > 0.65f;
        }

        static VRControllerAxis_t Axis(VRControllerState_t state, int axis)
        {
            switch (axis) { case 0: return state.rAxis0; case 1: return state.rAxis1; case 2: return state.rAxis2; case 3: return state.rAxis3; default: return state.rAxis4; }
        }

        bool TryControllerFloorSample(TrackedDevicePose_t[] poses, uint device, out double floorY)
        {
            floorY = double.NaN;
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
            if (device >= poses.Length || !poses[device].bPoseIsValid) return false;
            double shiftY = RotT(baseZ, Total())[1];
            floorY = poses[device].mDeviceToAbsoluteTracking.m7 + shiftY - 0.04;
            return Math.Abs(floorY) <= 1.0;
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
            HmdMatrix34_t before = baseZ;
            baseZ.m3 += (float)(baseZ.m1 * floorY); baseZ.m7 += (float)(baseZ.m5 * floorY); baseZ.m11 += (float)(baseZ.m9 * floorY);
            try { Apply(); }
            catch { baseZ = before; throw; }
            if (backedUp) SaveBackup();   // the real space now has the fixed floor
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
            double bed = lowest + RotT(baseZ, Total())[1] - 0.04;   // in the real space; the controller's centre is ~4 cm up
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
                if (OpenVR.Overlay.CreateOverlay(VrOverlay.AppKey + ".center", "OSC Stats playspace centre", ref marker) != EVROverlayError.None) { marker = 0; return; }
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
