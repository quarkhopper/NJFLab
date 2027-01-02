using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>The quick, coarse picture of the scene while somebody changes it.</summary>
    public sealed partial class App
    {
        string standing = "", previewShown = "", previewKey = "", previewNext = "";
        bool standsPreview, previewing;
        int mainFrame;
        float previewSince, previewLooked;
        double previewRate;
        public bool Previewing => previewing;

        /// <summary>Puts the frames of this tab in the player: the preview in the scene, and the real explosion everywhere else.</summary>
        void Stand()
        {
            if (stage == null || film != null) return;
            bool preview = state.tab == 0;
            string want = preview ? state.preview && project != null ? previewShown : "" : state.run != "" ? OpenFolder : "";
            if (want == standing && preview == standsPreview) return;
            if (!standsPreview && standing != "") mainFrame = state.frame;
            (standing, standsPreview) = (want, preview);
            reading.Clear();
            if (want == "") stage.player.Close(); else stage.player.Open(want);
            state.frame = Mathf.Clamp(preview ? FrameAt(project?.moment ?? 0) : mainFrame, 0, Mathf.Max(Frames - 1, 0));
            if (preview) state.playing = false;
            clock = Time;
            (lookChanged, viewChanged) = (true, true);
            Forget();
            if (want == "") screen?.Show(null);
        }
        int FrameAt(double time)
        {
            int n = Frames - 1;
            while (n > 0 && stage.player.Times[n] > time + 1e-6) n--;
            return n;
        }

        /// <summary>
        /// Calculates the scene in large cells, half a second after something in it changed. The picture that was there stays until the
        /// new one has got to the moment that's shown.
        /// </summary>
        void Preview()
        {
            float now = UnityEngine.Time.unscaledTime;
            if (now - previewLooked < 0.2f || project == null) return;
            previewLooked = now;
            if (previewing)
            {
                string folder = previewer.Folder;
                int got = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.njf").Length : 0;
                bool done = !previewer.Running, good = done && Finished(folder);
                if (done) previewing = false;
                if (done && !good) status = "Preview: " + (previewer.Says.Trim() is { Length: > 0 } said ? said.Split('\n')[^1].Trim() : "the simulator stopped");
                else if (got > 0 && (good || (got - 1) / previewRate >= project.moment)) previewShown = folder;
                if (standing == folder) stage.player.Open(folder, more: true);
            }
            if (state.tab != 0 || !state.preview || simulation.Running || Placed == null || !project.things.Any(t => t.IsBomb)) return;

            const double Cells = 2e5;
            var size = project.Air((float)DialOf("airCell"), (float)DialOf("space")).size;
            double length = project.seconds * project.Slow, rate = Math.Round(Math.Min(Project.FilmRate / project.Slow, 60 / length), 3);
            var dials = project.Dials().Where(d => d.name is not ("airCell" or "fuelBits" or "framesPerSecond")).ToList();
            void Add(string name, double value) => dials.Add(new Turned { scene = Project.Scene, name = name, value = value });
            Add("airCell", Math.Max(DialOf("airCell"), Math.Round(Math.Pow(size.x * size.y * size.z / Cells, 1 / 3.0), 3)));
            Add("fuelBits", Math.Min(DialOf("fuelBits"), 1e5));
            Add("framesPerSecond", rate);
            string key = JsonUtility.ToJson(new Recipe { things = Solid, dials = dials });
            if (key == previewKey) return;
            if (key != previewNext) { (previewNext, previewSince) = (key, now); return; }
            if (now - previewSince < 0.5f) return;
            previewer.Stop();
            string home = Path.Combine(RunsFolder, ".preview");
            if (Directory.Exists(home))
                foreach (string old in Directory.GetDirectories(home).Where(f => Path.GetFullPath(f) != (previewShown == "" ? "" : Path.GetFullPath(previewShown))))
                    try { Directory.Delete(old, true); } catch (IOException) { } // still being read
            (previewKey, previewRate, previewing, status) = (key, rate, true, "");
            previewer.Start(Placed, dials, ".preview", key, ModelsFolder);
        }
        public void SetPreview(bool on)
        {
            (state.preview, previewKey) = (on, "");
            if (!on) { previewer.Stop(); previewing = false; }
        }
    }
}
