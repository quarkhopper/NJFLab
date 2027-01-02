using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace NJFLab.Viewer
{
    /// <summary>Something in the scene. PlacedScene.cs in the simulator says what the numbers mean.</summary>
    [Serializable]
    public sealed class Thing
    {
        public string kind = "box", name = "";
        public float x, y, z, wide = 4, high = 3, deep = 4, turn, fuel = 10;
        public bool IsBomb => kind == "bomb";
        /// <summary>How large the ball of fuel is before it's thrown out (m).</summary>
        public float Radius => 0.3f * Mathf.Pow(Mathf.Max(fuel, 0) / 10, 1 / 3f);
        public Thing Copy() => (Thing)MemberwiseClone();
    }

    /// <summary>Everything that's needed to make a film: what's in the scene, how it's calculated, how it looks and how long it is.</summary>
    [Serializable]
    public sealed class Project
    {
        public List<Thing> things = new();
        public List<Turned> dials = new();
        /// <summary>How many seconds the finished film takes.</summary>
        public float seconds = 3;
        public int speed, size;
        public Look look = new() { breading = 1 };
        public View view = new() { distance = 45, aim = 8, from = 3 };
        /// <summary>The moment that the preview shows, in seconds of the explosion.</summary>
        public float moment = 0.3f;
        /// <summary>The newest explosion and film, in the folder Runs.</summary>
        public string run = "", film = "";

        public static readonly (string Name, int Wide, int High)[] Sizes = { ("Full HD, 1920 x 1080", 1920, 1080), ("4K, 3840 x 2160", 3840, 2160), ("Square, 1080 x 1080", 1080, 1080), ("Phone, 1080 x 1920", 1080, 1920), ("Small, 1280 x 720", 1280, 720) };
        public static readonly (string Name, float Speed)[] Speeds = { ("Real speed", 1), ("Half speed", 0.5f), ("Quarter speed", 0.25f), ("Tenth speed", 0.1f) };
        public const int FilmRate = 30; // frames per second of a finished film

        public static Project New() => new() { things = { new Thing { kind = "bomb", name = "Bomb", y = 4 } } };

        public float Slow => Speeds[Mathf.Clamp(speed, 0, Speeds.Length - 1)].Speed;
        public (string Name, int Wide, int High) Size => Sizes[Mathf.Clamp(size, 0, Sizes.Length - 1)];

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
                float times = Mathf.Pow(Mathf.Max(t.fuel, 0) / 10, 1 / 3f), x = 10 * times * space, z = x, top = t.y + 17 * times;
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
