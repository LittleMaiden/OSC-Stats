// Camera full-body tracking (C# 5): a webcam + Google's BlazePose landmark model (run by Windows ML, on the GPU
// through DirectML) give 3D body points; hip, feet and knees are sent to VRChat as OSC trackers
// (/tracking/trackers/1..5), with the headset pose as /tracking/trackers/head so VRChat lines them up.
//
// One person in view: the model runs on a square crop that follows the body from frame to frame (the crop comes
// from the previous frame's landmarks 33/34, as MediaPipe does); with nobody found it looks at the whole frame.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Valve.VR;
using Windows.AI.MachineLearning;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;

namespace OscStats
{
    public class CameraTracking
    {
        // ---- what the window / VR panel show
        public volatile string Status = "Off";
        public volatile float Fps;
        // the latest pose for the skeleton view: 33 points in image space (0..1) with visibility, or null
        public volatile float[] Skeleton;      // 33 * 3: x, y, visibility
        public volatile Bitmap Preview;        // small camera picture (the window's skeleton view draws over it)
        public volatile bool Tracking;          // a body is in view
        public volatile string CalibrationStatus = "";

        public static readonly string ModelDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OSC Stats\models");
        public static readonly string ModelPath = Path.Combine(ModelDir, "blazepose_pose_estimator_full.onnx");
        public static bool ModelInstalled { get { return File.Exists(ModelPath); } }

        // Google's BlazePose "full" landmark model, converted to ONNX (Apache-2.0). Checked by SHA-256 after download.
        public const string ModelUrl = "https://huggingface.co/michele-xilo/blazepose-onnx/resolve/main/blazepose_pose_estimator_full.onnx";
        const string ModelSha256 = "ae17ee8f076a5bbc28f65b939f46139c10f10c51ec4392a011e56d06d3f76c5d";
        public volatile string DownloadStatus = "";

        // downloads the model (only when you click the button); returns an error or null
        public string DownloadModel()
        {
            string tmp = ModelPath + ".part";
            try
            {
                Directory.CreateDirectory(ModelDir);
                try { PopupMedia.EnableModernTls(); } catch { }   // Hugging Face needs TLS 1.2+
                DownloadStatus = "Downloading the pose model (12.8 MB)…";
                using (System.Net.WebClient wc = new System.Net.WebClient())
                {
                    wc.Headers["User-Agent"] = "OSCStats";
                    wc.DownloadProgressChanged += (s, e) => DownloadStatus = "Downloading the pose model… " + e.ProgressPercentage + "%";
                    var t = wc.DownloadFileTaskAsync(new Uri(ModelUrl), tmp);
                    t.Wait();
                }
                string hash;
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (FileStream fs = File.OpenRead(tmp)) hash = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
                if (hash != ModelSha256) { File.Delete(tmp); DownloadStatus = "The download didn't match the expected file, so it was deleted"; return DownloadStatus; }
                if (File.Exists(ModelPath)) File.Delete(ModelPath);
                File.Move(tmp, ModelPath);
                DownloadStatus = "Pose model ready";
                return null;
            }
            catch (Exception e)
            {
                try { File.Delete(tmp); } catch { }
                Exception inner = e is AggregateException && e.InnerException != null ? e.InnerException : e;
                DownloadStatus = "Download failed: " + inner.Message;
                return DownloadStatus;
            }
        }

        Thread thread; volatile bool running;
        Func<Config> getCfg; Func<VrOverlay> getVr;
        volatile bool wantCalibrate; DateTime calibrateAt;
        public void RequestCalibrate() { wantCalibrate = true; calibrateAt = DateTime.Now.AddSeconds(5); }

        public void Start(Func<Config> cfg, Func<VrOverlay> vr)
        {
            getCfg = cfg; getVr = vr;
            if (thread != null) return;
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "Camera tracking" };
            thread.Start();
        }

        // ---------------------------------------------------------------- cameras
        public static List<KeyValuePair<string, string>> Cameras()   // (id, name)
        {
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            try
            {
                var all = WindowCapture.Wait(Windows.Devices.Enumeration.DeviceInformation.FindAllAsync(Windows.Devices.Enumeration.DeviceClass.VideoCapture));
                foreach (var d in all) list.Add(new KeyValuePair<string, string>(d.Id, d.Name));
            }
            catch { }
            return list;
        }

        MediaCapture capture; MediaFrameReader reader; string openCamera;

        void OpenCamera(string wanted)
        {
            CloseCamera();
            List<KeyValuePair<string, string>> cams = Cameras();
            if (cams.Count == 0) throw new Exception("No camera found");
            KeyValuePair<string, string> pick = cams[0];
            foreach (var c in cams) if (c.Value == wanted || c.Key == wanted) pick = c;
            capture = new MediaCapture();
            MediaCaptureInitializationSettings s = new MediaCaptureInitializationSettings
            {
                VideoDeviceId = pick.Key, StreamingCaptureMode = StreamingCaptureMode.Video,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu, SharingMode = MediaCaptureSharingMode.SharedReadOnly
            };
            WaitAction(capture.InitializeAsync(s));
            MediaFrameSource source = null;
            foreach (var fs in capture.FrameSources.Values)
                if (fs.Info.SourceKind == MediaFrameSourceKind.Color) { source = fs; break; }
            if (source == null) throw new Exception("The camera has no color video");
            reader = WindowCapture.Wait(capture.CreateFrameReaderAsync(source, MediaEncodingSubtypesBgra8));
            reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            var st = WindowCapture.Wait(reader.StartAsync());
            if (st != MediaFrameReaderStartStatus.Success) throw new Exception("The camera couldn't start (" + st + "; is another app using it?)");
            openCamera = pick.Value;
        }
        const string MediaEncodingSubtypesBgra8 = "BGRA8";

        void CloseCamera()
        {
            try { if (reader != null) { WaitAction(reader.StopAsync()); reader.Dispose(); } } catch { }
            try { if (capture != null) capture.Dispose(); } catch { }
            reader = null; capture = null; openCamera = null;
        }

        static void WaitAction(IAsyncAction op)
        {
            DateTime until = DateTime.UtcNow.AddSeconds(10);
            while (op.Status == AsyncStatus.Started && DateTime.UtcNow < until) Thread.Sleep(5);
            if (op.Status == AsyncStatus.Error) throw op.ErrorCode;
            if (op.Status == AsyncStatus.Started) { op.Cancel(); throw new TimeoutException("The camera didn't answer"); }
        }

        [ComImport, Guid("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMemoryBufferByteAccess { void GetBuffer(out IntPtr buffer, out uint capacity); }

        // the latest frame as BGRA bytes, or null when there's no new one
        byte[] frame; int fw, fh;
        bool GrabFrame()
        {
            using (MediaFrameReference f = reader.TryAcquireLatestFrame())
            {
                if (f == null || f.VideoMediaFrame == null) return false;
                SoftwareBitmap sb = f.VideoMediaFrame.SoftwareBitmap;
                if (sb == null) return false;
                SoftwareBitmap conv = null;
                try
                {
                    if (sb.BitmapPixelFormat != BitmapPixelFormat.Bgra8) conv = SoftwareBitmap.Convert(sb, BitmapPixelFormat.Bgra8);
                    SoftwareBitmap use = conv ?? sb;
                    fw = use.PixelWidth; fh = use.PixelHeight;
                    using (BitmapBuffer buf = use.LockBuffer(BitmapBufferAccessMode.Read))
                    using (var mref = buf.CreateReference())
                    {
                        BitmapPlaneDescription plane = buf.GetPlaneDescription(0);
                        IntPtr p; uint cap;
                        ((IMemoryBufferByteAccess)(object)mref).GetBuffer(out p, out cap);
                        int stride = plane.Stride;
                        if (frame == null || frame.Length != fw * fh * 4) frame = new byte[fw * fh * 4];
                        for (int y = 0; y < fh; y++) Marshal.Copy(p + plane.StartIndex + y * stride, frame, y * fw * 4, fw * 4);
                    }
                    return true;
                }
                finally { if (conv != null) conv.Dispose(); sb.Dispose(); }
            }
        }

        // ---------------------------------------------------------------- the model
        LearningModel model; LearningModelSession session;
        string inputName; bool nchw; int inSize = 256;
        string outScreen, outWorld, outFlag;
        public static float InputScale = 1f / 255f, InputOffset = 0f;   // RGB 0..1

        void LoadModel()
        {
            model = LearningModel.LoadFromFilePath(ModelPath);
            LearningModelDevice dev;
            try { dev = new LearningModelDevice(LearningModelDeviceKind.DirectXHighPerformance); }
            catch { dev = new LearningModelDevice(LearningModelDeviceKind.Cpu); }
            session = new LearningModelSession(model, dev);
            TensorFeatureDescriptor input = (TensorFeatureDescriptor)model.InputFeatures[0];
            inputName = input.Name;
            List<long> shape = new List<long>(input.Shape);
            nchw = shape.Count == 4 && shape[1] == 3;
            inSize = (int)(nchw ? shape[2] : shape[1]); if (inSize <= 0) inSize = 256;
            // outputs by size: 195 = 39 screen landmarks (x,y,z,visibility,presence), 117 = 39 world landmarks, 1 = pose flag
            foreach (ILearningModelFeatureDescriptor o in model.OutputFeatures)
            {
                TensorFeatureDescriptor t = o as TensorFeatureDescriptor;
                if (t == null) continue;
                long n = 1; foreach (long d in t.Shape) n *= Math.Max(1, d);
                if (n == 195) outScreen = o.Name; else if (n == 117) outWorld = o.Name; else if (n == 1 && outFlag == null) outFlag = o.Name;
            }
            if (outScreen == null || outWorld == null) throw new Exception("This model file isn't BlazePose's landmark model");
        }

        // ---------------------------------------------------------------- the crop that follows the body
        double roiX, roiY, roiSize, roiRot; bool haveRoi;
        float[] inputData;

        void MakeInput()
        {
            int n = inSize;
            if (inputData == null || inputData.Length != n * n * 3) inputData = new float[n * n * 3];
            double c = Math.Cos(roiRot), s = Math.Sin(roiRot);
            for (int v = 0; v < n; v++)
                for (int u = 0; u < n; u++)
                {
                    double lx = ((u + 0.5) / n - 0.5) * roiSize, ly = ((v + 0.5) / n - 0.5) * roiSize;
                    double x = roiX + lx * c - ly * s, y = roiY + lx * s + ly * c;
                    float r = 0, g = 0, b = 0;
                    int xi = (int)Math.Floor(x - 0.5), yi = (int)Math.Floor(y - 0.5);
                    double fx = x - 0.5 - xi, fy = y - 0.5 - yi;
                    // bilinear; outside the picture is black (letterbox)
                    for (int k = 0; k < 4; k++)
                    {
                        int px = xi + (k & 1), py = yi + (k >> 1);
                        if (px < 0 || py < 0 || px >= fw || py >= fh) continue;
                        double w = ((k & 1) == 1 ? fx : 1 - fx) * ((k >> 1) == 1 ? fy : 1 - fy);
                        int i = (py * fw + px) * 4;
                        b += (float)(frame[i] * w); g += (float)(frame[i + 1] * w); r += (float)(frame[i + 2] * w);
                    }
                    r = r * InputScale + InputOffset; g = g * InputScale + InputOffset; b = b * InputScale + InputOffset;
                    if (nchw) { int o = v * n + u; inputData[o] = r; inputData[n * n + o] = g; inputData[2 * n * n + o] = b; }
                    else { int o = (v * n + u) * 3; inputData[o] = r; inputData[o + 1] = g; inputData[o + 2] = b; }
                }
        }

        static float Sigmoid(float v) { return 1f / (1f + (float)Math.Exp(-v)); }

        // crop pixel (0..inSize) -> image pixel
        void ToImage(double px, double py, out double x, out double y)
        {
            double lx = (px / inSize - 0.5) * roiSize, ly = (py / inSize - 0.5) * roiSize;
            double c = Math.Cos(roiRot), s = Math.Sin(roiRot);
            x = roiX + lx * c - ly * s; y = roiY + lx * s + ly * c;
        }

        void ResetRoi() { roiX = fw / 2.0; roiY = fh / 2.0; roiSize = Math.Max(fw, fh); roiRot = 0; haveRoi = false; }

        // ---------------------------------------------------------------- one frame
        readonly double[][] world = new double[33][];    // meters, camera frame (x right, y down, z away), hip-centered
        readonly float[] vis = new float[33];

        bool RunPose()
        {
            MakeInput();
            long[] shape = nchw ? new long[] { 1, 3, inSize, inSize } : new long[] { 1, inSize, inSize, 3 };
            LearningModelBinding binding = new LearningModelBinding(session);
            binding.Bind(inputName, TensorFloat.CreateFromArray(shape, inputData));
            LearningModelEvaluationResult res = session.Evaluate(binding, "pose");
            float[] screen = Floats(res.Outputs[outScreen]), w = Floats(res.Outputs[outWorld]);
            float flag = outFlag != null ? Floats(res.Outputs[outFlag])[0] : 1f;
            if (flag < 0f || flag > 1f) flag = Sigmoid(flag);
            if (flag < 0.5f) { ResetRoi(); Tracking = false; Skeleton = null; return false; }

            // image-space points (for the skeleton view and the next crop)
            double[] ix = new double[39], iy = new double[39];
            float[] sk = new float[33 * 3];
            for (int i = 0; i < 39; i++)
            {
                ToImage(screen[i * 5], screen[i * 5 + 1], out ix[i], out iy[i]);
                if (i < 33)
                {
                    float v = screen[i * 5 + 3]; if (v < 0f || v > 1f) v = Sigmoid(v);
                    vis[i] = v;
                    sk[i * 3] = (float)(ix[i] / fw); sk[i * 3 + 1] = (float)(iy[i] / fh); sk[i * 3 + 2] = v;
                }
            }
            Skeleton = sk; Tracking = true;
            // world points: the model gives them in the crop's orientation; turn them back by the crop's rotation
            double c = Math.Cos(roiRot), s = Math.Sin(roiRot);
            for (int i = 0; i < 33; i++)
            {
                double x = w[i * 3], y = w[i * 3 + 1], z = w[i * 3 + 2];
                world[i] = new[] { x * c - y * s, x * s + y * c, z };
            }
            // next crop: centred on landmark 33, size from 33->34, turned so 33->34 points up (MediaPipe's rule)
            double vx = ix[34] - ix[33], vy = iy[34] - iy[33];
            double len = Math.Sqrt(vx * vx + vy * vy);
            if (len > 4)
            {
                roiX = ix[33]; roiY = iy[33]; roiSize = len * 2 * 1.25; roiRot = Math.Atan2(vx, -vy); haveRoi = true;
            }
            return true;
        }

        static float[] Floats(object o)
        {
            TensorFloat t = (TensorFloat)o;
            IReadOnlyList<float> v = t.GetAsVectorView();
            float[] a = new float[v.Count];
            for (int i = 0; i < a.Length; i++) a[i] = v[i];
            return a;
        }

        // ---------------------------------------------------------------- into VR space
        // camera frame -> a person-facing frame (right, up, back), as seen by someone facing the camera
        static double[] Local(double[] p) { return new[] { -p[0], -p[1], p[2] }; }

        // smoothed tracker positions (OpenVR standing space), by tracker index 1..5
        readonly double[][] smooth = new double[6][];
        readonly double[] smoothYaw = new double[6];

        void Send(Config c, VrOverlay vr)
        {
            HmdMatrix34_t hmd;
            if (!HmdPose(vr, out hmd)) { Status = "Waiting for SteamVR (needs the headset to place the trackers)"; return; }
            double[] hp = { hmd.m3, hmd.m7, hmd.m11 };
            double yaw = c.CamYawDegrees * Math.PI / 180, scale = c.CamScale;
            // anchor: the middle of the ears follows the headset
            double[] head = Mid(world[7], world[8]);
            Func<double[], double[]> toVr = delegate (double[] p)
            {
                double[] l = Local(Sub(p, head));
                double lx = l[0] * scale, ly = l[1] * scale, lz = l[2] * scale;
                // yaw rotation (camera direction found at calibration), then to the headset
                return new[] { hp[0] + lx * Math.Cos(yaw) + lz * Math.Sin(yaw), hp[1] + ly, hp[2] - lx * Math.Sin(yaw) + lz * Math.Cos(yaw) };
            };
            double[] lHip = toVr(world[23]), rHip = toVr(world[24]);
            double[][] pts = new double[6][];
            pts[1] = Mid(lHip, rHip);
            pts[2] = toVr(Mid(world[27], world[29]));   // left foot: between ankle and heel
            pts[3] = toVr(Mid(world[28], world[30]));
            pts[4] = toVr(world[25]); pts[5] = toVr(world[26]);
            // yaw (Unity) for each tracker: hips from the hip line, feet from heel -> toe, knees follow the hips
            double hipYaw = UnityYawFromRight(Sub(rHip, lHip));
            double[] yaws = new double[6];
            yaws[1] = hipYaw; yaws[4] = hipYaw; yaws[5] = hipYaw;
            yaws[2] = UnityYawFromForward(Sub(toVr(world[31]), toVr(world[29])));
            yaws[3] = UnityYawFromForward(Sub(toVr(world[32]), toVr(world[30])));
            int[] needs = { 0, 23, 27, 28, 25, 26 };
            double a = 1 - Math.Max(0, Math.Min(95, c.CamSmoothing)) / 100.0;   // 0 smoothing -> follow at once
            OscSender osc = Osc(c);
            int count = c.CamKnees ? 5 : 3;
            for (int t = 1; t <= count; t++)
            {
                if (vis[needs[t]] < 0.3f && smooth[t] != null) continue;   // can't see it: hold where it was
                if (smooth[t] == null) { smooth[t] = pts[t]; smoothYaw[t] = yaws[t]; }
                else
                {
                    for (int k = 0; k < 3; k++) smooth[t][k] += (pts[t][k] - smooth[t][k]) * a;
                    double dy = yaws[t] - smoothYaw[t]; while (dy > 180) dy -= 360; while (dy < -180) dy += 360;
                    smoothYaw[t] += dy * a;
                }
                // OpenVR (right-handed) -> Unity (left-handed): flip z
                osc.Vec3("/tracking/trackers/" + t + "/position", (float)smooth[t][0], (float)smooth[t][1], (float)-smooth[t][2]);
                osc.Vec3("/tracking/trackers/" + t + "/rotation", 0f, (float)smoothYaw[t], 0f);
            }
            // the headset, so VRChat lines the trackers up with you
            double[] e = UnityEuler(hmd);
            osc.Vec3("/tracking/trackers/head/position", hmd.m3, hmd.m7, -hmd.m11);
            osc.Vec3("/tracking/trackers/head/rotation", (float)e[0], (float)e[1], (float)e[2]);
            Status = "Tracking: " + (c.CamKnees ? "hip, feet and knees" : "hip and feet") + " sent to VRChat · " + Fps.ToString("0") + " fps · " + openCamera;
        }

        OscSender osc; string oscKey;
        OscSender Osc(Config c)
        {
            string k = c.OscIp + ":" + c.OscPort;
            if (osc == null || k != oscKey) { if (osc != null) osc.Dispose(); osc = new OscSender(c.OscIp, c.OscPort); oscKey = k; }
            return osc;
        }

        static readonly TrackedDevicePose_t[] poses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
        static bool HmdPose(VrOverlay vr, out HmdMatrix34_t m)
        {
            m = new HmdMatrix34_t();
            try
            {
                if (vr == null || !vr.Connected || OpenVR.System == null) return false;
                OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);
                if (!poses[0].bPoseIsValid) return false;
                m = poses[0].mDeviceToAbsoluteTracking;
                return true;
            }
            catch { return false; }
        }

        // headset yaw (degrees) in OpenVR's standing space: 0 = facing -Z
        static double HmdYawDegrees(HmdMatrix34_t m)
        {
            // forward = -Z column
            double fx = -m.m2, fz = -m.m10;
            return Math.Atan2(-fx, -fz) * 180 / Math.PI;
        }

        // Unity Euler angles (degrees, VRChat's order) from an OpenVR pose matrix
        static double[] UnityEuler(HmdMatrix34_t m)
        {
            // flip z: Unity matrix = S M S, S = diag(1,1,-1)
            double m00 = m.m0, m01 = m.m1, m02 = -m.m2, m10 = m.m4, m11 = m.m5, m12 = -m.m6, m20 = -m.m8, m21 = -m.m9, m22 = m.m10;
            double x = Math.Asin(Math.Max(-1, Math.Min(1, -m12)));
            double y = Math.Atan2(m02, m22), z = Math.Atan2(m10, m11);
            return new[] { x * 180 / Math.PI, y * 180 / Math.PI, z * 180 / Math.PI };
        }

        // vectors are in OpenVR space; Unity yaw of a body whose right side points along r / front along f
        static double UnityYawFromRight(double[] r) { double ux = r[0], uz = -r[2]; return Math.Atan2(-uz, ux) * 180 / Math.PI; }
        static double UnityYawFromForward(double[] f) { double ux = f[0], uz = -f[2]; return Math.Atan2(ux, uz) * 180 / Math.PI; }

        static double[] Mid(double[] a, double[] b) { return new[] { (a[0] + b[0]) / 2, (a[1] + b[1]) / 2, (a[2] + b[2]) / 2 }; }
        static double[] Sub(double[] a, double[] b) { return new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] }; }

        // ---------------------------------------------------------------- calibration: T-pose facing the camera
        // The headset's yaw while you face the camera gives the camera's direction; your height sets the scale.
        public double CalYaw = double.NaN, CalScale = double.NaN;   // read by the window, which saves them
        void Calibrate(VrOverlay vr)
        {
            HmdMatrix34_t hmd;
            if (!Tracking) { CalibrationStatus = "Couldn't see you: stand fully in view of the camera and try again"; return; }
            if (!HmdPose(vr, out hmd)) { CalibrationStatus = "SteamVR and the headset are needed to calibrate"; return; }
            double[] head = Mid(world[7], world[8]), heels = Mid(world[29], world[30]);
            double bodyHead = Local(Sub(head, heels))[1];   // ears above heels, meters (model)
            double realHead = hmd.m7 - 0.0;                 // headset above the floor
            if (bodyHead < 0.8 || realHead < 0.8) { CalibrationStatus = "Stand up straight with your whole body in view, then try again"; return; }
            CalScale = Math.Max(0.7, Math.Min(1.4, realHead / bodyHead));
            CalYaw = HmdYawDegrees(hmd);
            for (int i = 0; i < smooth.Length; i++) smooth[i] = null;
            CalibrationStatus = "Calibrated at " + DateTime.Now.ToString("HH:mm") + " (scale " + CalScale.ToString("0.00") + ")";
            Engine.Log("Camera tracking: " + CalibrationStatus + ".");
        }

        // ---------------------------------------------------------------- the loop
        void Loop()
        {
            DateTime fpsFrom = DateTime.Now; int frames = 0;
            DateTime nextPreview = DateTime.MinValue;
            while (running)
            {
                Config c = getCfg();
                try
                {
                    if (!c.CamOn) { if (reader != null) CloseCamera(); Status = "Off"; Tracking = false; Skeleton = null; Thread.Sleep(300); continue; }
                    if (!ModelInstalled) { Status = "The pose model isn't downloaded yet (button above)"; Thread.Sleep(1000); continue; }
                    if (session == null) { Status = "Loading the pose model…"; LoadModel(); }
                    if (reader == null || (c.CamDevice.Length > 0 && c.CamDevice != openCamera))
                    { Status = "Starting the camera…"; OpenCamera(c.CamDevice); ResetRoi(); }
                    if (!GrabFrame()) { Thread.Sleep(5); continue; }
                    if (!haveRoi && roiSize <= 0) ResetRoi();
                    bool ok = RunPose();
                    frames++;
                    if ((DateTime.Now - fpsFrom).TotalSeconds >= 1) { Fps = frames / (float)(DateTime.Now - fpsFrom).TotalSeconds; frames = 0; fpsFrom = DateTime.Now; }
                    if (DateTime.Now >= nextPreview) { nextPreview = DateTime.Now.AddMilliseconds(100); MakePreview(); }
                    VrOverlay vr = getVr();
                    if (wantCalibrate && DateTime.Now >= calibrateAt) { wantCalibrate = false; Calibrate(vr); }
                    else if (wantCalibrate) CalibrationStatus = "T-pose facing the camera… " + Math.Ceiling((calibrateAt - DateTime.Now).TotalSeconds) + " s";
                    if (!ok) { Status = "Looking for you: stand fully in view of the camera · " + openCamera; continue; }
                    if (!c.CamCalibrated) { Status = "Seeing you. Calibrate (T-pose facing the camera) to start sending trackers"; continue; }
                    if (c.CamSendOsc) Send(c, vr);
                    else Status = "Seeing you (sending to VRChat is off)";
                }
                catch (Exception e)
                {
                    Status = "Camera tracking: " + e.Message;
                    CloseCamera(); session = null; Thread.Sleep(3000);
                }
            }
            CloseCamera();
        }

        // a small copy of the camera picture for the skeleton view
        void MakePreview()
        {
            int pw = 320, ph = Math.Max(1, fh * 320 / Math.Max(1, fw));
            Bitmap b = new Bitmap(pw, ph, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            System.Drawing.Imaging.BitmapData d = b.LockBits(new Rectangle(0, 0, pw, ph), System.Drawing.Imaging.ImageLockMode.WriteOnly, b.PixelFormat);
            int[] row = new int[pw];
            for (int y = 0; y < ph; y++)
            {
                int sy = y * fh / ph;
                for (int x = 0; x < pw; x++) { int i = (sy * fw + x * fw / pw) * 4; row[x] = frame[i] | (frame[i + 1] << 8) | (frame[i + 2] << 16); }
                Marshal.Copy(row, 0, d.Scan0 + y * d.Stride, pw);
            }
            b.UnlockBits(d);
            Bitmap old = Preview; Preview = b;
            if (old != null) ThreadPool.QueueUserWorkItem(delegate { Thread.Sleep(500); old.Dispose(); });
        }

        // ---------------------------------------------------------------- the skeleton picture (window and VR panel)
        static readonly int[][] Bones = {
            new[] { 11, 12 }, new[] { 11, 23 }, new[] { 12, 24 }, new[] { 23, 24 },
            new[] { 11, 13 }, new[] { 13, 15 }, new[] { 12, 14 }, new[] { 14, 16 },
            new[] { 23, 25 }, new[] { 25, 27 }, new[] { 27, 29 }, new[] { 29, 31 }, new[] { 27, 31 },
            new[] { 24, 26 }, new[] { 26, 28 }, new[] { 28, 30 }, new[] { 30, 32 }, new[] { 28, 32 },
            new[] { 0, 7 }, new[] { 0, 8 } };
        static readonly int[] TrackerPoints = { 23, 24, 25, 26, 27, 28 };

        // draws the camera picture (if any) with the skeleton over it into r; sent trackers are big dots
        public static void DrawSkeleton(Graphics g, RectangleF r, float[] sk, Bitmap preview, Color bone, Color joint, Color tracker, Color empty, bool knees)
        {
            if (preview != null)
            {
                float a = preview.Width / (float)preview.Height, ra = r.Width / r.Height;
                RectangleF dst = a > ra ? new RectangleF(r.X, r.Y + (r.Height - r.Width / a) / 2, r.Width, r.Width / a)
                                        : new RectangleF(r.X + (r.Width - r.Height * a) / 2, r.Y, r.Height * a, r.Height);
                try { g.DrawImage(preview, dst); } catch { }
                using (SolidBrush dim = new SolidBrush(Color.FromArgb(110, 0, 0, 0))) g.FillRectangle(dim, dst);
                r = dst;
            }
            if (sk == null) return;
            System.Drawing.Drawing2D.SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Func<int, PointF> P = i => new PointF(r.X + sk[i * 3] * r.Width, r.Y + sk[i * 3 + 1] * r.Height);
            using (Pen pen = new Pen(bone, Math.Max(2f, r.Width / 120f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                foreach (int[] b in Bones)
                    if (sk[b[0] * 3 + 2] > 0.3f && sk[b[1] * 3 + 2] > 0.3f) g.DrawLine(pen, P(b[0]), P(b[1]));
            float jr = Math.Max(2.5f, r.Width / 110f);
            using (SolidBrush jb = new SolidBrush(joint))
                for (int i = 0; i < 33; i++) if (sk[i * 3 + 2] > 0.3f && Array.IndexOf(TrackerPoints, i) < 0 && i > 10) { PointF p = P(i); g.FillEllipse(jb, p.X - jr, p.Y - jr, jr * 2, jr * 2); }
            float tr = jr * 2.2f;
            using (SolidBrush tb = new SolidBrush(tracker))
            using (Pen ring = new Pen(Color.White, Math.Max(1.5f, jr / 2)))
            {
                // hip (between the hip joints), feet, and knees when they're sent
                List<PointF> dots = new List<PointF>();
                PointF lh = P(23), rh = P(24);
                dots.Add(new PointF((lh.X + rh.X) / 2, (lh.Y + rh.Y) / 2));
                dots.Add(P(27)); dots.Add(P(28));
                if (knees) { dots.Add(P(25)); dots.Add(P(26)); }
                foreach (PointF p in dots) { g.FillEllipse(tb, p.X - tr, p.Y - tr, tr * 2, tr * 2); g.DrawEllipse(ring, p.X - tr, p.Y - tr, tr * 2, tr * 2); }
            }
            g.SmoothingMode = old;
        }
    }
}
