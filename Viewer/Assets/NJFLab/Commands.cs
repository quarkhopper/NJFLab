using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>What other programs can ask the app, over Api.cs. Each one is a line in a table, and does the same as a button.</summary>
    public sealed partial class App
    {
        [Serializable] sealed class Asked { public string run, scene; public string name, file, notes, hold, old = ""; public bool right, shift, on; public int tab = -1, size = -1, filmSpeed = -1, level = -1; public float seconds = -1; public List<Thing> things;
            public int frame = -1, playing = -1, width = 1920, height = 1080; public float speed = -1, x, y, toX = -1, toY = -1, scroll; public List<Turned> dials = new(); }
        [Serializable]
        sealed class Told
        {
            public State state; public Look look; public View view; public Project project; public Work work; public string film;
            public int frames, drawn, done; public double time; public bool calculating, ready; public string status, wrong, says, replaces;
        }

        sealed class Call
        {
            public Api.Request request; public Asked asked = new(); public string body;
            /// <summary>Only what's in the request changes.</summary>
            public void Over(object what) => JsonUtility.FromJsonOverwrite(body, what);
        }
        static T Needs<T>(T what, string question) where T : class => what ?? throw new ArgumentException(question);

        Dictionary<string, Action<Call>> changes, answers;

        /// <summary>After these it answers with the whole state.</summary>
        Dictionary<string, Action<Call>> Changes() => new()
        {
            ["GET /state"] = _ => { },
            ["POST /agent"] = c => { state.agentOpen = true; StartCoroutine(agent.Send(c.asked.name ?? "")); },
            ["POST /open"] = c => { FindRuns(); OpenOld(Needs(c.asked.run, "Which run?")); },
            ["POST /play"] = c =>
            {
                if (c.asked.speed > 0) state.speed = c.asked.speed;
                if (c.asked.playing >= 0) Play(c.asked.playing > 0);
                if (c.asked.frame >= 0) Seek(c.asked.frame);
            },
            ["POST /look"] = c => { c.Over(look); LookChanged(); },
            ["POST /view"] = c => { c.Over(view); ViewChanged(); },
            ["POST /free"] = c => { if (project == null) return; c.Over(project.free); LookThrough(false); SeenChanged(); },
            ["POST /through"] = c => LookThrough(c.asked.on),
            ["POST /dials"] = c => TurnAll(c.asked),
            ["POST /run"] = c => { TurnAll(c.asked); StartScene(); },
            ["POST /stop"] = _ => Stop(),
            ["POST /project"] = c => OpenProject(c.asked.name, true),
            ["POST /details"] = c => { if (c.asked.name != null) Rename(c.asked.name); if (c.asked.notes != null && project != null) Edit(() => project.notes = c.asked.notes); },
            ["POST /things"] = c => Edit(() => { project.things = Needs(c.asked.things, "Which things?"); selected = null; }),
            ["POST /tab"] = c => ShowTab(c.asked.tab),
            ["POST /preview"] = c => SetPreview(c.asked.on),
            ["POST /simulate"] = _ => Simulate(),
            ["POST /exact"] = c => SetExact(c.asked.level),
            ["POST /seed"] = _ => RandomSeed(),
            ["POST /steps"] = c => Edit(() => c.Over(project)),
            ["POST /runsteps"] = c => Run(c.asked.old),
            ["POST /render"] = c =>
            {
                if (project != null)
                    Edit(() =>
                    {
                        if (c.asked.seconds > 0) project.seconds = c.asked.seconds;
                        if (c.asked.filmSpeed >= 0) project.speed = c.asked.filmSpeed;
                        if (c.asked.size >= 0) project.size = c.asked.size;
                    });
                RenderFilm();
            },
            ["POST /film"] = c => Film(c.asked.width, c.asked.height, c.asked.speed > 0 ? c.asked.speed : 1),
            ["POST /still"] = _ => Still(),
            ["POST /import"] = c => ImportModel(Needs(c.asked.file, "Which file?")),
            ["POST /drop"] = c => Drop(new[] { Needs(c.asked.file, "Which file or folder?") }),
            ["POST /photo"] = c => { if (c.asked.file == "") RemovePhoto(); else AddPhoto(Needs(c.asked.file, "Which file?")); },
            ["POST /export"] = c => Export(Here(Needs(c.asked.file, "To which file?"), ".mp4")),
            ["POST /report"] = c => ExportReport(Here(Needs(c.asked.file, "To which file?"), ".zip"), c.asked.notes ?? ""),
            ["POST /click"] = c => StartCoroutine(screen.Click(new Vector2(c.asked.x, c.asked.y), c.asked.toX < 0 ? new Vector2(c.asked.x, c.asked.y) : new Vector2(c.asked.toX, c.asked.toY), c.asked.right, c.asked.shift, c.asked.scroll, c.asked.hold)),
            ["POST /refresh"] = _ => Refresh(),
        };

        /// <summary>These have an answer of their own.</summary>
        Dictionary<string, Action<Call>> Answers() => new()
        {
            ["GET /scenes"] = c => c.request.Answer(JsonUtility.ToJson(scenes, true)),
            ["GET /tools"] = c => c.request.Answer(Json.Write(tools.List("inputSchema"))),
            ["GET /runs"] = c => c.request.Answer("[" + string.Join(",", runs.Select(r => $"\"{r}\"")) + "]"),
            ["GET /view"] = c => c.request.Answer(Png(pictures.TryGetValue(state.frame, out var now) ? now : throw new InvalidOperationException("It's still being drawn")), "image/png"),
            ["GET /picture"] = c => StartCoroutine(Picture(c.request)),
            ["POST /quit"] = c => { c.request.Answer("{}"); Application.Quit(); },
            ["POST /tool"] = UseTool,
        };

        void Handle(Api.Request request)
        {
            (changes, answers) = (changes ?? Changes(), answers ?? Answers());
            try
            {
                var call = new Call { request = request, body = request.body.Trim() };
                if (answers.TryGetValue(request.what, out var answer))
                {
                    answer(call);
                    return;
                }
                if (!changes.TryGetValue(request.what, out var change))
                {
                    request.Answer(JsonUtility.ToJson(new Told { wrong = "There is: " + string.Join(", ", answers.Keys.Concat(changes.Keys)) }), 404);
                    return;
                }
                if (call.body != "") call.Over(call.asked);
                change(call);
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

        void TurnAll(Asked asked)
        {
            if (asked.scene == null) return;
            var scene = scenes.scenes.FirstOrDefault(s => s.name == asked.scene) ?? throw new ArgumentException($"There's no scene called {asked.scene}");
            foreach (var dial in asked.dials)
                if (scene.dials.All(d => d.name != dial.name)) throw new ArgumentException($"{scene.name} has no dial called {dial.name}");
            state.scene = scene.name;
            foreach (var dial in asked.dials) Turn(scene.name, dial.name, dial.value);
        }

        void UseTool(Call c)
        {
            var call = Json.Read(c.body);
            string tool = call.Get<string>("name") ?? "";
            status = exported = $"An agent uses {tool.Replace('_', ' ')}";
            StartCoroutine(tools.Run(tool, call.Get<Dictionary<string, object>>("arguments") ?? new(), r =>
            {
                var answer = Json.Of(("text", r.text), ("wrong", r.wrong));
                if (r.jpg != null) answer["jpg"] = Convert.ToBase64String(r.jpg);
                c.request.Answer(Json.Write(answer));
            }));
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
    }
}
