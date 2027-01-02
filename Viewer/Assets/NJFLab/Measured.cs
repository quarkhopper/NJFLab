using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>
    /// How large an explosion gets, and when: from the saved frames, at about 30 moments. The cloud is everything that you can hardly see
    /// through from the side (fire, smoke, dust and fog), so thin haze around it doesn't count.
    /// </summary>
    [Serializable]
    public sealed class Measured
    {
        /// <summary>The cloud in one layer of height, in meters.</summary>
        [Serializable] public struct Layer { public float low, high, x0, x1, z0, z1; }
        [Serializable]
        public sealed class Moment
        {
            public double time;
            /// <summary>The top of the cloud and how wide it is (m), how much of it is hotter than 1000 K (m3), and its hottest place (K).</summary>
            public float top, wide, fire, hottest;
            public List<Layer> layers = new();
        }
        public int version = 1, frames;
        public List<Moment> moments = new();

        public static Task<Measured> Of(string folder, string[] files, bool finished) => Task.Run(() =>
        {
            string kept = Path.Combine(folder, "measured.json");
            if (finished && File.Exists(kept))
            {
                var was = JsonUtility.FromJson<Measured>(File.ReadAllText(kept));
                if (was.version == 1 && was.frames == files.Length) return was;
            }
            var made = new Measured { frames = files.Length };
            int many = Math.Min(files.Length, 30);
            for (int n = 0; n < many; n++) made.moments.Add(Look(FrameFile.Load(files[many < 2 ? 0 : n * (files.Length - 1) / (many - 1)], flow: false)));
            if (finished) File.WriteAllText(kept, JsonUtility.ToJson(made));
            return made;
        });

        static readonly Lazy<float[]> Halves = new(() => Enumerable.Range(0, 1 << 16).Select(n => n < 0x7C00 ? Mathf.HalfToFloat((ushort)n) : 0).ToArray());

        static Moment Look(FrameFile f)
        {
            var moment = new Moment { time = f.Time };
            if (f.Wide == 0) return moment;
            float[] halves = Halves.Value;
            int wide = f.Wide, high = f.High, deep = f.Deep;
            float cell = f.Cell;
            // How much is in the way, looking along x and along z
            float[] alongX = new float[high * deep], alongZ = new float[wide * high], fire = new float[deep], hottest = new float[deep];
            var mine = new float[deep][];
            float At(byte[] of, int i) => halves[of[i] | of[i + 1] << 8];
            Parallel.For(0, deep, z =>
            {
                var side = mine[z] = new float[wide * high];
                for (int y = 0, i = z * wide * high; y < high; y++)
                    for (int x = 0; x < wide; x++, i++)
                    {
                        float soot = At(f.Fire, 4 * i + 2), stops = 5 * soot; // the same as in Smoke.hlsl, for green light
                        if (soot > 0.01f)
                        {
                            float hot = At(f.Fire, 4 * i);
                            hottest[z] = Math.Max(hottest[z], hot);
                            if (hot > 1000) fire[z]++;
                        }
                        if (f.Fog != null) stops += 0.3f * At(f.Fog, 2 * i);
                        if (f.Dust != null) stops += 0.028f * At(f.Dust, 2 * i);
                        alongX[y + z * high] += stops * cell;
                        side[x + y * wide] = stops * cell;
                    }
            });
            foreach (var side in mine) for (int i = 0; i < side.Length; i++) alongZ[i] += side[i];
            (moment.fire, moment.hottest) = (fire.Sum() * cell * cell * cell, hottest.Max());

            int thick = Math.Max(1, high / 48);
            float left = float.MaxValue, right = float.MinValue, front = float.MaxValue, back = float.MinValue;
            for (int from = 0; from < high; from += thick)
            {
                int x0 = wide, x1 = -1, z0 = deep, z1 = -1, top = -1;
                for (int y = from; y < Math.Min(from + thick, high); y++)
                {
                    for (int x = 0; x < wide; x++) if (alongZ[x + y * wide] > 1) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); top = y; }
                    for (int z = 0; z < deep; z++) if (alongX[y + z * high] > 1) { z0 = Math.Min(z0, z); z1 = Math.Max(z1, z); top = y; }
                }
                if (x1 < 0 || z1 < 0) continue;
                var layer = new Layer
                {
                    low = f.Low.y + from * cell, high = f.Low.y + (top + 1) * cell,
                    x0 = f.Low.x + x0 * cell, x1 = f.Low.x + (x1 + 1) * cell, z0 = f.Low.z + z0 * cell, z1 = f.Low.z + (z1 + 1) * cell,
                };
                moment.layers.Add(layer);
                moment.top = layer.high;
                (left, right, front, back) = (Math.Min(left, layer.x0), Math.Max(right, layer.x1), Math.Min(front, layer.z0), Math.Max(back, layer.z1));
            }
            if (moment.layers.Count > 0) moment.wide = Math.Max(right - left, back - front);
            return moment;
        }

        /// <summary>When there's less than 1% left of the largest fire (s), or below 0 if it's still burning at the end.</summary>
        public double FireOut()
        {
            float most = moments.Max(m => m.fire);
            int last = moments.FindLastIndex(m => m.fire > 0.01f * most);
            return most <= 0 || last == moments.Count - 1 ? -1 : moments[last + 1].time;
        }

        /// <summary>Where the edges of the cloud are in the picture: 0 is left and below, and 1 right and above. Null without a cloud.</summary>
        static Rect? InPicture(Moment moment, View view, float shape)
        {
            if (moment.layers.Count == 0) return null;
            Vector3 eye = view.Eye, ahead = (view.Target - eye).normalized, right = Vector3.Cross(Vector3.up, ahead).normalized, up = Vector3.Cross(ahead, right);
            float half = Mathf.Tan(view.lens / 2 * Mathf.Deg2Rad);
            Vector2 low = Vector2.one * float.MaxValue, high = Vector2.one * float.MinValue;
            foreach (var l in moment.layers)
                for (int n = 0; n < 16; n++)
                {
                    float turn = (n >> 1) * Mathf.PI / 4; // the corners of a round cloud are empty, so this goes around it
                    Vector3 at = new((l.x0 + l.x1) / 2 + Mathf.Cos(turn) * (l.x1 - l.x0) / 2, (n & 1) == 0 ? l.low : l.high, (l.z0 + l.z1) / 2 + Mathf.Sin(turn) * (l.z1 - l.z0) / 2);
                    at -= eye;
                    var on = new Vector2(Vector3.Dot(at, right) / shape, Vector3.Dot(at, up)) / (Mathf.Max(Vector3.Dot(at, ahead), 0.01f) * half);
                    (low, high) = (Vector2.Min(low, on), Vector2.Max(high, on));
                }
            return Rect.MinMaxRect((low.x + 1) / 2, (low.y + 1) / 2, (high.x + 1) / 2, (high.y + 1) / 2);
        }

        /// <summary>The moments when a part of the cloud is above the picture, and when it's next to it. What's below it doesn't count, because that's the ground.</summary>
        public (List<Moment> Above, List<Moment> Beside) Cut(View view, float shape, float room = 0)
        {
            var at = moments.Select(m => (Moment: m, In: InPicture(m, view, shape))).Where(m => m.In != null).ToList();
            return (at.Where(m => m.In.Value.yMax > 1 - room).Select(m => m.Moment).ToList(), at.Where(m => m.In.Value.xMin < room || m.In.Value.xMax > 1 - room).Select(m => m.Moment).ToList());
        }
        /// <summary>The same camera, aimed and moved back until the whole cloud stays in the picture, with a bit of room around it.</summary>
        public View Fit(View from, float shape)
        {
            var view = from.Copy();
            for (int n = 0; n < 120; n++, view.distance *= 1.05f)
            {
                float half = view.lens / 2 * Mathf.Deg2Rad, ground = Mathf.Atan2(-view.from, view.distance);
                // The lowest aim that still shows all of it, so there isn't more sky than needed
                float best = float.NaN;
                for (float aim = ground - half * 0.2f; aim < ground + half * 0.85f; aim += half * 0.05f)
                {
                    view.aim = view.from + Mathf.Tan(aim) * view.distance;
                    var (above, beside) = Cut(view, shape, 0.04f);
                    if (above.Count + beside.Count > 0) continue;
                    best = view.aim;
                    break;
                }
                if (float.IsNaN(best)) continue;
                view.aim = best;
                return view;
            }
            throw new InvalidOperationException("The camera can't get all of it in the picture from this side. Try a wider lens");
        }
    }
}
