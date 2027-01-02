using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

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
            public string run = "", scene = "fireball", calculating = "";
            public int frame, process, expected, filmSize, filmSpeed;
            public bool playing = true, sized;
            public float speed = 1;
            public List<Turned> dials = new();
        }
        /// <summary>Each explosion remembers its own look and camera, in a file with its frames.</summary>
        [Serializable] public sealed class Remembered { public Look look; public View view; }
        [Serializable] sealed class Asked { public string run, scene; public int frame = -1, playing = -1, width = 1920, height = 1080; public float speed = -1, x, y, toX = -1, toY = -1, scroll; public List<Turned> dials = new(); }
        [Serializable]
        sealed class Told
        {
            public State state; public Look look; public View view;
            public int frames, drawn, done; public double time; public bool calculating, ready; public string status, wrong, says;
        }

        const long Room = 3L << 30; // for finished pictures, on the graphics card

        public State state = new();
        public Look look = new();
        public View view = new();
        public SceneList scenes = new();
        public Simulation simulation;
        public string[] runs = Array.Empty<string>();
        public string status = "";
        public int Frames => stage?.player.Count ?? 0;
        public double Time => state.frame < Frames ? stage.player.Times[state.frame] : 0;
        public double Length => Frames > 0 ? stage.player.Length : 0;
        public int Drawn => pictures.Count;
        public bool Filming => film != null;

        string root, wrong = "";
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

        string RunsFolder => Path.Combine(root, "Runs");
        string StateFile => Path.Combine(RunsFolder, "app.json");
        string OpenFolder => Path.Combine(RunsFolder, state.run);
        bool Moving => UnityEngine.Time.unscaledTime - moved < 0.25f;

        void Start()
        {
            for (var folder = new DirectoryInfo(Application.dataPath); folder != null && root == null; folder = folder.Parent)
                if (File.Exists(Path.Combine(folder.FullName, "NJFLab.slnx"))) root = folder.FullName;
            if (root == null) throw new InvalidOperationException("The app has to be in the folder of NJFLab");
            Application.logMessageReceived += (what, _, kind) => { if (kind is LogType.Exception or LogType.Error) status = wrong = what; };
            QualitySettings.vSyncCount = 1;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus; // for POST /click
            simulation = new Simulation(root);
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
            string was = state.run;
            int frame = state.frame;
            if (was != "" && Directory.Exists(OpenFolder) && Directory.EnumerateFiles(OpenFolder, "*.njf").Any()) { Open(was); Seek(frame); }
            else if (runs.Length > 0) Open(runs[0]);
        }

        public void FindRuns()
        {
            looked = UnityEngine.Time.unscaledTime;
            runs = !Directory.Exists(RunsFolder) ? Array.Empty<string>() : Directory.GetDirectories(RunsFolder).SelectMany(Directory.GetDirectories)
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
            stage.player.Open(folder);
            reading.Clear();
            (state.run, state.frame, clock) = (run, 0, 0);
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

        public void LookChanged() => (lookChanged, unsaved, autoLook) = (true, true, false);
        public void ViewChanged() => (viewChanged, unsaved, autoView) = (true, true, false);
        public void Play(bool on) { state.playing = on; if (on && state.frame >= Frames - 1 && !simulation.Running) Seek(0); }
        public void Seek(int frame)
        {
            state.frame = Mathf.Clamp(frame, 0, Mathf.Max(Frames - 1, 0));
            clock = Time;
        }

        public void StartScene()
        {
            var scene = scenes.scenes.FirstOrDefault(s => s.name == state.scene) ?? throw new ArgumentException($"There's no scene called {state.scene}");
            simulation.Start(scene, state.dials);
            (state.calculating, state.process, state.expected) = (simulation.Folder, simulation.Id, simulation.Expected);
            status = exported = "";
            Save();
        }

        /// <summary>Turns a dial of a scene. Null puts it back to the standard.</summary>
        public void Turn(string scene, string dial, double? value)
        {
            state.dials.RemoveAll(t => t.scene == scene && t.name == dial);
            if (value is { } to) state.dials.Add(new Turned { scene = scene, name = dial, value = to });
        }

        void Save()
        {
            Directory.CreateDirectory(RunsFolder);
            File.WriteAllText(StateFile, JsonUtility.ToJson(state, true));
            if (unsaved && state.run != "" && Directory.Exists(OpenFolder))
                File.WriteAllText(Path.Combine(OpenFolder, "app.json"), JsonUtility.ToJson(new Remembered { look = look, view = view }, true));
            unsaved = false;
        }

        void Update()
        {
            if (stage == null) return;
            if (describing is { IsCompleted: true })
            {
                if (describing.IsFaulted) status = wrong = describing.Exception.InnerException.Message;
                else scenes = describing.Result;
                describing = null;
                screen.ShowScenes();
            }
            if (UnityEngine.Time.unscaledTime - looked > 1) LookForFrames();
            if (film == null) { Go(); Draw(); }
            screen.Update();
            while (api != null && api.Next(out var request)) Handle(request);
        }

        /// <summary>Frames of a run that's still being calculated come in one by one.</summary>
        void LookForFrames()
        {
            if (api == null)
                try { api = new Api(); } catch (Exception e) { status = $"Other programs can't steer this app yet: {e.Message}"; }
            FindRuns();
            if (unsaved && !Moving) Save();
            if (film != null || simulation.Folder == "") return;
            string run = Path.GetRelativePath(RunsFolder, simulation.Folder).Replace('\\', '/');
            if (!runs.Contains(run)) return;
            if (state.run != run && waitFor != run && simulation.Running) { waitFor = run; Open(run); state.playing = true; }
            else if (state.run == run) stage.player.Open(simulation.Folder, more: true);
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
            if (Frames == 0 || now.x < 16 || now.y < 16) return;
            if (now != size) { size = now; Forget(); }
            if (lookChanged) { stage.Set(look); Forget(); }
            if (viewChanged) { stage.Set(view); Forget(); moved = UnityEngine.Time.unscaledTime; }
            lookChanged = viewChanged = false;
            var player = stage.player;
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

        /// <param name="show">Shows the mp4 in its folder when it's done.</param>
        public void Film(int width = 1920, int height = 1080, float speed = 1, bool show = false)
        {
            if (film != null) throw new InvalidOperationException("A film is already being made");
            if (Frames < 2) throw new InvalidOperationException("There's nothing to film");
            if (!(speed is >= 0.05f and <= 1)) throw new ArgumentException("The speed of a film has to be from 0.05 to 1");
            if (width < 64 || height < 64 || width > 7680 || height > 4320 || width % 2 + height % 2 > 0) throw new ArgumentException("The width and the height have to be even, and at most 7680 x 4320");
            film = StartCoroutine(MakeFilm(new Vector2Int(width, height), speed, show));
        }

        /// <summary>How many frames a film shows each second.</summary>
        public int FilmRate(float speed) => Math.Max(1, (int)Math.Round((Frames - 1) / Length * speed));

        string exported = ""; // what it says until another explosion opens
        Mp4 video;
        Texture2D page;
        IEnumerator MakeFilm(Vector2Int of, float speed, bool show)
        {
            string file = Path.Combine(OpenFolder, "film-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".mp4");
            stage.Set(look);
            stage.Set(view);
            stage.player.Open(OpenFolder);
            reading.Clear();
            page = new Texture2D(of.x, of.y, TextureFormat.BGRA32, false);
            video = new Mp4(file, of.x, of.y, FilmRate(speed), Math.Clamp(24.0 * of.x * of.y / (1920 * 1080), 12, 80));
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
                status = $"Exporting the mp4: {n + 1} of {all}";
                yield return null;
                screen.Show(null);
                RenderTexture.ReleaseTemporary(made);
            }
            StopFilm();
            status = exported = $"The mp4 is ready: {file}";
            if (show) System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{Path.GetFullPath(file)}\"");
        }

        public void StopFilm()
        {
            if (film != null) StopCoroutine(film);
            film = null;
            video?.Dispose();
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
                if (body != "") JsonUtility.FromJsonOverwrite(body, asked);
                switch (request.what)
                {
                    case "GET /state": break;
                    case "GET /scenes": request.Answer(JsonUtility.ToJson(scenes, true)); return;
                    case "GET /runs": request.Answer("[" + string.Join(",", runs.Select(r => $"\"{r}\"")) + "]"); return;
                    case "GET /view": request.Answer(Png(pictures.TryGetValue(state.frame, out var now) ? now : throw new InvalidOperationException("It's still being drawn")), "image/png"); return;
                    case "GET /picture": StartCoroutine(Picture(request)); return;
                    case "POST /open": FindRuns(); Open(asked.run ?? throw new ArgumentException("Which run?")); break;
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
                            screen.ShowScenes();
                        }
                        if (request.what == "POST /run") StartScene();
                        break;
                    case "POST /stop": simulation.Stop(); break;
                    case "POST /click": StartCoroutine(Click(asked)); break;
                    case "POST /film": Film(asked.width, asked.height, asked.speed > 0 ? asked.speed : 1); break;
                    case "POST /refresh": Refresh(); break;
                    case "POST /quit": request.Answer("{}"); Application.Quit(); return;
                    default: request.Answer("{\"wrong\":\"GET state, scenes, runs, picture (the window) or view (only the explosion). POST open, play, look, view, dials, run, stop, click, film, refresh or quit\"}", 404); return;
                }
                request.Answer(JsonUtility.ToJson(new Told
                {
                    state = state, look = look, view = view, frames = Frames, drawn = Drawn, time = Time, calculating = simulation.Running, ready = fresh,
                    done = simulation.Folder != "" && Directory.Exists(simulation.Folder) ? Directory.GetFiles(simulation.Folder, "*.njf").Length : 0, status = status, wrong = wrong, says = simulation.Says,
                }, true));
            }
            catch (Exception e)
            {
                status = e.Message;
                request.Answer(JsonUtility.ToJson(new Told { wrong = e.Message }), 400);
            }
        }

        /// <summary>Clicks in the window, or drags from one place to another, without the real mouse. In pixels of GET /picture.</summary>
        static IEnumerator Click(Asked at)
        {
            var mouse = Mouse.current ?? InputSystem.AddDevice<Mouse>();
            Vector2 from = new(at.x, Screen.height - at.y), to = at.toX < 0 ? from : new Vector2(at.toX, Screen.height - at.toY), was = from;
            for (int n = 0; n <= 12; n++) // there, press, drag, let go
            {
                var now = Vector2.Lerp(from, to, (n - 2) / 8f);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = now, delta = now - was, scroll = new Vector2(0, n == 1 ? at.scroll : 0) }
                    .WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left, at.scroll == 0 && n is > 1 and < 11));
                was = now;
                yield return null;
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
            StopFilm();
            api?.Dispose();
            Save();
        }
    }
}
