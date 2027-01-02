using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace NJFLab.Viewer
{
    /// <summary>Draws the saved frames of a run. Who uses it decides which one and when.</summary>
    public sealed class FilmPlayer : MonoBehaviour
    {
        public Material fire;
        [Tooltip("Shines on the ground with the light of the fire")] public Light glow;

        [Tooltip("Air that lights up around the fire")] public Renderer haze;

        [Tooltip("What solid things are made of")] public Material solid;
        [Tooltip("The same for imported models, that can burn")] public Material burnt;
        [Tooltip("Works out how much light gets to the smoke")] public ComputeShader smoke;
        [Tooltip("Puts the shards of buildings where their pieces are")] public ComputeShader shardSums;

        [Tooltip("The bits that fly along with the fire")] public Material bits;

        [Tooltip("Flat colors, for the forces")] public Material flat;

        Forces forces;
        bool pure;
        /// <summary>Only the structure and what pushes on it: no fire, smoke, dust or light to work out. So each frame is there right away.</summary>
        public bool Pure { get => pure; set { if (pure == value) return; pure = value; Relight(); } }

        Shell shell;
        int shellAt = -1; // the last frame that the shell went on to. It needs all of them, one after the other
        FrameFile current;

        string[] files = Array.Empty<string>();
        MeshFilter solids;
        Transform box;
        Texture3D cloud, walls;
        Texture3D fog, dust;
        /// <summary>Layers that can be left out of the picture.</summary>
        public bool showDust = true, showFog = true, showSolids = true, showFire = true;
        RenderTexture lit, wide, wideNext, wideFirst;
        bool anyWalls; // there are cells in this frame that are blocked
        Transform models; // what was imported, drawn smooth
        Shards shards;    // the same, for when it breaks
        Texture drawn; // the fire with its shell
        int shown = -1;
        double[] times = Array.Empty<double>();

        public int Count => files.Length;
        public int Shown => shown;
        public double[] Times => times;
        public string FileOf(int n) => files[n];
        /// <summary>False while the frame on screen still has to get its shell.</summary>
        public bool ShellReady => pure || shell == null || shown < 0 || shellAt == shown || current?.Flow == null;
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
            shards?.Dispose();
            shards = Shards.Load(from, shardSums);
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

        Material[] PaintOf(int model, int part) => pure ? new[] { flat, flat } : new[] { models.GetChild(model).GetComponent<MeshRenderer>().sharedMaterials[part], insides[model][part] };
        readonly System.Collections.Generic.List<Material[]> insides = new(); // for each model: what its parts look like where they broke
        Material Paint(Color color, string stuff)
        {
            var paint = new Material(burnt) { color = color };
            Scorch.Put(paint);
            paint.SetFloat("_Cull", 0); // many models are open somewhere, and floors are seen from below too
            paint.SetFloat("_Smoothness", ModelFile.Smooth(stuff));
            return paint;
        }

        /// <summary>The imported models. The frames only have the cells that they block.</summary>
        public void SetModels(System.Collections.Generic.IEnumerable<(Thing Thing, ModelFile File)> to)
        {
            if (models != null)
            {
                foreach (var had in models.GetComponentsInChildren<MeshRenderer>()) foreach (var paint in had.sharedMaterials) DestroyImmediate(paint);
                DestroyImmediate(models.gameObject);
            }
            foreach (var broken in insides) foreach (var paint in broken) DestroyImmediate(paint);
            insides.Clear();
            shards?.Hide(); // it has the same materials
            models = new GameObject("Models").transform;
            models.SetParent(transform, false);
            foreach (var (t, file) in to)
            {
                var made = new GameObject(t.name, typeof(MeshFilter), typeof(MeshRenderer));
                made.transform.SetParent(models, false);
                (made.transform.localPosition, made.transform.localRotation) = (t.Place, Quaternion.Euler(0, -t.turn, 0));
                made.transform.localScale = new Vector3(t.wide / Mathf.Max(file.size.x, 1e-4f), t.high / Mathf.Max(file.size.y, 1e-4f), t.deep / Mathf.Max(file.size.z, 1e-4f));
                made.GetComponent<MeshFilter>().sharedMesh = file.Mesh;
                made.GetComponent<MeshRenderer>().sharedMaterials = file.parts.Select((p, n) =>
                {
                    string stuff = t.StuffOf(n, file);
                    return Paint(p.color, stuff);
                }).ToArray();
                insides.Add(file.parts.Select((p, n) => Paint(ModelFile.Inside(t.StuffOf(n, file), p.color), t.StuffOf(n, file))).ToArray());
                // What's left out isn't drawn either
                if (file.parts.Where((_, n) => t.StuffOf(n, file) == ModelFile.Open).Any()) made.GetComponent<MeshFilter>().sharedMesh = file.Without(n => t.StuffOf(n, file) == ModelFile.Open);
            }
            models.gameObject.SetActive(showSolids);
        }

        public const int MostLamps = 8;
        readonly Light[] lamps = new Light[MostLamps];
        readonly Vector4[] lampsAt = new Vector4[MostLamps], lampsStrong = new Vector4[MostLamps];
        int lampCount;
        /// <summary>The lights that somebody placed. They light up the ground, walls, smoke, dust and the air around them.</summary>
        public void SetLamps((Vector3 At, Vector3 Strong)[] to)
        {
            lampCount = Mathf.Min(to.Length, MostLamps);
            for (int n = 0; n < MostLamps; n++)
            {
                bool on = n < lampCount;
                (lampsAt[n], lampsStrong[n]) = (on ? to[n].At : Vector4.zero, on ? to[n].Strong : Vector4.zero);
                (hazeAt[Lights + n], hazeStrong[Lights + n]) = (new Vector4(lampsAt[n].x, lampsAt[n].y, lampsAt[n].z, 0.2f), lampsStrong[n] * Mathf.PI);
                if (lamps[n] == null && on)
                {
                    lamps[n] = new GameObject($"Lamp {n + 1}", typeof(Light)).GetComponent<Light>();
                    lamps[n].transform.SetParent(transform, false);
                    (lamps[n].type, lamps[n].shadows, lamps[n].range, lamps[n].shadowNearPlane) = (LightType.Point, LightShadows.Soft, 300, 0.05f);
                }
                if (lamps[n] == null) continue;
                float most = Mathf.Max(lampsStrong[n].x, lampsStrong[n].y, lampsStrong[n].z);
                (lamps[n].enabled, lamps[n].intensity) = (most > 0, most);
                lamps[n].transform.position = lampsAt[n];
                if (most > 0) lamps[n].color = new Color(lampsStrong[n].x / most, lampsStrong[n].y / most, lampsStrong[n].z / most).gamma; // Unity turns it back
            }
            Relight();
        }

        /// <summary>Lets the shell go one frame closer to the one on screen.</summary>
        /// <param name="ready">The frame it needs, if it was already read.</param>
        public void CatchUp(FrameFile ready = null)
        {
            if (ShellReady) return;
            if (shellAt > shown) { shell.Reset(); shellAt = -1; }
            if (shellAt + 1 < shown) Skip(shellAt + 1, ready);
            else Show(shown, current, again: true);
        }
        /// <summary>Nothing is open anymore.</summary>
        public void Close()
        {
            (files, times, shown, current, shellAt) = (Array.Empty<string>(), Array.Empty<double>(), -1, null, -1);
            shards?.Dispose();
            shards = null;
            shell?.Reset();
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
            var wall = new byte[frame.Wide * frame.High * frame.Deep];
            System.Threading.Tasks.Parallel.For(0, wall.Length, i => { if (frame.Fire[4 * i] == 0 && frame.Fire[4 * i + 1] == 0) wall[i] = 255; });
            anyWalls = Array.IndexOf(wall, (byte)255) >= 0;
            cloud.SetPixelData(anyWalls ? WarmWalls(frame, models != null && models.childCount > 0) : frame.Fire, 0);
            cloud.Apply(false);
            (fog, dust) = (Veil(fog, showFog ? frame.Fog : null), Veil(dust, showDust ? frame.Dust : null));
            Texture3D Veil(Texture3D had, byte[] values)
            {
                if (had != null) DestroyImmediate(had);
                var made = new Texture3D(values == null ? 1 : frame.Wide, values == null ? 1 : frame.High, values == null ? 1 : frame.Deep, TextureFormat.RHalf, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                made.SetPixelData(values ?? new byte[2], 0);
                made.Apply(false);
                return made;
            }
            fire.SetTexture("_Dust", dust);
            fire.SetTexture("_Fog", fog);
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
            if (solids != null) solids.gameObject.SetActive(showSolids);
            bool breaks = shards != null && frame.Moved != null && models != null && models.childCount > 0;
            if (models != null)
            {
                models.gameObject.SetActive(showSolids);
                foreach (Transform model in models) model.gameObject.SetActive(!breaks);
            }
            if (breaks && showSolids) shards.Show(transform, int.Parse(Path.GetFileNameWithoutExtension(files[n])), frame.Moved, (model, part) => PaintOf(Mathf.Min(model, models.childCount - 1), part), pure ? Forces.Paint(frame) : null, pure ? null : frame.Burnt);
            if (breaks && frame.Burnt != null) Scorch.Glow(fire.GetFloat("_WhiteHot"), fire.GetFloat("_Exposure"));
            else shards?.Hide();
            haze.enabled = !pure;
            if (pure)
            {
                if (box != null) box.gameObject.SetActive(false);
                if (glow != null) glow.intensity = 0;
                (forces ??= new Forces(transform, flat)).Show(frame);
                return;
            }
            forces?.Hide();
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
            box.gameObject.SetActive(frame.Wide > 0 && showFire);
            if (glow != null) glow.intensity = 0;
            Array.Clear(hazeStrong, 0, Lights);
            ShowHaze();
            if (frame.Wide == 0 || !showFire)
            {
                if (shellAt == n - 1) shellAt = n; // nothing burns yet, and the shell goes on from the next one
                return;
            }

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
            var trails = shell != null && shellAt == n && drawn != cloud && shell.Moved != null ? shell.Trails : null;
            fire.SetVector("_GritLow", frame.Low);
            fire.SetVector("_GritNow", trails != null ? new Vector4(shell.TrailClock, Shell.Lasts, 0, 0) : Vector4.zero);
            if (trails != null)
            {
                for (int t = 0; t < trails.Length; t++) fire.SetTexture("_Trail" + t, trails[t]);
                fire.SetTexture("_Moved", shell.Moved);
            }
            Shine(frame);
        }

        /// <summary>A wall is 0 K in the frames. What's drawn is smooth between cells, so without this the fire gets a cold skin next to it.</summary>
        /// <param name="smooth">What stands there is drawn smooth, and can be thinner than a cell. Then a cell in it has open air on both sides, and
        /// gets the soot of the clearest one, so fire inside never shows on the outside.</param>
        static byte[] WarmWalls(FrameFile frame, bool smooth)
        {
            byte[] was = frame.Fire, warm = (byte[])was.Clone();
            int[] size = { frame.Wide, frame.High, frame.Deep }, stride = { 1, frame.Wide, frame.Wide * frame.High };
            System.Threading.Tasks.Parallel.For(0, was.Length / 4, i =>
            {
                if (was[4 * i] != 0 || was[4 * i + 1] != 0) return;
                ushort hot = 0, clear = ushort.MaxValue;
                int from = -1;
                for (int axis = 0; axis < 3; axis++)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        int at = i / stride[axis] % size[axis] + side, j = i + side * stride[axis];
                        if (at < 0 || at >= size[axis]) continue;
                        ushort t = BitConverter.ToUInt16(was, 4 * j); // halves above zero sort like whole numbers
                        if (t > hot) (hot, from) = (t, j);
                        if (t > 0) clear = Math.Min(clear, BitConverter.ToUInt16(was, 4 * j + 2));
                    }
                if (from < 0) return;
                Buffer.BlockCopy(was, 4 * from, warm, 4 * i, 4);
                if (smooth) (warm[4 * i + 2], warm[4 * i + 3]) = ((byte)clear, (byte)(clear >> 8));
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

        const int Half1 = 0x3C00; // 1 as a half float. Halves above zero sort like whole numbers, and colder than 1 K is a wall

        static (int T, int Soot) Bits(byte[] fire, int i) => (fire[4 * i] | fire[4 * i + 1] << 8, fire[4 * i + 2] | fire[4 * i + 3] << 8);

        /// <summary>Works out rows on all cores, and gives them back in order, so sums are the same each time.</summary>
        static T[] Rows<T>(int count, int skip, Func<int, T> of)
        {
            var all = new T[(count + skip - 1) / skip];
            System.Threading.Tasks.Parallel.For(0, all.Length, n => all[n] = of(n * skip));
            return all;
        }

        Vector3[] glowTable, shadeTable;
        float tableCell, tableFull;
        /// <summary>The glow of each temperature and the shade of each amount of soot. As half floats there are only so many of them.</summary>
        (Vector3[] Glow, Vector3[] Shade) Tables(float cell, float full)
        {
            if (glowTable != null && (tableCell, tableFull) == (cell, full)) return (glowTable, shadeTable);
            (tableCell, tableFull) = (cell, full);
            var waves = new Vector3(0.61f, 0.55f, 0.465f);
            (glowTable, shadeTable) = (new Vector3[1 << 16], new Vector3[1 << 16]);
            for (int bits = 0; bits < 0x7C00; bits++)
                for (int c = 0; c < 3; c++)
                {
                    float value = Mathf.HalfToFloat((ushort)bits);
                    shadeTable[bits][c] = 1 - Mathf.Exp(-5e6f / waves[c] * value / 1.8e6f * cell);
                    if (value > 700) glowTable[bits][c] = Mathf.Exp(14388 / (waves[0] * full) - 14388 / (waves[c] * value)) * Mathf.Pow(waves[0] / waves[c], 5);
                }
            return (glowTable, shadeTable);
        }

        /// <summary>
        /// One light in the middle of the glow, as strong as what gets out of the fire. That's followed along lines in
        /// six directions, so what's hidden behind other soot doesn't count. Same glow and shade as in Fire.shader.
        /// </summary>
        void Shine(FrameFile frame)
        {
            int[] size = { frame.Wide, frame.High, frame.Deep }, stride = { 1, frame.Wide, frame.Wide * frame.High };
            int count = frame.Wide * frame.High * frame.Deep;
            var (glows, shade) = Tables(frame.Cell, fire.GetFloat("_WhiteHot"));
            // In a large fire not every line is needed to know how much light gets out
            int skip = count > 15000000 ? 4 : count > 3000000 ? 2 : 1;
            Vector3 sum = default, middle = default, seen = default;
            for (int axis = 0; axis < 3; axis++)
            {
                int a = (axis + 1) % 3, b = (axis + 2) % 3, along = axis;
                foreach (var (light, atA, atB) in Rows(size[b], skip, row =>
                {
                    Vector3 light = default, atA = default, atB = default;
                    for (int column = 0; column < size[a]; column += skip)
                        for (int way = -1; way <= 1; way += 2)
                        {
                            int i = column * stride[a] + row * stride[b] + (way < 0 ? (size[along] - 1) * stride[along] : 0);
                            Vector3 ray = default;
                            for (int n = 0; n < size[along]; n++, i += way * stride[along])
                            {
                                var (t, soot) = Bits(frame.Fire, i);
                                if (t < Half1) ray = default; // a wall
                                else if (soot != 0) ray += Vector3.Scale(glows[t] - ray, shade[soot]);
                            }
                            light += ray;
                            atA.x += ray.x * (column + 0.5f);
                            atB.x += ray.x * (row + 0.5f);
                        }
                    return (light, atA, atB);
                }))
                {
                    sum += light;
                    seen[a] += light.x;
                    seen[b] += light.x;
                    middle[a] += atA.x;
                    middle[b] += atB.x;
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
            brightest = glows[Rows(frame.Deep, 1, layer =>
            {
                int hottest = 0;
                for (int i = layer * stride[2]; i < (layer + 1) * stride[2]; i++)
                {
                    var (t, soot) = Bits(frame.Fire, i);
                    if (soot != 0 && t > hottest) hottest = t;
                }
                return hottest;
            }).Max()].x;
            Haze(0, glow.transform.position, strong, frame.Cell);
            glow.color = new Color(1, strong.y / strong.x, strong.z / strong.x).gamma; // Unity turns it back
            glow.intensity = strong.x;
            glow.range = 1000;
            if (anyWalls) ShineFromMany(frame, glows, shade, skip);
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
            // Fog and dust without soot get its light in cells that are 4 times as wide
            bool dusty = showDust && frame.Dust != null, foggy = dusty || showFog && frame.Fog != null;
            var far = foggy ? new Vector3Int((frame.Wide + 3) / 4, (frame.High + 3) / 4, (frame.Deep + 3) / 4) : Vector3Int.one;
            if (wide == null || wide.width != far.x || wide.height != far.y || wide.volumeDepth != far.z)
            {
                (wide, wideNext, wideFirst) = (Wide(wide), Wide(wideNext), Wide(wideFirst));
                RenderTexture Wide(RenderTexture had)
                {
                    if (had != null) DestroyImmediate(had);
                    var made = new RenderTexture(far.x, far.y, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                        { dimension = UnityEngine.Rendering.TextureDimension.Tex3D, volumeDepth = far.z, enableRandomWrite = true, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                    made.Create();
                    return made;
                }
            }
            for (int kernel = 0; kernel < 3; kernel++)
            {
                smoke.SetTexture(kernel, "_Fire", drawn);
                smoke.SetTexture(kernel, "_Walls", walls);
                smoke.SetTexture(kernel, "_Fog", fog);
                smoke.SetTexture(kernel, "_Dust", dust);
            }
            smoke.SetTexture(0, "_Wide", wideFirst);
            smoke.SetTexture(0, "_WideLight", wide);
            smoke.SetTexture(2, "_WideFirst", wideFirst);
            smoke.SetTexture(1, "_Light", lit);
            smoke.SetInt("_Lamps", lampCount);
            smoke.SetVectorArray("_LampsAt", Array.ConvertAll(lampsAt, at => (Vector4)(((Vector3)at - frame.Low) / frame.Cell)));
            smoke.SetVectorArray("_LampsStrong", Array.ConvertAll(lampsStrong, s => s / (4 * frame.Cell * frame.Cell)));
            smoke.SetInts("_WideCount", far.x, far.y, far.z);
            smoke.SetInts("_Count", frame.Wide, frame.High, frame.Deep);
            smoke.SetFloat("_Meters", frame.Cell);
            smoke.SetFloat("_WhiteHot", fire.GetFloat("_WhiteHot"));
            smoke.SetVector("_Up", up);
            smoke.SetVector("_Level", level);
            smoke.SetVector("_Ground", 0.15f * (up + (Vector4)fromFire / 2)); // soil gives back 15%, and the fire only shines on it from above
            // In layers, because Windows stops a graphics card that's busy with one thing for two seconds
            Layers(0);
            // From grain to grain. After six times there's hardly any light left to add
            var (now, next) = (wideFirst, wide);
            for (int turn = 0; turn < 6 && dusty; turn++)
            {
                smoke.SetTexture(2, "_WideLight", now);
                smoke.SetTexture(2, "_Wide", next);
                Layers(2);
                (now, next) = (next, now == wideFirst ? wideNext : now);
            }
            smoke.SetTexture(1, "_WideLight", now);
            void Layers(int kernel)
            {
                for (int z = 0; z < far.z; z += 4)
                {
                    smoke.SetInt("_From", z);
                    smoke.Dispatch(kernel, (far.x + 3) / 4, (far.y + 3) / 4, 1);
                    if (foggy) GL.Flush();
                }
            }
            for (int z = 0; z < frame.Deep; z += 16)
            {
                smoke.SetInt("_From", z);
                smoke.Dispatch(1, (frame.Wide + 3) / 4, (frame.High + 3) / 4, 4);
            }
            fire.SetTexture("_Light", lit);
            if (bits == null) return;
            bits.SetTexture("_Light", lit);
            bits.SetTexture("_Fire", drawn);
            bits.SetVector("_Low", frame.Low);
            bits.SetVector("_Size", new Vector3(frame.Wide, frame.High, frame.Deep) * frame.Cell);
            bits.SetFloat("_Cell", frame.Cell / 2);
            foreach (string same in new[] { "_WhiteHot", "_Gives", "_Exposure" }) bits.SetFloat(same, fire.GetFloat(same));
        }

        const int Lights = 8;
        Light[] lights;
        readonly Vector4[] hazeAt = new Vector4[Lights + MostLamps], hazeStrong = new Vector4[Lights + MostLamps];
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
                int a = (axis + 1) % 3, b = (axis + 2) % 3, along = axis;
                foreach (var row in Rows(size[b], skip, line =>
                {
                    var mine = new (Vector3 Strong, Vector3 Outside, Vector3 Middle)[strong.Length];
                    for (int column = 0; column < size[a]; column += skip)
                        for (int way = -1; way <= 1; way += 2)
                        {
                            int i = column * stride[a] + line * stride[b] + (way < 0 ? (size[along] - 1) * stride[along] : 0);
                            bool wall = false;
                            Vector3 through = Vector3.one; // from here back to where it gets out
                            for (int n = 0; n < size[along]; n++, i += way * stride[along])
                            {
                                var (t, soot) = Bits(frame.Fire, i);
                                if (t < Half1) { (through, wall) = (Vector3.one, true); continue; } // what's behind a wall shines on that wall
                                if (soot == 0) continue;
                                Vector3 light = Vector3.Scale(through, Vector3.Scale(shade[soot], glows[t]));
                                through = Vector3.Scale(through, Vector3.one - shade[soot]);
                                if (light.x <= 0) continue;
                                int x = i % size[0], y = i / size[0] % size[1], z = i / stride[2];
                                ref var part = ref mine[x * Parts / size[0] + Parts * (y * Parts / size[1] + Parts * (z * Parts / size[2]))];
                                part.Strong += light;
                                if (!wall) part.Outside += light;
                                part.Middle += light.x * new Vector3((x + 0.5f) / size[0], (y + 0.5f) / size[1], (z + 0.5f) / size[2]);
                            }
                        }
                    return mine;
                }))
                    for (int n = 0; n < strong.Length; n++)
                    {
                        strong[n] += row[n].Strong;
                        outside[n] += row[n].Outside;
                        middle[n] += row[n].Middle;
                        total += row[n].Strong;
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

        /// <summary>Draws the bits over the fire. URP wants a pass of its own for that.</summary>
        sealed class BitsPass : ScriptableRenderPass
        {
            public Material Look;
            public (ComputeBuffer Bits, ComputeBuffer Args) What;
            sealed class Data { public Material Look; public ComputeBuffer Args; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var to = frame.Get<UniversalResourceData>();
                using var pass = graph.AddRasterRenderPass<Data>("Bits", out var data);
                (data.Look, data.Args) = (Look, What.Args);
                pass.SetRenderAttachment(to.activeColorTexture, 0);
                pass.SetRenderAttachmentDepth(to.activeDepthTexture, AccessFlags.Read);
                pass.AllowPassCulling(false);
                pass.SetRenderFunc((Data d, RasterGraphContext c) => c.cmd.DrawProceduralIndirect(Matrix4x4.identity, d.Look, 0, MeshTopology.Triangles, d.Args));
            }
        }
        readonly BitsPass pass = new() { renderPassEvent = RenderPassEvent.AfterRenderingTransparents };

        void AddBits(ScriptableRenderContext _, Camera camera)
        {
            if (shell == null || shell.Shown.Bits == null || shellAt != shown || current?.Flow == null || bits == null) return;
            bits.SetBuffer("_Shown", shell.Shown.Bits);
            bits.SetFloat("_Half", shell.Half);
            (pass.Look, pass.What) = (bits, shell.Shown);
            camera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(pass);
        }

        /// <summary>Stage calls this, because in the editor nothing starts by itself.</summary>
        public void Begin() => RenderPipelineManager.beginCameraRendering += AddBits;

        void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= AddBits;
            shell?.Dispose();
            foreach (UnityEngine.Object made in new UnityEngine.Object[] { cloud, walls, fog, dust, lit, wide, fire, bits, solids != null ? solids.sharedMesh : null, box != null ? box.GetComponent<MeshFilter>().sharedMesh : null })
                if (made != null) DestroyImmediate(made);
        }
    }
}