using System;
using System.Drawing;
using System.Runtime.InteropServices;
using Valve.VR;

namespace OscStats
{
    internal sealed class VrKeyboardWindow : IDisposable
    {
        const ETrackingUniverseOrigin Origin = ETrackingUniverseOrigin.TrackingUniverseStanding;
        const uint Invalid = OpenVR.k_unTrackedDeviceIndexInvalid;
        const uint Hmd = OpenVR.k_unTrackedDeviceIndex_Hmd;
        static readonly uint EventSize = (uint)Marshal.SizeOf(typeof(VREvent_t));
        static readonly uint IntersectionMaskSize = (uint)Marshal.SizeOf(typeof(VROverlayIntersectionMaskPrimitive_t));
        static readonly HmdMatrix34_t Identity = new HmdMatrix34_t { m0 = 1, m5 = 1, m10 = 1 };
        enum GrabMode { Grip, Move, Resize }
        readonly VrDashboard dashboard;
        readonly OverlayTexture texture = new OverlayTexture();
        readonly TrackedDevicePose_t[] poses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
        ulong handle, dashboardHandle;
        bool visible, hasDashboardAnchor, pinned, loadedPlacement, placed;
        int layoutWidth, layoutHeight, scale = 100, renderedScale = 100;
        string lastTextureState;
        HmdMatrix34_t placement, startingPlacement, startingHand, anchor, gripFrame;
        HmdMatrix34_t? playerFacing;
        HmdMatrix34_t savedOrientation = Identity;
        VrKeyboard.Rotation activeRotation, lastConfiguredRotation;
        VrKeyboard.Rotation? pendingRotation;
        DateTime rotationUntil;
        uint grabHand = Invalid;
        uint dragCursor;
        GrabMode grabMode;
        bool leftGrip, rightGrip;
        int startScale;
        int pendingScale;
        DateTime scaleUntil;
        float savedX, savedY, savedZ;
        float scrollDepth, scrollWidth;

        internal VrKeyboardWindow(VrDashboard dashboard) { this.dashboard = dashboard; }
        internal bool Grabbed { get { return grabHand != Invalid; } }

        internal bool Prepare(string key)
        {
            if (handle != 0) return true;
            if (VrOverlay.CreateFrontFacingOverlay(key, "OSC Stats keyboard", ref handle) != EVROverlayError.None) { handle = 0; return false; }
            OpenVR.Overlay.SetOverlayFlag(handle, VROverlayFlags.VisibleInDashboard, true);
            OpenVR.Overlay.SetOverlayFlag(handle, VROverlayFlags.MakeOverlaysInteractiveIfVisible, true);
            OpenVR.Overlay.SetOverlayFlag(handle, VROverlayFlags.SortWithNonSceneOverlays, true);
            OpenVR.Overlay.SetOverlayFlag(handle, VROverlayFlags.MultiCursor, true);
            OpenVR.Overlay.SetOverlayFlag(handle, VROverlayFlags.EnableClickStabilization, true);
            OpenVR.Overlay.SetOverlayFlag(handle, VROverlayFlags.SendVRDiscreteScrollEvents, true);
            OpenVR.Overlay.SetOverlaySortOrder(handle, 100);
            OpenVR.Overlay.SetOverlayInputMethod(handle, VROverlayInputMethod.Mouse);
            return true;
        }

        internal void Draw(DashState state, ulong owner)
        {
            dashboardHandle = owner;
            if (handle == 0 || !dashboard.KeyboardFocused) { Hide(); return; }
            if (!Grabbed) SyncRotation(state.KeyboardRotation);
            int width = VrKeyboard.LogicalWidth(state.KeyboardLayout), height = VrKeyboard.LogicalHeight(state.KeyboardLayout);
            bool layoutChanged = layoutWidth != width || layoutHeight != height;
            if (layoutChanged)
            {
                layoutWidth = width; layoutHeight = height;
                HmdVector2_t bounds = new HmdVector2_t { v0 = layoutWidth, v1 = layoutHeight };
                OpenVR.Overlay.SetOverlayMouseScale(handle, ref bounds);
                var mask = FrontIntersectionMask(layoutWidth, layoutHeight);
                EVROverlayError error = OpenVR.Overlay.SetOverlayIntersectionMask(handle, ref mask, 1, IntersectionMaskSize);
                if (error != EVROverlayError.None) Engine.Log("Couldn't set the keyboard pointer mask: " + error);
            }
            if (!Grabbed)
            {
                if (state.KeyboardScale == pendingScale || DateTime.UtcNow >= scaleUntil) pendingScale = 0;
                scale = pendingScale == 0 ? state.KeyboardScale : pendingScale;
            }
            if (layoutChanged || renderedScale != scale) ApplyWidth();
            string textureState = dashboard.KeyboardTextureState(state);
            if (lastTextureState != textureState)
            {
                using (Bitmap image = dashboard.RenderKeyboardOverlay(state))
                    texture.Upload(handle, image);
                lastTextureState = dashboard.KeyboardTextureState(state);
            }
            if (visible) return;
            ReadPoses();
            if (!loadedPlacement)
            {
                savedX = state.KeyboardOffset[0];
                savedY = state.KeyboardOffset[1];
                savedZ = state.KeyboardOffset[2];
                pinned = dashboard.KeyboardPinned = state.KeyboardSavedPin;
                loadedPlacement = true;
            }
            if (!pinned || !placed)
            {
                if (!RefreshFollowAnchor()) { dashboard.Dirty = true; return; }
                placement = PlacementFromAnchor(anchor, savedOrientation, savedX, savedY, savedZ);
                placed = true;
            }
            FacePlayer(true);
            OpenVR.Overlay.SetOverlayTransformAbsolute(handle, Origin, ref placement);
            OpenVR.Overlay.ShowOverlay(handle);
            visible = true;
        }

        internal static VROverlayIntersectionMaskPrimitive_t FrontIntersectionMask(int width, int height)
        {
            return new VROverlayIntersectionMaskPrimitive_t
            {
                m_nPrimitiveType = EVROverlayIntersectionMaskPrimitiveType.OverlayIntersectionPrimitiveType_Rectangle,
                m_Primitive = new VROverlayIntersectionMaskPrimitive_Data_t
                {
                    m_Rectangle = new IntersectionMaskRectangle_t { m_flWidth = width, m_flHeight = height }
                }
            };
        }

        void ApplyWidth()
        {
            float width = layoutWidth / 990f * 0.91f * scale / 100f;
            OpenVR.Overlay.SetOverlayWidthInMeters(handle, width);
            renderedScale = scale;
        }

        internal void Poll(bool dashboardOpen, bool leftAction = false, bool rightAction = false)
        {
            if (!dashboardOpen || !dashboard.KeyboardFocused) { Hide(); return; }
            if (!visible || handle == 0) return;
            uint left = OpenVR.System.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.LeftHand);
            uint right = OpenVR.System.GetTrackedDeviceIndexForControllerRole(ETrackedControllerRole.RightHand);
            bool holdLeft = leftAction, holdRight = rightAction;
            ReadPoses();
            if (!Grabbed)
            {
                if (!pinned && RefreshFollowAnchor())
                    placement = PlacementFromAnchor(anchor, savedOrientation, savedX, savedY, savedZ);
                FacePlayer(true);
                OpenVR.Overlay.SetOverlayTransformAbsolute(handle, Origin, ref placement);
                if (holdLeft && !leftGrip) GripAt(left);
                if (!Grabbed && holdRight && !rightGrip) GripAt(right);
            }
            leftGrip = holdLeft; rightGrip = holdRight;

            var ev = new VREvent_t();
            while (OpenVR.Overlay.PollNextOverlayEvent(handle, ref ev, EventSize))
            {
                float x = ev.data.mouse.x, y = layoutHeight - ev.data.mouse.y;
                uint cursor = ev.data.mouse.cursorIndex;
                switch ((EVREventType)ev.eventType)
                {
                    case EVREventType.VREvent_MouseMove:
                        if (!Grabbed) dashboard.KeyboardMove(x, y, cursor);
                        break;
                    case EVREventType.VREvent_MouseButtonDown:
                        if (Grabbed || ev.data.mouse.button != (uint)EVRMouseButton.Left) break;
                        string target = dashboard.KeyboardHit(x, y);
                        if (target == "keyboard:move" || target == "keyboard:resize")
                        {
                            uint primary = OpenVR.Overlay.GetPrimaryDashboardDevice();
                            uint source = PoseValid(ev.trackedDeviceIndex) && ev.trackedDeviceIndex != Hmd ?
                                ev.trackedDeviceIndex : cursor == 0 ? primary : primary == left ? right : left;
                            dragCursor = cursor;
                            BeginGrab(source, target == "keyboard:resize" ? GrabMode.Resize : GrabMode.Move);
                        }
                        else dashboard.KeyboardDown(x, y, cursor);
                        break;
                    case EVREventType.VREvent_MouseButtonUp:
                        if (ev.data.mouse.button != (uint)EVRMouseButton.Left) break;
                        if (Grabbed && grabMode != GrabMode.Grip && cursor == dragCursor) EndGrab();
                        else if (!Grabbed && dashboard.KeyboardUp(x, y, cursor) == "keyboard:pin") TogglePin();
                        break;
                    case EVREventType.VREvent_ScrollDiscrete:
                        if (Grabbed)
                        {
                            scrollDepth += ev.data.scroll.ydelta * 0.035f;
                            scrollWidth += ev.data.scroll.xdelta * 5;
                        }
                        break;
                    case EVREventType.VREvent_FocusLeave: dashboard.KeyboardLeave(ev.data.overlay.cursorIndex); break;
                    case EVREventType.VREvent_OverlayClosed: dashboard.BlurText(); break;
                }
            }
            if (!dashboard.KeyboardFocused) { Hide(); return; }
            if (!Grabbed) return;
            if (!PoseValid(grabHand) || (grabMode == GrabMode.Grip && !(grabHand == left ? holdLeft : holdRight)))
                EndGrab();
            else UpdateGrab(poses[grabHand].mDeviceToAbsoluteTracking);
        }

        void GripAt(uint hand)
        {
            if (!PoseValid(hand)) return;
            HmdMatrix34_t pose = poses[hand].mDeviceToAbsoluteTracking;
            var ray = new VROverlayIntersectionParams_t { eOrigin = Origin,
                vSource = new HmdVector3_t { v0 = pose.m3, v1 = pose.m7, v2 = pose.m11 },
                vDirection = new HmdVector3_t { v0 = -pose.m2, v1 = -pose.m6, v2 = -pose.m10 } };
            var hit = new VROverlayIntersectionResults_t();
            bool intersects = OpenVR.Overlay.ComputeOverlayIntersection(handle, ref ray, ref hit);
            string hovered = hand == OpenVR.Overlay.GetPrimaryDashboardDevice() ? dashboard.KeyboardPointerHit : null;
            if (!intersects && hovered == null) return;
            BeginGrab(hand, GrabMode.Grip);
        }

        void BeginGrab(uint hand, GrabMode mode)
        {
            if (!PoseValid(hand)) return;
            grabHand = hand;
            grabMode = mode;
            dashboard.ClearKeyboardPointers();
            startingHand = poses[hand].mDeviceToAbsoluteTracking;
            startingPlacement = placement;
            startScale = scale;
            scrollDepth = scrollWidth = 0;
            gripFrame = LevelView(PoseValid(Hmd) ? poses[Hmd].mDeviceToAbsoluteTracking : anchor);
        }

        void UpdateGrab(HmdMatrix34_t hand)
        {
            if (grabMode == GrabMode.Grip)
            {
                placement = GripTransform(startingPlacement, gripFrame, startingHand, hand, startScale, out scale);
            }
            else
            {
                HmdVector3_t delta = TranslationFrom(startingHand, hand);
                scale = grabMode == GrabMode.Resize ? ResizeFrom(startScale, InverseRotate(startingPlacement, delta).v0) : startScale;
                placement = startingPlacement;
                if (grabMode == GrabMode.Move) Translate(ref placement, delta);
            }
            scale = VrKeyboard.Scale(scale + (int)Math.Round(scrollWidth));
            Translate(ref placement, Rotate(gripFrame, Vector(0, 0, -scrollDepth)));
            FacePlayer(grabMode != GrabMode.Grip);
            if (renderedScale != scale) ApplyWidth();
            OpenVR.Overlay.SetOverlayTransformAbsolute(handle, Origin, ref placement);
        }

        void EndGrab()
        {
            if (PoseValid(grabHand)) UpdateGrab(poses[grabHand].mDeviceToAbsoluteTracking);
            if (scale != startScale)
            {
                pendingScale = scale;
                scaleUntil = DateTime.UtcNow.AddSeconds(4);
                lock (dashboard.Actions) dashboard.Actions.Enqueue("dash:input:scaleset:" + scale);
            }
            if (RefreshFollowAnchor() || hasDashboardAnchor) SaveRelativePlacement();
            SaveRelativeRotation();
            grabHand = Invalid;
            dashboard.Dirty = true;
        }

        void TogglePin()
        {
            pinned = !pinned;
            dashboard.KeyboardPinned = pinned;
            if (RefreshFollowAnchor() || hasDashboardAnchor) SaveRelativePlacement();
            lock (dashboard.Actions) dashboard.Actions.Enqueue("dash:input:pin:" + (pinned ? "1" : "0"));
            dashboard.Dirty = true;
        }

        void SaveRelativePlacement()
        {
            HmdVector3_t offset = InverseRotate(anchor, TranslationFrom(anchor, placement));
            savedX = offset.v0;
            savedY = offset.v1;
            savedZ = offset.v2;
            lock (dashboard.Actions) dashboard.Actions.Enqueue(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "dash:input:offset:{0:R}:{1:R}:{2:R}", savedX, savedY, savedZ));
        }

        void SyncRotation(VrKeyboard.Rotation configured)
        {
            if (pendingRotation.HasValue && (!configured.Equals(lastConfiguredRotation) || DateTime.UtcNow >= rotationUntil))
                pendingRotation = null;
            lastConfiguredRotation = configured;
            SetRotation(dashboard.PreviewRotation(pendingRotation ?? configured));
        }

        void SetRotation(VrKeyboard.Rotation rotation)
        {
            rotation = VrKeyboard.FacingTilt(rotation);
            if (rotation.Equals(activeRotation)) return;
            activeRotation = rotation;
            savedOrientation = VrOverlay.Transform(new Config.Placement(0, 0, 0, rotation.Pitch, rotation.Yaw, rotation.Roll, 0));
            if (!visible) return;
            FacePlayer(true);
            OpenVR.Overlay.SetOverlayTransformAbsolute(handle, Origin, ref placement);
        }

        void SaveRelativeRotation()
        {
            if (grabMode != GrabMode.Grip) return;
            var rotation = VrKeyboard.FacingTilt(ReadRotation(RotatePlacement(placement, playerFacing ?? anchor, Identity)));
            if (rotation.Equals(ReadRotation(savedOrientation))) return;
            dashboard.ClearRotationPreview();
            SetRotation(rotation);
            pendingRotation = rotation;
            rotationUntil = DateTime.UtcNow.AddSeconds(4);
            lock (dashboard.Actions) dashboard.Actions.Enqueue("dash:input:rotation:pose:" + rotation);
        }

        void FacePlayer(bool useSavedRotation)
        {
            if (!playerFacing.HasValue)
            {
                HmdMatrix34_t spawnFrame;
                playerFacing = PoseValid(Hmd) && TryPlayerFacing(placement, poses[Hmd].mDeviceToAbsoluteTracking, out spawnFrame)
                    ? spawnFrame : anchor;
            }
            HmdMatrix34_t frame = playerFacing.Value;
            HmdMatrix34_t rotation = savedOrientation;
            if (!useSavedRotation)
            {
                VrKeyboard.Rotation tilt = VrKeyboard.FacingTilt(ReadRotation(RotatePlacement(placement, frame, Identity)));
                rotation = VrOverlay.Transform(new Config.Placement(0, 0, 0, tilt.Pitch, tilt.Yaw, tilt.Roll, 0));
            }
            var facing = RotatePlacement(rotation, Identity, frame);
            facing.m3 = placement.m3; facing.m7 = placement.m7; facing.m11 = placement.m11;
            placement = facing;
        }

        static bool TryPlayerFacing(HmdMatrix34_t panel, HmdMatrix34_t head, out HmdMatrix34_t frame)
        {
            frame = panel;
            HmdVector3_t front = TranslationFrom(panel, head);
            float distance = Length(front.v0, front.v1, front.v2);
            if (distance < 0.02f || float.IsNaN(distance) || float.IsInfinity(distance)) return false;
            front = Vector(front.v0 / distance, front.v1 / distance, front.v2 / distance);

            float horizontal = Length(front.v0, 0, front.v2);
            HmdVector3_t right;
            if (horizontal < 0.001f)
            {
                HmdMatrix34_t level = LevelView(head);
                float projection = level.m0 * front.v0 + level.m8 * front.v2;
                right = Vector(level.m0 - projection * front.v0, -projection * front.v1, level.m8 - projection * front.v2);
                float size = Length(right.v0, right.v1, right.v2);
                right = Vector(right.v0 / size, right.v1 / size, right.v2 / size);
            }
            else right = Vector(front.v2 / horizontal, 0, -front.v0 / horizontal);
            HmdVector3_t up = Vector(front.v1 * right.v2 - front.v2 * right.v1,
                front.v2 * right.v0 - front.v0 * right.v2, front.v0 * right.v1 - front.v1 * right.v0);
            frame.m0 = right.v0; frame.m4 = right.v1; frame.m8 = right.v2;
            frame.m1 = up.v0; frame.m5 = up.v1; frame.m9 = up.v2;
            frame.m2 = front.v0; frame.m6 = front.v1; frame.m10 = front.v2;
            return true;
        }

        // Extract pitch, yaw and roll in the same Ry * Rx * Rz order used by VrOverlay.Transform.
        static VrKeyboard.Rotation ReadRotation(HmdMatrix34_t pose)
        {
            const double degrees = 180.0 / Math.PI;
            double cosPitch = Math.Sqrt(pose.m4 * pose.m4 + pose.m5 * pose.m5);
            double pitch = Math.Atan2(-pose.m6, cosPitch);
            if (cosPitch < 0.0001) return new VrKeyboard.Rotation(pitch * degrees, Math.Atan2(-pose.m8, pose.m0) * degrees, 0);
            return new VrKeyboard.Rotation(pitch * degrees, Math.Atan2(pose.m2, pose.m10) * degrees, Math.Atan2(pose.m4, pose.m5) * degrees);
        }

        bool RefreshFollowAnchor()
        {
            HmdMatrix34_t current;
            if (TryDashboardAnchor(out current))
            {
                hasDashboardAnchor = true;
                anchor = current;
                return true;
            }
            // Keep the last dashboard position if SteamVR briefly drops its transform.
            // Before the first valid dashboard pose, use the current headset position and retry each poll.
            if (hasDashboardAnchor || !PoseValid(Hmd)) return false;
            anchor = poses[Hmd].mDeviceToAbsoluteTracking;
            Translate(ref anchor, Rotate(anchor, Vector(0, -0.40f, -1.12f)));
            return true;
        }

        bool TryDashboardAnchor(out HmdMatrix34_t pose)
        {
            pose = new HmdMatrix34_t();
            // Overlay coordinates are separate from the dashboard's pixel-based input coordinates.
            var bottomCentre = new HmdVector2_t { v0 = 0.5f, v1 = 0f };
            if (dashboardHandle == 0 || OpenVR.Overlay.GetTransformForOverlayCoordinates(dashboardHandle, Origin, bottomCentre, ref pose) != EVROverlayError.None)
                return false;
            return OffsetFromDashboard(ref pose);
        }

        static bool OffsetFromDashboard(ref HmdMatrix34_t pose)
        {
            if (!NormalizeAxes(ref pose) || float.IsNaN(pose.m3 + pose.m7 + pose.m11) || float.IsInfinity(pose.m3 + pose.m7 + pose.m11))
                return false;
            // OpenVR's coordinate transform faces along -Z and the keyboard overlay faces along +Z.
            pose.m0 = -pose.m0; pose.m4 = -pose.m4; pose.m8 = -pose.m8;
            pose.m2 = -pose.m2; pose.m6 = -pose.m6; pose.m10 = -pose.m10;
            Translate(ref pose, Rotate(pose, Vector(0, -0.18f, 0.20f)));
            return true;
        }

        static HmdMatrix34_t PlacementFromAnchor(HmdMatrix34_t frame, HmdMatrix34_t orientation, float x, float y, float z)
        {
            HmdMatrix34_t panel = RotatePlacement(orientation, Identity, frame);
            panel.m3 = frame.m3; panel.m7 = frame.m7; panel.m11 = frame.m11;
            Translate(ref panel, Rotate(frame, Vector(x, y, z)));
            return panel;
        }

        static bool NormalizeAxes(ref HmdMatrix34_t m)
        {
            float right = Length(m.m0, m.m4, m.m8), up = Length(m.m1, m.m5, m.m9), back = Length(m.m2, m.m6, m.m10);
            if (right < 0.001f || up < 0.001f || back < 0.001f || float.IsNaN(right + up + back) || float.IsInfinity(right + up + back)) return false;
            m.m0 /= right; m.m4 /= right; m.m8 /= right;
            m.m1 /= up; m.m5 /= up; m.m9 /= up;
            m.m2 /= back; m.m6 /= back; m.m10 /= back;
            return true;
        }

        static float Length(float x, float y, float z) { return (float)Math.Sqrt(x * x + y * y + z * z); }
        static int ResizeFrom(int initial, float sideways) { return VrKeyboard.Scale(initial + (int)Math.Round(sideways * 140)); }
        bool PoseValid(uint device) { return device < poses.Length && poses[device].bPoseIsValid; }
        void ReadPoses() { OpenVR.System.GetDeviceToAbsoluteTrackingPose(Origin, 0, poses); }


        // Freeze the viewer's horizontal axes at grip-down so turning the keyboard cannot swap depth and scale.
        static HmdMatrix34_t LevelView(HmdMatrix34_t head)
        {
            float x = head.m2, z = head.m10;
            float length = (float)Math.Sqrt(x * x + z * z);
            if (length < 0.001f)
            {
                x = -head.m8; z = head.m0;
                length = (float)Math.Sqrt(x * x + z * z);
            }
            if (length < 0.001f) return Identity;
            x /= length; z /= length;
            return new HmdMatrix34_t { m0 = z, m2 = x, m5 = 1, m8 = -x, m10 = z };
        }

        static HmdMatrix34_t GripTransform(HmdMatrix34_t panel, HmdMatrix34_t frame, HmdMatrix34_t firstHand,
            HmdMatrix34_t hand, int initialScale, out int nextScale)
        {
            HmdVector3_t change = InverseRotate(frame, TranslationFrom(firstHand, hand));
            nextScale = ResizeFrom(initialScale, change.v0);
            // Rotate around the panel centre. The rotation itself must not contribute to its translation.
            panel = RotatePlacement(panel, firstHand, hand);
            Translate(ref panel, Rotate(frame, Vector(0, change.v1, change.v2)));
            return panel;
        }

        static HmdMatrix34_t RotatePlacement(HmdMatrix34_t panel, HmdMatrix34_t first, HmdMatrix34_t next)
        {
            HmdVector3_t right = Rotate(next, InverseRotate(first, Vector(panel.m0, panel.m4, panel.m8)));
            HmdVector3_t up = Rotate(next, InverseRotate(first, Vector(panel.m1, panel.m5, panel.m9)));
            HmdVector3_t back = Rotate(next, InverseRotate(first, Vector(panel.m2, panel.m6, panel.m10)));
            panel.m0 = right.v0; panel.m4 = right.v1; panel.m8 = right.v2;
            panel.m1 = up.v0; panel.m5 = up.v1; panel.m9 = up.v2;
            panel.m2 = back.v0; panel.m6 = back.v1; panel.m10 = back.v2;
            return panel;
        }

        static HmdVector3_t Rotate(HmdMatrix34_t m, HmdVector3_t v)
        {
            return Vector(m.m0 * v.v0 + m.m1 * v.v1 + m.m2 * v.v2, m.m4 * v.v0 + m.m5 * v.v1 + m.m6 * v.v2, m.m8 * v.v0 + m.m9 * v.v1 + m.m10 * v.v2);
        }

        static HmdVector3_t InverseRotate(HmdMatrix34_t m, HmdVector3_t v)
        {
            return Vector(m.m0 * v.v0 + m.m4 * v.v1 + m.m8 * v.v2, m.m1 * v.v0 + m.m5 * v.v1 + m.m9 * v.v2, m.m2 * v.v0 + m.m6 * v.v1 + m.m10 * v.v2);
        }

        static HmdVector3_t TranslationFrom(HmdMatrix34_t from, HmdMatrix34_t to)
        {
            return Vector(to.m3 - from.m3, to.m7 - from.m7, to.m11 - from.m11);
        }

        static HmdVector3_t Vector(float x, float y, float z) { return new HmdVector3_t { v0 = x, v1 = y, v2 = z }; }

        static void Translate(ref HmdMatrix34_t m, HmdVector3_t v)
        {
            m.m3 += v.v0; m.m7 += v.v1; m.m11 += v.v2;
        }

        void Hide()
        {
            lastTextureState = null;
            if (!visible) return;
            if (Grabbed) EndGrab();
            OpenVR.Overlay.HideOverlay(handle);
            dashboard.ClearKeyboardPointers();
            visible = leftGrip = rightGrip = hasDashboardAnchor = false;
            playerFacing = null;
        }

        public void Dispose()
        {
            Hide();
            if (handle != 0) { OpenVR.Overlay.DestroyOverlay(handle); handle = 0; }
            layoutWidth = layoutHeight = 0;
            texture.Dispose();
        }
    }
}
