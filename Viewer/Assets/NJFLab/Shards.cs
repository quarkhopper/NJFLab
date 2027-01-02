using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace NJFLab.Viewer
{
    /// <summary>
    /// Imported buildings that can break, cut in shards that each go along with a piece of wall. Breaking.cs in the simulator says what's in the file.
    /// The corners only live on the graphics card (Shards.compute). A street has over 50 million of them, and that's far too much to keep here and send again for each frame.
    /// </summary>
    public sealed class Shards : System.IDisposable
    {
        sealed class Part { public int model, part, count, surface, first; public Mesh mesh; public GameObject shown; public GraphicsBuffer corners, made; }
        [StructLayout(LayoutKind.Sequential)] struct Corner { public Vector3 at; public uint what; }
        [StructLayout(LayoutKind.Sequential)] struct Piece { public Vector3 at; public uint state; public Quaternion turn; public Vector3 was; public uint color; public Vector4 heat; }

        const uint Late = 1 << 30; // the same as in Breaking.cs
        const int AtOnce = 3 << 16; // corners
        static readonly VertexAttributeDescriptor[] Corners =
        {
            new(VertexAttribute.Position, VertexAttributeFormat.Float32, 3), new(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
            new(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4), new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
        };
        const MeshUpdateFlags Quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;

        readonly List<Vector3> was = new();
        readonly List<Part> lists = new();
        readonly string folder;
        readonly ComputeShader sums;
        int read;                       // how many frames had their new shards read
        GameObject shown;
        GraphicsBuffer pieces;
        Bounds still;                   // around everything as it was at the start

        /// <summary>Null if nothing in this run can break.</summary>
        public static Shards Load(string folder, ComputeShader sums)
        {
            string file = Path.Combine(folder, "shards.njs");
            return File.Exists(file) ? new Shards(folder, file, sums) : null;
        }

        Shards(string folder, string file, ComputeShader sums)
        {
            (this.folder, this.sums) = (folder, sums);
            Read(file);
            foreach (var at in was) still.Encapsulate(at);
        }

        void Read(string file)
        {
            using var from = new BinaryReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20));
            int kind = from.ReadInt32();
            if (kind != 0x31534A4E && kind != 0x32534A4E) throw new InvalidDataException($"{file} doesn't have the shards of a building"); // NJS1 or NJS2
            int first = kind == 0x32534A4E ? from.ReadInt32() : 0;
            if (first < was.Count) throw new InvalidDataException($"{file} starts with a piece that's already there");
            while (was.Count < first) was.Add(default); // those split again before anybody saw them
            for (int n = from.ReadInt32(); n > 0; n--) was.Add(new(from.ReadSingle(), from.ReadSingle(), from.ReadSingle()));
            var some = new Corner[AtOnce];
            var order = new int[AtOnce];
            var empty = new float[9 * AtOnce]; // Unity looks at the corners before it sends them, and drops a mesh with garbage in it
            for (int n = from.ReadInt32(); n > 0; n--)
            {
                var l = new Part { model = from.ReadInt32(), part = from.ReadInt32(), count = from.ReadInt32(), surface = from.ReadInt32() };
                if (l.count == 0) continue;
                lists.Add(l);
                l.corners = new GraphicsBuffer(GraphicsBuffer.Target.Structured, l.count, Marshal.SizeOf<Corner>());
                l.mesh = new Mesh { name = "Shards" };
                l.mesh.vertexBufferTarget |= GraphicsBuffer.Target.Raw;
                l.mesh.SetVertexBufferParams(l.count, Corners);
                l.mesh.SetIndexBufferParams(l.count, IndexFormat.UInt32);
                for (int done = 0; done < l.count; done += AtOnce)
                {
                    int many = Mathf.Min(AtOnce, l.count - done);
                    var bytes = MemoryMarshal.AsBytes(new System.Span<Corner>(some, 0, many));
                    while (bytes.Length > 0) { int got = from.BaseStream.Read(bytes); if (got == 0) throw new EndOfStreamException($"{file} isn't complete"); bytes = bytes[got..]; }
                    if (done == 0) l.first = some[0].what == uint.MaxValue ? -1 : (int)(some[0].what & ~Late);
                    System.Threading.Tasks.Parallel.For(0, many, i =>
                    {
                        uint p = some[i].what;
                        uint what = p == uint.MaxValue ? 1u << 23 : p >= Late ? p - Late | 1u << 22 : p;
                        some[i].what = what | (uint)(Scorch.Patch(some[i].at) * 255) << 24;
                        order[i] = done + i;
                    });
                    l.corners.SetData(some, 0, done, many);
                    l.mesh.SetIndexBufferData(order, 0, done, many, Quiet);
                    l.mesh.SetVertexBufferData(empty, 0, 9 * done, 9 * many, 0, Quiet);
                }
                l.mesh.subMeshCount = 2; // the outside, and what only shows once it broke
                l.mesh.SetSubMesh(0, new SubMeshDescriptor(0, l.surface), Quiet);
                l.mesh.SetSubMesh(1, new SubMeshDescriptor(l.surface, l.count - l.surface), Quiet);
                l.mesh.UploadMeshData(true); // and it's gone from here
                l.made = l.mesh.GetVertexBuffer(0);
            }
        }

        /// <param name="frame">Which frame it is, because what split before it has shards of its own.</param>
        /// <param name="paint">The materials of a part of a model: its outside, and where it broke.</param>
        /// <param name="colors">A color for each piece, if the material shows them.</param>
        /// <param name="burnt">FrameFile.Burnt: two numbers for the sides of each piece, and two for its broken edges, that older runs don't have. Charring goes in u and heat in v, and the strips of Scorch say what that looks like.</param>
        public void Show(Transform under, int frame, float[] moved, System.Func<int, int, Material[]> paint, Color[] colors = null, float[] burnt = null)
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
            shown.SetActive(true);
            int count = Mathf.Min(was.Count, moved.Length / 7), each = burnt != null && count > 0 && burnt.Length >= 4 * count ? 4 : 2;
            var now = new Piece[count];
            var around = still;
            for (int p = 0; p < count; p++)
            {
                var at = new Vector3(moved[7 * p], moved[7 * p + 1], moved[7 * p + 2]);
                var turn = new Quaternion(moved[7 * p + 3], moved[7 * p + 4], moved[7 * p + 5], moved[7 * p + 6]);
                uint state = turn.x == 0 && turn.y == 0 && turn.z == 0 && turn.w == 0 ? 1u : 0; // it split, and its bits are pieces of their own
                if ((at - was[p]).sqrMagnitude < 1e-4f && Mathf.Abs(turn.w) > 0.9998f) state |= 2; // it's still where it was, so nobody sees how thick the wall is
                if ((at - was[p]).sqrMagnitude < 0.09f) state |= 4; // it moved, but it's still about there
                if ((state & 1) == 0) around.Encapsulate(at);
                Vector4 heat = default;
                if (burnt != null && each * (p + 1) <= burnt.Length) heat = new(burnt[each * p], burnt[each * p + 1], each == 4 ? burnt[4 * p + 2] : 0, each == 4 ? burnt[4 * p + 3] : 0);
                now[p] = new Piece { at = at, turn = turn, was = was[p], state = state, heat = heat, color = colors != null ? Packed(colors[p]) : 0 };
            }
            around.Expand(3); // pieces have a size too
            if (pieces == null || pieces.count < count)
            {
                pieces?.Dispose();
                pieces = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.Max(1, was.Count * 5 / 4), Marshal.SizeOf<Piece>());
            }
            pieces.SetData(now);
            sums.SetInt("Known", count);
            sums.SetInt("Calm", (int)Packed(Forces.Calm.linear));
            sums.SetFloat("Black", Scorch.Black);
            sums.SetFloat("Hottest", Scorch.Hottest);
            sums.SetBuffer(0, "Pieces", pieces);
            foreach (var l in lists)
            {
                if (l.shown == null)
                {
                    l.shown = new GameObject("Shards", typeof(MeshFilter), typeof(MeshRenderer));
                    l.shown.transform.SetParent(shown.transform, false);
                    l.shown.GetComponent<MeshFilter>().sharedMesh = l.mesh;
                }
                // In an earlier frame none of these are there yet
                l.shown.SetActive(l.first < count);
                if (l.first >= count) continue;
                l.shown.GetComponent<MeshRenderer>().sharedMaterials = paint(l.model, l.part);
                l.mesh.bounds = around;
                sums.SetBuffer(0, "Corners", l.corners);
                sums.SetBuffer(0, "Made", l.made);
                sums.SetInt("Count", l.count);
                sums.SetInt("Surface", l.surface);
                const int Most = 65535;
                for (int done = 0, groups = (l.count / 3 + 63) / 64; done < groups; done += Most)
                {
                    sums.SetInt("First", 64 * done);
                    sums.Dispatch(0, Mathf.Min(Most, groups - done), 1, 1);
                }
            }
        }

        static uint Packed(Color c) { Color32 b = c; return b.r | (uint)b.g << 8 | (uint)b.b << 16 | 0xff000000; }

        public void Hide() { if (shown != null) shown.SetActive(false); }

        public void Dispose()
        {
            foreach (var l in lists) { l.corners?.Dispose(); l.made?.Dispose(); Object.DestroyImmediate(l.mesh); }
            lists.Clear();
            pieces?.Dispose();
            pieces = null;
            if (shown != null) Object.DestroyImmediate(shown);
            shown = null;
        }
    }
}
