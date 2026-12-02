// SteamVR devices and their battery levels (headset, controllers, trackers), and the battery overlay picture. (C# 5)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Text;
using System.Text.RegularExpressions;
using Valve.VR;

namespace OscStats
{
    public class VrDevice
    {
        public uint Index;
        public string Kind;      // "headset", "left", "right", "controller", "tracker", "other"
        public string Name;      // "Left controller", "Waist tracker", "Headset"...
        public string Serial;
        public string DefaultName;       // the name SteamVR gives it (Name may be your own name for it)
        public bool Show = true;         // on the battery overlay
        // settings key: the serial number, made safe for config.json paths
        public string Key { get { string s = string.IsNullOrEmpty(Serial) ? Kind + "_" + Index : Serial; return Regex.Replace(s, @"[^A-Za-z0-9_\-]", "_"); } }
        public float Battery = -1;   // 0..1, -1 = doesn't report a battery
        public bool Charging;
        public bool HasBattery { get { return Battery >= 0; } }
        public int Percent { get { return (int)Math.Round(Battery * 100); } }
    }

    public static class Devices
    {
        // Every connected device that reports a battery (call with SteamVR connected).
        public static List<VrDevice> Read()
        {
            List<VrDevice> list = new List<VrDevice>();
            CVRSystem sys = OpenVR.System;
            if (sys == null) return list;
            for (uint i = 0; i < OpenVR.k_unMaxTrackedDeviceCount; i++)
            {
                if (!sys.IsTrackedDeviceConnected(i)) continue;
                ETrackedDeviceClass cls = sys.GetTrackedDeviceClass(i);
                if (cls == ETrackedDeviceClass.Invalid || cls == ETrackedDeviceClass.TrackingReference || cls == ETrackedDeviceClass.DisplayRedirect) continue;
                ETrackedPropertyError err = ETrackedPropertyError.TrackedProp_Success;
                bool provides = sys.GetBoolTrackedDeviceProperty(i, ETrackedDeviceProperty.Prop_DeviceProvidesBatteryStatus_Bool, ref err);
                float level = sys.GetFloatTrackedDeviceProperty(i, ETrackedDeviceProperty.Prop_DeviceBatteryPercentage_Float, ref err);
                bool hasLevel = err == ETrackedPropertyError.TrackedProp_Success;
                // headset, controllers and trackers are always listed (no limit), even when SteamVR gives no battery
                // for them (e.g. Quest controllers through Virtual Desktop at times): they show "—" until it does
                bool core = cls == ETrackedDeviceClass.HMD || cls == ETrackedDeviceClass.Controller || cls == ETrackedDeviceClass.GenericTracker;
                if (!provides && !hasLevel && !core) continue;
                VrDevice d = new VrDevice { Index = i };
                d.Battery = hasLevel ? Math.Max(0f, Math.Min(1f, level)) : -1;
                err = ETrackedPropertyError.TrackedProp_Success;
                d.Charging = sys.GetBoolTrackedDeviceProperty(i, ETrackedDeviceProperty.Prop_DeviceIsCharging_Bool, ref err) && err == ETrackedPropertyError.TrackedProp_Success;
                d.Serial = Prop(sys, i, ETrackedDeviceProperty.Prop_SerialNumber_String);
                string model = Prop(sys, i, ETrackedDeviceProperty.Prop_ModelNumber_String);
                string type = Prop(sys, i, ETrackedDeviceProperty.Prop_ControllerType_String).ToLowerInvariant();
                if (cls == ETrackedDeviceClass.HMD) { d.Kind = "headset"; d.Name = "Headset"; }
                else if (cls == ETrackedDeviceClass.Controller)
                {
                    ETrackedControllerRole role = sys.GetControllerRoleForTrackedDeviceIndex(i);
                    if (role == ETrackedControllerRole.LeftHand) { d.Kind = "left"; d.Name = "Left controller"; }
                    else if (role == ETrackedControllerRole.RightHand) { d.Kind = "right"; d.Name = "Right controller"; }
                    else { d.Kind = "controller"; d.Name = model.Length > 0 ? model : "Controller"; }
                }
                else if (cls == ETrackedDeviceClass.GenericTracker)
                {
                    d.Kind = "tracker";
                    // Vive-style trackers report their role in the controller type: "vive_tracker_left_foot"
                    Match m = Regex.Match(type, @"tracker_(.+)$");
                    string role = m.Success && m.Groups[1].Value != "handed" ? m.Groups[1].Value.Replace('_', ' ') : "";
                    d.Name = role.Length > 0 ? char.ToUpperInvariant(role[0]) + role.Substring(1) + " tracker"
                                             : (model.Length > 0 ? model : "Tracker") + (d.Serial.Length > 4 ? " " + d.Serial.Substring(d.Serial.Length - 4) : "");
                }
                else { d.Kind = "other"; d.Name = model.Length > 0 ? model : "Device"; }
                list.Add(d);
            }
            // headset, left, right, then the rest in name order
            list.Sort(delegate (VrDevice a, VrDevice b)
            {
                int c = Order(a).CompareTo(Order(b));
                return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        static int Order(VrDevice d) { return d.Kind == "headset" ? 0 : d.Kind == "left" ? 1 : d.Kind == "right" ? 2 : d.Kind == "controller" ? 3 : d.Kind == "tracker" ? 4 : 5; }

        static string Prop(CVRSystem sys, uint i, ETrackedDeviceProperty p)
        {
            ETrackedPropertyError err = ETrackedPropertyError.TrackedProp_Success;
            StringBuilder sb = new StringBuilder(256);
            sys.GetStringTrackedDeviceProperty(i, p, sb, 256, ref err);
            return err == ETrackedPropertyError.TrackedProp_Success ? sb.ToString().Trim() : "";
        }

        public static Color LevelColor(VrDevice d)
        {
            if (d.Charging) return Color.FromArgb(96, 165, 250);           // blue while charging
            if (d.Battery < 0.2f) return Color.FromArgb(248, 113, 113);     // red
            if (d.Battery < 0.5f) return Color.FromArgb(251, 191, 36);      // yellow
            return Color.FromArgb(74, 222, 128);                            // green
        }

        // ---- the battery overlay: one row per device (name, bar, percent, ⚡ when charging)
        public static Bitmap Render(List<VrDevice> devs, string fontName, Color text, Color background)
        {
            const int W = 560, rowH = 58, pad = 22;
            int rows = Math.Max(1, devs.Count);
            int H = pad * 2 + rows * rowH - 10;
            Bitmap bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            using (Font name = SafeFont(fontName, 27f, FontStyle.Bold))
            using (Font pct = SafeFont(fontName, 27f, FontStyle.Bold))
            using (SolidBrush fg = new SolidBrush(text))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                using (GraphicsPath p = Round(new RectangleF(0, 0, W - 1, H - 1), 20)) using (SolidBrush b = new SolidBrush(background)) g.FillPath(b, p);
                if (devs.Count == 0)
                {
                    g.DrawString("No devices with a battery", name, fg, pad, pad + 4);
                    return bmp;
                }
                StringFormat right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
                StringFormat left = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                for (int i = 0; i < devs.Count; i++)
                {
                    VrDevice d = devs[i];
                    float y = pad + i * rowH;
                    RectangleF row = new RectangleF(pad, y, W - pad * 2, rowH - 10);
                    // name
                    g.DrawString(d.Name, name, fg, new RectangleF(row.X, row.Y, 300, row.Height), left);
                    // bar
                    RectangleF bar = new RectangleF(row.X + 308, row.Y + row.Height / 2 - 10, 112, 20);
                    using (GraphicsPath bp = Round(bar, 9)) using (SolidBrush b = new SolidBrush(Color.FromArgb(70, text))) g.FillPath(b, bp);
                    if (d.HasBattery && d.Battery > 0.01f)
                    {
                        RectangleF fill = new RectangleF(bar.X, bar.Y, Math.Max(bar.Height, bar.Width * d.Battery), bar.Height);
                        using (GraphicsPath fp = Round(fill, 9)) using (SolidBrush b = new SolidBrush(LevelColor(d))) g.FillPath(b, fp);
                    }
                    // percent (+ charging bolt)
                    string s = d.HasBattery ? d.Percent + "%" : "—";
                    RectangleF pr = new RectangleF(bar.Right + 6, row.Y, row.Right - bar.Right - 6, row.Height);
                    if (d.Charging)   // bolt in the middle of the bar
                    {
                        // a filled lightning bolt
                        float cx = bar.X + bar.Width / 2, cy = bar.Y + bar.Height / 2, k = bar.Height * 0.75f;
                        PointF[] bolt = {
                            new PointF(cx + k * 0.15f, cy - k), new PointF(cx - k * 0.45f, cy + k * 0.12f), new PointF(cx - k * 0.02f, cy + k * 0.12f),
                            new PointF(cx - k * 0.15f, cy + k), new PointF(cx + k * 0.45f, cy - k * 0.12f), new PointF(cx + k * 0.02f, cy - k * 0.12f) };
                        using (SolidBrush b = new SolidBrush(Color.White)) g.FillPolygon(b, bolt);
                        using (Pen p = new Pen(Color.FromArgb(120, 0, 0, 0), 1.5f)) g.DrawPolygon(p, bolt);
                    }
                    g.DrawString(s, pct, fg, pr, right);
                }
            }
            return bmp;
        }

        static Font SafeFont(string n, float px, FontStyle st)
        {
            try { return new Font(string.IsNullOrEmpty(n) ? "Segoe UI" : n, px, st, GraphicsUnit.Pixel); }
            catch { return new Font("Segoe UI", px, st, GraphicsUnit.Pixel); }
        }

        static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
