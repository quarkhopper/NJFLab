using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace NJFLab.Viewer
{
    /// <summary>
    /// Draws the scene as lines, from the same camera as the picture. So it's both the view where things are placed, and what can be
    /// laid over an explosion.
    /// </summary>
    public sealed class Schematic : VisualElement
    {
        [Flags] public enum Parts { None = 0, Grid = 1, Things = 2, Air = 4 }

        public Parts show;
        public View view = new();
        public IReadOnlyList<Thing> things = Array.Empty<Thing>();
        public Thing selected;
        /// <summary>The camera of the film, and the two things you hold it by. Null while you look through it.</summary>
        public View film;
        public Thing[] holds = Array.Empty<Thing>();
        /// <summary>How wide the film is, compared to how high. Above 0 it shows what's in the picture.</summary>
        public float shape;
        public Bounds air;
        /// <summary>The model of a thing, if it has one.</summary>
        public Func<Thing, ModelFile> model = _ => null;
        /// <summary>There's a picture behind the lines, so the ground stays in the background.</summary>
        public bool faint;
        /// <summary>That picture is a photo, so the ground has to be clear enough to lay it on the one in the photo.</summary>
        public bool horizon;

        static readonly Color Line = new(0.25f, 0.27f, 0.31f), Axis = new(0.42f, 0.45f, 0.5f), Box = new(0.62f, 0.7f, 0.8f), Bomb = new(1, 0.45f, 0.2f), Chosen = new(1, 0.72f, 0.25f), Edge = new(0.3f, 0.55f, 0.75f, 0.7f), Film = new(0.45f, 0.85f, 0.6f);

        Vector3 eye, right, up, ahead;
        float scale;
        Vector2 middle;

        public Schematic()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        void Look()
        {
            eye = view.Eye;
            ahead = (view.Target - eye).normalized;
            right = Vector3.Cross(Vector3.up, ahead).normalized;
            up = Vector3.Cross(ahead, right);
            (scale, middle) = (contentRect.height / 2 / Mathf.Tan(view.lens / 2 * Mathf.Deg2Rad), contentRect.size / 2);
        }

        float Far(Vector3 at) => Vector3.Dot(at - eye, ahead);
        Vector2 On(Vector3 at)
        {
            Vector3 to = at - eye;
            float far = Mathf.Max(Vector3.Dot(to, ahead), 1e-3f);
            return middle + new Vector2(Vector3.Dot(to, right), -Vector3.Dot(to, up)) * (scale / far);
        }

        /// <summary>The line from the camera through a place in the picture.</summary>
        public Ray Through(Vector2 at)
        {
            Look();
            Vector2 off = (at - middle) / scale;
            return new Ray(eye, (ahead + right * off.x - up * off.y).normalized);
        }
        /// <summary>How many meters a pixel is at this place.</summary>
        public float MetersAt(Vector3 at) { Look(); return Mathf.Max(Far(at), 0.1f) / scale; }

        /// <summary>What's at a place in the picture, the closest first. Bombs are small, so close by is enough for them.</summary>
        public Thing At(Vector2 at)
        {
            var ray = Through(at);
            Thing best = null;
            float closest = float.MaxValue;
            foreach (var t in System.Linq.Enumerable.Concat(things, film != null ? holds : Array.Empty<Thing>()))
            {
                float far;
                if (!t.IsBox && !t.IsModel)
                {
                    Vector3 place = t.Place;
                    far = Far(place);
                    if (far < 0.05f || (On(place) - at).magnitude > Mathf.Max(12, t.IsBomb ? t.Radius * scale / far : 0)) continue;
                    far *= 0.5f; // it's drawn on top of everything, so it's picked first too
                }
                else
                {
                    var back = Quaternion.Euler(0, t.turn, 0);
                    var box = new Bounds(new Vector3(0, t.high / 2, 0), new Vector3(t.wide, t.high, t.deep));
                    if (!box.IntersectRay(new Ray(back * (ray.origin - new Vector3(t.x, t.y, t.z)), back * ray.direction), out far)) continue;
                }
                if (far < closest) (closest, best) = (far, t);
            }
            return best;
        }

        static Vector3[] Corners(Thing t)
        {
            var turn = Quaternion.Euler(0, -t.turn, 0);
            return Array.ConvertAll(Cube, c => new Vector3(t.x, t.y, t.z) + turn * new Vector3(c.x * t.wide, (c.y + 0.5f) * t.high, c.z * t.deep));
        }
        static readonly Vector3[] Cube = Array.ConvertAll(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, n => new Vector3((n & 1) - 0.5f, (n >> 1 & 1) - 0.5f, (n >> 2) - 0.5f));
        static readonly int[] Edges = { 0, 1, 2, 3, 4, 5, 6, 7, 0, 2, 1, 3, 4, 6, 5, 7, 0, 4, 1, 5, 2, 6, 3, 7 };
        static readonly int[] Sides = { 0, 1, 3, 2, 4, 5, 7, 6, 0, 1, 5, 4, 2, 3, 7, 6, 0, 2, 6, 4, 1, 3, 7, 5 };

        void Draw(MeshGenerationContext to)
        {
            if (show == Parts.None || contentRect.width < 2 || contentRect.height < 2) return;
            Look();
            var pen = to.painter2D;

            void Stroke(Color color, float width, Action lines) { (pen.strokeColor, pen.lineWidth) = (color, width); pen.BeginPath(); lines(); pen.Stroke(); }
            void Between(Vector3 a, Vector3 b)
            {
                const float Near = 0.1f;
                float fa = Far(a), fb = Far(b);
                if (fa < Near && fb < Near) return;
                if (fa < Near) a = Vector3.Lerp(b, a, (fb - Near) / (fb - fa));
                if (fb < Near) b = Vector3.Lerp(a, b, (fa - Near) / (fa - fb));
                pen.MoveTo(On(a));
                pen.LineTo(On(b));
            }
            void Frame(Vector3[] c) { for (int n = 0; n < Edges.Length; n += 2) Between(c[Edges[n]], c[Edges[n + 1]]); }

            if ((show & Parts.Grid) != 0)
            {
                float rough = view.distance / 10, ten = Mathf.Pow(10, Mathf.Floor(Mathf.Log10(rough))), step = ten * (rough / ten < 2 ? 1 : rough / ten < 5 ? 2 : 5);
                const int Many = 20;
                float x0 = Mathf.Round(view.x / step) * step, z0 = Mathf.Round(view.z / step) * step, half = Many * step;
                if (horizon && Mathf.Abs(ahead.y) < 0.95f)
                {
                    float level = middle.y + ahead.y / Mathf.Sqrt(1 - ahead.y * ahead.y) * scale;
                    Stroke(Film, 1.5f, () => { pen.MoveTo(new Vector2(0, level)); pen.LineTo(new Vector2(contentRect.width, level)); });
                    to.DrawText("Horizon", new Vector2(10, level - 16), 11, Film);
                }
                Stroke(horizon ? new Color(1, 1, 1, 0.3f) : faint ? new Color(1, 1, 1, 0.07f) : Line, 1, () =>
                {
                    for (int n = -Many; n <= Many; n++)
                    {
                        Between(new Vector3(x0 + n * step, 0, z0 - half), new Vector3(x0 + n * step, 0, z0 + half));
                        Between(new Vector3(x0 - half, 0, z0 + n * step), new Vector3(x0 + half, 0, z0 + n * step));
                    }
                });
                Stroke(faint ? new Color(1, 1, 1, 0.16f) : Axis, 1.5f, () => { Between(new Vector3(x0 - half, 0, 0), new Vector3(x0 + half, 0, 0)); Between(new Vector3(0, 0, z0 - half), new Vector3(0, 0, z0 + half)); });
                to.DrawText($"A square is {step:0.##} m", new Vector2(10, contentRect.height - 20), 11, Axis);
            }
            if ((show & Parts.Air) != 0)
                Stroke(Edge, 1, () => Frame(Array.ConvertAll(Cube, c => air.center + Vector3.Scale(c, air.size))));
            if ((show & Parts.Things) == 0) return;

            foreach (var t in things)
            {
                if (!t.IsBox && !t.IsModel) continue;
                var c = Corners(t);
                var color = t == selected ? Chosen : Box;
                if (model(t) is { } shape3D)
                {
                    // Its own edges, and only the box around it when it's selected
                    var turn = Quaternion.Euler(0, -t.turn, 0);
                    Vector3 grows = new(t.wide / Mathf.Max(shape3D.size.x, 1e-4f), t.high / Mathf.Max(shape3D.size.y, 1e-4f), t.deep / Mathf.Max(shape3D.size.z, 1e-4f));
                    var ends = shape3D.Edges;
                    Stroke(new Color(color.r, color.g, color.b, faint ? 0.35f : 0.8f), 1, () => { for (int n = 0; n < ends.Length; n += 2) Between(t.Place + turn * Vector3.Scale(ends[n], grows), t.Place + turn * Vector3.Scale(ends[n + 1], grows)); });
                    if (t == selected) Stroke(new Color(color.r, color.g, color.b, 0.5f), 1, () => Frame(c));
                    Name(t, new Vector3(t.x, t.y + t.high, t.z), 0, color);
                    continue;
                }
                if (Array.TrueForAll(c, p => Far(p) > 0.1f))
                {
                    pen.fillColor = new Color(color.r, color.g, color.b, 0.07f);
                    for (int n = 0; n < Sides.Length; n += 4)
                    {
                        pen.BeginPath();
                        pen.MoveTo(On(c[Sides[n]]));
                        for (int m = 1; m < 4; m++) pen.LineTo(On(c[Sides[n + m]]));
                        pen.ClosePath();
                        pen.Fill();
                    }
                }
                Stroke(color, t == selected ? 2 : 1, () => Frame(c));
                Name(t, new Vector3(t.x, t.y + t.high, t.z), 0, color);
            }
            foreach (var t in things)
            {
                Vector3 at = new(t.x, t.y, t.z);
                if (!t.IsBomb || Far(at) < 0.1f) continue;
                var color = t == selected ? Chosen : Bomb;
                float pixels = scale / Far(at), radius = Mathf.Max(6, t.Radius * pixels);
                Stroke(new Color(color.r, color.g, color.b, 0.5f), 1, () => Between(at, new Vector3(t.x, 0, t.z))); // how high it hangs
                pen.fillColor = color;
                pen.BeginPath();
                pen.Arc(On(at), radius, 0, 360);
                pen.Fill();
                // About how wide the fire gets in the open: 5.8 m times the third root of the kilos
                Stroke(new Color(color.r, color.g, color.b, 0.35f), 1, () => pen.Arc(On(at), 2.9f * Mathf.Pow(Mathf.Max(t.fuel, 0), 1 / 3f) * pixels, 0, 360));
                Name(t, at, radius, color);
            }

            foreach (var t in things)
            {
                if (!t.IsLight || Far(t.Place) < 0.1f) continue;
                var of = Color.HSVToRGB(Mathf.Repeat(t.hue / 360, 1), Mathf.Clamp01(t.tint), 1);
                var color = t == selected ? Chosen : of;
                Vector2 on = On(t.Place);
                Stroke(new Color(color.r, color.g, color.b, 0.5f), 1, () => Between(t.Place, new Vector3(t.x, 0, t.z)));
                Stroke(color, 1.5f, () => { for (int n = 0; n < 8; n++) { var way = new Vector2(Mathf.Cos(n * Mathf.PI / 4), Mathf.Sin(n * Mathf.PI / 4)); pen.MoveTo(on + way * 8); pen.LineTo(on + way * 13); } });
                pen.fillColor = of;
                pen.BeginPath();
                pen.Arc(on, 5, 0, 360);
                pen.Fill();
                Name(t, t.Place, 8, color);
            }
            if (film != null)
            {
                // The camera, a bit of what it sees, and the line to what it looks at
                Vector3 from = film.Eye, way = film.Target - from, side = Vector3.Cross(Vector3.up, way).normalized, above = Vector3.Cross(way, side).normalized;
                bool held = Array.IndexOf(holds, selected) >= 0;
                var color = held ? Chosen : Film;
                float deep = Mathf.Min(way.magnitude, 0.12f * Mathf.Max(Far(from), 1)), high = deep * Mathf.Tan(film.lens / 2 * Mathf.Deg2Rad), wide = high * Mathf.Max(shape, 0.3f);
                Vector3 mid = from + way.normalized * deep;
                var ends = new[] { mid - side * wide - above * high, mid + side * wide - above * high, mid + side * wide + above * high, mid - side * wide + above * high };
                Stroke(color, held ? 2 : 1.5f, () => { for (int n = 0; n < 4; n++) { Between(from, ends[n]); Between(ends[n], ends[(n + 1) % 4]); } });
                Stroke(new Color(color.r, color.g, color.b, 0.45f), 1, () => { Between(from, film.Target); Between(from, new Vector3(from.x, 0, from.z)); });
                if (Far(from) > 0.1f)
                {
                    pen.fillColor = color;
                    pen.BeginPath();
                    pen.Arc(On(from), 5, 0, 360);
                    pen.Fill();
                    to.DrawText("Camera", On(from) + new Vector2(8, -18), 11, color);
                }
                if (Far(film.Target) > 0.1f) Stroke(color, 1.5f, () => { var on = On(film.Target); pen.Arc(on, 6, 0, 360); pen.MoveTo(on + Vector2.left * 10); pen.LineTo(on + Vector2.right * 10); pen.MoveTo(on + Vector2.up * 10); pen.LineTo(on + Vector2.down * 10); });
            }
            else if (shape > 0)
            {
                // What's outside of these lines isn't in the film
                float half = contentRect.height / 2 * shape;
                Stroke(new Color(Film.r, Film.g, Film.b, 0.6f), 1, () => { foreach (float x in new[] { middle.x - half, middle.x + half }) { pen.MoveTo(new Vector2(x, 0)); pen.LineTo(new Vector2(x, contentRect.height)); } });
            }

            void Name(Thing t, Vector3 at, float above, Color color)
            {
                if (Far(at) > 0.1f) to.DrawText(t.name, On(at) + new Vector2(6, -above - 18), 11, color);
            }
        }
    }
}
