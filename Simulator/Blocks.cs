namespace NJFLab.Simulator;

/// <summary>Any of these is enough to give a block small cells, and below half of it the block goes back.</summary>
/// <param name="Block">Large cells along each side of a block.</param>
/// <param name="Room">Large cells of room around what was found, so it stays in the small cells until the next look.</param>
/// <param name="HeatEdge">Part that the temperature changes from one large cell to the next.</param>
/// <param name="SootEdge">The same for soot.</param>
/// <param name="Turns">In 1/s. Air that's sheared this fast rolls up well within the life of a fire.</param>
/// <param name="Ahead">In s, how far it looks ahead when the shear grows.</param>
/// <param name="Tight">Large cells between two walls. Where there are this many or less, air that has to go through needs the small ones.</param>
public sealed record BlockRules(int Block = 2, int Room = 1, double HeatEdge = 0.25, double SootEdge = 0.6, double Turns = 40, double Ahead = 0.05, int Tight = 4);

/// <summary>
/// Decides where the air needs small cells, and keeps both sizes together. The air is divided in blocks, and each block
/// is worked out in large cells or in cells of half that size. It looks at what the flow does: where heat or soot
/// changes a lot from one cell to the next there's an edge, and that's where the swirls are made. Where air gets sheared
/// fast it's turning in to swirls, and when that's still growing it counts as what it will be in a moment. So small cells
/// are there before the swirls are. Uniform air, in the fire and outside of it, gets large cells. The laws are the
/// same for both.
///
/// The surroundings count too. A large cell that's only partly a wall always has small cells, and so does a place
/// that's tight for the air, because there's a wall close by on two sides. It doesn't matter what that is.
///
/// Large cells where the small ones are on have the average of those. Small cells next to a block that's on get their
/// values from the large ones, with the slope in them. What flows from one size to the other is what the small cells
/// say, for both, so nothing gets lost.
/// </summary>
public sealed partial class Air
{
    const double LeastSootEdge = 2e-5; // kg/m3. Less than that can't be seen

    /// <summary>What makes a block get small cells.</summary>
    public BlockRules Rules { get; init; } = new();
    double[] lastShear = [], rising = [];
    byte[] reason = [];
    double lastLook;
    Air? fine, coarse;
    bool[] off = [], rowOn = [], blockOn = [];
    bool[] always = [];
    double[][] inWay = []; // which part of the light a large cell stops in x, y and z, because some small cells in it are a wall
    int[] border = [], under = [];  // large cells next to small ones that are on, and large cells that are under those

    /// <summary>How many times larger the cells are where nothing happens. 1 gives all of them the same size, and otherwise it's 2.</summary>
    public int Coarser { get; init; } = 1;
    /// <summary>All cells that are worked out.</summary>
    public int CellsNow => count + 7 * under.Length;

    /// <summary>A row of small cells where none is on.</summary>
    bool Idle(int row) => rowOn.Length > 0 && !rowOn[row];

    IEnumerable<Air> Grids() => fine == null ? [this] : [this, fine];

    /// <summary>Temperature (K) and soot (kg/m3), counted in the smallest cells there are.</summary>
    public (double Temperature, double Soot) FineFireAt(int x, int y, int z)
    {
        if (fine == null) return FireAt(x, y, z);
        return fine.off[fine.Index(x, y, z)] ? FireAt(x / 2, y / 2, z / 2) : fine.FireAt(x, y, z);
    }
    /// <summary>The wind and the speed of the small eddies (m/s), counted in the smallest cells there are.</summary>
    (Vec3 Wind, double Eddies) FineFlowAt(int x, int y, int z)
    {
        if (fine != null) { int f = fine.Index(x, y, z); return fine.off[f] ? FlowAt(Index(x / 2, y / 2, z / 2)) : fine.FlowAt(f); }
        return FlowAt(Index(x, y, z));
    }
    (Vec3, double) FlowAt(int i) => (new Vec3(now[1][i], now[2][i], now[3][i]) * (1 / now[0][i]), Math.Sqrt(2 * Math.Max(0, now[7][i]) / now[0][i]));

    public double FineCell => fine == null ? Cell : Cell / 2;
    public (int Wide, int High, int Deep) FineSize => fine == null ? (Wide, High, Deep) : (fine.Wide, fine.High, fine.Deep);

    /// <summary>Spreads mass (kg) and energy (J) over a ball, in the smallest cells there are. Otherwise the large cells leave their shape in everything that comes out of it.</summary>
    public void AddBall(Vec3 at, double radius, double mass, double energy)
    {
        if (Coarser > 1) ChooseBlocks((at, radius));
        var into = fine ?? this;
        foreach (var (x, y, z, part) in Bomb.Parts(into, at, radius)) into.Add(x, y, z, mass * part, energy * part);
        Average(false);
        startsAt = (at, radius);
    }

    (Vec3 At, double Radius)? startsAt;

    void MakeFine()
    {
        if (Coarser != 2) throw new ArgumentException("Cells away from the fire can only be 2 times larger");
        if (Walls is { Fixed: false } || round || Fuel == null || size.Any(n => n < 2)) throw new InvalidOperationException("Two sizes of cells only work with fuel, in a whole scene without walls that move yet");
        if (fine != null) return;
        Edge[] lows = [.. low.Select((e, axis) => mirror[axis] ? Edge.Mirror : e)];
        fine = new Air(2 * Wide, 2 * High, 2 * Deep, Cell / 2, lows, high, fuel: Fuel) { coarse = this, slow = slow, SootBurns = SootBurns };
        fine.off = new bool[fine.count];
        Array.Fill(fine.off, true);
        fine.rowOn = new bool[fine.High * fine.Deep];
        off = new bool[count];
    }

    /// <summary>Looks for where walls are so close together that large cells can't follow the air, in a part of the large cells and around it.</summary>
    void LookAround(int[] from, int[] to)
    {
        var fine = this.fine!;
        if (always.Length == 0) (always, inWay) = (new bool[count], [new double[count], new double[count], new double[count]]);
        int[] lows = [.. from.Select(n => Math.Max(0, n - Rules.Tight))], highs = [.. to.Select((n, axis) => Math.Min(size[axis] - 1, n + Rules.Tight))];
        int[] stride = [1, fine.Wide, fine.Wide * fine.High];
        Parallel.For(lows[2], highs[2] + 1, z =>
        {
            for (int y = lows[1]; y <= highs[1]; y++)
                for (int x = lows[0]; x <= highs[0]; x++)
                {
                    int i = Index(x, y, z), walls = 0;
                    bool tight = false;
                    for (int n = 0; n < 8; n++)
                        if (fine.Covered(Small(i, n))) walls++;
                        else tight = tight || Tight(Small(i, n));
                    always[i] = tight || walls is > 0 and < 8;
                    for (int axis = 0; axis < 3; axis++)
                    {
                        int stopped = 0;
                        if (walls is > 0 and < 8)
                            for (int n = 0; n < 8; n++)
                                if ((n >> axis & 1) == 0 && (fine.Covered(Small(i, n)) || fine.Covered(Small(i, n | 1 << axis)))) stopped++;
                        inWay[axis][i] = stopped / 4.0;
                    }
                }
        });

        // A wall on both sides, and not much room between them
        bool Tight(int f)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                int room = 2 * Rules.Tight, down = Free(f, axis, -1, room);
                if (down <= room && down + Free(f, axis, 1, room) - 1 <= room) return true;
            }
            return false;
        }

        // How many cells are free in this direction, with this one, or too many
        int Free(int f, int axis, int side, int room)
        {
            int at = f / stride[axis] % fine.size[axis];
            for (int n = 1; n <= room; n++)
            {
                // The ground is a wall too, but a mirror isn't
                if (at + side * n < 0) return low[axis] == Edge.Wall && !mirror[axis] ? n : int.MaxValue / 2;
                if (at + side * n >= fine.size[axis]) return high[axis] == Edge.Wall ? n : int.MaxValue / 2;
                if (fine.Covered(f + side * n * stride[axis])) return n;
            }
            return int.MaxValue / 2;
        }
    }
    void ChooseBlocks((Vec3 At, double Radius)? start = null)
    {
        MakeFine();
        var fine = this.fine!;
        Average(false); // since the last time, drops and light changed the small cells
        int[] blocks = [.. size.Select(n => (n + Rules.Block - 1) / Rules.Block)];
        int all = blocks[0] * blocks[1] * blocks[2];
        if (blockOn.Length == 0) blockOn = new bool[all];

        if (lastShear.Length == 0) (lastShear, rising, reason) = (new double[count], new double[count], new byte[count]);
        double since = Time - lastLook;
        lastLook = Time;
        Parallel.For(0, Deep * High, row =>
        {
            for (int x = 0, i = row * Wide; x < Wide; x++, i++)
            {
                double fast = Near(i) ? Shear(x, row % High, row / High) : 0, grows = since > 0 ? Math.Max(0, fast - lastShear[i]) / since : 0;
                // It can't count as more than double, or every small jump looks like the start of something
                rising[i] = fast + Math.Min(fast, grows * Rules.Ahead);
                lastShear[i] = fast;
            }
        });

        // 2 is a reason for small cells, and 1 is half of one. That keeps a block on, but doesn't turn it on
        Parallel.For(0, Deep * High, row =>
        {
            for (int x = 0, i = row * Wide; x < Wide; x++, i++) reason[i] = always.Length > 0 && always[i] || Starts(x, row % High, row / High) ? (byte)2 : EdgeAt(x, row % High, row / High);
        });
        var edge = new byte[all];
        Parallel.For(0, blocks[2], bz =>
        {
            for (int by = 0; by < blocks[1]; by++)
                for (int bx = 0; bx < blocks[0]; bx++)
                {
                    byte most = 0;
                    for (int z = Math.Max(0, bz * Rules.Block - Rules.Room); z < Math.Min(Deep, (bz + 1) * Rules.Block + Rules.Room); z++)
                        for (int y = Math.Max(0, by * Rules.Block - Rules.Room); y < Math.Min(High, (by + 1) * Rules.Block + Rules.Room); y++)
                            for (int x = Math.Max(0, bx * Rules.Block - Rules.Room); x < Math.Min(Wide, (bx + 1) * Rules.Block + Rules.Room) && most < 2; x++)
                                most = Math.Max(most, reason[Index(x, y, z)]);
                    edge[bx + blocks[0] * (by + blocks[1] * bz)] = most;
                }
        });
        bool changed = false;
        for (int b = 0; b < all; b++)
        {
            bool want = edge[b] == 2 || edge[b] == 1 && blockOn[b];
            if (want == blockOn[b]) continue;
            changed = true;
            blockOn[b] = want;
            int bx = b % blocks[0] * Rules.Block, by = b / blocks[0] % blocks[1] * Rules.Block, bz = b / blocks[0] / blocks[1] * Rules.Block;
            for (int z = bz; z < Math.Min(Deep, bz + Rules.Block); z++)
                for (int y = by; y < Math.Min(High, by + Rules.Block); y++)
                    for (int x = bx; x < Math.Min(Wide, bx + Rules.Block); x++)
                    {
                        int i = Index(x, y, z);
                        if (want) Spread(i, now, fine.now);
                        off[i] = want;
                        for (int n = 0; n < 8; n++) fine.off[Small(i, n)] = !want;
                    }
        }
        if (!changed) return;
        under = [.. Enumerable.Range(0, count).Where(i => off[i])];
        border = [.. Enumerable.Range(0, count).Where(i => !off[i] && NextToFine(i))];
        Array.Clear(fine.rowOn);
        foreach (int i in under) for (int n = 0; n < 8; n += 2) fine.rowOn[Small(i, n) / fine.Wide] = true;

        // Nothing has moved yet, so there's no edge to find
        bool Starts(int x, int y, int z)
        {
            if (start is not var (at, radius)) return false;
            Vec3 far = new Vec3((x + 0.5) * Cell, (y + 0.5) * Cell, (z + 0.5) * Cell) - at;
            return Math.Max(Math.Max(Math.Abs(far.X), Math.Abs(far.Y)), Math.Abs(far.Z)) < radius + Cell / 2;
        }

        bool NextToFine(int i)
        {
            int x = i % Wide, y = i / Wide % High, z = i / Wide / High, layer = Wide * High;
            return x > 0 && off[i - 1] || x < Wide - 1 && off[i + 1] || y > 0 && off[i - Wide] || y < High - 1 && off[i + Wide]
                || z > 0 && off[i - layer] || z < Deep - 1 && off[i + layer];
        }
    }

    byte EdgeAt(int x, int y, int z)
    {
        int i = Index(x, y, z);
        if (!Near(i) || Covered(i)) return 0;
        double hot = Temperature(i), soot = Soot(i), most = rising[i] / Rules.Turns;
        if (x < Wide - 1) Look(i + 1);
        if (y < High - 1) Look(i + Wide);
        if (z < Deep - 1) Look(i + Wide * High);
        return most > 1 ? (byte)2 : most > 0.5 ? (byte)1 : (byte)0;

        void Look(int other)
        {
            if (Covered(other)) return;
            double hot2 = Temperature(other), soot2 = Soot(other), dark = Math.Max(soot, soot2);
            most = Math.Max(most, Math.Abs(hot - hot2) / Math.Min(hot, hot2) / Rules.HeatEdge);
            if (dark > LeastSootEdge) most = Math.Max(most, Math.Abs(soot - soot2) / dark / Rules.SootEdge);
        }
    }

    /// <summary>One of the eight small cells in a large one.</summary>
    int Small(int i, int n) => fine!.Index(2 * (i % Wide) + (n & 1), 2 * (i / Wide % High) + (n >> 1 & 1), 2 * (i / Wide / High) + (n >> 2));

    /// <summary>Gives the small cells in a large one its values, with the slope in them. Together they have as much as it did.</summary>
    void Spread(int i, double[][] from, double[][] to)
    {
        ReadOnlySpan<int> stride = [1, Wide, Wide * High];
        int first = Small(i, 0), up = fine!.Wide, deeper = fine.Wide * fine.High;
        Span<double> slope = stackalloc double[3];
        for (int q = 0; q < kinds; q++)
        {
            double here = from[q][i];
            for (int axis = 0; axis < 3; axis++)
            {
                int at = i / stride[axis] % size[axis];
                slope[axis] = at == 0 || at == size[axis] - 1 || Covered(i - stride[axis]) || Covered(i + stride[axis]) ? 0 : Row.Slope(here - from[q][i - stride[axis]], from[q][i + stride[axis]] - here) / 4;
            }
            for (int n = 0; n < 8; n++)
                to[q][first + (n & 1) + (n >> 1 & 1) * up + (n >> 2) * deeper] =
                    here + ((n & 1) > 0 ? slope[0] : -slope[0]) + ((n & 2) > 0 ? slope[1] : -slope[1]) + ((n & 4) > 0 ? slope[2] : -slope[2]);
        }
    }

    /// <summary>Small cells just outside of the blocks that are on.</summary>
    void FillBorder(bool inNext)
    {
        if (fine == null) return;
        Parallel.For(0, (border.Length + 255) / 256, part =>
        {
            for (int n = part * 256; n < Math.Min(border.Length, (part + 1) * 256); n++) Spread(border[n], inNext ? next : now, inNext ? fine.next : fine.now);
        });
    }

    void Average(bool inNext)
    {
        if (fine == null) return;
        var (from, to) = inNext ? (fine.next, next) : (fine.now, now);
        Gather(under, from, to, false);
    }

    /// <summary>What flowed out of the small cells in to large ones.</summary>
    void TakeFlowOfFine()
    {
        if (fine != null) Gather(border, fine.change, change, true);
    }

    /// <summary>The average of the eight small cells, for each large one.</summary>
    void Gather(int[] cells, double[][] from, double[][] to, bool add) => Parallel.For(0, (cells.Length + 255) / 256, part =>
    {
        int up = fine!.Wide, deeper = fine.Wide * fine.High;
        for (int q = 0; q < kinds; q++)
        {
            double[] a = from[q], b = to[q];
            for (int n = part * 256; n < Math.Min(cells.Length, (part + 1) * 256); n++)
            {
                int i = cells[n], f = Small(i, 0);
                double mean = (a[f] + a[f + 1] + a[f + up] + a[f + up + 1] + a[f + deeper] + a[f + deeper + 1] + a[f + deeper + up] + a[f + deeper + up + 1]) / 8;
                b[i] = add ? b[i] + mean : mean;
            }
        }
    });
    // How dark a small cell is, and how much it glows
    (double Dark, double Glow) Ray(int i)
    {
        double soot = Soot(i);
        if (soot <= 1e-9) return default;
        double hot = Temperature(i);
        return (2.0 / 3 * SootShade * soot / SootDensity * hot * Cell, Glowing * (Math.Pow(hot, 4) - Math.Pow(288.15, 4)));
    }

    (double Shade, double Glow) ShadeOfFine(int i)
    {
        double dark = 0, light = 0;
        for (int n = 0; n < 8; n++)
        {
            var (d, g) = fine!.Ray(Small(i, n));
            dark += d;
            light += d * g;
        }
        return dark > 0 ? (1 - Math.Exp(-dark / 4), light / dark) : default; // light goes through two of them
    }

    /// <summary>Each small cell takes up light by how dark it is, and loses it by how much it glows. Gives back how long until one would be cold.</summary>
    double GiveToFine(int i, double time)
    {
        double dark = 0, light = 0, soonest = double.MaxValue;
        Span<double> darks = stackalloc double[8], lights = stackalloc double[8];
        for (int n = 0; n < 8; n++)
        {
            var (d, g) = fine!.Ray(Small(i, n));
            (darks[n], lights[n]) = (d, d * g);
            dark += d;
            light += d * g;
        }
        if (dark == 0) return soonest;
        double sent = 2 * size.Count(n => n > 1) * shade[i] * glow[i], got = gain[i] + sent;
        for (int n = 0; n < 8; n++)
        {
            int f = Small(i, n);
            double change = 8 * (got * darks[n] / dark - (light != 0 ? sent * lights[n] / light : 0)) / Cell / slow;
            if (change == 0) continue;
            soonest = Math.Min(soonest, fine!.now[4][f] / Math.Abs(change));
            fine.now[4][f] += change * time;
        }
        return soonest;
    }
}