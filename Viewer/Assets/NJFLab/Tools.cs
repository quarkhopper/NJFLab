using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>
    /// Everything that an agent can do with the app, and nothing else. The agent window and the MCP server both use this list, and each
    /// value is checked here. There's no tool that reads or writes a file somebody names, and none that clicks in the window.
    /// What takes long asks the user first, in the window.
    /// </summary>
    public sealed class Tools
    {
        /// <summary>A slider of the window, so an agent finds the same names and limits as the user.</summary>
        public sealed class Knob { public string name, what; public float low, high; public Func<float> get; public Action<float> set; }
        public readonly List<Knob> knobs = new();

        public sealed class Result { public string text = ""; public byte[] jpg; public bool wrong; }

        sealed class Tool
        {
            public string name, what;
            /// <summary>It changes something, so it can't be used while a film is made.</summary>
            public bool changes;
            public Dictionary<string, object> takes;
            public Func<Dictionary<string, object>, Result, IEnumerator> run;
        }

        readonly App app;
        readonly List<Tool> all = new();

        static Dictionary<string, object> Number(string what, double low, double high) => Json.Of(("type", "number"), ("description", $"{what}. From {low.ToString(CultureInfo.InvariantCulture)} to {high.ToString(CultureInfo.InvariantCulture)}"));
        static Dictionary<string, object> Text(string what) => Json.Of(("type", "string"), ("description", what));
        static Dictionary<string, object> OneOf(string what, IEnumerable<string> names) => Json.Of(("type", "string"), ("description", what), ("enum", names.ToArray()));
        static readonly Dictionary<string, object> Settings = Json.Of(("type", "array"), ("description", "What to change. Leave out the value to go back to the standard, if it has one"),
            ("items", Json.Of(("type", "object"), ("properties", Json.Of(("name", Text("The exact name, from list_settings")), ("value", Json.Of(("type", "number"))))), ("required", new[] { "name" }))));

        /// <summary>The numbers of something in the scene, with the same limits as in the Inspector.</summary>
        static readonly (string Name, string For, string What, float Low, float High, Func<Thing, float> Get, Action<Thing, float> Set)[] Parts =
        {
            ("x", "", "Left and right, in m from the middle", -1000, 1000, t => t.x, (t, v) => t.x = v),
            ("y", "", "Height in m: the middle of a bomb or light, and the underside of a box", 0, 1000, t => t.y, (t, v) => t.y = v),
            ("z", "", "Front and back, in m from the middle", -1000, 1000, t => t.z, (t, v) => t.z = v),
            ("fuel", Thing.Bomb, "Jet fuel of a bomb, in kg. A ton is 1000", 0.01f, 100000, t => t.fuel, (t, v) => t.fuel = v),
            ("delay", Thing.Bomb, "When a bomb goes off, in s after the start", 0, 120, t => t.delay, (t, v) => t.delay = v),
            ("width", Thing.Box, "Width of a box, in m along x", 0.01f, 1000, t => t.wide, (t, v) => t.wide = v),
            ("height", "box model", "Height of a box or a model, in m. A model keeps its shape", 0.01f, 1000, t => t.high, (t, v) => { if (t.IsModel) t.Resize(v); else t.high = v; }),
            ("depth", Thing.Box, "Depth of a box, in m along z", 0.01f, 1000, t => t.deep, (t, v) => t.deep = v),
            ("turned", "box model", "How far a box or a model is turned, seen from above, in degrees", -360, 360, t => t.turn, (t, v) => t.turn = v),
            ("fixed_to_ground", Thing.Model, "How well a model is fixed to the ground in %. 100 is a foundation that never lets go, 1 lets go when something hits it. Below 0 goes by what it is: 1 for characters and 100 for the rest", -1, 100, t => t.grip, (t, v) => t.grip = v),
            ("seams", Thing.Model, "How strong a model is where its panels, walls and materials meet, in % of normal", 1, 2000, t => t.seams, (t, v) => t.seams = v),
            ("reach", Thing.Light, "How far away a light can be, in m, and still light up something white completely. Twice as far is four times as bright", 0, 1000, t => t.reach, (t, v) => t.reach = v),
            ("color", Thing.Light, "Color of a light in degrees: 0 red, 30 orange, 60 yellow, 120 green, 240 blue, 300 purple", 0, 360, t => t.hue, (t, v) => t.hue = v),
            ("color_strength", Thing.Light, "How strong the color of a light is: 0 is white", 0, 1, t => t.tint, (t, v) => t.tint = v),
        };

        public Tools(App app)
        {
            this.app = app;
            var none = new Dictionary<string, object>();
            void Add(string name, string what, bool changes, Dictionary<string, object> takes, string[] needs, Func<Dictionary<string, object>, Result, IEnumerator> run) =>
                all.Add(new Tool { name = name, what = what, changes = changes, run = run, takes = Json.Of(("type", "object"), ("properties", takes), ("required", needs ?? Array.Empty<string>())) });
            // Most are done at once
            void Now(string name, string what, bool changes, Dictionary<string, object> takes, string[] needs, Func<Dictionary<string, object>, string> run) =>
                Add(name, what, changes, takes, needs, (asked, result) => { result.text = run(asked); return null; });

            Now("get_project", "What's in the open project: the scene, the camera, the film settings, the settings that aren't standard, how far a calculation is, and if the explosion still belongs to the scene. Call this first.", false, none, null, _ => Json.Write(Project()));
            Now("read_help", "Looks up one section of the guide of Porkshop. Use it when the user asks how something works, or why a building falls, stands or burns the way it does.", false, Json.Of(("section", Text("Its title, or a word from it. If there's no such section you get all titles"))), new[] { "section" }, a => app.HelpOn(Word(a, "section")));
            Now("list_projects", "The names of all projects.", false, none, null, _ => Json.Write(app.Projects));
            Now("open_project", "Opens a project that exists.", true, Json.Of(("name", Text("From list_projects"))), new[] { "name" }, a =>
            {
                string name = Word(a, "name");
                if (!app.Projects.Contains(name)) throw new ArgumentException($"There's no project called {name}");
                if (app.Busy) throw new InvalidOperationException("Something is being calculated. Wait until it's done, or use stop");
                app.OpenProject(name, false);
                return $"{name} is open";
            });
            Now("list_settings", "All settings of the simulation and of the look, with what they do, their value, and their limits. Settings of the simulation need a new calculation, and the look doesn't.", false, none, null, _ => Json.Write(Json.Of(
                ("simulation", Dials().Select(d => Json.Of(("name", d.name), ("what", d.what), ("unit", d.unit), ("value", app.DialOf(d.name)), ("standard", d.value))).ToList()),
                ("look", knobs.Select(k => Json.Of(("name", k.name), ("what", k.what), ("value", k.get()), ("low", k.low), ("high", k.high))).ToList()))));

            var parts = Parts.ToDictionary(p => p.Name, p => (object)Number(p.What, p.Low, p.High));
            Now("add_thing", "Puts a bomb, a box or a light in the scene. Boxes can't move or break, and block the explosion, so flat ones are walls and roofs. A scene can have 8 lights.", true,
                new Dictionary<string, object>(parts) { ["kind"] = OneOf("What it is", Thing.Kinds.Select(k => k.Kind).ToArray()), ["name"] = Text("What it's called in the list") }, new[] { "kind" }, a =>
            {
                string kind = Word(a, "kind");
                if (Thing.Kinds.All(k => k.Kind != kind)) throw new ArgumentException("The kind has to be bomb, box or light");
                Check(a, kind);
                if (a.ContainsKey("name")) NewName(Word(a, "name"), null);
                app.Add(kind);
                Fill(app.selected, a);
                return $"Added {app.selected.name}: {Json.Write(Of(app.selected))}";
            });
            Now("change_thing", "Changes something in the scene. Only what you give changes.", true,
                new Dictionary<string, object>(parts) { ["name"] = Text("What it's called now"), ["new_name"] = Text("Another name") }, new[] { "name" }, a =>
            {
                var t = Find(a);
                Check(a, t.kind);
                if (a.ContainsKey("new_name")) NewName(Word(a, "new_name"), t);
                app.Remember();
                if (a.ContainsKey("new_name")) t.name = Word(a, "new_name");
                Fill(t, a);
                return $"{t.name} is now {Json.Write(Of(t))}";
            });
            Now("set_material", "Says what a part of an imported model is made of. The parts and the guesses are in get_project. That decides how heavy and strong its walls are, so how they break. Glass breaks first, and Left out takes the part away.", true,
                Json.Of(("name", Text("What the model is called")), ("part", Number("The number of the part", 1, 1000)), ("material", OneOf("What it's made of", ModelFile.Stuffs))), new[] { "name", "part", "material" }, a =>
            {
                var t = Find(a);
                var file = app.ModelOf(t) ?? throw new ArgumentException($"{t.name} isn't a model");
                int part = (int)(Value(a, "part", 1, file.parts.Length) ?? throw new ArgumentException("Which part?")) - 1;
                string to = Word(a, "material");
                if (!ModelFile.Stuffs.Contains(to)) throw new ArgumentException($"The material has to be one of {string.Join(", ", ModelFile.Stuffs)}");
                app.Edit(() => t.SetStuff(part, to, file));
                return $"Part {part + 1} ({file.parts[part].name}) of {t.name} is {to} now";
            });
            Now("set_seam", "Sets how strong a model is where two of its parts meet, in % of normal. Several times 100 between a roof and a wall is like hurricane straps. Without a strength it goes back to that of all seams.", true,
                Json.Of(("name", Text("What the model is called")), ("part", Number("The number of one part", 1, 1000)), ("other_part", Number("The number of the other part", 1, 1000)), ("strength", Number("In % of normal", 1, 2000))), new[] { "name", "part", "other_part" }, a =>
            {
                var t = Find(a);
                var file = app.ModelOf(t) ?? throw new ArgumentException($"{t.name} isn't a model");
                int Part(string of) => (int)(Value(a, of, 1, file.parts.Length) ?? throw new ArgumentException("Which part?")) - 1;
                int one = Part("part"), other = Part("other_part");
                float? to = Value(a, "strength", 1, 2000);
                app.Edit(() => t.SetSeam(one, other, to));
                return $"The seam between part {one + 1} and {other + 1} of {t.name} is {(to is { } v ? $"{v}% of normal" : "like all seams")} now";
            });
            Now("remove_thing", "Takes something out of the scene.", true, Json.Of(("name", Text("What it's called"))), new[] { "name" }, a => { var t = Find(a); app.Delete(t); return $"Removed {t.name}"; });
            Now("change_simulation", "Changes settings of the simulation, by the names under simulation in list_settings. It needs a new calculation after that.", true, Json.Of(("settings", Settings)), new[] { "settings" }, a =>
            {
                var turns = Pairs(a).Select(p => (Dial: Dials().FirstOrDefault(d => d.name == p.Name) ?? throw new ArgumentException($"There's no setting of the simulation called {p.Name}"), p.Value)).ToList();
                if (turns.Any(t => t.Value is { } v && v < 0)) throw new ArgumentException("These settings can't be below 0");
                app.Remember();
                foreach (var (dial, value) in turns) app.Turn(NJFLab.Viewer.Project.Scene, dial.name, value is { } v && v != dial.value ? value : null);
                return "Done: " + string.Join(", ", turns.Select(t => $"{t.Dial.name} {Say(app.DialOf(t.Dial.name))}"));
            });
            Now("set_exactness", "How exact the explosion gets calculated: 1 is a sketch in seconds, 2 a draft that looks and breaks right, 3 proof with fine folds that takes minutes, and 4 final for the film, the slowest. It sets the cells, the fuel particles and the time steps, and keeps them right when a bomb gets larger. Use this instead of changing those one by one.", true,
                Json.Of(("level", Number("Which level", 1, 4))), new[] { "level" }, a =>
            {
                int level = (int)(Value(a, "level", 1, 4) ?? throw new ArgumentException("Which level?"));
                app.SetExact(level);
                return $"{NJFLab.Viewer.Project.Levels[level].Name}. Cells of {Say(app.DialOf("airCell"))} m";
            });
            Now("change_look", "Changes how the explosion looks, by the names under look in list_settings. This never needs a new calculation.", true, Json.Of(("settings", Settings)), new[] { "settings" }, a =>
            {
                var turns = Pairs(a).Select(p => (Knob: knobs.FirstOrDefault(k => k.name == p.Name) ?? throw new ArgumentException($"There's no setting of the look called {p.Name}"), p.Value)).ToList();
                foreach (var (k, value) in turns)
                    if (!(value >= k.low && value <= k.high)) throw new ArgumentException($"{k.name} has to be from {Say(k.low)} to {Say(k.high)}");
                app.Remember(App.Changed.Look);
                foreach (var (k, value) in turns) k.set((float)value.Value);
                return "Done: " + string.Join(", ", turns.Select(t => $"{t.Knob.name} {Say(t.Knob.get())}"));
            });
            Now("change_film", "Changes how long the film is, its speed and its size. Length and speed need a new calculation.", true, Json.Of(("seconds", Number("How long the finished film takes", 0.1, 120)),
                ("speed", OneOf("Slow motion shows less of the explosion in the same time", NJFLab.Viewer.Project.Speeds.Select(s => s.Name))), ("size", OneOf("In pixels", NJFLab.Viewer.Project.Sizes.Select(s => s.Name)))), null, a =>
            {
                float? seconds = Value(a, "seconds", 0.1f, 120);
                int speed = a.ContainsKey("speed") ? Array.FindIndex(NJFLab.Viewer.Project.Speeds, s => s.Name == Word(a, "speed")) : app.project.speed, size = a.ContainsKey("size") ? Array.FindIndex(NJFLab.Viewer.Project.Sizes, s => s.Name == Word(a, "size")) : app.project.size;
                if (speed < 0 || size < 0) throw new ArgumentException("There's no such speed or size");
                app.Edit(() => (app.project.seconds, app.project.speed, app.project.size) = (seconds ?? app.project.seconds, speed, size));
                return $"The film is {Say(app.project.seconds)} s, {NJFLab.Viewer.Project.Speeds[speed].Name}, {NJFLab.Viewer.Project.Sizes[size].Name}. It shows {Say(app.project.seconds * app.project.Slow)} s of the explosion";
            });
            Now("move_camera", "Moves and aims the camera of the film. Only what you give changes. It doesn't need a new calculation.", true, Json.Of(
                ("x", Number("Where the camera is, in m", -1000, 1000)), ("y", Number("How high the camera is, in m", 0.2, 1000)), ("z", Number("Where the camera is, in m", -1000, 1000)),
                ("aim_x", Number("What it looks at, in m", -1000, 1000)), ("aim_y", Number("How high up it looks, in m", -1000, 1000)), ("aim_z", Number("What it looks at, in m", -1000, 1000)),
                ("lens", Number("How much the lens sees from top to bottom, in degrees. Large is a wide angle", 10, 110))), null, a =>
            {
                Vector3 eye = app.view.Eye, aim = app.view.Target;
                float Of(string name, float low, float now) => Value(a, name, low, 1000) ?? now;
                eye = new Vector3(Of("x", -1000, eye.x), Of("y", 0.2f, eye.y), Of("z", -1000, eye.z));
                aim = new Vector3(Of("aim_x", -1000, aim.x), Of("aim_y", -1000, aim.y), Of("aim_z", -1000, aim.z));
                float lens = Value(a, "lens", 10, 110) ?? app.view.lens;
                app.Remember(App.Changed.Camera);
                app.view.Put(eye, aim);
                app.view.lens = lens;
                app.ViewChanged();
                return Json.Write(Camera());
            });
            Add("measure_explosion", "How high and wide the cloud gets and when, how hot it is, when the fire goes out, and if the cloud stays in the picture of the camera. It reads the calculated frames, so that can take half a minute the first time.", false, none, null, Measure);
            Add("fit_camera", "Aims the camera of the film and moves it back until the whole cloud stays in the picture, from the side where it is now.", true, none, null, Fit);
            Add("see_picture", "Shows you a picture of the explosion as the camera of the film sees it, at one moment.", false, Json.Of(("time", Number("The moment, in s of the explosion", 0, 120))), new[] { "time" }, See);
            Add("simulate", "Calculates the explosion again. That can take minutes, so the user has to allow it in the window first. Use get_project to see how far it is.", true, none, null, (_, r) => Long(r, $"calculate this explosion ({Million()} million cells)", app.Simulate, "It's calculating"));
            Add("render_film", "Makes the finished film. It calculates first if the scene changed. That can take minutes, so the user has to allow it in the window first. Use get_project to see how far it is.", true, none, null, (_, r) => Long(r, app.UpToDate ? "render the film" : $"calculate this explosion ({Million()} million cells) and render the film", app.RenderFilm, "It's making the film"));
            Now("stop", "Stops the calculation or the film that's being made.", false, none, null, _ => { if (!app.Busy) return "Nothing was running"; app.Stop(); return "Stopped"; });
            Now("list_files", "The models and photos that the user put in this project, by dropping them on the window. You can only use files from this list.", false, none, null, _ => app.Files.Length == 0 ? "Nothing yet. The user can drop files or a folder on the window" : Json.Write(app.Files));
            Now("add_file", "Puts a file from list_files in the scene: a model next to what's there, or a photo behind the explosion. A model takes a few seconds, so call get_project after that to see its size and materials.", true, Json.Of(("name", Text("From list_files"))), new[] { "name" }, a => { app.AddFile(Word(a, "name")); return "It's being added"; });
            Now("undo", "Takes back the last change.", true, none, null, _ => app.Undo() ? "The last change was taken back" : "There's nothing to undo");
        }

        /// <summary>The list in the shape that both the Claude API and MCP use, except for the name of the last part.</summary>
        public List<object> List(string schema) => all.Select(t => (object)Json.Of(("name", t.name), ("description", t.what), (schema, t.takes))).ToList();

        /// <summary>Runs a tool, and always calls back.</summary>
        public IEnumerator Run(string name, Dictionary<string, object> asked, Action<Result> done)
        {
            var result = new Result();
            IEnumerator steps = null;
            void Safe(Action what) { try { what(); } catch (Exception e) { (result.text, result.wrong, steps) = (e.Message, true, null); } }
            Safe(() =>
            {
                var tool = all.FirstOrDefault(t => t.name == name) ?? throw new ArgumentException($"There's no tool called {name}");
                var known = tool.takes.Get<Dictionary<string, object>>("properties");
                if (asked.Keys.FirstOrDefault(k => !known.ContainsKey(k)) is { } odd) throw new ArgumentException($"{name} doesn't take {odd}");
                if (tool.changes && app.Rendering) throw new InvalidOperationException("A film is being made, so nothing can change until it's done or stopped");
                if (app.project == null && name != "list_projects" && name != "open_project") throw new InvalidOperationException("No project is open. Use list_projects and open_project");
                steps = tool.run(asked, result);
            });
            while (steps != null)
            {
                bool more = false;
                Safe(() => more = steps.MoveNext());
                if (!more) break;
                yield return null;
            }
            done(result);
        }

        // ---------------------------------------------------------------- what's asked

        static string Say(double v) => Math.Round(v, 3).ToString(CultureInfo.InvariantCulture);
        static string Word(Dictionary<string, object> a, string name) => a.Get<string>(name)?.Trim() is { Length: > 0 and < 100 } word ? word : throw new ArgumentException($"{name} has to be a short text");
        static float? Value(Dictionary<string, object> a, string name, float low, float high) =>
            !a.TryGetValue(name, out object v) || v == null ? null : v is double d && d >= low && d <= high ? (float)d : throw new ArgumentException($"{name} has to be a number from {Say(low)} to {Say(high)}");
        static List<(string Name, double? Value)> Pairs(Dictionary<string, object> a)
        {
            var list = a.Get<List<object>>("settings");
            if (list == null || list.Count == 0) throw new ArgumentException("Which settings?");
            return list.Select(p => (p.Get<string>("name") ?? throw new ArgumentException("Each setting needs a name"), p is Dictionary<string, object> o && o.TryGetValue("value", out object v) && v != null ? v is double d ? d : throw new ArgumentException("Each value has to be a number") : (double?)null)).ToList();
        }
        Thing Find(Dictionary<string, object> a) => app.project.things.FirstOrDefault(t => t.name == Word(a, "name")) ?? throw new ArgumentException($"There's nothing called {Word(a, "name")} in the scene");
        void NewName(string name, Thing but) { if (app.project.things.Any(t => t != but && t.name == name)) throw new ArgumentException($"There already is something called {name}"); }
        static void Check(Dictionary<string, object> a, string kind)
        {
            foreach (var p in Parts)
                if (Value(a, p.Name, p.Low, p.High) != null && p.For != "" && !p.For.Split(' ').Contains(kind)) throw new ArgumentException($"A {kind} has no {p.Name}");
        }
        static void Fill(Thing t, Dictionary<string, object> a)
        {
            if (a.ContainsKey("kind") && a.ContainsKey("name")) t.name = Word(a, "name");
            foreach (var p in Parts) if (Value(a, p.Name, p.Low, p.High) is { } v) p.Set(t, v);
        }

        // ---------------------------------------------------------------- what it says

        Dictionary<string, object> Of(Thing t)
        {
            var made = Json.Of(("kind", t.kind), ("name", t.name));
            foreach (var p in Parts) if (p.For == "" || p.For.Split(' ').Contains(t.kind)) made[p.Name] = p.Get(t);
            if (app.ModelOf(t) is { } file)
            {
                (made["width"], made["depth"], made["probable_height"]) = (t.wide, t.deep, file.realHeight > 0 ? file.realHeight : null);
                made["parts"] = file.parts.Select((p, n) => Json.Of(("number", n + 1), ("name", p.name), ("color", "#" + ColorUtility.ToHtmlStringRGB(p.color)), ("m2", Math.Round(p.area * Mathf.Pow(t.high / file.size.y, 2), 1)), ("guess", p.stuff), ("material", t.StuffOf(n, file)))).ToList();
            }
            if (t.links.Count > 0) made["own_seams"] = t.links.Select(l => Json.Of(("part", l.a + 1), ("other_part", l.b + 1), ("strength", l.strength))).ToList();
            return made;
        }
        IEnumerable<DialInfo> Dials() => (app.Placed ?? throw new InvalidOperationException("The simulator is still starting. Try again in a moment")).dials.Where(d => d.name is not ("duration" or "framesPerSecond" or "graphics"));
        Dictionary<string, object> Camera()
        {
            Vector3 eye = app.view.Eye, aim = app.view.Target;
            return Json.Of(("x", eye.x), ("y", eye.y), ("z", eye.z), ("aim_x", aim.x), ("aim_y", aim.y), ("aim_z", aim.z), ("lens", app.view.lens));
        }
        Dictionary<string, object> Project()
        {
            var p = app.project;
            var work = app.Doing();
            return Json.Of(("name", app.state.project), ("notes", p.notes), ("scene", p.things.Select(Of).ToList()), ("camera", Camera()), ("photo_behind_it", p.photo != ""),
                ("film", Json.Of(("seconds", p.seconds), ("speed", NJFLab.Viewer.Project.Speeds[p.speed].Name), ("size", p.Size.Name), ("seconds_of_explosion", p.seconds * p.Slow), ("finished", app.filmFile != ""))),
                ("changed_settings", p.dials.Select(d => Json.Of(("name", d.name), ("value", d.value))).ToList()), ("million_cells", Million()),
                ("explosion", app.state.run == "" ? "Nothing was calculated yet" : app.UpToDate ? "Calculated, and it belongs to this scene" : app.simulation.Running ? "It's being calculated" : "Calculated, but the scene has changed since then"),
                ("busy_with", work == null ? null : Json.Of(("what", work.what), ("frames_done", work.done), ("frames", work.all), ("seconds_left", work.left < 0 ? null : (object)Math.Round(work.left)))));
        }
        string Million()
        {
            float cell = (float)app.DialOf("airCell");
            var size = app.project.Air(cell, (float)app.DialOf("space")).size;
            return Say(Math.Round(size.x / cell * size.y / cell * size.z / cell / 1e6, 1));
        }

        // ---------------------------------------------------------------- what takes a while

        IEnumerator Measure(Dictionary<string, object> _, Result result)
        {
            var work = app.Measure();
            while (!work.IsCompleted) yield return null;
            var m = work.Result;
            var high = m.moments.OrderByDescending(x => x.top).First();
            var broad = m.moments.OrderByDescending(x => x.wide).First();
            var (above, beside) = m.Cut(app.view, app.Shape);
            string When(List<Measured.Moment> cut) => cut.Count == 0 ? "never" : $"in {cut.Count} of {m.moments.Count} moments, from {Say(cut[0].time)} to {Say(cut[^1].time)} s";
            double fireOut = m.FireOut();
            result.text = Json.Write(Json.Of(("belongs_to_this_scene", app.UpToDate), ("seconds_calculated", m.moments[^1].time), ("highest_m", high.top), ("highest_at_s", high.time), ("widest_m", broad.wide), ("widest_at_s", broad.time),
                ("hottest_K", m.moments.Max(x => x.hottest)), ("fire_out_at_s", fireOut < 0 ? "It still burns at the end" : (object)fireOut),
                ("above_the_picture", When(above)), ("beside_the_picture", When(beside)), ("about_beside", "Dust low over the ground is part of the cloud too, and a camera that stands in it always has some beside the picture"),
                ("moments", m.moments.Where((_, n) => n % 3 == 0).Select(x => Json.Of(("s", x.time), ("top_m", x.top), ("wide_m", x.wide), ("fire_m3", x.fire))).ToList())));
        }

        IEnumerator Fit(Dictionary<string, object> _, Result result)
        {
            var work = app.Measure();
            while (!work.IsCompleted) yield return null;
            app.FitCamera(work.Result);
            result.text = "The whole cloud stays in the picture now. " + Json.Write(Camera());
        }

        IEnumerator See(Dictionary<string, object> a, Result result)
        {
            if (app.Rendering) throw new InvalidOperationException("A film is being made. Wait until it's done");
            float time = Value(a, "time", 0, 120) ?? throw new ArgumentException("At which time?");
            if (!app.agent.seesPictures) throw new InvalidOperationException("The user doesn't let agents see pictures. That can be changed in the settings of the agent window");
            app.ShowTab(1);
            if (app.Frames == 0) throw new InvalidOperationException("Nothing was calculated yet");
            app.Play(false);
            app.SeekTime(time);
            float since = Time.unscaledTime;
            while (app.PictureNow == null)
            {
                if (Time.unscaledTime - since > 90) throw new InvalidOperationException("Drawing it takes too long. Try again later");
                yield return null;
            }
            result.jpg = app.Jpg(app.PictureNow, 1280);
            result.text = $"The explosion at {Say(app.Time)} s{(app.UpToDate ? "" : ". The scene has changed since this was calculated")}";
        }

        IEnumerator Long(Result result, string what, Action does, string says)
        {
            if (app.Busy) throw new InvalidOperationException("Something is already being calculated");
            var answer = app.Ask($"An agent wants to {what}. Is that OK?");
            while (answer.yes == null) yield return null;
            if (answer.yes == false) throw new InvalidOperationException("The user didn't allow it");
            does();
            result.text = says;
        }
    }
}
