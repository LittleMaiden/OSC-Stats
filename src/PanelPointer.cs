// OSC Stats' laser for the in-game panels (OSC Stats menu, instance players, the Close tab). (C# 5)
// SteamVR's own laser only works on overlays that take input focus from the game, and SteamVR then renders
// VRChat at reduced resolution. This laser leaves focus with the game. It is only used while the SteamVR
// dashboard is closed; with the dashboard open the panels use SteamVR's laser instead.
// The beam starts at the controller's "tip" (from its render model), the same origin and angle as SteamVR's
// own laser, so switching between the two doesn't change where you're pointing.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Valve.VR;

namespace OscStats
{
    internal struct PointerHit
    {
        internal ulong Panel;      // 0 = pointing at nothing
        internal float U, V;       // where on the panel (0..1, V from the bottom, as SteamVR reports it)
        internal bool Down;        // trigger held on the pointing hand
    }

    // The controller's "tip" component: where SteamVR's dashboard laser starts and which way it points (-Z).
    // Without one (some controllers' models) the raw controller pose is used, as before.
    internal static class ControllerTip
    {
        static readonly string[] models = new string[OpenVR.k_unMaxTrackedDeviceCount];
        static readonly HmdMatrix34_t[] offsets = new HmdMatrix34_t[OpenVR.k_unMaxTrackedDeviceCount];
        static readonly bool[] known = new bool[OpenVR.k_unMaxTrackedDeviceCount];

        internal static HmdMatrix34_t Laser(uint device, HmdMatrix34_t pose, ulong inputSource)
        {
            if (device >= known.Length) return pose;
            string model = RenderModel(device);
            if (model != models[device] || !known[device])
            {
                models[device] = model;
                known[device] = false;
                if (string.IsNullOrEmpty(model) || inputSource == 0) return pose;
                var mode = new RenderModel_ControllerMode_State_t();
                var component = new RenderModel_ComponentState_t();
                try
                {
                    if (OpenVR.RenderModels == null ||
                        !OpenVR.RenderModels.GetComponentStateForDevicePath(model, OpenVR.k_pch_Controller_Component_Tip, inputSource, ref mode, ref component))
                        return pose;
                }
                catch { return pose; }
                offsets[device] = component.mTrackingToComponentLocal;
                known[device] = true;
            }
            return Multiply(pose, offsets[device]);
        }

        // Forget cached tips (controllers reconnected or swapped).
        internal static void Reset() { Array.Clear(known, 0, known.Length); Array.Clear(models, 0, models.Length); }

        static string RenderModel(uint device)
        {
            var error = ETrackedPropertyError.TrackedProp_Success;
            var text = new System.Text.StringBuilder(256);
            OpenVR.System.GetStringTrackedDeviceProperty(device, ETrackedDeviceProperty.Prop_RenderModelName_String, text, (uint)text.Capacity, ref error);
            return error == ETrackedPropertyError.TrackedProp_Success ? text.ToString() : null;
        }

        static HmdMatrix34_t Multiply(HmdMatrix34_t a, HmdMatrix34_t b)
        {
            return new HmdMatrix34_t
            {
                m0 = a.m0 * b.m0 + a.m1 * b.m4 + a.m2 * b.m8,
                m1 = a.m0 * b.m1 + a.m1 * b.m5 + a.m2 * b.m9,
                m2 = a.m0 * b.m2 + a.m1 * b.m6 + a.m2 * b.m10,
                m3 = a.m0 * b.m3 + a.m1 * b.m7 + a.m2 * b.m11 + a.m3,
                m4 = a.m4 * b.m0 + a.m5 * b.m4 + a.m6 * b.m8,
                m5 = a.m4 * b.m1 + a.m5 * b.m5 + a.m6 * b.m9,
                m6 = a.m4 * b.m2 + a.m5 * b.m6 + a.m6 * b.m10,
                m7 = a.m4 * b.m3 + a.m5 * b.m7 + a.m6 * b.m11 + a.m7,
                m8 = a.m8 * b.m0 + a.m9 * b.m4 + a.m10 * b.m8,
                m9 = a.m8 * b.m1 + a.m9 * b.m5 + a.m10 * b.m9,
                m10 = a.m8 * b.m2 + a.m9 * b.m6 + a.m10 * b.m10,
                m11 = a.m8 * b.m3 + a.m9 * b.m7 + a.m10 * b.m11 + a.m11
            };
        }
    }

    internal sealed class PanelPointer : IDisposable
    {
        const float BeamWidth = 0.006f, IdleLength = 1.2f, MaxLength = 6f;
        readonly string key;
        readonly ulong clickAction;
        readonly TrackedDevicePose_t[] poses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
        readonly OverlayTexture texture = new OverlayTexture();
        ulong leftSource, rightSource, beam;
        int hand = 1;                 // 0 left, 1 right; the player picks it by pulling that hand's trigger
        bool leftWas, rightWas, held, shown;
        int drawnKey = -1;

        internal PanelPointer(string appKey, ulong triggerAction)
        {
            key = appKey;
            clickAction = triggerAction;
        }

        internal PointerHit Update(ulong[] panels, Color accent)
        {
            if (leftSource == 0)
            {
                OpenVR.Input.GetInputSourceHandle("/user/hand/left", ref leftSource);
                OpenVR.Input.GetInputSourceHandle("/user/hand/right", ref rightSource);
            }
            OpenVR.System.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, poses);

            bool left = Trigger(leftSource), right = Trigger(rightSource);
            if (!held)   // pulling the other hand's trigger switches hands (never in the middle of a press)
            {
                if (hand == 1 && left && !leftWas) hand = 0;
                else if (hand == 0 && right && !rightWas) hand = 1;
            }
            leftWas = left; rightWas = right;
            held = hand == 0 ? left : right;

            var result = new PointerHit { Down = held };
            HmdVector3_t from, dir;
            if (!Ray(out from, out dir)) { Hide(); return result; }
            var ray = new VROverlayIntersectionParams_t { eOrigin = ETrackingUniverseOrigin.TrackingUniverseStanding, vSource = from, vDirection = dir };
            float nearest = float.MaxValue;
            foreach (ulong panel in panels)
            {
                if (panel == 0) continue;
                var hit = new VROverlayIntersectionResults_t();
                if (OpenVR.Overlay.ComputeOverlayIntersection(panel, ref ray, ref hit) && hit.fDistance > 0 && hit.fDistance < nearest)
                {
                    nearest = hit.fDistance;
                    result.Panel = panel; result.U = hit.vUVs.v0; result.V = hit.vUVs.v1;
                }
            }
            DrawBeam(from, dir, result.Panel != 0 ? nearest : IdleLength, result.Panel != 0, accent);
            return result;
        }

        bool Trigger(ulong source)
        {
            if (clickAction == 0) return false;
            var d = new InputDigitalActionData_t();
            return OpenVR.Input.GetDigitalActionData(clickAction, ref d, (uint)Marshal.SizeOf(typeof(InputDigitalActionData_t)), source) == EVRInputError.None &&
                   d.bActive && d.bState;
        }

        bool Ray(out HmdVector3_t from, out HmdVector3_t dir)
        {
            from = dir = new HmdVector3_t();
            uint device = OpenVR.System.GetTrackedDeviceIndexForControllerRole(hand == 0 ? ETrackedControllerRole.LeftHand : ETrackedControllerRole.RightHand);
            if (device >= poses.Length || !poses[device].bPoseIsValid) return false;
            HmdMatrix34_t m = ControllerTip.Laser(device, poses[device].mDeviceToAbsoluteTracking, hand == 0 ? leftSource : rightSource);
            from = new HmdVector3_t { v0 = m.m3, v1 = m.m7, v2 = m.m11 };
            dir = new HmdVector3_t { v0 = -m.m2, v1 = -m.m6, v2 = -m.m10 };   // the tip's forward (-Z), like SteamVR's laser
            return true;
        }

        // A thin beam from the controller to the panel (solid, bright tip) or a short faded beam into nothing.
        void DrawBeam(HmdVector3_t from, HmdVector3_t dir, float length, bool onPanel, Color accent)
        {
            var overlay = OpenVR.Overlay;
            if (beam == 0)
            {
                if (overlay.CreateOverlay(key + ".laser", "OSC Stats laser", ref beam) != EVROverlayError.None) { beam = 0; return; }
                overlay.SetOverlayWidthInMeters(beam, BeamWidth);
                overlay.SetOverlaySortOrder(beam, 50);
            }
            int cm = Math.Max(2, (int)Math.Round(Math.Min(length, MaxLength) * 50) * 2);   // redraw in 2 cm steps
            int drawKey = cm * 2 + (onPanel ? 1 : 0);
            if (drawKey != drawnKey)
            {
                drawnKey = drawKey;
                const int w = 4;
                int h = Math.Max(8, (int)Math.Round(w * cm / 100f / BeamWidth));
                using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    using (var fade = new LinearGradientBrush(new Rectangle(0, 0, w, h),   // top = far end
                        Color.FromArgb(onPanel ? 235 : 140, accent), Color.FromArgb(onPanel ? 60 : 10, accent), LinearGradientMode.Vertical))
                    {
                        g.FillRectangle(fade, 0, 0, w, h);
                        if (onPanel) using (var tip = new SolidBrush(Color.White)) g.FillRectangle(tip, 0, 0, w, Math.Min(h, w * 3));
                    }
                    texture.Upload(beam, bmp);
                }
            }
            length = cm / 100f;

            float dl = (float)Math.Sqrt(dir.v0 * dir.v0 + dir.v1 * dir.v1 + dir.v2 * dir.v2);
            if (dl < 1e-4f) { Hide(); return; }
            float dx = dir.v0 / dl, dy = dir.v1 / dl, dz = dir.v2 / dl;
            float cx = from.v0 + dx * length / 2, cy = from.v1 + dy * length / 2, cz = from.v2 + dz * length / 2;
            // Y runs along the beam; Z turns toward the headset so the flat beam faces you; X = Y × Z
            HmdMatrix34_t head = poses[0].mDeviceToAbsoluteTracking;
            float vx = head.m3 - cx, vy = head.m7 - cy, vz = head.m11 - cz;
            float along = vx * dx + vy * dy + vz * dz;
            vx -= along * dx; vy -= along * dy; vz -= along * dz;
            float vl = (float)Math.Sqrt(vx * vx + vy * vy + vz * vz);
            if (vl < 1e-4f) { Hide(); return; }
            vx /= vl; vy /= vl; vz /= vl;
            var t = new HmdMatrix34_t
            {
                m0 = dy * vz - dz * vy, m1 = dx, m2 = vx, m3 = cx,
                m4 = dz * vx - dx * vz, m5 = dy, m6 = vy, m7 = cy,
                m8 = dx * vy - dy * vx, m9 = dz, m10 = vz, m11 = cz
            };
            overlay.SetOverlayTransformAbsolute(beam, ETrackingUniverseOrigin.TrackingUniverseStanding, ref t);
            if (!shown) overlay.ShowOverlay(beam);
            shown = true;
        }

        internal void Hide()
        {
            held = false;
            if (shown && beam != 0) try { OpenVR.Overlay.HideOverlay(beam); } catch { }
            shown = false;
        }

        public void Dispose()
        {
            Hide();
            if (beam != 0) try { OpenVR.Overlay.DestroyOverlay(beam); } catch { }
            beam = 0;
            drawnKey = -1;
            leftSource = rightSource = 0;
            ControllerTip.Reset();
            texture.Dispose();
        }
    }
}
