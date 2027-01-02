using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>
    /// A zip that somebody can send when Porkshop crashed or did something strange, or when they have something to say about it: their own words, the logs, what Windows saved of the crash, and the settings of the open scene.
    /// Never a key, a model, a photo, a film or the notes of the project. The name of the user's folder is taken out of every text.
    /// </summary>
    public sealed partial class App
    {
        string CrashFolder => Path.Combine(Path.GetTempPath(), Application.companyName, Application.productName, "Crashes");

        /// <summary>The newest crash that wasn't reported yet, or null.</summary>
        string Crash() => Directory.Exists(CrashFolder) ? Directory.GetDirectories(CrashFolder).OrderByDescending(Directory.GetCreationTimeUtc).FirstOrDefault() : null;

        void LookForCrash()
        {
            if (Crash() is not { } last || Path.GetFileName(last) == state.crash) return;
            state.crash = Path.GetFileName(last);
            status = "Porkshop crashed last time. Export crash report in the Help menu makes a zip that you can send";
        }

        static string Private(string text)
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (string way in new[] { home, home.Replace('\\', '/'), home.Replace("\\", "\\\\") }) text = Replace(text, way, "(user)");
            return Replace(text, Environment.MachineName, "(pc)");
            static string Replace(string all, string what, string with) => what == "" ? all : all.Replace(what, with, StringComparison.OrdinalIgnoreCase);
        }

        /// <returns>False if the user changed their mind.</returns>
        /// <param name="words">What the user wants to say.</param>
        public bool ExportReport(string to = null, string words = "")
        {
            to ??= SaveDialog.Ask("Save a report", Environment.GetFolderPath(Environment.SpecialFolder.Desktop), $"Porkshop report {DateTime.Now:yyyy-MM-dd HHmm}.zip", "zip");
            if (to == null) return false;
            if (!to.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) to += ".zip";
            if (File.Exists(to)) File.Delete(to); // the window asked about that
            using (var zip = ZipFile.Open(to, ZipArchiveMode.Create))
            {
                void Text(string name, string text) { using var into = new StreamWriter(zip.CreateEntry(name).Open()); into.Write(Private(text)); }
                // A log can get very long when the same thing goes wrong in each frame, and then its start and its end say enough
                void Log(string name, string file)
                {
                    if (!File.Exists(file)) return;
                    const int Most = 1000000;
                    string all = Simulation.ReadShared(file);
                    Text(name, all.Length <= 2 * Most ? all : all[..Most] + "\n\n... a part was left out here ...\n\n" + all[^Most..]);
                }
                if (words.Trim() != "") Text("in their own words.txt", words);
                Text("about.txt", $"Porkshop {Application.version}, {(Installed ? "installed" : "built from the code")}\n{DateTime.Now:yyyy-MM-dd HH:mm}\n{SystemInfo.operatingSystem}\n{SystemInfo.processorType}, {SystemInfo.systemMemorySize} MB\n"
                    + $"{SystemInfo.graphicsDeviceName}, {SystemInfo.graphicsMemorySize} MB, {SystemInfo.graphicsDeviceVersion}\nOpen tab {state.tab}, frame {state.frame} of {Frames}, film {(film != null ? "being rendered" : "not being rendered")}\nLast message: {status}\nLast thing that went wrong: {wrong}\n");
                Log("log.txt", Application.consoleLogPath);
                Log("log of the time before.txt", Path.Combine(Path.GetDirectoryName(Application.consoleLogPath) ?? "", "Player-prev.log"));
                if (Crash() is { } last)
                    foreach (string file in Directory.GetFiles(last))
                        if (file.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase)) zip.CreateEntryFromFile(file, "crash/" + Path.GetFileName(file));
                        else Log("crash/" + Path.GetFileName(file), file);
                if (project != null)
                {
                    var mine = JsonUtility.FromJson<Project>(JsonUtility.ToJson(project));
                    mine.notes = "";
                    Text("project.json", JsonUtility.ToJson(mine, true));
                }
                if (state.run != "") Log("simulation.txt", Path.Combine(OpenFolder, "run.txt"));
            }
            status = $"Saved {to}. You can send that file";
            return true;
        }
    }
}
