using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace NJFLab.Viewer
{
    /// <summary>
    /// Gives an explosion more definition, like the breading on a pork chop (Dan). The simulation has the large shape, and this is a
    /// field of its own that lives at its edge. It doesn't have heat or soot itself, because those get blurred when they're carried
    /// around. It has for each place how far away the bit of fire there comes from, in the simulation. Swirls that were too small for
    /// the simulation change that, as strong as its small eddies were there, and go along with its wind. So the surface gets pushed
    /// around and folds, and no heat or soot is added. It only changes the picture.
    /// It needs all frames one after the other, and frames that have the wind in them.
    /// </summary>
    public sealed class Shell : IDisposable
    {
        const int Steps = 4;            // between two frames
        const float Lives = 0.2f;       // s, how long a pattern of swirls goes along before a new one takes over
        readonly ComputeShader sums;
        readonly Texture3D swirls;
        System.Random random;
        readonly float level, strength, wide, holds;
        readonly int finer;
        Texture3D flow;
        RenderTexture a, b, off, drawn;
        Vector3 low, size;
        double time;
        float age;
        Vector4 moveA, moveB;

        /// <param name="level">From 0 to 1, which part of the edge gets it. The places where the small eddies are strongest come first, so a low
        /// one only does the most violent parts, and 1 does every edge.</param>
        /// <param name="strength">1 is as strong as the simulation says that its small eddies are.</param>
        /// <param name="wide">How wide the largest swirls are, in cells of the simulation.</param>
        /// <param name="holds">How far the surface can be pushed before it goes back, against how wide the swirls are.</param>
        /// <param name="finer">How many cells of the shell go in one of the simulation, along each side.</param>
        public Shell(ComputeShader sums, float level, float strength, float wide, float holds, int finer)
        {
            (this.sums, this.level, this.strength, this.wide, this.holds, this.finer) = (sums, level, strength, wide, holds, finer);
            swirls = Pattern();
            Reset();
        }

        Vector4 Anywhere() => new((float)random.NextDouble() * 64, (float)random.NextDouble() * 64, (float)random.NextDouble() * 64);

        /// <summary>Air that only turns and isn't pressed together: how much three smooth random fields go around (their curl).</summary>
        static Texture3D Pattern()
        {
            const int N = 64, Spots = 8;
            var random = new System.Random(7);
            var spots = new float[3][];
            for (int q = 0; q < 3; q++) { spots[q] = new float[Spots * Spots * Spots]; for (int i = 0; i < spots[q].Length; i++) spots[q][i] = (float)random.NextDouble() * 2 - 1; }
            float Field(int q, int x, int y, int z)
            {
                int per = N / Spots;
                (int, float) Part(int at) { at = (at + N) % N; float f = at % per / (float)per; return (at / per, f * f * f * (f * (6 * f - 15) + 10)); }
                var (i, fx) = Part(x); var (j, fy) = Part(y); var (k, fz) = Part(z);
                float At(int l, int m, int n) => spots[q][(i + l) % Spots + Spots * ((j + m) % Spots + Spots * ((k + n) % Spots))];
                float Line(int m, int n) => Mathf.Lerp(At(0, m, n), At(1, m, n), fx);
                return Mathf.Lerp(Mathf.Lerp(Line(0, 0), Line(1, 0), fy), Mathf.Lerp(Line(0, 1), Line(1, 1), fy), fz);
            }
            var all = new Vector4[N * N * N];
            double sum = 0;
            for (int z = 0, i = 0; z < N; z++)
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++, i++)
                    {
                        float X(int q) => Field(q, x + 1, y, z) - Field(q, x - 1, y, z);
                        float Y(int q) => Field(q, x, y + 1, z) - Field(q, x, y - 1, z);
                        float Z(int q) => Field(q, x, y, z + 1) - Field(q, x, y, z - 1);
                        var v = new Vector3(Y(2) - Z(1), Z(0) - X(2), X(1) - Y(0));
                        all[i] = v;
                        sum += v.sqrMagnitude;
                    }
            float times = 1 / Mathf.Sqrt((float)(sum / all.Length));
            for (int i = 0; i < all.Length; i++) all[i] *= times;
            var made = new Texture3D(N, N, N, TextureFormat.RGBAHalf, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            made.SetPixelData(Array.ConvertAll(all, v => (Half4)v), 0);
            made.Apply(false);
            return made;
        }
        struct Half4 { public ushort X, Y, Z, W; public static implicit operator Half4(Vector4 v) => new() { X = Mathf.FloatToHalf(v.x), Y = Mathf.FloatToHalf(v.y), Z = Mathf.FloatToHalf(v.z), W = 0 }; }

        /// <summary>How fast the small eddies have to be for an edge to get breading at this level (m/s). Same rules for an edge as in Shell.compute.</summary>
        float Calm(FrameFile f)
        {
            if (level >= 1) return 0;
            const int Skip = 2, Kinds = 4096;
            const float Fastest = 400;
            int far = Mathf.Max(1, Mathf.RoundToInt(wide / 2));
            var counts = new long[Kinds];
            System.Threading.Tasks.Parallel.For(0, (f.Deep + Skip - 1) / Skip, () => new long[Kinds], (layer, _, mine) =>
            {
                int z = layer * Skip;
                for (int y = 0; y < f.High; y += Skip)
                    for (int x = 0; x < f.Wide; x += Skip)
                    {
                        float cold = float.MaxValue, hot = 0, clean = float.MaxValue, black = 0, eddies = 0;
                        void Look(int i, int j, int k)
                        {
                            int at = Mathf.Clamp(i, 0, f.Wide - 1) + f.Wide * (Mathf.Clamp(j, 0, f.High - 1) + f.High * Mathf.Clamp(k, 0, f.Deep - 1));
                            float Half(byte[] from, int b) => Mathf.HalfToFloat((ushort)(from[b] | from[b + 1] << 8));
                            float t = Half(f.Fire, 4 * at), soot = Half(f.Fire, 4 * at + 2);
                            (cold, hot, clean, black) = (Math.Min(cold, t), Math.Max(hot, t), Math.Min(clean, soot), Math.Max(black, soot));
                            eddies = Math.Max(eddies, Half(f.Flow, 8 * at + 6));
                        }
                        Look(x, y, z);
                        Look(x - far, y, z); Look(x + far, y, z); Look(x, y - far, z); Look(x, y + far, z); Look(x, y, z - far); Look(x, y, z + far);
                        if (black >= 1e-3f && Math.Max((black - clean) / black, (hot - cold) / 1000) > 0.5f) mine[Math.Min(Kinds - 1, (int)(eddies / Fastest * Kinds))]++;
                    }
                return mine;
            }, mine => { lock (counts) for (int i = 0; i < Kinds; i++) counts[i] += mine[i]; });
            long all = 0, sum = 0;
            foreach (long c in counts) all += c;
            int n = Kinds;
            while (n > 0 && sum < level * all) sum += counts[--n];
            return Math.Max(n, 1) * Fastest / Kinds;
        }

        static RenderTexture Make(int x, int y, int z, GraphicsFormat format)
        {
            var made = new RenderTexture(x, y, 0, format) { dimension = TextureDimension.Tex3D, volumeDepth = z, enableRandomWrite = true, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            made.Create();
            return made;
        }

        /// <summary>Goes on to this frame, and gives the fire as it should be drawn. Without <paramref name="draw"/> it only goes on.</summary>
        public Texture Next(FrameFile frame, Texture3D fire, Texture3D walls, bool draw)
        {
            if (frame.Flow == null) throw new InvalidOperationException("These frames don't have the wind in them, so they can't have a shell. Run it again");
            if (flow == null || flow.width != frame.Wide || flow.height != frame.High || flow.depth != frame.Deep)
            {
                UnityEngine.Object.DestroyImmediate(flow);
                flow = new Texture3D(frame.Wide, frame.High, frame.Deep, TextureFormat.RGBAHalf, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            }
            flow.SetPixelData(frame.Flow, 0);
            flow.Apply(false);
            Vector3 lowWas = low, sizeWas = size;
            (low, size) = (frame.Low, new Vector3(frame.Wide, frame.High, frame.Deep) * frame.Cell);
            bool first = off == null;
            if (first)
            {
                (lowWas, sizeWas) = (low, size);
                (a, b, off) = (Coarse(), Coarse(), Fine());
            }
            float step = first ? 0 : (float)(frame.Time - time) / Steps;
            time = frame.Time;
            sums.SetInts("_Cells", frame.Wide, frame.High, frame.Deep);
            sums.SetVector("_Low", low);
            sums.SetVector("_Size", size);
            sums.SetFloat("_Cell", frame.Cell);
            sums.SetFloat("_Strength", strength);
            sums.SetFloat("_Wide", wide * frame.Cell);
            sums.SetFloat("_Holds", holds);
            sums.SetFloat("_Calm", Calm(frame));
            sums.SetFloat("_Step", step);
            for (int n = 0; n < Steps && !first; n++)
            {
                // One starts again when the other one counts fully
                float was = age;
                age = (age + step) % Lives;
                bool newA = age < was, newB = was < Lives / 2 && age >= Lives / 2;
                if (newA) moveA = Anywhere();
                if (newB) moveB = Anywhere();
                sums.SetFloat("_NewA", newA ? 1 : 0);
                sums.SetFloat("_NewB", newB ? 1 : 0);
                sums.SetFloat("_PartA", 1 - Mathf.Abs(2 * age / Lives - 1));
                sums.SetVector("_MoveA", moveA);
                sums.SetVector("_MoveB", moveB);
                sums.SetVector("_LowWas", lowWas);
                sums.SetVector("_SizeWas", sizeWas);
                RenderTexture toA = Coarse(), toB = Coarse();
                Run("Carry", toA, k => { Set(k, "_WasA", a); Set(k, "_WasB", b); Set(k, "_ToA", toA); Set(k, "_ToB", toB); });
                Drop(ref a); Drop(ref b);
                (a, b) = (toA, toB);
                var to = Fine();
                Run("Push", to, k => { Set(k, "_WasA", a); Set(k, "_WasB", b); Set(k, "_Was", off); Set(k, "_To", to); Set(k, "_Swirls", swirls); });
                Drop(ref off);
                off = to;
                (lowWas, sizeWas) = (low, size);
            }
            if (!draw) return null;
            Drop(ref drawn);
            drawn = Make(frame.Wide * finer, frame.High * finer, frame.Deep * finer, GraphicsFormat.R16G16_SFloat);
            Run("Bread", drawn, k => { Set(k, "_Was", off); Set(k, "_Out", drawn); });
            return drawn;

            RenderTexture Coarse() => Make(frame.Wide, frame.High, frame.Deep, GraphicsFormat.R16G16B16A16_SFloat);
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
                // In layers, because Windows stops a graphics card that's busy with one thing for two seconds
                for (int z = 0; z < to.volumeDepth; z += 32)
                {
                    sums.SetInt("_From", z);
                    sums.Dispatch(k, (to.width + 3) / 4, (to.height + 3) / 4, 8);
                }
            }
        }

        static void Drop(ref RenderTexture what)
        {
            if (what != null) UnityEngine.Object.DestroyImmediate(what);
            what = null;
        }

        /// <summary>The next frame is the first one again. It gets the same swirls as before, or frames from before and after a jump don't fit together.</summary>
        public void Reset()
        {
            Drop(ref a); Drop(ref b); Drop(ref off);
            age = 0;
            random = new System.Random(1);
            (moveA, moveB) = (Anywhere(), Anywhere());
        }

        public void Dispose()
        {
            Drop(ref a); Drop(ref b); Drop(ref off); Drop(ref drawn);
            UnityEngine.Object.DestroyImmediate(swirls);
            if (flow != null) UnityEngine.Object.DestroyImmediate(flow);
        }
    }
}