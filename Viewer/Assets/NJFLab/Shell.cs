using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace NJFLab.Viewer
{
    /// <summary>
    /// Gives an explosion more definition, like the breading on a pork chop (Dan). The simulation has the large shape, and this is a
    /// wind of its own that lives at its edge, in finer cells. All its forces come from the simulation: shear, the pull of the earth,
    /// how hard the air speeds up, the energy of the small eddies, and walls. Random nudges only start a swirl, at the places that the
    /// level picks. If nothing there feeds it, it fades. It never pushes back, and no swirl gets older than a few turns.
    /// What it moves is where each bit of fire comes from, and not heat or soot, because those get blurred when they're carried around.
    /// So nothing is added, and it only changes the picture.
    /// It needs all frames one after the other, and frames that have the wind in them.
    /// </summary>
    public sealed class Shell : IDisposable
    {
        const int Steps = 4;            // between two frames
        const int Rounds = 8;           // to find the pressure. Enough for swirls of a few cells, and there aren't any larger ones
        readonly ComputeShader sums;
        readonly float level, strength, wide, holds, uneven, bits, least;
        readonly int finer;
        readonly bool grit;
        Texture3D flow, flowWas;
        RenderTexture fine, off, drawn;
        Vector3 low, size;
        double time;
        int nudge;
        (ComputeBuffer Picked, ComputeBuffer Tally, ComputeBuffer Args) near; // the cells near an edge

        /// <param name="level">From 0 to 1, which part of the edge gets nudges. The places where the small eddies are strongest come first, so a low
        /// one only does the most violent parts, and 1 does every edge.</param>
        /// <param name="strength">How fast the swirls can get. 1 is as fast as the small eddies of the simulation.</param>
        /// <param name="wide">How wide the largest swirls are, in cells of the simulation.</param>
        /// <param name="holds">How far the surface can be pushed before it goes back, against how wide the swirls are.</param>
        /// <param name="finer">How many cells of the shell go in one of the simulation, along each side.</param>
        /// <param name="uneven">How much the energy of the swirls differs from place to place. 0 is not at all.</param>
        /// <param name="bits">How many flecks fly along in each m3 of the edge.</param>
        /// <param name="least">How wide the smallest of those are (m).</param>
        /// <param name="grit">Keeps track of where the air came from, for the grit in Fire.shader.</param>
        public Shell(ComputeShader sums, float level, float strength, float wide, float holds, int finer, float uneven, float bits, float least, bool grit)
        {
            (this.sums, this.level, this.strength, this.wide, this.holds, this.finer, this.uneven, this.bits, this.least, this.grit) = (sums, level, strength, wide, holds, finer, uneven, bits, least, grit);
        }

        /// <summary>
        /// Where the air came from, so grit goes along with it. A trail that gets too old is pulled in to threads, so there are always two.
        /// While one starts again the other one shows, and the grit turns in to other grit. Done fast, that makes calm dust look alive. So
        /// there are two slow ones (0 and 1), and two quick ones for where the wind tears at it.
        /// </summary>
        readonly RenderTexture[] trails = new RenderTexture[4];
        readonly Vector4[] trail = new Vector4[4];
        static readonly double[] Lasts = { 4, 4, 0.7, 0.7 }; // s
        /// <summary>All trails. Null without grit.</summary>
        public Texture[] Trails => grit && trails[0] != null ? trails : null;
        /// <summary>Where the shell moved the fire from.</summary>
        public Texture Moved => off;
        /// <summary>How much each trail shows, and its number.</summary>
        public (Vector4 Shows, Vector4 Numbers) TrailsNow => (new(trail[0].x, trail[1].x, trail[2].x, trail[3].x), new(trail[0].y, trail[1].y, trail[2].y, trail[3].y));

        void Trace(FrameFile frame, Action<int, RenderTexture, RenderTexture> run)
        {
            for (int n = 0; n < trails.Length && grit; n++)
            {
                double clock = frame.Time / Lasts[n] + n % 2 / 2.0;
                float number = (float)Math.Floor(clock);
                var to = Make(frame.Wide, frame.High, frame.Deep, GraphicsFormat.R16G16B16A16_SFloat);
                if (trails[n] != null && trail[n].y == number) run(n, trails[n], to);
                Drop(ref trails[n]);
                (trails[n], trail[n]) = (to, new Vector4(1 - Math.Abs(2 * (float)(clock - number) - 1), number));
            }
        }

        const int Most = 1 << 19, BitBytes = 64; // how many bits there can be, and how large each is in Bits.hlsl
        ComputeBuffer flecks;
        /// <summary>The bits to draw, and how many, for DrawProceduralIndirect. Null when there are none.</summary>
        public (ComputeBuffer Bits, ComputeBuffer Args) Shown { get; private set; }
        /// <summary>Half the time between two frames (s).</summary>
        public float Half { get; private set; }

        void StartBits()
        {
            if (bits <= 0 || flecks != null) return;
            flecks = new ComputeBuffer(Most, BitBytes);
            flecks.SetData(new byte[Most * BitBytes]);
            if (Shown.Bits != null) return;
            Shown = (new ComputeBuffer(Most, BitBytes, ComputeBufferType.Append), new ComputeBuffer(4, 4, ComputeBufferType.IndirectArguments));
            Shown.Args.SetData(new[] { 24, 0, 0, 0 });
        }

        /// <summary>How fast the small eddies have to be for an edge to get breading at this level (m/s). Same numbers as in Shell.compute.</summary>
        float Calm(FrameFile f, RenderTexture edges)
        {
            if (level >= 1) return 0;
            const int Kinds = 4096;
            const float Fastest = 400;
            var counts = new uint[Kinds];
            using var ranks = new ComputeBuffer(Kinds, 4);
            ranks.SetData(counts);
            int k = sums.FindKernel("Rank");
            sums.SetTexture(k, "_Edges", edges);
            sums.SetBuffer(k, "_Ranks", ranks);
            sums.Dispatch(k, (f.Wide + 3) / 4, (f.High + 3) / 4, (f.Deep + 3) / 4);
            ranks.GetData(counts);
            long all = 0, sum = 0;
            foreach (uint c in counts) all += c;
            int n = Kinds;
            while (n > 0 && sum < level * all) sum += counts[--n];
            return Math.Max(n, 1) * Fastest / Kinds;
        }

        readonly System.Collections.Generic.List<RenderTexture> spare = new(); // they're large, and making new ones takes longer than using them
        RenderTexture Make(int x, int y, int z, GraphicsFormat format)
        {
            int n = spare.FindIndex(t => (t.width, t.height, t.volumeDepth, t.graphicsFormat) == (x, y, z, format));
            RenderTexture made;
            if (n >= 0)
            {
                made = spare[n];
                spare.RemoveAt(n);
            }
            else made = new RenderTexture(x, y, 0, format) { dimension = TextureDimension.Tex3D, volumeDepth = z, enableRandomWrite = true, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            if (n < 0) made.Create();
            Graphics.SetRenderTarget(made, 0, CubemapFace.Unknown, -1);
            GL.Clear(false, true, Color.clear);
            RenderTexture.active = null;
            return made;
        }

        /// <summary>Goes on to this frame, and gives the fire as it should be drawn. Without <paramref name="draw"/> it only goes on.</summary>
        public Texture Next(FrameFile frame, Texture3D fire, Texture3D walls, bool draw)
        {
            if (frame.Flow == null) throw new InvalidOperationException("These frames don't have the wind in them, so they can't have a shell. Run it again");
            (flow, flowWas) = (flowWas, flow);
            if (flow == null || flow.width != frame.Wide || flow.height != frame.High || flow.depth != frame.Deep)
            {
                if (flow != null) UnityEngine.Object.DestroyImmediate(flow);
                flow = new Texture3D(frame.Wide, frame.High, frame.Deep, TextureFormat.RGBAHalf, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            }
            flow.SetPixelData(frame.Flow, 0);
            flow.Apply(false);
            // The fire has another size now, so these don't fit anymore
            spare.RemoveAll(t => { bool old = t.width != frame.Wide && t.width != frame.Wide * finer || t.height != frame.High && t.height != frame.High * finer || t.volumeDepth != frame.Deep && t.volumeDepth != frame.Deep * finer; if (old) UnityEngine.Object.DestroyImmediate(t); return old; });
            StartBits();
            bool first = off == null;
            Vector3 lowWas = low, sizeWas = size;
            (low, size) = (frame.Low, new Vector3(frame.Wide, frame.High, frame.Deep) * frame.Cell);
            if (first) (lowWas, sizeWas, fine, off) = (low, size, Fine(), Fine());
            float between = first ? 0 : (float)(frame.Time - time);
            time = frame.Time;
            sums.SetInts("_Cells", frame.Wide, frame.High, frame.Deep);
            sums.SetVector("_Low", low);
            sums.SetVector("_Size", size);
            sums.SetVector("_LowFrame", lowWas);
            sums.SetVector("_SizeFrame", sizeWas);
            sums.SetFloat("_Cell", frame.Cell);
            sums.SetFloat("_Strength", strength);
            sums.SetFloat("_Wide", wide * frame.Cell);
            sums.SetFloat("_Holds", holds);
            sums.SetFloat("_Uneven", uneven);
            sums.SetFloat("_Step", between / Steps);
            sums.SetFloat("_Frame", between);
            sums.SetVector("_LowWas", lowWas);
            sums.SetVector("_SizeWas", sizeWas);
            sums.SetFloat("_Step", between);
            Trace(frame, (_, from, to) => Run("Trace", to, k => { Set(k, "_Was", from); Set(k, "_To", to); }));
            sums.SetFloat("_Step", between / Steps);
            if (!first)
            {
                RenderTexture edges = Make(frame.Wide, frame.High, frame.Deep, GraphicsFormat.R16G16_SFloat), crowd = One(), press = One(), next = One();
                Run("Edge", edges, k => Set(k, "_Out", edges));
                sums.SetFloat("_Calm", Calm(frame, edges));
                int groups = ((crowd.width + 3) / 4) * ((crowd.height + 3) / 4) * ((crowd.volumeDepth + 3) / 4);
                using var picked = new ComputeBuffer(groups, 4);
                using var tally = new ComputeBuffer(1, 4);
                using var args = new ComputeBuffer(3, 4, ComputeBufferType.IndirectArguments | ComputeBufferType.Structured);
                tally.SetData(new uint[1]);
                int pick = sums.FindKernel("Pick"), count = sums.FindKernel("Count");
                sums.SetInts("_Count", crowd.width, crowd.height, crowd.volumeDepth);
                Set(pick, "_Edges", edges);
                sums.SetBuffer(pick, "_PickTo", picked);
                sums.SetBuffer(pick, "_TallyTo", tally);
                sums.Dispatch(pick, (crowd.width + 15) / 16, (crowd.height + 15) / 16, (crowd.volumeDepth + 15) / 16);
                sums.SetBuffer(count, "_Tally", tally);
                sums.SetBuffer(count, "_ArgsTo", args);
                sums.Dispatch(count, 1, 1, 1);
                near = (picked, tally, args);
                for (int n = 0; n < Steps; n++)
                {
                    sums.SetInt("_Nudge", ++nudge);
                    sums.SetVector("_LowWas", lowWas);
                    sums.SetVector("_SizeWas", sizeWas);
                    Swap(ref fine, "Drive", (k, to) => { Set(k, "_Fine", fine); Set(k, "_Was", off); Set(k, "_Edges", edges); Set(k, "_FlowWas", flowWas); Set(k, "_To", to); });
                    Run("Crowd", crowd, k => { Set(k, "_Fine", fine); Set(k, "_Was", off); Set(k, "_One", crowd); });
                    for (int round = 0; round < Rounds; round++)
                    {
                        Run("Press", next, k => { Set(k, "_Crowding", crowd); Set(k, "_Pressure", press); Set(k, "_One", next); });
                        (press, next) = (next, press);
                    }
                    Swap(ref fine, "Settle", (k, to) => { Set(k, "_Fine", fine); Set(k, "_Pressure", press); Set(k, "_To", to); });
                    Swap(ref off, "Push", (k, to) => { Set(k, "_Fine", fine); Set(k, "_Was", off); Set(k, "_To", to); });
                    (lowWas, sizeWas) = (low, size);
                    if (bits <= 0) continue;
                    // Each lives 1.3 s on average, so this keeps as many in the air as asked for
                    int carry = sums.FindKernel("Carry");
                    sums.SetFloat("_Chance", bits * size.x * size.y * size.z * between / Steps / 1.3f / Most);
                    sums.SetFloat("_Least", least);
                    sums.SetBool("_Half", n % 2 == 0);
                    sums.SetBuffer(carry, "_Bits", flecks);
                    foreach (var (name, what) in new (string, Texture)[] { ("_Fire", fire), ("_Flow", flow), ("_Walls", walls), ("_Edges", edges), ("_Fine", fine), ("_Was", off) }) Set(carry, name, what);
                    sums.Dispatch(carry, Most / 64, 1, 1);
                }
                near = default;
                Drop(ref edges); Drop(ref crowd); Drop(ref press); Drop(ref next);
            }
            if (!draw) return null;
            if (bits > 0)
            {
                Half = Math.Max(between / 2, 1e-4f);
                int gather = sums.FindKernel("Gather");
                Shown.Bits.SetCounterValue(0);
                sums.SetBuffer(gather, "_All", flecks);
                sums.SetBuffer(gather, "_Shown", Shown.Bits);
                sums.Dispatch(gather, Most / 64, 1, 1);
                ComputeBuffer.CopyCount(Shown.Bits, Shown.Args, 4);
            }
            Drop(ref drawn);
            drawn = Make(frame.Wide * finer, frame.High * finer, frame.Deep * finer, GraphicsFormat.R16G16_SFloat);
            Run("Bread", drawn, k => { Set(k, "_Was", off); Set(k, "_Out", drawn); });
            return drawn;

            RenderTexture One() => Make(frame.Wide * finer, frame.High * finer, frame.Deep * finer, GraphicsFormat.R32_SFloat);
            void Swap(ref RenderTexture what, string name, Action<int, RenderTexture> set)
            {
                var to = Fine();
                Run(name, to, k => set(k, to));
                Drop(ref what);
                what = to;
            }
            RenderTexture Fine() => Make(frame.Wide * finer, frame.High * finer, frame.Deep * finer, GraphicsFormat.R16G16B16A16_SFloat);
            void Set(int kernel, string name, Texture what) => sums.SetTexture(kernel, name, what);
            void Run(string name, RenderTexture to, Action<int> set)
            {
                int k = sums.FindKernel(name);
                Set(k, "_Fire", fire);
                Set(k, "_Flow", flow);
                Set(k, "_Walls", walls);
                set(k);
                sums.SetInts("_Count", to.width, to.height, to.volumeDepth);
                if (near.Args != null && name != "Edge")
                {
                    sums.SetBuffer(k, "_Picked", near.Picked);
                    sums.SetBuffer(k, "_Tally", near.Tally);
                    sums.DispatchIndirect(k, near.Args);
                    return;
                }
                // In layers, because Windows stops a graphics card that's busy with one thing for two seconds
                for (int z = 0; z < to.volumeDepth; z += 32)
                {
                    sums.SetInt("_From", z);
                    sums.Dispatch(k, (to.width + 3) / 4, (to.height + 3) / 4, 8);
                }
            }
        }

        void DropTrails() { for (int n = 0; n < trails.Length; n++) Drop(ref trails[n]); }

        void Drop(ref RenderTexture what)
        {
            if (what != null) spare.Add(what);
            what = null;
        }

        /// <summary>The next frame is the first one again. It gets the same nudges as before, or frames from before and after a jump don't fit together.</summary>
        public void Reset()
        {
            Drop(ref fine); Drop(ref off); DropTrails();
            flecks?.Dispose();
            flecks = null;
            nudge = 0;
        }

        public void Dispose()
        {
            Drop(ref fine); Drop(ref off); Drop(ref drawn); DropTrails();
            foreach (var made in new[] { flecks, Shown.Bits, Shown.Args }) made?.Dispose();
            foreach (var made in spare) UnityEngine.Object.DestroyImmediate(made);
            foreach (var made in new[] { flow, flowWas }) if (made != null) UnityEngine.Object.DestroyImmediate(made);
        }
    }
}