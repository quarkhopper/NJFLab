using System;
using System.Runtime.InteropServices;
using System.Text;

namespace NJFLab.Viewer
{
    /// <summary>Keeps a key in the password storage of Windows (Credential Manager), so it's never in a project, a log or a file of the app.</summary>
    public static class Secret
    {
        const int Generic = 1, ThisPc = 2;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Credential
        {
            public int Flags, Type;
            public string Target, Comment;
            public long Written;
            public int Size;
            public IntPtr Data;
            public int Persist, Attributes;
            public IntPtr AttributeList;
            public string Alias, User;
        }
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CredWriteW", SetLastError = true)] static extern bool CredWrite(ref Credential what, int flags);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CredReadW", SetLastError = true)] static extern bool CredRead(string target, int type, int flags, out IntPtr found);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CredDeleteW", SetLastError = true)] static extern bool CredDelete(string target, int type, int flags);
        [DllImport("advapi32.dll")] static extern void CredFree(IntPtr what);

        /// <param name="value">Empty throws the key away.</param>
        public static void Save(string name, string value)
        {
            if (string.IsNullOrEmpty(value)) { CredDelete(name, Generic, 0); return; }
            byte[] data = Encoding.Unicode.GetBytes(value);
            IntPtr at = Marshal.AllocHGlobal(data.Length);
            try
            {
                Marshal.Copy(data, 0, at, data.Length);
                var made = new Credential { Type = Generic, Target = name, Size = data.Length, Data = at, Persist = ThisPc, User = "Porkshop" };
                if (!CredWrite(ref made, 0)) throw new InvalidOperationException($"Windows couldn't save the key (error {Marshal.GetLastWin32Error()})");
            }
            finally { Marshal.FreeHGlobal(at); }
        }

        /// <summary>Empty if there is none.</summary>
        public static string Load(string name)
        {
            if (!CredRead(name, Generic, 0, out var found)) return "";
            try
            {
                var c = Marshal.PtrToStructure<Credential>(found);
                return c.Size > 0 ? Marshal.PtrToStringUni(c.Data, c.Size / 2) : "";
            }
            finally { CredFree(found); }
        }
    }
}
