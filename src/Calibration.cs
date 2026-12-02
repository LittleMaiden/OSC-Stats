// Space calibration built into OSC Stats (C# 5). Lines up devices from a second tracking system (e.g. Lighthouse /
// Tundra trackers) with the headset's system (e.g. Quest via Virtual Desktop).
//
// Uses the SteamVR driver that comes with Space Calibrator (v1.5.x, protocol 4), which is already loaded in SteamVR:
//  - raw (uncalibrated) poses: shared memory "OpenVRSpaceCalibratorPoseMemoryV1" =
//      uint64 writeIndex, then 65536 x { int64 sampleTime; int32 deviceId; pad; DriverPose_t (280 bytes) }
//  - offsets: named pipe \\.\pipe\OpenVRSpaceCalibratorDriver (message mode), 88-byte Request -> 8-byte Response;
//      Request { int32 type; pad; union { SetDeviceTransform { uint32 id; bool enabled, updT, updR, updS;
//      double t[3]; double q[4] (w,x,y,z); double scale; bool lerp, quash; } } }   type 1 = handshake, 2 = set transform
//
// Calibration: hold a device of each system together and move/rotate them. Rotation comes from matching the
// rotation axes of pose changes (Horn's quaternion method); translation from least squares, which also solves
// the fixed offset between the two devices. Continuous mode keeps doing this from a rolling window (a tracker
// fixed to the headset or a controller) and blends the result in smoothly.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.IO.Pipes;
using System.Text;
using Valve.VR;

namespace OscStats
{
    public class CalDevice
    {
        public uint Index; public string Serial, Name, System; public bool IsHmd, IsTracker;
        public override string ToString() { return Name; }
    }

    public class Calibrator
    {
        // ---- for the window (read from the UI thread)
        public volatile string Status = "";
        public volatile bool Busy;                 // one-time calibration running
        public volatile List<CalDevice> Devices = new List<CalDevice>();
        public volatile string HmdSystem = "";
        public volatile bool DriverFound;

        // requests from the window (handled on the engine thread)
        volatile bool wantCalibrate, wantCancel, wantClear;
        public void RequestCalibrate() { wantCalibrate = true; }
        public void RequestCancel() { wantCancel = true; }
        public void RequestClear() { wantClear = true; }

        // the engine passes results back for config.json ("calibration:" + json)
        public Action<string> SaveProfile;

        // ---- driver connection
        NamedPipeClientStream pipe;
        MemoryMappedFile shm; MemoryMappedViewAccessor view;
        long cursor = -1;
        DateTime nextConnect = DateTime.MinValue, nextDeviceScan = DateTime.MinValue;
        const int Slots = 65536, SlotSize = 296;

        // latest raw pose per device
        // When = last valid pose; Result = SteamVR tracking result (200 = OK, 201 = out of range, 300 = rotation only)
        class RawPose { public double[] Q = new double[4]; public double[] P = new double[3]; public DateTime When; public int Result = 200; }
        readonly RawPose[] latest = new RawPose[OpenVR.k_unMaxTrackedDeviceCount];

        // what's applied right now
        readonly HashSet<uint> applied = new HashSet<uint>();
        string appliedSig;
        double[] curT, curQ; string curSystem;   // current offset (from config, or continuous updates)

        // sampling
        class Sample { public double[] RQ, RP, TQ, TP; }
        readonly List<Sample> samples = new List<Sample>();
        DateTime collectUntil, nextSample, nextSolve, nextPersist, nextPick;
        uint refIdx = uint.MaxValue, tgtIdx = uint.MaxValue;

        public void Reset()
        {
            Close();
            applied.Clear(); state.Clear(); appliedSig = null; samples.Clear(); Busy = false; cursor = -1;
            for (int i = 0; i < latest.Length; i++) latest[i] = null;
            Devices = new List<CalDevice>();
        }

        void Close()
        {
            try { if (pipe != null) pipe.Dispose(); } catch { }
            try { if (view != null) view.Dispose(); } catch { }
            try { if (shm != null) shm.Dispose(); } catch { }
            pipe = null; view = null; shm = null; DriverFound = false;
        }

        bool Connect()
        {
            if (pipe != null && pipe.IsConnected && view != null) return true;
            if (DateTime.Now < nextConnect) return false;
            nextConnect = DateTime.Now.AddSeconds(5);
            Close();
            try
            {
                pipe = new NamedPipeClientStream(".", "OpenVRSpaceCalibratorDriver", PipeDirection.InOut);
                pipe.Connect(500);
                pipe.ReadMode = PipeTransmissionMode.Message;
                byte[] r = Exchange(new byte[88], 1);
                if (r == null || BitConverter.ToInt32(r, 0) != 1) throw new Exception("no handshake");
                uint ver = BitConverter.ToUInt32(r, 4);
                if (ver != 4) throw new Exception("driver protocol " + ver + " (OSC Stats speaks 4: Space Calibrator 1.5)");
                shm = MemoryMappedFile.OpenExisting("OpenVRSpaceCalibratorPoseMemoryV1", MemoryMappedFileRights.Read);
                view = shm.CreateViewAccessor(0, 8 + (long)Slots * SlotSize, MemoryMappedFileAccess.Read);
                cursor = -1; applied.Clear(); state.Clear(); appliedSig = null;
                DriverFound = true;
                Status = curT != null ? "Connected: calibration loaded" : "Connected to Space Calibrator's driver: not calibrated yet";
                return true;
            }
            catch (TimeoutException) { Close(); Status = "Space Calibrator's SteamVR driver isn't loaded (install Space Calibrator from Steam, then restart SteamVR)"; }
            catch (Exception e) { Close(); Status = "Can't use Space Calibrator's driver: " + e.Message; }
            return false;
        }

        byte[] Exchange(byte[] req, int type)
        {
            BitConverter.GetBytes(type).CopyTo(req, 0);
            pipe.Write(req, 0, req.Length); pipe.Flush();
            byte[] resp = new byte[8];
            int n = pipe.Read(resp, 0, 8);
            return n == 8 ? resp : null;
        }

        // quash: the driver moves the device 9 km up, so games can't see or use it (its raw pose still reaches us)
        void SetTransform(uint id, bool enabled, double[] t, double[] q, bool lerp, bool quash = false)
        {
            byte[] b = new byte[88];
            BitConverter.GetBytes(id).CopyTo(b, 8);
            b[12] = (byte)(enabled ? 1 : 0); b[13] = 1; b[14] = 1; b[15] = 1;
            for (int i = 0; i < 3; i++) BitConverter.GetBytes(enabled ? t[i] : 0.0).CopyTo(b, 16 + i * 8);
            double[] qq = enabled ? q : new double[] { 1, 0, 0, 0 };
            for (int i = 0; i < 4; i++) BitConverter.GetBytes(qq[i]).CopyTo(b, 40 + i * 8);
            BitConverter.GetBytes(1.0).CopyTo(b, 72);
            b[80] = (byte)(lerp ? 1 : 0);
            b[81] = (byte)(quash ? 1 : 0);
            byte[] r = Exchange(b, 2);
            if (r == null || BitConverter.ToInt32(r, 0) != 2) throw new IOException("driver didn't accept the offset");
        }

        // ---- engine tick (~20x a second, SteamVR connected)
        public void Tick(Config c)
        {
            if (DateTime.Now >= nextDeviceScan) { nextDeviceScan = DateTime.Now.AddSeconds(2); ScanDevices(); }
            if (!Connect()) { Busy = false; return; }
            try
            {
                ReadPoses();
                if (wantClear) { wantClear = false; ClearAll(); curT = null; curQ = null; Persist(c, false, null, null, null); Status = "Calibration cleared"; }
                if (wantCancel) { wantCancel = false; if (Busy) { Busy = false; samples.Clear(); Status = "Calibration cancelled"; } }
                if (wantCalibrate) { wantCalibrate = false; StartOneTime(c); }
                if (Busy) { CollectOneTime(c); return; }
                if (c.CalContinuous) Continuous(c);
                PredictLost(c);
                ApplyProfile(c);
                if (!Busy && !c.CalContinuous && Status.StartsWith("Continuous")) Status = c.CalEnabled ? "Calibration on" : "Calibration off";
            }
            catch (Exception e) { Status = "Space Calibrator driver connection lost (" + e.Message + "), reconnecting"; Close(); }
        }

        void ScanDevices()
        {
            List<CalDevice> list = new List<CalDevice>();
            CVRSystem sys = OpenVR.System;
            if (sys == null) return;
            for (uint i = 0; i < OpenVR.k_unMaxTrackedDeviceCount; i++)
            {
                if (!sys.IsTrackedDeviceConnected(i)) continue;
                ETrackedDeviceClass cls = sys.GetTrackedDeviceClass(i);
                if (cls != ETrackedDeviceClass.HMD && cls != ETrackedDeviceClass.Controller && cls != ETrackedDeviceClass.GenericTracker) continue;
                CalDevice d = new CalDevice { Index = i, IsHmd = cls == ETrackedDeviceClass.HMD, IsTracker = cls == ETrackedDeviceClass.GenericTracker };
                d.Serial = Prop(sys, i, ETrackedDeviceProperty.Prop_SerialNumber_String);
                d.System = Prop(sys, i, ETrackedDeviceProperty.Prop_TrackingSystemName_String);
                string model = Prop(sys, i, ETrackedDeviceProperty.Prop_ModelNumber_String);
                string role = "";
                if (cls == ETrackedDeviceClass.Controller)
                {
                    ETrackedControllerRole r = sys.GetControllerRoleForTrackedDeviceIndex(i);
                    role = r == ETrackedControllerRole.LeftHand ? "Left controller" : r == ETrackedControllerRole.RightHand ? "Right controller" : "Controller";
                }
                string kind = d.IsHmd ? "Headset" : role.Length > 0 ? role : "Tracker";
                d.Name = kind + " · " + (model.Length > 0 ? model : "?") + (d.Serial.Length > 4 ? " " + d.Serial.Substring(d.Serial.Length - 4) : "") + "  [" + d.System + "]";
                if (d.IsHmd) HmdSystem = d.System;
                list.Add(d);
            }
            Devices = list;
        }

        static string Prop(CVRSystem sys, uint i, ETrackedDeviceProperty p)
        {
            ETrackedPropertyError err = ETrackedPropertyError.TrackedProp_Success;
            StringBuilder sb = new StringBuilder(256);
            sys.GetStringTrackedDeviceProperty(i, p, sb, 256, ref err);
            return err == ETrackedPropertyError.TrackedProp_Success ? sb.ToString().Trim() : "";
        }

        void ReadPoses()
        {
            long idx = view.ReadInt64(0);
            if (cursor < 0 || idx - cursor > Slots / 2) cursor = Math.Max(0, idx - 512);
            DateTime now = DateTime.Now;
            for (; cursor < idx; cursor++)
            {
                long off = 8 + (cursor % Slots) * SlotSize;
                int id = view.ReadInt32(off + 8);
                if (id < 0 || id >= latest.Length) continue;
                long p = off + 16;
                int result = view.ReadInt32(p + 272);
                if (view.ReadByte(p + 276) == 0 || view.ReadByte(p + 279) == 0)   // poseIsValid, deviceIsConnected
                {
                    if (latest[id] != null) latest[id].Result = result == 200 ? 0 : result;   // not OK, keep the last pose
                    continue;
                }
                double[] qw = { view.ReadDouble(p + 8), view.ReadDouble(p + 16), view.ReadDouble(p + 24), view.ReadDouble(p + 32) };
                double[] tw = { view.ReadDouble(p + 40), view.ReadDouble(p + 48), view.ReadDouble(p + 56) };
                double[] qr = { view.ReadDouble(p + 192), view.ReadDouble(p + 200), view.ReadDouble(p + 208), view.ReadDouble(p + 216) };
                double[] pos = { view.ReadDouble(p + 120), view.ReadDouble(p + 128), view.ReadDouble(p + 136) };
                RawPose rp = latest[id] ?? (latest[id] = new RawPose());
                // device pose in its own (raw) tracking space: worldFromDriver * driverPose
                rp.Q = M.Norm(M.QMul(qw, qr));
                rp.P = M.Add(M.Rot(qw, pos), tw);
                rp.When = now;
                rp.Result = result;
            }
        }

        // ---- tracking loss: keep lost trackers moving with you (headset-relative, body turn only)
        class LostTrack { public double[] RelP, RelQ; public bool Lost; public DateTime LostSince, GoodSince; }
        readonly Dictionary<uint, LostTrack> tracks = new Dictionary<uint, LostTrack>();
        public volatile string LossStatus = "";

        static double[] YawOnly(double[] q)
        {
            double[] f = M.Rot(q, new double[] { 0, 0, -1 });   // where it's facing (OpenVR: -Z forward)
            double yaw = Math.Atan2(-f[0], -f[2]);
            return new[] { Math.Cos(yaw / 2), 0, Math.Sin(yaw / 2), 0 };
        }

        void PredictLost(Config c)
        {
            DateTime now = DateTime.Now;
            CalDevice hmd = Devices.Find(x => x.IsHmd);
            RawPose h = hmd != null && hmd.Index < latest.Length ? latest[hmd.Index] : null;
            bool hmdOk = h != null && (now - h.When).TotalMilliseconds < 200;
            List<string> lostNames = new List<string>();
            foreach (CalDevice d in Devices)
            {
                if (!d.IsTracker || d.Index >= latest.Length) continue;
                if (c.CalContinuous && c.CalHideTarget && d.Serial == c.CalTargetSerial) continue;   // hidden on purpose
                RawPose r = latest[d.Index];
                if (r == null) continue;
                LostTrack tr;
                if (!tracks.TryGetValue(d.Index, out tr)) tracks[d.Index] = tr = new LostTrack();
                bool fresh = (now - r.When).TotalMilliseconds < 150;
                bool good = fresh && r.Result == 200;
                if (!c.LossPrediction || !hmdOk)
                {
                    if (tr.Lost) { tr.Lost = false; state[d.Index] = "recover"; }   // give it back to normal tracking
                    tr.RelP = null; continue;
                }
                if (good)
                {
                    if (tr.GoodSince == DateTime.MinValue) tr.GoodSince = now;
                    if (tr.Lost && (now - tr.GoodSince).TotalMilliseconds >= 300)
                    {
                        tr.Lost = false; state[d.Index] = "recover";   // tracking is back: the normal offset is re-applied
                        Engine.Log("Tracking back: " + TrackerName(c, d) + " (estimated for " + (now - tr.LostSince).TotalSeconds.ToString("F1") + " s).");
                    }
                    if (!tr.Lost)
                    {
                        // remember where it is relative to the headset (turning with your body, not with head tilt)
                        double[] wq, wp; ToWorld(d, r, out wq, out wp);
                        double[] yq = YawOnly(h.Q), inv = M.Conj(yq);
                        tr.RelQ = M.QMul(inv, wq);
                        tr.RelP = M.Rot(inv, M.Sub(wp, h.P));
                        continue;
                    }
                }
                else tr.GoodSince = DateTime.MinValue;
                if (!tr.Lost)
                {
                    if (tr.RelP == null) continue;   // never seen it tracked: nothing to estimate from
                    tr.Lost = true; tr.LostSince = now;
                    Engine.Log("Tracking lost: " + TrackerName(c, d) + ", estimating its position.");
                }
                // estimate: same spot relative to the headset's body-turn as just before the loss
                double[] yNow = YawOnly(h.Q);
                double[] eq = M.Norm(M.QMul(yNow, tr.RelQ)), ep = M.Add(h.P, M.Rot(yNow, tr.RelP));
                double[] fq, fp; ToWorld(d, r, out fq, out fp);   // where it is frozen right now
                if (fresh && r.Result == 300) eq = fq;   // rotation still tracked: keep the tracker's own rotation
                // strength: 0 = stays where it froze, 100 = fully follows you; in between it follows part of the way
                double k = Math.Max(0, Math.Min(100, c.LossStrength)) / 100.0;
                if (k < 0.999)
                {
                    ep = M.Add(fp, M.Scale(M.Sub(ep, fp), k));
                    double dot = fq[0] * eq[0] + fq[1] * eq[1] + fq[2] * eq[2] + fq[3] * eq[3];
                    double sgn = dot < 0 ? -1 : 1;   // shortest way round
                    eq = M.Norm(new[] { fq[0] + (sgn * eq[0] - fq[0]) * k, fq[1] + (sgn * eq[1] - fq[1]) * k, fq[2] + (sgn * eq[2] - fq[2]) * k, fq[3] + (sgn * eq[3] - fq[3]) * k });
                }
                // offset that moves the (frozen) raw pose to the estimate: q = e * raw^-1, t = pE - q * pRaw
                double[] tq = M.Norm(M.QMul(eq, M.Conj(r.Q)));
                double[] tt = M.Sub(ep, M.Rot(tq, r.P));
                SetTransform(d.Index, true, tt, tq, false);
                state[d.Index] = "lost"; applied.Add(d.Index);
                lostNames.Add(TrackerName(c, d) + " " + (now - tr.LostSince).TotalSeconds.ToString("F0") + " s");
            }
            LossStatus = !c.LossPrediction ? "Off" : !hmdOk ? "Waiting for the headset" :
                         lostNames.Count == 0 ? "All trackers tracking" : "Estimating: " + string.Join(", ", lostNames.ToArray());
        }

        // where games see it now: raw pose, plus the calibration offset if one is applied to it
        void ToWorld(CalDevice d, RawPose r, out double[] q, out double[] p)
        {
            string st; state.TryGetValue(d.Index, out st);
            if (!string.IsNullOrEmpty(st) && st != "hide" && st != "lost" && st != "recover" && curQ != null && curT != null)
            { q = M.Norm(M.QMul(curQ, r.Q)); p = M.Add(M.Rot(curQ, r.P), curT); }
            else { q = r.Q; p = r.P; }
        }

        static string TrackerName(Config c, CalDevice d)
        {
            string key = System.Text.RegularExpressions.Regex.Replace(d.Serial ?? "", @"[^A-Za-z0-9_\-]", "_"), nm;
            return c.BatteryDeviceName.TryGetValue(key, out nm) ? nm : d.Name.Split('·')[0].Trim() + " " + (d.Serial.Length > 4 ? d.Serial.Substring(d.Serial.Length - 4) : "");
        }

        // ---- apply the saved / current offset to every device of the target system
        // what each device should get: "" = nothing, "hide" = quashed, otherwise the offset's signature
        readonly Dictionary<uint, string> state = new Dictionary<uint, string>();

        void ApplyProfile(Config c)
        {
            bool on = c.CalEnabled && curT != null && curQ != null && !string.IsNullOrEmpty(curSystem);
            string sig = on ? curSystem + string.Join(",", Array.ConvertAll(curT, x => x.ToString("R"))) + string.Join(",", Array.ConvertAll(curQ, x => x.ToString("R"))) : "";
            bool offsetMoved = sig != appliedSig && appliedSig != null;
            foreach (CalDevice d in Devices)
            {
                if (d.System == HmdSystem && !d.IsTracker) continue;
                LostTrack lt;
                if (tracks.TryGetValue(d.Index, out lt) && lt.Lost) continue;   // being estimated (tracking loss)
                // the tracker used for continuous calibration (on the headset): hidden from games
                bool hide = c.CalContinuous && c.CalHideTarget && d.Serial == c.CalTargetSerial;
                string want = hide ? "hide" : (on && d.System == curSystem ? sig : "");
                string have; state.TryGetValue(d.Index, out have);
                if ((have ?? "") == want) continue;
                if (want == "hide") SetTransform(d.Index, true, curT ?? new double[3], curQ ?? new double[] { 1, 0, 0, 0 }, false, true);
                else if (want.Length > 0) SetTransform(d.Index, true, curT, curQ, offsetMoved && c.CalContinuous && have == appliedSig);
                else SetTransform(d.Index, false, null, null, false);
                state[d.Index] = want;
                if (want.Length > 0) applied.Add(d.Index); else applied.Remove(d.Index);
            }
            appliedSig = sig;
        }

        void ClearAll()
        {
            foreach (uint id in applied) SetTransform(id, false, null, null, false);
            applied.Clear(); state.Clear(); appliedSig = null;
        }

        // the profile from config.json (unless continuous mode has a newer one)
        public void LoadProfile(Config c)
        {
            if (c.CalContinuous && curT != null) return;   // continuous mode has a fresher one than the saved copy
            if (c.CalT != null && c.CalQ != null) { curT = c.CalT; curQ = M.Norm(c.CalQ); curSystem = c.CalTargetSystem; }
            else { curT = null; curQ = null; curSystem = null; }
        }

        // ---- one-time calibration
        bool PickDevices(Config c, out string err)
        {
            err = null; refIdx = tgtIdx = uint.MaxValue;
            CalDevice r = null, t = null;
            foreach (CalDevice d in Devices)
            {
                if (d.Serial == c.CalRefSerial) r = d;
                if (d.Serial == c.CalTargetSerial) t = d;
            }
            if (r == null) { err = "Pick a reference device (one from the headset's tracking system)"; return false; }
            if (t == null) { err = "Pick a target device (one from the other tracking system)"; return false; }
            if (r.System == t.System) { err = "The two devices are in the same tracking system; pick a target from the other system"; return false; }
            refIdx = r.Index; tgtIdx = t.Index; curSystemPending = t.System;
            return true;
        }
        string curSystemPending;

        void StartOneTime(Config c)
        {
            string err;
            if (!PickDevices(c, out err)) { Status = err; return; }
            samples.Clear(); Busy = true;
            collectUntil = DateTime.Now.AddSeconds(15); nextSample = DateTime.MinValue;
            Status = "Calibrating: hold both devices together and slowly move and turn them in every direction (15 s)";
        }

        bool TakeSample()
        {
            if (DateTime.Now < nextSample) return false;
            nextSample = DateTime.Now.AddMilliseconds(50);
            RawPose r = refIdx < latest.Length ? latest[refIdx] : null, t = tgtIdx < latest.Length ? latest[tgtIdx] : null;
            DateTime now = DateTime.Now;
            if (r == null || t == null || (now - r.When).TotalMilliseconds > 150 || (now - t.When).TotalMilliseconds > 150) return false;
            Sample s = new Sample { RQ = (double[])r.Q.Clone(), RP = (double[])r.P.Clone(), TQ = (double[])t.Q.Clone(), TP = (double[])t.P.Clone() };
            // skip samples where nothing moved since the last one
            if (samples.Count > 0)
            {
                Sample last = samples[samples.Count - 1];
                if (M.Len(M.Sub(s.TP, last.TP)) < 0.002 && M.Angle(s.TQ, last.TQ) < 0.01) return false;
            }
            samples.Add(s);
            return true;
        }

        void CollectOneTime(Config c)
        {
            TakeSample();
            int left = (int)Math.Max(0, (collectUntil - DateTime.Now).TotalSeconds);
            if (DateTime.Now < collectUntil) { Status = "Calibrating… " + left + " s left, " + samples.Count + " samples: keep moving and turning both devices together"; return; }
            Busy = false;
            double[] t, q; double posErr, rotErr; string why;
            if (!Solve(samples, out q, out t, out posErr, out rotErr, out why)) { Status = "Calibration failed: " + why; samples.Clear(); return; }
            samples.Clear();
            if (posErr > 0.03) { Status = string.Format("Calibration too rough ({0:F1} cm off). Hold them tighter together and turn them more, then try again", posErr * 100); return; }
            curT = t; curQ = q; curSystem = curSystemPending;
            Persist(c, true, t, q, curSystem);
            Status = string.Format("Calibrated: {0:F1} mm / {1:F2}° average error", posErr * 1000, rotErr * 180 / Math.PI);
        }

        // ---- continuous calibration (rolling window)
        void Continuous(Config c)
        {
            string err;
            if (DateTime.Now >= nextPick)
            {
                nextPick = DateTime.Now.AddSeconds(2);
                uint r0 = refIdx, t0 = tgtIdx;
                if (!PickDevices(c, out err)) { Status = "Continuous calibration: " + err; samples.Clear(); return; }
                if (r0 != refIdx || t0 != tgtIdx) samples.Clear();   // different devices: start over
            }
            if (refIdx == uint.MaxValue) return;
            if (TakeSample()) while (samples.Count > 400) samples.RemoveAt(0);   // ~20 s of movement
            int every = Math.Max(1, c.CalCheckSeconds);
            if (DateTime.Now < nextSolve)
            {
                // countdown between checks
                if (lastCheck.Length > 0) Status = lastCheck + " · next check in " + Math.Max(1, (int)Math.Ceiling((nextSolve - DateTime.Now).TotalSeconds)) + " s";
                return;
            }
            nextSolve = DateTime.Now.AddSeconds(every);
            if (samples.Count < 60) { lastCheck = ""; Status = "Continuous calibration: gathering movement (" + samples.Count + "/60)"; return; }
            double[] t, q; double posErr, rotErr; string why;
            if (!Solve(samples, out q, out t, out posErr, out rotErr, out why)) { lastCheck = ""; Status = "Continuous calibration: " + why; return; }
            if (posErr > 0.02) { lastCheck = ""; Status = string.Format("Continuous calibration: waiting for steadier tracking ({0:F1} cm)", posErr * 100); return; }

            // how far off is the calibration in use: where it puts the tracker now vs where a fresh calibration does
            bool first = curT == null || curQ == null || curSystem != curSystemPending;
            Sample last = samples[samples.Count - 1];
            double offMm = first ? double.MaxValue : M.Len(M.Sub(M.Add(M.Rot(q, last.TP), t), M.Add(M.Rot(curQ, last.TP), curT))) * 1000;
            double offDeg = first ? double.MaxValue : M.Angle(q, curQ) * 180 / Math.PI;
            if (first || offMm > c.CalRecalMm || offDeg > c.CalRecalDeg)
            {
                curT = t; curQ = q; curSystem = curSystemPending;   // applied smoothly (lerp) by ApplyProfile
                Persist(c, c.CalEnabled, curT, curQ, curSystem);
                string what = first ? "Calibrated" : string.Format("Recalibrated: it was {0:F1} mm / {1:F2}° off", offMm, offDeg);
                if (!first) Engine.Log("Continuous calibration: " + what.Substring(14) + ", recalibrated.");
                lastCheck = "Continuous calibration: " + what + (c.CalEnabled ? "" : " (turn on “Use calibration” to apply it)");
            }
            else
                lastCheck = string.Format("Continuous calibration: {0:F1} mm / {1:F2}° off (recalibrates above {2:F0} mm / {3:F1}°)", offMm, offDeg, c.CalRecalMm, c.CalRecalDeg);
            Status = lastCheck + " · next check in " + every + " s";
        }
        string lastCheck = "";

        void Persist(Config c, bool enabled, double[] t, double[] q, string system)
        {
            if (SaveProfile == null) return;
            StringBuilder sb = new StringBuilder("{");
            sb.Append("\"enabled\":").Append(enabled ? "true" : "false");
            if (t != null && q != null)
            {
                sb.Append(",\"targetSystem\":\"").Append((system ?? "").Replace("\"", "")).Append("\"");
                sb.Append(",\"translation\":[").Append(string.Join(",", Array.ConvertAll(t, x => x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)))).Append("]");
                sb.Append(",\"rotation\":[").Append(string.Join(",", Array.ConvertAll(q, x => x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)))).Append("]");
            }
            else sb.Append(",\"translation\":null,\"rotation\":null");
            sb.Append("}");
            SaveProfile(sb.ToString());
        }

        // ---- the math
        // target system -> reference system: p_ref = R * p_target + t, with the target device rigidly attached to the
        // reference device (unknown fixed offset o in the reference device's frame).
        static bool Solve(List<Sample> s, out double[] q, out double[] t, out double posErr, out double rotErr, out string why)
        {
            q = null; t = null; posErr = rotErr = 0; why = null;
            if (s.Count < 40) { why = "not enough movement recorded"; return false; }
            // rotation: axes of relative rotations (pairs with enough turning) must line up: axisRef = R * axisTarget
            double[,] S = new double[3, 3]; double[,] spread = new double[3, 3];
            int pairs = 0;
            int step = Math.Max(1, s.Count / 120);
            for (int i = 0; i < s.Count; i += step)
                for (int j = i + 1; j < s.Count; j += step)
                {
                    double[] dT = M.QMul(s[j].TQ, M.Conj(s[i].TQ)), dR = M.QMul(s[j].RQ, M.Conj(s[i].RQ));
                    double aT, aR; double[] axT = M.Axis(dT, out aT), axR = M.Axis(dR, out aR);
                    if (aT < 0.35 || aR < 0.35 || Math.Abs(aT - aR) > 0.15) continue;   // too small, or not the same turn
                    double w = Math.Min(aT, 1.5);
                    for (int a = 0; a < 3; a++) for (int b = 0; b < 3; b++) { S[a, b] += w * axT[a] * axR[b]; spread[a, b] += axT[a] * axT[b]; }
                    pairs++;
                }
            if (pairs < 30) { why = "turn the devices more (in different directions)"; return false; }
            double[] ev = M.SymEigenvalues3(spread);   // need turning around at least two different axes
            Array.Sort(ev);
            if (ev[1] < 0.08 * (ev[0] + ev[1] + ev[2])) { why = "turn them around different axes too (tilt, roll and turn)"; return false; }
            q = M.Horn(S);
            // rotation error: how well the axes line up
            double errSum = 0; int n = 0;
            for (int i = 0; i + 5 < s.Count; i += 5)
            {
                double[] dT = M.QMul(s[i + 5].TQ, M.Conj(s[i].TQ)), dR = M.QMul(s[i + 5].RQ, M.Conj(s[i].RQ));
                double[] pred = M.QMul(M.QMul(q, dT), M.Conj(q));
                errSum += M.Angle(pred, dR); n++;
            }
            rotErr = n > 0 ? errSum / n : 0;
            // translation: t - Rr_i * o = pRef_i - R * pTarget_i  (6 unknowns: t and o), least squares
            double[,] A = new double[6, 6]; double[] B = new double[6];
            foreach (Sample x in s)
            {
                double[,] Rr = M.Mat(x.RQ);
                double[] b = M.Sub(x.RP, M.Rot(q, x.TP));
                for (int r = 0; r < 3; r++)
                {
                    double[] row = new double[6];
                    row[r] = 1; for (int k = 0; k < 3; k++) row[3 + k] = -Rr[r, k];
                    for (int a = 0; a < 6; a++) { B[a] += row[a] * b[r]; for (int bb = 0; bb < 6; bb++) A[a, bb] += row[a] * row[bb]; }
                }
            }
            double[] sol = M.SolveLinear(A, B);
            if (sol == null) { why = "the movement didn't pin down the position; move and turn more"; return false; }
            t = new[] { sol[0], sol[1], sol[2] }; double[] o = { sol[3], sol[4], sol[5] };
            double sq = 0;
            foreach (Sample x in s)
            {
                double[] lhs = M.Add(M.Rot(q, x.TP), t), rhs = M.Add(x.RP, M.Rot(x.RQ, o));
                double e = M.Len(M.Sub(lhs, rhs)); sq += e * e;
            }
            posErr = Math.Sqrt(sq / s.Count);
            if (double.IsNaN(posErr) || double.IsNaN(q[0])) { why = "the numbers didn't work out; try again"; return false; }
            return true;
        }
    }

    // small vector / quaternion helpers; quaternions are double[4] { w, x, y, z }
    static class M
    {
        public static double[] Add(double[] a, double[] b) { return new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] }; }
        public static double[] Sub(double[] a, double[] b) { return new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] }; }
        public static double[] Scale(double[] a, double k) { return new[] { a[0] * k, a[1] * k, a[2] * k }; }
        public static double Len(double[] a) { return Math.Sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2]); }
        public static double[] Conj(double[] q) { return new[] { q[0], -q[1], -q[2], -q[3] }; }
        public static double[] Norm(double[] q)
        {
            double l = Math.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]);
            return l < 1e-12 ? new double[] { 1, 0, 0, 0 } : new[] { q[0] / l, q[1] / l, q[2] / l, q[3] / l };
        }
        public static double[] QMul(double[] a, double[] b)
        {
            return new[] {
                a[0] * b[0] - a[1] * b[1] - a[2] * b[2] - a[3] * b[3],
                a[0] * b[1] + a[1] * b[0] + a[2] * b[3] - a[3] * b[2],
                a[0] * b[2] - a[1] * b[3] + a[2] * b[0] + a[3] * b[1],
                a[0] * b[3] + a[1] * b[2] - a[2] * b[1] + a[3] * b[0] };
        }
        public static double[] Rot(double[] q, double[] v)
        {
            double[] r = QMul(QMul(q, new[] { 0, v[0], v[1], v[2] }), Conj(q));
            return new[] { r[1], r[2], r[3] };
        }
        // rotation angle between two orientations
        public static double Angle(double[] a, double[] b)
        {
            double d = Math.Abs(a[0] * b[0] + a[1] * b[1] + a[2] * b[2] + a[3] * b[3]);
            return 2 * Math.Acos(Math.Min(1, d));
        }
        // unit axis and angle (0..pi) of a rotation
        public static double[] Axis(double[] q, out double angle)
        {
            q = Norm(q);
            if (q[0] < 0) q = new[] { -q[0], -q[1], -q[2], -q[3] };
            double s = Math.Sqrt(q[1] * q[1] + q[2] * q[2] + q[3] * q[3]);
            angle = 2 * Math.Atan2(s, q[0]);
            return s < 1e-9 ? new double[] { 0, 0, 0 } : new[] { q[1] / s, q[2] / s, q[3] / s };
        }
        public static double[,] Mat(double[] q)
        {
            double w = q[0], x = q[1], y = q[2], z = q[3];
            return new double[,] {
                { 1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y) },
                { 2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x) },
                { 2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y) } };
        }
        // Horn: rotation q maximising sum r . (q t q*), from S[a,b] = sum t_a * r_b
        public static double[] Horn(double[,] S)
        {
            double Sxx = S[0, 0], Sxy = S[0, 1], Sxz = S[0, 2], Syx = S[1, 0], Syy = S[1, 1], Syz = S[1, 2], Szx = S[2, 0], Szy = S[2, 1], Szz = S[2, 2];
            double[,] N = {
                { Sxx + Syy + Szz, Syz - Szy, Szx - Sxz, Sxy - Syx },
                { Syz - Szy, Sxx - Syy - Szz, Sxy + Syx, Szx + Sxz },
                { Szx - Sxz, Sxy + Syx, -Sxx + Syy - Szz, Syz + Szy },
                { Sxy - Syx, Szx + Sxz, Syz + Szy, -Sxx - Syy + Szz } };
            double[] vals; double[,] vecs;
            Jacobi(N, 4, out vals, out vecs);
            int best = 0; for (int i = 1; i < 4; i++) if (vals[i] > vals[best]) best = i;
            return Norm(new[] { vecs[0, best], vecs[1, best], vecs[2, best], vecs[3, best] });
        }
        public static double[] SymEigenvalues3(double[,] A) { double[] v; double[,] e; Jacobi(A, 3, out v, out e); return v; }

        // eigenvalues / eigenvectors (columns) of a symmetric matrix
        static void Jacobi(double[,] input, int n, out double[] vals, out double[,] vecs)
        {
            double[,] a = (double[,])input.Clone();
            vecs = new double[n, n];
            for (int i = 0; i < n; i++) vecs[i, i] = 1;
            for (int sweep = 0; sweep < 100; sweep++)
            {
                double off = 0;
                for (int p = 0; p < n; p++) for (int qq = p + 1; qq < n; qq++) off += a[p, qq] * a[p, qq];
                if (off < 1e-22) break;
                for (int p = 0; p < n; p++)
                    for (int qq = p + 1; qq < n; qq++)
                    {
                        if (Math.Abs(a[p, qq]) < 1e-30) continue;
                        double theta = (a[qq, qq] - a[p, p]) / (2 * a[p, qq]);
                        double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        if (theta == 0) t = 1;
                        double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                        for (int k = 0; k < n; k++)
                        {
                            double akp = a[k, p], akq = a[k, qq];
                            a[k, p] = c * akp - s * akq; a[k, qq] = s * akp + c * akq;
                        }
                        for (int k = 0; k < n; k++)
                        {
                            double apk = a[p, k], aqk = a[qq, k];
                            a[p, k] = c * apk - s * aqk; a[qq, k] = s * apk + c * aqk;
                        }
                        for (int k = 0; k < n; k++)
                        {
                            double vkp = vecs[k, p], vkq = vecs[k, qq];
                            vecs[k, p] = c * vkp - s * vkq; vecs[k, qq] = s * vkp + c * vkq;
                        }
                    }
            }
            vals = new double[n];
            for (int i = 0; i < n; i++) vals[i] = a[i, i];
        }

        // Gaussian elimination with partial pivoting; null if singular
        public static double[] SolveLinear(double[,] A0, double[] b0)
        {
            int n = b0.Length;
            double[,] A = (double[,])A0.Clone(); double[] b = (double[])b0.Clone();
            for (int c = 0; c < n; c++)
            {
                int piv = c;
                for (int r = c + 1; r < n; r++) if (Math.Abs(A[r, c]) > Math.Abs(A[piv, c])) piv = r;
                if (Math.Abs(A[piv, c]) < 1e-9) return null;
                if (piv != c) { for (int k = 0; k < n; k++) { double tmp = A[c, k]; A[c, k] = A[piv, k]; A[piv, k] = tmp; } double tb = b[c]; b[c] = b[piv]; b[piv] = tb; }
                for (int r = c + 1; r < n; r++)
                {
                    double f = A[r, c] / A[c, c];
                    for (int k = c; k < n; k++) A[r, k] -= f * A[c, k];
                    b[r] -= f * b[c];
                }
            }
            double[] x = new double[n];
            for (int r = n - 1; r >= 0; r--)
            {
                double sum = b[r];
                for (int k = r + 1; k < n; k++) sum -= A[r, k] * x[k];
                x[r] = sum / A[r, r];
            }
            return x;
        }
    }
}
