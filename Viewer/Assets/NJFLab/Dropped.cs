using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace NJFLab.Viewer
{
    /// <summary>Files and folders that are dropped on the window. Unity doesn't pass those on, so this listens to what Windows tells the window.</summary>
    public static class Dropped
    {
        const int DropFiles = 0x233, Procedure = -4;
        delegate IntPtr Listener(IntPtr window, uint what, IntPtr a, IntPtr b);
        delegate bool Found(IntPtr window, IntPtr unused);

        [DllImport("shell32.dll")] static extern void DragAcceptFiles(IntPtr window, bool on);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFileW(IntPtr drop, uint which, StringBuilder name, uint length);
        [DllImport("shell32.dll")] static extern void DragFinish(IntPtr drop);
        [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtrW(IntPtr window, int which, IntPtr to);
        [DllImport("user32.dll")] static extern IntPtr CallWindowProcW(IntPtr before, IntPtr window, uint what, IntPtr a, IntPtr b);
        [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, Found found, IntPtr unused);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr window, StringBuilder name, int length);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

        static readonly List<string> waiting = new();
        static readonly Listener listener = Listen; // kept here, because Windows goes on calling it
        static IntPtr window, before;

        public static void Start()
        {
            if (window != IntPtr.Zero || UnityEngine.Application.isEditor) return;
            EnumThreadWindows(GetCurrentThreadId(), (each, _) =>
            {
                var name = new StringBuilder(64);
                GetClassNameW(each, name, name.Capacity);
                if (name.ToString() != "UnityWndClass") return true;
                window = each;
                return false;
            }, IntPtr.Zero);
            if (window == IntPtr.Zero) return;
            before = SetWindowLongPtrW(window, Procedure, Marshal.GetFunctionPointerForDelegate(listener));
            DragAcceptFiles(window, true);
        }

        public static void Stop()
        {
            if (window == IntPtr.Zero) return;
            SetWindowLongPtrW(window, Procedure, before);
            window = IntPtr.Zero;
        }

        /// <summary>What was dropped since the last time, or an empty list.</summary>
        public static string[] Take()
        {
            string[] all = waiting.ToArray();
            waiting.Clear();
            return all;
        }

        [AOT.MonoPInvokeCallback(typeof(Listener))]
        static IntPtr Listen(IntPtr at, uint what, IntPtr a, IntPtr b)
        {
            if (what != DropFiles) return CallWindowProcW(before, at, what, a, b);
            uint count = DragQueryFileW(a, uint.MaxValue, null, 0);
            for (uint n = 0; n < count; n++)
            {
                var name = new StringBuilder((int)DragQueryFileW(a, n, null, 0) + 1);
                DragQueryFileW(a, n, name, (uint)name.Capacity);
                waiting.Add(name.ToString());
            }
            DragFinish(a);
            return IntPtr.Zero;
        }
    }
}
