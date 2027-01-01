using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Eight = System.Runtime.Intrinsics.Vector512<double>;

namespace NJFLab.Simulator;

/// <summary>
/// The same flow as in Air.cs, for eight cells at once. It's only there to be fast: the laws are the same, and a test
/// compares them. It does whole scenes with any sizes of cells, and walls that stand still. Round air, thin slices and walls that
/// move go the other way.
///
/// For each side between two cells it takes two cells before it and two after it. A wall is like a mirror there. Sides that
/// don't count are made 0: those deep in air of another size, and those next to cells that are split, because the small cells
/// say what flows there.
/// </summary>
public sealed partial class Air
{
    const int Pad = 8;
    /// <summary>False works out one cell at a time, to compare.</summary>
    public bool EightAtOnce { get; init; } = true;
    bool Wideable => EightAtOnce && !round && size.All(n => n > 1) && Walls is null or { Fixed: true };
    readonly ConcurrentBag<Slab[]> slabs = [];
    // Where the cells that are on start and end in each row, and the same with the ones next to them
    int[] onFrom = [], onTo = [], touchedFrom = [], touchedTo = [];

    // The same for each eight cells in a row. Nobody has to look at the others
    bool[] eightOn = [], eightTouched = [];
    int Eights => (Wide + 7) / 8;
    bool Nothing(bool[] eights, int row, int x) => eights.Length > 0 && !eights[row * Eights + x / 8];

    /// <summary>The part of a row that's worked out here. It starts at a whole number of eights.</summary>
    (int From, int To) On(int row) => onFrom.Length == 0 ? (0, Wide) : (onFrom[row], onTo[row]);
    (int From, int To) Touched(int row) => touchedFrom.Length == 0 ? (0, Wide) : (touchedFrom[row], touchedTo[row]);

    /// <summary>One row of cells: density, speed in x, y and z, pressure, and the rest for each kg. Also used for what flows through the sides of a row.</summary>
    sealed class Slab(int wide, int kinds)
    {
        public readonly double[][] Q = [.. Enumerable.Range(0, kinds).Select(_ => new double[wide + 3 * Pad])];
        public readonly bool[] On = new bool[wide + 3 * Pad], Split = new bool[wide + 3 * Pad], Covered = new bool[wide + 3 * Pad];
        /// <summary>Which row it has now.</summary>
        public int Row = int.MinValue;
        /// <summary>Nothing flows, and what's in here is old.</summary>
        public bool Empty;
        /// <summary>It's past the edge of the scene, where waves go to and never come back from.</summary>
        public bool Leaves;
    }

    static Eight Load(double[] list, int i) => Vector512.LoadUnsafe(ref MemoryMarshal.GetArrayDataReference(list), (nuint)i);
    static void Store(Eight what, double[] list, int i) => what.StoreUnsafe(ref MemoryMarshal.GetArrayDataReference(list), (nuint)i);
    static ulong Flags(bool[] list, int i) => Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<bool, byte>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(list), i)));
    /// <summary>Eight flags as a mask for eight cells.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Eight Mask(ulong flags) => (~Vector512.Equals(Vector512.Create(flags)
        & Vector512.Create(0xFFul, 0xFF00ul, 0xFF0000ul, 0xFF000000ul, 0xFF00000000ul, 0xFF0000000000ul, 0xFF000000000000ul, 0xFF00000000000000ul), Vector512<ulong>.Zero)).AsDouble();
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Eight Pick(Eight mask, Eight yes, Eight no) => Vector512.ConditionalSelect(mask, yes, no);

    /// <summary>Half of the difference across a cell, like <see cref="Row.Slope(double, double)"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Eight HalfSlope(Eight a, Eight b)
    {
        Eight sum = a + b, sign = Vector512.Create(-0.0);
        Eight least = Vector512.MinNative(Vector512.Abs(sum) * 0.5, 2 * Vector512.MinNative(Vector512.Abs(a), Vector512.Abs(b)));
        return Vector512.GreaterThan(a * b, Eight.Zero) & ((least | (a & sign)) * 0.5);
    }

    /// <summary>
    /// Works out how fast everything changes, and gives back how much energy leaves in this time. Memory is the limit here, and not
    /// the sums. Smaller jobs that fetch each cell only once were tried, and were slower: they do too much twice at their edges.
    /// </summary>
    double FlowWide(double[][] from, double time)
    {
        var left = new double[Deep + High];
        Parallel.For(0, Deep, z => left[z] = Sweep(1, z)); // first x and y, a layer at a time
        Parallel.For(0, High, y => left[Deep + y] = Sweep(2, y)); // and then z
        return time * Cell * Cell * left.Sum();

        // Goes through the rows along y or z, and along x too the first time
        double Sweep(int axis, int other)
        {
            int length = size[axis], first = length, last = -1, lo = Wide, hi = 0;
            int RowOf(int n) => axis == 1 ? other * High + n : n * High + other;
            for (int n = 0; n < length; n++)
            {
                if (touched.Length > 0 && !touched[RowOf(n)]) continue;
                var (a, b) = Touched(RowOf(n));
                (first, last, lo, hi) = (Math.Min(first, n), n, Math.Min(lo, a), Math.Max(hi, b));
            }
            if (last < first) return 0;
            if (!slabs.TryTake(out var use)) use = [.. Enumerable.Range(0, 7).Select(_ => new Slab(Wide, kinds))];
            for (int n = 0; n < 4; n++) use[n].Row = int.MinValue;
            Slab before = use[4], after = use[5], along = use[6];
            double sum = Side(first, before);
            for (int n = first; n <= last; n++)
            {
                int row = RowOf(n);
                sum += Side(n + 1, after);
                along.Empty = axis == 2 || Idle(row);
                if (!along.Empty)
                {
                    Slab a = Get(n);
                    Ends(a);
                    Sides(a, a, a, a, -2, -1, 0, 1, 0, lo, hi + 1, along);
                    for (int q = 4; q < kinds; q += 3) sum += (hi == Wide ? along.Q[q][Pad + Wide] : 0) - (lo == 0 ? along.Q[q][Pad] : 0);
                }
                if (touched.Length == 0 || touched[row]) Change(row, along, before, after);
                (before, after) = (after, before);
            }
            slabs.Add(use);
            return sum;

            // What goes through the sides before row n. Gives back how much energy leaves the scene there
            double Side(int n, Slab into)
            {
                into.Empty = (n == 0 || Idle(RowOf(n - 1))) && (n == length || Idle(RowOf(n)));
                if (into.Empty) return 0;
                Sides(Get(n - 2), Get(n - 1), Get(n), Get(n + 1), 0, 0, 0, 0, axis, lo, hi, into);
                if (n > 0 && n < length) return 0;
                double sum = 0;
                for (int q = 4; q < kinds; q += 3) for (int x = lo; x < hi; x++) sum += into.Q[q][Pad + x];
                return n == 0 ? -sum : sum;
            }

            // A row of cells, or what's past the edge of the scene there
            Slab Get(int n)
            {
                Slab a = use[n + 4 & 3];
                if (a.Row == n) return a;
                a.Row = n;
                Edge edge = n < 0 ? low[axis] : high[axis];
                bool past = n < 0 || n >= length;
                a.Leaves = past && edge == Edge.Still;
                int row = RowOf(!past ? n : edge == Edge.Wall ? n < 0 ? -1 - n : 2 * length - 1 - n : Math.Clamp(n, 0, length - 1)), start = row * Wide;
                Array.Clear(a.On); Array.Clear(a.Split); Array.Clear(a.Covered);
                if (Walls != null) Array.Copy(Walls.Covered, start, a.Covered, Pad, Wide);
                if (!past)
                {
                    if (split.Length > 0) Array.Copy(split, start, a.Split, Pad, Wide);
                    if (off.Length == 0) Array.Fill(a.On, true, Pad, Wide);
                    else for (int x = lo; x < hi; x++) a.On[Pad + x] = !off[start + x];
                }
                else if (edge == Edge.Still)
                {
                    for (int q = 0; q < kinds; q++) Array.Fill(a.Q[q], q == 0 ? Gas.Still.Density : q == 4 ? Gas.Still.Pressure / slow : 0, Pad + lo, hi - lo);
                    return a;
                }
                Eight one = Vector512.Create(1.0), half = Vector512.Create(0.5), spring = Vector512.Create(G - 1);
                for (int x = lo; x < hi; x += 8)
                {
                    if (Nothing(eightTouched, row, x)) continue;
                    int i = start + x, to = Pad + x;
                    Eight d = Load(from[0], i), each = one / d, u = Load(from[1], i) * each, v = Load(from[2], i) * each, w = Load(from[3], i) * each;
                    Store(d, a.Q[0], to);
                    Store(u, a.Q[1], to);
                    Store(v, a.Q[2], to);
                    Store(w, a.Q[3], to);
                    Store(spring * (Load(from[4], i) - d * (u * u + v * v + w * w) * half), a.Q[4], to);
                    for (int q = 5; q < kinds; q++) Store(Load(from[q], i) * each, a.Q[q], to);
                }
                if (past && edge == Edge.Wall) for (int x = lo; x < hi; x++) a.Q[1 + axis][Pad + x] *= -1;
                return a;
            }

            // Adds up what goes through the sides of the cells in a row
            void Change(int row, Slab alongX, Slab before, Slab after)
            {
                Eight each = Vector512.Create(1 / Cell);
                for (int x = lo; x < hi; x += 8)
                {
                    if (Nothing(eightTouched, row, x)) continue;
                    int i = row * Wide + x, at = Pad + x, cells = Math.Min(8, hi - x);
                    ulong walls = 0;
                    if (Walls != null) for (int n = 0; n < cells; n++) if (Walls.Covered[i + n]) walls |= 1ul << 8 * n;
                    Eight open = Mask(walls ^ 0x0101010101010101); // a wall takes nothing
                    for (int q = 0; q < kinds; q++)
                    {
                        Eight more = Eight.Zero;
                        if (!alongX.Empty) more = Load(alongX.Q[q], at) - Load(alongX.Q[q], at + 1);
                        if (!before.Empty) more += Load(before.Q[q], at);
                        if (!after.Empty) more -= Load(after.Q[q], at);
                        more = open & (more * each);
                        double[] to = change[q];
                        if (axis == 2) more += Load(to, i);
                        if (cells == 8) Store(more, to, i);
                        else for (int n = 0; n < cells; n++) to[i + n] = more[n]; // the next row can be someone else's
                    }
                }
            }
        }
        // What's past both ends of a row
        void Ends(Slab a)
        {
            for (int n = 0; n < 2; n++)
            {
                Copy(Pad - 1 - n, low[0] == Edge.Wall ? Pad + n : Pad, low[0]);
                Copy(Pad + Wide + n, high[0] == Edge.Wall ? Pad + Wide - 1 - n : Pad + Wide - 1, high[0]);
            }
            void Copy(int to, int source, Edge edge)
            {
                a.Covered[to] = a.Covered[source];
                for (int q = 0; q < kinds; q++) a.Q[q][to] = a.Q[q][source];
                if (edge == Edge.Wall) a.Q[1][to] *= -1;
                if (edge != Edge.Still) return;
                for (int q = 0; q < kinds; q++) a.Q[q][to] = q == 0 ? Gas.Still.Density : q == 4 ? Gas.Still.Pressure / slow : 0;
            }
        }
    }
    /// <summary>What goes through the sides of a row, from the two cells before each side and the two after it.</summary>
    void Sides(Slab a, Slab b, Slab c, Slab d, int da, int db, int dc, int dd, int axis, int from, int to, Slab into)
    {
        int first = 1 + axis, second = 1 + (axis + 1) % 3, third = 1 + (axis + 2) % 3;
        double[][] F = into.Q;
        for (int x = Pad + from; x < Pad + to; x += 8)
        {
            ulong works = (Flags(b.On, x + db) | Flags(c.On, x + dc)) & ~(Flags(b.Split, x + db) | Flags(c.Split, x + dc));
            if (works == 0)
            {
                for (int q = 0; q < kinds; q++) Store(Eight.Zero, F[q], x);
                continue;
            }
            ulong wallA = Flags(a.Covered, x + da), wallB = Flags(b.Covered, x + db), wallC = Flags(c.Covered, x + dc), wallD = Flags(d.Covered, x + dd), open = works & ~(wallB | wallC);
            bool walled = (wallA | wallB | wallC | wallD) != 0;
            Eight isA = default, isB = default, isC = default, isD = default;
            if (walled) (isA, isB, isC, isD) = (Mask(wallA), Mask(wallB), Mask(wallC), Mask(wallD));
            Eight counts = Mask(open);

            Both(0, out Eight dl, out Eight dr);
            Both(first, out Eight ul, out Eight ur);
            Both(second, out Eight vl, out Eight vr);
            Both(third, out Eight wl, out Eight wr);
            Both(4, out Eight pl, out Eight pr);

            if (walled)
            {
                // Against a wall there's only pressure, and it doesn't matter what the cell in the wall gets
                ulong hits = works & (wallB ^ wallC);
                for (int n = 0; n < 8; n++)
                {
                    F[first][x + n] = 0;
                    if ((hits >> 8 * n & 1) == 0) continue;
                    bool after = (wallB >> 8 * n & 1) != 0;
                    F[first][x + n] = after ? Row.Against(dr[n], -ur[n], pr[n]) : Row.Against(dl[n], ul[n], pl[n]);
                }
            }

            // From here it's the same as in Row.Meet
            Eight half = Vector512.Create(0.5), one = Vector512.Create(1.0), g = Vector512.Create(G), heats = Vector512.Create(G / (G - 1));
            Eight eachL = one / dl, eachR = one / dr;
            Eight cl = Vector512.Sqrt(g * pl * eachL), cr = Vector512.Sqrt(g * pr * eachR);
            Eight z = Vector512.MinNative(one, Vector512.MaxNative(Vector512.Sqrt(ul * ul + vl * vl + wl * wl) / cl, Vector512.Sqrt(ur * ur + vr * vr + wr * wr) / cr));
            ulong leaves = axis > 0 && (b.Leaves || c.Leaves) ? 0x0101010101010101ul : 0;
            if (axis == 0 && x == Pad && low[0] == Edge.Still) leaves |= 1;
            if (axis == 0 && x <= Pad + Wide && Pad + Wide < x + 8 && high[0] == Edge.Still) leaves |= 1ul << 8 * (Pad + Wide - x);
            if (leaves != 0) z = Pick(Mask(leaves), one, z);
            Closer(ref ul, ref ur, z);
            Closer(ref vl, ref vr, z);
            Closer(ref wl, ref wr, z);
            Eight rl = Vector512.Sqrt(dl), rr = Vector512.Sqrt(dr), both = one / (rl + rr);
            Eight hl = heats * pl * eachL + (ul * ul + vl * vl + wl * wl) * half, hr = heats * pr * eachR + (ur * ur + vr * vr + wr * wr) * half;
            Eight u = (rl * ul + rr * ur) * both, v = (rl * vl + rr * vr) * both, w = (rl * wl + rr * wr) * both, h = (rl * hl + rr * hr) * both;
            Eight sound = Vector512.Sqrt((g - one) * (h - (u * u + v * v + w * w) * half));
            Eight sl = Vector512.MinNative(ul - cl, u - sound), sr = Vector512.MaxNative(ur + cr, u + sound);
            Eight middle = (pr - pl + dl * ul * (sl - ul) - dr * ur * (sr - ur)) / (dl * (sl - ul) - dr * (sr - ur));

            // And this is Row.Side, for the side that the air comes from
            Eight isLow = Vector512.GreaterThanOrEqual(middle, Eight.Zero);
            Eight D = Pick(isLow, dl, dr), U = Pick(isLow, ul, ur), V = Pick(isLow, vl, vr), W = Pick(isLow, wl, wr), P = Pick(isLow, pl, pr), H = Pick(isLow, hl, hr), S = Pick(isLow, sl, sr);
            Eight within = Pick(isLow, Vector512.LessThan(sl, Eight.Zero), Vector512.GreaterThan(sr, Eight.Zero));
            Eight e = D * H - P, mass = D * U, part = D * (S - U) / (S - middle), more = within & (S * (part - D));
            Eight flow = counts & (mass + more);
            Store(flow, F[0], x);
            Eight push = counts & (mass * U + P + (within & (S * (part * middle - mass))));
            Store(walled ? push + Load(F[first], x) : push, F[first], x);
            Store(counts & (mass * V + more * V), F[second], x);
            Store(counts & (mass * W + more * W), F[third], x);
            Store(counts & (mass * H + (within & (S * (part * (e / D + (middle - U) * (middle + P / (D * (S - U)))) - e)))), F[4], x);

            // The rest just goes along with the mass
            Eight goes = Vector512.GreaterThan(flow, Eight.Zero);
            for (int q = 5; q < kinds; q++)
            {
                Both(q, out Eight l, out Eight r);
                Store(counts & (flow * Pick(goes, l, r)), F[q], x);
            }

            // The values on both sides of a side, with the slopes in the cells
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            void Both(int q, out Eight l, out Eight r)
            {
                Eight A = Load(a.Q[q], x + da), B = Load(b.Q[q], x + db), C = Load(c.Q[q], x + dc), D = Load(d.Q[q], x + dd), across = C - B;
                if (!walled) { (l, r) = (B + HalfSlope(B - A, across), C - HalfSlope(across, D - C)); return; }
                Eight mirrorB = q == first ? -B : B, mirrorC = q == first ? -C : C;
                l = B + HalfSlope(B - Pick(isA, mirrorB, A), Pick(isC, mirrorB, C) - B);
                r = C - HalfSlope(C - Pick(isB, mirrorC, B), Pick(isD, mirrorC, D) - C);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void Closer(ref Eight a, ref Eight b, Eight z)
        {
            Eight sum = a + b, apart = z * (a - b), half = Vector512.Create(0.5);
            (a, b) = ((sum + apart) * half, (sum - apart) * half);
        }
    }

    /// <summary>In a wall, or worked out in cells of another size, for eight cells. Past the ends of the list it is too.</summary>
    ulong Skips(int i)
    {
        if (i >= 0 && i + 8 <= count) return (off.Length > 0 ? Flags(off, i) : 0) | (Walls != null ? Flags(Walls.Covered, i) : 0);
        ulong all = 0;
        for (int n = 0; n < 8; n++) if (i + n < 0 || i + n >= count || Skip(i + n)) all |= 1ul << 8 * n;
        return all;
    }

    /// <summary>The same as <see cref="Mix"/>, for eight cells at once.</summary>
    void MixWide(double step)
    {
        int[] stride = [1, Wide, Wide * High];
        Parallel.For(0, Deep * High, row =>
        {
            if (Idle(row)) return;
            var (lo, hi) = On(row);
            int[] at = [0, row % High, row / High];
            Span<Eight> here = stackalloc Eight[8], there = stackalloc Eight[8], sum = stackalloc Eight[8];
            Eight least = Vector512.Create(1e-9), rate = Vector512.Create(Drags * step / 2);
            for (int x = lo; x < hi; x += 8)
            {
                if (Nothing(eightOn, row, x)) continue;
                int i = row * Wide + x;
                ulong skips = Skips(i);
                sum.Clear();
                if (skips != 0x0101010101010101)
                {
                    bool ready = false;
                    Eight bomb = Vector512.GreaterThan(Load(now[5], i), least), mixes = default;
                    for (int axis = 0; axis < 3; axis++)
                        for (int side = -1; side <= 1; side += 2)
                        {
                            if (axis > 0 && (at[axis] + side < 0 || at[axis] + side >= size[axis])) continue;
                            int other = i + side * stride[axis];
                            ulong no = skips | Skips(other);
                            if (axis == 0 && side < 0 && x == 0) no |= 1;
                            if (axis == 0 && side > 0 && x + 8 >= Wide) no |= 1ul << 8 * (Wide - 1 - x);
                            if (no == 0x0101010101010101) continue;
                            Eight counts = Mask(no ^ 0x0101010101010101) & (bomb | Vector512.GreaterThan(Load(now[5], other), least));
                            if (counts.ExtractMostSignificantBits() == 0) continue;
                            if (!ready)
                            {
                                Each(i, here);
                                mixes = Load(now[0], i) * Load(stirs, i);
                                ready = true;
                            }
                            Each(other, there);
                            Eight flow = counts & (rate * (mixes + Load(now[0], other) * Load(stirs, other))), faster = Spreading * flow;
                            for (int q = 0; q < 8; q++) sum[q] += counts & ((q is < 3 or 6 ? flow : faster) * (there[q] - here[q]));
                        }
                }
                for (int q = 0; q < 8; q++)
                    if (x + 8 <= Wide) Store(sum[q], change[q + 1], i);
                    else for (int n = 0; x + n < Wide; n++) change[q + 1][i + n] = sum[q][n];
            }
        });
        Parallel.For(0, Deep * High, row =>
        {
            if (Idle(row)) return;
            var (lo, hi) = On(row);
            for (int q = 1; q < 9; q++)
            {
                double[] to = now[q], more = change[q];
                int i = row * Wide + lo, end = row * Wide + hi;
                for (; i <= end - 8; i += 8) if (!Nothing(eightOn, row, i - row * Wide)) Store(Load(to, i) + Load(more, i), to, i);
                for (; i < end; i++) to[i] += more[i];
            }
        });

        void Each(int i, Span<Eight> all)
        {
            Eight each = Vector512.Create(1.0) / Load(now[0], i), u = Load(now[1], i) * each, v = Load(now[2], i) * each, w = Load(now[3], i) * each;
            (all[0], all[1], all[2]) = (u, v, w);
            all[3] = G * each * Load(now[4], i) - (G - 1) / 2 * (u * u + v * v + w * w);
            (all[4], all[5], all[6], all[7]) = (Load(now[5], i) * each, Load(now[6], i) * each, Load(now[7], i) * each, Load(now[8], i) * each);
        }
    }

    sealed partial class Row
    {
        /// <summary>The pressure of air that hits a wall that stands still, with this speed towards it. The same as <see cref="Press"/>.</summary>
        public static double Against(double d, double hit, double p)
        {
            if (hit <= 0) return p * Math.Pow(Math.Max(0, 1 + (G - 1) / 2 * hit / Math.Sqrt(G * p / d)), 2 * G / (G - 1));
            double a = 2 / ((G + 1) * d), b = (G - 1) / (G + 1) * p, square = hit * hit;
            return p + (square + Math.Sqrt(square * square + 4 * a * square * (p + b))) / (2 * a);
        }
    }

    /// <summary>Goes a step on with how fast everything changes, or with the average of that and the first one.</summary>
    void Combine(bool second, double step) => Parallel.For(0, Deep * High, row =>
    {
        if (Idle(row)) return;
        var (from, to) = On(row);
        (from, to) = (row * Wide + from, row * Wide + to);
        Eight steps = Vector512.Create(step), half = Vector512.Create(0.5);
        for (int q = 0; q < kinds; q++)
        {
            double[] a = now[q], b = next[q], c = change[q];
            int i = from;
            if (second)
            {
                for (; i <= to - 8; i += 8) if (!Nothing(eightOn, row, i - row * Wide)) Store((Load(a, i) + Load(b, i) + steps * Load(c, i)) * half, b, i);
                for (; i < to; i++) b[i] = (a[i] + b[i] + step * c[i]) / 2;
            }
            else
            {
                for (; i <= to - 8; i += 8) if (!Nothing(eightOn, row, i - row * Wide)) Store(Load(a, i) + steps * Load(c, i), b, i);
                for (; i < to; i++) b[i] = a[i] + step * c[i];
            }
        }
    });
}
