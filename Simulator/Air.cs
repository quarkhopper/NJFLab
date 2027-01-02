namespace NJFLab.Simulator;

/// <summary>
/// What's at the edge of the air: something stiff that it bounces off, more of the same air (so it keeps flowing
/// like it does), or still air, that flows back in when the pressure gets low.
/// A mirror is a wall for the air, but light comes back from it. That's for scenes that are the same on both sides,
/// and it only works on the low side.
/// </summary>
public enum Edge { Wall, Open, Still, Mirror }

/// <summary>Air at one place: how dense (kg/m3), its speed (m/s) and its pressure (Pa).</summary>
public readonly record struct Gas(double Density, Vec3 Speed, double Pressure)
{
    /// <summary>How the pressure goes with heat, for air. In a fire it's a bit lower.</summary>
    public const double Gamma = 1.4;
    /// <summary>At the ground, 15 degrees.</summary>
    public static readonly Gas Still = new(1.225, default, 101325);
    public double Sound => Math.Sqrt(Gamma * Pressure / Density);
}

/// <summary>
/// Air that can be pressed together. The shock wave, the pressure and the wind are all the same thing here.
/// It's kept as mass, momentum and energy in each cell, and what flows out of one cell flows in to the next,
/// so nothing gets lost. A shock is about two cells thick.
///
/// Each step looks at the slope in every cell, finds what flows through each side with that (HLLC), and
/// does that twice to be exact in time too (Heun).
/// </summary>
public sealed partial class Air
{
    const double G = Gas.Gamma;
    readonly int[] size;
    readonly int count;
    readonly Edge[] low, high;
    readonly bool round;
    readonly int kinds; // how many things flow: 5, or 9 with fuel
    double[][] now, next = []; // mass, momentum in x, y and z, energy, mass from the bomb, fuel, energy of small eddies, and soot, all for each m3
    double[][] change = [];

    public int Wide => size[0];
    public int High => size[1];
    public int Deep => size[2];
    public double Cell { get; }
    public double Time { get; private set; }
    public int Steps { get; private set; }
    /// <summary>Energy in J that left through open edges, and is below 0 if more came in.</summary>
    public double Left { get { Home(); return leftHere + (fine?.Left ?? 0); } }
    double leftHere;
    /// <summary>What's in the way of the air, if anything is.</summary>
    public Walls? Walls { get; set; }
    /// <summary>
    /// Energy (J) and mass (kg) next to the walls. When a wall moves, air flows in to the room it leaves, and after
    /// a while a cell appears there. This is what flowed in and isn't in a cell yet, so nothing gets lost.
    /// </summary>
    public double Stored { get => field + (fine?.Stored ?? 0); private set => field = value - (fine?.Stored ?? 0); }
    public double StoredMass { get => field + (fine?.StoredMass ?? 0); private set => field = value - (fine?.StoredMass ?? 0); }
    /// <summary>The same for mass from the bomb, and for fuel.</summary>
    public double StoredFromBomb { get => field + (fine?.StoredFromBomb ?? 0); private set => field = value - (fine?.StoredFromBomb ?? 0); }
    public double StoredFuel { get => field + (fine?.StoredFuel ?? 0); private set => field = value - (fine?.StoredFuel ?? 0); }
    /// <summary>Energy in J that the walls got.</summary>
    public double Given { get; private set; }
    /// <summary>How thick the layer is when there's only one, in m.</summary>
    public double Depth { get; }
    public bool Round => round;
    /// <summary>What burns in this air, or null if nothing does. That's faster.</summary>
    public Fuel? Fuel { get; }

    /// <param name="round">
    /// Everything is the same all around the y axis, and x is the distance from it. One layer of cells is a
    /// whole round scene then.
    /// </param>
    public Air(int wide, int high, int deep, double cell, Edge[] low, Edge[] highEdge, bool round = false, double depth = 0, Fuel? fuel = null)
    {
        if (round && deep != 1) throw new ArgumentException("Round air has only one layer");
        size = [wide, high, deep];
        count = wide * high * deep;
        Cell = cell;
        Depth = depth > 0 && deep == 1 ? depth : cell;
        (this.high, this.round, Fuel, kinds) = (highEdge, round, fuel, fuel == null ? 5 : 9);
        for (int axis = 0; axis < 3; axis++) mirror[axis] = low[axis] == Edge.Mirror;
        this.low = [.. low.Select(e => e == Edge.Mirror ? Edge.Wall : e)];
        now = Lists();
        Fill((_, _, _) => Gas.Still);
    }
    double[][] Lists() => [.. Enumerable.Range(0, kinds).Select(_ => new double[count + Pad])]; // with a bit more, so eight can be read at the end

    /// <summary>The middle of a cell, in m.</summary>
    public Vec3 Middle(int x, int y, int z) => new((x + 0.5) * Cell, (y + 0.5) * Cell, (z + 0.5) * Depth);
    int Index(int x, int y, int z) => x + Wide * (y + High * z);

    /// <summary>How much room there is in a cell, in m3.</summary>
    public double Room(int x) => round ? 2 * Math.PI * (x + 0.5) * Cell * Cell * Cell : Cell * Cell * Depth;

    public void Fill(Func<int, int, int, Gas> what)
    {
        Change();
        for (int z = 0; z < Deep; z++)
            for (int y = 0; y < High; y++)
                for (int x = 0; x < Wide; x++)
                {
                    var g = what(x, y, z);
                    int i = Index(x, y, z);
                    (now[0][i], now[1][i], now[2][i], now[3][i]) = (g.Density, g.Density * g.Speed.X, g.Density * g.Speed.Y, g.Density * g.Speed.Z);
                    now[4][i] = g.Pressure / (G - 1) + g.Density * Vec3.Dot(g.Speed, g.Speed) / 2;
                }
    }

    public Gas this[int x, int y, int z]
    {
        get
        {
            Home();
            int i = Index(x, y, z);
            double d = now[0][i];
            var v = new Vec3(now[1][i], now[2][i], now[3][i]) * (1 / d);
            return new(d, v, slow * (G - 1) * (now[4][i] - d * Vec3.Dot(v, v) / 2));
        }
    }

    /// <summary>Puts mass (kg) and energy (J) in a cell, on top of what's there.</summary>
    public void Add(int x, int y, int z, double mass, double energy)
    {
        Change();
        now[0][Index(x, y, z)] += mass / Room(x);
        now[4][Index(x, y, z)] += energy / Room(x);
    }

    /// <summary>The pressure at any place, from the cells around it.</summary>
    public double PressureAt(Vec3 place) => Around(place).Sum(a => a.Part > 0 ? a.Part * this[a.Cell % Wide, a.Cell / Wide % High, a.Cell / Wide / High].Pressure : 0);

    // The eight cells around a place, and how much each one counts
    (int Cell, double Part)[] Around(Vec3 place)
    {
        var (x, partX) = Between(place.X, Wide);
        var (y, partY) = Between(place.Y, High);
        var (z, partZ) = Between(place.Z, Deep);
        var all = new (int, double)[8];
        for (int n = 0; n < 8; n++)
        {
            double part = ((n & 1) > 0 ? partX : 1 - partX) * ((n & 2) > 0 ? partY : 1 - partY) * ((n & 4) > 0 ? partZ : 1 - partZ);
            if (part > 0) all[n] = (Index(x + (n & 1), y + (n >> 1 & 1), z + (n >> 2)), part);
        }
        return all;

        (int, double) Between(double at, int cells)
        {
            double c = cells == 1 ? 0 : Math.Clamp(at / Cell - 0.5, 0, cells - 1);
            int first = Math.Min((int)c, Math.Max(cells - 2, 0));
            return (first, c - first);
        }
    }

    /// <summary>
    /// Fills cells with something stiff. Goes by the middle of each small cell, so a wall has to be at least one cell
    /// thick to be closed. It can be called again at any time when something is somewhere else, with the corners of the
    /// part where that is. Then only that part is looked at again, and what's tight around it. Air that gets covered
    /// counts as stored, and air that comes back is taken from that.
    /// </summary>
    public void Block(Func<Vec3, bool> solid, Vec3? from = null, Vec3? to = null)
    {
        if (Walls is { Fixed: false }) throw new InvalidOperationException("These walls come from a solid");
        Change();
        bool start = Walls == null;
        Walls ??= new(count, stiff: true);
        if (Coarser > 1) MakeFine();
        var grids = Grids();
        Air small = Finest;
        foreach (var a in grids) a.Walls ??= new(a.count, stiff: true);
        int times = fine == null ? 1 : Coarser;
        int[] low = new int[3], high = new int[3];
        for (int axis = 0; axis < 3; axis++)
        {
            low[axis] = from is var (a, b, c) ? Math.Clamp((int)Math.Floor((axis == 0 ? a : axis == 1 ? b : c) / Cell), 0, size[axis] - 1) : 0;
            high[axis] = to is var (d, e, f) ? Math.Clamp((int)Math.Floor((axis == 0 ? d : axis == 1 ? e : f) / Cell), 0, size[axis] - 1) : size[axis] - 1;
        }
        var change = new List<KeyValuePair<int, bool>>();
        for (int z = times * low[2]; z < times * (high[2] + 1); z++)
            for (int y = times * low[1]; y < times * (high[1] + 1); y++)
                for (int x = times * low[0]; x < times * (high[0] + 1); x++)
                {
                    int i = small.Index(x, y, z);
                    bool now = solid(small.Middle(x, y, z));
                    if (now != small.Walls!.Covered[i]) change.Add(new(i, now));
                }
        if (change.Count == 0) return;
        if (fine != null && !start)
        {
            // The small cells have to be there before the wall changes in them
            Air before = small.coarse!;
            foreach (var (i, _) in change) before.always[before.Index(i % small.Wide / 2, i / small.Wide % small.High / 2, i / small.Wide / small.High / 2)] = true;
            ChooseBlocks();
            FillBorder(false);
        }
        // What was deep in a wall gets its air from what opened next to it
        for (int left = int.MaxValue; change.Count > 0 && change.Count < left;)
        {
            left = change.Count;
            small.Cover(change, start);
            change.RemoveAll(c => small.Walls!.Covered[c.Key] == c.Value);
        }
        if (fine == null) return;
        for (int g = grids.Length - 2; g >= 0; g--)
        {
            Air a = grids[g];
            int[] first = [.. low.Select(n => n << g)], last = [.. high.Select(n => (n + 1 << g) - 1)];
            for (int z = first[2]; z <= last[2]; z++)
                for (int y = first[1]; y <= last[1]; y++)
                    for (int x = first[0]; x <= last[0]; x++)
                    {
                        // A large cell is only a wall when all small ones in it are
                        int i = a.Index(x, y, z);
                        bool all = true;
                        for (int n = 0; n < 8 && all; n++) all = a.fine!.Covered(a.Small(i, n));
                        a.Walls!.Covered[i] = all;
                    }
            a.LookAround(first, last);
        }
        ChooseBlocks();
    }
    /// <summary>If there's a wall at this place.</summary>
    public bool Blocked(Vec3 at) => fine != null ? fine.Blocked(at) : Walls != null && CellAt(at) is >= 0 and var i && i < count && Walls.Covered[i];

    internal bool IsBlocked(int cell) => Covered(cell);

    /// <summary>A wall isn't in these cells anymore. They get the same air as their neighbors, and it gives the energy (J) of that.</summary>
    internal double Open(List<int> cells)
    {
        double energy = 0;
        int[] stride = [1, Wide, Wide * High];
        // What was deep in a wall gets its air from what opened next to it
        while (cells.Count > 0)
        {
            var ready = cells.Where(i => Enumerable.Range(0, 6).Any(n => i / stride[n / 2] % size[n / 2] + n % 2 * 2 - 1 is var at && at >= 0 && at < size[n / 2] && !Covered(i + (n % 2 * 2 - 1) * stride[n / 2]))).ToList();
            if (ready.Count == 0) break;
            energy += OpenOnCard(ready);
            cells = [.. cells.Except(ready)];
        }
        return energy;
    }

    /// <summary>The cells in a wall as tetrahedra, to draw them: as few blocks as fit, and five in each.</summary>
    /// <param name="only">If it's given, only these cells.</param>
    public (float[] Points, int[] Tets) Blocks(Vec3 zero, bool[]? only = null)
    {
        if (fine != null) return fine.Blocks(zero, only);
        var points = new List<float>();
        var tets = new List<int>();
        var done = new bool[count];
        for (int z = 0; z < Deep; z++) for (int y = 0; y < High; y++) for (int x = 0; x < Wide; x++)
        {
            if (!Free(x, y, z)) continue;
            int w = 1, h = 1, d = 1;
            while (x + w < Wide && Free(x + w, y, z)) w++;
            while (y + h < High && Enumerable.Range(x, w).All(a => Free(a, y + h, z))) h++;
            while (z + d < Deep && Enumerable.Range(0, w * h).All(n => Free(x + n % w, y + n / w, z + d))) d++;
            for (int c = 0; c < d; c++) for (int b = 0; b < h; b++) for (int a = 0; a < w; a++) done[Index(x + a, y + b, z + c)] = true;
            int first = points.Count / 3;
            for (int n = 0; n < 8; n++)
                points.AddRange([(float)((x + (n & 1) * w) * Cell - zero.X), (float)((y + (n >> 1 & 1) * h) * Cell), (float)((z + (n >> 2) * d) * Cell - zero.Z)]);
            foreach (int n in new[] { 0, 1, 2, 4, 3, 1, 2, 7, 5, 1, 4, 7, 6, 2, 4, 7, 1, 2, 4, 7 }) tets.Add(first + n);
        }
        return ([.. points], [.. tets]);
        bool Free(int x, int y, int z) => Covered(Index(x, y, z)) && !done[Index(x, y, z)] && only?[Index(x, y, z)] != false;
    }

    bool Covered(int i) => Walls != null && Walls.Covered[i];
    /// <summary>In a wall, or worked out in cells of another size.</summary>
    bool Skip(int i) => off.Length > 0 && off[i] || Covered(i);

    /// <summary>
    /// Some cells disappear in a wall, and some appear again. A new one gets the same air as its neighbors.
    /// What that adds or takes away comes from what's stored next to the walls.
    /// </summary>
    internal void Cover(IReadOnlyList<KeyValuePair<int, bool>> cells, bool first)
    {
        foreach (var (i, covered) in cells)
        {
            if (!covered) continue;
            Walls!.Covered[i] = true;
            if (!first) Store(i, 1);
            (now[0][i], now[1][i], now[2][i], now[3][i], now[4][i]) = (Gas.Still.Density, 0, 0, 0, Gas.Still.Pressure / slow / (G - 1));
            for (int q = 5; q < kinds; q++) now[q][i] = 0;
        }
        int[] stride = [1, Wide, Wide * High];
        var made = new List<int>();
        foreach (var (i, covered) in cells)
        {
            if (covered) continue;
            var sum = new double[kinds];
            int from = 0;
            for (int axis = 0; axis < 3; axis++)
            {
                int at = i / stride[axis] % size[axis];
                for (int side = -1; side <= 1; side += 2)
                {
                    int other = i + side * stride[axis];
                    if (at + side < 0 || at + side >= size[axis] || Walls!.Covered[other]) continue;
                    if (!Walls.Fixed && Walls.Share[axis][Math.Min(i, other)] >= 0.5) continue; // that's on the other side of a wall
                    for (int q = 0; q < kinds; q++) sum[q] += now[q][other];
                    from++;
                }
            }
            if (from == 0) continue; // closed in on all sides. It stays a part of the wall until air can get there
            for (int q = 0; q < kinds; q++) now[q][i] = sum[q] / from;
            made.Add(i);
        }
        foreach (int i in made)
        {
            Walls!.Covered[i] = false;
            Store(i, -1);
        }

        void Store(int i, int sign)
        {
            Stored += sign * (now[4][i] + (kinds > 5 ? now[7][i] : 0)) * Room(i % Wide);
            StoredMass += sign * now[0][i] * Room(i % Wide);
            if (kinds == 5) return;
            StoredFromBomb += sign * now[5][i] * Room(i % Wide);
            StoredFuel += sign * now[6][i] * Room(i % Wide);
        }
    }

    /// <summary>Takes some more energy (J) out of a cell, that a wall next to it got.</summary>
    internal void Settle(int cell, double energy)
    {
        if (Covered(cell)) Stored -= energy;
        else now[4][cell] -= energy / Room(cell % Wide);
        Given += energy;
    }

    /// <summary>In kg, without what's stored next to the walls.</summary>
    public double Mass() => Total(0);

    /// <summary>All energy in the air: in its movement, and in its heat. Small eddies count as heat, because that's what they turn in to.</summary>
    public (double Moving, double Heat) Energy()
    {
        Home();
        double moving = Sum(i => (now[1][i] * now[1][i] + now[2][i] * now[2][i] + now[3][i] * now[3][i]) / (2 * now[0][i]));
        double heat = Sum(i => now[4][i] + (kinds > 5 ? now[7][i] : 0)) - moving + setAside;
        if (fine == null) return (moving, heat);
        var (movingFine, heatFine) = fine.Energy();
        return (moving + movingFine, heat + heatFine);

        double Sum(Func<int, double> what) => ElasticSolid.SumChunks(count, (from, to) =>
        {
            double sum = 0;
            for (int i = from; i < to; i++) if (!Skip(i)) sum += what(i) * Room(i % Wide);
            return sum;
        });
    }

    /// <summary>The longest step that's stable, in s: nothing may cross more than one cell in it.</summary>
    double LongestStep()
    {
        if (Ground != null && !OnGraphics) throw new InvalidOperationException("Dust only works on the graphics card, so 'graphics' has to be 1, or 'dust' 0");
        if (OnGraphics) return LongestStepOnCard();
        var fastest = new double[Deep * High];
        var winds = new double[Deep * High];
        var offs = new double[Deep * High];
        double still = Gas.Still.Pressure / slow;
        Parallel.For(0, Deep * High, row =>
        {
            if (Idle(row)) return;
            double most = 0, blows = 0, strays = 0;
            for (int i = row * Wide + On(row).From; i < row * Wide + On(row).To; i++)
            {
                if (coarse != null && off[i]) continue;
                double d = now[0][i], u = now[1][i] / d, v = now[2][i] / d, w = now[3][i] / d;
                double pressure = (G - 1) * (now[4][i] - d * (u * u + v * v + w * w) / 2);
                if (!(pressure > 0 && d > 0)) { most = double.NaN; break; }
                double sound = Math.Sqrt(G * pressure / d), all = 0;
                if (Wide > 1) all += Math.Abs(u) + sound;
                if (High > 1) all += Math.Abs(v) + sound;
                if (Deep > 1) all += Math.Abs(w) + sound;
                most = Math.Max(most, all);
                blows = Math.Max(blows, u * u + v * v + w * w);
                strays = Math.Max(strays, Math.Abs(pressure / still - 1));
            }
            (fastest[row], winds[row], offs[row]) = (most, blows, strays);
        });
        double fast = 0;
        foreach (double f in fastest) fast = Math.Max(fast, f); // NaN stays NaN
        if (!double.IsFinite(fast)) throw new InvalidOperationException($"The air has no pressure left somewhere at {Dials.Text(Time)} s: the time step isn't stable");
        (wind, pressureOff) = (Math.Sqrt(winds.Max()), offs.Max());
        if (fine == null) return Cell / fast;
        double finest = fine.LongestStep();
        (wind, pressureOff) = (Math.Max(wind, fine.wind), Math.Max(pressureOff, fine.pressureOff));
        return Math.Min(Cell / fast, finest);
    }

    /// <summary>Goes on by one step, and not past <paramref name="until"/>.</summary>
    public void Advance(double stepSafety, double until)
    {
        if (OnGraphics && (card == null || changed)) SendAir();
        else if (Coarser > 1 && Steps % 8 == 0) ChooseBlocks(Steps == 0 ? startsAt : null);
        double longest = LongestStep();
        if (SlowSound > 0 && SlowDown()) longest = LongestStep();
        double step = Math.Min(stepSafety * longest, until - Time);
        if (OnGraphics) { StepOnCard(step); return; }
        foreach (var a in Grids()) if (a.next.Length == 0) (a.next, a.change) = (a.Lists(), a.Lists());
        Stage(false);
        Stage(true);
        foreach (var a in Grids()) (a.now, a.next) = (a.next, a.now);
        Time += step;
        Steps++;
        if (Fuel != null)
        {
            FillBorder(false);
            foreach (var a in Grids()) a.Stir(step);
            if (Backscatter > 0)
            {
                if (swirls.Length == 0) (pushes, swirls) = (new Random(Seed), Detail.Swirls(Seed));
                foreach (var a in Grids()) a.PushBack(step, pushes!, swirls);
            }
            foreach (var a in Grids()) a.Mix(step);
            foreach (var a in Grids()) a.Burn(step);
            if (Lifts) foreach (var a in Grids()) a.Lift(step);
            Average(false);
            Light.Glow(Time);
        }

        void Stage(bool second)
        {
            FillBorder(second);
            foreach (var a in Grids()) a.leftHere += a.Flow(second ? a.next : a.now, step / 2);
            TakeFlowOfFine();
            foreach (var a in Grids()) a.Combine(second, step);
            Average(true);
        }
    }

    /// <summary>Works out how fast everything changes, and gives back how much energy leaves in this time.</summary>
    double Flow(double[][] from, double time)
    {
        if (Wideable) return FlowWide(from, time);
        if (touched.Length == 0) Parallel.ForEach(change, list => Array.Clear(list));
        else Parallel.For(0, Deep * High, row => { if (touched[row]) foreach (double[] list in change) Array.Clear(list, row * Wide, Wide); });
        double left = 0;
        for (int axis = 0; axis < 3; axis++)
            if (size[axis] > 1) left += time * FlowAlong(axis, from, time);
        return left;
    }

    double FlowAlong(int axis, double[][] from, double time)
    {
        int length = size[axis], stride = axis == 0 ? 1 : axis == 1 ? Wide : Wide * High;
        int outer = axis == 2 ? High : Deep, inner = axis == 0 ? High : Wide;
        int outerStride = axis == 2 ? Wide : Wide * High, innerStride = axis == 0 ? Wide : 1;
        // The speed along this axis comes first, then the other two
        int first = 1 + axis, second = 1 + (axis + 1) % 3, third = 1 + (axis + 2) % 3;
        var left = new double[outer * inner];
        var walls = Walls;
        var books = walls == null ? null : new (double Energy, double Mass, double Given, double FromBomb, double Fuel)[outer * inner];
        // Rows go in small groups, so there's enough to do at the same time when it's one flat layer
        int group = Math.Max(1, inner / 16), groups = (inner + group - 1) / group;
        Parallel.For(0, outer * groups, () => new Row(length, kinds), (job, _, row) =>
        {
            int o = job / groups;
            for (int n = job % groups * group; n < Math.Min(inner, (job % groups + 1) * group); n++)
            {
                int start = o * outerStride + n * innerStride;
                if (coarse != null)
                {
                    if (!lineOn[axis][o * inner + n]) continue;
                    for (int c = 0; c < length; c++)
                    {
                        if (off[start + c * stride]) continue;
                        int end = c + 1;
                        while (end < length && !off[start + end * stride]) end++;
                        FlowPart(row, start, c, end, o * inner + n);
                        c = end;
                    }
                    continue;
                }
                row.Length = length;
                bool still = true, walled = false, mixed = false;
                for (int c = 0, i = start; c < length; c++, i += stride)
                {
                    double d = from[0][i], u = from[first][i] / d, v = from[second][i] / d, w = from[third][i] / d;
                    row.D[c + 2] = d; row.U[c + 2] = u; row.V[c + 2] = v; row.W[c + 2] = w;
                    row.P[c + 2] = (G - 1) * (from[4][i] - d * (u * u + v * v + w * w) / 2);
                    for (int q = 5; q < kinds; q++) row.All[q][c + 2] = from[q][i] / d;
                    still &= u == 0 && v == 0 && w == 0 && d == from[0][start] && from[4][i] == from[4][start];
                }
                if (walls != null)
                {
                    bool[] covered = walls.Covered;
                    double[]? share = walls.Fixed ? null : walls.Share[axis];
                    for (int c = 0, i = start; c < length; c++, i += stride)
                    {
                        row.Covered[c] = covered[i];
                        row.Share[c] = share?[i] ?? 0;
                        walled |= covered[i] || row.Share[c] > 0;
                    }
                }
                if (off.Length > 0) for (int c = 0, i = start; c < length && !mixed; c++, i += stride) mixed = off[i];
                if (still && !walled && !mixed) continue; // nothing happens here, and a lot of the air is like that
                row.Edges(low[axis], high[axis], Gas.Still.Pressure / slow);
                if (walled)
                {
                    if (!walls!.Fixed) for (int c = 0, i = start; c < length; c++, i += stride) (row.Low[c], row.High[c]) = (walls.Low[axis][i], walls.High[axis][i]);
                    row.FlowWithWalls(low[axis], high[axis]);
                    if (!walls.Fixed) for (int c = 0, i = start; c < length; c++, i += stride)
                    {
                        walls.PushLow[axis][i] += time * row.PushLow[c];
                        walls.PushHigh[axis][i] += time * row.PushHigh[c];
                    }
                    books![o * inner + n] = row.Books;
                }
                else row.Flow();
                var into = walled ? row.In : row.F;

                bool ring = round && axis == 0;
                for (int c = 0, i = start; c < length; c++, i += stride)
                {
                    // In round air, the side that's further out is larger
                    double a = ring ? c / (c + 0.5) : 1, b = ring ? (c + 1) / (c + 0.5) : 1;
                    if (mixed)
                    {
                        // What flows to and from fine cells comes from those
                        if (off[i]) continue;
                        if (c > 0 && off[i - stride]) a = 0;
                        if (c < length - 1 && off[i + stride]) b = 0;
                    }
                    change[0][i] += (a * into[0][c] - b * row.F[0][c + 1]) / Cell;
                    change[first][i] += (a * into[1][c] - b * row.F[1][c + 1]) / Cell;
                    change[second][i] += (a * into[2][c] - b * row.F[2][c + 1]) / Cell;
                    change[third][i] += (a * into[3][c] - b * row.F[3][c + 1]) / Cell;
                    change[4][i] += (a * into[4][c] - b * row.F[4][c + 1]) / Cell;
                    for (int q = 5; q < kinds; q++) change[q][i] += (a * into[q][c] - b * row.F[q][c + 1]) / Cell;
                    if (ring) change[1][i] += row.P[c + 2] / ((c + 0.5) * Cell); // the pressure of the air next to it in the ring
                }
                double area = axis == 2 ? Cell * Cell : Cell * Depth, x0 = 1, x1 = 1;
                if (ring) (x0, x1) = (0, 2 * Math.PI * length);
                else if (round) x0 = x1 = 2 * Math.PI * (n + 0.5);
                if (mixed) (x0, x1) = (off[start] ? 0 : x0, off[start + (length - 1) * stride] ? 0 : x1);
                left[o * inner + n] = area * (x1 * row.F[4][length] - x0 * row.F[4][0]);
                if (kinds > 5) left[o * inner + n] += area * (x1 * row.F[7][length] - x0 * row.F[7][0]);
            }
            return row;
        }, _ => { });
        double sum = 0;
        foreach (double l in left) sum += l;
        if (books != null)
        {
            double all = time * (axis == 2 ? Cell * Cell : Cell * Depth);
            foreach (var b in books)
            {
                (Stored, StoredMass, Given) = (Stored + all * b.Energy, StoredMass + all * b.Mass, Given + all * b.Given);
                (StoredFromBomb, StoredFuel) = (StoredFromBomb + all * b.FromBomb, StoredFuel + all * b.Fuel);
            }
        }
        return sum;

        // A part of a row of fine cells. What flows out of it in to coarse air is put in the cells next to it, that
        // aren't on, and TakeFlowOfFine brings it over. Next to cells that are split again, those say what flows
        void FlowPart(Row row, int start, int c0, int end, int line)
        {
            if (walls != null && FlowPartWithWalls(row, start, c0, end, line)) return;
            int cells = row.Length = end - c0;
            for (int c = c0 == 0 ? 0 : -2; c < (end == length ? cells : cells + 2); c++)
            {
                int i = start + (c0 + c) * stride;
                double d = from[0][i], u = from[first][i] / d, v = from[second][i] / d, w = from[third][i] / d;
                row.D[c + 2] = d; row.U[c + 2] = u; row.V[c + 2] = v; row.W[c + 2] = w;
                row.P[c + 2] = (G - 1) * (from[4][i] - d * (u * u + v * v + w * w) / 2);
                for (int q = 5; q < kinds; q++) row.All[q][c + 2] = from[q][i] / d;
            }
            row.Edges(low[axis], high[axis], Gas.Still.Pressure / slow, c0 == 0, end == length);
            row.Flow();
            for (int q = 0; q < kinds; q++)
            {
                double[] flow = row.F[q], to = change[q == 1 ? first : q == 2 ? second : q == 3 ? third : q];
                int i = start + c0 * stride;
                if (c0 > 0) { if (Splits(i - stride)) flow[0] = 0; else to[i - stride] -= flow[0] / Cell; }
                if (end < length && Splits(start + end * stride)) flow[cells] = 0;
                for (int c = 0; c < cells; c++, i += stride) to[i] += (flow[c] - flow[c + 1]) / Cell;
                if (end < length) to[i] += flow[cells] / Cell;
            }
            double Out(int side) => row.F[4][side] + (kinds > 5 ? row.F[7][side] : 0);
            left[line] += Cell * Cell * ((end == length ? Out(cells) : 0) - (c0 == 0 ? Out(0) : 0));
        }

        bool Splits(int i) => split.Length > 0 && split[i];

        // The same with something in the way. The two cells past each end are a part of the row then, because those can be a wall too
        bool FlowPartWithWalls(Row row, int start, int c0, int end, int line)
        {
            int before = c0 == 0 ? 0 : 2, cells = end - c0, all = before + cells + (end == length ? 0 : 2), from0 = start + (c0 - before) * stride;
            bool walled = false;
            for (int c = 0; c < all; c++) walled |= row.Covered[c] = walls!.Covered[from0 + c * stride];
            if (!walled) return false;
            row.Length = all;
            for (int c = 0, i = from0; c < all; c++, i += stride)
            {
                double d = from[0][i], u = from[first][i] / d, v = from[second][i] / d, w = from[third][i] / d;
                row.D[c + 2] = d; row.U[c + 2] = u; row.V[c + 2] = v; row.W[c + 2] = w;
                row.P[c + 2] = (G - 1) * (from[4][i] - d * (u * u + v * v + w * w) / 2);
                for (int q = 5; q < kinds; q++) row.All[q][c + 2] = from[q][i] / d;
            }
            Edge lower = c0 == 0 ? low[axis] : Edge.Still, upper = end == length ? high[axis] : Edge.Still;
            row.Edges(lower, upper, Gas.Still.Pressure / slow);
            row.FlowWithWalls(lower, upper);
            for (int q = 0; q < kinds; q++)
            {
                double[] goes = row.F[q], comes = row.In[q], to = change[q == 1 ? first : q == 2 ? second : q == 3 ? third : q];
                int i = start + c0 * stride;
                if (c0 > 0) { if (Splits(i - stride)) comes[before] = 0; else to[i - stride] -= goes[before] / Cell; }
                if (end < length && Splits(start + end * stride)) goes[before + cells] = comes[before + cells] = 0;
                for (int c = before; c < before + cells; c++, i += stride) to[i] += (comes[c] - goes[c + 1]) / Cell;
                if (end < length) to[i] += comes[before + cells] / Cell;
            }
            double Out(int side) => row.F[4][side] + (kinds > 5 ? row.F[7][side] : 0);
            left[line] += Cell * Cell * ((end == length ? Out(all) : 0) - (c0 == 0 ? Out(0) : 0));
            return true;
        }
    }

    /// <summary>One row of cells, with two more on each end for what's past the edge.</summary>
    sealed partial class Row
    {
        readonly int kinds;
        int length;
        /// <summary>How many cells are in use.</summary>
        public int Length { get => length; set => length = value; }
        /// <summary>Density, the three speeds, pressure, and which part is from the bomb and which is fuel.</summary>
        public readonly double[][] All;
        public readonly double[] D, U, V, W, P;
        public readonly double[][] F;

        public Row(int length, int kinds)
        {
            (this.length, this.kinds) = (length, kinds);
            (All, F, In, starts, ends) = (Lists(4), Lists(1), Lists(1), Lists(2), Lists(2));
            (D, U, V, W, P) = (All[0], All[1], All[2], All[3], All[4]);
            Covered = new bool[length];
            (Share, Low, High, PushLow, PushHigh) = (new double[length], new double[length], new double[length], new double[length], new double[length]);

            double[][] Lists(int more) => [.. Enumerable.Range(0, kinds).Select(_ => new double[length + more])];
        }

        bool leavesLow, leavesHigh; // what goes out there never comes back

        public void Edges(Edge low, Edge high, double stillPressure, bool atLow = true, bool atHigh = true)
        {
            (leavesLow, leavesHigh) = (atLow && low == Edge.Still, atHigh && high == Edge.Still);
            for (int n = 0; n < 2; n++)
            {
                if (atLow) Copy(1 - n, low == Edge.Wall ? 2 + n : 2, low);
                if (atHigh) Copy(length + 2 + n, high == Edge.Wall ? length + 1 - n : length + 1, high);
            }

            void Copy(int to, int from, Edge edge)
            {
                if (edge == Edge.Still)
                {
                    (D[to], U[to], V[to], W[to], P[to]) = (Gas.Still.Density, 0, 0, 0, stillPressure);
                    for (int q = 5; q < kinds; q++) All[q][to] = 0;
                    return;
                }
                D[to] = D[from]; V[to] = V[from]; W[to] = W[from]; P[to] = P[from];
                for (int q = 5; q < kinds; q++) All[q][to] = All[q][from];
                U[to] = edge == Edge.Wall ? -U[from] : U[from]; // against a wall it's like a mirror
            }
        }

        // Only for rows with something in the way. What flows out of a cell on its high side is in F then, and
        // what flows in to the next one in In. Those differ when there's a wall in between
        public readonly double[][] In;
        public readonly bool[] Covered;
        public readonly double[] Share, Low, High, PushLow, PushHigh;
        public (double Energy, double Mass, double Given, double FromBomb, double Fuel) Books;
        readonly double[][] starts, ends;

        public void FlowWithWalls(Edge low, Edge high)
        {
            double[][] all = All;
            Books = default;
            for (int c = 0; c < length; c++)
            {
                PushLow[c] = PushHigh[c] = 0;
                if (Covered[c]) continue;
                bool before = c > 0 && (Covered[c - 1] || Share[c - 1] >= 0.5), after = c < length - 1 && (Covered[c + 1] || Share[c] >= 0.5);
                for (int q = 0; q < kinds; q++)
                {
                    double here = all[q][c + 2], a = here - all[q][c + 1], b = all[q][c + 3] - here;
                    // The air on the other side of a wall doesn't count. The wall is like a mirror that moves
                    if (before) a = q == 1 ? 2 * (here - (Covered[c - 1] && Share[c - 1] == 0 ? 0 : High[c - 1])) : 0;
                    if (after) b = q == 1 ? 2 * ((Covered[c + 1] && Share[c] == 0 ? 0 : Low[c]) - here) : 0;
                    double slope = Slope(a, b);
                    starts[q][c + 1] = here - slope / 2;
                    ends[q][c + 1] = here + slope / 2;
                }
            }
            for (int q = 0; q < kinds; q++)
            {
                ends[q][0] = low == Edge.Still ? all[q][1] : (q == 1 && low == Edge.Wall ? -1 : 1) * starts[q][1];
                starts[q][length + 1] = high == Edge.Still ? all[q][length + 2] : (q == 1 && high == Edge.Wall ? -1 : 1) * ends[q][length];
            }

            for (int side = 0; side <= length; side++)
            {
                bool edge = side == 0 || side == length;
                bool noLow = side > 0 && Covered[side - 1] || side == 0 && Covered[0], noHigh = side < length && Covered[side] || side == length && Covered[length - 1];
                double blocked = edge ? 0 : Share[side - 1], open = noLow || noHigh ? 0 : 1 - blocked;
                if (open > 0) Meet(side, ends[0][side], ends[1][side], ends[2][side], ends[3][side], ends[4][side], starts[0][side + 1], starts[1][side + 1], starts[2][side + 1], starts[3][side + 1], starts[4][side + 1]);
                for (int q = 5; q < kinds; q++) F[q][side] = open > 0 ? F[0][side] * (F[0][side] > 0 ? ends[q][side] : starts[q][side + 1]) : 0;
                for (int q = 0; q < kinds; q++) In[q][side] = F[q][side] = open > 0 ? open * F[q][side] : 0;
                if (edge) continue;
                if (!noLow)
                {
                    if (blocked > 0) PushLow[side - 1] = Press(F, ends, side, side, Low[side - 1], 1, blocked);
                    if (noHigh && blocked < 1) Press(F, ends, side, side, 0, 1, 1 - blocked);
                }
                if (!noHigh)
                {
                    if (blocked > 0) PushHigh[side - 1] = Press(In, starts, side, side + 1, High[side - 1], -1, blocked);
                    if (noLow && blocked < 1) Press(In, starts, side, side + 1, 0, -1, 1 - blocked);
                }
            }
        }

        /// <summary>
        /// Air against something that moves at a speed, with the exact pressure for that: a shock when it's pressed
        /// together, and a fan of thinning air when the wall runs away from it.
        /// </summary>
        double Press(double[][] flow, double[][] states, int side, int state, double speed, int way, double part)
        {
            double d = states[0][state], v = states[2][state], w = states[3][state], p = states[4][state], hit = way * (states[1][state] - speed), pressure, density;
            if (hit > 0)
            {
                double a = 2 / ((G + 1) * d), b = (G - 1) / (G + 1) * p, square = hit * hit;
                pressure = p + (square + Math.Sqrt(square * square + 4 * a * square * (p + b))) / (2 * a);
                double ratio = pressure / p, less = (G - 1) / (G + 1);
                density = d * (ratio + less) / (less * ratio + 1);
            }
            else
            {
                double left = Math.Max(0, 1 + (G - 1) / 2 * hit / Math.Sqrt(G * p / d));
                pressure = p * Math.Pow(left, 2 * G / (G - 1));
                density = d * Math.Pow(left, 2 / (G - 1));
            }
            double mass = density * speed, energy = (pressure / (G - 1) + density * (speed * speed + v * v + w * w) / 2) * speed;
            flow[0][side] += part * mass;
            flow[1][side] += part * (mass * speed + pressure);
            flow[2][side] += part * mass * v;
            flow[3][side] += part * mass * w;
            flow[4][side] += part * (energy + pressure * speed);
            for (int q = 5; q < kinds; q++) flow[q][side] += part * mass * states[q][state];
            double fromBomb = kinds > 5 ? states[5][state] : 0, fuel = kinds > 5 ? states[6][state] : 0, eddies = kinds > 5 ? states[7][state] : 0, stays = way * part * mass;
            Books = (Books.Energy + way * part * energy + stays * eddies, Books.Mass + stays, Books.Given + way * part * pressure * speed, Books.FromBomb + stays * fromBomb, Books.Fuel + stays * fuel);
            return pressure;
        }

        /// <summary>What flows through each side, for each m2 and second.</summary>
        public void Flow()
        {
            double d = D[1] + Slope(D, 1) / 2, uu = U[1] + Slope(U, 1) / 2, vv = V[1] + Slope(V, 1) / 2, ww = W[1] + Slope(W, 1) / 2, p = P[1] + Slope(P, 1) / 2;
            for (int side = 0; side <= length; side++)
            {
                int r = side + 2;
                double dl = d, ul = uu, vl = vv, wl = ww, pl = p; // the high side of the cell before
                double slope = Slope(D, r) / 2, dr = D[r] - slope;
                d = D[r] + slope;
                slope = Slope(U, r) / 2; double ur = U[r] - slope; uu = U[r] + slope;
                slope = Slope(V, r) / 2; double vr = V[r] - slope; vv = V[r] + slope;
                slope = Slope(W, r) / 2; double wr = W[r] - slope; ww = W[r] + slope;
                slope = Slope(P, r) / 2; double pr = P[r] - slope; p = P[r] + slope;
                Meet(side, dl, ul, vl, wl, pl, dr, ur, vr, wr, pr);
            }
            // The rest just goes along with the mass
            for (int q = 5; q < kinds; q++)
                for (int side = 0; side <= length; side++)
                {
                    double mass = F[0][side];
                    int from = mass > 0 ? side + 1 : side + 2;
                    F[q][side] = mass * (All[q][from] + (mass > 0 ? 0.5 : -0.5) * Slope(All[q], from));
                }
        }

        /// <summary>What flows through a side, from the air on both sides of it.</summary>
        void Meet(int side, double dl, double ul, double vl, double wl, double pl, double dr, double ur, double vr, double wr, double pr)
        {
            double cl = Math.Sqrt(G * pl / dl), cr = Math.Sqrt(G * pr / dr);
            // This kind of method smooths as if everything goes as fast as sound. In a fire the wind is far slower, and its
            // small swirls would be gone. So the jump in speed counts for less, the slower the air is (Thornber and others).
            // Not at the end of the scene, because without the jump in speed a wave can't leave, and bounces back
            double z = side == 0 && leavesLow || side == length && leavesHigh ? 1 : Math.Min(1, Math.Max(Math.Sqrt(ul * ul + vl * vl + wl * wl) / cl, Math.Sqrt(ur * ur + vr * vr + wr * wr) / cr));
            (ul, ur) = Closer(ul, ur);
            (vl, vr) = Closer(vl, vr);
            (wl, wr) = Closer(wl, wr);
            (double, double) Closer(double a, double b) => ((a + b + z * (a - b)) / 2, (a + b - z * (a - b)) / 2);

            // The fastest waves to both sides, from the averages of Roe and from both sides themselves
            double rl = Math.Sqrt(dl), rr = Math.Sqrt(dr), both = 1 / (rl + rr);
            double hl = G / (G - 1) * pl / dl + (ul * ul + vl * vl + wl * wl) / 2, hr = G / (G - 1) * pr / dr + (ur * ur + vr * vr + wr * wr) / 2;
            double u = (rl * ul + rr * ur) * both, v = (rl * vl + rr * vr) * both, w = (rl * wl + rr * wr) * both, h = (rl * hl + rr * hr) * both;
            double c = Math.Sqrt((G - 1) * (h - (u * u + v * v + w * w) / 2));
            double sl = Math.Min(ul - cl, u - c), sr = Math.Max(ur + cr, u + c);
            double middle = (pr - pl + dl * ul * (sl - ul) - dr * ur * (sr - ur)) / (dl * (sl - ul) - dr * (sr - ur));

            if (middle >= 0) Side(side, dl, ul, vl, wl, pl, hl, sl, middle, sl < 0);
            else Side(side, dr, ur, vr, wr, pr, hr, sr, middle, sr > 0);
        }

        void Side(int side, double d, double u, double v, double w, double p, double h, double s, double middle, bool within)
        {
            double e = d * h - p, f0 = d * u, f1 = d * u * u + p, f2 = d * u * v, f3 = d * u * w, f4 = d * u * h;
            if (within)
            {
                double part = d * (s - u) / (s - middle);
                f0 += s * (part - d);
                f1 += s * (part * middle - d * u);
                f2 += s * (part * v - d * v);
                f3 += s * (part * w - d * w);
                f4 += s * (part * (e / d + (middle - u) * (middle + p / (d * (s - u)))) - e);
            }
            F[0][side] = f0; F[1][side] = f1; F[2][side] = f2; F[3][side] = f3; F[4][side] = f4;
        }

        /// <summary>The difference across a cell. Never so much that it passes a neighbor, or a shock would ring.</summary>
        static double Slope(double[] q, int i) => Slope(q[i] - q[i - 1], q[i + 1] - q[i]);
        public static double Slope(double a, double b)
        {
            if (a * b <= 0) return 0;
            return Math.CopySign(Math.Min(Math.Abs(a + b) / 2, 2 * Math.Min(Math.Abs(a), Math.Abs(b))), a);
        }
    }
}
