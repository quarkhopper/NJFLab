using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace NJFLab.Viewer
{
    /// <summary>The window of the app: puts what App knows in the layout (App.uxml), and passes on what's clicked.</summary>
    public sealed class AppScreen : IDisposable
    {
        readonly App app;
        readonly GameObject made;
        readonly VisualElement all;
        readonly PanelSettings panel;
        readonly Image view;
        readonly Label help, progress, says, time;
        readonly Button play, start, film;
        readonly SliderInt frames;
        readonly DropdownField scene, speed;
        readonly ScrollView dials;
        readonly ListView runs;
        readonly List<Action> sync = new();
        string[] listed;
        static readonly float[] Speeds = { 0.05f, 0.1f, 0.25f, 0.5f, 1 };
        static readonly (string Name, int Wide, int High)[] Sizes = { ("Full HD (1920 x 1080)", 1920, 1080), ("4K (3840 x 2160)", 3840, 2160), ("Square (1080 x 1080)", 1080, 1080), ("Phone (1080 x 1920)", 1080, 1920), ("Small (1280 x 720)", 1280, 720) };
        static readonly (string Name, float Speed)[] FilmSpeeds = { ("Real speed", 1), ("Half speed", 0.5f), ("Quarter speed", 0.25f) };
        readonly Label becomes, filmText;
        readonly VisualElement guide;

        public AppScreen(App app, Func<string, Object> asset)
        {
            this.app = app;
            made = new GameObject("Screen");
            made.SetActive(false);
            var document = made.AddComponent<UIDocument>();
            document.panelSettings = (PanelSettings)asset("App.asset");
            panel = document.panelSettings;
            document.visualTreeAsset = (VisualTreeAsset)asset("App.uxml");
            made.SetActive(true);
            all = document.rootVisualElement;
            all.style.flexGrow = 1;
            T Get<T>(string name) where T : VisualElement => all.Q<T>(name) ?? throw new InvalidOperationException($"App.uxml has no {typeof(T).Name} called {name}");
            view = new Image { scaleMode = ScaleMode.ScaleToFit, focusable = true };
            view.AddToClassList("picture");
            Get<VisualElement>("view").Add(view);
            (help, progress, says, time) = (Get<Label>("help"), Get<Label>("progress"), Get<Label>("says"), Get<Label>("time"));
            (play, start, film) = (Get<Button>("play"), Get<Button>("start"), Get<Button>("film"));
            (frames, scene, speed, dials, runs) = (Get<SliderInt>("frames"), Get<DropdownField>("scene"), Get<DropdownField>("speed"), Get<ScrollView>("dials"), Get<ListView>("runs"));

            play.clicked += () => app.Play(!app.state.playing);
            start.clicked += () => app.Try(() => { if (app.simulation.Running) app.simulation.Stop(); else app.StartScene(); });
            film.clicked += () => app.Try(() => { if (app.Filming) app.StopFilm(); else app.Film(Size.Wide, Size.High, FilmSpeed, show: true); });
            // The button gets an icon: an arrow that goes down in to a tray
            (becomes, filmText) = (Get<Label>("becomes"), new Label());
            film.text = "";
            var icon = new VisualElement { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("icon");
            icon.generateVisualContent += drawing =>
            {
                var pen = drawing.painter2D;
                (pen.lineWidth, pen.strokeColor, pen.lineCap, pen.lineJoin) = (2, film.resolvedStyle.color, LineCap.Round, LineJoin.Round);
                foreach (var line in new[] { new Vector2[] { new(8, 1), new(8, 10) }, new Vector2[] { new(4, 6.5f), new(8, 10.5f), new(12, 6.5f) }, new Vector2[] { new(1, 11), new(1, 15), new(15, 15), new(15, 11) } })
                {
                    pen.BeginPath();
                    pen.MoveTo(line[0]);
                    foreach (var at in line.Skip(1)) pen.LineTo(at);
                    pen.Stroke();
                }
            };
            filmText.pickingMode = PickingMode.Ignore;
            film.Add(icon); film.Add(filmText);
            DropdownField sizes = Get<DropdownField>("size"), slow = Get<DropdownField>("filmspeed");
            (sizes.choices, slow.choices) = (Sizes.Select(z => z.Name).ToList(), FilmSpeeds.Select(z => z.Name).ToList());
            sizes.RegisterValueChangedCallback(_ => app.state.filmSize = Mathf.Max(0, sizes.index));
            slow.RegisterValueChangedCallback(_ => app.state.filmSpeed = Mathf.Max(0, slow.index));
            sync.Add(() => { sizes.SetValueWithoutNotify(Size.Name); slow.SetValueWithoutNotify(FilmSpeeds[Mathf.Clamp(app.state.filmSpeed, 0, FilmSpeeds.Length - 1)].Name); });

            guide = Get<ScrollView>("guide");
            foreach (string line in ((TextAsset)asset("Guide.md")).text.Split('\n').Select(l => l.Trim()).Where(l => l != ""))
            {
                bool title = line.StartsWith("# ", StringComparison.Ordinal);
                var words = new Label(System.Text.RegularExpressions.Regex.Replace(title ? line[2..] : line.StartsWith("- ", StringComparison.Ordinal) ? "\u2022  " + line[2..] : line, @"\*\*(.+?)\*\*", "<b>$1</b>"));
                if (title) words.AddToClassList("title");
                guide.Add(words);
            }
            void Guide() => guide.ToggleInClassList("open");
            Get<Button>("open").clicked += Guide;
            all.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.F1) Guide(); else if (e.keyCode == KeyCode.Escape) guide.RemoveFromClassList("open"); }, TrickleDown.TrickleDown);
            all.focusable = true;
            all.Focus(); // so F1 works before anything is clicked

            Explain(start, "Calculates a new explosion with these dials. The frames show up while they're made. Press it again to stop");
            Explain(runs, "All explosions you've calculated, the newest first. Click one to open it");
            Explain(play, "Plays or pauses. Space does the same after you click in the picture");
            Explain(frames, "Drag to any moment. The left and right arrows go one frame at a time after you click in the picture");
            Explain(speed, "How fast it plays here. The video has its own speed, under Export video");
            Explain(view, "Drag to go around the explosion, scroll to get closer, and drag with the right button to look higher or lower");
            Explain(Get<VisualElement>("exportsize"), "How large the video is, in pixels. 4K takes longer to make");
            Explain(Get<VisualElement>("exportspeed"), "Slow motion shows the same frames for longer. Calculate with more frames per second if it looks choppy");
            Explain(film, "Films the whole explosion with this look and camera, and shows you the mp4 when it's done");
            Explain(Get<Button>("open"), "Explains how to make, play, change and export an explosion. F1 opens and closes it");
            frames.RegisterValueChangedCallback(e => { app.state.playing = false; app.Seek(e.newValue); });
            speed.choices = Speeds.Select(SpeedText).ToList();
            speed.RegisterValueChangedCallback(_ => { if (speed.index >= 0) app.state.speed = Speeds[speed.index]; });
            scene.RegisterValueChangedCallback(e => { app.state.scene = e.newValue; ShowDials(); });
            (runs.makeItem, runs.bindItem, runs.fixedItemHeight, runs.selectionType) = (() => new Label(), (e, n) => ((Label)e).text = RunText(app.runs[n]), 24, SelectionType.Single);
            runs.selectionChanged += _ => { if (runs.selectedIndex >= 0 && runs.selectedIndex < app.runs.Length && app.runs[runs.selectedIndex] != app.state.run) app.Try(() => app.Open(app.runs[runs.selectedIndex])); };

            var looks = Get<VisualElement>("looks");
            Look L() => app.look;
            void Shade(string label, string what, float low, float high, bool log, Func<float> get, Action<float> set) => Slide(looks, label, what, low, high, log, get, v => { set(v); app.LookChanged(); });
            Shade("Breading", "How much of the edge gets fine folds. The most violent places come first, and 1 is everywhere", 0, 1, false, () => L().breading, v => L().breading = v);
            Shade("Crispness", "How hard the explosion drives the breading. 1 is as hard as in the simulation, and more breaks it up in smaller folds", 0, 12, false, () => L().crisp, v => L().crisp = v);
            Shade("Crumb size", "How wide the widest folds of the breading are, in cells of the simulation", 2, 16, false, () => L().crumbs, v => L().crumbs = v);
            Shade("Looseness", "How far the breading can push the surface before it goes back", 0.5f, 6, false, () => L().loose, v => L().loose = v);
            Shade("Unevenness", "Gives the swirls more energy in some places and less in others. The patches travel with the fire", 0, 2, false, () => L().uneven, v => L().uneven = v);
            Shade("Bits (per m3)", "Flecks that move along inside the fire. Hot ones glow, and cooler ones are dark. 0 is none", 0, 100, false, () => L().bits, v => L().bits = v);
            Shade("Bit size (cm)", "How wide the smallest bits are. A few are up to 5 times as wide", 1, 15, false, () => L().fleck, v => L().fleck = v);
            Shade("Streaks (ms)", "How long the shutter is open. The longer, the longer the streaks that the bits draw", 0, 33, false, () => L().shutter, v => L().shutter = v);
            Shade("Exposure (K)", "The temperature that fills the picture. Higher shows more folds in bright fire", 900, 3000, false, () => L().white, v => L().white = v);
            Shade("Brightness", "Makes the finished picture lighter or darker. -1 is half as bright", -4, 4, false, () => L().exposure, v => L().exposure = v);
            Shade("Sky", "How bright the sky is. It also lights the smoke and the ground", 0.1f, 20, true, () => L().sky, v => L().sky = v);
            Shade("Sun", "How bright the sun is. Fire brings its own light, so it's 0 there", 0, 10, false, () => L().sun, v => L().sun = v);
            Shade("Ground", "Part of the light that the ground gives back. Soil is 0.15, and pale dry ground 0.4", 0.02f, 0.9f, false, () => L().ground, v => L().ground = v);
            Shade("Smoke glow", "Part of the light that smoke gives back. More shows more of its folds, and makes it grayer", 0, 0.9f, false, () => L().gives, v => L().gives = v);
            Shade("Clear air (m)", "How far you can see through the haze. Less makes the air around the fire light up", 200, 50000, true, () => L().sees, v => L().sees = v);

            var cameras = Get<VisualElement>("cameras");
            View V() => app.view;
            void Camera(string label, string what, float low, float high, bool log, Func<float> get, Action<float> set) => Slide(cameras, label, what, low, high, log, get, v => { set(v); app.ViewChanged(); });
            Camera("Distance (m)", "How far away the camera is. You can also scroll in the picture", 1, 1000, true, () => V().distance, v => V().distance = v);
            Camera("Around (deg)", "Where around the explosion the camera is. You can also drag the picture", -180, 180, false, () => Mathf.DeltaAngle(0, V().turn * Mathf.Rad2Deg), v => V().turn = v * Mathf.Deg2Rad);
            Camera("Height (m)", "How high the camera is. You can also drag the picture up and down", 0.2f, 500, true, () => V().from, v => V().from = v);
            Camera("Looks at (m)", "How high up the camera looks. You can also drag with the right button", 0, 200, false, () => V().aim, v => V().aim = v);
            Steer();
            ShowScenes();
        }

        (string Name, int Wide, int High) Size => Sizes[Mathf.Clamp(app.state.filmSize, 0, Sizes.Length - 1)];
        float FilmSpeed => FilmSpeeds[Mathf.Clamp(app.state.filmSpeed, 0, FilmSpeeds.Length - 1)].Speed;
        static string SpeedText(float speed) => speed.ToString("0.##", CultureInfo.InvariantCulture) + "x";

        /// <summary>room/run-20270101-152024-17756 becomes: room, 1 Jan 15:20</summary>
        static string RunText(string run)
        {
            string[] parts = run.Split('/');
            string stamp = parts[1].Length >= 19 ? parts[1].Substring(4, 15) : "";
            bool dated = DateTime.TryParseExact(stamp, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at);
            return $"{parts[0]}, {(dated ? at.ToString("d MMM HH:mm", CultureInfo.InvariantCulture) : parts[1])}{(parts[1].Contains("-detail") ? ", second pass" : "")}";
        }

        static string Words(string name) => char.ToUpperInvariant(name[0]) + string.Concat(name.Skip(1).Select(c => char.IsUpper(c) ? " " + char.ToLowerInvariant(c) : c.ToString()));

        void Explain(VisualElement row, string what)
        {
            row.RegisterCallback<PointerEnterEvent>(_ => help.text = what);
            row.RegisterCallback<PointerLeaveEvent>(_ => { if (help.text == what) help.text = ""; });
        }

        /// <summary>A slider with its number next to it, that can also be typed.</summary>
        void Slide(VisualElement to, string label, string what, float low, float high, bool log, Func<float> get, Action<float> set)
        {
            float At(float v) => log ? Mathf.Log(Mathf.Max(v, low) / low) / Mathf.Log(high / low) : (v - low) / (high - low);
            float Of(float at) => log ? low * Mathf.Pow(high / low, at) : low + at * (high - low);
            static float Round(float v) => v == 0 ? 0 : (float)Math.Round(v, Mathf.Clamp(2 - Mathf.FloorToInt(Mathf.Log10(Mathf.Abs(v))), 0, 5));
            var row = new VisualElement();
            row.AddToClassList("row");
            var name = new Label(label);
            var slider = new Slider(0, 1);
            var number = new FloatField { isDelayed = true };
            row.Add(name); row.Add(slider); row.Add(number);
            to.Add(row);
            Explain(row, what);
            slider.RegisterValueChangedCallback(e => set(Round(Of(e.newValue))));
            number.RegisterValueChangedCallback(e => { if (float.IsFinite(e.newValue)) set(Mathf.Clamp(e.newValue, low, high)); });
            sync.Add(() =>
            {
                float v = get();
                slider.SetValueWithoutNotify(Mathf.Clamp01(At(v)));
                if (!Typing(number)) number.SetValueWithoutNotify(Round(v));
            });
        }

        static bool Typing(VisualElement field) => field.panel?.focusController.focusedElement is VisualElement at && (at == field || field.Contains(at));

        /// <summary>Dragging and scrolling in the picture moves the camera.</summary>
        void Steer()
        {
            view.RegisterCallback<PointerDownEvent>(e => { view.CapturePointer(e.pointerId); view.Focus(); });
            view.RegisterCallback<PointerUpEvent>(e => view.ReleasePointer(e.pointerId));
            view.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!view.HasPointerCapture(e.pointerId)) return;
                var v = app.view;
                if ((e.pressedButtons & 2) != 0) v.aim = Mathf.Max(0, v.aim + e.deltaPosition.y * v.distance * 0.001f);
                else
                {
                    v.turn -= e.deltaPosition.x * 0.005f;
                    v.from = Mathf.Max(0.2f, v.from + e.deltaPosition.y * v.distance * 0.003f);
                }
                app.ViewChanged();
            });
            view.RegisterCallback<WheelEvent>(e => { app.view.distance = Mathf.Clamp(app.view.distance * Mathf.Pow(1.1f, Mathf.Clamp(e.delta.y, -3, 3)), 1, 1000); app.ViewChanged(); e.StopPropagation(); });
            view.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Space) app.Play(!app.state.playing);
                else if (e.keyCode is KeyCode.LeftArrow or KeyCode.RightArrow) { app.state.playing = false; app.Seek(app.state.frame + (e.keyCode == KeyCode.LeftArrow ? -1 : 1)); }
                else return;
                e.StopPropagation();
            });
        }

        public void ShowScenes()
        {
            scene.choices = app.scenes.scenes.Select(s => s.name).ToList();
            scene.SetValueWithoutNotify(app.state.scene);
            ShowDials();
        }

        void ShowDials()
        {
            dials.Clear();
            var at = app.scenes.scenes.FirstOrDefault(s => s.name == app.state.scene);
            if (at == null) return;
            Explain(scene, at.what);
            foreach (var dial in at.dials)
            {
                double? Mine() => app.state.dials.LastOrDefault(t => t.scene == at.name && t.name == dial.name)?.value;
                var row = new VisualElement();
                row.AddToClassList("row");
                var number = new DoubleField { isDelayed = true };
                number.SetValueWithoutNotify(Mine() ?? dial.value);
                number.EnableInClassList("turned", Mine() != null);
                number.RegisterValueChangedCallback(e =>
                {
                    app.Turn(at.name, dial.name, e.newValue == dial.value || !double.IsFinite(e.newValue) ? null : e.newValue);
                    number.SetValueWithoutNotify(Mine() ?? dial.value);
                    number.EnableInClassList("turned", Mine() != null);
                });
                row.Add(new Label(Words(dial.name) + (dial.unit == "" ? "" : $" ({dial.unit})")));
                row.Add(number);
                dials.Add(row);
                Explain(row, $"{char.ToUpperInvariant(dial.what[0])}{dial.what[1..]}. The standard is {dial.value.ToString(CultureInfo.InvariantCulture)}");
            }
        }

        /// <summary>In pixels.</summary>
        public Vector2Int ViewSize
        {
            get
            {
                var space = view.contentRect;
                float scale = view.scaledPixelsPerPoint;
                return float.IsNaN(space.width) ? default : new Vector2Int((int)(space.width * scale) / 2 * 2, (int)(space.height * scale) / 2 * 2);
            }
        }

        public void Show(Texture picture) { if (view.image != picture) view.image = picture; }

        public void Update()
        {
            // As large as everything else in Windows, and smaller if it wouldn't fit in the window
            float scale = Mathf.Max(0.5f, Mathf.Min(Screen.dpi / 96, Mathf.Min(Screen.width / 1200f, Screen.height / 720f)));
            if (panel.scale != scale) panel.scale = scale;
            foreach (var each in sync) each();
            bool busy = app.simulation.Running;
            play.text = app.state.playing ? "Pause" : "Play";
            start.text = busy ? "Stop" : "Start";
            filmText.text = app.Filming ? "Stop the export" : "Export mp4";
            if (app.Frames > 1) becomes.text = string.Format(CultureInfo.InvariantCulture, "{0:0.0} seconds, {1} frames per second", app.Length / FilmSpeed, app.FilmRate(FilmSpeed));
            frames.SetValueWithoutNotify(app.state.frame); // before its end moves, or it thinks that you moved it
            (frames.lowValue, frames.highValue) = (0, Mathf.Max(app.Frames - 1, 1));
            speed.SetValueWithoutNotify(SpeedText(app.state.speed));
            string waits = app.Drawn < app.Frames && app.state.playing && !app.Filming ? $"   Drawing {app.Drawn} of {app.Frames}" : "";
            time.text = string.Format(CultureInfo.InvariantCulture, "{0:0.00} of {1:0.00} s{2}", app.Time, app.Length, waits);
            if (Mathf.FloorToInt(Time.unscaledTime) != second)
            {
                second = Mathf.FloorToInt(Time.unscaledTime);
                var calculating = app.simulation;
                int done = calculating.Folder != "" && System.IO.Directory.Exists(calculating.Folder) ? System.IO.Directory.GetFiles(calculating.Folder, "*.njf").Length : 0;
                progress.text = busy ? (calculating.Expected > 1 ? $"Calculating: {done} of about {calculating.Expected} frames" : "Calculating") : "";
                says.text = busy ? "" : string.Join("\n", calculating.Says.Split('\n').Skip(1).Where(l => !l.StartsWith("Film", StringComparison.Ordinal) && !l.Contains(" frames in ")));
            }
            if (help.text == "" || help.text == lastStatus) help.text = lastStatus = app.status != "" ? app.status : "Point at anything to see what it does";
            if (!ReferenceEquals(listed, app.runs) && (listed == null || !listed.SequenceEqual(app.runs))) { runs.itemsSource = app.runs; runs.Rebuild(); }
            listed = app.runs;
            int open = Array.IndexOf(app.runs, app.state.run);
            if (runs.selectedIndex != open) runs.SetSelectionWithoutNotify(open < 0 ? Array.Empty<int>() : new[] { open });
        }
        int second = -1;
        string lastStatus = "";

        public void Dispose() => Object.DestroyImmediate(made);
    }
}
