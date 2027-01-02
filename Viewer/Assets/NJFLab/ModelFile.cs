using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>A model that the simulator imported (Model.cs there writes this file). It's drawn as it is, and the air only sees the cells it goes through.</summary>
    public sealed class ModelFile
    {
        public sealed class Part { public string name, stuff; public Color color; public float area; }

        /// <summary>The same list as in Profile.cs of the simulator.</summary>
        public const string Glass = "Glass", Open = "Left out";
        public static readonly string[] Stuffs = { "Brick", "Concrete", "Reinforced concrete", "Stone", "Plaster", "Wood", "Roof tiles", "Metal", Glass, "Pork", "Hair", "Cloth", Open };
        /// <summary>How much it shines, from 0 to 1.</summary>
        public static float Smooth(string stuff) => stuff switch { Glass => 0.9f, "Metal" => 0.6f, _ => 0.15f };
        /// <summary>The color where it broke, if that isn't the color of the outside: paint is only a thin layer on wood, and behind plaster is more plaster. An assumption.</summary>
        public static Color Inside(string stuff, Color outside) => stuff switch { "Wood" => new(0.69f, 0.52f, 0.34f), "Plaster" => new(0.74f, 0.7f, 0.64f), _ => outside };

        public Vector3 size;
        /// <summary>How high it probably is in reality (m), or 0 if nothing in it says so.</summary>
        public float realHeight;
        public Part[] parts;
        Vector3[] points;
        int[] corners, of;
        Mesh mesh;
        Vector3[] edges;

        static readonly Dictionary<string, ModelFile> known = new();
        /// <summary>Reads it once. Null if it isn't there.</summary>
        public static ModelFile Load(string file)
        {
            if (known.TryGetValue(file, out var had)) return had;
            return known[file] = File.Exists(file) ? new ModelFile(file) : null;
        }

        ModelFile(string file)
        {
            using var from = new BinaryReader(new MemoryStream(File.ReadAllBytes(file)));
            if (from.ReadInt32() != 0x314D4A4E) throw new InvalidDataException($"{Path.GetFileName(file)} isn't a model of Porkshop"); // NJM1
            (points, of, parts) = (new Vector3[from.ReadInt32()], new int[from.ReadInt32()], new Part[from.ReadInt32()]);
            corners = new int[3 * of.Length];
            Vector3 Three() => new(from.ReadSingle(), from.ReadSingle(), from.ReadSingle());
            (size, realHeight) = (Three(), from.ReadSingle());
            for (int n = 0; n < points.Length; n++) points[n] = Three();
            for (int n = 0; n < corners.Length; n++) corners[n] = from.ReadInt32();
            for (int n = 0; n < of.Length; n++) of[n] = from.ReadInt32();
            for (int n = 0; n < parts.Length; n++)
            {
                string name = from.ReadString();
                var c = Three();
                (parts[n] = new Part { name = name, color = new Color(c.x, c.y, c.z).gamma, stuff = from.ReadString(), area = from.ReadSingle() }).color.a = 1;
                from.ReadInt32(); // how many pieces
            }
        }

        /// <summary>Each triangle from both sides, because not every model has its outside on the outside. One part of the mesh for each part of the model.</summary>
        public Mesh Mesh
        {
            get
            {
                if (mesh != null) return mesh;
                var all = new Vector3[6 * of.Length];
                var lists = parts.Select(_ => new List<int>()).ToArray();
                for (int t = 0; t < of.Length; t++)
                    for (int n = 0; n < 6; n++)
                    {
                        all[6 * t + n] = points[corners[3 * t + (n < 3 ? n : 5 - n)]];
                        lists[of[t]].Add(6 * t + n);
                    }
                mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32, vertices = all, subMeshCount = parts.Length };
                for (int n = 0; n < parts.Length; n++) mesh.SetTriangles(lists[n], n);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }
        }
        /// <summary>The mesh without some of its parts.</summary>
        public Mesh Without(Func<int, bool> gone)
        {
            string key = string.Concat(parts.Select((_, n) => gone(n) ? "0" : "1"));
            if (some.TryGetValue(key, out var had) && had != null) return had;
            var made = UnityEngine.Object.Instantiate(Mesh);
            for (int n = 0; n < parts.Length; n++) if (gone(n)) made.SetTriangles(Array.Empty<int>(), n);
            return some[key] = made;
        }
        readonly Dictionary<string, Mesh> some = new();

        /// <summary>The longest edges where the surface bends, two points for each. Enough to see what it is.</summary>
        public Vector3[] Edges
        {
            get
            {
                if (edges != null) return edges;
                const int Most = 400;
                var bends = new Dictionary<(Vector3, Vector3), (Vector3 Normal, bool Sharp)>();
                for (int t = 0; t < of.Length; t++)
                {
                    Vector3 a = points[corners[3 * t]], b = points[corners[3 * t + 1]], c = points[corners[3 * t + 2]], normal = Vector3.Cross(b - a, c - a).normalized;
                    foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
                    {
                        bool first = p.x != q.x ? p.x < q.x : p.y != q.y ? p.y < q.y : p.z < q.z;
                        var key = first ? (p, q) : (q, p);
                        bends[key] = bends.TryGetValue(key, out var was) ? (normal, Mathf.Abs(Vector3.Dot(was.Normal, normal)) < 0.9f) : (normal, true);
                    }
                }
                return edges = bends.Where(e => e.Value.Sharp).OrderByDescending(e => (e.Key.Item1 - e.Key.Item2).sqrMagnitude).Take(Most).SelectMany(e => new[] { e.Key.Item1, e.Key.Item2 }).ToArray();
            }
        }
    }
}
