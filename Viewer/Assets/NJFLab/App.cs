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
    public sealed partial class App : MonoBehaviour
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
            /// <summary>The last crash that was mentioned.</summary>
            public string crash = "";
            public float speed = 1;
            public List<Turned> dials = new();
        }
        /// <summary>Each explosion remembers its own look and camera, in a file with its frames.</summary>
        [Serializable] public sealed class Remembered { public Look look; public View view; }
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
            Dropped.Start();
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
            LookForCrash();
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
            LookForDrops();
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

        /// <summary>Does what a button says, and shows what went wrong instead of hiding it.</summary>
        /// <summary>One section of the guide, or the titles of all of them.</summary>
        public string HelpOn(string section)
        {
            string[] all = ((TextAsset)assets.LoadAsset("assets/njflab/guide.md")).text.Replace("\r", "").Split(new[] { "\n# " }, StringSplitOptions.None);
            static string Title(string part) => part.Split('\n')[0].TrimStart('#', ' ');
            return all.FirstOrDefault(p => Title(p).Equals(section, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault(p => Title(p).Contains(section, StringComparison.OrdinalIgnoreCase)) ?? "There are: " + string.Join("; ", all.Select(Title));
        }

        public void Try(Action what)
        {
            try { what(); } catch (Exception e) { status = e.Message; }
        }

        void OnApplicationQuit()
        {
            Dropped.Stop();
            previewer?.Stop();
            StopFilm();
            api?.Dispose();
            Save();
        }
    }
}
