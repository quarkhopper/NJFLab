using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>Projects: what's in the scene, changing it with undo, and their folders.</summary>
    public sealed partial class App
    {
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
            (project.photo, project.photoWide, project.photoHigh) = (was.photo, was.photoWide, was.photoHigh);
            selected = at >= 0 && at < project.things.Count ? project.things[at] : null;
            return unsaved = true;
        }
        public void Add(string kind) => Edit(() =>
        {
            if (kind == Thing.Light && project.things.Count(t => t.IsLight) >= FilmPlayer.MostLamps) throw new InvalidOperationException($"A scene can have {FilmPlayer.MostLamps} lights at most");
            var (_, word, high) = Thing.Kinds.First(k => k.Kind == kind);
            string name = word;
            for (int n = 2; project.things.Any(t => t.name == name); n++) name = $"{word} {n}";
            project.things.Add(selected = new Thing { kind = kind, name = name, x = Mathf.Round(Seen.x), y = high, z = Mathf.Round(Seen.z) });
            ShowTab(0);
        });
        public void Delete(Thing t) => Edit(() => { project.things.Remove(t); if (selected == t) selected = null; });
        public void Duplicate(Thing t) => Edit(() => { var made = t.Copy(); made.name += " copy"; made.x += Mathf.Max(1, t.IsBox || t.IsModel ? t.wide : 2); project.things.Add(made); selected = made; });
        /// <summary>Another roll of the dice: the same scene with other folds and cracks.</summary>
        public void RandomSeed() => Edit(() => Turn(Project.Scene, "seed", UnityEngine.Random.Range(1, 1000000)));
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
    }
}
