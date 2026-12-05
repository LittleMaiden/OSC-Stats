// Windows clipboard from any thread: the clipboard needs an STA thread, and the VR loop doesn't run on one. (C# 5)
using System;
using System.Threading;
using System.Windows.Forms;

namespace OscStats
{
    static class WindowsClipboard
    {
        internal static string GetText()
        {
            string result = null;
            Run(delegate { if (Clipboard.ContainsText()) result = Clipboard.GetText(); });
            return result;
        }

        internal static bool SetText(string text)
        {
            bool done = false;
            if (string.IsNullOrEmpty(text)) return false;
            Run(delegate { Clipboard.SetDataObject(text, true, 5, 40); done = true; });
            return done;
        }

        static void Run(ThreadStart work)
        {
            ThreadStart safe = delegate
            {
                try { work(); }
                catch (Exception e) { Engine.Log("Clipboard unavailable: " + e.Message); }
            };
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) { safe(); return; }
            var thread = new Thread(safe) { IsBackground = true, Name = "OSC Stats clipboard" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join(1500);
        }
    }
}
