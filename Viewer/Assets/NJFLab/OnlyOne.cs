using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>Only one Porkshop can be open, also if it's in two folders. Starting it again shows the window that's there.</summary>
    static class OnlyOne
    {
        static Mutex mine; // for as long as the app is open

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
        static void Check()
        {
            if (Application.isEditor) return;
            mine = new Mutex(false, "Porkshop is open");
            bool first;
            try { first = mine.WaitOne(0); }
            catch (AbandonedMutexException) { first = true; } // the last one crashed
            if (first) return;
            using var self = Process.GetCurrentProcess();
            var window = Process.GetProcessesByName(self.ProcessName).Where(p => p.Id != self.Id).Select(p => p.MainWindowHandle).FirstOrDefault(w => w != IntPtr.Zero);
            if (window != IntPtr.Zero)
            {
                if (IsIconic(window)) ShowWindow(window, 9); // it was minimized
                SetForegroundWindow(window);
            }
            self.Kill(); // before it opens or saves anything
        }
    }
}