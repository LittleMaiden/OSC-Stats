// Debug logs next to log.txt, in logs\debug: playspace.txt (drag, floor, every write to SteamVR's playspace) and
// calibration.txt (floor / height / bed calibration and the tracking calibration). Each file keeps about 4 MB; the
// one before is kept as .old.txt. (C# 5)
using System;
using System.Globalization;
using System.IO;
using Valve.VR;

namespace OscStats
{
    internal static class DebugLog
    {
        internal const string Playspace = "playspace", Calibration = "calibration";
        const long MaxBytes = 4 * 1024 * 1024;
        static string dir;
        static readonly object gate = new object();

        internal static string Folder { get { return dir; } }

        internal static void Init(string logDir, string header)
        {
            try
            {
                dir = Path.Combine(logDir, "debug");
                Directory.CreateDirectory(dir);
                foreach (string category in new[] { Playspace, Calibration })
                    Write(category, "---- " + header + " ----");
            }
            catch { dir = null; }
        }

        internal static void Write(string category, string message)
        {
            if (dir == null) return;
            lock (gate)
            {
                try
                {
                    string file = Path.Combine(dir, category + ".txt");
                    FileInfo info = new FileInfo(file);
                    if (info.Exists && info.Length > MaxBytes)
                    {
                        string old = Path.Combine(dir, category + ".old.txt");
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(file, old);
                    }
                    File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + message + Environment.NewLine);
                }
                catch { }
            }
        }

        // Copies the main log's playspace / calibration lines here too
        internal static void FromMainLog(string line)
        {
            if (dir == null || line == null) return;
            string lower = line.ToLowerInvariant();
            if (lower.Contains("calibrat")) Write(Calibration, line);
            if (lower.Contains("playspace") || lower.Contains("fix floor") || lower.Contains("space drag") || lower.Contains("floor ") ||
                lower.Contains("height calibration") || lower.Contains("bed height") || lower.Contains("recenter") || lower.Contains("playspace center"))
                Write(Playspace, line);
        }

        internal static string Pose(HmdMatrix34_t m)
        {
            CultureInfo ci = CultureInfo.InvariantCulture;
            return string.Format(ci, "pos ({0:F4}, {1:F4}, {2:F4}) rot [{3:F3} {4:F3} {5:F3} | {6:F3} {7:F3} {8:F3} | {9:F3} {10:F3} {11:F3}]",
                m.m3, m.m7, m.m11, m.m0, m.m1, m.m2, m.m4, m.m5, m.m6, m.m8, m.m9, m.m10);
        }

        internal static string F(double v) { return v.ToString("0.0000", CultureInfo.InvariantCulture); }
    }
}
