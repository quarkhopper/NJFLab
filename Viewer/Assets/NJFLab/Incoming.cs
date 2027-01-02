using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace NJFLab.Viewer
{
    /// <summary>
    /// Files that somebody dropped on the window: they choose what to import, and that's copied to the folder "files" of the project. An agent can
    /// list and add what's in that folder by its name, and nothing outside of it.
    /// </summary>
    public sealed partial class App
    {
        /// <summary>A kind of file that can go in a project.</summary>
        sealed class Comes { public string Word; public string[] Ends; public Func<App, string, IEnumerator> Add; }
        static readonly Comes[] Kinds =
        {
            new() { Word = "Model", Ends = new[] { ".fbx" }, Add = (app, file) => app.Importing(file, app.state.project) },
            new() { Word = "Photo behind it", Ends = new[] { ".jpg", ".jpeg", ".png" }, Add = (app, file) => { app.AddPhoto(file); return null; } },
        };
        static Comes KindOf(string file) => Kinds.FirstOrDefault(k => k.Ends.Contains(Path.GetExtension(file).ToLowerInvariant()));

        /// <summary>A file that can be imported. Only one photo can be behind it, so at most one of those is chosen.</summary>
        public sealed class Found { public string file, name, kind; public long size; public bool chosen, alone; }
        const int Most = 300, Deepest = 8; // files in the list, and folders in folders

        /// <summary>What the window asks about now, or null.</summary>
        public List<Found> found;
        /// <summary>If there was more than the list shows.</summary>
        public bool foundMore;
        Task<List<Found>> looking;

        public void Drop(string[] paths)
        {
            if (project == null) throw new InvalidOperationException("Open or make a project first, and then drop it again");
            if (Rendering) throw new InvalidOperationException("A film is being made. Drop it again when it's done");
            if (looking != null) return;
            status = "Looking what's in there";
            looking = Task.Run(() => LookIn(paths));
        }

        static List<Found> LookIn(string[] paths)
        {
            var all = new List<Found>();
            foreach (string path in paths)
                if (Directory.Exists(path)) Folder(path, Path.GetDirectoryName(path) ?? path, 0);
                else File(path, Path.GetFileName(path));
            return all.OrderBy(f => f.alone).ThenBy(f => f.name, StringComparer.OrdinalIgnoreCase).ToList();

            void File(string file, string name)
            {
                if (KindOf(file) is { } kind && all.Count <= Most) all.Add(new Found { file = file, name = name, kind = kind.Word, alone = kind != Kinds[0], size = new FileInfo(file).Length });
            }
            void Folder(string folder, string from, int deep)
            {
                try
                {
                    foreach (string file in Directory.EnumerateFiles(folder)) File(file, Path.GetRelativePath(from, file));
                    if (deep < Deepest) foreach (string next in Directory.EnumerateDirectories(folder)) Folder(next, from, deep + 1);
                }
                catch (Exception e) when (e is UnauthorizedAccessException or IOException) { } // not ours to look in
            }
        }

        /// <summary>Each frame: is something dropped, or found?</summary>
        void LookForDrops()
        {
            if (Dropped.Take() is { Length: > 0 } paths) Try(() => Drop(paths));
            if (looking is not { IsCompleted: true }) return;
            var done = looking;
            looking = null;
            Try(() =>
            {
                status = "";
                var all = done.Result;
                if (all.Count == 0) throw new InvalidOperationException($"There's nothing in there that Porkshop can use. It takes {string.Join(", ", Kinds.SelectMany(k => k.Ends))}");
                foundMore = all.Count > Most;
                found = all.Take(Most).ToList();
                // One file is clear, and so is a folder with one model
                if (found.Count(f => !f.alone) == 1) found.First(f => !f.alone).chosen = true;
                else if (found.Count == 1) found[0].chosen = true;
            });
        }

        public void Choose(Found one, bool on)
        {
            if (on && one.alone) foreach (var other in found.Where(f => f.alone)) other.chosen = false;
            one.chosen = on;
        }

        /// <summary>Imports what's chosen, one after the other.</summary>
        public void TakeFound()
        {
            var files = found.Where(f => f.chosen).Select(f => f.file).ToList();
            found = null;
            if (files.Count > 0) StartCoroutine(Adding(files));
        }

        string FilesFolder => Path.Combine(Home, "files");
        public string[] Files => project == null || !Directory.Exists(FilesFolder) ? Array.Empty<string>() : Directory.GetFiles(FilesFolder).Where(f => KindOf(f) != null).Select(Path.GetFileName).ToArray();

        /// <summary>Puts a file from the folder "files" in the scene. Only a name from that list counts, so never a path.</summary>
        public void AddFile(string name)
        {
            if (!Files.Contains(name)) throw new ArgumentException($"There's no file called {name} in this project. There is: {(Files.Length == 0 ? "nothing yet" : string.Join(", ", Files))}");
            StartCoroutine(Adding(new List<string> { Path.Combine(FilesFolder, name) }));
        }

        IEnumerator Adding(List<string> files)
        {
            string into = state.project;
            foreach (string file in files)
            {
                while (importing != null) yield return null;
                if (state.project != into) yield break;
                string mine = Path.Combine(FilesFolder, Path.GetFileName(file)); // the one it came from is used, because the pictures of a model are next to that
                Task copy = Task.CompletedTask;
                if (Path.GetFullPath(mine) != Path.GetFullPath(file))
                {
                    status = $"Copying {Path.GetFileName(file)}";
                    Directory.CreateDirectory(FilesFolder);
                    copy = Task.Run(() => File.Copy(file, mine, true)); // the folder holds the newest one
                }
                while (!copy.IsCompleted) yield return null;
                IEnumerator steps = null;
                Try(() => { if (copy.IsFaulted) throw copy.Exception.InnerException; steps = KindOf(mine).Add(this, file); });
                if (steps != null) yield return steps;
            }
        }
    }
}
