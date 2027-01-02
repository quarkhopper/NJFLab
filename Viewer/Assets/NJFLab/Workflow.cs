using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>From a scene to a film: calculating, rendering and exporting, and using again what still fits.</summary>
    public sealed partial class App
    {
        [Serializable] sealed class Recipe { public List<Thing> things; public List<Turned> dials; }
        /// <summary>Lights only matter for the picture, so the simulator doesn't get them.</summary>
        List<Thing> Solid => project.things.Where(t => !t.IsLight).ToList();
        string Inputs() => JsonUtility.ToJson(new Recipe { things = Solid, dials = project.Dials().OrderBy(d => d.name, StringComparer.Ordinal).ToList() }, true);
        /// <summary>The same scene gives the same words, also if it was saved by an older version, or if only a name changed.</summary>
        string Same(string inputs)
        {
            var recipe = JsonUtility.FromJson<Recipe>(inputs);
            recipe.things.RemoveAll(t => t.IsLight);
            foreach (var t in recipe.things)
            {
                (t.name, t.reach, t.hue, t.tint) = ("", 0, 0, 0);
                if (ModelOf(t) is { } file) t.stuffs = file.parts.Select((_, n) => t.StuffOf(n, file)).ToArray();
            }
            return JsonUtility.ToJson(recipe);
        }
        string sameFile, sameText = ""; // what the run that's open was made from, so the file is only read once
        /// <summary>If the explosion that's open is finished, and made from exactly this scene.</summary>
        public bool UpToDate
        {
            get
            {
                if (project == null || state.run == "" || simulation.Running && Path.GetFullPath(simulation.Folder) == Path.GetFullPath(OpenFolder)) return false;
                string file = Path.Combine(OpenFolder, "things.json");
                if (!File.Exists(file)) return false;
                // From before buildings could break
                if (DialOf("breaks") > 0 && project.things.Any(t => ModelOf(t) != null) && !File.Exists(Path.Combine(OpenFolder, "shards.njs"))) return false;
                // Or before they could burn
                if (DialOf("breaks") > 0 && DialOf("burning") + DialOf("wallDust") > 0 && project.things.Any(t => ModelOf(t) != null) && !File.Exists(Path.Combine(OpenFolder, "00000.njh"))) return false;
                if (sameFile != file) (sameFile, sameText) = (file, Same(File.ReadAllText(file)));
                return sameText == Same(Inputs()) && Finished(OpenFolder);
            }
        }
        static bool Finished(string folder)
        {
            string said = Path.Combine(folder, "run.txt");
            return File.Exists(said) && Simulation.ReadShared(said).Contains("\nTook ");
        }

        /// <summary>What it's busy with. Left is in seconds, and below 0 as long as it can't tell.</summary>
        [Serializable] public sealed class Work { public string what; public int done, all; public double left = -1, film; } // film is what comes after it
        bool twoSteps { get => state.twoSteps; set => state.twoSteps = value; } // it calculates first, and then renders the film
        float began; // when rendering did
        public Work Doing()
        {
            if (film != null)
            {
                var (done, all) = filming;
                float each = done < 5 ? -1 : (UnityEngine.Time.unscaledTime - began) / done;
                return new Work { what = twoSteps ? "Step 2 of 2: rendering the film" : "Rendering the film", done = done, all = all, left = each < 0 ? -1 : each * (all - done) };
            }
            var at = simulation.Running ? simulation : previewing ? previewer : null;
            if (at == null || !Directory.Exists(at.Folder)) return null;
            var files = Directory.GetFiles(at.Folder, "*.njf");
            var work = new Work { what = at == previewer ? "Updating the preview" : filmNext && twoSteps ? "Step 1 of 2: simulating" : "Simulating", done = files.Length, all = Math.Max(at.Expected, files.Length) };
            // The first moments of an explosion take far longer than the rest, so only the newest frames count
            int last = Math.Min(8, files.Length - 1);
            if (at == previewer || files.Length < 4 || files.Length < work.all / 20) return work;
            Array.Sort(files, StringComparer.Ordinal);
            DateTime newest = File.GetLastWriteTimeUtc(files[^1]);
            double one = (newest - File.GetLastWriteTimeUtc(files[^(last + 1)])).TotalSeconds / last;
            work.left = Math.Max(0, one * (work.all - files.Length) - Math.Min(one, (DateTime.UtcNow - newest).TotalSeconds));
            if (filmNext && twoSteps) work.film = work.all * state.filmFrame * Costs(new Vector2Int(project.Size.Wide, project.Size.High));
            return work;
        }

        /// <summary>How much longer a frame takes than in Full HD. Most of the work is the same for each size. The 0.1 is an assumption.</summary>
        static float Costs(Vector2Int of) => 0.9f + 0.1f * of.x * of.y / (1920 * 1080);

        bool filmNext { get => state.filmNext; set => state.filmNext = value; }
        bool watching { get => state.watching; set => state.watching = value; }
        /// <summary>Calculates the scene of the project. The frames show up while it does.</summary>
        public void Simulate()
        {
            if (project == null) throw new InvalidOperationException("Open or make a project first");
            if (film != null) throw new InvalidOperationException("A film is being made. Stop it first");
            if (Placed == null) throw new InvalidOperationException("The simulator is still starting. Try again in a moment");
            if (!project.things.Any(t => t.IsBomb)) throw new InvalidOperationException("There's no bomb in the scene yet. Add one first");
            previewer.Stop(); // the graphics card does one thing at a time
            previewing = false;
            simulation.Start(Placed, project.Dials(), state.project, Inputs(), ModelsFolder);
            (state.calculating, state.process, state.expected) = (simulation.Folder, simulation.Id, simulation.Expected);
            (watching, status, exported, wrong) = (true, "", "", "");
            Save();
        }
        /// <summary>Makes the whole film. It only calculates when something changed in the scene since the last time.</summary>
        public void RenderFilm() => RenderFilm(project != null && !UpToDate);
        void RenderFilm(bool simulate)
        {
            if (project == null) { twoSteps = false; Film(); return; }
            twoSteps = simulate;
            if (twoSteps) Simulate();
            filmNext = true;
        }
        /// <summary>Does the steps that are chosen. What an earlier run already made and still fits isn't made again.</summary>
        /// <param name="old">What happens with an explosion that doesn't fit anymore: "keep" its files, or "delete" them. Empty asks first.</param>
        public void Run(string old = "")
        {
            (exportNext, replaces) = (false, "");
            if (project == null) { RenderFilm(); return; }
            bool simulated = !project.again && UpToDate;
            string was = simulated || state.run == "" || !Directory.Exists(OpenFolder) ? "" : OpenFolder;
            if (was != "" && old == "")
            {
                double size = new DirectoryInfo(was).EnumerateFiles().Sum(f => (double)f.Length) / 1e9;
                string large = size < 0.1 ? $"{size * 1000:0} MB" : $"{size:0.0} GB";
                replaces = $"{(project.again ? "You chose to calculate everything again" : "The scene changed since the last run")}. A new run takes the place of the explosion from {Directory.GetCreationTime(was):d MMMM, H:mm}{(filmFile != "" ? " and its film" : "")} in all tabs. "
                    + $"Its files take {large}. Films that you exported somewhere else always stay.";
                return;
            }
            (project.again, unsaved) = (false, true);
            if (!project.renders)
            {
                if (!simulated) { Simulate(); Clear(was, old == "delete"); return; }
                ShowTab(3);
                status = exported = "Nothing in the scene changed, so the simulation from before still fits";
                return;
            }
            if (simulated && File.Exists(filmFile) && project.filmOf == FilmOf())
            {
                ShowTab(2);
                status = exported = "Nothing changed, so the film from before still fits";
                if (project.exports) Export();
                return;
            }
            RenderFilm(!simulated);
            exportNext = project.exports;
            Clear(was, old == "delete");
        }
        /// <summary>Why what this tab shows isn't up to date, or empty. Looked at once a second, because it compares the whole scene.</summary>
        public string Outdated()
        {
            if (project == null || state.tab == 0 || state.run == "" || Busy) return "";
            float now = UnityEngine.Time.unscaledTime;
            if (now - outdatedLooked < 0.5f && outdatedTab == state.tab) return outdated;
            (outdatedLooked, outdatedTab) = (now, state.tab);
            return outdated = !UpToDate ? "Out of date: the scene changed since this run. Press Run to calculate it again"
                : state.tab == 2 && filmFile != "" && project.filmOf != FilmOf() ? "Out of date: the look, the camera or the lights changed since this film. Press Run to render it again"
                : Redrawn ? "Drawn again without some of its layers. The film itself still has them" : "";
        }
        string outdated = "";
        float outdatedLooked = -10;
        int outdatedTab;

        /// <summary>What a new run would replace, as long as the window asks about it.</summary>
        public string replaces = "";

        /// <summary>Takes an explosion that doesn't fit anymore out of all tabs, so nobody looks at the wrong one.</summary>
        void Clear(string folder, bool delete)
        {
            if (folder == "") return;
            CloseFilm();
            stage.player.Close();
            reading.Clear();
            (standing, state.run, state.frame, clock, filmFile) = ("", "", 0, 0, "");
            (project.run, project.film, project.filmOf, unsaved) = ("", "", "", true);
            Forget();
            ShowTab(3);
            // Only a run of this project, and never something else
            string home = Path.GetFullPath(Home) + Path.DirectorySeparatorChar, at = Path.GetFullPath(folder);
            if (delete && at.StartsWith(home, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(at).StartsWith("run-", StringComparison.Ordinal) && File.Exists(Path.Combine(at, "things.json"))) doomed.Add(at);
        }
        readonly List<string> doomed = new(); // folders that go as soon as nothing reads them anymore
        void DeleteOld()
        {
            foreach (string at in doomed.ToArray())
                try { if (Directory.Exists(at)) Directory.Delete(at, true); doomed.Remove(at); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }
        bool exportNext;
        /// <summary>The look with the layers that go in to the film.</summary>
        Look Baked()
        {
            var to = look.Copy();
            if (project != null) (to.fire, to.dust, to.fog, to.solids, to.detail) = (project.bakesFire, project.bakesDust, project.bakesFog, project.bakesSolids, project.bakesDetail);
            return to;
        }
        /// <summary>A layer of the film is off in the View menu. A video can't do that, so the Film tab draws the saved frames then, with the same camera.</summary>
        public bool Redrawn => state.tab == 2 && project != null && filmFile != "" && Frames > 1 && film == null
            && (project.bakesFire && !look.fire || project.bakesDust && !look.dust || project.bakesFog && !look.fog || project.bakesSolids && !look.solids || project.bakesDetail && !look.detail);
        bool redrew;
        /// <summary>The film and the frames go on from the same moment.</summary>
        void SwapFilm()
        {
            if (Redrawn == redrew) return;
            redrew = Redrawn;
            if (cinema == null || !cinema.isPrepared) return;
            if (redrew) { cinema.Pause(); Seek((int)Math.Max(cinema.frame, 0)); } else if (state.tab == 2) cinema.frame = state.frame;
        }
        // Films from before the layer for fire, the sun that moves and the photo don't have those words in there
        string FilmOf() => string.Join("\n", state.run + project.photo, project.size, project.speed, JsonUtility.ToJson(Baked()).Replace(",\"fire\":true", "").Replace(",\"sunTurn\":-75.0,\"sunHigh\":35.0", ""), JsonUtility.ToJson(view), JsonUtility.ToJson(new Recipe { things = project.things.Where(t => t.IsLight).ToList() }));

        /// <summary>Stops the calculation and the film.</summary>
        public void Stop()
        {
            (filmNext, watching, exportNext) = (false, false, false);
            if (film != null) StopFilm();
            simulation.Stop();
            status = exported = "Stopped";
        }
        public bool Busy => Rendering || simulation.Running;
        /// <summary>From pressing Render film until it's done, so also while it calculates for it.</summary>
        public bool Rendering => film != null || filmNext;
        /// <summary>After a calculation: goes on with the film, or says what went wrong.</summary>
        void Follow()
        {
            if (simulation.Running || film != null || !filmNext && !watching) return;
            if (watching)
            {
                watching = false;
                if (!Finished(simulation.Folder))
                {
                    filmNext = false;
                    string said = simulation.Says.Trim();
                    status = exported = wrong = said == "" ? "The simulator stopped" : said.Split('\n')[^1].Trim();
                    return;
                }
                LookForFrames();
                string run = Path.GetRelativePath(RunsFolder, simulation.Folder).Replace('\\', '/');
                if (state.run != run && filmNext) Open(run);
            }
            if (!filmNext) return;
            filmNext = false;
            Film(project.Size.Wide, project.Size.High, project.Slow);
        }

        public void ShowTab(int tab)
        {
            tab = Mathf.Clamp(tab, 0, 3);
            if (tab == 3 != (state.tab == 3)) lookChanged = viewChanged = true;
            state.tab = tab;
            Stand();
            screen?.Show(null);
            if (state.tab == 2) OpenFilm(); else if (cinema != null) cinema.Pause();
        }

        UnityEngine.Video.VideoPlayer cinema; // plays the finished film
        void OpenFilm()
        {
            if (filmFile == "") return;
            if (cinema == null)
            {
                cinema = gameObject.AddComponent<UnityEngine.Video.VideoPlayer>();
                (cinema.playOnAwake, cinema.isLooping, cinema.renderMode, cinema.audioOutputMode) = (false, true, UnityEngine.Video.VideoRenderMode.APIOnly, UnityEngine.Video.VideoAudioOutputMode.None);
                cinema.errorReceived += (_, what) => status = what;
            }
            string url = Path.GetFullPath(filmFile);
            if (cinema.url != url) { cinema.Stop(); cinema.url = url; }
            cinema.Prepare();
        }
        void ShowFilm()
        {
            if (cinema == null || !cinema.isPrepared) return;
            if (state.playing != cinema.isPlaying) { if (state.playing) cinema.Play(); else cinema.Pause(); }
            cinema.playbackSpeed = state.speed;
            screen.Show(cinema.texture);
        }
        bool OnFilm => state.tab == 2 && !Redrawn;
        public int ShownFrames => Filming ? filming.All : OnFilm ? cinema != null && cinema.isPrepared ? (int)cinema.frameCount : 0 : Frames;
        public int ShownFrame => Filming ? Math.Max(filming.Done - 1, 0) : OnFilm ? cinema != null ? (int)Math.Max(cinema.frame, 0) : 0 : state.frame;
        public double ShownTime => Filming ? stage.player.Times[ShownFrame] : OnFilm ? cinema != null ? cinema.time : 0 : Time;
        public double ShownLength => Filming ? Length : OnFilm ? cinema != null && cinema.isPrepared ? cinema.length : 0 : Length;

        void CloseFilm()
        {
            if (cinema == null) return;
            cinema.Stop();
            DestroyImmediate(cinema); // or it keeps the file
            cinema = null;
        }

        /// <summary>For other programs: a copy of the film in the folder of this project, and nowhere else.</summary>
        string Here(string name, string kind)
        {
            string home = Path.GetFullPath(project != null ? Home : OpenFolder), to = Path.GetFullPath(Path.Combine(home, name));
            if (!to.EndsWith(kind, StringComparison.OrdinalIgnoreCase)) to += kind;
            if (!to.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Other programs can only export to the folder of the project. For another place, use the menus");
            if (File.Exists(to)) throw new ArgumentException($"{Path.GetFileName(to)} already exists. Choose another name");
            return to;
        }

        /// <summary>Saves the finished film somewhere else. Without a place it asks for one.</summary>
        public void Export(string to = null)
        {
            if (filmFile == "" || !File.Exists(filmFile)) throw new InvalidOperationException("There's no finished film yet. Turn on Render the film under Steps, and press Run");
            to ??= SaveDialog.Ask("Export the film", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), (project != null ? state.project : "film") + ".mp4", "mp4");
            if (to == null) return;
            if (!to.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) to += ".mp4";
            if (Path.GetFullPath(to) != Path.GetFullPath(filmFile)) File.Copy(filmFile, to, true);
            status = exported = $"Exported to {to}";
        }

        /// <summary>Saves the picture that's open, as large as the film.</summary>
        public string Still()
        {
            if (state.tab == 0) throw new InvalidOperationException("Open the explosion or the film first, and go to the moment you want");
            if (film != null) throw new InvalidOperationException("A film is being made. Wait until it's done");
            RenderTexture made;
            if (OnFilm)
            {
                if (cinema == null || cinema.texture == null) throw new InvalidOperationException("There's no film to take a still from");
                made = RenderTexture.GetTemporary(cinema.texture.width, cinema.texture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(cinema.texture, made);
            }
            else
            {
                if (Frames == 0 || !stage.player.ShellReady || stage.player.Shown != state.frame) throw new InvalidOperationException("This frame is still being drawn. Try again in a moment");
                stage.Behind(photo, Shape, true);
                lookChanged = true;
                made = Render(project != null ? new Vector2Int(project.Size.Wide, project.Size.High) : new Vector2Int(1920, 1080));
            }
            string folder = Path.Combine(project != null ? Home : OpenFolder, "stills");
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "still-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png");
            File.WriteAllBytes(file, Png(made));
            RenderTexture.ReleaseTemporary(made);
            status = exported = $"Saved {file}";
            return file;
        }

        public void Film(int width = 1920, int height = 1080, float speed = 1)
        {
            if (film != null) throw new InvalidOperationException("A film is already being made");
            ShowTab(1);
            if (Frames < 2) throw new InvalidOperationException("There's nothing to film");
            if (!(speed is >= 0.05f and <= 1)) throw new ArgumentException("The speed of a film has to be from 0.05 to 1");
            if (width < 64 || height < 64 || width > 7680 || height > 4320 || width % 2 + height % 2 > 0) throw new ArgumentException("The width and the height have to be even, and at most 7680 x 4320");
            film = StartCoroutine(MakeFilm(new Vector2Int(width, height), speed));
        }

        /// <summary>How many frames a film shows each second.</summary>
        public int FilmRate(float speed) => Math.Max(1, (int)Math.Round((Frames - 1) / Length * speed));

        public (int Done, int All) filming;
        string exported = ""; // what it says until another explosion opens
        Mp4 video;
        string beingMade;
        Texture2D page;
        IEnumerator MakeFilm(Vector2Int of, float speed)
        {
            string file = Path.Combine(OpenFolder, "film-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".mp4");
            beingMade = file;
            stage.Behind(photo, Shape, true);
            stage.Set(Baked());
            lookChanged = true; // the window can have other layers
            stage.Set(view);
            SetLamps();
            SetModels();
            stage.player.Open(OpenFolder);
            reading.Clear();
            page = new Texture2D(of.x, of.y, TextureFormat.BGRA32, false);
            video = new Mp4(file, of.x, of.y, FilmRate(speed), Math.Clamp(24.0 * of.x * of.y / (1920 * 1080), 12, 80));
            filming = (0, Frames);
            began = UnityEngine.Time.unscaledTime;
            for (int n = 0, all = Frames; n < all; n++)
            {
                FrameFile frame;
                while ((frame = Read(n)) == null) yield return null;
                stage.player.Show(n, frame);
                var made = Render(of);
                RenderTexture.active = made;
                page.ReadPixels(new Rect(0, 0, of.x, of.y), 0, 0);
                RenderTexture.active = null;
                video.Add(page);
                screen.Show(made);
                filming = (n + 1, all);
                yield return null;
                screen.Show(null);
                RenderTexture.ReleaseTemporary(made);
            }
            StopFilm(true);
            filmFile = file;
            if (project != null) (project.film, project.filmOf, unsaved) = (Path.GetRelativePath(RunsFolder, file).Replace('\\', '/'), FilmOf(), true);
            state.filmFrame = (UnityEngine.Time.unscaledTime - began) / Frames / Costs(of);
            status = exported = "The film is done. Export it with File > Export mp4";
            state.playing = true;
            ShowTab(2);
            if (exportNext) { exportNext = false; Try(() => Export()); }
        }

        /// <param name="done">All of it is there. Otherwise the piece that was made gets thrown away.</param>
        public void StopFilm(bool done = false)
        {
            if (film != null) StopCoroutine(film);
            film = null;
            video?.Dispose();
            if (video != null && !done) File.Delete(beingMade);
            video = null;
            if (page != null) Destroy(page);
            stale = true;
        }
    }
}
