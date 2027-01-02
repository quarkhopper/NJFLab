using System.Numerics;

namespace NJFLab.Simulator;

/// <summary>
/// The outside of everything that can break, cut in shards that each belong to one piece. Three points for each triangle, as they were at the start.
/// Pieces that split get new shards later, in a file of their own, and those pieces are numbered on from First.
/// In a file: "NJS2", First, how many pieces, and where each of them was (3 floats). Then how many lists, and for each: which model and which part of it (int),
/// how many points, how many of those are the surface of the model (int), and for each point x, y, z (float) and its piece (int, -1 if it never moves).
/// The rest is the inside of the wall, that only shows once a piece has moved.
/// </summary>
public sealed record Shards(int First, float[] Pieces, List<(int Model, int Part, int Surface, List<Vector3> Points, List<int> Piece)> Lists)
{
    /// <summary>Added to the number of a piece, for what only shows once it's far from its place. Cornices and window frames aren't solid in a model, and as long as they sit
    /// on a building that only cracks, what fills them would stick out in places.</summary>
    public const int Late = 1 << 30;

    public void Save(string file)
    {
        using var to = new BinaryWriter(File.Create(file));
        to.Write("NJS2"u8);
        to.Write(First);
        to.Write(Pieces.Length / 3);
        foreach (float x in Pieces) to.Write(x);
        to.Write(Lists.Count);
        foreach (var (model, part, surface, points, piece) in Lists)
        {
            foreach (int n in new[] { model, part, points.Count, surface }) to.Write(n);
            for (int n = 0; n < points.Count; n++) { to.Write(points[n].X); to.Write(points[n].Y); to.Write(points[n].Z); to.Write(piece[n]); }
        }
    }
}

/// <summary>
/// Buildings that can break, and the air that pushes on them. Each cell that a model blocks is a piece of wall (Pieces.cs). The air pushes on both
/// sides of it, and when it's out of the way its cell opens, so the air and the fire flow through the hole.
/// Nothing here knows about rooms, doors or windows. Glass is only a thin material.
/// </summary>
public sealed class Breaking
{
    sealed class Wall { public double Area, X, Y, Z, Nx, Ny, Nz; public int Model, Part; public Stuff Of = null!; public int Piece = -1, Bone = -1; public Dictionary<int, double>? Bones; }

    static readonly Stuff Dressed = Stuff.Pork with { Name = Stuff.Cloth.Name, Heat = Stuff.Cloth.Heat };
    readonly Air air;
    readonly Vec3 zero;
    readonly double cell;
    readonly int[] size, stride;
    readonly SortedDictionary<int, Wall> walls = [];
    readonly List<(Model Model, Func<Vector3, Vec3> Place, Func<int, Stuff> StuffOf, double Grip, double Seams, Seam[] Links)> models = [];
    // How much stronger a panel is inside than where it's fixed to the next one, and how much more energy it takes to crack. Assumptions
    const double Inside = 4, Tougher = 10, Bones = 6, Muscles = 0.1; // Bones is how much stronger a limb is than where it bends, and the last one is how strong a limb is held straight, compared with how hard it is to tear off. An assumption
    Pieces pieces = null!;
    int[] cells = [];               // of each piece
    bool[] open = [];               // it's out of the way, and its cell is open
    bool changed = true;

    // The picture. What each piece has of the surface, and which pieces are new since the last shards
    // Wide is how wide the triangle of the model was that it's from (m)
    sealed record Face(int Model, int Part, Vector3 Normal, float Wide, List<(Vector3 At, bool Cut)> Shape);
    Dictionary<int, List<Face>>? faces;
    bool[] outside = [];
    int whole; // how many pieces there were before anything split
    Vector3 back;
    int told;
    double looked;

    /// <summary>The energy (J) of the air in cells that opened.</summary>
    public double Freed { get; private set; }
    public Pieces Pieces => pieces;
    public int Opened => open.Count(o => o);
    /// <summary>The part of a material that's gone from its place, from 0 to 1, or nothing if there isn't any.</summary>
    public double? Gone(Stuff stuff) => walls.Values.Where(w => w.Of.Name == stuff.Name).Select(w => open[w.Piece] ? 1.0 : 0).DefaultIfEmpty(double.NaN).Average() is var g && double.IsNaN(g) ? null : g;
    public int[] Cells => [.. walls.Keys];

    /// <param name="zero">Where the middle of the scene is, from the corner of the air.</param>
    public Breaking(Air air, Vec3 zero)
    {
        (this.air, this.zero, cell) = (air, zero, air.Cell);
        size = [air.Wide, air.High, air.Deep];
        stride = [1, air.Wide, air.Wide * air.High];
    }

    /// <param name="place">Where a point of the model is, in meters from the corner of the cells.</param>
    /// <param name="grip">How well it's fixed to the ground in %. 100 never lets go, and 1 lets go at 10 kPa. Below 0 it's 1 for characters, and 100 for the rest.</param>
    /// <param name="seams">How strong it is where panels, walls and materials meet, in % of what's normal.</param>
    /// <param name="links">Seams between two parts that have a strength of their own.</param>
    public void Add(Model model, Func<Vector3, Vec3> place, Func<int, Stuff> stuffOf, double grip = -1, double seams = 100, Seam[]? links = null)
    {
        int mine = models.Count;
        if (grip < 0) grip = Enumerable.Range(0, model.Parts.Length).Any(p => stuffOf(p) == Stuff.Pork) ? 1 : 100;
        models.Add((model, place, stuffOf, grip, seams, links ?? []));
        var made = new Dictionary<int, Wall>();
        model.Mark(new bool[size[0] * size[1] * size[2]], size[0], size[1], size[2], cell, place, n => stuffOf(n) != Stuff.LeftOut, (n, triangle, area, normal, at) =>
        {
            int part = model.Of[triangle];
            var of = stuffOf(part);
            if (!made.TryGetValue(n, out var w)) made[n] = w = new() { Model = mine, Part = part, Of = of };
            // Models often have a pane on a wall that goes on behind it. Glass is only there where a wall is open, so the glass counts
            bool glass = of == Stuff.Glass, had = w.Of == Stuff.Glass;
            if (glass && !had || glass == had && of.Strength * of.Thick > w.Of.Strength * w.Of.Thick) (w.Of, w.Part) = (of, part);
            if (model.Bones.Length > 0 && model.BoneOf[triangle] is >= 0 and var bone) { w.Bones ??= []; w.Bones[bone] = w.Bones.GetValueOrDefault(bone) + area; }
            double side = w.Nx * normal.X + w.Ny * normal.Y + w.Nz * normal.Z < 0 ? -area : area;
            (w.Nx, w.Ny, w.Nz) = (w.Nx + side * normal.X, w.Ny + side * normal.Y, w.Nz + side * normal.Z);
            (w.X, w.Y, w.Z, w.Area) = (w.X + area * at.X, w.Y + area * at.Y, w.Z + area * at.Z, w.Area + area);
        });
        foreach (var w in made.Values)
        {
            if (w.Bones == null) continue;
            w.Bone = w.Bones.MaxBy(b => b.Value).Key;
            // There's a body in the clothes, also where whoever made them left it out. They still burn like cloth
            if (w.Of == Stuff.Cloth) w.Of = Dressed;
        }
        // The same for a wall one cell further in
        foreach (var (n, w) in made.Where(m => m.Value.Of == Stuff.Glass).ToList())
        {
            double[] across = [Math.Abs(w.Nx), Math.Abs(w.Ny), Math.Abs(w.Nz)];
            int axis = Array.IndexOf(across, across.Max());
            for (int side = -1; side <= 1; side += 2)
                if (Next(n, axis, side) is >= 0 and var o && made.TryGetValue(o, out var behind) && behind.Of != Stuff.Glass && behind.Of.Thick + w.Of.Thick >= 0.1
                    && Math.Abs(new[] { behind.Nx, behind.Ny, behind.Nz }[axis]) > 0.7 * behind.Area) behind.Of = w.Of;
        }
        foreach (var (n, w) in made) walls.TryAdd(n, w);
    }

    int Next(int n, int axis, int side)
    {
        int at = n / stride[axis] % size[axis] + side;
        return at < 0 || at >= size[axis] ? -1 : n + side * stride[axis];
    }

    /// <summary>After the last model. The cells have to be blocked by then.</summary>
    /// <param name="strength">How strong it is at each place, compared with the average.</param>
    public void Stand(Func<Vec3, double> strength)
    {
        var lowest = walls.GroupBy(w => w.Value.Model).ToDictionary(g => g.Key, g => g.Min(w => w.Key / stride[1] % size[1]));
        cells = [.. walls.Keys];
        pieces = new(air.OwnCard(), cell);
        foreach (var (n, w) in walls)
        {
            Vec3 normal = new(w.Nx, w.Ny, w.Nz);
            double length = Math.Sqrt(Vec3.Dot(normal, normal));
            // A model can have two layers in one cell, or hardly any. The piece fills the cell in both cases
            w.Piece = pieces.Add(Middle(n) - zero, length > 1e-9 ? normal * (1 / length) : new(0, 1, 0), w.Of, Math.Clamp(w.Area, 0.5 * cell * cell, 2 * cell * cell), n / stride[1] % size[1] <= lowest[w.Model]);
        }
        foreach (var (n, w) in walls)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                if (Of(Next(n, axis, 1)) is { } next) Join(w, next);
                // Walls at an angle go from cell to cell over an edge
                for (int other = axis + 1; other < 3; other++)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        int a = Next(n, axis, 1), b = Next(n, other, side);
                        if (a >= 0 && b >= 0 && Of(a) == null && Of(b) == null && Of(Next(a, other, side)) is { } over) Join(w, over);
                    }
            }
        }
        // All of a body hangs together, also where cells of it only touch at a corner
        foreach (var body in walls.Values.GroupBy(w => w.Model).Where(b => models[b.Key].Model.Bones.Length > 0))
            for (int n = 0; n < 1000; n++)
            {
                int[] of = pieces.Clusters();
                var groups = body.GroupBy(w => of[w.Piece]).OrderByDescending(g => g.Count()).ToList();
                if (groups.Count == 1) break;
                var (loose, rest) = (from a in groups[^1] from b in groups.SkipLast(1).SelectMany(g => g) select (a, b)).MinBy(p => { Vec3 way = pieces.Place(p.a.Piece) - pieces.Place(p.b.Piece); return Vec3.Dot(way, way); });
                int had = pieces.Joined;
                Join(loose, rest);
                if (pieces.Joined == had) pieces.Join(loose.Piece, rest.Piece);
            }
        foreach (var w in walls.Values) if (w.Bone >= 0) pieces.Limb(w.Piece, 1000 * w.Model + w.Bone + 1, models[w.Model].Model.Bones[w.Bone].Up is >= 0 and var up ? 1000 * w.Model + up + 1 : 0);
        pieces.Stand();
        for (int m = 0; m < models.Count; m++) if (models[m].Grip < 100) pieces.Loosen(walls.Values.Where(w => w.Model == m).Select(w => w.Piece), models[m].Grip * 1e4);
        open = new bool[pieces.Count];

        Wall? Of(int n) => n >= 0 && walls.TryGetValue(n, out var w) ? w : null;
        void Join(Wall a, Wall b)
        {
            bool one = a.Of == b.Of && a.Of.Panel > 0 && a.Model == b.Model && Math.Abs(Vec3.Dot(pieces.Normal(a.Piece), pieces.Normal(b.Piece))) > 0.7 && Panel(a) == Panel(b);
            // Only where things are fixed to each other, so not inside of a panel or of one wall without panels
            var how = models[a.Model];
            var link = a.Model == b.Model ? how.Links.LastOrDefault(l => l.A == a.Part && l.B == b.Part || l.A == b.Part && l.B == a.Part) : null;
            double here = strength((pieces.Place(a.Piece) + pieces.Place(b.Piece)) * 0.5);
            if (a.Model == b.Model && a.Bone != b.Bone && a.Bone >= 0 && b.Bone >= 0)
            {
                // The muscles hold until something is stronger, and then it hangs on the bone and bends there. Two legs next to each other don't hang together
                var bones = how.Model.Bones;
                int bends = Under(a.Bone, b.Bone) is >= 0 and var x ? x : Under(b.Bone, a.Bone);
                if (bends < 0) return;
                pieces.Hang(a.Piece, b.Piece, how.Place(bones[bends].At) - zero, here, Muscles, a.Model);
                return;

                // The last bone on the way up from one to the other
                int Under(int low, int high) { for (int n = low; n >= 0; n = bones[n].Up) if (bones[n].Up == high) return n; return -1; }
            }
            if (a.Model == b.Model && a.Bone >= 0 && a.Bone == b.Bone) here *= Bones;
            double held = one || a.Of == b.Of && a.Of.Panel == 0 && a.Part == b.Part ? 1 : (link?.Strength ?? how.Seams) / 100;
            pieces.Join(a.Piece, b.Piece, here * (one ? Inside : 1) * held, (one ? Tougher : 1) * held);
        }
    }

    /// <summary>After Stand: from now on the walls get hot, and can burn and give dust.</summary>
    public void Kindle(double burning, double dust)
    {
        pieces.Kindle(burning, dust, air.Fuel!.Heat, air.Fuel.Oxygen);
        air.KeepLight();
    }

    /// <summary>Which panel of a wall, a roof or a floor it's in. They're laid like bricks, along the building itself.</summary>
    (int, int, int) Panel(Wall w)
    {
        var place = models[w.Model].Place;
        Vec3 from = place(default), x = place(Vector3.UnitX) - from, z = place(Vector3.UnitZ) - from, at = pieces.Place(w.Piece) + zero - from, across = pieces.Normal(w.Piece);
        (x, z) = (x * (1 / Math.Sqrt(Vec3.Dot(x, x))), z * (1 / Math.Sqrt(Vec3.Dot(z, z))));
        bool flat = Math.Abs(across.Y) > 0.9, alongX = flat || Math.Abs(Vec3.Dot(across, z)) > Math.Abs(Vec3.Dot(across, x));
        int row = (int)Math.Floor((flat ? Vec3.Dot(at, z) : at.Y) / w.Of.Panel);
        return (flat ? 2 : alongX ? 1 : 0, row, (int)Math.Floor(Vec3.Dot(at, alongX ? x : z) / w.Of.Panel + 0.5 * (row & 1)));
    }

    (int, int, int) CellOf(Vector3 p) => ((int)MathF.Floor(p.X / (float)cell), (int)MathF.Floor(p.Y / (float)cell), (int)MathF.Floor(p.Z / (float)cell));

    Vec3 Middle(int n) => new((n % size[0] + 0.5) * cell, (n / stride[1] % size[1] + 0.5) * cell, (n / stride[2] + 0.5) * cell);

    /// <summary>Goes on to where the air is.</summary>
    public void Advance()
    {
        if (changed)
        {
            var sides = new int[6 * pieces.Count];
            for (int p = cells.Length; p < pieces.Count; p++) sides[6 * p] = -2;
            for (int p = 0; p < cells.Length; p++)
                for (int n = 0; n < 6; n++) sides[6 * p + n] = open[p] ? -2 : Next(cells[p], n / 2, n % 2 * 2 - 1) is not (>= 0 and var o) || air.IsBlocked(o) ? -1 : o;
            pieces.SendSides(sides);
            changed = false;
        }
        air.Push(pieces, zero);
        pieces.Advance(air.Time);
        bool look = air.Time > looked + 0.004;
        if (!look && !pieces.SomeLeft()) return;
        pieces.Fetch();
        OpenCells();
        if (!look) return;
        looked = air.Time;
        foreach (var burst in pieces.Shatter(p => p >= cells.Length || open[p]))
        {
            changed = true;
            if (faces != null) Divide(burst);
        }
    }

    /// <summary>Opens the cells of pieces that are out of the way.</summary>
    void OpenCells()
    {
        List<int>? opens = null;
        for (int p = 0; p < cells.Length; p++)
            if (!open[p] && pieces.Away(p) > 0.4 * cell) { open[p] = true; (opens ??= []).Add(cells[p]); }
        if (opens == null) return;
        Freed += air.Open(opens);
        changed = true;
    }

    /// <summary>Where each piece is and how it turned: x, y and z, and then the x, y, z and w of a quaternion.</summary>
    public float[] Moved()
    {
        pieces.Fetch();
        var all = new float[7 * pieces.Count];
        for (int p = 0; p < pieces.Count; p++)
        {
            if (pieces.Split(p)) continue; // all zeros: it isn't there anymore
            // How it sank under its own weight isn't a part of the film
            Vec3 at = pieces.Place(p) + pieces.Moved(p);
            (all[7 * p], all[7 * p + 1], all[7 * p + 2]) = ((float)at.X, (float)at.Y, (float)at.Z);
            (all[7 * p + 3], all[7 * p + 4], all[7 * p + 5], all[7 * p + 6]) = pieces.Turn(p);
        }
        return all;
    }

    // ---------------------------------------------------------------- the picture

    /// <summary>Triangles of one part: the surface of the model, and what only shows once it broke.</summary>
    sealed class Skin
    {
        public readonly List<Vector3> Surface = [], Inside = [];
        public readonly List<int> SurfaceOf = [], InsideOf = [];
        public static (int, int, int, List<Vector3>, List<int>) Join(int model, int part, List<Skin> all)
            => (model, part, all.Sum(s => s.Surface.Count), [.. all.SelectMany(s => s.Surface), .. all.SelectMany(s => s.Inside)], [.. all.SelectMany(s => s.SurfaceOf), .. all.SelectMany(s => s.InsideOf)]);
    }

    /// <summary>
    /// Cuts the models in shards. Each place on the surface goes along with the piece that's closest, counted from a spot in the cell that's a bit
    /// random. So the shards have straight sides at any angle, and don't look like cells.
    /// </summary>
    public Shards Cut(int seed)
    {
        var random = new Random(seed);
        var spots = new Dictionary<(int, int, int), List<(Vector3 At, int Piece)>>();
        foreach (var (n, w) in walls)
        {
            Vector3 Around() => new(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f);
            Vector3 at = new Vector3((float)(w.X / w.Area), (float)(w.Y / w.Area), (float)(w.Z / w.Area)) + Around() * (float)(0.7 * cell);
            var key = CellOf(at);
            if (!spots.TryGetValue(key, out var list)) spots[key] = list = [];
            list.Add((at, w.Piece));
        }
        outside = Outside();
        whole = pieces.Count;
        faces = Enumerable.Range(0, pieces.Count).ToDictionary(p => p, _ => new List<Face>());
        float one = (float)cell;
        back = new((float)zero.X, (float)zero.Y, (float)zero.Z);

        var lists = new List<(int, int, int, List<Vector3>, List<int>)>();
        for (int m = 0; m < models.Count; m++)
        {
            var (model, place, stuffOf, _, _, _) = models[m];
            int m0 = m;
            Vector3[] at = [.. model.Points.Select(p => { var q = place(p); return new Vector3((float)q.X, (float)q.Y, (float)q.Z); })];
            // Some models have their outside on the inside. Then the room in a part comes out below zero
            var room = new double[model.Parts.Length];
            for (int t = 0; t < model.Of.Length; t++)
                room[model.Of[t]] += Vector3.Dot(at[model.Corners[3 * t]] - at[0], Vector3.Cross(at[model.Corners[3 * t + 1]] - at[0], at[model.Corners[3 * t + 2]] - at[0]));
            var done = new List<(int Piece, Face Face)>[model.Of.Length];
            Parallel.For(0, model.Of.Length, t =>
            {
                done[t] = [];
                if (stuffOf(model.Of[t]) == Stuff.LeftOut) return;
                int over = room[model.Of[t]] < 0 ? 1 : 0;
                Shatter([at[model.Corners[3 * t]], at[model.Corners[3 * t + 1 + over]], at[model.Corners[3 * t + 2 - over]]], m0, model.Of[t], done[t]);
            });
            foreach (var (piece, face) in done.SelectMany(x => x)) if (piece >= 0) faces[piece].Add(face);
            // Only now, because the other faces of a piece say how thick it is
            var skins = new Skin[done.Length];
            var shared = new HashSet<Side>[pieces.Count];
            Parallel.For(0, pieces.Count, p => shared[p] = Shared(faces[p]));
            Parallel.For(0, done.Length, t =>
            {
                skins[t] = new();
                foreach (var (piece, face) in done[t]) Thicken(face, piece, skins[t], piece < 0 ? null : shared[piece]);
            });
            var between = new List<(int Part, Skin Skin)>[pieces.Count];
            Parallel.For(0, pieces.Count, p =>
            {
                between[p] = [];
                if (faces[p].Count > 0 && faces[p][0].Model == m0) Fill(p, f => { var skin = new Skin(); between[p].Add((f.Part, skin)); return skin; });
            });
            for (int part = 0; part < model.Parts.Length; part++)
            {
                List<Skin> mine = [.. skins.Where((_, t) => model.Of[t] == part), .. between.SelectMany(b => b).Where(b => b.Part == part).Select(b => b.Skin)];
                if (mine.Any(s => s.Surface.Count > 0)) lists.Add(Skin.Join(m, part, mine));
            }
        }
        told = pieces.Count;
        return new(0, Places(0), lists);

        List<(Vector3 At, int Piece)> Near(Vector3 low, Vector3 high, int around)
        {
            var found = new List<(Vector3, int)>();
            var (a, b, c) = CellOf(low);
            var (d, e, f) = CellOf(high);
            for (int i = a - around; i <= d + around; i++) for (int j = b - around; j <= e + around; j++) for (int k = c - around; k <= f + around; k++)
                if (spots.TryGetValue((i, j, k), out var list)) found.AddRange(list);
            return found;
        }

        void Shatter(Vector3[] face, int model, int part, List<(int, Face)> found)
        {
            Vector3 normal = Vector3.Cross(face[1] - face[0], face[2] - face[0]);
            if (normal.LengthSquared() < 1e-14f) return;
            float wide = normal.Length() / Math.Max(Vector3.Distance(face[0], face[1]), Math.Max(Vector3.Distance(face[1], face[2]), Vector3.Distance(face[2], face[0])));
            normal = Vector3.Normalize(normal);
            Vector3 low = Vector3.Min(face[0], Vector3.Min(face[1], face[2])), high = Vector3.Max(face[0], Vector3.Max(face[1], face[2]));
            bool any = false;
            foreach (var (spot, p) in Near(low, high, 1))
            {
                if (Math.Abs(Vector3.Dot(spot - face[0], normal)) > 2 * one) continue;
                List<(Vector3 At, bool Cut)> shard = [.. face.Select(f => (f, false))];
                foreach (var (other, q) in Near(spot, spot, 3).OrderBy(o => Vector3.DistanceSquared(o.At, spot)))
                {
                    if (q == p) continue;
                    shard = Trim(shard, (spot + other) / 2, other - spot);
                    if (shard.Count < 3) break;
                }
                if (shard.Count < 3) continue;
                any = true;
                found.Add((p, new(model, part, normal, wide, shard)));
            }
            if (any) return;
            // Small things that stick out go along with what's closest, and what's far from everything stays
            Vector3 middle = (face[0] + face[1] + face[2]) / 3;
            int closest = Near(middle, middle, 4).OrderBy(o => Vector3.DistanceSquared(o.At, middle)).Select(o => o.Piece).FirstOrDefault(-1);
            List<(Vector3, bool)> all = [.. face.Select(f => (f, false))];
            found.Add((closest, new(model, part, normal, wide, all)));
        }
    }

    float[] Places(int from) => [.. Enumerable.Range(from, pieces.Count - from).SelectMany(p => { var q = pieces.Place(p); return new[] { (float)q.X, (float)q.Y, (float)q.Z }; })];

    /// <summary>The shards of pieces that split since the last time, or null.</summary>
    public Shards? New()
    {
        if (faces == null || told == pieces.Count) return null;
        int first = told;
        told = pieces.Count;
        var made = new Dictionary<(int, int), Skin>();
        for (int p = first; p < told; p++)
        {
            if (pieces.Split(p)) continue;
            var shared = Shared(faces[p]);
            foreach (var f in faces[p])
            {
                if (!made.TryGetValue((f.Model, f.Part), out var to)) made[(f.Model, f.Part)] = to = new();
                Thicken(f, p, to, shared);
            }
            Fill(p, f => made[(f.Model, f.Part)]);
        }
        return new(first, Places(first), [.. made.Select(m => Skin.Join(m.Key.Item1, m.Key.Item2, [m.Value]))]);
    }

    /// <summary>Each bit gets the surface that's closest to its spot. Along the grain that counts for less, so splinters get long.</summary>
    void Divide(Pieces.Burst burst)
    {
        Vec3 middle = pieces.Place(burst.Parent) + zero;
        Vector3 along = new((float)burst.Along.X, (float)burst.Along.Y, (float)burst.Along.Z);
        float less = (float)(1 - 1 / (burst.Grain * burst.Grain));
        Vector3[] spots = [.. burst.Spots.Select(o => { var q = middle + o; return new Vector3((float)q.X, (float)q.Y, (float)q.Z); })];
        var mine = faces!.Remove(burst.Parent, out var had) ? had : [];
        for (int n = 0; n < spots.Length; n++)
        {
            var bits = faces[burst.First + n] = [];
            foreach (var f in mine)
            {
                var shape = f.Shape;
                for (int o = 0; o < spots.Length && shape.Count > 2; o++)
                {
                    if (o == n) continue;
                    Vector3 way = spots[o] - spots[n];
                    shape = Trim(shape, (spots[o] + spots[n]) / 2, way - along * (less * Vector3.Dot(way, along)));
                }
                if (shape.Count > 2) bits.Add(f with { Shape = shape });
            }
        }
    }


    // What's left of a shape on this side of a plane. Each corner knows if the side after it was made by a cut
    static List<(Vector3 At, bool Cut)> Trim(List<(Vector3 At, bool Cut)> shape, Vector3 on, Vector3 away)
    {
        var left = new List<(Vector3, bool)>(shape.Count + 1);
        for (int n = 0; n < shape.Count; n++)
        {
            var (a, cut) = shape[n];
            Vector3 b = shape[(n + 1) % shape.Count].At;
            float x = Vector3.Dot(a - on, away), y = Vector3.Dot(b - on, away);
            if (x <= 0) left.Add((a, cut || x == 0 && y > 0));
            if (x < 0 && y > 0 || x > 0 && y < 0) left.Add((a + (b - a) * (x / (x - y)), cut || x < 0));
        }
        return left;
    }

    bool Open(Vector3 p)
    {
        var (i, j, k) = CellOf(p);
        return i < 0 || j < 0 || k < 0 || i >= size[0] || j >= size[1] || k >= size[2] || outside[i + stride[1] * j + stride[2] * k];
    }

    // Two places on a surface, in either order, to half a millimeter
    readonly record struct Side((int, int, int) A, (int, int, int) B)
    {
        public static (int, int, int) Spot(Vector3 p) => ((int)MathF.Round(p.X * 2000), (int)MathF.Round(p.Y * 2000), (int)MathF.Round(p.Z * 2000));
        public static Side Of(Vector3 a, Vector3 b) { var (p, q) = (Spot(a), Spot(b)); return p.CompareTo(q) < 0 ? new(p, q) : new(q, p); }
    }

    /// <summary>The sides where two faces of a piece meet. Nobody can look in there, and for a model with many triangles that's nearly all of them.</summary>
    static HashSet<Side> Shared(List<Face> faces)
    {
        HashSet<Side> once = [], twice = [];
        foreach (var f in faces)
            for (int n = 0; n < f.Shape.Count; n++)
            {
                var side = Side.Of(f.Shape[n].At, f.Shape[(n + 1) % f.Shape.Count].At);
                if (!f.Shape[n].Cut && !once.Add(side)) twice.Add(side);
            }
        return twice;
    }

    /// <summary>How far in a shard goes, if it's a wall, and if its inside is on the other side than the model says.</summary>
    (Vector3 Deep, bool Wall, bool Turned) Depth(Face face, int p)
    {
        var (shape, normal) = (face.Shape, face.Normal);
        float thick = (float)pieces.Thick(p), one = (float)cell;
        Vector3 middle = default;
        foreach (var c in shape) middle += c.At / shape.Count;
        bool front = Open(middle + normal * (1.2f * one)), behind = Open(middle - normal * (1.2f * one));
        // The inside is where there's no open air. For what has air on both sides, like a cornice, and for small things on a wall, the model says which side it is
        // What's narrower than a wall is thick isn't a wall, but something like a windowsill
        bool wall = front != behind && shape.Any(c => c.Cut) && face.Wide > 1.5f * thick, turned = wall && behind;
        if (turned) normal = -normal;
        // What has its own thickness in the model, like a window frame, is filled up to halfway to the next face in there, or it would stick out. Otherwise a wall is as thick as its
        // material, and the rest as thick as fits its size
        float across = Across(normal, faces!.GetValueOrDefault(p) ?? [], middle, 1.5f * one);
        return (normal * -(across > 0 ? across / 2 : wall ? thick : Math.Min(thick, 0.5f * MathF.Sqrt(Area([.. shape.Select(c => c.At)])))), wall, turned);
    }

    const int Compared = 600; // shards of one piece
    /// <summary>
    /// A piece is stiff and solid, but it can have shards that don't touch, like a window frame and the wall behind it. Loose on the ground those would be two
    /// things that move as one, with air in between. So what's between them is filled, from each lump to the one that's closest.
    /// </summary>
    void Fill(int p, Func<Face, Skin> to)
    {
        if (faces!.GetValueOrDefault(p) is not { Count: > 1 } mine || pieces.Thick(p) == 0) return;
        int[] lump = [.. Enumerable.Range(0, mine.Count)];
        int Of(int n) { while (lump[n] != n) n = lump[n] = lump[lump[n]]; return n; }
        var spots = new Dictionary<(int, int, int), int>();
        for (int n = 0; n < mine.Count; n++)
            foreach (var (at, _) in mine[n].Shape)
                if (!spots.TryAdd(Side.Spot(at), n)) lump[Of(n)] = Of(spots[Side.Spot(at)]);
        if (Enumerable.Range(1, mine.Count - 1).All(n => Of(n) == Of(0))) return;

        // A character has thousands of small ones in one piece, and comparing them all would never end. The largest of each lump say enough
        int[] some = [.. Enumerable.Range(0, mine.Count)];
        if (some.Length > Compared)
        {
            float[] areas = [.. mine.Select(f => Area([.. f.Shape.Select(c => c.At)]))];
            some = [.. some.GroupBy(Of).SelectMany(g => g.OrderByDescending(n => areas[n]).Select((n, rank) => (n, First: rank == 0))).OrderByDescending(x => x.First).ThenByDescending(x => areas[x.n]).Take(Compared).Select(x => x.n)];
        }
        var solids = some.ToDictionary(n => n, n => new Solid(mine[n], Depth(mine[n], p).Deep));
        var gaps = new List<(float Far, int A, int B)>();
        foreach (int a in some)
            foreach (int b in some.TakeWhile(b => b != a))
                if (Of(a) != Of(b)) gaps.Add((solids[a].To(solids[b]), a, b));
        foreach (var (far, a, b) in gaps.OrderBy(g => g.Far))
        {
            if (Of(a) == Of(b)) continue;
            lump[Of(a)] = Of(b);
            if (far < 0.005f) continue; // they touch
            var skin = to(mine[a]);
            foreach (var corner in Hull([.. solids[a].Corners, .. solids[b].Corners])) { skin.Inside.Add(corner - back); skin.InsideOf.Add(p < whole ? p | Shards.Late : p); }
        }
    }

    // A shard with its thickness
    sealed class Solid
    {
        public readonly Vector3[] Corners;
        readonly (Vector3 On, Vector3 Out)[] sides;

        public Solid(Face face, Vector3 deep)
        {
            Vector3[] top = [.. face.Shape.Select(c => c.At)];
            Corners = [.. top, .. top.Select(c => c + deep)];
            Vector3 middle = Corners.Aggregate((a, b) => a + b) / Corners.Length, up = Vector3.Normalize(-deep);
            var all = new List<(Vector3, Vector3)> { (top[0], up), (top[0] + deep, -up) };
            for (int n = 0; n < top.Length; n++)
            {
                Vector3 way = Vector3.Cross(top[(n + 1) % top.Length] - top[n], up);
                if (way.LengthSquared() < 1e-12f) continue;
                way = Vector3.Normalize(way);
                all.Add((top[n], Vector3.Dot(way, top[n] - middle) < 0 ? -way : way));
            }
            sides = [.. all];
        }

        float To(Vector3 at) { float most = 0; foreach (var (on, way) in sides) most = Math.Max(most, Vector3.Dot(at - on, way)); return most; }

        /// <summary>About how far it is to another one (m), and 0 if they touch.</summary>
        public float To(Solid other)
        {
            float least = float.MaxValue;
            foreach (var c in other.Corners) least = Math.Min(least, To(c));
            foreach (var c in Corners) least = Math.Min(least, other.To(c));
            return least;
        }
    }

    /// <summary>The tightest shape without dents around some points, three corners for each triangle.</summary>
    static List<Vector3> Hull(Vector3[] points)
    {
        var made = new List<Vector3>();
        for (int a = 0; a < points.Length; a++)
            for (int b = a + 1; b < points.Length; b++)
                for (int c = b + 1; c < points.Length; c++)
                {
                    Vector3 way = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
                    if (way.LengthSquared() < 1e-12f) continue;
                    way = Vector3.Normalize(way);
                    float low = 0, high = 0;
                    foreach (var p in points) { float far = Vector3.Dot(p - points[a], way); (low, high) = (Math.Min(low, far), Math.Max(high, far)); }
                    if (high < 1e-4f) made.AddRange([points[a], points[b], points[c]]);
                    else if (low > -1e-4f) made.AddRange([points[a], points[c], points[b]]);
                }
        return made;
    }

    // The model is only a surface. A broken wall shows how thick it is, to the inside
    void Thicken(Face face, int p, Skin to, HashSet<Side>? shared)
    {
        var shape = face.Shape;
        List<Vector3> shard = [.. shape.Select(c => c.At)];
        int inside = p;
        void Triangle(List<Vector3> points, List<int> piece, Vector3 a, Vector3 b, Vector3 c)
        {
            points.Add(a - back); points.Add(b - back); points.Add(c - back);
            for (int n = 0; n < 3; n++) piece.Add(points == to.Inside ? inside : p);
        }
        // From both sides, because not every model has its outside on the outside
        for (int n = 2; n < shard.Count; n++) { Triangle(to.Surface, to.SurfaceOf, shard[0], shard[n - 1], shard[n]); Triangle(to.Surface, to.SurfaceOf, shard[0], shard[n], shard[n - 1]); }
        if (p < 0 || pieces.Thick(p) == 0) return;
        var (deep, wall, turned) = Depth(face, p);
        if (turned) shard.Reverse();
        if (!wall && p < whole) inside |= Shards.Late;
        for (int n = 2; n < shard.Count; n++) Triangle(to.Inside, to.InsideOf, shard[0] + deep, shard[n] + deep, shard[n - 1] + deep);
        for (int n = 0; n < shard.Count; n++)
        {
            // All around, also where the model itself ends, like next to a window. Or you look right through it
            Vector3 a = shard[n], b = shard[(n + 1) % shard.Count];
            if (shared != null && shared.Contains(Side.Of(a, b))) continue;
            Triangle(to.Inside, to.InsideOf, a, a + deep, b);
            Triangle(to.Inside, to.InsideOf, b, a + deep, b + deep);
        }
    }

    static float Area(List<Vector3> shape)
    {
        Vector3 all = default;
        for (int n = 2; n < shape.Count; n++) all += Vector3.Cross(shape[n - 1] - shape[0], shape[n] - shape[0]) / 2;
        return all.Length();
    }

    /// <summary>How far it is (m), against the normal, to the next face of the same piece, or 0 if there's none.</summary>
    static float Across(Vector3 normal, List<Face> others, Vector3 middle, float most)
    {
        float closest = 0;
        foreach (var o in others)
        {
            float same = Vector3.Dot(normal, o.Normal);
            if (Math.Abs(same) < 0.1f) continue;
            float far = Vector3.Dot(middle - o.Shape[0].At, o.Normal) / same;
            if (far < 0.002f || far > most || closest != 0 && far >= closest) continue;
            // It doesn't have to be right across, because cuts run at any angle. For a steep one it does, or everything would be thin near a corner
            float beside = Math.Abs(same) > 0.5f ? far : 0;
            Vector3 at = middle - normal * far;
            bool inside = true;
            for (int n = 0; n < o.Shape.Count && inside; n++)
            {
                Vector3 a = o.Shape[n].At, along = o.Shape[(n + 1) % o.Shape.Count].At - a;
                if (along.LengthSquared() > 1e-10f) inside = Vector3.Dot(Vector3.Cross(o.Normal, Vector3.Normalize(along)), at - a) >= -beside;
            }
            if (inside) closest = far;
        }
        return closest;
    }

    /// <summary>The cells that air can reach from the outside, when nothing is broken yet.</summary>
    bool[] Outside()
    {
        var seen = new bool[size[0] * size[1] * size[2]];
        var next = new Stack<int>();
        int start = stride[1] * (size[1] - 1);
        if (!walls.ContainsKey(start)) { seen[start] = true; next.Push(start); }
        while (next.Count > 0)
        {
            int n = next.Pop();
            for (int axis = 0; axis < 3; axis++)
                for (int side = -1; side <= 1; side += 2)
                    if (Next(n, axis, side) is >= 0 and var o && !seen[o] && !walls.ContainsKey(o)) { seen[o] = true; next.Push(o); }
        }
        return seen;
    }
}