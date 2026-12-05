using System;
using System.Collections.Generic;
using System.Drawing;

namespace OscStats
{
    // Coordinates use the width of a letter key as their unit.
    internal static class VrKeyboard
    {
        public static readonly int[] Layouts = { 100, 80, 65 };
        public static readonly string[] LayoutNames = { "100% Full size", "80% Tenkeyless", "65% Compact" };
        public const int DefaultScale = 100, MinScale = 60, MaxScale = 120;
        internal static readonly int[] RenderScales = { 50, 75, 100, 150, 200 };
        internal static string[] ResolutionLabels(int layout)
        {
            var native = new Size(LogicalWidth(layout), LogicalHeight(layout));
            return Array.ConvertAll(RenderScales, percent => MonitorRenderSettings.ScaleLabel(native, percent));
        }
        internal static readonly int[] AntialiasingLevels = { 0, 2, 4, 8 };
        internal static readonly string[] AntialiasingNames = { "Off", "2×", "4×", "8×" };
        internal static int RenderScale(int value) { return Array.IndexOf(RenderScales, value) < 0 ? 200 : value; }
        internal static int Antialiasing(int value) { return Array.IndexOf(AntialiasingLevels, value) < 0 ? 0 : value; }
        internal static int LogicalWidth(int layout) { return (int)Math.Ceiling(Width(layout) * 42 + 24); }
        internal static int LogicalHeight(int layout) { return Rows(layout) * 39 + 96; }
        internal static readonly string[] RotationAxes = { "Pitch", "Yaw", "Roll" };
        internal const int RotationLimit = 180;
        internal static int RotationRange(int axis) { return axis == 2 ? RotationLimit : 60; }

        internal static Rotation FacingTilt(Rotation rotation)
        {
            return new Rotation(Math.Max(-RotationRange(0), Math.Min(RotationRange(0), rotation.Pitch)),
                Math.Max(-RotationRange(1), Math.Min(RotationRange(1), rotation.Yaw)), rotation.Roll);
        }

        internal static int Angle(double value)
        {
            if (double.IsNaN(value)) return 0;
            return (int)Math.Round(Math.Max(-RotationLimit, Math.Min(RotationLimit, value)));
        }

        internal struct Rotation : IEquatable<Rotation>
        {
            internal readonly int Pitch, Yaw, Roll;
            internal Rotation(double pitch, double yaw, double roll)
            { Pitch = Angle(pitch); Yaw = Angle(yaw); Roll = Angle(roll); }
            internal int this[int index] { get { return index == 0 ? Pitch : index == 1 ? Yaw : Roll; } }
            public bool Equals(Rotation other) { return Pitch == other.Pitch && Yaw == other.Yaw && Roll == other.Roll; }
            public override bool Equals(object other) { return other is Rotation && Equals((Rotation)other); }
            public override int GetHashCode() { return (Pitch * 397 ^ Yaw) * 397 ^ Roll; }
            public override string ToString() { return Pitch + ":" + Yaw + ":" + Roll; }
        }

        public static int Layout(int value) { return Array.IndexOf(Layouts, value) >= 0 ? value : 100; }
        public static int Scale(int value) { return Math.Max(MinScale, Math.Min(MaxScale, value)); }
        public static float Width(int layout) { return layout == 100 ? 23f : layout == 80 ? 18.5f : 16.25f; }
        public static int Rows(int layout) { return layout == 65 ? 5 : 6; }

        internal sealed class Key
        {
            public readonly string Label, Shifted, Input;
            public readonly RectangleF Bounds;

            public Key(string label, string shifted, string input, float x, float y, float width, float height)
            {
                Label = label; Shifted = shifted; Input = input;
                Bounds = new RectangleF(x, y, width, height);
            }

            public string Display(bool shift, bool caps)
            {
                if (Shifted == null) return Label;
                return (char.IsLetter(Label[0]) ? shift ^ caps : shift) ? Shifted : Label;
            }
        }

        static readonly Dictionary<int, List<Key>> keys = new Dictionary<int, List<Key>>
        {
            { 100, Create(100) }, { 80, Create(80) }, { 65, Create(65) }
        };

        public static IEnumerable<Key> Keys(int layout) { return keys[Layout(layout)]; }

        static List<Key> Create(int layout)
        {
            List<Key> list = new List<Key>();
            int y = 0;
            if (layout != 65)
            {
                Add(list, "Esc", "esc", 0, y);
                for (int i = 1; i <= 12; i++) Add(list, "F" + i, null, i + 0.5f + (i - 1) / 4 * 0.5f, y);
                Add(list, "Prt", null, 15.5f, y);
                Add(list, "Scr", null, 16.5f, y);
                Add(list, "Pause", null, 17.5f, y++);
            }

            Letters(list, "`1234567890-=", "~!@#$%^&*()_+", 0, y);
            Add(list, "⌫", "backspace", 13, y++, 2);
            Add(list, "Tab", "tab", 0, y, 1.5f);
            Letters(list, "qwertyuiop[]\\", "QWERTYUIOP{}|", 1.5f, y++);
            Add(list, "Caps", "caps", 0, y, 1.75f);
            Letters(list, "asdfghjkl;'", "ASDFGHJKL:\"", 1.75f, y);
            Add(list, "Enter", "enter", 12.75f, y++, 2.25f);
            Add(list, "Shift", "shift", 0, y, 2.25f);
            Letters(list, "zxcvbnm,./", "ZXCVBNM<>?", 2.25f, y);
            Add(list, "Shift", "shift", 12.25f, y++, layout == 65 ? 1.75f : 2.75f);
            Add(list, "Ctrl", "ctrl", 0, y, 1.25f);
            Add(list, "Win", "win", 1.25f, y, 1.25f);
            Add(list, "Alt", null, 2.5f, y, 1.25f);
            Add(list, "Space", " ", 3.75f, y, 6);
            Add(list, "Alt", null, 9.75f, y, 1.25f);
            if (layout == 65)
            {
                Add(list, "Del", "delete", 15.25f, 0);
                Add(list, "Home", "home", 15.25f, 1);
                Add(list, "End", "end", 15.25f, 2);
                Add(list, "↑", "home", 14, 3);
                Add(list, "←", "left", 13, 4);
                Add(list, "↓", "end", 14, 4);
                Add(list, "→", "right", 15, 4);
                return list;
            }

            Add(list, "Win", "win", 11, y, 1.25f);
            Add(list, "Menu", null, 12.25f, y, 1.25f);
            Add(list, "Ctrl", "ctrl", 13.5f, y, 1.5f);
            Add(list, "Ins", null, 15.5f, 1);
            Add(list, "Home", "home", 16.5f, 1);
            Add(list, "PgUp", null, 17.5f, 1);
            Add(list, "Del", "delete", 15.5f, 2);
            Add(list, "End", "end", 16.5f, 2);
            Add(list, "PgDn", null, 17.5f, 2);
            Add(list, "↑", "home", 16.5f, 4);
            Add(list, "←", "left", 15.5f, 5);
            Add(list, "↓", "end", 16.5f, 5);
            Add(list, "→", "right", 17.5f, 5);
            if (layout == 100)
            {
                Add(list, "Num", null, 19, 1);
                Add(list, "/", "/", 20, 1);
                Add(list, "*", "*", 21, 1);
                Add(list, "−", "-", 22, 1);
                Add(list, "+", "+", 22, 2, 1, 2);
                Letters(list, "789", "789", 19, 2);
                Letters(list, "456", "456", 19, 3);
                Letters(list, "123", "123", 19, 4);
                Add(list, "Enter", "enter", 22, 4, 1, 2);
                Add(list, "0", "0", 19, 5, 2);
                Add(list, ".", ".", 21, 5);
            }
            return list;
        }

        static void Add(List<Key> keys, string label, string input, float x, float y, float width = 1, float height = 1)
        {
            keys.Add(new Key(label, null, input, x, y, width, height));
        }

        static void Letters(List<Key> keys, string normal, string shifted, float x, float y)
        {
            for (int i = 0; i < normal.Length; i++)
                keys.Add(new Key(normal[i].ToString(), shifted[i].ToString(), "character", x + i, y, 1, 1));
        }
    }
}
