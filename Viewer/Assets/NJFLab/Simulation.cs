using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace NJFLab.Viewer
{
    [Serializable] public sealed class DialInfo { public string name, unit, what; public double value; }
    [Serializable] public sealed class SceneInfo { public string name, what; public DialInfo[] dials; }
    [Serializable] public sealed class SceneList { public SceneInfo[] scenes = Array.Empty<SceneInfo>(); }
    /// <summary>A dial that somebody turned.</summary>
    [Serializable] public sealed class Turned { public string scene, name; public double value; }

    /// <summary>
    /// Starts the simulator. It's a program of its own, so it can be changed while the app is open: each run gets a copy
    /// of it, and the next run has the newest one.
    /// </summary>
    public sealed class Simulation
    {
        const string Program = "NJFLab.Runner";
        readonly string built, runs;
        readonly bool installed;
        Process process;

        /// <summary>Where its frames go. Empty if nothing was started yet.</summary>
        public string Folder { get; private set; } = "";
        public int Expected { get; private set; }
        public int Id => Running ? process.Id : 0;
        public bool Running => process != null && !process.HasExited;
        /// <summary>What it says about its results, or what went wrong.</summary>
        public string Says => Folder != "" && File.Exists(Path.Combine(Folder, "run.txt")) ? ReadShared(Path.Combine(Folder, "run.txt")) : "";

        /// <param name="installed">It never changes then, so a run doesn't need a copy.</param>
        public Simulation(string built, string runs, bool installed) => (this.built, this.runs, this.installed) = (built, runs, installed);

        string Copies => Path.Combine(runs, ".simulator");

        /// <summary>Reads a file that the simulator may still be writing.</summary>
        public static string ReadShared(string file)
        {
            using var from = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            return from.ReadToEnd();
        }

        static Process Launch(string folder, string arguments, bool listen) => Process.Start(new ProcessStartInfo(Path.Combine(folder, Program + ".exe"), arguments)
        {
            // A run goes through Windows, or it inherits the port of the app, and then the app can't be started again until it's done
            UseShellExecute = !listen, WindowStyle = ProcessWindowStyle.Hidden, CreateNoWindow = true, RedirectStandardOutput = listen, WorkingDirectory = folder,
        });

        /// <summary>Takes a copy, so building a new simulator never has to wait for a run.</summary>
        string Copy()
        {
            if (!File.Exists(Path.Combine(built, Program + ".exe"))) throw new InvalidOperationException(installed ? "The simulator is missing. Install Porkshop again" : "The simulator isn't built yet: dotnet build NJFLab.slnx -c Release");
            if (installed) return built;
            Directory.CreateDirectory(Copies);
            foreach (string old in Directory.GetDirectories(Copies))
                try { Directory.Delete(old, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // still running
            string to = Path.Combine(Copies, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(built)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
            return to;
        }

        /// <summary>Asks the simulator which scenes and dials it has.</summary>
        public Task<SceneList> Describe()
        {
            string copy = Copy();
            return Task.Run(() =>
            {
                using var asked = Launch(copy, "describe", true);
                string said = asked.StandardOutput.ReadToEnd();
                asked.WaitForExit();
                return JsonUtility.FromJson<SceneList>(said);
            });
        }

        /// <param name="home">The folder in Runs, if that isn't the name of the scene.</param>
        /// <param name="things">What was placed in the scene, as JSON.</param>
        public void Start(SceneInfo scene, IEnumerable<Turned> turned, string home = null, string things = null)
        {
            if (Running) throw new InvalidOperationException("An explosion is still being calculated. Stop it first");
            var mine = turned.Where(t => t.scene == scene.name && scene.dials.Any(d => d.name == t.name)).ToArray();
            double Of(string name) => mine.LastOrDefault(t => t.name == name)?.value ?? scene.dials.FirstOrDefault(d => d.name == name)?.value ?? 0;
            Folder = Path.Combine(runs, home ?? scene.name, "run-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-app");
            Expected = (int)Math.Round(Of("duration") * Of("framesPerSecond")) + 1;
            string dials = string.Concat(mine.Select(t => $" --{t.name} {t.value.ToString("R", CultureInfo.InvariantCulture)}"));
            if (things != null)
            {
                Directory.CreateDirectory(Folder);
                string file = Path.Combine(Folder, "things.json");
                File.WriteAllText(file, things);
                dials += $" --things \"{file}\"";
            }
            process = Launch(Copy(), $"run {scene.name}{dials} --out \"{Folder}\"", false);
        }

        /// <summary>After the app was started again: goes on watching what it had started before.</summary>
        public void Watch(string folder, int id, int expected)
        {
            (Folder, Expected) = (folder, expected);
            try
            {
                var found = Process.GetProcessById(id);
                if (found.ProcessName == Program) process = found;
            }
            catch (ArgumentException) { } // it's done
        }

        public void Stop() { if (Running) { process.Kill(); process.WaitForExit(2000); } }
    }
}
