// Controllers for the Playspace tab's "Drag controller" and "Floor controller" choices. (C# 5)
//   ""             Auto detect: SteamVR's left / right hand controllers (the default)
//   "device:SERIAL" one connected controller, used directly even when SteamVR gives the hand role to a device from
//                  another tracking system (Virtual Desktop hand tracking, Lighthouse controllers with a Quest, ...)
//   "model:NAME"   a controller type from SteamVR's render models (every company's controllers SteamVR knows), for
//                  its shape on the floor; a connected controller of that type is used when there is one
// The floor is found from the controller's 3D model: the lowest point of the model, the way it lies right now.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Valve.VR;

namespace OscStats
{
    internal static class ControllerCatalog
    {
        internal const string Auto = "", DevicePrefix = "device:", ModelPrefix = "model:";
        internal const double DefaultLift = 0.04;   // controller origin above the floor when its model can't be read

        // (id, label) pairs, Auto first; replaced as a whole, so readers on other threads see a complete list
        static volatile KeyValuePair<string, string>[] items = { new KeyValuePair<string, string>(Auto, "Auto detect") };
        internal static KeyValuePair<string, string>[] Items { get { return items; } }

        internal static string Label(string id)
        {
            foreach (KeyValuePair<string, string> item in items) if (item.Key == (id ?? "")) return item.Value;
            return (id ?? "").StartsWith(DevicePrefix, StringComparison.Ordinal) ? "Saved controller (not connected)" : "Auto detect";
        }

        // ---- the list (Playspace thread, every few seconds)
        static long nextRefresh;
        static readonly Dictionary<uint, string> deviceModel = new Dictionary<uint, string>();
        static readonly Dictionary<uint, string> deviceSerial = new Dictionary<uint, string>();

        internal static void Refresh(long nowMs)
        {
            if (nowMs < nextRefresh) return;
            nextRefresh = nowMs + 3000;
            CVRSystem sys = OpenVR.System;
            if (sys == null) return;
            var list = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>(Auto, "Auto detect") };
            var seen = new HashSet<string>();
            deviceModel.Clear(); deviceSerial.Clear();
            for (uint i = 0; i < OpenVR.k_unMaxTrackedDeviceCount; i++)
            {
                if (sys.GetTrackedDeviceClass(i) != ETrackedDeviceClass.Controller) continue;
                string serial = Prop(sys, i, ETrackedDeviceProperty.Prop_SerialNumber_String);
                if (serial.Length == 0) continue;
                string model = Prop(sys, i, ETrackedDeviceProperty.Prop_RenderModelName_String);
                deviceModel[i] = model; deviceSerial[i] = serial;
                string name = Prop(sys, i, ETrackedDeviceProperty.Prop_ModelNumber_String);
                string maker = Prop(sys, i, ETrackedDeviceProperty.Prop_ManufacturerName_String);
                if (name.Length == 0) name = ModelLabel(model) ?? "Controller";
                string label = "Connected: " + name + (maker.Length > 0 && name.IndexOf(maker, StringComparison.OrdinalIgnoreCase) < 0 ? " · " + maker : "");
                if (seen.Add(label)) list.Add(new KeyValuePair<string, string>(DevicePrefix + serial, label));
                else list.Add(new KeyValuePair<string, string>(DevicePrefix + serial, label + " · " + serial));
            }
            CVRRenderModels rm = OpenVR.RenderModels;
            if (rm != null)
            {
                var models = new List<KeyValuePair<string, string>>();
                uint count = rm.GetRenderModelCount();
                for (uint i = 0; i < count; i++)
                {
                    var sb = new StringBuilder(512);
                    rm.GetRenderModelName(i, sb, 512);
                    string baseName = BaseName(sb.ToString());
                    string label = baseName == null ? null : ModelLabel(baseName);
                    if (label == null || !seen.Add(label)) continue;
                    models.Add(new KeyValuePair<string, string>(ModelPrefix + baseName, label));
                }
                models.Sort((a, b) => string.Compare(a.Value, b.Value, StringComparison.OrdinalIgnoreCase));
                list.AddRange(models);
            }
            KeyValuePair<string, string>[] old = items;
            bool same = old.Length == list.Count;
            for (int i = 0; same && i < old.Length; i++) same = old[i].Key == list[i].Key && old[i].Value == list[i].Value;
            if (!same) items = list.ToArray();
        }

        static string Prop(CVRSystem sys, uint device, ETrackedDeviceProperty p)
        {
            ETrackedPropertyError err = ETrackedPropertyError.TrackedProp_Success;
            var sb = new StringBuilder(256);
            sys.GetStringTrackedDeviceProperty(device, p, sb, 256, ref err);
            return err == ETrackedPropertyError.TrackedProp_Success ? sb.ToString() : "";
        }

        // "{vrlink}pico_4_controller_left" -> "{vrlink}pico_4_controller"; null for things that aren't hand controllers
        static string BaseName(string name)
        {
            string lower = name.ToLowerInvariant();
            if (lower.StartsWith("{system}", StringComparison.Ordinal)) { name = name.Substring(8); lower = lower.Substring(8); }
            if (lower.Contains("/") || lower.Contains("tracker") || lower.Contains("basestation") || lower.Contains("hmd") ||
                lower.Contains("glove") || lower.Contains("steam_controller") || lower.Contains("mrhat") || lower.StartsWith("ref_", StringComparison.Ordinal))
                return null;
            if (!lower.Contains("controller") && !lower.Contains("knu")) return null;
            if (lower.EndsWith("_left", StringComparison.Ordinal)) return name.Substring(0, name.Length - 5);
            if (lower.EndsWith("_right", StringComparison.Ordinal)) return name.Substring(0, name.Length - 6);
            return name;
        }

        static readonly string[][] Known = {
            new[] { "valve_controller_knu_1_0", "Valve · Index controller" },
            new[] { "valve_controller_knu_ev2_0", "Valve · Index controller (EV2 dev kit)" },
            new[] { "valve_controller_knu_ev1_3", "Valve · Index controller (EV1.3 dev kit)" },
            new[] { "frame_controller", "Valve · Steam Frame controller" },
            new[] { "vr_controller_vive_1_5", "HTC · Vive wand" },
            new[] { "vr_controller_05_wireless_b", "HTC · Vive Pre wand" },
            new[] { "vive_focus3_controller", "HTC · Vive Focus 3 / XR Elite controller" },
            new[] { "vive_cosmos_controller", "HTC · Vive Cosmos controller" },
            new[] { "oculus_cv1_controller", "Meta · Rift CV1 Touch" },
            new[] { "oculus_rifts_controller", "Meta · Rift S Touch" },
            new[] { "oculus_quest_controller", "Meta · Quest 1 Touch" },
            new[] { "oculus_quest2_controller", "Meta · Quest 2 Touch" },
            new[] { "oculus_quest_plus_controller", "Meta · Quest 3 / 3S Touch Plus" },
            new[] { "oculus_quest_pro_controller", "Meta · Quest Pro Touch Pro" },
            new[] { "pico_4_ultra_controller", "Pico · Pico 4 Ultra controller" },
            new[] { "pico_4_controller", "Pico · Pico 4 controller" },
            new[] { "generic_controller", "SteamVR · Generic controller" } };

        static readonly string[][] Makers = {
            new[] { "holographic", "Windows Mixed Reality" }, new[] { "wmr", "Windows Mixed Reality" }, new[] { "playstation", "Sony" },
            new[] { "psvr", "Sony" }, new[] { "pimax", "Pimax" }, new[] { "htc", "HTC" }, new[] { "vive", "HTC" }, new[] { "oculus", "Meta" },
            new[] { "pico", "Pico" }, new[] { "valve", "Valve" }, new[] { "index", "Valve" }, new[] { "varjo", "Varjo" }, new[] { "samsung", "Samsung" },
            new[] { "hp_", "HP" }, new[] { "reverb", "HP" }, new[] { "bigscreen", "Bigscreen" }, new[] { "shiftall", "Shiftall" } };

        // A readable name: "Company · Controller"
        internal static string ModelLabel(string model)
        {
            if (string.IsNullOrEmpty(model)) return null;
            string driver = "";
            string name = model;
            if (name.StartsWith("{", StringComparison.Ordinal))
            {
                int end = name.IndexOf('}');
                if (end > 0) { driver = name.Substring(1, end - 1).ToLowerInvariant(); name = name.Substring(end + 1); }
            }
            string lower = name.ToLowerInvariant();
            if (lower.EndsWith("_left", StringComparison.Ordinal)) lower = lower.Substring(0, lower.Length - 5);
            else if (lower.EndsWith("_right", StringComparison.Ordinal)) lower = lower.Substring(0, lower.Length - 6);
            foreach (string[] k in Known) if (lower == k[0]) return k[1];
            string maker = null;
            foreach (string[] m in Makers) if (driver.Contains(m[0]) || lower.Contains(m[0])) { maker = m[1]; break; }
            string[] words = lower.Replace('-', '_').Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries);
            var title = new StringBuilder();
            foreach (string w in words)
            {
                if (title.Length > 0) title.Append(' ');
                title.Append(w.Length <= 2 ? w.ToUpperInvariant() : char.ToUpperInvariant(w[0]) + w.Substring(1));
            }
            if (maker == null) maker = driver.Length > 0 ? char.ToUpperInvariant(driver[0]) + driver.Substring(1) : "Other";
            return maker + " · " + title;
        }

        // ---- which device a choice means (Playspace thread)
        // device: the connected controller for the choice, or k_unTrackedDeviceIndexInvalid when there isn't one
        internal static uint Device(string id, ETrackedControllerRole preferRole)
        {
            const uint none = OpenVR.k_unTrackedDeviceIndexInvalid;
            if (string.IsNullOrEmpty(id)) return none;
            CVRSystem sys = OpenVR.System;
            if (sys == null) return none;
            if (id.StartsWith(DevicePrefix, StringComparison.Ordinal))
            {
                string serial = id.Substring(DevicePrefix.Length);
                foreach (KeyValuePair<uint, string> d in deviceSerial)
                    if (d.Value == serial && sys.IsTrackedDeviceConnected(d.Key)) return d.Key;
                return none;
            }
            if (id.StartsWith(ModelPrefix, StringComparison.Ordinal))
            {
                string wanted = BaseName(id.Substring(ModelPrefix.Length)) ?? id.Substring(ModelPrefix.Length);
                uint found = none;
                foreach (KeyValuePair<uint, string> d in deviceModel)
                {
                    if (!sys.IsTrackedDeviceConnected(d.Key)) continue;
                    string b = BaseName(d.Value);
                    if (b == null || !string.Equals(b, wanted, StringComparison.OrdinalIgnoreCase)) continue;
                    if (found == none || Side(d.Key) == preferRole) found = d.Key;
                }
                return found;
            }
            return none;
        }

        // Which hand a controller is for: its SteamVR role, else its role hint, else its model name
        internal static ETrackedControllerRole Side(uint device)
        {
            CVRSystem sys = OpenVR.System;
            if (sys == null || device >= OpenVR.k_unMaxTrackedDeviceCount) return ETrackedControllerRole.Invalid;
            if (sys.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.LeftHand) == device) return ETrackedControllerRole.LeftHand;
            if (sys.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.RightHand) == device) return ETrackedControllerRole.RightHand;
            ETrackedPropertyError err = ETrackedPropertyError.TrackedProp_Success;
            int hint = sys.GetInt32TrackedDeviceProperty(device, ETrackedDeviceProperty.Prop_ControllerRoleHint_Int32, ref err);
            if (err == ETrackedPropertyError.TrackedProp_Success && (hint == (int)ETrackedControllerRole.LeftHand || hint == (int)ETrackedControllerRole.RightHand))
                return (ETrackedControllerRole)hint;
            string model;
            if (!deviceModel.TryGetValue(device, out model)) model = Prop(sys, device, ETrackedDeviceProperty.Prop_RenderModelName_String);
            string number = Prop(sys, device, ETrackedDeviceProperty.Prop_ModelNumber_String).ToLowerInvariant();
            model = model.ToLowerInvariant();
            if (model.EndsWith("_left", StringComparison.Ordinal) || number.Contains("left")) return ETrackedControllerRole.LeftHand;
            if (model.EndsWith("_right", StringComparison.Ordinal) || number.Contains("right")) return ETrackedControllerRole.RightHand;
            return ETrackedControllerRole.Invalid;
        }

        // The render model to measure a device with: the chosen type, in the device's hand, else the device's own model
        internal static string ShapeFor(string id, uint device)
        {
            string own;
            if (!deviceModel.TryGetValue(device, out own)) own = OpenVR.System == null ? "" : Prop(OpenVR.System, device, ETrackedDeviceProperty.Prop_RenderModelName_String);
            if (string.IsNullOrEmpty(id) || !id.StartsWith(ModelPrefix, StringComparison.Ordinal)) return own;
            string b = id.Substring(ModelPrefix.Length);
            string lower = b.ToLowerInvariant();
            if (lower.EndsWith("_left", StringComparison.Ordinal) || lower.EndsWith("_right", StringComparison.Ordinal) || !LoadsWithSide(b)) return b;
            return b + (Side(device) == ETrackedControllerRole.RightHand ? "_right" : "_left");
        }

        static bool LoadsWithSide(string baseName)
        {
            CVRRenderModels rm = OpenVR.RenderModels;
            if (rm == null) return true;
            uint count = rm.GetRenderModelCount();
            string left = (baseName + "_left").ToLowerInvariant();
            for (uint i = 0; i < count; i++)
            {
                var sb = new StringBuilder(512);
                rm.GetRenderModelName(i, sb, 512);
                string n = sb.ToString().ToLowerInvariant();
                if (n == left || n == "{system}" + left) return true;
            }
            return false;
        }

        // ---- shapes: vertex positions of render models, loaded in the background (SteamVR loads them async)
        static readonly Dictionary<string, float[]> shapes = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Starts or continues loading a model; true once its points are ready
        internal static bool Prefetch(string model)
        {
            if (string.IsNullOrEmpty(model) || failed.Contains(model)) return false;
            if (shapes.ContainsKey(model)) return true;
            CVRRenderModels rm = OpenVR.RenderModels;
            if (rm == null) return false;
            IntPtr ptr = IntPtr.Zero;
            EVRRenderModelError e = rm.LoadRenderModel_Async(model, ref ptr);
            if (e == EVRRenderModelError.Loading) return false;
            if (e != EVRRenderModelError.None || ptr == IntPtr.Zero)
            {
                failed.Add(model);
                DebugLog.Write(DebugLog.Calibration, "Controller model " + model + " couldn't be loaded (" + e + "); the floor uses 4 cm for it.");
                return false;
            }
            try
            {
                RenderModel_t m = (RenderModel_t)Marshal.PtrToStructure(ptr, typeof(RenderModel_t));
                int floats = Marshal.SizeOf(typeof(RenderModel_Vertex_t)) / 4;   // position, normal, uv
                int n = (int)Math.Min(m.unVertexCount, 200000);
                float[] raw = new float[n * floats];
                if (n > 0) Marshal.Copy(m.rVertexData, raw, 0, raw.Length);
                float[] points = new float[n * 3];
                for (int i = 0; i < n; i++) Array.Copy(raw, i * floats, points, i * 3, 3);
                if (n == 0) failed.Add(model); else shapes[model] = points;
                DebugLog.Write(DebugLog.Calibration, "Controller model " + model + " loaded: " + n + " points.");
            }
            finally { rm.FreeRenderModel(ptr); }
            return shapes.ContainsKey(model);
        }

        // How far the controller's origin is above its lowest point, lying the way the pose says (1–8 cm for most
        // controllers lying flat, depending on the side). Falls back to 4 cm while the model loads or if it can't be read.
        internal static double Lift(string model, HmdMatrix34_t pose)
        {
            float[] p;
            if (string.IsNullOrEmpty(model) || !shapes.TryGetValue(model, out p)) { Prefetch(model); return DefaultLift; }
            double lowest = double.MaxValue;
            for (int i = 0; i < p.Length; i += 3)
            {
                double y = pose.m4 * p[i] + pose.m5 * p[i + 1] + pose.m6 * p[i + 2];
                if (y < lowest) lowest = y;
            }
            double lift = -lowest;
            // the origin can sit outside the model (a little below its lowest point), or 20 cm up when stood on end
            return lift >= -0.1 && lift <= 0.3 ? lift : DefaultLift;
        }
    }
}
