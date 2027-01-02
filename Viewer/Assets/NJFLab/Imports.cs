using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>Models and photos that come from outside.</summary>
    public sealed partial class App
    {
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
                var made = new Thing { kind = Thing.Model, name = name, model = model, wide = Mathf.Max(file.size.x, 0.01f), high = Mathf.Max(file.size.y, 0.01f), deep = Mathf.Max(file.size.z, 0.01f) };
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
    }
}
