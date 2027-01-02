using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>Draws the saved frames of a run. Who uses it decides which one and when.</summary>
    public sealed class FilmPlayer : MonoBehaviour
    {
        public Material fire;
        [Tooltip("Shines on the ground with the light of the fire")] public Light glow;

        [Tooltip("Air that lights up around the fire")] public Renderer haze;

        [Tooltip("What solid things are made of")] public Material solid;
        [Tooltip("Works out how much light gets to the smoke")] public ComputeShader smoke;

        Shell shell;
        int shellAt = -1; // the last frame that the shell went on to. It needs all of them, one after the other
        FrameFile current;

        string[] files = Array.Empty<string>();
        MeshFilter solids;
        Transform box;
        Texture3D cloud, walls;
        RenderTexture lit;
        Texture drawn; // the fire with its shell
        int shown = -1;
        double[] times = Array.Empty<double>();

        public int Count => files.Length;
        public int Shown => shown;
        public double[] Times => times;
        public string FileOf(int n) => files[n];
        /// <summary>False while the frame on screen still has to get its shell.</summary>
        public bool ShellReady => shell == null || shown < 0 || shellAt == shown || current?.Flow == null;
        /// <summary>The frame that the shell needs next, to get to the one on screen.</summary>
        public int ShellNeeds => shellAt > shown ? 0 : shellAt + 1;
        /// <summary>In seconds.</summary>
        public double Length => times[^1];

        /// <param name="more">It's the same run, that may have more frames by now.</param>
        public void Open(string from, bool more = false)
        {
            files = Directory.GetFiles(from, "*.njf").OrderBy(f => f, StringComparer.Ordinal).ToArray();
            if (files.Length == 0) throw new InvalidOperationException($"There are no frames in {from}");
            int had = more ? times.Length : 0;
            times = times.Take(had).Concat(files.Skip(had).Select(TimeOf)).ToArray();
            if (more) return;
            (shown, current) = (-1, null);
            shell?.Reset();
            shellAt = -1;
        }

        /// <summary>Adds fine folds to the edge of the fire. Null leaves it as it was simulated.</summary>
        public void SetShell(Shell to)
        {
            shell?.Dispose();
            (shell, shellAt) = (to, -1);
            if (current != null) Show(shown, current, again: true);
        }

        /// <summary>The look changed, so light the frame that's there again.</summary>
        public void Relight() { if (current != null) Show(shown, current, again: true); }

        /// <summary>Lets the shell go one frame closer to the one on screen.</summary>
        /// <param name="ready">The frame it needs, if it was already read.</param>
        public void CatchUp(FrameFile ready = null)
        {
            if (ShellReady) return;
            if (shellAt > shown) { shell.Reset(); shellAt = -1; }
            if (shellAt + 1 < shown) Skip(shellAt + 1, ready);
            else Show(shown, current, again: true);
        }
        static double TimeOf(string file)
        {
            using var from = new BinaryReader(File.OpenRead(file));
            from.ReadInt32();
            return from.ReadDouble();
        }

        /// <summary>Lets the shell go on to this frame, without drawing it.</summary>
        public void Skip(int n, FrameFile ready = null)
        {
            if (shell == null || n != shellAt + 1) return;
            shellAt = n;
            var frame = ready ?? FrameFile.Load(files[n]);
            if (frame.Wide == 0) return;
            Fill(frame);
            if (frame.Flow != null) shell.Next(frame, cloud, walls, false);
        }

        /// <summary>Brings the fire and the walls to the graphics card.</summary>
        void Fill(FrameFile frame)
        {
            if (cloud == null || cloud.width != frame.Wide || cloud.height != frame.High || cloud.depth != frame.Deep)
            {
                if (cloud != null) DestroyImmediate(cloud);
                if (walls != null) DestroyImmediate(walls);
                cloud = new Texture3D(frame.Wide, frame.High, frame.Deep, TextureFormat.RGHalf, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                walls = new Texture3D(frame.Wide, frame.High, frame.Deep, TextureFormat.R8, false) { filterMode = FilterMode.Point };
            }
            cloud.SetPixelData(frame.Tets.Length > 0 ? WarmWalls(frame) : frame.Fire, 0);
            cloud.Apply(false);
            var wall = new byte[frame.Wide * frame.High * frame.Deep];
            System.Threading.Tasks.Parallel.For(0, wall.Length, i => { if (frame.Fire[4 * i] == 0 && frame.Fire[4 * i + 1] == 0) wall[i] = 255; });
            walls.SetPixelData(wall, 0);
            walls.Apply(false);
        }

        /// <param name="ready">The frame, if it was already read.</param>
        public void Show(int n, FrameFile ready = null, bool again = false)
        {
            if (n == shown && !again) return;
            shown = n;
            var frame = current = ready ?? FrameFile.Load(files[n]);
            ShowSolids(frame);
            if (box == null)
            {
                box = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
                box.name = "Fire";
                box.SetParent(transform, false);
                // From 0 to 1 instead of around the middle, so a place in the box is a place in the picture of the fire
                var filter = box.GetComponent<MeshFilter>();
                var mesh = Instantiate(filter.sharedMesh);
                mesh.vertices = mesh.vertices.Select(v => v + Vector3.one / 2).ToArray();
                mesh.RecalculateBounds();
                filter.sharedMesh = mesh;
                DestroyImmediate(box.GetComponent<Collider>());
                var shown3D = box.GetComponent<MeshRenderer>();
                shown3D.sharedMaterial = fire;
                shown3D.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            box.gameObject.SetActive(frame.Wide > 0);
            if (glow != null) glow.intensity = 0;
            Array.Clear(hazeStrong, 0, Lights);
            ShowHaze();
            if (frame.Wide == 0) return;

            Fill(frame);
            if (shell != null && frame.Flow != null && shellAt == n - 1) (drawn, shellAt) = (shell.Next(frame, cloud, walls, true), n);
            else if (shell == null || shellAt != n || drawn == null) drawn = cloud; // without the shell, until it has caught up
            var cells = new Vector3(frame.Wide, frame.High, frame.Deep);
            box.localPosition = frame.Low;
            box.localScale = cells * frame.Cell;
            fire.SetTexture("_Fire", drawn);
            fire.SetVector("_Cells", cells * (drawn.width / frame.Wide));
            fire.SetInteger("_Steps", 500 * (drawn.width / frame.Wide)); // too few shows as a hatch pattern
            fire.SetVector("_Size", cells * frame.Cell);
            Shine(frame);
        }

        /// <summary>A wall is 0 K in the frames. What's drawn is smooth between cells, so without this the fire gets a cold skin next to it.</summary>
        static byte[] WarmWalls(FrameFile frame)
        {
            byte[] was = frame.Fire, warm = (byte[])was.Clone();
            int[] size = { frame.Wide, frame.High, frame.Deep }, stride = { 1, frame.Wide, frame.Wide * frame.High };
            System.Threading.Tasks.Parallel.For(0, was.Length / 4, i =>
            {
                if (was[4 * i] != 0 || was[4 * i + 1] != 0) return;
                ushort hot = 0;
                int from = -1;
                for (int axis = 0; axis < 3; axis++)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        int at = i / stride[axis] % size[axis] + side, j = i + side * stride[axis];
                        if (at < 0 || at >= size[axis]) continue;
                        ushort t = BitConverter.ToUInt16(was, 4 * j); // halves above zero sort like whole numbers
                        if (t > hot) (hot, from) = (t, j);
                    }
                if (from >= 0) Buffer.BlockCopy(was, 4 * from, warm, 4 * i, 4);
            });
            return warm;
        }

        /// <summary>Solid things, as the sides of tetrahedra that aren't shared by two of them.</summary>
        void ShowSolids(FrameFile frame)
        {
            if (frame.Tets.Length == 0 && solids == null) return;
            if (solids == null)
            {
                solids = new GameObject("Solids", typeof(MeshFilter), typeof(MeshRenderer)).GetComponent<MeshFilter>();
                solids.transform.SetParent(transform, false);
                solids.GetComponent<MeshRenderer>().sharedMaterial = solid;
                solids.sharedMesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            }
            var sides = new System.Collections.Generic.Dictionary<(int, int, int), (int A, int B, int C, int Other)>();
            for (int t = 0; t < frame.Tets.Length; t += 4)
                for (int n = 0; n < 4; n++)
                {
                    int a = frame.Tets[t + (n + 1) % 4], b = frame.Tets[t + (n + 2) % 4], c = frame.Tets[t + (n + 3) % 4];
                    int least = Mathf.Min(a, Mathf.Min(b, c)), most = Mathf.Max(a, Mathf.Max(b, c));
                    var key = (least, a + b + c - least - most, most);
                    if (!sides.Remove(key)) sides.Add(key, (a, b, c, frame.Tets[t + n]));
                }
            // Each side has its own points, so edges stay sharp
            var points = new Vector3[3 * sides.Count];
            int i = 0;
            foreach (var (a, b, c, other) in sides.Values)
            {
                Vector3 p = frame.Points[a], q = frame.Points[b], r = frame.Points[c];
                if (Vector3.Dot(Vector3.Cross(q - p, r - p), frame.Points[other] - p) > 0) (q, r) = (r, q);
                (points[i], points[i + 1], points[i + 2]) = (p, q, r);
                i += 3;
            }
            var mesh = solids.sharedMesh;
            mesh.Clear();
            mesh.vertices = points;
            mesh.triangles = Enumerable.Range(0, points.Length).ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        /// <summary>
        /// One light in the middle of the glow, as strong as what gets out of the fire. That's followed along lines in
        /// six directions, so what's hidden behind other soot doesn't count. Same glow and shade as in Fire.shader.
        /// </summary>
        void Shine(FrameFile frame)
        {
            int[] size = { frame.Wide, frame.High, frame.Deep }, stride = { 1, frame.Wide, frame.Wide * frame.High };
            int count = frame.Wide * frame.High * frame.Deep;
            float full = fire.GetFloat("_WhiteHot");
            var waves = new Vector3(0.61f, 0.55f, 0.465f);
            var glows = new Vector3[count];
            var shade = new Vector3[count];
            System.Threading.Tasks.Parallel.For(0, count, i =>
            {
                float t = Mathf.HalfToFloat(BitConverter.ToUInt16(frame.Fire, 4 * i)), soot = Mathf.HalfToFloat(BitConverter.ToUInt16(frame.Fire, 4 * i + 2));
                if (t < 1) { shade[i] = Vector3.one; return; } // a wall
                if (soot <= 0) return;
                for (int c = 0; c < 3; c++)
                {
                    shade[i][c] = 1 - Mathf.Exp(-5e6f / waves[c] * soot / 1.8e6f * frame.Cell);
                    if (t > 700) glows[i][c] = Mathf.Exp(14388 / (waves[0] * full) - 14388 / (waves[c] * t)) * Mathf.Pow(waves[0] / waves[c], 5);
                }
            });
            // In a large fire not every line is needed to know how much light gets out
            int skip = count > 15000000 ? 4 : count > 3000000 ? 2 : 1;
            Vector3 sum = default, middle = default, seen = default;
            for (int axis = 0; axis < 3; axis++)
            {
                int a = (axis + 1) % 3, b = (axis + 2) % 3;
                for (int line = 0; line < size[a] * size[b]; line++)
                    for (int way = -1; way <= 1; way += 2)
                    {
                        if (line % size[a] % skip > 0 || line / size[a] % skip > 0) break;
                        int i = line % size[a] * stride[a] + line / size[a] * stride[b] + (way < 0 ? (size[axis] - 1) * stride[axis] : 0);
                        Vector3 ray = default;
                        for (int n = 0; n < size[axis]; n++, i += way * stride[axis]) ray += Vector3.Scale(glows[i] - ray, shade[i]);
                        sum += ray;
                        seen[a] += ray.x;
                        seen[b] += ray.x;
                        middle[a] += ray.x * (line % size[a] + 0.5f);
                        middle[b] += ray.x * (line / size[a] + 0.5f);
                    }
            }
            sum *= skip * skip;
            seen *= skip * skip;
            middle *= skip * skip;
            if (glow != null) glow.intensity = 0;
            if (lights != null) foreach (var light in lights) light.intensity = 0;
            LightSmoke(frame, sum / (2 * (size[0] * size[1] + size[1] * size[2] + size[2] * size[0])));
            if (sum.x < 1e-4f) return;
            // From 0 to 1 in the box. A line along an axis doesn't say where on that axis the glow is, the others do
            for (int axis = 0; axis < 3; axis++) middle[axis] /= seen[axis] * size[axis];
            // What one direction gets, and Unity leaves out the pi that a dull surface spreads light over
            Vector3 strong = sum / 6 * frame.Cell * frame.Cell / Mathf.PI * fire.GetFloat("_Exposure");
            if (glow == null) return;
            glow.transform.position = box.TransformPoint(middle);
            brightest = 0;
            foreach (var g in glows) brightest = Mathf.Max(brightest, g.x);
            Haze(0, glow.transform.position, strong, frame.Cell);
            glow.color = new Color(1, strong.y / strong.x, strong.z / strong.x).gamma; // Unity turns it back
            glow.intensity = strong.x;
            glow.range = 1000;
            if (frame.Tets.Length > 0) ShineFromMany(frame, glows, shade, skip);
            ShowHaze();
        }

        /// <summary>Works out how much light from the fire, the sky and the ground gets to each place in the smoke.</summary>
        void LightSmoke(FrameFile frame, Vector3 fromFire)
        {
            if (lit == null || lit.width != frame.Wide || lit.height != frame.High || lit.volumeDepth != frame.Deep)
            {
                if (lit != null) DestroyImmediate(lit);
                lit = new RenderTexture(frame.Wide, frame.High, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                    { dimension = UnityEngine.Rendering.TextureDimension.Tex3D, volumeDepth = frame.Deep, enableRandomWrite = true, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                lit.Create();
            }
            var sky = RenderSettings.skybox;
            Vector4 level = sky.GetColor("_Horizon").linear, up = (sky.GetColor("_Clouds").linear + sky.GetColor("_Gaps").linear) / 2;
            smoke.SetTexture(0, "_Fire", drawn);
            smoke.SetTexture(0, "_Walls", walls);
            smoke.SetTexture(0, "_Light", lit);
            smoke.SetInts("_Count", frame.Wide, frame.High, frame.Deep);
            smoke.SetFloat("_Meters", frame.Cell);
            smoke.SetFloat("_WhiteHot", fire.GetFloat("_WhiteHot"));
            smoke.SetVector("_Up", up);
            smoke.SetVector("_Level", level);
            smoke.SetVector("_Ground", 0.15f * (up + (Vector4)fromFire / 2)); // soil gives back 15%, and the fire only shines on it from above
            // In layers, because Windows stops a graphics card that's busy with one thing for two seconds
            for (int z = 0; z < frame.Deep; z += 16)
            {
                smoke.SetInt("_From", z);
                smoke.Dispatch(0, (frame.Wide + 3) / 4, (frame.High + 3) / 4, 4);
            }
            fire.SetTexture("_Light", lit);
        }

        const int Lights = 8;
        Light[] lights;
        readonly Vector4[] hazeAt = new Vector4[Lights], hazeStrong = new Vector4[Lights];
        float brightest;

        /// <summary>Lets the air around one part of the fire light up. That's as wide as a ball that shows as much glowing area to each side.</summary>
        void Haze(int n, Vector3 at, Vector3 strong, float atLeast)
        {
            float wide = Mathf.Sqrt(strong.x / Mathf.Max(brightest * fire.GetFloat("_Exposure"), 1e-6f));
            (hazeAt[n], hazeStrong[n]) = (new Vector4(at.x, at.y, at.z, Mathf.Max(wide, atLeast)), strong * Mathf.PI);
        }

        void ShowHaze()
        {
            if (haze == null) return;
            Shader.SetGlobalVectorArray("_FiresAt", hazeAt);
            Shader.SetGlobalVectorArray("_FiresStrong", hazeStrong);
            fire.SetFloat("_Sees", haze.sharedMaterial.GetFloat("_Sees"));
        }

        /// <summary>
        /// With walls around it, one light isn't enough: what burns in a room only comes out of the openings. So the fire
        /// is divided in parts, and the brightest ones get a light with shadows, in the middle of what glows there.
        /// </summary>
        void ShineFromMany(FrameFile frame, Vector3[] glows, Vector3[] shade, int skip)
        {
            const int Parts = 4;
            int[] size = { frame.Wide, frame.High, frame.Deep }, stride = { 1, frame.Wide, frame.Wide * frame.High };
            var strong = new Vector3[Parts * Parts * Parts];
            var outside = new Vector3[strong.Length]; // what gets out without a wall in the way
            var middle = new Vector3[strong.Length];
            var total = Vector3.zero;
            for (int axis = 0; axis < 3; axis++)
            {
                int a = (axis + 1) % 3, b = (axis + 2) % 3;
                for (int line = 0; line < size[a] * size[b]; line++)
                    for (int way = -1; way <= 1; way += 2)
                    {
                        if (line % size[a] % skip > 0 || line / size[a] % skip > 0) break;
                        int i = line % size[a] * stride[a] + line / size[a] * stride[b] + (way < 0 ? (size[axis] - 1) * stride[axis] : 0);
                        bool wall = false;
                        Vector3 through = Vector3.one; // from here back to where it gets out
                        for (int n = 0; n < size[axis]; n++, i += way * stride[axis])
                        {
                            if (shade[i].x >= 1) { (through, wall) = (Vector3.one, true); continue; } // what's behind a wall shines on that wall
                            if (shade[i] == Vector3.zero) continue;
                            Vector3 light = Vector3.Scale(through, Vector3.Scale(shade[i], glows[i]));
                            through = Vector3.Scale(through, Vector3.one - shade[i]);
                            if (light.x <= 0) continue;
                            int x = i % size[0], y = i / size[0] % size[1], z = i / stride[2];
                            int part = x * Parts / size[0] + Parts * (y * Parts / size[1] + Parts * (z * Parts / size[2]));
                            strong[part] += light;
                            if (!wall) outside[part] += light;
                            middle[part] += light.x * new Vector3((x + 0.5f) / size[0], (y + 0.5f) / size[1], (z + 0.5f) / size[2]);
                            total += light;
                        }
                    }
            }
            if (lights == null)
            {
                lights = new Light[Lights];
                for (int n = 0; n < Lights; n++)
                {
                    lights[n] = new GameObject($"Glow {n + 1}", typeof(Light)).GetComponent<Light>();
                    lights[n].transform.SetParent(transform, false);
                    (lights[n].type, lights[n].shadows, lights[n].range, lights[n].shadowNearPlane) = (LightType.Point, LightShadows.Soft, 300, 0.2f);
                }
            }
            glow.intensity = 0;
            Array.Clear(hazeStrong, 0, Lights);
            if (total.x <= 0) return;
            float meter = skip * skip * frame.Cell * frame.Cell / 6 / Mathf.PI * fire.GetFloat("_Exposure");
            var best = Enumerable.Range(0, strong.Length).OrderByDescending(n => strong[n].x).Take(Lights).Where(n => strong[n].x > 0).ToArray();
            float more = total.x / best.Sum(n => strong[n].x); // the rest isn't lost
            for (int n = 0; n < best.Length; n++)
            {
                Vector3 s = strong[best[n]];
                lights[n].transform.position = box.TransformPoint(middle[best[n]] / s.x);
                lights[n].color = new Color(1, s.y / s.x, s.z / s.x).gamma;
                lights[n].intensity = s.x * more * meter;
                // The air only lights up where you can see the fire from
                Haze(n, lights[n].transform.position, outside[best[n]] * (more * meter), Mathf.Max(size[0], size[2]) * frame.Cell / Parts / 4);
            }
        }

        void OnDestroy()
        {
            shell?.Dispose();
            foreach (UnityEngine.Object made in new UnityEngine.Object[] { cloud, walls, lit, fire, solids != null ? solids.sharedMesh : null, box != null ? box.GetComponent<MeshFilter>().sharedMesh : null })
                if (made != null) DestroyImmediate(made);
        }
    }
}