using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>How strong it is where two parts of a model meet, in % of what's normal. The parts count from 0.</summary>
    [Serializable]
    public sealed class Seam { public int a, b; public float strength = 100; }

    /// <summary>Something in the scene. PlacedScene.cs in the simulator says what the numbers mean.</summary>
    [Serializable]
    public sealed class Thing
    {
        public string kind = "box", name = "";
        public float x, y, z, wide = 4, high = 3, deep = 4, turn, fuel = 10;
        /// <summary>When a bomb goes off, in seconds after the start of the explosion.</summary>
        public float delay;
        /// <summary>For a model: how well it's fixed to the ground in %. Below 0 it goes by what it is: 1 for characters, and 100 for the rest.</summary>
        public float grip = -1;
        /// <summary>For a model: how strong it is where its panels, walls and materials meet, in % of what's normal, and the seams between two parts that have a strength of their own.</summary>
        public float seams = 100;
        public List<Seam> links = new();
        public void SetSeam(int a, int b, float? strength)
        {
            links.RemoveAll(l => l.a == a && l.b == b || l.a == b && l.b == a);
            if (strength is { } to) links.Add(new Seam { a = a, b = b, strength = to });
        }
        /// <summary>For a light: how far away it can be (m) and still light up something white completely, and its color. A tint of 0 is white.</summary>
        public float reach = 10, hue = 30, tint = 0.3f;
        /// <summary>For a model: its file in the folder models of the project, and what each part is made of if that isn't what was guessed.</summary>
        public string model = "";
        public string[] stuffs = Array.Empty<string>();
        /// <summary>The kinds, as they're called in saved files.</summary>
        public const string Bomb = "bomb", Box = "box", Light = "light", Model = "model";
        /// <summary>What can be added without a file, what it's called, and how high it starts (m).</summary>
        public static readonly (string Kind, string Word, float High)[] Kinds = { (Bomb, "Bomb", 4), (Box, "Box", 0), (Light, "Light", 6) };
        public bool IsBomb => kind == Bomb;
        public bool IsLight => kind == Light;
        public bool IsBox => kind == Box;
        public bool IsModel => kind == Model;
        /// <summary>What a part of a model is made of.</summary>
        public string StuffOf(int part, ModelFile of) => part < stuffs.Length && stuffs[part] != "" ? stuffs[part] : of.parts[part].stuff;
        public void SetStuff(int part, string to, ModelFile of) => stuffs = of.parts.Select((_, n) => n == part ? to : StuffOf(n, of)).ToArray();
        /// <summary>Makes all of it larger or smaller, so it keeps its shape.</summary>
        public void Resize(float to) { float times = to / high; (wide, high, deep) = (wide * times, to, deep * times); }
        public Vector3 Place { get => new(x, y, z); set => (x, y, z) = (value.x, value.y, value.z); }
        /// <summary>How bright it is, the way Unity counts.</summary>
        public Vector3 Shines { get { var c = Color.HSVToRGB(Mathf.Repeat(hue / 360, 1), Mathf.Clamp01(tint), 1).linear; return new Vector3(c.r, c.g, c.b) * (reach * reach); } }
        /// <summary>How large the ball of fuel is before it's thrown out (m).</summary>
        public float Radius => 0.3f * Mathf.Pow(Mathf.Max(fuel, 0) / 10, 1 / 3f);
        public Thing Copy() { var made = (Thing)MemberwiseClone(); made.stuffs = (string[])stuffs.Clone(); made.links = links.Select(l => new Seam { a = l.a, b = l.b, strength = l.strength }).ToList(); return made; }
    }

    /// <summary>Everything that's needed to make a film: what's in the scene, how it's calculated, how it looks and how long it is.</summary>
    [Serializable]
    public sealed class Project
    {
        public List<Thing> things = new();
        public List<Turned> dials = new();
        /// <summary>Which of the Levels decides the size of the cells. 0 is your own choice, and exactFor is the bomb (kg) that it goes by.</summary>
        public int exact;
        public float exactFor;
        /// <summary>How many cells fit across the fire of the largest bomb. So a level means the same for 10 kg and for a ton.</summary>
        public static readonly (string Name, int Across, double Bits)[] Levels = { ("Your own settings", 0, 0), ("Sketch: seconds, to place things", 30, 2e5), ("Draft: looks and breaks right", 60, 1e6), ("Proof: fine folds, minutes", 120, 1e6), ("Final: for the film, slow", 180, 4e6) };
        public static readonly string[] OfLevel = { "airCell", "fuelBits", "stepSafety", "slowSound" };
        /// <summary>How many seconds the finished film takes.</summary>
        public float seconds = 3;
        public int speed, size;
        public Look look = new() { breading = 1 };
        /// <summary>The photo behind the explosion, in the folder pictures of the project, and how large a film of its shape is.</summary>
        public string photo = "";
        public int photoWide, photoHigh;
        /// <summary>The camera of the film.</summary>
        public View view = new() { distance = 45, aim = 8, from = 3 };
        /// <summary>From where you look around in the scene. Without a distance it wasn't chosen yet.</summary>
        public View free = new() { distance = 0 };
        public string notes = "", made = "";
        /// <summary>The moment that the preview shows, in seconds of the explosion.</summary>
        public float moment = 0.3f;
        /// <summary>What Run does after simulating. Again is only for the next time, and filmOf is what the newest film was made from.</summary>
        public bool renders = true, exports, again;
        /// <summary>Which layers go in to the film. Those of the look are only for what you see in the window.</summary>
        public bool bakesFire = true, bakesDust = true, bakesFog = true, bakesSolids = true, bakesDetail = true;
        public string filmOf = "";
        /// <summary>The newest explosion and film, in the folder Runs.</summary>
        public string run = "", film = "";

        public static readonly (string Name, int Wide, int High)[] Sizes = { ("Full HD, 1920 x 1080", 1920, 1080), ("4K, 3840 x 2160", 3840, 2160), ("Square, 1080 x 1080", 1080, 1080), ("Phone, 1080 x 1920", 1080, 1920), ("Small, 1280 x 720", 1280, 720), ("The shape of the photo", 0, 0) };
        public static readonly (string Name, float Speed)[] Speeds = { ("Real speed", 1), ("Half speed", 0.5f), ("Quarter speed", 0.25f), ("Tenth speed", 0.1f) };
        public const int FilmRate = 30; // frames per second of a finished film

        public static Project New() => new() { made = DateTime.Now.ToString("yyyy-MM-dd"), exact = 2, things = { new Thing { kind = Thing.Bomb, name = "Bomb", y = 4 } } };

        public float Slow => Speeds[Mathf.Clamp(speed, 0, Speeds.Length - 1)].Speed;
        public (string Name, int Wide, int High) Size
        {
            get
            {
                var chosen = Sizes[Mathf.Clamp(size, 0, Sizes.Length - 1)];
                return chosen.Wide > 0 ? chosen : photo != "" && photoWide > 0 ? (chosen.Name, photoWide, photoHigh) : Sizes[0];
            }
        }

        /// <summary>The dials that the simulator gets. Slow motion needs more frames of less time.</summary>
        public IEnumerable<Turned> Dials() => dials.Where(d => d.name is not ("duration" or "framesPerSecond"))
            .Append(new Turned { scene = Scene, name = "duration", value = Math.Round(seconds * Slow, 4) })
            .Append(new Turned { scene = Scene, name = "framesPerSecond", value = Math.Round(FilmRate / (double)Slow) });
        public const string Scene = "placed";

        /// <summary>The air that gets calculated, the same as Size in PlacedScene.cs.</summary>
        public Bounds Air(float cell, float space)
        {
            Vector3 low = Vector3.zero, high = Vector3.zero;
            foreach (var t in things)
            {
                if (t.IsLight) continue;
                float times = Mathf.Pow(Mathf.Max(t.fuel, 0) / 10, 1 / 3f), x = 10 * times * space, z = x, top = t.y + 17 * times * Mathf.Max(space, 1);
                if (!t.IsBomb)
                {
                    float cos = Mathf.Abs(Mathf.Cos(t.turn * Mathf.Deg2Rad)), sin = Mathf.Abs(Mathf.Sin(t.turn * Mathf.Deg2Rad));
                    (x, z, top) = ((cos * t.wide + sin * t.deep) / 2 + 4 * cell, (sin * t.wide + cos * t.deep) / 2 + 4 * cell, t.y + t.high + 4 * cell);
                }
                low = Vector3.Min(low, new Vector3(t.x - x, 0, t.z - z));
                high = Vector3.Max(high, new Vector3(t.x + x, top, t.z + z));
            }
            return new Bounds((low + high) / 2, high - low);
        }
    }
}
