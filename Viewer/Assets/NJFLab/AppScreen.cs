using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
        readonly VisualElement all, inspector, guide, works, start, details, filmSettings;
        readonly PanelSettings panel;
        readonly Image view;
        readonly Schematic schematic = new();
        readonly Label legend, help, progress, time, title, empty, cost, noThings;
        readonly Button play, render;
        readonly DropdownField exact;
        readonly Button[] tabs, adds;
        readonly SliderInt frames;
        readonly DropdownField speed;
        readonly ScrollView dials;
        readonly ListView things, runs, projects;
        readonly List<Action> sync = new(), inspect = new(), turned = new();
        Action lockUp;
        static readonly float[] Speeds = { 0.05f, 0.1f, 0.25f, 0.5f, 1 };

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
            schematic.AddToClassList("schematic");
            Get<VisualElement>("view").Insert(0, view);
            Get<VisualElement>("view").Insert(1, schematic);
            (help, progress, time, title, empty, cost, noThings) = (Get<Label>("help"), Get<Label>("progress"), Get<Label>("time"), Get<Label>("title"), Get<Label>("empty"), Get<Label>("cost"), Get<Label>("nothings"));
            (bar, filled, left) = (Get<VisualElement>("bar"), Get<VisualElement>("filled"), Get<Label>("timeleft"));
            Explain(bar, "How far it is. The time left is a guess from how fast the last frames came in, so it can still go up or down. While it simulates, the film that comes after it is counted separately");
            empty.pickingMode = PickingMode.Ignore;
            (play, render, exact, legend) = (Get<Button>("play"), Get<Button>("render"), Get<DropdownField>("exact"), Get<Label>("legend"));
            legend.pickingMode = PickingMode.Ignore;
            string Hex(Color of) => ColorUtility.ToHtmlStringRGB(of);
            legend.text = $"<color=#{Hex(Forces.Calm)}>Gray</color> to <color=#{Hex(Forces.Strained)}>yellow</color> to <color=#{Hex(Forces.Cracks)}>red</color>: how hard a wall is pulled. Red is cracking\n<color=#{Hex(Forces.Loose)}>Blue-gray</color>: loose\n<color=#{Hex(Forces.Push)}>Orange</color>: how hard the air pushes on it\n<color=#{Hex(Forces.Wind)}>Light blue</color>: wind";
            (tabs, adds) = (new[] { Get<Button>("tab0"), Get<Button>("tab1"), Get<Button>("tab2"), Get<Button>("tab3") }, new[] { Get<Button>("addbomb"), Get<Button>("addbox"), Get<Button>("addlight") });
            (frames, speed, dials, things, runs, projects) = (Get<SliderInt>("frames"), Get<DropdownField>("speed"), Get<ScrollView>("dials"), Get<ListView>("things"), Get<ListView>("runs"), Get<ListView>("projects"));
            works = Get<VisualElement>("works");
            (inspector, guide, start, details, filmSettings) = (Get<VisualElement>("inspector"), Get<VisualElement>("guide"), Get<VisualElement>("start"), Get<VisualElement>("details"), Get<VisualElement>("filmsettings"));

            // While a film is rendered only Stop, Help, the progress and a few things under File work
            var off = new[] { "edit", "add", "show", "steps", "filmsettings", "left", "tabs", "timeline", "start", "details", "right" }.Select(Get<VisualElement>).ToArray();
            lockUp = () =>
            {
                foreach (var each in off) each.SetEnabled(!app.Rendering);
                view.pickingMode = app.Rendering ? PickingMode.Ignore : PickingMode.Position;
            };
            Menus(Get<Button>);
            adds[0].clicked += () => app.Try(() => app.Add(Thing.Bomb));
            adds[1].clicked += () => app.Try(() => app.Add(Thing.Box));
            adds[2].clicked += () => app.Try(() => app.Add(Thing.Light));
            Explain(adds[2], "Puts a light in the scene, that lights up the ground, walls, smoke and dust. Changing it never needs a new calculation");
            var through = Get<Button>("through");
            through.clicked += () => app.Try(() => { Over(null); if (app.state.tab != 0) { app.ShowTab(0); app.LookThrough(true); } else app.LookThrough(!app.state.through); });
            sync.Add(() => { through.EnableInClassList("on", app.project != null && app.state.tab == 0 && app.state.through); through.SetEnabled(app.project != null && !app.Rendering); });
            Explain(through, "Shows the scene through the camera of the film. Then moving around moves that camera too. Off, you look around freely and see the camera in the scene");
            Details(Get<TextField>("projectname"), Get<TextField>("notes"), Get<Label>("about"), Get<Button>("copyproject"), Get<Button>("closedetails"));
            var preview = Get<Button>("preview");
            preview.clicked += () => app.Try(() => app.SetPreview(!app.state.preview));
            sync.Add(() => { preview.EnableInClassList("on", app.state.preview); preview.SetEnabled(app.project != null && !app.Rendering); });
            Explain(preview, "Shows a quick, coarse explosion in the Scene tab, at the moment you choose at the bottom. It follows every change, but leaves out the fine detail");
            render.clicked += () => app.Try(() => { if (app.Busy) app.Stop(); else app.Run(); });
            var outdated = Get<Label>("outdated");
            sync.Add(() => { string why = app.Outdated(); outdated.text = why; outdated.style.display = why != "" ? DisplayStyle.Flex : DisplayStyle.None; });
            var warn = Get<VisualElement>("warn");
            sync.Add(() => { warn.EnableInClassList("open", app.replaces != ""); if (app.replaces != "") Get<Label>("warntext").text = app.replaces; });
            Get<Button>("warndelete").clicked += () => app.Try(() => app.Run("delete"));
            Get<Button>("warnkeep").clicked += () => app.Try(() => app.Run("keep"));
            Get<Button>("warncancel").clicked += () => app.replaces = "";
            var (tell, words) = (Get<VisualElement>("tell"), Get<TextField>("tellwords"));
            Get<Button>("tellcancel").clicked += () => tell.RemoveFromClassList("open");
            Get<Button>("tellsave").clicked += () => app.Try(() => { if (app.ExportReport(null, words.value)) { words.value = ""; tell.RemoveFromClassList("open"); } });
            Files(Get<VisualElement>("found"), Get<Label>("foundtext"), Get<ScrollView>("foundlist"), Get<Button>("foundadd"), Get<Button>("foundcancel"));
            exact.choices = Project.Levels.Select(l => l.Name).ToList();
            exact.RegisterValueChangedCallback(_ => { if (exact.index >= 0) app.Try(() => app.SetExact(exact.index)); });
            sync.Add(() => { int level = app.project?.exact ?? 0; if (exact.index != level) exact.SetValueWithoutNotify(exact.choices[level]); });
            for (int n = 0; n < tabs.Length; n++) { int to = n; tabs[n].clicked += () => { Over(null); app.ShowTab(to); }; }
            Explain(adds[0], "Puts a bomb in the scene, in the middle of the view");
            Explain(adds[1], "Puts a box in the scene, that can't move or break. Make it flat for a wall or a roof");
            Explain(render, "Does the steps that are on under Steps. What was already made and still fits is used again. While it works, this stops it");
            Explain(exact, "How exact it gets calculated. It sets the cells, the fuel particles and the time steps, and keeps those right when a bomb gets larger. 100 kg next to a house takes about 4 s (Sketch), 11 s (Draft), 75 s (Proof) or 6 minutes (Final) for half a second of explosion");
            Explain(tabs[0], "Where you place things. Click one to select it, drag to move it, and hold Shift to move it up or down. Right-click for more");
            Explain(tabs[1], "The explosion as it's calculated, with the look you choose on the right");
            Explain(tabs[3], "Only the structure and the forces on it, without fire, smoke or effects. It's there right away, so use it to check what happens");
            Explain(tabs[2], "The finished film. This is exactly what you export");

            // The film
            var seconds = Get<FloatField>("seconds");
            DropdownField slow = Get<DropdownField>("filmspeed"), size = Get<DropdownField>("filmsize");
            (slow.choices, size.choices) = (Project.Speeds.Select(z => z.Name).ToList(), Project.Sizes.Select(z => z.Name).ToList());
            seconds.RegisterValueChangedCallback(e => { if (e.newValue is >= 0.1f and <= 120) app.Try(() => app.Edit(() => app.project.seconds = e.newValue)); });
            slow.RegisterValueChangedCallback(_ => { if (slow.index >= 0) app.Try(() => app.Edit(() => app.project.speed = slow.index)); });
            size.RegisterValueChangedCallback(_ => { if (size.index >= 0) app.Try(() => app.Edit(() => app.project.size = size.index)); });
            sync.Add(() =>
            {
                filmSettings.style.display = app.project == null ? DisplayStyle.None : DisplayStyle.Flex;
                if (app.project is not { } p) return;
                if (!Typing(seconds)) seconds.SetValueWithoutNotify(p.seconds);
                slow.SetValueWithoutNotify(Project.Speeds[Mathf.Clamp(p.speed, 0, Project.Speeds.Length - 1)].Name);
                size.SetValueWithoutNotify(p.Size.Name);
            });
            Explain(seconds, "How long the finished film takes, in seconds");
            Explain(slow, "Slow motion calculates more frames of less time, so it stays smooth");
            Explain(size, "How large the film is, in pixels");

            // Playing
            play.clicked += () => app.Play(!app.state.playing);
            frames.RegisterValueChangedCallback(e => { app.state.playing = false; app.Seek(e.newValue); });
            speed.choices = Speeds.Select(SpeedText).ToList();
            speed.RegisterValueChangedCallback(_ => { if (speed.index >= 0) app.state.speed = Speeds[speed.index]; });
            Explain(play, "Plays or pauses. Space does the same");
            Explain(frames, "Drag to any moment. The left and right arrows go one frame at a time");
            Explain(speed, "How fast it plays here. This doesn't change the film");

            // Lists
            (things.makeItem, things.bindItem, things.fixedItemHeight, things.selectionType) = (() => new Label(), (e, n) => { var t = (Thing)things.itemsSource[n]; ((Label)e).text = (t.IsBomb ? "\u25cf  " : t.IsBox || t.IsModel ? "\u25a0  " : t.IsLight ? "\u25cb  " : "\u25ba  ") + t.name; }, 18, SelectionType.Single);
            things.selectionChanged += _ => { if (things.selectedItem is Thing t) app.selected = t; };
            things.RegisterCallback<PointerDownEvent>(e => { if (e.button == 1 && app.selected != null) Around(app.selected, e.position); }, TrickleDown.TrickleDown);
            (runs.makeItem, runs.bindItem, runs.fixedItemHeight) = (() => new Label(), (e, n) => ((Label)e).text = RunText((string)runs.itemsSource[n]), 18);
            runs.selectionChanged += _ => { if (runs.selectedItem is string run) { runs.ClearSelection(); app.Try(() => { app.OpenOld(run); Over(null); }); } };
            (projects.makeItem, projects.bindItem, projects.fixedItemHeight) = (() => new Label(), (e, n) => ((Label)e).text = (string)projects.itemsSource[n], 18);
            projects.selectionChanged += _ => { if (projects.selectedItem is string name) { projects.ClearSelection(); app.Try(() => { app.OpenProject(name, false); Over(null); }); } };
            var newName = Get<TextField>("newname");
            void Make() => app.Try(() =>
            {
                if (app.Projects.Contains(newName.value.Trim(), StringComparer.OrdinalIgnoreCase)) throw new ArgumentException($"There already is a project called {newName.value.Trim()}");
                app.OpenProject(newName.value, true);
                newName.value = "";
                Over(null);
            });
            Get<Button>("make").clicked += Make;
            newName.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode is KeyCode.Return or KeyCode.KeypadEnter) Make(); }, TrickleDown.TrickleDown);
            Get<Button>("closestart").clicked += () => Over(null);
            Explain(things, "Everything in the scene. Click one to see its settings on the right");
            Explain(runs, "Explosions from before there were projects, and the test scenes. You can change their look, but not the scene");
            Explain(newName, "A project keeps the scene, the settings, the look, the explosions and the film together");

            app.tools.knobs.Clear();
            Talk(Get<VisualElement>("agent"), Get<Button>("agentbutton"), Get<VisualElement>("ask"));
            Looks(Get<VisualElement>("looks"));
            Grits(Get<VisualElement>("grits"));
            Cameras(Get<VisualElement>("cameras"));
            guide.Add(new Reading(((TextAsset)asset("Guide.md")).text, "", Close()));
            Steer();
            Keys();
            ShowScenes();
        }

        void Details(TextField name, TextField notes, Label about, Button copy, Button close)
        {
            name.RegisterValueChangedCallback(e => app.Try(() => { app.Rename(e.newValue); }));
            notes.RegisterValueChangedCallback(e => app.Try(() => app.Edit(() => app.project.notes = e.newValue)));
            copy.clicked += () => app.Try(() => { app.CopyProject(); Over(null); });
            close.clicked += () => Over(null);
            sync.Add(() =>
            {
                if (app.project is not { } p) { details.RemoveFromClassList("open"); return; }
                if (!details.ClassListContains("open")) return;
                if (!Typing(name)) name.SetValueWithoutNotify(app.state.project);
                if (!Typing(notes)) notes.SetValueWithoutNotify(p.notes);
                int bombs = p.things.Count(t => t.IsBomb), boxes = p.things.Count(t => t.IsBox), models = p.things.Count(t => t.IsModel), lights = p.things.Count(t => t.IsLight);
                static string Many(int n, string what) => $"{n} {what}{(n == 1 ? "" : what == "box" ? "es" : "s")}";
                about.text = $"{(p.made == "" ? "" : $"Made on {p.made}. ")}{Many(bombs, "bomb")}, {Many(boxes, "box")}, {Many(models, "model")} and {Many(lights, "light")}. The film is {p.seconds:0.##} s long.";
            });
            Explain(name, "The name of this project, and of its folder. Press Enter to change it");
            Explain(notes, "Anything you want to remember about this project. It isn't in the film");
            Explain(copy, "Makes another project with the same scene, settings and look. The explosion and the film stay with this one");
        }

        void Looks(VisualElement to)
        {
            Look L() => app.look;
            void Shade(string label, string what, float low, float high, bool log, Func<float> get, Action<float> set) => Knob(to, label, what, low, high, log, get, set);
            Shade("Exposure (K)", "The temperature that fills the picture. Higher shows more folds in bright fire", 900, 3000, false, () => L().white, v => L().white = v);
            Shade("Brightness", "Makes the finished picture lighter or darker. -1 is half as bright", -4, 4, false, () => L().exposure, v => L().exposure = v);
            Shade("Glare", "How much very bright light scatters in the lens and spills over the picture, like in a real camera. It shows most in the flash at the start", 0, 10, false, () => L().glare, v => L().glare = v);
            Shade("Sky brightness", "How bright the sky is. It also lights the smoke and the ground", 0.1f, 20, true, () => L().sky, v => L().sky = v);
            Shade("Sun brightness", "How bright the sun is. Fire brings its own light, so it's 0 there", 0, 10, false, () => L().sun, v => L().sun = v);
            Shade("Sun direction (deg)", "From which side the sun shines. With a photo, turn it until the shadows lie like those in the photo", -180, 180, false, () => L().sunTurn, v => L().sunTurn = v);
            Shade("Sun height (deg)", "How high the sun stands. Low makes long shadows", 2, 90, false, () => L().sunHigh, v => L().sunHigh = v);
            Shade("Ground brightness", "Part of the light that the ground gives back. Soil is 0.15, and pale dry ground 0.4", 0.02f, 0.9f, false, () => L().ground, v => L().ground = v);
            Shade("Smoke brightness", "Part of the light that smoke gives back. More shows more of its folds, and makes it grayer", 0, 0.9f, false, () => L().gives, v => L().gives = v);
            Shade("Haze distance (m)", "How far you can see through the haze. Less makes the air around the fire light up", 200, 50000, true, () => L().sees, v => L().sees = v);
            Shade("Fine detail", "How much of the edge of the fire and smoke gets fine folds. 0 is none, the most violent places come first, and 1 is everywhere", 0, 1, false, () => L().breading, v => L().breading = v);
            Shade("Detail strength", "How hard the explosion drives the fine detail. 1 is as hard as in the simulation, and more breaks it up in smaller folds", 0, 12, false, () => L().crisp, v => L().crisp = v);
            Shade("Largest fold size", "How wide the widest folds of the fine detail are, in cells of the simulation", 2, 16, false, () => L().crumbs, v => L().crumbs = v);
            Shade("Detail reach", "How far the fine detail can push the surface before it goes back", 0.5f, 6, false, () => L().loose, v => L().loose = v);
            Shade("Patchiness", "Gives the fine detail more energy in some places and less in others. The patches travel with the fire", 0, 2, false, () => L().uneven, v => L().uneven = v);
            Shade("Sparks (per m3)", "Small flecks that move along inside the fire. Hot ones glow, and cooler ones are dark. 0 is none", 0, 100, false, () => L().bits, v => L().bits = v);
            Shade("Spark size (cm)", "How wide the smallest flecks are. A few are up to 5 times as wide", 1, 15, false, () => L().fleck, v => L().fleck = v);
            Shade("Shutter time (ms)", "How long the shutter is open. The longer, the longer the streaks that the sparks draw", 0, 33, false, () => L().shutter, v => L().shutter = v);
        }

        /// <summary>A slider of the look, that agents can use too.</summary>
        void Knob(VisualElement to, string label, string what, float low, float high, bool log, Func<float> get, Action<float> set)
        {
            void Set(float v) { set(v); app.LookChanged(); }
            Slide(to, label, what, low, high, log, get, Set);
            app.tools.knobs.Add(new Tools.Knob { name = label, what = what, low = low, high = high, get = get, set = Set });
        }

        // ---------------------------------------------------------------- the agent

        void Talk(VisualElement all, Button open, VisualElement ask)
        {
            T Get<T>(string name) where T : VisualElement => all.Q<T>(name);
            var agent = app.agent;
            ScrollView talk = Get<ScrollView>("talk");
            TextField say = Get<TextField>("say"), key = Get<TextField>("agentkey"), address = Get<TextField>("agentaddress"), model = Get<TextField>("agentmodel");
            Button send = Get<Button>("send"), set = Get<Button>("agentset"), fresh = Get<Button>("newchat");
            var pictures = Get<Toggle>("agentpictures");
            VisualElement settings = Get<VisualElement>("agentsettings"), sayRow = Get<VisualElement>("sayrow");
            Label working = null;
            bool setting = false;
            int shown = -1;
            void Settings(bool on) { setting = on; (key.value, address.value, model.value, pictures.value) = ("", agent.Address, agent.ModelName, agent.seesPictures); }
            Settings(false);

            open.clicked += () => app.state.agentOpen = !app.state.agentOpen;
            // A window of its own inside this one: the top bar drags it, and the corner makes it larger
            this.all.Q<VisualElement>("app").Add(all);
            void Drags(VisualElement grip, Action<Vector2> by)
            {
                grip.RegisterCallback<PointerDownEvent>(e => { if (e.button != 0 || e.target is Button) return; grip.CapturePointer(e.pointerId); e.StopPropagation(); });
                grip.RegisterCallback<PointerMoveEvent>(e => { if (grip.HasPointerCapture(e.pointerId)) by(e.deltaPosition); });
                grip.RegisterCallback<PointerUpEvent>(e => grip.ReleasePointer(e.pointerId));
            }
            Drags(all.Q<VisualElement>(className: "bar"), by => app.state.agentAt.position += by);
            Drags(Get<VisualElement>("agentcorner"), by => app.state.agentAt.size += by);
            Get<Button>("agentclose").clicked += () => app.state.agentOpen = false;
            void Place()
            {
                Rect most = all.parent.contentRect, at = app.state.agentAt;
                if (!(most.width > 0)) return;
                at.size = Vector2.Min(Vector2.Max(at.size, new Vector2(280, 260)), most.size);
                at.position = Vector2.Min(Vector2.Max(at.position, Vector2.zero), most.size - at.size);
                app.state.agentAt = at;
                (all.style.left, all.style.top, all.style.width, all.style.height) = (at.x, at.y, at.width, at.height);
            }
            set.clicked += () => Settings(!setting);
            fresh.clicked += () => { agent.Clear(); setting = false; };
            void Send()
            {
                if (agent.Busy) { agent.Stop(); return; }
                if (say.value.Trim() == "") return;
                app.StartCoroutine(agent.Send(say.value));
                say.value = "";
            }
            send.clicked += Send;
            say.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode is KeyCode.Return or KeyCode.KeypadEnter && !agent.Busy) { Send(); say.schedule.Execute(() => say.Focus()); } }, TrickleDown.TrickleDown);
            Get<Button>("agentsave").clicked += () => app.Try(() => { agent.Set(address.value, model.value, pictures.value, key.value.Trim() == "" ? null : key.value); Settings(!agent.Ready); app.status = "The settings of the agent are saved"; });
            Get<Button>("agentforget").clicked += () => app.Try(() => { agent.Set(address.value, model.value, pictures.value, ""); Settings(true); app.status = "The key is deleted"; });
            Get<Label>("agentabout").text = "The agent changes the scene, the camera and the look for you, and answers questions about an explosion. It uses your own key for the Claude API, and that account pays for it. You make a key at platform.claude.com.\n\n"
                + "What you type, and what the agent looks up in this project, goes to that server. Claude's newest models keep that for 30 days. The key itself is kept by Windows, and never in a project.\n\n"
                + "You can also use a server of your own that understands the same requests. It doesn't need a key.";
            Get<Label>("mcpabout").text = "Agents like Claude Desktop and Claude Code can use this app too, while it's open. They get exactly the same tools as this window. Copy the setup and paste it in their settings for MCP servers.";
            Get<Button>("mcpcopy").clicked += () =>
            {
                string file = System.IO.Path.GetFullPath(System.IO.Path.Combine(app.SimulatorFolder, "NJFLab.Runner.exe"));
                GUIUtility.systemCopyBuffer = Json.Write(Json.Of(("mcpServers", Json.Of(("porkshop", Json.Of(("command", file), ("args", new[] { "mcp" })))))));
                app.status = "Copied. Paste it in the settings of the other agent";
            };
            Explain(open, "Opens the agent window, where you can ask for things in words, like: keep the whole cloud in the picture");
            Explain(fresh, "Forgets this conversation and starts another one");
            Explain(set, "Your key, the server and the model that the agent uses");
            Explain(send, "Sends what you typed, or stops the agent");
            Explain(pictures, "With this on, the agent can look at pictures of the explosion, and those go to the server too");
            Explain(Get<Button>("agentforget"), "Takes your key for this server out of Windows");
            ask.Q<Button>("askyes").clicked += () => app.Reply(true);
            ask.Q<Button>("askno").clicked += () => app.Reply(false);

            sync.Add(() =>
            {
                all.EnableInClassList("open", app.state.agentOpen);
                open.EnableInClassList("on", app.state.agentOpen);
                ask.EnableInClassList("open", app.asking != null);
                if (app.asking != null) ask.Q<Label>("asktext").text = app.asking.text;
                if (!app.state.agentOpen) return;
                Place();
                bool chat = !setting && agent.Ready;
                settings.style.display = chat ? DisplayStyle.None : DisplayStyle.Flex;
                talk.style.display = sayRow.style.display = chat ? DisplayStyle.Flex : DisplayStyle.None;
                set.text = setting && agent.Ready ? "Back" : "Settings";
                set.SetEnabled(agent.Ready);
                fresh.SetEnabled(!agent.Busy);
                send.text = agent.Busy ? "Stop" : "Send";
                if (shown > agent.log.Count || shown < 0)
                {
                    talk.Clear();
                    shown = 0;
                    talk.Add(working = new Label { enableRichText = false });
                    working.AddToClassList("step");
                }
                bool more = shown < agent.log.Count;
                for (; shown < agent.log.Count; shown++)
                {
                    var (kind, text) = agent.log[shown];
                    var line = new Label(text) { enableRichText = false };
                    line.selection.isSelectable = true;
                    if (kind != Agent.Kind.Agent) line.AddToClassList(kind == Agent.Kind.User ? "mine" : kind == Agent.Kind.Step ? "step" : "bad");
                    talk.Insert(talk.childCount - 1, line);
                }
                string now = agent.Busy ? agent.Doing + "..." : agent.log.Count == 0 ? "Ask for something, like: make the smoke darker, how high does the cloud get, or keep the whole cloud in the picture." : "";
                if (working.text != now) { working.text = now; more = true; }
                if (more) talk.schedule.Execute(() => talk.scrollOffset = new Vector2(0, float.MaxValue)).ExecuteLater(50);
            });
        }

        void Grits(VisualElement to)
        {
            void Of(string what, Func<Grit> get, Action<Grit> set)
            {
                void Grain(string label, string help, float low, float high, bool log, Func<Grit, float> of, Func<Grit, float, Grit> with) => Knob(to, $"{what}: {label}", help, low, high, log, () => of(get()), v => set(with(get(), v)));
                string it = what.ToLowerInvariant();
                Grain("strength", $"Small variations with contrast, that make the {it} look gritty. They move along with the wind. 0 is none", 0, 3, false, g => g.strength, (g, v) => { g.strength = v; return g; });
                Grain("size (m)", $"How wide the largest grains in the {it} are. Smaller than a pixel doesn't show", 0.05f, 10, true, g => g.size, (g, v) => { g.size = v; return g; });
                Grain("patches", $"Makes some places in the {it} grittier, and leaves others smooth", 0, 2, false, g => g.patches, (g, v) => { g.patches = v; return g; });
            }
            Of("Dust", () => app.look.gritDust, g => app.look.gritDust = g);
            Of("Smoke", () => app.look.gritSmoke, g => app.look.gritSmoke = g);
            Of("Fire", () => app.look.gritFire, g => app.look.gritFire = g);
            Of("Fog", () => app.look.gritFog, g => app.look.gritFog = g);
        }

        void Cameras(VisualElement to)
        {
            View V() => app.view;
            void Camera(string label, string what, float low, float high, bool log, Func<float> get, Action<float> set) => Slide(to, label, what, low, high, log, get, v => { set(v); app.ViewChanged(); });
            // With a photo the horizon stays where it is in the photo, so then these only change what they say
            Action<float> Level(Action<float> set) => v => { float at = V().Horizon; set(v); if (app.photo != null) V().Horizon = at; };
            void Horizon(float v) { V().Horizon = v / 100; app.ViewChanged(); }
            const string Where = "How high the horizon is in the picture, from the bottom (0) to the top (100). It tilts the camera. Put it on the horizon of your photo";
            Slide(to, "Horizon (%)", Where, 0, 100, false, () => V().Horizon * 100, Horizon);
            app.tools.knobs.Add(new Tools.Knob { name = "Horizon (%)", what = Where, low = 0, high = 100, get = () => V().Horizon * 100, set = Horizon });
            Camera("Distance (m)", "How far away the camera is. You can also scroll in the picture", 1, 1000, true, () => V().distance, Level(v => V().distance = v));
            Camera("Lens angle (deg)", "How much the lens sees from top to bottom. Small zooms in. Wide, from close by, makes the fire tower over you", 10, 110, false, () => V().lens, Level(v => V().lens = v));
            Camera("Direction (deg)", "From which side the camera looks. You can also drag the picture", -180, 180, false, () => Mathf.DeltaAngle(0, V().turn * Mathf.Rad2Deg), v => V().turn = v * Mathf.Deg2Rad);
            Camera("Camera height (m)", "How high the camera is. You can also drag the picture up and down", 0.2f, 500, true, () => V().from, Level(v => V().from = v));
            Camera("Aim height (m)", "How high up the camera looks. You can also drag with the right button", 0, 200, false, () => V().aim, v => V().aim = v);
            Camera("Aim left/right (m)", "Where the camera looks, along the red line of the ground", -200, 200, false, () => V().x, v => V().x = v);
            Camera("Aim front/back (m)", "Where the camera looks, along the other line of the ground", -200, 200, false, () => V().z, v => V().z = v);
        }

        // ---------------------------------------------------------------- menus

        void Menus(Func<string, Button> get)
        {
            void Menu(string name, string what, Action<GenericDropdownMenu> fill)
            {
                var button = get(name);
                Explain(button, what);
                button.clicked += () => { var menu = new GenericDropdownMenu(); fill(menu); Drop(menu, button.worldBound, button); };
            }
            void Item(GenericDropdownMenu menu, string text, bool can, Action does, bool on = false)
            {
                if (can) menu.AddItem(text, on, () => app.Try(does)); else menu.AddDisabledItem(text, on);
            }
            Menu("file", "Projects, stills and exporting", m =>
            {
                Item(m, "New or open project...", !app.Rendering, () => ShowStart(true));
                Item(m, "Project details...", app.project != null && !app.Rendering, () => Over(details));
                Item(m, "Show in folder", true, app.ShowFolder);
                m.AddSeparator("");
                Item(m, "Your project saves automatically", false, () => { });
            Item(m, "Save still", app.state.tab > 0 && !app.Filming, () => app.Still());
                Item(m, "Export mp4...", app.filmFile != "" && !app.Filming, () => app.Export());
                m.AddSeparator("");
                Item(m, "Quit", true, Application.Quit);
            });
            Menu("edit", "Changes what's selected in the scene", m =>
            {
                Item(m, "Undo\tCtrl+Z", app.project != null, () => app.Undo());
                Item(m, "Duplicate\tCtrl+D", app.CanChange, () => app.Duplicate(app.selected));
                Item(m, "Delete\tDel", app.CanChange, () => app.Delete(app.selected));
            });
            Menu("add", "Puts something in the scene", m =>
            {
                Item(m, "Bomb", app.project != null, () => app.Add(Thing.Bomb));
                Item(m, "Box", app.project != null, () => app.Add(Thing.Box));
                Item(m, "Light", app.project != null, () => app.Add(Thing.Light));
                m.AddSeparator("");
                Item(m, "Import model (FBX)...", app.project != null, () => app.ImportModel());
                Item(m, "Photo behind the explosion...", app.project != null, () => app.AddPhoto());
                Item(m, "Remove the photo", app.photo != null, app.RemovePhoto);
            });
            Menu("steps", "Which steps Run does, and what goes in to the film", m =>
            {
                var p = app.project;
                Item(m, "1. Simulate" + (p != null && app.UpToDate && !p.again ? " (done, gets used again)" : ""), false, () => { }, true);
                Item(m, "2. Render the film", p != null, () => app.Edit(() => (p.renders, p.exports) = (!p.renders, false)), p?.renders ?? true);
                Item(m, "3. Export the mp4, and ask where to save it", p != null, () => app.Edit(() => (p.exports, p.renders) = (!p.exports, p.renders || !p.exports)), p?.exports ?? false);
                m.AddSeparator("");
                Item(m, "In the film: fire, smoke, dust and fog", p != null, () => app.Edit(() => p.bakesFire = !p.bakesFire), p?.bakesFire ?? true);
                Item(m, "In the film: dust", p != null, () => app.Edit(() => p.bakesDust = !p.bakesDust), p?.bakesDust ?? true);
                Item(m, "In the film: fog", p != null, () => app.Edit(() => p.bakesFog = !p.bakesFog), p?.bakesFog ?? true);
                Item(m, "In the film: boxes and walls", p != null, () => app.Edit(() => p.bakesSolids = !p.bakesSolids), p?.bakesSolids ?? true);
                Item(m, "In the film: fine detail, sparks and grit", p != null, () => app.Edit(() => p.bakesDetail = !p.bakesDetail), p?.bakesDetail ?? true);
                m.AddSeparator("");
                Item(m, "Simulate again next time, also if nothing changed", p != null, () => app.Edit(() => p.again = !p.again), p?.again ?? false);
            });
            Menu("show", "What's laid over the explosion, and which layers of it you see", m =>
            {
                void Over(string text, Schematic.Parts part) => Item(m, text, true, () => app.state.overlays ^= (int)part, (app.state.overlays & (int)part) != 0);
                Over("Overlay: grid", Schematic.Parts.Grid);
                Over("Overlay: outlines of the scene", Schematic.Parts.Things);
                Over("Overlay: edges of the air", Schematic.Parts.Air);
                m.AddSeparator("");
                Item(m, "Layer: fine detail, sparks and grit", true, () => { app.look.detail = !app.look.detail; app.LookChanged(); }, app.look.detail);
                Item(m, "Layer: fire, smoke, dust and fog", true, () => { app.look.fire = !app.look.fire; app.LookChanged(); }, app.look.fire);
                Item(m, "Layer: dust", true, () => { app.look.dust = !app.look.dust; app.LookChanged(); }, app.look.dust);
                Item(m, "Layer: fog", true, () => { app.look.fog = !app.look.fog; app.LookChanged(); }, app.look.fog);
                Item(m, "Layer: boxes and walls", true, () => { app.look.solids = !app.look.solids; app.LookChanged(); }, app.look.solids);
            });
            Menu("helps", "How everything works", m =>
            {
                Item(m, "Guide\tF1", true, () => Over(guide));
                Item(m, "How it makes an explosion", true, () => { Works(); Over(works); });
                Item(m, "Report a problem...", true, () => { all.Q<VisualElement>("tell").AddToClassList("open"); all.Q<TextField>("tellwords").Focus(); });
                Item(m, "Export crash report...", true, () => app.ExportReport());
            });
        }

        /// <summary>Opens a menu, with what comes after a tab at the right, like the keys.</summary>
        static void Drop(GenericDropdownMenu menu, Rect at, VisualElement from)
        {
            foreach (var label in menu.contentContainer.Query<Label>().ToList())
            {
                string[] parts = label.text.Split('\t');
                if (parts.Length < 2) continue;
                label.text = parts[0];
                var keys = new Label(parts[1]) { pickingMode = PickingMode.Ignore };
                keys.AddToClassList("keys");
                label.parent.Add(keys);
                (label.parent.style.flexGrow, label.style.flexGrow) = (1, 1);
            }
            menu.DropDown(at, from, DropdownMenuSizeMode.Content);
            if (menu.contentContainer.GetFirstAncestorOfType<ScrollView>() is { } scroll) scroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
        }

        /// <summary>Opens one of the pages that lie over the view, and closes the others. Opening it twice closes it.</summary>
        void Over(VisualElement page)
        {
            bool was = page != null && page.ClassListContains("open");
            guide.RemoveFromClassList("open");
            works.RemoveFromClassList("open");
            start.RemoveFromClassList("open");
            details.RemoveFromClassList("open");
            if (page != null && !was) page.AddToClassList("open");
        }

        public void ShowStart(bool open)
        {
            projects.itemsSource = app.Projects;
            runs.itemsSource = app.runs.Where(r => !app.Projects.Contains(r.Split('/')[0])).ToArray();
            projects.Rebuild();
            runs.Rebuild();
            Over(null);
            if (open) Over(start);
        }

        /// <summary>The menu of the right mouse button.</summary>
        void Around(Thing t, Vector2 at)
        {
            var menu = new GenericDropdownMenu();
            menu.AddDisabledItem(t.name, false);
            menu.AddSeparator("");
            menu.AddItem("Show settings", false, () => app.selected = t);
            menu.AddItem("Look at it", false, () => { var to = t.Place + (t.IsBox || t.IsModel ? Vector3.up * t.high / 2 : Vector3.zero); app.Seen.Put(app.Seen.Eye + to - app.Seen.Target, to); app.SeenChanged(); });
            if (!app.CanChange)
            {
                menu.AddItem("Look through the camera", false, () => app.LookThrough(true));
                menu.AddItem("Move the camera to where you look from now", false, app.CameraToHere);
                Drop(menu, new Rect(at, Vector2.zero), view);
                return;
            }
            menu.AddItem("Duplicate", false, () => app.Try(() => app.Duplicate(t)));
            menu.AddItem("Delete", false, () => app.Try(() => app.Delete(t)));
            Drop(menu, new Rect(at, Vector2.zero), view);
        }

        /// <summary>The document about how it all works. Its pictures only load when somebody opens it.</summary>
        void Works()
        {
            if (works.childCount > 0) return;
            string folder = Path.Combine(Application.streamingAssetsPath, "How it works");
            works.Add(new Reading(File.ReadAllText(Path.Combine(folder, "How it works.md")), folder, Close(),
                new Button(() => Application.OpenURL(new Uri(Directory.GetFiles(folder, "*.pdf")[0]).AbsoluteUri)) { text = "Open as PDF" }));
        }
        Button Close() => new(() => Over(null)) { text = "Close (Esc)" };

        // ---------------------------------------------------------------- rows with numbers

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

        static VisualElement Row(VisualElement to, string label)
        {
            var row = new VisualElement();
            row.AddToClassList("row");
            row.Add(new Label(label));
            to.Add(row);
            return row;
        }

        /// <summary>A slider with its number next to it, that can also be typed.</summary>
        void Slide(VisualElement to, string label, string what, float low, float high, bool log, Func<float> get, Action<float> set)
        {
            float At(float v) => log ? Mathf.Log(Mathf.Max(v, low) / low) / Mathf.Log(high / low) : (v - low) / (high - low);
            float Of(float at) => log ? low * Mathf.Pow(high / low, at) : low + at * (high - low);
            static float Round(float v) => v == 0 ? 0 : (float)Math.Round(v, Mathf.Clamp(2 - Mathf.FloorToInt(Mathf.Log10(Mathf.Abs(v))), 0, 5));
            var row = Row(to, label);
            var slider = new Slider(0, 1);
            var number = new FloatField { isDelayed = true };
            row.Add(slider); row.Add(number);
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

        // ---------------------------------------------------------------- the inspector

        Thing shown;
        Project inspected;
        int linked;
        void Inspect()
        {
            var t = app.selected;
            bool camera = t != null && !app.CanChange;
            if (t != shown || inspected != app.project || inspector.childCount == 0 || t != null && t.links.Count != linked)
            {
                linked = t?.links.Count ?? 0;
                (shown, inspected) = (t, app.project);
                inspector.Clear();
                inspect.Clear();
                if (t == null)
                {
                    var hint = new Label(app.project == null ? "Nothing to place in an older explosion. Make a project with File > New or open project." : "Select something in the scene to see its settings.");
                    hint.AddToClassList("quiet");
                    inspector.Add(hint);
                    return;
                }
                if (!camera)
                {
                    var name = new TextField { isDelayed = true, value = t.name };
                    name.AddToClassList("wide");
                    Row(inspector, "Name").Add(name);
                    name.RegisterValueChangedCallback(e => app.Edit(() => t.name = e.newValue));
                }
                void Number(string label, string what, float low, float high, Func<float> get, Action<float> set)
                {
                    var row = Row(inspector, label);
                    var number = new FloatField { isDelayed = true };
                    number.AddToClassList("wide");
                    row.Add(number);
                    Explain(row, what);
                    number.RegisterValueChangedCallback(e => { if (!float.IsFinite(e.newValue)) return; app.Remember(camera ? App.Changed.Camera : App.Changed.Scene); set(Mathf.Clamp(e.newValue, low, high)); if (camera) app.Moved(app.camera); });
                    inspect.Add(() => { if (!Typing(number)) number.SetValueWithoutNotify((float)Math.Round(get(), 3)); });
                }
                if (camera)
                {
                    void Of(string what, Thing part, string where)
                    {
                        Number($"{what}: left/right (m)", where, -1000, 1000, () => part.x, v => part.x = v);
                        Number($"{what}: front/back (m)", where, -1000, 1000, () => part.z, v => part.z = v);
                        Number($"{what}: height (m)", where, part == app.camera ? 0.2f : -1000, 1000, () => part.y, v => part.y = v);
                    }
                    Of("Camera", app.camera, "Where the camera of the film is. You can also drag it in the scene, and hold Shift for its height");
                    Of("Aim", app.aim, "What the camera looks at, in the middle of the picture. You can also drag the cross in the scene");
                    Number("Lens angle (deg)", "How much the lens sees from top to bottom. Small zooms in, and large is a wide angle", 10, 110, () => app.view.lens, v => app.view.lens = v);
                    var here = new Button(() => app.Try(app.CameraToHere)) { text = "Move the camera to where you look from now" };
                    Explain(here, "Gives the camera of the film the place, the aim and the lens of your own view of the scene");
                    inspector.Add(here);
                    var fit = new Button(() => app.Try(app.FitCamera)) { text = "Fit the whole cloud in the picture" };
                    Explain(fit, "Aims the camera and moves it back until all of the calculated explosion stays in the picture");
                    inspector.Add(fit);
                    foreach (var each in inspect) each();
                    return;
                }
                Number("Left/right (m)", "Where it is along the ground, from the middle", -1000, 1000, () => t.x, v => t.x = v);
                Number("Front/back (m)", "Where it is along the ground, from the middle", -1000, 1000, () => t.z, v => t.z = v);
                Number(t.IsBox || t.IsModel ? "Underside (m)" : "Height (m)", t.IsBomb ? "How high the middle of the bomb is. Close to the ground, the fire sucks up dust" : t.IsLight ? "How high the light is" : "How high the underside is. 0 stands on the ground", 0, 1000, () => t.y, v => t.y = v);
                if (t.IsBomb)
                {
                    Number("Fuel (kg)", "How much jet fuel it throws out. A ton is 1000. The circle in the scene shows about how wide the fire gets", 0.01f, 100000, () => t.fuel, v => t.fuel = v);
                    Number("Goes off after (s)", "When it goes off, in seconds of the explosion. In slow motion that takes longer in the film. 0 is at the start", 0, 120, () => t.delay, v => t.delay = v);
                }
                else if (t.IsLight)
                {
                    Number("Reach (m)", "How far away it can be and still light up something white completely. Twice as far is four times as much light. 0 is off", 0, 1000, () => t.reach, v => t.reach = v);
                    Number("Color (deg)", "Which color it has, around the color wheel: 0 is red, 30 orange, 60 yellow, 120 green, 240 blue and 300 purple", 0, 360, () => t.hue, v => t.hue = v);
                    Number("Color strength", "How strong the color is. 0 is white and 1 is the full color", 0, 1, () => t.tint, v => t.tint = v);
                }
                else if (t.IsModel)
                {
                    Number("Fixed to ground (%)", "How well it's fixed to the ground. 100 is a foundation and never lets go, 1 lets go when something hits it, and 0 only stands there. Characters start at 1", 0, 100,
                        () => t.grip >= 0 ? t.grip : app.ModelOf(t) is { } made && made.parts.Select((_, n) => t.StuffOf(n, made)).Contains("Pork") ? 1 : 100, v => t.grip = v);
                    Number("All seams (%)", "How strong it is where panels, walls and materials are fixed to each other. 100 is normal, less falls apart in panels sooner, and more holds together", 1, 2000, () => t.seams, v => t.seams = v);
                    Number("Height (m)", "How high it is. The rest grows along, so it keeps its shape", 0.01f, 1000, () => t.high, v => t.Resize(v));
                    Number("Turned (deg)", "How far it's turned, seen from above", -360, 360, () => t.turn, v => t.turn = v);
                    Materials(t);
                    Seams(t, Number);
                }
                else
                {
                    Number("Width (m)", "How wide it is. Thinner than a cell of the simulation gets as thick as one", 0.01f, 1000, () => t.wide, v => t.wide = v);
                    Number("Height (m)", "How high it is", 0.01f, 1000, () => t.high, v => t.high = v);
                    Number("Depth (m)", "How deep it is", 0.01f, 1000, () => t.deep, v => t.deep = v);
                    Number("Turned (deg)", "How far it's turned, seen from above", -360, 360, () => t.turn, v => t.turn = v);
                }
            }
            foreach (var each in inspect) each();
        }

        /// <summary>The list of what was dropped on the window, to choose from.</summary>
        void Files(VisualElement over, Label text, ScrollView list, Button add, Button cancel)
        {
            List<App.Found> shown = null;
            var ticks = new List<Toggle>();
            // For long lists: only what has these letters in its name, and all of those at once
            var find = new TextField();
            var every = new Button { text = "Tick all models" };
            var tools = Row(list.parent, "Find");
            tools.name = "foundtools";
            tools.Add(find);
            tools.Add(every);
            tools.PlaceBehind(list);
            bool Shown(int n) => shown[n].name.Contains(find.value.Trim(), StringComparison.OrdinalIgnoreCase);
            find.RegisterValueChangedCallback(_ => { for (int n = 0; n < ticks.Count; n++) ticks[n].EnableInClassList("gone", !Shown(n)); });
            every.clicked += () =>
            {
                var models = Enumerable.Range(0, shown.Count).Where(n => !shown[n].alone && Shown(n)).Select(n => shown[n]).ToList();
                bool on = !models.All(f => f.chosen);
                foreach (var f in models) app.Choose(f, on);
            };
            sync.Add(() =>
            {
                over.EnableInClassList("open", app.found != null);
                if (app.found == null) { shown = null; return; }
                if (shown != app.found)
                {
                    shown = app.found;
                    find.SetValueWithoutNotify("");
                    tools.EnableInClassList("gone", shown.Count <= 10);
                    list.Clear();
                    ticks.Clear();
                    foreach (var f in shown)
                    {
                        var tick = new Toggle { text = f.name, tooltip = f.file };
                        var size = new Label($"{f.kind}, {f.size / 1048576.0:0.0} MB");
                        size.AddToClassList("quiet");
                        tick.Add(size);
                        tick.RegisterValueChangedCallback(e => app.Choose(f, e.newValue));
                        list.Add(tick);
                        ticks.Add(tick);
                    }
                    text.text = "Tick what you want to use. It's copied to the project, so the original stays as it is. Only one photo can be behind the explosion." + (app.foundMore ? $" There's more in there, and these are the first {shown.Count}." : "");
                }
                for (int n = 0; n < ticks.Count; n++) ticks[n].SetValueWithoutNotify(shown[n].chosen);
                int count = shown.Count(f => f.chosen);
                add.SetEnabled(count > 0);
                add.text = count > 1 ? $"Import {count}" : "Import";
                every.text = Enumerable.Range(0, shown.Count).Where(n => !shown[n].alone && Shown(n)).All(n => shown[n].chosen) ? "Untick all models" : "Tick all models";
            });
            add.clicked += () => app.Try(app.TakeFound);
            cancel.clicked += () => app.found = null;
        }

        /// <summary>What the parts of a model are made of. It starts with guesses, and each one can be changed.</summary>
        void Materials(Thing t)
        {
            if (app.ModelOf(t) is not { } file) { inspector.Add(new Label("The file of this model is missing.")); return; }
            var hint = new Label(file.realHeight > 0 ? $"Its door says it's about {file.realHeight:0.#} m high in reality. The materials are guesses, so change what's wrong." : "The materials are guesses, so change what's wrong.");
            hint.AddToClassList("quiet");
            hint.style.whiteSpace = WhiteSpace.Normal;
            inspector.Add(hint);
            for (int n = 0; n < file.parts.Length; n++)
            {
                int part = n;
                var row = Row(inspector, file.parts[n].name == "" ? $"Part {n + 1}" : file.parts[n].name);
                var spot = new VisualElement();
                (spot.style.width, spot.style.height, spot.style.marginRight, spot.style.flexShrink, spot.style.alignSelf, spot.style.backgroundColor) = (10, 10, 5, 0, Align.Center, file.parts[n].color);
                row.Insert(0, spot);
                var pick = new DropdownField { choices = ModelFile.Stuffs.ToList() };
                pick.AddToClassList("wide");
                row.Add(pick);
                pick.RegisterValueChangedCallback(e => app.Try(() => app.Edit(() => t.SetStuff(part, e.newValue, file))));
                Explain(row, $"What this part is made of, {file.parts[n].area * Mathf.Pow(t.high / Mathf.Max(file.size.y, 1e-4f), 2):0} m2 of it. That decides how heavy and strong it is, so how it breaks. Glass goes first, and Left out is gone");
                inspect.Add(() => pick.SetValueWithoutNotify(t.StuffOf(part, file)));
            }
        }

        /// <summary>Seams between two parts with a strength of their own, like a roof with straps.</summary>
        void Seams(Thing t, Action<string, string, float, float, Func<float>, Action<float>> number)
        {
            if (app.ModelOf(t) is not { } file || file.parts.Length < 2) return;
            string Name(int n) => $"{n + 1} {(file.parts[n].name == "" ? "Part" : file.parts[n].name)}";
            var hint = new Label("Seams between two parts, where they need to be stronger or weaker than the rest:");
            hint.AddToClassList("quiet");
            inspector.Add(hint);
            foreach (var l in t.links.ToList())
            {
                number($"{Name(l.a)} - {Name(l.b)}", $"How strong it is where {Name(l.a)} and {Name(l.b)} meet, in % of normal. Several times 100 on a roof is like hurricane straps", 1, 2000, () => l.strength, v => l.strength = v);
                var gone = new Button(() => app.Try(() => app.Edit(() => t.SetSeam(l.a, l.b, null)))) { text = "x" };
                Explain(gone, "Gives this seam the strength of all seams again");
                inspector[inspector.childCount - 1].Add(gone);
            }
            var names = file.parts.Select((_, n) => Name(n)).ToList();
            var row = new VisualElement();
            row.AddToClassList("row");
            DropdownField a = new() { choices = names, index = 0 }, b = new() { choices = names, index = 1 };
            a.AddToClassList("wide");
            b.AddToClassList("wide");
            var add = new Button(() => app.Try(() => app.Edit(() => t.SetSeam(a.index, b.index, 300)))) { text = "Add" };
            row.Add(a); row.Add(b); row.Add(add);
            Explain(row, "Choose two parts that touch, and Add gives the seam between them a strength of its own. It starts at 300% of normal");
            inspector.Add(row);
        }

        // ---------------------------------------------------------------- mouse and keys

        /// <summary>Dragging and scrolling in the picture moves the camera, or what's under the mouse in the scene.</summary>
        void Steer()
        {
            Vector2 began = default;
            bool moved = false, holds = false, kept = false;
            Vector3 grab = default, was = default;
            view.RegisterCallback<PointerDownEvent>(e =>
            {
                view.CapturePointer(e.pointerId);
                view.Focus();
                (began, moved, holds, kept) = (e.localPosition, false, false, false);
                (flying, flew) = (e.button == 1 && app.state.tab != 2, false);
                pressed.Clear();
                if (app.state.tab != 0 || app.project == null) return;
                var hit = schematic.At(e.localPosition);
                if (hit == null) return;
                app.selected = hit;
                was = new Vector3(hit.x, hit.y, hit.z);
                holds = e.button == 0 && OnLevel(e.localPosition, hit.y, out grab);
            });
            view.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!view.HasPointerCapture(e.pointerId)) return;
                Vector2 at = e.localPosition;
                if (!moved && (at - began).magnitude < 4) return;
                moved = true;
                if (holds && app.selected is { } t)
                {
                    if (!kept) { app.Remember(app.CanChange ? App.Changed.Scene : App.Changed.Camera); kept = true; }
                    static float Snap(float v) => Mathf.Round(v * 10) / 10;
                    if (e.shiftKey) t.y = Snap(Mathf.Max(0, was.y + (began.y - at.y) * schematic.MetersAt(was)));
                    else if (OnLevel(at, was.y, out var now)) (t.x, t.z) = (Snap(was.x + now.x - grab.x), Snap(was.z + now.z - grab.z));
                    app.Moved(t);
                    return;
                }
                var v = app.Seen;
                if ((e.pressedButtons & 2) != 0) v.Turn(e.deltaPosition.x * 0.003f, -e.deltaPosition.y * 0.003f);
                else
                {
                    v.turn -= e.deltaPosition.x * 0.005f;
                    v.from = Mathf.Max(0.2f, v.from + e.deltaPosition.y * v.distance * 0.003f);
                }
                app.SeenChanged();
            });
            view.RegisterCallback<PointerUpEvent>(e =>
            {
                view.ReleasePointer(e.pointerId);
                flying = false;
                if (moved || flew || app.state.tab != 0 || app.project == null) return;
                var hit = schematic.At(e.localPosition);
                if (hit == null) app.selected = null;
                else if (e.button == 1) Around(hit, e.position);
            });
            view.RegisterCallback<WheelEvent>(e => { app.Seen.distance = Mathf.Clamp(app.Seen.distance * Mathf.Pow(1.1f, Mathf.Clamp(e.delta.y, -3, 3)), 1, 1000); app.SeenChanged(); e.StopPropagation(); });

            // Where the mouse points on a level as high as what it holds. Not near the horizon, where one pixel is very far
            bool OnLevel(Vector2 at, float high, out Vector3 place)
            {
                var ray = schematic.Through(at);
                float far = (high - ray.origin.y) / ray.direction.y;
                place = ray.GetPoint(far);
                return far > 0 && far < 20 * app.Seen.distance;
            }
        }

        // Flying: W, A, S, D, E and Q while the right button is down
        readonly HashSet<KeyCode> pressed = new();
        bool flying, flew;
        void Fly()
        {
            if (!flying || pressed.Count == 0) return;
            float Of(KeyCode more, KeyCode less) => (pressed.Contains(more) ? 1 : 0) - (pressed.Contains(less) ? 1 : 0);
            Vector3 way = new(Of(KeyCode.D, KeyCode.A), Of(KeyCode.E, KeyCode.Q), Of(KeyCode.W, KeyCode.S));
            if (way == Vector3.zero) return;
            flew = true;
            app.Seen.Fly(way * (0.7f * Mathf.Clamp(app.Seen.distance, 5, 200) * (pressed.Contains(KeyCode.LeftShift) ? 3 : 1) * Mathf.Min(Time.unscaledDeltaTime, 0.1f)));
            app.SeenChanged();
        }

        void Keys()
        {
            all.focusable = true;
            all.Focus(); // so keys work before anything is clicked
            all.RegisterCallback<KeyDownEvent>(e =>
            {
                if (flying) { pressed.Add(e.keyCode); e.StopPropagation(); return; }
                if (e.keyCode == KeyCode.F1) { Over(guide); return; }
                if (e.keyCode == KeyCode.Escape) { Over(null); return; }
                if (app.Rendering) return;
                for (var at = e.target as VisualElement; at != null; at = at.parent) if (at.ClassListContains("unity-base-text-field")) return;
                switch (e.keyCode)
                {
                    case KeyCode.Space: app.Play(!app.state.playing); break;
                    case KeyCode.LeftArrow: case KeyCode.RightArrow: app.state.playing = false; app.Seek(app.ShownFrame + (e.keyCode == KeyCode.LeftArrow ? -1 : 1)); break;
                    case KeyCode.Delete when app.CanChange: app.Delete(app.selected); break;
                    case KeyCode.Z when e.ctrlKey: app.Undo(); ShowScenes(); break;
                    case KeyCode.D when e.ctrlKey && app.CanChange: app.Duplicate(app.selected); break;
                    default: return;
                }
                e.StopPropagation();
            }, TrickleDown.TrickleDown);
            all.RegisterCallback<KeyUpEvent>(e => pressed.Remove(e.keyCode), TrickleDown.TrickleDown);
        }

        /// <summary>Clicks, drags or scrolls in pixels of the window, without the real mouse. So it also works while you do something else.</summary>
        public System.Collections.IEnumerator Click(Vector2 from, Vector2 to, bool right, bool shift, float scroll, string hold)
        {
            var root = all.panel.visualTree;
            float scale = all.scaledPixelsPerPoint;
            void Send(EventType type, Vector2 at, Vector2 by)
            {
                var what = new Event { type = type, mousePosition = at / scale, delta = by / scale, button = right ? 1 : 0, clickCount = 1, modifiers = shift ? EventModifiers.Shift : EventModifiers.None };
                EventBase e = type switch { EventType.MouseDown => PointerDownEvent.GetPooled(what), EventType.MouseUp => PointerUpEvent.GetPooled(what), EventType.ScrollWheel => WheelEvent.GetPooled(what), _ => PointerMoveEvent.GetPooled(what) };
                using (e) root.SendEvent(e);
            }
            Send(EventType.MouseMove, from, default);
            yield return null;
            if (scroll != 0) { Send(EventType.ScrollWheel, from, new Vector2(0, -scroll) * scale); yield break; }
            Send(EventType.MouseDown, from, default);
            yield return null;
            if (!string.IsNullOrEmpty(hold)) // a key that's held for half a second
            {
                var key = (KeyCode)Enum.Parse(typeof(KeyCode), hold, true);
                using (var down = KeyDownEvent.GetPooled('\0', key, EventModifiers.None)) { down.target = view; root.SendEvent(down); }
                yield return new WaitForSecondsRealtime(0.5f);
                using (var up = KeyUpEvent.GetPooled('\0', key, EventModifiers.None)) { up.target = view; root.SendEvent(up); }
            }
            for (int n = 1; from != to && n <= 8; n++)
            {
                Send(EventType.MouseDrag, Vector2.Lerp(from, to, n / 8f), (to - from) / 8);
                yield return null;
            }
            Send(EventType.MouseUp, to, default);
        }

        // ---------------------------------------------------------------- the dials

        Project dialsOf;
        public void ShowScenes()
        {
            dials.Clear();
            turned.Clear();
            dialsOf = app.project;
            var at = app.Placed;
            if (at == null || app.project == null) return;
            // The film decides how long it takes and how many frames there are, and this only works on the card
            foreach (var dial in at.dials.Where(d => d.name is not ("duration" or "framesPerSecond" or "graphics")))
            {
                double? Mine() => app.project?.dials.LastOrDefault(t => t.name == dial.name)?.value;
                var number = new DoubleField { isDelayed = true };
                void Put() { if (!Typing(number)) number.SetValueWithoutNotify(Mine() ?? dial.value); number.EnableInClassList("turned", Mine() != null); }
                turned.Add(Put);
                number.RegisterValueChangedCallback(e => app.Try(() => app.Edit(() => app.Turn(at.name, dial.name, e.newValue == dial.value || !double.IsFinite(e.newValue) ? null : e.newValue))));
                var row = Row(dials, DialText(dial.name) + (dial.unit == "" ? "" : $" ({dial.unit})"));
                row.Add(number);
                if (dial.name == "seed")
                {
                    var random = new Button(() => app.Try(app.RandomSeed)) { text = "Random seed" };
                    row.Add(random);
                    row.AddToClassList("seed");
                    Explain(random, "Gives the explosion another random seed, so its folds and cracks turn out different. The number is saved with the project. Go back to one you liked by typing it, or with Undo");
                }
                Explain(row, $"{char.ToUpperInvariant(dial.what[0])}{dial.what[1..]}. The standard is {dial.value.ToString(CultureInfo.InvariantCulture)}");
            }
        }
        static string DialText(string name) => name switch
        {
            "airCell" => "Cell size", "stepSafety" => "Time step size", "fuelBits" => "Fuel particles", "fingers" => "Fuel finger width", "soot" => "Soot amount", "sootBurns" => "Soot burn rate",
            "backscatter" => "Added turbulence", "slowSound" => "Slow sound down", "calm" => "Let calm air sleep", "space" => "Extra air", "breaks" => "Buildings break", "burning" => "Walls burn", "wallDust" => "Dust from walls", "seed" => "Seed", _ => Words(name),
        };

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
            float scale = Mathf.Max(0.5f, Mathf.Min(Screen.dpi / 96, Mathf.Min(Screen.width / 1200f, Screen.height / 680f)));
            if (panel.scale != scale) panel.scale = scale;
            if (dialsOf != app.project) ShowScenes();
            lockUp();
            Fly();
            foreach (var each in sync) each();
            foreach (var each in turned) each();
            var project = app.project;
            int tab = app.state.tab;
            title.text = project != null ? app.state.project : app.state.run != "" ? RunText(app.state.run) : "";

            // What's laid over the picture
            float cell = (float)app.DialOf("airCell");
            (schematic.view, schematic.things, schematic.selected) = (app.Seen, project != null ? project.things : Array.Empty<Thing>(), tab == 0 ? app.selected : null);
            schematic.film = tab == 0 && project != null && !app.state.through ? app.view : null;
            schematic.holds = holdsCamera ??= new[] { app.camera, app.aim };
            schematic.shape = tab == 0 && project != null ? (float)project.Size.Wide / project.Size.High : 0;
            schematic.show = tab == 0 ? project != null ? Schematic.Parts.Grid | Schematic.Parts.Things | Schematic.Parts.Air : 0 : tab == 1 ? (Schematic.Parts)app.state.overlays : tab == 3 ? (Schematic.Parts)app.state.overlays | Schematic.Parts.Grid : 0;
            schematic.air = project?.Air(cell, (float)app.DialOf("space")) ?? default;
            schematic.faint = view.image != null;
            schematic.horizon = app.photo != null && app.Seen == app.view;
            schematic.model = app.ModelOf;
            schematic.MarkDirtyRepaint();
            empty.text = tab == 0 && project == null ? "This older explosion has no scene to change. Make a project with File > New or open project"
                : tab is 1 or 3 && app.Frames == 0 ? "Nothing calculated yet. Press Run" : tab == 2 && app.filmFile == "" ? "No film yet. Turn on Render the film under Steps, and press Run" : "";
            legend.style.display = tab == 3 && app.Frames > 0 && !app.Filming ? DisplayStyle.Flex : DisplayStyle.None;
            for (int n = 0; n < tabs.Length; n++) tabs[n].EnableInClassList("open", n == tab);

            // The scene
            int count = project?.things.Count ?? 0;
            int names = project == null ? 0 : project.things.Aggregate(count, (sum, t) => sum * 31 + t.name.GetHashCode());
            if (listedOf != project?.things || names != listed)
            {
                (things.itemsSource, listed, listedOf) = (project?.things.Append(app.camera).ToList(), names, project?.things);
                things.Rebuild();
            }
            int chosen = app.selected != null && things.itemsSource != null ? things.itemsSource.IndexOf(app.selected) : -1;
            if (things.selectedIndex != chosen) things.SetSelectionWithoutNotify(chosen < 0 ? Array.Empty<int>() : new[] { chosen });
            noThings.text = project == null ? "No project is open." : count == 0 ? "Empty. Add a bomb to begin." : "";
            noThings.style.display = noThings.text == "" ? DisplayStyle.None : DisplayStyle.Flex;
            foreach (var each in adds) each.SetEnabled(project != null && !app.Rendering);
            exact.SetEnabled(project != null);
            var size = schematic.air.size;
            double cells = project == null ? 0 : Math.Ceiling(size.x / cell) * Math.Ceiling(size.y / cell) * Math.Ceiling(size.z / cell) / 1e6;
            cost.text = project == null ? "" : string.Format(CultureInfo.InvariantCulture, "{0:0.0} million cells{1}", cells, cells > 60 ? ". That's too many: make the cells larger" : cells > 15 ? ". This takes long" : "");
            cost.style.color = cells > 60 ? new Color(1, 0.5f, 0.4f) : new StyleColor(StyleKeyword.Null);
            Inspect();

            // What it's doing
            bool busy = app.Busy;
            render.text = busy ? "Stop" : "Run";
            render.SetEnabled(busy || project != null || app.Frames > 1);
            if (Time.unscaledTime - counted > 0.5f)
            {
                counted = Time.unscaledTime;
                var work = app.Doing();
                bar.style.visibility = work == null ? Visibility.Hidden : Visibility.Visible;
                if (work != null)
                {
                    filled.style.width = Length.Percent(100f * work.done / Mathf.Max(work.all, 1));
                    progress.text = work.what + (work.all > 1 ? $"   {work.done} of {work.all} frames" : "");
                    left.text = app.Previewing && !app.Busy ? "" : Left(work.left) + (work.film > 0 && work.left >= 0 ? $", then {Math.Max(1, Math.Round(work.film / 60)):0} min for the film" : "");
                }
            }
            // Playing
            play.SetEnabled(app.ShownFrames > 1);
            frames.SetEnabled(app.ShownFrames > 1);
            play.text = app.state.playing ? "Pause" : "Play";
            frames.SetValueWithoutNotify(app.ShownFrame); // before its end moves, or it thinks that you moved it
            (frames.lowValue, frames.highValue) = (0, Mathf.Max(app.ShownFrames - 1, 1));
            speed.SetValueWithoutNotify(SpeedText(app.state.speed));
            string waits = tab is 1 or 3 && app.Drawn < app.Frames && app.state.playing && !app.Filming ? $"   Drawing {app.Drawn} of {app.Frames}" : "";
            time.text = string.Format(CultureInfo.InvariantCulture, "{0:0.00} of {1:0.00} s{2}", app.ShownTime, app.ShownLength, waits);
            if (help.text == "" || help.text == lastStatus) help.text = lastStatus = app.status != "" ? app.status : app.Rendering ? "Most of the window is off while the film is made. Press Stop if you want to change something" : "Point at anything to see what it does";
        }
        /// <summary>In words, and not more exact than it is.</summary>
        static string Left(double seconds)
        {
            if (seconds < 0) return "Estimating the time left";
            if (seconds < 8) return "A few seconds left";
            if (seconds < 55) return $"About {Math.Ceiling(seconds / 10) * 10:0} s left";
            double minutes = Math.Max(1, Math.Round(seconds / 60));
            return minutes < 60 ? $"About {minutes:0} min left" : $"About {Math.Floor(minutes / 60):0} h {minutes % 60:0} min left";
        }

        readonly VisualElement bar, filled;
        readonly Label left;
        float counted = -1;
        int listed;
        List<Thing> listedOf;
        Thing[] holdsCamera;
        string lastStatus = "";

        public void Dispose() => Object.DestroyImmediate(made);
    }
}
