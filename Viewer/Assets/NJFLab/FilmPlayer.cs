using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>Plays the saved frames of a run.</summary>
    public sealed class FilmPlayer : MonoBehaviour
    {
        [Tooltip("A folder with .njf files, that a run made")] public string folder;
        [Tooltip("1 is as fast as it really goes")] public float speed = 0.5f;
        public Material fire;
        [Tooltip("Shines on the ground with the light of the fire")] public Light glow;

        [Tooltip("Air that lights up around the fire")] public Renderer haze;

        string[] files = Array.Empty<string>();
        Transform box;
        Texture3D cloud;
        int shown = -1;
        double[] times;
        float now;

        public int Count => files.Length;
        /// <summary>In seconds.</summary>
        public double Length => times[^1];

        public void Open(string from)
        {
            folder = from;
            files = Directory.GetFiles(from, "*.njf").OrderBy(f => f, StringComparer.Ordinal).ToArray();
            if (files.Length == 0) throw new InvalidOperationException($"There are no frames in {from}");
            times = files.Select(TimeOf).ToArray();
            shown = -1;
        }

        static double TimeOf(string file)
        {
            using var from = new BinaryReader(File.OpenRead(file));
            from.ReadInt32();
            return from.ReadDouble();
        }

        void Start() => Open(folder);

        void Update()
        {
            now += Time.deltaTime * speed;
            if (now > times[^1]) now = 0;
            int n = Array.BinarySearch(times, now);
            Show(Mathf.Clamp(n < 0 ? ~n - 1 : n, 0, files.Length - 1));
        }

        public void Show(int n)
        {
            if (n == shown) return;
            shown = n;
            var frame = FrameFile.Load(files[n]);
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
                shown3D.sharedMaterial = fire = new Material(fire);
                shown3D.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            box.gameObject.SetActive(frame.Wide > 0);
            if (glow != null) glow.intensity = 0;
            if (haze != null) haze.sharedMaterial.SetVector("_FireStrong", default);
            if (frame.Wide == 0) return;

            if (cloud == null || cloud.width != frame.Wide || cloud.height != frame.High || cloud.depth != frame.Deep)
            {
                if (cloud != null) DestroyImmediate(cloud);
                cloud = new Texture3D(frame.Wide, frame.High, frame.Deep, TextureFormat.RGHalf, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            }
            cloud.SetPixelData(frame.Fire, 0);
            cloud.Apply(false);
            var cells = new Vector3(frame.Wide, frame.High, frame.Deep);
            box.localPosition = frame.Low;
            box.localScale = cells * frame.Cell;
            fire.SetTexture("_Fire", cloud);
            fire.SetVector("_Cells", cells);
            fire.SetVector("_Size", cells * frame.Cell);
            Shine(frame);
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
                if (soot <= 0) return;
                for (int c = 0; c < 3; c++)
                {
                    shade[i][c] = 1 - Mathf.Exp(-5e6f / waves[c] * soot / 1.8e6f * frame.Cell);
                    if (t > 700) glows[i][c] = Mathf.Exp(14388 / (waves[0] * full) - 14388 / (waves[c] * t)) * Mathf.Pow(waves[0] / waves[c], 5);
                }
            });
            Vector3 sum = default, middle = default, seen = default;
            for (int axis = 0; axis < 3; axis++)
            {
                int a = (axis + 1) % 3, b = (axis + 2) % 3;
                for (int line = 0; line < size[a] * size[b]; line++)
                    for (int way = -1; way <= 1; way += 2)
                    {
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
            if (glow != null) glow.intensity = 0;
            fire.SetVector("_FireLight", default);
            if (sum.x < 1e-4f) return;
            // From 0 to 1 in the box. A line along an axis doesn't say where on that axis the glow is, the others do
            for (int axis = 0; axis < 3; axis++) middle[axis] /= seen[axis] * size[axis];
            // What one direction gets, and Unity leaves out the pi that a dull surface spreads light over
            Vector3 strong = sum / 6 * frame.Cell * frame.Cell / Mathf.PI * fire.GetFloat("_Exposure");
            fire.SetVector("_FireLight", sum / (2 * (size[0] * size[1] + size[1] * size[2] + size[2] * size[0])));
            if (glow == null) return;
            glow.transform.position = box.TransformPoint(middle);
            if (haze != null)
            {
                // As wide as a ball that shows as much glowing area to each side
                float red = 0;
                foreach (var g in glows) red = Mathf.Max(red, g.x);
                float wide = Mathf.Sqrt(strong.x / Mathf.Max(red * fire.GetFloat("_Exposure"), 1e-6f));
                Vector3 at = glow.transform.position;
                haze.sharedMaterial.SetVector("_FireAt", new Vector4(at.x, at.y, at.z, Mathf.Max(wide, frame.Cell)));
                haze.sharedMaterial.SetVector("_FireStrong", strong * Mathf.PI);
            }
            glow.color = new Color(1, strong.y / strong.x, strong.z / strong.x).gamma; // Unity turns it back
            glow.intensity = strong.x;
            glow.range = 1000;
        }
    }
}