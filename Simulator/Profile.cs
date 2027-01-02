using System.Numerics;

namespace NJFLab.Simulator;

/// <summary>
/// Guesses what an imported model is made of, and how large it is in reality. It looks at each loose piece: the name and color of its material, how
/// steep it is, where it is and how flat. Pieces with the same name that get another guess become parts of their own. It's only a suggestion, and
/// whoever imports it can change it.
/// </summary>
public static class Profile
{
    const float Door = 2.3f; // m, with its frame

    static readonly (Stuff Stuff, string[] Words)[] Named =
    [
        (Stuff.Glass, ["glass", "window", "pane"]), (Stuff.Brick, ["brick"]), (Stuff.RoofTiles, ["roof", "shingle", "tile"]), (Stuff.Wood, ["wood", "door", "plank", "timber"]), (Stuff.Concrete, ["concrete", "cement"]),
        (Stuff.Metal, ["metal", "steel", "iron", "copper", "alumin"]), (Stuff.Stone, ["stone", "marble"]), (Stuff.Plaster, ["plaster", "stucco"]),
    ];

    // What a character can wear or grow. The rest of it is pork
    static readonly (Stuff Stuff, string[] Words)[] Worn =
    [
        (Stuff.Cloth, ["shoe", "boot"]), (Stuff.Hair, ["hair", "fur", "mane", "bangs", "beard", "lash"]), (Stuff.Metal, ["metal", "buckle", "chain", "helmet"]),
        (Stuff.Cloth, ["cloth", "leather", "outfit", "shirt", "top", "hood", "jacket", "coat", "dress", "skirt", "pant", "short", "sock", "stocking", "glove", "sleeve", "belt", "strap", "choker", "collar", "underwear", "hat", "bra"]),
    ];

    /// <summary>The first material with a word that's in the name.</summary>
    static Stuff? In(string name, (Stuff Stuff, string[] Words)[] list) => list.FirstOrDefault(s => s.Words.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase))).Stuff;
    static readonly string[] Body = ["body", "skin", "face", "head", "hair", "fur", "ear", "tail", "eye", "hand", "feet", "paw", "teeth", "tongue"];

    /// <summary>Somebody, and not something: it has bones, or at least two parts are named after those of a body.</summary>
    static bool Alive(IReadOnlyList<(string Name, Vector3 Color)> slots, bool bones)
        => bones || Body.Count(b => slots.Any(s => s.Name.Split([' ', '_', '-', '.', '(', ')']).Any(w => w.Equals(b, StringComparison.OrdinalIgnoreCase) || w.Equals(b + "s", StringComparison.OrdinalIgnoreCase)))) >= 2;

    // Hues as red, green and blue, for an equally light gray. How strong they are is an assumption
    static readonly (string Word, Vector3 Hue)[] Hues =
    [
        ("red", new(2.2f, 0.7f, 0.6f)), ("orange", new(2.1f, 0.75f, 0.25f)), ("brown", new(1.7f, 0.85f, 0.45f)), ("yellow", new(1.3f, 1, 0.3f)), ("beige", new(1.2f, 0.97f, 0.7f)), ("cream", new(1.1f, 1, 0.8f)),
        ("green", new(0.65f, 1.15f, 0.55f)), ("teal", new(0.5f, 1.12f, 1.1f)), ("blue", new(0.65f, 1, 1.7f)), ("purple", new(1.3f, 0.75f, 1.9f)), ("violet", new(1.2f, 0.75f, 2)), ("pink", new(1.6f, 0.75f, 1.1f)),
    ];
    static bool Gray(Vector3 c) => MathF.Max(c.X, MathF.Max(c.Y, c.Z)) - MathF.Min(c.X, MathF.Min(c.Y, c.Z)) < 0.01f;

    /// <summary>Some files only have a gray, and the name of the material still says which color it was. It stays as light as it is.</summary>
    static Vector3 Tinted(string name, Vector3 color)
    {
        if (!Gray(color)) return color;
        string[] words = [.. System.Text.RegularExpressions.Regex.Matches(name, "[A-Z]?[a-z]+|[A-Z]+(?![a-z])").Select(m => m.Value.ToLowerInvariant())];
        foreach (var (word, hue) in Hues)
            if (words.Contains(word)) return Vector3.Min(color * (words.Any(w => w is "gray" or "grey" or "white" or "pale") ? (hue + Vector3.One) / 2 : hue), Vector3.One);
        return color;
    }

    sealed class Piece
    {
        public int Slot;
        public float Area, Steep, Sloped;
        public Vector3 Low = new(float.MaxValue), High = new(float.MinValue);
        public Stuff Stuff = Stuff.Brick;
        public bool Boarded;
        public Vector3 Size => High - Low;
    }

    /// <param name="bones">If it has a skeleton, like a character.</param>
    public static void Fill(Model model, IReadOnlyList<(string Name, Vector3 Color)> slots, bool bones = false)
    {
        bool alive = Alive(slots, bones);
        // Points at the same place are one point, or every face would be a loose piece
        float grain = model.Size.Length() * 1e-5f;
        var same = new Dictionary<(int, int, int), int>();
        int[] weld = [.. model.Points.Select(p => { var k = ((int)MathF.Round(p.X / grain), (int)MathF.Round(p.Y / grain), (int)MathF.Round(p.Z / grain)); return same.TryGetValue(k, out int n) ? n : same[k] = same.Count; })];
        var root = new Dictionary<(int Slot, int Point), (int, int)>();
        (int, int) Root((int, int) of) { while (root.TryGetValue(of, out var up) && up != of) of = root[of] = root.GetValueOrDefault(up, up); return of; }
        for (int t = 0; t < model.Of.Length; t++)
            for (int n = 1; n < 3; n++) root[Root((model.Of[t], weld[model.Corners[3 * t]]))] = Root((model.Of[t], weld[model.Corners[3 * t + n]]));

        var pieces = new Dictionary<(int, int), Piece>();
        var mine = new Piece[model.Of.Length];
        for (int t = 0; t < mine.Length; t++)
        {
            var key = Root((model.Of[t], weld[model.Corners[3 * t]]));
            if (!pieces.TryGetValue(key, out var piece)) pieces[key] = piece = new() { Slot = model.Of[t] };
            mine[t] = piece;
            Vector3 a = model.Points[model.Corners[3 * t]], b = model.Points[model.Corners[3 * t + 1]], c = model.Points[model.Corners[3 * t + 2]], across = Vector3.Cross(b - a, c - a);
            float area = across.Length() / 2, up = area > 0 ? MathF.Abs(across.Y) / 2 / area : 0;
            piece.Area += area;
            if (up < 0.3f) piece.Steep += area; else if (up < 0.97f) piece.Sloped += area;
            foreach (var p in new[] { a, b, c }) (piece.Low, piece.High) = (Vector3.Min(piece.Low, p), Vector3.Max(piece.High, p));
        }
        foreach (var piece in pieces.Values) piece.Stuff = alive ? In(slots[piece.Slot].Name, Worn) ?? Stuff.Pork : Guess(piece, slots[piece.Slot], model.Size);
        if (!alive) Boards([.. pieces.Values], model.Size);

        var groups = pieces.Values.GroupBy(p => (p.Slot, p.Stuff)).OrderByDescending(g => g.Sum(p => p.Area)).ToList();
        // The color of a face is often only in its texture. Then it's most like the rest of the skin
        var skin = alive ? groups.Where(g => g.Key.Stuff == Stuff.Pork && !Gray(slots[g.Key.Slot].Color)).Select(g => (Vector3?)slots[g.Key.Slot].Color).FirstOrDefault() : null;
        Vector3 ColorOf((int Slot, Stuff Stuff) of) => of.Stuff == Stuff.Pork && skin is { } has && Gray(slots[of.Slot].Color) ? has : Tinted(slots[of.Slot].Name, slots[of.Slot].Color);
        model.Parts = [.. groups.Select(g => (g, Color: ColorOf(g.Key))).Select(x => new Model.Part(slots[x.g.Key.Slot].Name, x.Color.X, x.Color.Y, x.Color.Z, x.g.Key.Stuff.Name, x.g.Sum(p => p.Area), x.g.Count()))];
        var number = groups.Select((g, n) => (g.Key, n)).ToDictionary(p => p.Key, p => p.n);
        for (int t = 0; t < mine.Length; t++) model.Of[t] = number[(mine[t].Slot, mine[t].Stuff)];
        model.RealHeight = alive ? 0 : RealHeight(pieces.Values, model.Size);
    }

    static Stuff Guess(Piece p, (string Name, Vector3 Color) slot, Vector3 all)
    {
        if (In(slot.Name, Named) is { } named) return named;
        var (r, g, b) = (slot.Color.X, slot.Color.Y, slot.Color.Z);
        float light = 0.21f * r + 0.72f * g + 0.07f * b, most = MathF.Max(r, MathF.Max(g, b)), least = MathF.Min(r, MathF.Min(g, b));
        bool gray = most - least < 0.25f * most + 0.01f, steep = p.Steep > 0.6f * p.Area, sloped = p.Sloped > 0.4f * p.Area;
        float flat = MathF.Min(p.Size.X, p.Size.Z), wide = MathF.Max(p.Size.X, p.Size.Z);
        // Windows are the dark panes: upright, flat, and much smaller than the building
        if (gray && light < 0.1f && steep && flat < 0.1f * p.Size.Y && p.Size.Y < 0.4f * all.Y && wide < 0.4f * MathF.Max(all.X, all.Z)) return Stuff.Glass;
        if (sloped && p.High.Y > 0.5f * all.Y) return Stuff.RoofTiles;
        if (!gray && r > 1.2f * g && g > 1.2f * b && light < 0.2f) return Stuff.Wood; // brown
        if (!gray && r > 1.8f * g) return Stuff.Brick; // red
        return light <= 0.3f && gray ? Stuff.Stone : Stuff.Plaster;
    }

    /// <summary>
    /// Long, low strips of wall on top of each other, all about as high, are boards. So that wall is wood, and what's right behind them too.
    /// </summary>
    static void Boards(List<Piece> pieces, Vector3 all)
    {
        static float Long(Piece p) => MathF.Max(p.Size.X, p.Size.Z);
        foreach (var strips in pieces.Where(p => p.Stuff != Stuff.Glass && p.Steep > 0.5f * p.Area && p.Size.Y > 0.01f * all.Y && p.Size.Y < 0.1f * all.Y && Long(p) > 4 * p.Size.Y).GroupBy(p => p.Slot))
        {
            float high = strips.Select(p => p.Size.Y).Order().ElementAt(strips.Count() / 2);
            var boards = strips.Where(p => MathF.Abs(p.Size.Y - high) < 0.2f * high).ToList();
            if (boards.Select(p => (int)MathF.Round(p.Low.Y / high)).Distinct().Count() < 6) continue;
            Vector3 low = boards.Aggregate(new Vector3(float.MaxValue), (a, p) => Vector3.Min(a, p.Low)), top = boards.Aggregate(new Vector3(float.MinValue), (a, p) => Vector3.Max(a, p.High)), size = top - low;
            foreach (var p in pieces)
            {
                Vector3 shared = Vector3.Min(p.High, top) - Vector3.Max(p.Low, low);
                bool behind = p.Steep > 0.5f * p.Area && shared.X > 0.6f * size.X && shared.Y > 0.5f * size.Y && shared.Z > 0.6f * size.Z;
                if (p.Stuff != Stuff.Glass && p.Stuff != Stuff.RoofTiles && (p.Slot == strips.Key || behind)) (p.Stuff, p.Boarded) = (Stuff.Wood, true);
            }
        }
    }

    /// <summary>
    /// Doors are about the same everywhere. They're what stands on the ground, is made of wood, and is higher than it's wide. Flat pieces that touch
    /// are one door, because they often come in panels.
    /// </summary>
    static float RealHeight(IEnumerable<Piece> pieces, Vector3 all)
    {
        float near = 0.01f * all.Y;
        var doors = new List<(Vector3 Low, Vector3 High)>();
        foreach (var p in pieces.Where(p => p.Stuff == Stuff.Wood && !p.Boarded && p.Steep > 0.5f * p.Area && p.High.Y < 0.5f * all.Y))
        {
            var (low, high) = (p.Low, p.High);
            for (int n = doors.Count - 1; n >= 0; n--)
            {
                var d = doors[n];
                if (d.Low.X > high.X + near || d.High.X < low.X - near || d.Low.Y > high.Y + near || d.High.Y < low.Y - near || d.Low.Z > high.Z + near || d.High.Z < low.Z - near) continue;
                Vector3 both = Vector3.Max(high, d.High) - Vector3.Min(low, d.Low);
                if (MathF.Min(both.X, both.Z) > 0.35f * both.Y) continue; // a porch next to it isn't a part of the door
                (low, high) = (Vector3.Min(low, d.Low), Vector3.Max(high, d.High));
                doors.RemoveAt(n);
            }
            doors.Add((low, high));
        }
        var found = doors.Select(d => d.High - d.Low).Zip(doors, (size, d) => (Size: size, d.Low.Y)).Where(d => d.Y < 0.12f * all.Y && d.Size.Y > 0.06f * all.Y && d.Size.Y > 1.1f * MathF.Max(d.Size.X, d.Size.Z)).Select(d => d.Size.Y).Order().ToList();
        return found.Count == 0 ? 0 : MathF.Round(all.Y * Door / found[found.Count / 2] * 2) / 2;
    }
}
