// Global keyboard shortcuts (work while VRChat or any other app has focus) and the box used to set them. (C# 5)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace OscStats
{
    public static class Hotkeys
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        public const int WM_HOTKEY = 0x0312;
        const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;

        static readonly List<int> registered = new List<int>();

        // "Ctrl+Shift+F5" -> modifiers + key
        public static bool Parse(string s, out uint mods, out Keys key)
        {
            mods = 0; key = Keys.None;
            if (string.IsNullOrEmpty(s)) return false;
            foreach (string raw in s.Split('+'))
            {
                string p = raw.Trim();
                if (p.Length == 0) continue;
                switch (p.ToLowerInvariant())
                {
                    case "ctrl": case "control": mods |= MOD_CONTROL; break;
                    case "alt": mods |= MOD_ALT; break;
                    case "shift": mods |= MOD_SHIFT; break;
                    case "win": mods |= MOD_WIN; break;
                    default:
                        try { key = (Keys)Enum.Parse(typeof(Keys), p, true); } catch { return false; }
                        break;
                }
            }
            return key != Keys.None;
        }

        // Turns a key press into "Ctrl+Shift+F5"; null if it isn't a usable shortcut yet.
        public static string Format(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin || key == Keys.None) return null;
            bool ctrl = (keyData & Keys.Control) != 0, alt = (keyData & Keys.Alt) != 0, shift = (keyData & Keys.Shift) != 0;
            bool win = (Control.ModifierKeys & Keys.LWin) != 0;
            // plain letters / numbers would take over normal typing everywhere: need Ctrl, Alt or Win
            bool typing = (key >= Keys.A && key <= Keys.Z) || (key >= Keys.D0 && key <= Keys.D9) || key == Keys.Space ||
                          key == Keys.Return || key == Keys.Escape || key == Keys.Tab;
            if (typing && !ctrl && !alt && !win) return null;
            string s = "";
            if (ctrl) s += "Ctrl+";
            if (alt) s += "Alt+";
            if (shift) s += "Shift+";
            if (win) s += "Win+";
            return s + key.ToString();
        }

        public static void UnregisterAll(IntPtr hwnd)
        {
            foreach (int id in registered) UnregisterHotKey(hwnd, id);
            registered.Clear();
        }

        // Registers one shortcut; false if it's invalid or another app already uses it.
        public static bool Register(IntPtr hwnd, int id, string combo)
        {
            uint mods; Keys key;
            if (!Parse(combo, out mods, out key)) return false;
            if (!RegisterHotKey(hwnd, id, mods | MOD_NOREPEAT, (uint)key)) return false;
            registered.Add(id);
            return true;
        }
    }

    // Click it, then press the shortcut. Backspace / Delete clears it.
    public class HotkeyBox : TextBox
    {
        public event EventHandler HotkeyChanged;
        string combo = "";

        public HotkeyBox(string value)
        {
            combo = value ?? "";
            ReadOnly = true; ShortcutsEnabled = false; Cursor = Cursors.Hand;
            BorderStyle = BorderStyle.FixedSingle; BackColor = Theme.Input; ForeColor = Theme.Text; Font = Theme.Body;
            TextAlign = HorizontalAlignment.Center;
            Width = Theme.S(170);
            ShowValue();
        }

        public string Combo
        {
            get { return combo; }
            set { combo = value ?? ""; ShowValue(); }
        }

        public void MarkFailed(bool failed) { ForeColor = failed ? Theme.Danger : Theme.Text; }

        void ShowValue() { Text = Focused ? "Press keys…" : (combo.Length == 0 ? "None" : combo); }

        protected override void OnEnter(EventArgs e) { base.OnEnter(e); ShowValue(); BackColor = Theme.AccentDim; }
        protected override void OnLeave(EventArgs e) { base.OnLeave(e); ShowValue(); BackColor = Theme.Input; }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.Back || key == Keys.Delete) { Set(""); return true; }
            if (key == Keys.Escape && (keyData & Keys.Modifiers) == 0) { Unfocus(); return true; }
            string s = Hotkeys.Format(keyData);
            if (s != null) { Set(s); Unfocus(); }
            return true; // swallow everything while setting a shortcut
        }

        void Unfocus() { Form f = FindForm(); if (f != null) f.ActiveControl = null; }

        void Set(string s)
        {
            combo = s; ShowValue();
            if (HotkeyChanged != null) HotkeyChanged(this, EventArgs.Empty);
        }
    }
}
