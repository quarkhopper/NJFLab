namespace NJFLab.Simulator;

/// <summary>What's at the edge of the air: something stiff that it bounces off, or just more air.</summary>
public enum Edge { Wall, Open }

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
public sealed class Air
{
    const double G = Gas.Gamma;
    readonly int[] size;
    readonly int count;
    readonly Edge[] low, high;
    readonly bool round;
    double[][] now, next; // mass, momentum in x, y and z, and energy, all for each m3
    readonly double[][] change;

    public int Wide => size[0];
    public int High => size[1];
    public int Deep => size[2];
    public double Cell { get; }
    public double Time { get; private set; }
    public int Steps { get; private set; }
    /// <summary>Energy in J that left through open edges, and is below 0 if more came in.</summary>
    public double Left { get; private set; }

    /// <param name="round">
    /// Everything is the same all around the y axis, and x is the distance from it. One layer of cells is a
    /// whole round scene then.
    /// </param>
    public Air(int wide, int high, int deep, double cell, Edge[] low, Edge[] highEdge, bool round = false)
    {
        if (round && deep != 1) throw new ArgumentException("Round air has only one layer");
        size = [wide, high, deep];
        count = wide * high * deep;
        Cell = cell;
        (this.low, this.high, this.round) = (low, highEdge, round);
        now = Lists();
        next = Lists();
        change = Lists();
        Fill((_, _, _) => Gas.Still);

        double[][] Lists() => [.. Enumerable.Range(0, 5).Select(_ => new double[count])];
    }

    /// <summary>The middle of a cell, in m.</summary>
    public Vec3 Middle(int x, int y, int z) => new((x + 0.5) * Cell, (y + 0.5) * Cell, (z + 0.5) * Cell);
    int Index(int x, int y, int z) => x + Wide * (y + High * z);

    /// <summary>How much room there is in a cell, in m3.</summary>
    public double Room(int x) => round ? 2 * Math.PI * (x + 0.5) * Cell * Cell * Cell : Cell * Cell * Cell;

    public void Fill(Func<int, int, int, Gas> what)
    {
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
            int i = Index(x, y, z);
            double d = now[0][i];
            var v = new Vec3(now[1][i], now[2][i], now[3][i]) * (1 / d);
            return new(d, v, (G - 1) * (now[4][i] - d * Vec3.Dot(v, v) / 2));
        }
    }

    /// <summary>Puts mass (kg) and energy (J) in a cell, on top of what's there.</summary>
    public void Add(int x, int y, int z, double mass, double energy)
    {
        now[0][Index(x, y, z)] += mass / Room(x);
        now[4][Index(x, y, z)] += energy / Room(x);
    }

    /// <summary>The pressure at any place, from the cells around it.</summary>
    public double PressureAt(Vec3 place)
    {
        var (x, partX) = Between(place.X, Wide);
        var (y, partY) = Between(place.Y, High);
        var (z, partZ) = Between(place.Z, Deep);
        double sum = 0;
        for (int n = 0; n < 8; n++)
        {
            double part = ((n & 1) > 0 ? partX : 1 - partX) * ((n & 2) > 0 ? partY : 1 - partY) * ((n & 4) > 0 ? partZ : 1 - partZ);
            if (part > 0) sum += part * this[x + (n & 1), y + (n >> 1 & 1), z + (n >> 2)].Pressure;
        }
        return sum;

        (int, double) Between(double at, int cells)
        {
            double c = Math.Clamp(at / Cell - 0.5, 0, cells - 1);
            int first = Math.Min((int)c, Math.Max(cells - 2, 0));
            return (first, c - first);
        }
    }

    /// <summary>All energy in the air: in its movement, and in its heat.</summary>
    public (double Moving, double Heat) Energy()
    {
        double moving = Sum(i => (now[1][i] * now[1][i] + now[2][i] * now[2][i] + now[3][i] * now[3][i]) / (2 * now[0][i]));
        return (moving, Sum(i => now[4][i]) - moving);

        double Sum(Func<int, double> what) => ElasticSolid.SumChunks(count, (from, to) =>
        {
            double sum = 0;
            for (int i = from; i < to; i++) sum += what(i) * Room(i % Wide);
            return sum;
        });
    }

    /// <summary>The longest step that's stable, in s: nothing may cross more than one cell in it.</summary>
    double LongestStep()
    {
        var fastest = new double[Deep * High];
        Parallel.For(0, Deep * High, row =>
        {
            double most = 0;
            for (int i = row * Wide; i < (row + 1) * Wide; i++)
            {
                double d = now[0][i], u = now[1][i] / d, v = now[2][i] / d, w = now[3][i] / d;
                double pressure = (G - 1) * (now[4][i] - d * (u * u + v * v + w * w) / 2);
                if (!(pressure > 0 && d > 0)) { most = double.NaN; break; }
                double sound = Math.Sqrt(G * pressure / d), all = 0;
                if (Wide > 1) all += Math.Abs(u) + sound;
                if (High > 1) all += Math.Abs(v) + sound;
                if (Deep > 1) all += Math.Abs(w) + sound;
                most = Math.Max(most, all);
            }
            fastest[row] = most;
        });
        double fast = 0;
        foreach (double f in fastest) fast = Math.Max(fast, f); // NaN stays NaN
        if (!double.IsFinite(fast)) throw new InvalidOperationException($"The air has no pressure left somewhere at {Dials.Text(Time)} s: the time step isn't stable");
        return Cell / fast;
    }

    /// <summary>Goes on by one step, and not past <paramref name="until"/>.</summary>
    public void Advance(double stepSafety, double until)
    {
        double step = Math.Min(stepSafety * LongestStep(), until - Time);
        Left += step / 2 * Flow(now);
        Combine(false);
        Left += step / 2 * Flow(next);
        Combine(true);
        (now, next) = (next, now);
        Time += step;
        Steps++;

        void Combine(bool second) => Parallel.For(0, Deep * High * 5, part =>
        {
            int q = part % 5, from = part / 5 * Wide;
            double[] a = now[q], b = next[q], c = change[q];
            if (second) for (int i = from; i < from + Wide; i++) b[i] = (a[i] + b[i] + step * c[i]) / 2;
            else for (int i = from; i < from + Wide; i++) b[i] = a[i] + step * c[i];
        });
    }

    /// <summary>Works out how fast everything changes, and gives back how much energy leaves per second.</summary>
    double Flow(double[][] from)
    {
        foreach (var list in change) Array.Clear(list);
        double left = 0;
        for (int axis = 0; axis < 3; axis++)
            if (size[axis] > 1) left += FlowAlong(axis, from);
        return left;
    }

    double FlowAlong(int axis, double[][] from)
    {
        int length = size[axis], stride = axis == 0 ? 1 : axis == 1 ? Wide : Wide * High;
        int outer = axis == 2 ? High : Deep, inner = axis == 0 ? High : Wide;
        int outerStride = axis == 2 ? Wide : Wide * High, innerStride = axis == 0 ? Wide : 1;
        // The speed along this axis comes first, then the other two
        int first = 1 + axis, second = 1 + (axis + 1) % 3, third = 1 + (axis + 2) % 3;
        var left = new double[outer * inner];
        // Rows go in small groups, so there's enough to do at the same time when it's one flat layer
        int group = Math.Max(1, inner / 16), groups = (inner + group - 1) / group;
        Parallel.For(0, outer * groups, () => new Row(length), (job, _, row) =>
        {
            int o = job / groups;
            for (int n = job % groups * group; n < Math.Min(inner, (job % groups + 1) * group); n++)
            {
                int start = o * outerStride + n * innerStride;
                bool still = true;
                for (int c = 0, i = start; c < length; c++, i += stride)
                {
                    double d = from[0][i], u = from[first][i] / d, v = from[second][i] / d, w = from[third][i] / d;
                    row.D[c + 2] = d; row.U[c + 2] = u; row.V[c + 2] = v; row.W[c + 2] = w;
                    row.P[c + 2] = (G - 1) * (from[4][i] - d * (u * u + v * v + w * w) / 2);
                    still &= u == 0 && v == 0 && w == 0 && d == from[0][start] && from[4][i] == from[4][start];
                }
                if (still) continue; // nothing happens here, and a lot of the air is like that
                row.Edges(low[axis], high[axis]);
                row.Flow();

                bool ring = round && axis == 0;
                for (int c = 0, i = start; c < length; c++, i += stride)
                {
                    // In round air, the side that's further out is larger
                    double a = ring ? c / (c + 0.5) : 1, b = ring ? (c + 1) / (c + 0.5) : 1;
                    change[0][i] += (a * row.F[0][c] - b * row.F[0][c + 1]) / Cell;
                    change[first][i] += (a * row.F[1][c] - b * row.F[1][c + 1]) / Cell;
                    change[second][i] += (a * row.F[2][c] - b * row.F[2][c + 1]) / Cell;
                    change[third][i] += (a * row.F[3][c] - b * row.F[3][c + 1]) / Cell;
                    change[4][i] += (a * row.F[4][c] - b * row.F[4][c + 1]) / Cell;
                    if (ring) change[1][i] += row.P[c + 2] / ((c + 0.5) * Cell); // the pressure of the air next to it in the ring
                }
                double area = Cell * Cell, x0 = 1, x1 = 1;
                if (ring) (x0, x1) = (0, 2 * Math.PI * length);
                else if (round) x0 = x1 = 2 * Math.PI * (n + 0.5);
                left[o * inner + n] = area * (x1 * row.F[4][length] - x0 * row.F[4][0]);
            }
            return row;
        }, _ => { });
        double sum = 0;
        foreach (double l in left) sum += l;
        return sum;
    }

    /// <summary>One row of cells, with two more on each end for what's past the edge.</summary>
    sealed class Row(int length)
    {
        public readonly double[] D = new double[length + 4], U = new double[length + 4], V = new double[length + 4], W = new double[length + 4], P = new double[length + 4];
        public readonly double[][] F = [.. Enumerable.Range(0, 5).Select(_ => new double[length + 1])];

        public void Edges(Edge low, Edge high)
        {
            for (int n = 0; n < 2; n++)
            {
                Copy(1 - n, low == Edge.Wall ? 2 + n : 2, low);
                Copy(length + 2 + n, high == Edge.Wall ? length + 1 - n : length + 1, high);
            }

            void Copy(int to, int from, Edge edge)
            {
                D[to] = D[from]; V[to] = V[from]; W[to] = W[from]; P[to] = P[from];
                U[to] = edge == Edge.Wall ? -U[from] : U[from]; // against a wall it's like a mirror
            }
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
                double cl = Math.Sqrt(G * pl / dl), cr = Math.Sqrt(G * pr / dr);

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
        static double Slope(double[] q, int i)
        {
            double a = q[i] - q[i - 1], b = q[i + 1] - q[i];
            if (a * b <= 0) return 0;
            return Math.CopySign(Math.Min(Math.Abs(a + b) / 2, 2 * Math.Min(Math.Abs(a), Math.Abs(b))), a);
        }
    }
}
