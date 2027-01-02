using System;
using System.Collections.Generic;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>
    /// What the Simulation tab shows of a frame: colors for how hard the pieces of a building are pulled, orange arrows for how hard the air pushes
    /// on them, and blue ones for the wind. Nothing here is made up or smoothed, and there's no light to wait for.
    /// </summary>
    public sealed class Forces
    {
        public static readonly Color Calm = new(0.62f, 0.64f, 0.67f), Strained = new(0.95f, 0.8f, 0.25f), Cracks = new(0.95f, 0.2f, 0.12f), Loose = new(0.36f, 0.45f, 0.58f), Push = new(1, 0.55f, 0.15f), Wind = new(0.35f, 0.75f, 1);
        const float LeastPush = 100, LeastWind = 3; // N and m/s. Weaker ones would only cover the rest
        const int Most = 20000;                     // arrows of each kind

        readonly List<Vector3> points = new();
        readonly List<Color> colors = new();
        readonly Mesh mesh = new() { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        readonly GameObject shown;

        public Forces(Transform under, Material material)
        {
            shown = new GameObject("Forces", typeof(MeshFilter), typeof(MeshRenderer));
            shown.transform.SetParent(under, false);
            mesh.MarkDynamic();
            shown.GetComponent<MeshFilter>().sharedMesh = mesh;
            shown.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        /// <summary>The color of each piece. Older frames don't have the forces, and then all of it is gray.</summary>
        public static Color[] Paint(FrameFile frame)
        {
            var all = new Color[frame.Moved.Length / 7];
            for (int p = 0; p < all.Length; p++)
            {
                float load = frame.Forces != null && 4 * p + 3 < frame.Forces.Length ? frame.Forces[4 * p + 3] : 0;
                all[p] = (load < 0 ? Loose : load < 0.5f ? Color.Lerp(Calm, Strained, 2 * load) : Color.Lerp(Strained, Cracks, 2 * load - 1)).linear;
            }
            return all;
        }

        public void Show(FrameFile frame)
        {
            points.Clear();
            colors.Clear();
            if (frame.Forces != null && frame.Moved != null)
            {
                int count = Mathf.Min(frame.Forces.Length / 4, frame.Moved.Length / 7), many = 0;
                for (int p = 0; p < count; p++) if (Of(p).sqrMagnitude > LeastPush * LeastPush) many++;
                for (int p = 0, n = 0, every = many / Most + 1; p < count; p++)
                {
                    Vector3 push = Of(p);
                    if (push.sqrMagnitude <= LeastPush * LeastPush || n++ % every != 0) continue;
                    // It ends on the piece, or the wall would hide it. 1 m is 4 kN, and 2 m is 16 kN. Any other way, the weak ones don't show or the strong ones fill the screen
                    Vector3 way = push.normalized * Mathf.Min(Mathf.Sqrt(push.magnitude / 4000), 4);
                    Arrow(new Vector3(frame.Moved[7 * p], frame.Moved[7 * p + 1], frame.Moved[7 * p + 2]) - way, way, Push);
                }
                Vector3 Of(int p) => new(frame.Forces[4 * p], frame.Forces[4 * p + 1], frame.Forces[4 * p + 2]);
            }
            if (frame.Flow != null)
            {
                // One for every 1.5 m or so, and fewer in a large scene
                float wide = Mathf.Max(1.5f, Mathf.Pow((float)frame.Wide * frame.High * frame.Deep / Most, 1 / 3f) * frame.Cell);
                int step = Mathf.Max(1, Mathf.RoundToInt(wide / frame.Cell));
                for (int z = step / 2; z < frame.Deep; z += step)
                    for (int y = step / 2; y < frame.High; y += step)
                        for (int x = step / 2; x < frame.Wide; x += step)
                        {
                            int i = 8 * (x + frame.Wide * (y + frame.High * z));
                            float Half(int k) => Mathf.HalfToFloat(BitConverter.ToUInt16(frame.Flow, i + 2 * k));
                            var wind = new Vector3(Half(0), Half(1), Half(2));
                            if (wind.sqrMagnitude > LeastWind * LeastWind) Arrow(frame.Low + new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * frame.Cell, wind.normalized * (step * frame.Cell * Mathf.Min(0.25f * Mathf.Log(wind.magnitude / 1.5f, 2), 1.5f)), Wind);
                        }
            }
            mesh.Clear();
            mesh.SetVertices(points);
            mesh.SetColors(colors);
            var order = new int[points.Count];
            for (int n = 0; n < order.Length; n++) order[n] = n;
            mesh.SetIndices(order, MeshTopology.Lines, 0);
            shown.SetActive(true);
        }
        public void Hide() => shown.SetActive(false);

        void Arrow(Vector3 from, Vector3 way, Color color)
        {
            Vector3 to = from + way, side = Vector3.Cross(way, Mathf.Abs(way.y) < 0.9f * way.magnitude ? Vector3.up : Vector3.right).normalized * (0.15f * way.magnitude), back = to - 0.3f * way;
            foreach (var at in new[] { from, to, to, back + side, to, back - side }) { points.Add(at); colors.Add(color.linear); }
        }
    }
}
