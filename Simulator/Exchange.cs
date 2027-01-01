namespace NJFLab.Simulator;

/// <summary>
/// Where solids are in the way of the air. Between the middles of two cells next to each other,
/// <c>Share</c> says which part of the way is blocked, and <c>Low</c> and <c>High</c> how fast the wall
/// moves there, as seen from the cell on the low and on the high side. The air fills in how hard it
/// pressed on both. All lists have one for each cell, for the way to the next cell in x, y or z.
/// </summary>
public sealed class Walls(int cells, bool stiff = false)
{
    /// <summary>They never move and never break. Then only whole cells are in the way.</summary>
    public bool Fixed => stiff;
    internal readonly bool[] Covered = new bool[cells];
    internal readonly double[][] Share = Lists(stiff ? 0 : cells), Low = Lists(stiff ? 0 : cells), High = Lists(stiff ? 0 : cells), PushLow = Lists(stiff ? 0 : cells), PushHigh = Lists(stiff ? 0 : cells);
    static double[][] Lists(int cells) => [new double[cells], new double[cells], new double[cells]];
}

/// <summary>
/// Lets a solid and the air push each other. Lines go through the solid in x, y and z, several for each cell
/// of air. Where a line between the middles of two cells hits the solid, the air there gets the exact answer
/// for air next to something that moves that fast, and the solid gets that same pressure at the same place.
/// So what one loses the other gets. It doesn't matter if the solid is thinner than a cell, and through
/// a gap that some of the lines miss, that part of the air flows.
/// </summary>
public sealed class Exchange
{
    readonly record struct Cut(int Line, double From, double To, int Tet);
    readonly record struct Hit(int Tet, int Axis, int Cell, bool Low, double Area, Vec3 Place);

    readonly Air air;
    readonly MovingSolid solid;
    readonly Walls walls;
    readonly bool[] always;     // cells that are blocked for good
    readonly int every;
    readonly double stepSafety;
    readonly int[] size, fine;  // cells, and lines per cell, in x, y and z
    readonly int[] stride;      // how much the number of a cell goes up in x, y and z
    readonly double[] covering; // which part of each cell's middle is in the solid
    readonly List<int> touched = [];
    readonly int[] seen;        // in which round a cell was last looked at
    int round;
    Hit[] hits = [];

    /// <summary>Energy in J that the air gave to the solid.</summary>
    public double Given => air.Given;
    /// <summary>All push on the solid along x so far, in N s.</summary>
    public double Push { get; private set; }

    /// <param name="block">Cells that are something stiff that never moves.</param>
    public Exchange(Air air, MovingSolid solid, Dials dials, Func<Vec3, bool>? block = null)
    {
        (this.air, this.solid) = (air, solid);
        every = Math.Max(1, (int)dials["couplingEvery"]);
        stepSafety = dials.StepSafety;
        size = [air.Wide, air.High, air.Deep];
        stride = [1, air.Wide, air.Wide * air.High];
        // Two lines or more for each tetrahedron, or the load would come down on a few of them
        int lines = Math.Max(2, (int)Math.Ceiling(2 * air.Cell / dials.SolidSize - 1e-9));
        fine = [lines, lines, Math.Max(1, (int)Math.Ceiling(lines * air.Depth / air.Cell - 1e-9))];
        int cells = air.Wide * air.High * air.Deep;
        covering = new double[cells];
        always = new bool[cells];
        seen = new int[cells];
        air.Walls = walls = new(cells);
        if (block != null)
            for (int i = 0; i < cells; i++)
                always[i] = block(air.Middle(i % air.Wide, i / air.Wide % air.High, i / air.Wide / air.High));
        Look(first: true);
    }

    /// <summary>Air and solid go on together, by a number of steps of the solid.</summary>
    public void Advance()
    {
        double time = every * solid.Step, until = air.Time + time;
        while (air.Time < until) air.Advance(stepSafety, until);

        solid.ClearLoad();
        var forces = new double[hits.Length];
        var before = new double[hits.Length];
        for (int h = 0; h < hits.Length; h++)
        {
            var hit = hits[h];
            double push = (hit.Low ? walls.PushLow : walls.PushHigh)[hit.Axis][hit.Cell] / time * hit.Area * (hit.Low ? 1 : -1);
            if (push == 0) continue; // inside the solid there's no air that pushes
            if (hit.Axis == 0) Push += push * time;
            forces[h] = push;
            before[h] = Along(hit, solid.MovedIn(hit.Tet, hit.Place));
            solid.AddLoad(hit.Tet, hit.Place, new(hit.Axis == 0 ? push : 0, hit.Axis == 1 ? push : 0, hit.Axis == 2 ? push : 0));
        }
        for (int n = 0; n < every; n++) solid.Advance();

        // The air went by how fast the solid was at the start. What the solid really took is known now, and the
        // difference is settled with the same cells
        for (int h = 0; h < hits.Length; h++)
        {
            if (forces[h] == 0) continue;
            var hit = hits[h];
            var speeds = (hit.Low ? walls.Low : walls.High)[hit.Axis];
            double went = Along(hit, solid.MovedIn(hit.Tet, hit.Place)) - before[h];
            air.Settle(hit.Low ? hit.Cell : hit.Cell + stride[hit.Axis], forces[h] * (went - speeds[hit.Cell] * time));
        }
        Look(first: false);
    }

    static double Along(Hit hit, Vec3 v) => hit.Axis == 0 ? v.X : hit.Axis == 1 ? v.Y : v.Z;

    /// <summary>Which part of a rectangle, looking along x, is open from front to back.</summary>
    public double Open(double low, double high)
    {
        double open = 0, all = 0;
        for (int z = 0; z < size[2]; z++)
            for (int y = 0; y < size[1]; y++)
            {
                Vec3 middle = air.Middle(0, y, z);
                if (middle.Y < low || middle.Y > high || size[2] > 1 && (middle.Z < low || middle.Z > high)) continue;
                double most = 0;
                for (int x = 0; x < size[0]; x++)
                {
                    int i = x + size[0] * (y + size[1] * z);
                    most = Math.Max(most, walls.Covered[i] ? 1 : walls.Share[0][i]);
                }
                open += 1 - most;
                all++;
            }
        return open / all;
    }

    void Look(bool first)
    {
        foreach (int i in touched)
        {
            covering[i] = 0;
            for (int axis = 0; axis < 3; axis++) walls.Share[axis][i] = walls.Low[axis][i] = walls.High[axis][i] = walls.PushLow[axis][i] = walls.PushHigh[axis][i] = 0;
        }
        var before = touched.ToArray();
        touched.Clear();
        var found = new List<Hit>();
        int axes = size.Count(s => s > 1);
        for (int axis = 0; axis < 3; axis++)
            if (size[axis] > 1) LookAlong(axis, axes, found);
        hits = [.. found];

        // Cells count as solid when more than half of the lines have their middle in it
        round++;
        var change = new List<KeyValuePair<int, bool>>();
        void Check(int i)
        {
            if (seen[i] == round) return;
            seen[i] = round;
            bool now = always[i] || covering[i] > 0.5;
            if (now != walls.Covered[i]) change.Add(new(i, now));
        }
        foreach (int i in before) Check(i);
        foreach (int i in touched) Check(i);
        if (first) for (int i = 0; i < always.Length; i++) if (always[i]) Check(i);
        change.Sort((a, b) => a.Key.CompareTo(b.Key));
        air.Cover(change, first);
    }

    void LookAlong(int axis, int axes, List<Hit> found)
    {
        int second = (axis + 1) % 3, third = (axis + 2) % 3;
        double cell = air.Cell, gap2 = Width(second) / fine[second], gap3 = Width(third) / fine[third];
        double Width(int a) => a == 2 ? air.Depth : cell;
        int lines2 = size[second] * fine[second], lines3 = size[third] * fine[third], perRow = fine[second] * fine[third];
        // Each thread makes its own list, and those are used in a fixed order
        const int Chunk = 512;
        var parts = new List<Cut>[(solid.Tetrahedra + Chunk - 1) / Chunk];
        Parallel.For(0, parts.Length, c =>
        {
            var list = parts[c] = [];
            for (int t = c * Chunk; t < Math.Min(solid.Tetrahedra, (c + 1) * Chunk); t++)
            {
                var tet = solid.Shape(t);
                if (!tet.Whole) continue;
                var (low2, high2) = tet.Range(second);
                var (low3, high3) = tet.Range(third);
                for (int n3 = First(low3, gap3); n3 < lines3 && (n3 + 0.5) * gap3 <= high3; n3++)
                    for (int n2 = First(low2, gap2); n2 < lines2 && (n2 + 0.5) * gap2 <= high2; n2++)
                    {
                        if (!tet.Along(axis, (n2 + 0.5) * gap2, (n3 + 0.5) * gap3, out double from, out double to)) continue;
                        // All lines of one row of cells get numbers next to each other
                        int row = n2 / fine[second] + size[second] * (n3 / fine[third]);
                        list.Add(new(row * perRow + n2 % fine[second] + fine[second] * (n3 % fine[third]), from, to, t));
                    }
            }
        });
        static int First(double low, double gap) => Math.Max(0, (int)Math.Ceiling(low / gap - 0.5));

        int rows = size[second] * size[third];
        var start = new int[rows + 1];
        foreach (var part in parts) foreach (var cut in part) start[cut.Line / perRow + 1]++;
        for (int r = 0; r < rows; r++) start[r + 1] += start[r];
        var cuts = new Cut[start[rows]];
        var place = start[..^1];
        foreach (var part in parts) foreach (var cut in part) cuts[place[cut.Line / perRow]++] = cut;

        var made = new (List<Hit> Hits, List<int> Cells)?[rows];
        Parallel.For(0, rows, row =>
        {
            if (start[row] == start[row + 1]) return;
            var hitsHere = new List<Hit>();
            int length = size[axis], origin = row % size[second] * stride[second] + row / size[second] * stride[third];
            var low = new (double At, int Tet)[length];
            var high = new (double At, int Tet)[length];
            bool[] inside = new bool[length], used = new bool[length];
            var here = cuts.AsSpan(start[row]..start[row + 1]);
            here.Sort((a, b) => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Tet.CompareTo(b.Tet));
            for (int first = 0, end; first < here.Length; first = end)
            {
                end = first;
                while (end < here.Length && here[end].Line == here[first].Line) end++;
                var line = here[first..end];
                Array.Fill(low, (double.MaxValue, -1));
                Array.Fill(high, (double.MinValue, -1));
                Array.Clear(inside);
                foreach (var cut in line)
                    for (int c = Math.Max(0, (int)Math.Floor(cut.From / cell - 0.5)); c < length && (c + 0.5) * cell <= cut.To; c++)
                    {
                        double middle = (c + 0.5) * cell, next = middle + cell;
                        if (cut.From <= middle) inside[c] = true;
                        if (cut.To < middle || cut.From > next) continue;
                        double enters = Math.Max(cut.From, middle), leaves = Math.Min(cut.To, next);
                        if (enters < low[c].At) low[c] = (enters, cut.Tet);
                        if (leaves > high[c].At) high[c] = (leaves, cut.Tet);
                    }
                int number = line[0].Line % perRow;
                double at2 = (row % size[second] * fine[second] + number % fine[second] + 0.5) * gap2, at3 = (row / size[second] * fine[third] + number / fine[second] + 0.5) * gap3;
                for (int c = 0; c < length; c++)
                {
                    int i = origin + c * stride[axis];
                    if (inside[c]) { covering[i] += 1.0 / perRow / axes; used[c] = true; }
                    if (low[c].Tet < 0 || c == length - 1) continue;
                    used[c] = true;
                    walls.Share[axis][i] += 1.0 / perRow;
                    hitsHere.Add(new(low[c].Tet, axis, i, true, gap2 * gap3, Place(low[c].At, at2, at3)));
                    hitsHere.Add(new(high[c].Tet, axis, i, false, gap2 * gap3, Place(high[c].At, at2, at3)));
                }
            }
            for (int h = 0; h < hitsHere.Count; h++)
            {
                // From here on it's the place in the tetrahedron, as shares of the corners
                var hit = hitsHere[h];
                hitsHere[h] = hit = hit with { Place = solid.Shape(hit.Tet).Shares(hit.Place) };
                Vec3 speed = solid.SpeedIn(hit.Tet, hit.Place);
                (hit.Low ? walls.Low : walls.High)[axis][hit.Cell] += (axis == 0 ? speed.X : axis == 1 ? speed.Y : speed.Z) / perRow / walls.Share[axis][hit.Cell];
            }
            made[row] = (hitsHere, [.. Enumerable.Range(0, length).Where(c => used[c]).Select(c => origin + c * stride[axis])]);
        });
        foreach (var m in made)
        {
            if (m is not { } row) continue;
            found.AddRange(row.Hits);
            touched.AddRange(row.Cells);
        }

        Vec3 Place(double a, double b, double c) => axis == 0 ? new(a, b, c) : axis == 1 ? new(c, a, b) : new(b, c, a);
    }
}

/// <summary>A tetrahedron as it lies now. The edges count as straight, because they hardly bend.</summary>
public readonly struct TetShape
{
    readonly Vec3 a, b, c, d, g1, g2, g3;
    public bool Whole { get; }

    public TetShape(Vec3 a, Vec3 b, Vec3 c, Vec3 d)
    {
        (this.a, this.b, this.c, this.d) = (a, b, c, d);
        Vec3 e1 = b - a, e2 = c - a, e3 = d - a;
        double six = Vec3.Dot(e1, Vec3.Cross(e2, e3));
        Whole = six > 0;
        if (!Whole) return;
        (g1, g2, g3) = (Vec3.Cross(e2, e3) * (1 / six), Vec3.Cross(e3, e1) * (1 / six), Vec3.Cross(e1, e2) * (1 / six));
    }

    static double Part(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

    public (double Low, double High) Range(int axis)
    {
        double p = Part(a, axis), q = Part(b, axis), r = Part(c, axis), s = Part(d, axis);
        return (Math.Min(Math.Min(p, q), Math.Min(r, s)), Math.Max(Math.Max(p, q), Math.Max(r, s)));
    }

    /// <summary>The shares of corners 1, 2 and 3 at a place. Corner 0 has what's left.</summary>
    public Vec3 Shares(Vec3 place) => new(Vec3.Dot(place - a, g1), Vec3.Dot(place - a, g2), Vec3.Dot(place - a, g3));

    /// <summary>Where a line along an axis goes in and out, if it does.</summary>
    public bool Along(int axis, double at2, double at3, out double from, out double to)
    {
        Vec3 start = axis == 0 ? new(0, at2, at3) : axis == 1 ? new(at3, 0, at2) : new(at2, at3, 0);
        Vec3 shares = Shares(start), rise = new(Part(g1, axis), Part(g2, axis), Part(g3, axis));
        from = double.MinValue;
        to = double.MaxValue;
        return Cut(shares.X, rise.X, ref from, ref to) && Cut(shares.Y, rise.Y, ref from, ref to) && Cut(shares.Z, rise.Z, ref from, ref to)
            && Cut(1 - shares.X - shares.Y - shares.Z, -rise.X - rise.Y - rise.Z, ref from, ref to);

        static bool Cut(double share, double rise, ref double from, ref double to)
        {
            if (rise == 0) return share >= 0;
            double zero = -share / rise;
            if (rise > 0) from = Math.Max(from, zero); else to = Math.Min(to, zero);
            return from < to;
        }
    }
}
