using System;
using System.Runtime.InteropServices;

namespace NJFLab.Viewer
{
    /// <summary>The window of Windows that asks where a file should go.</summary>
    public static class SaveDialog
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Asked
        {
            public int size; public IntPtr owner, instance; public string filter; public IntPtr custom; public int customLength, filterIndex;
            public IntPtr file; public int fileLength; public IntPtr title; public int titleLength; public string folder, caption; public int flags;
            public short offset, extensionAt; public string extension; public IntPtr data, hook, template, reserved; public int reserved2, flags2;
        }
        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)] static extern bool GetSaveFileNameW(ref Asked asked);
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();

        /// <summary>Gives the whole path, or null if it was cancelled.</summary>
        public static string Ask(string caption, string folder, string name, string extension)
        {
            const int Length = 1024, Overwrite = 2, KeepFolder = 8, PathExists = 0x800, Modern = 0x80000;
            IntPtr file = Marshal.AllocHGlobal(Length * 2);
            try
            {
                var letters = new char[Length];
                name.CopyTo(0, letters, 0, Math.Min(name.Length, Length - 1));
                Marshal.Copy(letters, 0, file, Length);
                var asked = new Asked
                {
                    size = Marshal.SizeOf<Asked>(), owner = GetActiveWindow(), filter = $"*.{extension}\0*.{extension}\0\0", filterIndex = 1, file = file, fileLength = Length,
                    folder = folder, caption = caption, extension = extension, flags = Overwrite | KeepFolder | PathExists | Modern,
                };
                return GetSaveFileNameW(ref asked) ? Marshal.PtrToStringUni(file) : null;
            }
            finally { Marshal.FreeHGlobal(file); }
        }
    }
}
