using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>Imported buildings that can break, cut in shards that each go along with a piece of wall. Breaking.cs in the simulator says what's in the file.</summary>
    public sealed class Shards
    {
        sealed class Part { public int model, part, surface; public Vector3[] points, normals, at, facing; public int[] piece; public bool[] late; public Vector2[] scorch; public Mesh mesh; public GameObject shown; }

        const int Late = 1 << 30; // the same as in Breaking.cs
        readonly List<Vector3> was = new();
        readonly List<Part> lists = new();
        readonly string folder;
        int read;                       // how many frames had their new shards read
        GameObject shown;

        /// <summary>Null if nothing in this run can break.</summary>
        public static Shards Load(string folder)
        {
            string file = Path.Combine(folder, "shards.njs");
            return File.Exists(file) ? new Shards(folder, file) : null;
        }

        Shards(string folder, string file)
        {
            this.folder = folder;
            Read(file);
        }

        void Read(string file)
        {
            using var from = new BinaryReader(new MemoryStream(File.ReadAllBytes(file)));
            int kind = from.ReadInt32();
            if (kind != 0x31534A4E && kind != 0x32534A4E) throw new InvalidDataException($"{file} doesn't have the shards of a building"); // NJS1 or NJS2
            int first = kind == 0x32534A4E ? from.ReadInt32() : 0;
            if (first < was.Count) throw new InvalidDataException($"{file} starts with a piece that's already there");
            while (was.Count < first) was.Add(default); // those split again before anybody saw them
            Vector3 Three() => new(from.ReadSingle(), from.ReadSingle(), from.ReadSingle());
            for (int n = from.ReadInt32(); n > 0; n--) was.Add(Three());
            for (int n = from.ReadInt32(); n > 0; n--)
            {
                var l = new Part { model = from.ReadInt32(), part = from.ReadInt32() };
                lists.Add(l);
                int count = from.ReadInt32();
                l.surface = from.ReadInt32();
                (l.points, l.normals, l.at, l.facing, l.piece) = (new Vector3[count], new Vector3[count], new Vector3[count], new Vector3[count], new int[count]);
                for (int i = 0; i < count; i++) (l.points[i], l.piece[i]) = (Three(), from.ReadInt32());
                l.late = new bool[count];
                for (int i = l.surface; i < count; i++) if (l.piece[i] >= Late) (l.late[i], l.piece[i]) = (true, l.piece[i] - Late);
                for (int i = 0; i < count; i += 3) l.normals[i] = l.normals[i + 1] = l.normals[i + 2] = Vector3.Cross(l.points[i + 1] - l.points[i], l.points[i + 2] - l.points[i]).normalized;
            }
        }

        /// <param name="frame">Which frame it is, because what split before it has shards of its own.</param>
        /// <param name="paint">The material of a part of a model.</param>
        /// <param name="colors">A color for each piece, if the material shows them.</param>
        /// <param name="burnt">FrameFile.Burnt: two numbers for the sides of each piece, and two for its broken edges, that older runs don't have. Charring goes in u and heat in v, and the strips of Scorch say what that looks like.</param>
        public void Show(Transform under, int frame, float[] moved, System.Func<int, int, Material> paint, Color[] colors = null, float[] burnt = null)
        {
            for (; read <= frame; read++)
            {
                string file = Path.Combine(folder, $"{read:00000}.njs");
                if (File.Exists(file)) Read(file);
            }
            if (shown == null)
            {
                shown = new GameObject("Shards");
                shown.transform.SetParent(under, false);
            }
            foreach (var l in lists)
            {
                if (l.mesh == null)
                {
                    var made = new GameObject("Shards", typeof(MeshFilter), typeof(MeshRenderer));
                    made.transform.SetParent(shown.transform, false);
                    l.shown = made;
                    l.mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, vertices = l.points };
                    l.mesh.MarkDynamic();
                    var all = new int[l.points.Length];
                    for (int i = 0; i < all.Length; i++) all[i] = i;
                    l.mesh.SetTriangles(all, 0);
                    made.GetComponent<MeshFilter>().sharedMesh = l.mesh;
                }
                l.shown.GetComponent<MeshRenderer>().sharedMaterial = paint(l.model, l.part);
            }
            shown.SetActive(true);
            int count = Mathf.Min(was.Count, moved.Length / 7);
            var turns = new Quaternion[count];
            var places = new Vector3[count];
            var gone = new bool[count];  // it split, and its bits are pieces of their own
            var whole = new bool[count]; // it's still where it was, so nobody sees how thick the wall is
            var near = new bool[count];  // it moved, but it's still about there
            for (int p = 0; p < count; p++)
            {
                places[p] = new Vector3(moved[7 * p], moved[7 * p + 1], moved[7 * p + 2]);
                turns[p] = new Quaternion(moved[7 * p + 3], moved[7 * p + 4], moved[7 * p + 5], moved[7 * p + 6]);
                gone[p] = turns[p].x == 0 && turns[p].y == 0 && turns[p].z == 0 && turns[p].w == 0;
                whole[p] = (places[p] - was[p]).sqrMagnitude < 1e-4f && Mathf.Abs(turns[p].w) > 0.9998f;
                near[p] = (places[p] - was[p]).sqrMagnitude < 0.09f;
            }
            foreach (var l in lists)
            {
                // In an earlier frame none of these are there yet
                if (l.points.Length > 0 && l.piece[0] >= count) { l.shown.SetActive(false); continue; }
                l.shown.SetActive(true);
                System.Threading.Tasks.Parallel.For(0, l.points.Length / 3, t =>
                {
                    for (int i = 3 * t; i < 3 * t + 3; i++)
                    {
                        int p = l.piece[i];
                        bool stays = p < 0;
                        if (!stays && gone[p]) { l.at[i] = Vector3.zero; continue; }
                        l.at[i] = i >= l.surface && (stays || whole[p] || l.late[i] && near[p]) ? Vector3.zero : stays ? l.points[i] : places[p] + turns[p] * (l.points[i] - was[p]);
                        l.facing[i] = stays ? l.normals[i] : turns[p] * l.normals[i];
                    }
                });
                l.mesh.SetVertices(l.at);
                l.mesh.SetNormals(l.facing);
                if (colors != null)
                {
                    var each = new Color[l.points.Length];
                    for (int i = 0; i < each.Length; i++) each[i] = l.piece[i] >= 0 && l.piece[i] < count ? colors[l.piece[i]] : Forces.Calm.linear;
                    l.mesh.SetColors(each);
                }
                if (burnt != null)
                {
                    l.scorch ??= new Vector2[l.points.Length];
                    int each = count > 0 && burnt.Length >= 4 * count ? 4 : 2;
                    System.Threading.Tasks.Parallel.For(0, l.points.Length, i =>
                    {
                        int p = l.piece[i];
                        if (p < 0 || each * (p + 1) > burnt.Length) { l.scorch[i] = Vector2.zero; return; }
                        float hot = burnt[each * p], gone = burnt[each * p + 1];
                        // What only shows once it broke is the back and the edges
                        if (each == 4 && i >= l.surface) (hot, gone) = (Mathf.Max(hot, burnt[4 * p + 2]), Mathf.Max(gone, burnt[4 * p + 3]));
                        l.scorch[i] = Scorch.At(l.points[i], hot, gone);
                    });
                    l.mesh.SetUVs(0, l.scorch);
                }
                l.mesh.RecalculateBounds();
            }
        }

        public void Hide(bool gone)
        {
            if (shown == null) return;
            if (!gone) { shown.SetActive(false); return; }
            foreach (var l in lists) { Object.DestroyImmediate(l.mesh); l.mesh = null; }
            Object.DestroyImmediate(shown);
            shown = null;
        }
    }
}
