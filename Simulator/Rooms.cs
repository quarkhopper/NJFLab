using System.Numerics;

namespace NJFLab.Simulator;

/// <summary>
/// Imported buildings are empty shells, and nothing braces them. This guesses floors and some inner walls, and adds them to the model as parts of their own.
/// So the simulation knows nothing about rooms: they're walls like all others, and with "Left out" as their material they aren't there.
/// All the sizes in here are assumptions, in meters of the real building.
/// </summary>
public static class Rooms
{
    const float Lowest = 2.7f, Highest = 3.8f, Usual = 3, Apart = 3.5f, DoorWide = 1, DoorHigh = 2.1f, Least = 6; // a story, between two cross walls, a door, and the smallest floor (m2)
    const int MostCells = 4_000_000;

    public static void Add(Model model)
    {
        float real = model.RealHeight > 0 ? model.RealHeight : model.Size.Y; // without a door, the file is all there is to go by
        if (model.Bones.Length > 0 || real is < 4 or > 80) return;
        float scale = model.Size.Y / real, cell = MathF.Max(0.1f * scale, MathF.Cbrt(model.Size.X * model.Size.Y * model.Size.Z / MostCells));
        // One row of cells around it to the sides and above, and none below, because many models have no underside
        int wide = (int)(model.Size.X / cell) + 3, high = (int)(model.Size.Y / cell) + 2, deep = (int)(model.Size.Z / cell) + 3;
        var low = new Vector3(-wide * cell / 2, 0, -deep * cell / 2);
        var wall = new bool[wide * high * deep];
        model.Mark(wall, wide, high, deep, cell, p => { var q = p - low; return new(q.X, q.Y, q.Z); }, _ => true);
        int At(int x, int y, int z) => x + wide * (y + high * z);

        var outside = new bool[wall.Length];
        var todo = new Stack<(int X, int Y, int Z)>([(0, high - 1, 0)]);
        while (todo.TryPop(out var c))
        {
            if (c.X < 0 || c.Y < 0 || c.Z < 0 || c.X >= wide || c.Y >= high || c.Z >= deep || outside[At(c.X, c.Y, c.Z)] || wall[At(c.X, c.Y, c.Z)]) continue;
            outside[At(c.X, c.Y, c.Z)] = true;
            foreach (var (x, y, z) in new[] { (1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1) }) todo.Push((c.X + x, c.Y + y, c.Z + z));
        }
        bool In(int x, int y, int z) => x >= 0 && y >= 0 && z >= 0 && x < wide && y < high && z < deep && !outside[At(x, y, z)] && !wall[At(x, y, z)];

        List<Vector3> points = [.. model.Points];
        List<int> corners = [.. model.Corners], of = [.. model.Of];
        int part = model.Parts.Length;
        float[] area = new float[3];
        // Everything in a flat layer that's inside, and the wall right next to it so they hold together, in as few rectangles as it takes
        void Sheet(int kind, int across, int down, Func<int, int, bool> inside, Func<int, int, bool> walled, Func<float, float, Vector3> place)
        {
            var has = new bool[across, down];
            for (int i = 0; i < across; i++)
                for (int j = 0; j < down; j++)
                    has[i, j] = inside(i, j) || walled(i, j) && (inside(i - 1, j) || inside(i + 1, j) || inside(i, j - 1) || inside(i, j + 1));
            for (int j = 0; j < down; j++)
                for (int i = 0; i < across; i++)
                {
                    if (!has[i, j]) continue;
                    int to = i, below = j;
                    while (to + 1 < across && has[to + 1, j]) to++;
                    while (below + 1 < down && Enumerable.Range(i, to - i + 1).All(n => has[n, below + 1])) below++;
                    for (int n = i; n <= to; n++) for (int m = j; m <= below; m++) has[n, m] = false;
                    int first = points.Count;
                    points.AddRange([place(i, j), place(to + 1, j), place(to + 1, below + 1), place(i, below + 1)]);
                    corners.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
                    of.AddRange([part + kind, part + kind]);
                    area[kind] += (to + 1 - i) * (below + 1 - j) * cell * cell;
                }
        }

        float story = Story(model, scale);
        for (float y = story; y < model.Size.Y; y += story)
        {
            int row = (int)(y / cell);
            int many = 0;
            for (int x = 0; x < wide; x++) for (int z = 0; z < deep; z++) if (In(x, row, z)) many++;
            if (many * cell * cell < Least * scale * scale) continue;
            Sheet(0, deep, wide, (z, x) => In(x, row, z), (z, x) => x >= 0 && z >= 0 && x < wide && z < deep && wall[At(x, row, z)], (z, x) => low + new Vector3(x * cell, y, z * cell));
        }
        if (area[0] == 0) return;

        // Shear walls keep a building from folding sideways: one along the middle with doors in it, and a closed one across that. Between the rooms are lighter ones
        int mid = (int)(0.6f * story / cell);
        var found = (from x in Enumerable.Range(0, wide) from z in Enumerable.Range(0, deep) where In(x, mid, z) select (x, z)).ToList();
        if (found.Count == 0) return;
        int x0 = found.Min(f => f.x), x1 = found.Max(f => f.x), z0 = found.Min(f => f.z), z1 = found.Max(f => f.z);
        bool alongX = x1 - x0 > z1 - z0;
        void Upright(int kind, bool isX, int where, Func<float, bool> door)
        {
            bool Inside(int n, int y) => (isX ? In(n, y, where) : In(where, y, n)) && !(y * cell % story < DoorHigh * scale && door(n * cell));
            bool Walled(int n, int y) => n >= 0 && y >= 0 && y < high && n < (isX ? wide : deep) && (isX ? wall[At(n, y, where)] : wall[At(where, y, n)]);
            Sheet(kind, isX ? wide : deep, high, Inside, Walled, (n, y) => low + (isX ? new Vector3(n * cell, y * cell, (where + 0.5f) * cell) : new((where + 0.5f) * cell, y * cell, n * cell)));
        }
        var (a0, a1, b0, b1) = alongX ? (x0, x1, z0, z1) : (z0, z1, x0, x1);
        float wideDoor = DoorWide * scale / 2, length = (a1 - a0 + 1) * cell, width = (b1 - b0 + 1) * cell;
        int rooms = Math.Max(1, (int)MathF.Round(length / (Apart * scale)));
        float room = length / rooms;
        bool Middle(float at, float start, float each) => MathF.Abs((at - start) % each - each / 2) < wideDoor;
        Upright(1, alongX, (b0 + b1) / 2, n => Middle(n, a0 * cell, room));
        for (int n = 1; n < rooms; n++) Upright(n == rooms / 2 ? 1 : 2, !alongX, a0 + (int)(n * room / cell), m => n != rooms / 2 && Middle(m, b0 * cell, width / 2));

        // A wooden house has wood inside too, and the others have concrete with steel in it. The light walls are wood everywhere, and they also stand for all else in there that burns
        bool wood = model.Parts.Where(p => p.Stuff != Stuff.Glass.Name && p.Stuff != Stuff.RoofTiles.Name).MaxBy(p => p.Area)?.Stuff == Stuff.Wood.Name;
        Stuff heavy = wood ? Stuff.Wood : Stuff.Reinforced;
        Vector3 brown = new(0.45f, 0.3f, 0.16f), gray = new(0.43f, 0.42f, 0.4f);
        Model.Part Part(string name, int kind, Stuff stuff) { var c = stuff == Stuff.Wood ? brown : gray; return new(name + " (guess)", c.X, c.Y, c.Z, stuff.Name, area[kind], 1); }
        (model.Points, model.Corners, model.Of) = ([.. points], [.. corners], [.. of]);
        model.Parts = [.. model.Parts, Part("Floors", 0, heavy), Part("Shear walls", 1, heavy), Part("Inner walls", 2, Stuff.Wood)];
    }

    /// <summary>How high a story is: where floors cross the least glass, and otherwise the usual height.</summary>
    static float Story(Model model, float scale)
    {
        var panes = Enumerable.Range(0, model.Of.Length).Where(t => model.Parts[model.Of[t]].Stuff == Stuff.Glass.Name).Select(t =>
        {
            Vector3 a = model.Points[model.Corners[3 * t]], b = model.Points[model.Corners[3 * t + 1]], c = model.Points[model.Corners[3 * t + 2]];
            return (Low: MathF.Min(a.Y, MathF.Min(b.Y, c.Y)), High: MathF.Max(a.Y, MathF.Max(b.Y, c.Y)), Area: Vector3.Cross(b - a, c - a).Length() / 2);
        }).ToList();
        float all = panes.Sum(p => p.Area) + 1e-9f;
        return Enumerable.Range(0, 1 + (int)MathF.Round((Highest - Lowest) / 0.05f)).Select(n => (Lowest + 0.05f * n) * scale).MinBy(s =>
            panes.Where(p => MathF.Floor((p.High + 0.1f * scale) / s) > MathF.Floor((p.Low - 0.1f * scale) / s)).Sum(p => p.Area) / all + 0.05f * MathF.Abs(s / scale - Usual));
    }
}
