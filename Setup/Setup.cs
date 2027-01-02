using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

// Installs and uninstalls Porkshop, for the user who runs it and without administrator rights. Make.ps1 compiles it with the compiler
// that's a part of Windows, so this has to stay C# 5. With the program packed inside it's the installer, and without it the uninstaller.
// Without a window: /quiet, with /folder=C:\somewhere and /nodesktop.
[assembly: AssemblyTitle("Porkshop Setup")]
[assembly: AssemblyProduct("Porkshop")]
[assembly: AssemblyCompany("Laceranima")]
[assembly: AssemblyVersion(Setup.Version)]

static class Setup
{
    public const string Version = "0.1.4";
    const string Name = "Porkshop", Program = "NJFLab.exe", Remover = "Uninstall.exe", ListFile = "installed-files.txt";
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Porkshop";

    static string Desktop { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk"); } }
    static string StartMenu { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk"); } }
    static string Projects { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Name); } }

    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        bool quiet = args.Contains("/quiet"), desktop = !args.Contains("/nodesktop");
        string folder = args.Where(a => a.StartsWith("/folder=")).Select(a => a.Substring(8)).FirstOrDefault();
        var inside = Assembly.GetExecutingAssembly().GetManifestResourceStream("program.zip");
        try
        {
            if (inside == null) return Uninstall(folder, quiet);
            if (!quiet) { Application.Run(new Window(inside)); return 0; }
            Install(inside, folder ?? Standard(), desktop, null);
            return 0;
        }
        catch (Exception e)
        {
            if (quiet) Console.Error.WriteLine(e.Message); else MessageBox.Show(e.Message, Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    /// <summary>Where it was installed before, or the usual place for programs of one user.</summary>
    static string Standard()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(Key))
        {
            var was = key == null ? null : key.GetValue("InstallLocation") as string;
            if (!string.IsNullOrEmpty(was)) return was;
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name);
    }

    static void Install(Stream inside, string folder, bool desktop, Action<int> progress)
    {
        folder = Path.GetFullPath(folder);
        string list = Path.Combine(folder, ListFile);
        if (File.Exists(list)) { MustBeClosed(folder); RemoveFiles(folder); }
        else if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any()) throw new InvalidOperationException("There's already something else in\n" + folder + "\nChoose an empty folder.");
        Directory.CreateDirectory(folder);
        long size = 0;
        using (var zip = new ZipArchive(inside, ZipArchiveMode.Read, true))
        {
            // First the list, so a half finished install can be removed too
            var files = zip.Entries.Where(e => e.Name != "").ToList();
            File.WriteAllLines(list, files.Select(e => e.FullName.Replace('/', '\\')));
            long all = Math.Max(1, files.Sum(e => e.Length));
            foreach (var file in files)
            {
                string to = Path.Combine(folder, file.FullName.Replace('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                file.ExtractToFile(to, true);
                size += file.Length;
                if (progress != null) progress((int)(100 * size / all));
            }
        }
        string program = Path.Combine(folder, Program), remover = Path.Combine(folder, Remover);
        Shortcut(StartMenu, program);
        if (desktop) Shortcut(Desktop, program);
        using (var key = Registry.CurrentUser.CreateSubKey(Key))
        {
            key.SetValue("DisplayName", Name + " (alpha)");
            key.SetValue("DisplayVersion", Version);
            key.SetValue("Publisher", "Laceranima");
            key.SetValue("DisplayIcon", program);
            key.SetValue("InstallLocation", folder);
            key.SetValue("UninstallString", "\"" + remover + "\"");
            key.SetValue("QuietUninstallString", "\"" + remover + "\" /quiet");
            key.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
    }

    static int Uninstall(string folder, bool quiet)
    {
        if (folder == null)
        {
            // A program can't delete itself, so a copy in the folder for temporary files does it
            string here = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            if (!File.Exists(Path.Combine(here, ListFile))) throw new InvalidOperationException("Porkshop isn't installed here.");
            if (!quiet && MessageBox.Show("Remove Porkshop from this PC?\n\nYour projects and films stay in\n" + Projects, Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return 0;
            MustBeClosed(here);
            string temp = Path.Combine(Path.GetTempPath(), "Porkshop-uninstall-" + Guid.NewGuid().ToString("N") + ".exe");
            File.Copy(Application.ExecutablePath, temp);
            Process.Start(new ProcessStartInfo(temp, "\"/folder=" + here + "\"" + (quiet ? " /quiet" : "")) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
            return 0;
        }
        Thread.Sleep(1000); // until the first one has closed
        MustBeClosed(folder);
        RemoveFiles(folder);
        // Only what belongs to this folder, because there may be another one
        bool mine = string.Equals(Standard(), folder, StringComparison.OrdinalIgnoreCase);
        if (mine)
        {
            foreach (string link in new[] { Desktop, StartMenu }) if (File.Exists(link)) File.Delete(link);
            Registry.CurrentUser.DeleteSubKeyTree(Key, false);
            ForgetKeys();
        }
        if (!quiet) MessageBox.Show("Porkshop is removed.", Name);
        return 0;
    }

    static void MustBeClosed(string folder)
    {
        foreach (string name in new[] { Program, @"Simulator\NJFLab.Runner.exe" })
        {
            string file = Path.Combine(folder, name);
            if (!File.Exists(file)) continue;
            try { using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
            catch (IOException) { throw new InvalidOperationException("Porkshop is still open or calculating something. Close it first, and try again."); }
        }
    }

    /// <summary>Only what the installer put there, so nothing of somebody else gets lost.</summary>
    static void RemoveFiles(string folder)
    {
        string list = Path.Combine(folder, ListFile);
        if (!File.Exists(list)) throw new InvalidOperationException("Porkshop isn't installed in\n" + folder);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        foreach (string line in File.ReadAllLines(list))
        {
            string file = Path.GetFullPath(Path.Combine(root, line));
            if (!file.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            if (File.Exists(file)) File.Delete(file);
            for (string up = Path.GetDirectoryName(file); up.Length >= root.Length; up = Path.GetDirectoryName(up)) folders.Add(up);
        }
        File.Delete(list);
        foreach (string each in folders.OrderByDescending(f => f.Length).Concat(new[] { root }))
            if (Directory.Exists(each) && !Directory.EnumerateFileSystemEntries(each).Any()) Directory.Delete(each);
    }

    static void Shortcut(string link, string program)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(type);
        object made = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { link });
        Action<string, string> set = (what, value) => made.GetType().InvokeMember(what, BindingFlags.SetProperty, null, made, new object[] { value });
        set("TargetPath", program);
        set("WorkingDirectory", Path.GetDirectoryName(program));
        set("Description", "Calculates how things blow up, and films it");
        made.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, made, null);
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CredEnumerateW")] static extern bool CredEnumerate(string filter, int flags, out int count, out IntPtr list);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "CredDeleteW")] static extern bool CredDelete(string target, int type, int flags);
    [DllImport("advapi32.dll")] static extern void CredFree(IntPtr list);

    /// <summary>The keys for the agent, that the app gave to Windows (Secret.cs).</summary>
    static void ForgetKeys()
    {
        int count;
        IntPtr list;
        if (!CredEnumerate("Porkshop agent*", 0, out count, out list)) return;
        try
        {
            for (int n = 0; n < count; n++)
                CredDelete(Marshal.PtrToStringUni(Marshal.ReadIntPtr(Marshal.ReadIntPtr(list, n * IntPtr.Size), 8)), 1, 0);
        }
        finally { CredFree(list); }
    }

    sealed class Window : Form
    {
        public Window(Stream inside)
        {
            SuspendLayout();
            Text = "Porkshop Setup";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("Segoe UI", 9);
            ClientSize = new Size(470, 268);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(27, 29, 34);
            ForeColor = Color.FromArgb(214, 217, 222);
            var title = new Label { Text = "Porkshop " + Version + " (alpha)", Font = new Font("Segoe UI", 15, FontStyle.Bold), Bounds = new Rectangle(20, 16, 430, 32) };
            var about = new Label { Text = "Calculates how things blow up, and films it. It needs a graphics card with DirectX 11. Your projects and films go in Documents\\Porkshop.", Bounds = new Rectangle(20, 54, 430, 40) };
            var where = new Label { Text = "Install in", Bounds = new Rectangle(20, 104, 430, 18) };
            var folder = new TextBox { Text = Standard(), Bounds = new Rectangle(20, 124, 340, 24), BackColor = Color.FromArgb(39, 42, 49), ForeColor = ForeColor, BorderStyle = BorderStyle.FixedSingle };
            var browse = Push("Browse...", new Rectangle(368, 123, 82, 25), false);
            var desktop = new CheckBox { Text = "Put a shortcut on the desktop", Checked = true, Bounds = new Rectangle(20, 158, 430, 22) };
            var bar = new ProgressBar { Bounds = new Rectangle(20, 190, 430, 10), Visible = false };
            var go = Push("Install", new Rectangle(350, 220, 100, 30), true);
            bool done = false;
            browse.Click += (s, e) =>
            {
                using (var ask = new FolderBrowserDialog { Description = "Porkshop gets a folder of its own in the one you choose" })
                    if (ask.ShowDialog(this) == DialogResult.OK) folder.Text = Path.Combine(ask.SelectedPath, Name);
            };
            go.Click += (s, e) =>
            {
                if (done)
                {
                    Process.Start(new ProcessStartInfo(Path.Combine(folder.Text, Program)) { WorkingDirectory = folder.Text });
                    Close();
                    return;
                }
                go.Enabled = folder.Enabled = browse.Enabled = desktop.Enabled = ControlBox = false;
                bar.Visible = true;
                string to = folder.Text;
                bool link = desktop.Checked;
                new Thread(() =>
                {
                    string wrong = null;
                    try { inside.Position = 0; Install(inside, to, link, p => BeginInvoke((Action)(() => bar.Value = p))); }
                    catch (Exception x) { wrong = x.Message; }
                    BeginInvoke((Action)(() =>
                    {
                        ControlBox = go.Enabled = true;
                        done = wrong == null;
                        if (done) { about.Text = "Porkshop is installed. You also find it in the Start menu."; go.Text = "Open Porkshop"; return; }
                        folder.Enabled = browse.Enabled = desktop.Enabled = true;
                        bar.Visible = false;
                        MessageBox.Show(this, wrong, Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }));
                }) { IsBackground = true }.Start();
            };
            Controls.AddRange(new Control[] { title, about, where, folder, browse, desktop, bar, go });
            AcceptButton = go;
            // Last, so everything above grows along on a screen with larger letters
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(true);
            Shown += (s, e) => { go.Select(); folder.Select(0, 0); };
        }

        static Button Push(string text, Rectangle at, bool main)
        {
            var made = new Button { Text = text, Bounds = at, FlatStyle = FlatStyle.Flat, BackColor = main ? Color.FromArgb(255, 140, 50) : Color.FromArgb(39, 42, 49) };
            if (main) made.ForeColor = Color.FromArgb(26, 15, 5);
            made.FlatAppearance.BorderSize = 0;
            return made;
        }
    }
}
