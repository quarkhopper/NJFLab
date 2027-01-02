using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>
    /// The app: opens and plays explosions, changes their look, and starts the simulator. What the buttons do (AppScreen)
    /// and what other programs can ask (Api) are the same functions in here.
    /// The shaders, materials and the layout are in a file next to the app, that can be loaded again while it's open.
    /// </summary>
    public sealed class App : MonoBehaviour
    {
        /// <summary>What it remembers when it closes.</summary>
        [Serializable]
        public sealed class State
        {
            public string project = "", run = "", scene = "fireball", calculating = "";
            /// <summary>Which tab is open: 0 is the scene, 1 the explosion, 2 the film and 3 the simulation, with only the structure and the forces.</summary>
            public int tab = 1, overlays;
            public bool preview = true;
            /// <summary>If the Scene tab looks through the camera of the film.</summary>
            public bool through;
            /// <summary>The agent window: if it's open, and its settings. Empty is the standard, and the key is somewhere else (Secret.cs).</summary>
            public bool agentOpen, agentBlind;
            public string agentAddress = "", agentModel = "";
            /// <summary>Where the agent window is and how large, in the units of the layout.</summary>
            public Rect agentAt = new(760, 90, 340, 480);
            /// <summary>How long the last film took to render, in seconds for each million pixels.</summary>
            public float drawing = 0.25f;
            /// <summary>What comes after the calculation, also if the app was closed in the meantime.</summary>
            public bool filmNext, watching, twoSteps;
            public int frame, process, expected;
            public bool playing = true, sized;
            public float speed = 1;
            public List<Turned> dials = new();
        }
        /// <summary>Each explosion remembers its own look and camera, in a file with its frames.</summary>
        [Serializable] public sealed class Remembered { public Look look; public View view; }
        [Serializable] sealed class Asked { public string run, scene; public string name, file, notes, hold, old = ""; public bool right, shift, on; public int tab = -1, size = -1, filmSpeed = -1, level = -1; public float seconds = -1; public List<Thing> things;
            public int frame = -1, playing = -1, width = 1920, height = 1080; public float speed = -1, x, y, toX = -1, toY = -1, scroll; public List<Turned> dials = new(); }
        [Serializable]
        sealed class Told
        {
            public State state; public Look look; public View view; public Project project; public Work work; public string film;
            public int frames, drawn, done; public double time; public bool calculating, ready; public string status, wrong, says, replaces;
        }

        const long Room = 3L << 30; // for finished pictures, on the graphics card

        public State state = new();
        public Look look = new();
        public View view = new();
        public SceneList scenes = new();
        public Simulation simulation, previewer;
        public string[] runs = Array.Empty<string>();
        public string status = "";
        /// <summary>What's open, or null while an older explosion is.</summary>
        [NonSerialized] public Project project;
        /// <summary>The finished film, or empty. Only that can be exported.</summary>
        public string filmFile = "";
        public int Frames => stage?.player.Count ?? 0;
        public double Time => state.frame < Frames ? stage.player.Times[state.frame] : 0;
        public double Length => Frames > 0 ? stage.player.Length : 0;
        public int Drawn => pictures.Count;
        public bool Filming => film != null;

        string wrong = "";
        public Agent agent;
        public Tools tools;
        AssetBundle assets;
        Stage stage;
        AppScreen screen;
        Api api;
        Task<SceneList> describing;
        Coroutine film;

        readonly Dictionary<int, RenderTexture> pictures = new(); // finished ones, for this look and camera
        readonly Dictionary<int, Task<FrameFile>> reading = new();
        RenderTexture rough;
        Vector2Int size;
        bool stale, lookChanged, viewChanged, fresh, unsaved;
        double clock;
        float moved = -1, looked;

        /// <summary>All projects and explosions: next to the code, or in Documents if the app was installed.</summary>
        string RunsFolder;
        /// <summary>The program with the code, or the folder where the app was installed.</summary>
        public bool Installed { get; private set; }
        public string SimulatorFolder { get; private set; }
        string StateFile => Path.Combine(RunsFolder, "app.json");
        string OpenFolder => Path.Combine(RunsFolder, state.run);
        bool Moving => UnityEngine.Time.unscaledTime - moved < 0.25f;

        void Start()
        {
            string root = null;
            for (var folder = new DirectoryInfo(Application.dataPath); folder != null && root == null; folder = folder.Parent)
                if (File.Exists(Path.Combine(folder.FullName, "NJFLab.slnx"))) root = folder.FullName;
            Installed = root == null;
            RunsFolder = Installed ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Porkshop") : Path.Combine(root, "Runs");
            SimulatorFolder = Installed ? Path.Combine(Path.GetDirectoryName(Application.dataPath), "Simulator") : Path.Combine(root, "Runner", "bin", "Release", "net10.0");
            Directory.CreateDirectory(RunsFolder);
            tools = new Tools(this);
            agent = new Agent(this, tools);
            Application.logMessageReceived += (what, _, kind) => { if (kind is LogType.Exception or LogType.Error) status = wrong = what; };
            QualitySettings.vSyncCount = 1;
            (simulation, previewer) = (new Simulation(SimulatorFolder, RunsFolder, Installed), new Simulation(SimulatorFolder, RunsFolder, Installed));
            if (File.Exists(StateFile)) JsonUtility.FromJsonOverwrite(File.ReadAllText(StateFile), state);
            if (!state.sized) // the first time. After that Windows remembers how large you made it
            {
                var display = Screen.mainWindowDisplayInfo;
                Screen.SetResolution(display.workArea.width * 4 / 5, display.workArea.height * 4 / 5, FullScreenMode.Windowed);
                state.sized = true;
            }
            if (state.calculating != "") simulation.Watch(state.calculating, state.process, state.expected);
            Refresh();
        }

        /// <summary>Loads the shaders, the layout and the list of scenes again. What's open stays open.</summary>
        public void Refresh()
        {
            StopFilm();
            if (stage != null) Save();
            Forget();
            screen?.Dispose();
            stage?.Dispose();
            if (assets != null) assets.Unload(true);
            // From memory, so the file can be replaced while the app is open
            assets = AssetBundle.LoadFromMemory(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(Application.dataPath), "look.bundle")));
            stage = new Stage(name => assets.LoadAsset("assets/njflab/" + name.ToLowerInvariant()));
            screen = new AppScreen(this, name => assets.LoadAsset("assets/njflab/" + name.ToLowerInvariant()));
            (status, wrong) = ("", "");
            FindRuns();
            describing = simulation.Describe();
            standing = "";
            string was = state.run;
            int frame = state.frame, tab = state.tab;
            if (state.project != "" && File.Exists(FileOf(Home))) { string name = state.project; bool next = filmNext; project = null; OpenProject(name, false); filmNext = next; Seek(frame); ShowTab(tab); }
            else if (was != "" && Directory.Exists(OpenFolder) && Directory.EnumerateFiles(OpenFolder, "*.njf").Any()) { Open(was); Seek(frame); }
            else screen.ShowStart(true);
        }

        static string FileOf(string folder) => Path.Combine(folder, "project.json");
        string Home => Path.Combine(RunsFolder, state.project);
        public string[] Projects => !Directory.Exists(RunsFolder) ? Array.Empty<string>() : Directory.GetDirectories(RunsFolder).Where(f => File.Exists(FileOf(f)))
            .OrderByDescending(f => File.GetLastWriteTimeUtc(FileOf(f))).Select(Path.GetFileName).ToArray();

        /// <summary>Opens a project, or makes one with this name.</summary>
        public void OpenProject(string name, bool mayMake)
        {
            name = (name ?? "").Trim();
            string folder = Folder(name);
            bool there = File.Exists(FileOf(folder));
            if (!there && !mayMake) throw new ArgumentException($"There's no project called {name}");
            if (!there && Directory.Exists(folder)) throw new ArgumentException($"{name} is already the name of something else. Choose another one");
            StopFilm();
            Save();
            var opened = there ? JsonUtility.FromJson<Project>(File.ReadAllText(FileOf(folder))) : Project.New();
            Directory.CreateDirectory(folder);
            (project, state.project, selected, replaces) = (opened, name, null, "");
            (look, view) = (opened.look, opened.view);
            if (!(opened.free.distance > 0)) opened.free = new View { x = view.x, z = view.z, aim = view.aim, distance = view.distance * 1.7f, from = view.from + view.distance * 0.5f, turn = view.turn + 0.7f };
            undo.Clear();
            previewer.Stop();
            (previewShown, previewKey, previewing) = ("", "", false);
            (autoLook, autoView, unsaved, lookChanged, viewChanged, filmNext) = (false, false, true, true, true, false);
            string run = Path.Combine(RunsFolder, opened.run), made = Path.Combine(RunsFolder, opened.film);
            filmFile = opened.film != "" && File.Exists(made) ? made : "";
            Forget();
            if (opened.run != "" && Directory.Exists(run) && Directory.EnumerateFiles(run, "*.njf").Any()) Open(opened.run);
            else { stage.player.Close(); reading.Clear(); standing = ""; (state.run, state.frame, clock) = ("", 0, 0); }
            ShowTab(filmFile != "" ? 2 : Frames > 1 ? 1 : 0);
            screen.ShowStart(false);
            status = exported = "";
            Save();
        }

        [NonSerialized] public Thing selected;
        /// <summary>What you hold the camera of the film by in the scene: where it is, and what it looks at.</summary>
        public readonly Thing camera = new() { kind = "camera", name = "Camera" }, aim = new() { kind = "aim", name = "What the camera looks at" };
        bool IsCamera(Thing t) => t == camera || t == aim;
        /// <summary>If something is selected that can be duplicated and deleted.</summary>
        public bool CanChange => selected != null && !IsCamera(selected);
        /// <summary>The camera that the open tab looks through.</summary>
        public View Seen => state.tab == 0 && project != null && !state.through ? project.free : view;
        public void SeenChanged() { if (Seen == view) ViewChanged(); else (viewChanged, unsaved) = (true, true); }
        public void LookThrough(bool on) { state.through = on; viewChanged = true; }
        public void CameraToHere()
        {
            Remember(Changed.Camera);
            view.Put(Seen.Eye, Seen.Target);
            view.lens = Seen.lens;
            ViewChanged();
        }
        /// <summary>Something in the scene was moved.</summary>
        public void Moved(Thing t)
        {
            if (!IsCamera(t)) return;
            view.Put(camera.Place, aim.Place);
            ViewChanged();
        }

        readonly List<(string Json, Changed What)> undo = new();
        /// <summary>What a change was about. Undo leaves the rest as it is.</summary>
        public enum Changed { Scene, Camera, Look }
        /// <summary>Changes the project, in a way that can be undone.</summary>
        public void Edit(Action change)
        {
            if (project == null) throw new InvalidOperationException("Open or make a project first");
            Remember();
            change();
            unsaved = true;
        }
        /// <summary>Undo comes back to how it is now.</summary>
        public void Remember(Changed what = Changed.Scene)
        {
            undo.Add((JsonUtility.ToJson(project), what));
            if (undo.Count > 200) undo.RemoveAt(0);
            unsaved = true;
        }
        public bool Undo()
        {
            if (undo.Count == 0 || project == null) return false;
            var (json, what) = undo[^1];
            var was = JsonUtility.FromJson<Project>(json);
            undo.RemoveAt(undo.Count - 1);
            if (what == Changed.Camera) { JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(was.view), view); ViewChanged(); return true; }
            if (what == Changed.Look) { JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(was.look), look); LookChanged(); return true; }
            int at = project.things.IndexOf(selected);
            (project.things, project.dials, project.seconds, project.speed, project.size) = (was.things, was.dials, was.seconds, was.speed, was.size);
            selected = at >= 0 && at < project.things.Count ? project.things[at] : null;
            return unsaved = true;
        }
        public void Add(string kind) => Edit(() =>
        {
            if (kind == "light" && project.things.Count(t => t.IsLight) >= FilmPlayer.MostLamps) throw new InvalidOperationException($"A scene can have {FilmPlayer.MostLamps} lights at most");
            string word = kind == "bomb" ? "Bomb" : kind == "light" ? "Light" : "Box", name = word;
            for (int n = 2; project.things.Any(t => t.name == name); n++) name = $"{word} {n}";
            project.things.Add(selected = new Thing { kind = kind, name = name, x = Mathf.Round(Seen.x), y = kind == "bomb" ? 4 : kind == "light" ? 6 : 0, z = Mathf.Round(Seen.z) });
            ShowTab(0);
        });
        public void Delete(Thing t) => Edit(() => { project.things.Remove(t); if (selected == t) selected = null; });
        public void Duplicate(Thing t) => Edit(() => { var made = t.Copy(); made.name += " copy"; made.x += Mathf.Max(1, t.IsBox || t.IsModel ? t.wide : 2); project.things.Add(made); selected = made; });
        /// <summary>How exact it gets calculated, one of the Levels of a project.</summary>
        public void SetExact(int level)
        {
            if (level < 0 || level >= Project.Levels.Length) throw new ArgumentException($"The level has to be from 0 to {Project.Levels.Length - 1}");
            Edit(() => (project.exact, project.exactFor) = (level, 0));
            KeepExact();
        }
        /// <summary>The cells stay as fine as the level says, also when a bomb gets larger.</summary>
        void KeepExact()
        {
            if (project == null || project.exact <= 0 || project.exact >= Project.Levels.Length || Placed == null || Busy) return;
            var level = Project.Levels[project.exact];
            float kilos = Mathf.Max(1, project.things.Where(t => t.IsBomb).Select(t => t.fuel).DefaultIfEmpty(10).Max());
            double large = Math.Pow(kilos, 1 / 3.0), cell = Two(5.8 * large / level.Across); // a fire gets 5.8 m wide for 1 kg
            // A scene that's far larger than the fire would get too many cells
            for (int n = 0; n < 100; n++)
            {
                var air = project.Air((float)cell, (float)DialOf("space")).size;
                if (air.x * air.y * air.z / (cell * cell * cell) < 45e6) break;
                cell = Two(cell * 1.05 + 0.005);
            }
            if (kilos != project.exactFor) { project.exactFor = kilos; Set("fingers", Two(0.035 * large)); }
            Set("airCell", cell);
            Set("fuelBits", level.Bits);
            Set("stepSafety", 0.8);
            Set("slowSound", 0.3);

            static double Two(double value) => Math.Round(value, value < 0.1 ? 3 : 2);
            void Set(string dial, double to)
            {
                if (DialOf(dial) == to) return;
                int exact = project.exact;
                Turn(Project.Scene, dial, to);
                project.exact = exact;
            }
        }

        public SceneInfo Placed => scenes.scenes.FirstOrDefault(s => s.name == Project.Scene);
        public double DialOf(string name) => project?.dials.LastOrDefault(d => d.name == name)?.value ?? Placed?.dials.FirstOrDefault(d => d.name == name)?.value ?? 1;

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
        [Serializable] public sealed class Work { public string what; public int done, all; public double left = -1; }
        bool twoSteps { get => state.twoSteps; set => state.twoSteps = value; } // it calculates first, and then renders the film
        float began; // when rendering did
        public Work Doing()
        {
            float pixels = project == null ? 2 : project.Size.Wide * project.Size.High / 1e6f;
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
            if (filmNext && twoSteps) work.left += work.all * pixels * state.drawing;
            return work;
        }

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

        /// <summary>Another name for this project, so its folder gets that too.</summary>
        public void Rename(string name)
        {
            name = (name ?? "").Trim();
            if (project == null || name == state.project) return;
            if (Busy) throw new InvalidOperationException("Something is still being calculated. Stop it first");
            string to = Folder(name);
            if (!string.Equals(name, state.project, StringComparison.OrdinalIgnoreCase) && Directory.Exists(to)) throw new ArgumentException($"There already is something called {name}");
            previewer.Stop();
            CloseFilm();
            stage.player.Close();
            reading.Clear();
            Save();
            string was = state.project, between = Folder(".moving-" + Guid.NewGuid().ToString("N"), true); // Windows doesn't see a difference between Ton and ton
            Directory.Move(Folder(was), between);
            Directory.Move(between, to);
            string Moved(string path) => path.StartsWith(was + "/", StringComparison.Ordinal) ? name + path[was.Length..] : path;
            (project.run, project.film, state.run) = (Moved(project.run), Moved(project.film), Moved(state.run));
            File.WriteAllText(FileOf(to), JsonUtility.ToJson(project, true));
            int tab = state.tab, frame = state.frame;
            (project, state.project) = (null, "");
            OpenProject(name, false);
            ShowTab(tab);
            Seek(frame);
            status = exported = $"This project is called {name} now";
        }

        /// <summary>Makes another project with the same scene, settings and look, but without the explosion and the film.</summary>
        public void CopyProject()
        {
            if (project == null) return;
            string name = state.project + " copy";
            for (int n = 2; Directory.Exists(Folder(name)); n++) name = $"{state.project} copy {n}";
            Save();
            var made = JsonUtility.FromJson<Project>(JsonUtility.ToJson(project));
            (made.run, made.film, made.made) = ("", "", DateTime.Now.ToString("yyyy-MM-dd"));
            Directory.CreateDirectory(Folder(name));
            if (Directory.Exists(ModelsFolder))
            {
                Directory.CreateDirectory(Path.Combine(Folder(name), "models"));
                foreach (string file in Directory.GetFiles(ModelsFolder)) File.Copy(file, Path.Combine(Folder(name), "models", Path.GetFileName(file)));
            }
            if (project.photo != "" && File.Exists(Path.Combine(Home, "pictures", project.photo)))
            {
                Directory.CreateDirectory(Path.Combine(Folder(name), "pictures"));
                File.Copy(Path.Combine(Home, "pictures", project.photo), Path.Combine(Folder(name), "pictures", project.photo));
            }
            File.WriteAllText(FileOf(Folder(name)), JsonUtility.ToJson(made, true));
            OpenProject(name, false);
            status = exported = $"This is {name}. The other one stays as it is";
        }

        /// <summary>Where a project with this name is.</summary>
        string Folder(string name, bool hidden = false)
        {
            if (name == "" || !hidden && name.StartsWith(".", StringComparison.Ordinal) || name.EndsWith(".", StringComparison.Ordinal) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new ArgumentException("A project needs a name that Windows can use for a folder");
            return Path.Combine(RunsFolder, name);
        }

        void CloseFilm()
        {
            if (cinema == null) return;
            cinema.Stop();
            DestroyImmediate(cinema); // or it keeps the file
            cinema = null;
        }

        /// <summary>For other programs: a copy of the film in the folder of this project, and nowhere else.</summary>
        void ExportHere(string name)
        {
            string home = Path.GetFullPath(project != null ? Home : OpenFolder), to = Path.GetFullPath(Path.Combine(home, name));
            if (!to.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) to += ".mp4";
            if (!to.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Other programs can only export to the folder of the project. For another place, use File > Export mp4");
            if (File.Exists(to)) throw new ArgumentException($"{Path.GetFileName(to)} already exists. Choose another name");
            Export(to);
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

        /// <summary>Opens the folder with everything of this project.</summary>
        public void ShowFolder() => System.Diagnostics.Process.Start("explorer.exe", $"\"{Path.GetFullPath(project != null ? Home : state.run != "" ? OpenFolder : RunsFolder)}\"");

        public void FindRuns()
        {
            looked = UnityEngine.Time.unscaledTime;
            runs = !Directory.Exists(RunsFolder) ? Array.Empty<string>() : Directory.GetDirectories(RunsFolder).Where(f => !Path.GetFileName(f).StartsWith(".", StringComparison.Ordinal)).SelectMany(Directory.GetDirectories)
                .Where(f => Path.GetFileName(f).StartsWith("run-", StringComparison.Ordinal) && Directory.EnumerateFiles(f, "*.njf").Any())
                .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Select(f => Path.GetRelativePath(RunsFolder, f).Replace('\\', '/')).ToArray();
        }

        /// <param name="run">Like room/run-20270101-152024-17756</param>
        public void Open(string run)
        {
            string folder = Path.GetFullPath(Path.Combine(RunsFolder, run));
            if (!folder.StartsWith(Path.GetFullPath(RunsFolder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(folder))
                throw new ArgumentException($"There's no explosion called {run}");
            StopFilm();
            Save();
            bool mine = project != null && run.StartsWith(state.project + "/", StringComparison.Ordinal);
            if (!mine && File.Exists(FileOf(Path.GetDirectoryName(folder)))) { OpenProject(run.Split('/')[0], false); mine = true; }
            stage.player.Open(folder);
            (standing, standsPreview, mainFrame) = (folder, false, 0);
            reading.Clear();
            (state.run, state.frame, clock) = (run, 0, 0);
            if (mine)
            {
                project.run = run;
                (unsaved, lookChanged, viewChanged) = (true, true, true);
                Forget();
                return;
            }
            (project, state.project, selected) = (null, "", null);
            filmFile = Directory.GetFiles(folder, "*.mp4").OrderBy(File.GetLastWriteTimeUtc).LastOrDefault() ?? "";
            string file = Path.Combine(folder, "app.json");
            (autoLook, autoView, size3) = (!File.Exists(file), !File.Exists(file), Vector3.zero);
            if (File.Exists(file))
            {
                var kept = JsonUtility.FromJson<Remembered>(File.ReadAllText(file));
                (look, view) = (kept.look, kept.view);
            }
            else Suit(FrameFile.Load(stage.player.FileOf(Frames - 1)));
            unsaved = false;
            lookChanged = viewChanged = true;
            Forget();
        }

        bool autoLook, autoView; // nobody changed them yet
        Vector3 size3;
        /// <summary>A look and a camera that fit what's in this frame. A fire that's still being calculated can outgrow them.</summary>
        void Suit(FrameFile f)
        {
            if (f.Wide == 0 && f.Points.Length == 0) return;
            bool walls = false;
            Bounds all;
            if (f.Wide > 0)
            {
                var wide = new Vector3(f.Wide, f.High, f.Deep) * f.Cell;
                all = new Bounds(f.Low + wide / 2, wide);
                for (int i = 0; i < f.Fire.Length && !walls; i += 4) walls = f.Fire[i] == 0 && f.Fire[i + 1] == 0;
            }
            else
            {
                all = new Bounds(f.Points[0], Vector3.zero);
                foreach (var p in f.Points) all.Encapsulate(p);
            }
            if (autoLook) { look = f.Wide > 0 ? Look.For(walls) : Look.Daylight; lookChanged = true; }
            view = new View { distance = (f.Wide > 0 ? 1.3f : 1.9f) * Mathf.Max(all.size.x, all.size.y, all.size.z), aim = all.min.y + 0.4f * all.size.y };
            if (f.Wide == 0) (view.x, view.z) = (all.center.x, all.center.z); // a fire is drawn around the bomb
            view.from = Mathf.Max(1.7f, view.distance * 0.05f);
            size3 = all.size;
            viewChanged = true;
        }

        public void OpenOld(string run) { Open(run); ShowTab(1); }

        public void LookChanged() => (lookChanged, unsaved, autoLook) = (true, true, false);
        public void ViewChanged() => (viewChanged, unsaved, autoView) = (viewChanged || Seen == view, true, false);
        public void Play(bool on) { state.playing = on; if (on && !OnFilm && state.frame >= Frames - 1 && !simulation.Running) Seek(0); }
        public void Seek(int frame)
        {
            if (Filming) return; // the film goes through the frames by itself
            if (OnFilm) { if (cinema != null && cinema.isPrepared) cinema.frame = frame; return; }
            state.frame = Mathf.Clamp(frame, 0, Mathf.Max(Frames - 1, 0));
            clock = Time;
            if (standsPreview && project != null) (project.moment, unsaved) = ((float)Time, true);
        }

        // ---------------------------------------------------------------- the preview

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

        public void StartScene()
        {
            var scene = scenes.scenes.FirstOrDefault(s => s.name == state.scene) ?? throw new ArgumentException($"There's no scene called {state.scene}");
            simulation.Start(scene, state.dials);
            watching = true;
            (state.calculating, state.process, state.expected) = (simulation.Folder, simulation.Id, simulation.Expected);
            status = exported = "";
            Save();
        }

        /// <summary>Turns a dial of a scene. Null puts it back to the standard.</summary>
        public void Turn(string scene, string dial, double? value)
        {
            var dials = project != null && scene == Project.Scene ? project.dials : state.dials;
            dials.RemoveAll(t => t.scene == scene && t.name == dial);
            if (project != null && scene == Project.Scene && Project.OfLevel.Contains(dial)) project.exact = 0;
            unsaved = true;
            if (value is { } to) dials.Add(new Turned { scene = scene, name = dial, value = to });
        }

        void Save()
        {
            Directory.CreateDirectory(RunsFolder);
            File.WriteAllText(StateFile, JsonUtility.ToJson(state, true));
            if (project != null && unsaved)
            {
                (project.look, project.view) = (look, view);
                File.WriteAllText(FileOf(Home), JsonUtility.ToJson(project, true));
            }
            else if (unsaved && state.run != "" && Directory.Exists(OpenFolder))
                File.WriteAllText(Path.Combine(OpenFolder, "app.json"), JsonUtility.ToJson(new Remembered { look = look, view = view }, true));
            unsaved = false;
        }

        void Update()
        {
            if (stage == null) return;
            if (asking != null && UnityEngine.Time.unscaledTime - asking.since > 300) Reply(false);
            (camera.Place, aim.Place) = (view.Eye, view.Target);
            if (describing is { IsCompleted: true })
            {
                if (describing.IsFaulted) status = wrong = describing.Exception.InnerException.Message;
                else scenes = describing.Result;
                describing = null;
                screen.ShowScenes();
            }
            if (UnityEngine.Time.unscaledTime - looked > 1) LookForFrames();
            if (film == null)
            {
                Try(KeepPhoto);
                Try(KeepExact);
                Try(Preview);
                Stand();
                SwapFilm();
                if (state.tab is 1 or 3 || Redrawn || state.tab == 0 && (standing != "" || photo != null))
                {
                    Go();
                    Draw();
                    if (standsPreview && state.playing) project.moment = (float)Time;
                    else if (standsPreview && FrameAt(project.moment) is var at && at > state.frame) state.frame = at; // it wasn't there yet
                }
                else if (OnFilm) ShowFilm();
                Try(Follow);
            }
            screen.Update();
            while (api != null && api.Next(out var request)) Handle(request);
        }

        /// <summary>Frames of a run that's still being calculated come in one by one.</summary>
        void LookForFrames()
        {
            if (api == null)
                try
                {
                    api = new Api(Path.Combine(RunsFolder, ".key"));
                    File.WriteAllText(Path.Combine(RunsFolder, ".tools.json"), Json.Write(tools.List("inputSchema")));
                }
                catch (Exception e) { status = $"Other programs can't steer this app yet: {e.Message}"; }
            DeleteOld();
            FindRuns();
            if (unsaved && !Moving) Save();
            if (film != null || simulation.Folder == "") return;
            string run = Path.GetRelativePath(RunsFolder, simulation.Folder).Replace('\\', '/');
            if (!runs.Contains(run)) return;
            if (state.run != run && waitFor != run && (simulation.Running || watching)) { waitFor = run; Open(run); ShowTab(3); state.playing = true; }
            else if (state.run == run && !standsPreview) stage.player.Open(simulation.Folder, more: true);
        }
        string waitFor; // the run that was already shown by itself, so it doesn't pull you back when you look at another one

        /// <summary>Goes on to the next frame. Each one is drawn once without skipping any, and after that it plays at its real speed.</summary>
        void Go()
        {
            if (!state.playing || Frames < 2 || !fresh || Moving) return;
            clock += UnityEngine.Time.unscaledDeltaTime * state.speed;
            var times = stage.player.Times;
            if (state.frame >= Frames - 1)
            {
                bool more = simulation.Running && Path.GetFullPath(simulation.Folder) == Path.GetFullPath(OpenFolder);
                if (!more && clock > times[^1] + state.speed * 0.7) Seek(0);
                return;
            }
            int n = Array.BinarySearch(times, clock);
            if (n < 0) n = ~n - 1;
            while (n > state.frame + 1 && !pictures.ContainsKey(n)) n--;
            if (n <= state.frame) return;
            state.frame = n;
            if (!pictures.ContainsKey(n)) clock = times[n];
        }

        FrameFile Read(int n)
        {
            foreach (int far in reading.Keys.Where(k => k != n && k != n + 1).ToArray()) reading.Remove(far); // they're large
            void Begin(int m) { if (m < Frames && !reading.ContainsKey(m)) { string file = stage.player.FileOf(m); reading[m] = Task.Run(() => FrameFile.Load(file)); } }
            Begin(n);
            if (!reading[n].IsCompleted) return null;
            var got = reading[n].Result;
            Begin(n + 1);
            return got;
        }

        void Draw()
        {
            fresh = false;
            var now = screen.ViewSize;
            if (Frames == 0 && photo == null || now.x < 16 || now.y < 16) return;
            if (Redrawn)
            {
                // The same picture as the film, so what's at its edges is too
                float scale = Mathf.Min(now.x / (float)project.Size.Wide, now.y / (float)project.Size.High);
                now = new Vector2Int((int)(project.Size.Wide * scale) / 2 * 2, (int)(project.Size.High * scale) / 2 * 2);
            }
            if (now != size) { size = now; Forget(); }
            if (lookChanged || viewChanged) stage.Behind(photo, Shape, Seen == view);
            if (lookChanged) { stage.Set(standsPreview ? look.Plain() : look, state.tab == 3); Forget(); }
            if (viewChanged) { stage.Set(Seen); Forget(); moved = UnityEngine.Time.unscaledTime; }
            if (SetLamps() | SetModels()) Forget();
            lookChanged = viewChanged = false;
            var player = stage.player;
            if (Frames == 0)
            {
                // Only the photo and the models, until something is calculated
                if (!stale) return;
                stale = false;
                if (rough != null) RenderTexture.ReleaseTemporary(rough);
                screen.Show(rough = Render(size));
                return;
            }
            if (pictures.TryGetValue(state.frame, out var done)) { screen.Show(done); fresh = true; return; }

            if (player.Shown != state.frame)
            {
                if (Read(state.frame) is not { } frame) return;
                if (autoView && Mathf.Max(frame.Wide, frame.High, frame.Deep) * frame.Cell > 1.4f * Mathf.Max(size3.x, size3.y, size3.z)) { Suit(frame); return; }
                player.Show(state.frame, frame);
                stale = true;
            }
            else if (!player.ShellReady && !Moving)
            {
                int needs = player.ShellNeeds;
                FrameFile frame = null;
                if (needs < state.frame && (frame = Read(needs)) == null) return;
                player.CatchUp(frame);
                status = player.ShellReady ? exported : $"The breading is at frame {needs} of {state.frame}";
                stale |= player.ShellReady;
            }
            bool finished = player.ShellReady && !Moving;
            if (!stale && !finished) return;
            stale = false;
            var made = Render(Moving ? size / 2 : size);
            if (finished && (pictures.Count + 1L) * size.x * size.y * 4 < Room) pictures[state.frame] = made;
            else
            {
                if (rough != null) RenderTexture.ReleaseTemporary(rough);
                rough = made;
            }
            screen.Show(made);
            fresh = finished;
        }

        // ---------------------------------------------------------------- for agents, and for fitting the camera

        Task<Measured> measuring;
        string measured = "";
        /// <summary>How large the explosion that's open gets, and when.</summary>
        public Task<Measured> Measure()
        {
            if (state.run == "") throw new InvalidOperationException("Nothing was calculated yet");
            var files = Directory.GetFiles(OpenFolder, "*.njf").OrderBy(f => f, StringComparer.Ordinal).ToArray();
            string key = $"{state.run} {files.Length}";
            if (measuring == null || measured != key || measuring.IsFaulted) (measuring, measured) = (Measured.Of(OpenFolder, files, Finished(OpenFolder)), key);
            return measuring;
        }
        /// <summary>How wide the film is, compared to how high.</summary>
        public float Shape => project != null ? (float)project.Size.Wide / project.Size.High : 16 / 9f;
        public void FitCamera(Measured to)
        {
            var fit = to.Fit(view, Shape);
            if (project != null) Remember(Changed.Camera);
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(fit), view);
            ViewChanged();
        }
        public void FitCamera()
        {
            if (Busy) throw new InvalidOperationException("Something is still being calculated. Wait until it's done");
            StartCoroutine(Later(Measure(), FitCamera));
        }
        IEnumerator Later(Task<Measured> work, Action<Measured> then)
        {
            status = "Measuring the cloud";
            while (!work.IsCompleted) yield return null;
            status = "";
            Try(() => then(work.Result));
        }
        public void SeekTime(double time) => Seek(Frames == 0 ? 0 : FrameAt(time));
        /// <summary>The picture of this moment in the Explosion tab, once it's completely drawn.</summary>
        public RenderTexture PictureNow => state.tab == 1 && fresh && !lookChanged && !viewChanged && pictures.TryGetValue(state.frame, out var made) ? made : null;
        public byte[] Jpg(RenderTexture of, int most)
        {
            float part = Mathf.Min(1, most / (float)of.width);
            var small = RenderTexture.GetTemporary((int)(of.width * part), (int)(of.height * part), 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(of, small);
            var copy = new Texture2D(small.width, small.height, TextureFormat.RGB24, false);
            RenderTexture.active = small;
            copy.ReadPixels(new Rect(0, 0, small.width, small.height), 0, 0);
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(small);
            byte[] jpg = copy.EncodeToJPG(85);
            Destroy(copy);
            return jpg;
        }

        /// <summary>Something that an agent wants, and that you have to allow first. Without an answer in 5 minutes it's a no.</summary>
        public sealed class Question { public string text; public bool? yes; public float since; }
        public Question asking;
        public Question Ask(string text)
        {
            if (asking != null) throw new InvalidOperationException("The user is still looking at another question");
            return asking = new Question { text = text, since = UnityEngine.Time.unscaledTime };
        }
        public void Reply(bool yes) { if (asking != null) asking.yes = yes; asking = null; }
        /// <summary>Who asked doesn't need it anymore.</summary>
        public void Withdraw() => Reply(false);

        string lampsNow = "";
        /// <summary>Gives the lights of the scene to the picture, if something about them changed.</summary>
        bool SetLamps()
        {
            var lit = project == null ? new List<Thing>() : project.things.Where(t => t.IsLight && t.reach > 0).ToList();
            string key = stage.GetHashCode() + string.Join(" ", lit.Select(t => $"{t.Place.ToString("R")} {t.Shines.ToString("R")}"));
            if (key == lampsNow) return false;
            lampsNow = key;
            stage.player.SetLamps(lit.Select(t => (t.Place, t.Shines)).ToArray());
            return true;
        }

        string ModelsFolder => Path.Combine(Home, "models");
        public ModelFile ModelOf(Thing t) => project == null || !t.IsModel ? null : ModelFile.Load(Path.Combine(ModelsFolder, Path.GetFileName(t.model)));
        string modelsNow = "", ranFile = "";
        List<Thing> ran = new(); // what the explosion that's open was made from
        /// <summary>Gives the models to the picture: the ones in the scene, or the ones the explosion was made with.</summary>
        bool SetModels()
        {
            string file = state.run == "" ? "" : Path.Combine(OpenFolder, "things.json");
            if (file != ranFile) (ranFile, ran) = (file, File.Exists(file) ? JsonUtility.FromJson<Recipe>(File.ReadAllText(file)).things : new List<Thing>());
            var all = (project == null ? new List<Thing>() : state.tab == 0 ? project.things : ran).Select(t => (t, ModelOf(t))).Where(m => m.Item2 != null).ToList();
            string key = stage.GetHashCode() + state.project + string.Join(" ", all.Select(m => $"{m.t.model} {m.t.Place.ToString("R")} {m.t.wide} {m.t.high} {m.t.deep} {m.t.turn} {string.Join(",", m.t.stuffs)}"));
            if (key == modelsNow) return false;
            modelsNow = key;
            stage.player.SetModels(all);
            stage.player.Relight();
            return true;
        }

        // ---------------------------------------------------------------- the photo behind it

        public Photo photo;
        (string File, int Size) photoNow = ("", 0);
        string PhotoFile => project == null || project.photo == "" ? "" : Path.Combine(Home, "pictures", project.photo);
        /// <summary>Opens the photo of the project when it has another one, also after Undo.</summary>
        void KeepPhoto()
        {
            var now = (PhotoFile, project?.size ?? 0);
            if (now == photoNow) return;
            string file = photoNow.File;
            photoNow = now;
            if (photo != null || now.PhotoFile != "") (lookChanged, viewChanged) = (true, true);
            if (file == now.PhotoFile) return;
            photo?.Dispose();
            photo = null;
            if (now.PhotoFile == "") { Forget(); return; }
            if (!File.Exists(now.PhotoFile)) { wrong = $"The photo {project.photo} isn't in the project anymore"; return; }
            photo = new Photo(now.PhotoFile, PhotoShader);
        }
        Shader PhotoShader => (Shader)assets.LoadAsset("assets/njflab/photo.shader");
        /// <summary>Asks for a photo and puts it behind the explosion. The file is copied to the project.</summary>
        public void AddPhoto(string file = null)
        {
            if (project == null) throw new InvalidOperationException("Open or make a project first");
            file ??= SaveDialog.Ask("Choose a photo (JPG or PNG)", "", "", Photo.Kinds, open: true);
            if (file == null) return;
            if (!(Path.GetExtension(file).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png")) throw new ArgumentException("The photo has to be a JPG or PNG");
            using var tried = new Photo(file, PhotoShader);
            string folder = Path.Combine(Home, "pictures"), name = Path.GetFileName(file);
            Directory.CreateDirectory(folder);
            for (int n = 2; File.Exists(Path.Combine(folder, name)); n++) name = $"{Path.GetFileNameWithoutExtension(file)} {n}{Path.GetExtension(file)}";
            File.Copy(file, Path.Combine(folder, name));
            Edit(() =>
            {
                (project.photo, project.photoWide, project.photoHigh, project.size) = (name, tried.picture.width, tried.picture.height, Array.FindIndex(Project.Sizes, s => s.Wide == 0));
                // As bright as in the photo. The horizon is a first guess: most photos are taken about level
                look.sky = 1;
                if (tried.lens > 0) view.lens = Mathf.Clamp(tried.lens, 10, 110);
                view.Horizon = 0.5f;
            });
            ViewChanged();
            LookThrough(true);
            ShowTab(0);
            status = (tried.lens > 0 ? $"The photo says that its lens saw {view.lens:0} degrees. " : "The photo doesn't say which lens it had. ") + "Now move the horizon and the camera height on the right, until the grid lies on the ground";
        }
        public void RemovePhoto() => Edit(() => project.photo = "");

        Task<string> importing;
        /// <summary>Asks for a file, and puts what's in it in the scene.</summary>
        public void ImportModel(string file = null)
        {
            if (project == null) throw new InvalidOperationException("Open or make a project first");
            if (importing != null) throw new InvalidOperationException("Another model is still being imported");
            file ??= SaveDialog.Ask("Import a model", "", "", "fbx", open: true);
            if (file == null) return;
            StartCoroutine(Importing(file, state.project));
        }
        IEnumerator Importing(string file, string into)
        {
            status = $"Importing {Path.GetFileName(file)}";
            try
            {
                importing = simulation.Import(file, ModelsFolder);
                while (!importing.IsCompleted) yield return null;
                status = "";
                if (importing.IsFaulted) status = wrong = importing.Exception.InnerException.Message;
                else if (state.project == into) Try(() => Place(importing.Result));
            }
            finally { importing = null; }
        }
        void Place(string model)
        {
            var file = ModelFile.Load(Path.Combine(ModelsFolder, model)) ?? throw new InvalidOperationException("The model is missing");
            Edit(() =>
            {
                string word = Path.GetFileNameWithoutExtension(model), name = word;
                for (int n = 2; project.things.Any(t => t.name == name); n++) name = $"{word} {n}";
                var made = new Thing { kind = "model", name = name, model = model, wide = Mathf.Max(file.size.x, 0.01f), high = Mathf.Max(file.size.y, 0.01f), deep = Mathf.Max(file.size.z, 0.01f) };
                if (file.realHeight > 0) made.Resize(file.realHeight);
                // Next to the bombs, and not on top of one
                var bombs = project.things.Where(t => t.IsBomb).ToList();
                (made.x, made.z) = (Mathf.Round(bombs.Select(t => t.x).DefaultIfEmpty(0).Average()), Mathf.Round(bombs.Select(t => t.z).DefaultIfEmpty(0).Max() + 6 + made.deep / 2));
                // And next to what's already there
                while (project.things.FirstOrDefault(t => (t.IsBox || t.IsModel) && Mathf.Abs(t.x - made.x) < (t.wide + made.wide) / 2 && Mathf.Abs(t.z - made.z) < (t.deep + made.deep) / 2) is { } there) made.x = Mathf.Ceil(there.x + (there.wide + made.wide) / 2 + 1);
                project.things.Add(selected = made);
                ShowTab(0);
                status = file.realHeight > 0 ? $"{name} is {made.high:0.#} m high now, because its door is about 2.3 m then. Check that, and its materials, on the right" : $"{name} is {made.high:0.#} m high, as in the file. Check that, and its materials, on the right";
            });
        }

        RenderTexture Render(Vector2Int of)
        {
            var canvas = RenderTexture.GetTemporary(of.x, of.y, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var made = RenderTexture.GetTemporary(of.x, of.y, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            stage.camera.targetTexture = canvas;
            stage.camera.Render();
            stage.camera.targetTexture = null;
            Graphics.CopyTexture(canvas, made);
            RenderTexture.ReleaseTemporary(canvas);
            return made;
        }

        /// <summary>The finished pictures don't count anymore.</summary>
        void Forget()
        {
            screen?.Show(null);
            foreach (var picture in pictures.Values) RenderTexture.ReleaseTemporary(picture);
            pictures.Clear();
            if (rough != null) RenderTexture.ReleaseTemporary(rough);
            rough = null;
            stale = true;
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
            state.drawing = (UnityEngine.Time.unscaledTime - began) / Frames / (of.x * of.y / 1e6f);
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

        void Handle(Api.Request request)
        {
            try
            {
                var asked = new Asked();
                string body = request.body.Trim();
                if (body != "" && request.what != "POST /tool") JsonUtility.FromJsonOverwrite(body, asked);
                switch (request.what)
                {
                    case "GET /state": break;
                    case "GET /scenes": request.Answer(JsonUtility.ToJson(scenes, true)); return;
                    case "GET /tools": request.Answer(Json.Write(tools.List("inputSchema"))); return;
                    case "POST /tool":
                        var call = Json.Read(body);
                        string tool = call.Get<string>("name") ?? "";
                        status = exported = $"An agent uses {tool.Replace('_', ' ')}";
                        StartCoroutine(tools.Run(tool, call.Get<Dictionary<string, object>>("arguments") ?? new(), r =>
                        {
                            var answer = Json.Of(("text", r.text), ("wrong", r.wrong));
                            if (r.jpg != null) answer["jpg"] = Convert.ToBase64String(r.jpg);
                            request.Answer(Json.Write(answer));
                        }));
                        return;
                    case "POST /agent": state.agentOpen = true; StartCoroutine(agent.Send(asked.name ?? "")); break;
                    case "GET /runs": request.Answer("[" + string.Join(",", runs.Select(r => $"\"{r}\"")) + "]"); return;
                    case "GET /view": request.Answer(Png(pictures.TryGetValue(state.frame, out var now) ? now : throw new InvalidOperationException("It's still being drawn")), "image/png"); return;
                    case "GET /picture": StartCoroutine(Picture(request)); return;
                    case "POST /open": FindRuns(); OpenOld(asked.run ?? throw new ArgumentException("Which run?")); break;
                    case "POST /play":
                        if (asked.speed > 0) state.speed = asked.speed;
                        if (asked.playing >= 0) Play(asked.playing > 0);
                        if (asked.frame >= 0) Seek(asked.frame);
                        break;
                    // Only what's in the request changes
                    case "POST /look": JsonUtility.FromJsonOverwrite(body, look); LookChanged(); break;
                    case "POST /view": JsonUtility.FromJsonOverwrite(body, view); ViewChanged(); break;
                    case "POST /dials":
                    case "POST /run":
                        if (asked.scene != null)
                        {
                            var scene = scenes.scenes.FirstOrDefault(s => s.name == asked.scene) ?? throw new ArgumentException($"There's no scene called {asked.scene}");
                            foreach (var dial in asked.dials)
                                if (scene.dials.All(d => d.name != dial.name)) throw new ArgumentException($"{scene.name} has no dial called {dial.name}");
                            state.scene = scene.name;
                            foreach (var dial in asked.dials) Turn(scene.name, dial.name, dial.value);
                        }
                        if (request.what == "POST /run") StartScene();
                        break;
                    case "POST /stop": Stop(); break;
                    case "POST /project": OpenProject(asked.name, true); break;
                    case "POST /things": Edit(() => { project.things = asked.things ?? throw new ArgumentException("Which things?"); selected = null; }); break;
                    case "POST /tab": ShowTab(asked.tab); break;
                    case "POST /simulate": Simulate(); break;
                    case "POST /exact": SetExact(asked.level); break;
                    case "POST /steps": Edit(() => JsonUtility.FromJsonOverwrite(body, project)); break;
                    case "POST /runsteps": Run(asked.old); break;
                    case "POST /preview": SetPreview(asked.on); break;
                    case "POST /render":
                        if (project != null)
                            Edit(() =>
                            {
                                if (asked.seconds > 0) project.seconds = asked.seconds;
                                if (asked.filmSpeed >= 0) project.speed = asked.filmSpeed;
                                if (asked.size >= 0) project.size = asked.size;
                            });
                        RenderFilm();
                        break;
                    case "POST /still": Still(); break;
                    case "POST /import": ImportModel(asked.file ?? throw new ArgumentException("Which file?")); break;
                case "POST /export": ExportHere(asked.file ?? throw new ArgumentException("To which file?")); break;
                    case "POST /click": StartCoroutine(screen.Click(new Vector2(asked.x, asked.y), asked.toX < 0 ? new Vector2(asked.x, asked.y) : new Vector2(asked.toX, asked.toY), asked.right, asked.shift, asked.scroll, asked.hold)); break;
                    case "POST /details": if (asked.name != null) Rename(asked.name); if (asked.notes != null && project != null) Edit(() => project.notes = asked.notes); break;
                    case "POST /free": if (project != null) { JsonUtility.FromJsonOverwrite(body, project.free); LookThrough(false); SeenChanged(); } break;
                    case "POST /through": LookThrough(asked.on); break;
                    case "POST /photo": if (asked.file == "") RemovePhoto(); else AddPhoto(asked.file ?? throw new ArgumentException("Which file?")); break;
                    case "POST /film": Film(asked.width, asked.height, asked.speed > 0 ? asked.speed : 1); break;
                    case "POST /refresh": Refresh(); break;
                    case "POST /quit": request.Answer("{}"); Application.Quit(); return;
                    default: request.Answer("{\"wrong\":\"GET state, scenes, runs, picture (the window) or view (only the explosion). POST project, things, tab, preview, simulate, render, still, import, export, open, play, look, view, dials, run, stop, click, film, refresh or quit\"}", 404); return;
                }
                request.Answer(JsonUtility.ToJson(new Told
                {
                    state = state, look = look, view = view, project = project, work = Doing(), film = filmFile, frames = Frames, drawn = Drawn, time = Time, calculating = simulation.Running, ready = fresh,
                    done = simulation.Folder != "" && Directory.Exists(simulation.Folder) ? Directory.GetFiles(simulation.Folder, "*.njf").Length : 0, status = status, wrong = wrong, says = simulation.Says, replaces = replaces,
                }, true));
            }
            catch (Exception e)
            {
                status = e.Message;
                request.Answer(JsonUtility.ToJson(new Told { wrong = e.Message }), 400);
            }
        }

        static byte[] Png(RenderTexture of)
        {
            var copy = new Texture2D(of.width, of.height, TextureFormat.RGB24, false);
            RenderTexture.active = of;
            copy.ReadPixels(new Rect(0, 0, of.width, of.height), 0, 0);
            RenderTexture.active = null;
            byte[] png = copy.EncodeToPNG();
            Destroy(copy);
            return png;
        }

        /// <summary>What's in the window right now.</summary>
        IEnumerator Picture(Api.Request request)
        {
            yield return new WaitForEndOfFrame();
            var all = ScreenCapture.CaptureScreenshotAsTexture();
            request.Answer(all.EncodeToPNG(), "image/png");
            Destroy(all);
        }

        /// <summary>Does what a button says, and shows what went wrong instead of hiding it.</summary>
        public void Try(Action what)
        {
            try { what(); } catch (Exception e) { status = e.Message; }
        }

        void OnApplicationQuit()
        {
            previewer?.Stop();
            StopFilm();
            api?.Dispose();
            Save();
        }
    }
}
