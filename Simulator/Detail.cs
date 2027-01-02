namespace NJFLab.Simulator;

/// <summary>How the second pass adds detail.</summary>
/// <param name="Finer">How many small cells go in one of the first pass, along each side.</param>
/// <param name="Strength">How hard the added swirls blow. 1 is as hard as the first pass says that the eddies are it couldn't calculate, and 0 adds none. The owner chose 10 for the look.</param>
/// <param name="Billows">How wide the largest added swirls are, in m. 0 makes them 4 cells of the first pass, about the smallest it can do itself. Where that had cells twice as large, they're twice as wide.</param>
/// <param name="Follows">In s, how fast detail fades back to what the first pass says.</param>
/// <param name="Unmixed">How much flame and clean air stay apart within a cell of the first pass. That averages them, so fire gets a skin of cold soot, about 3 cells thick at any size of cells. It goes by how steep the heat changes there: an edge that's only a few cells wide can't have been mixed yet, and a wide one is. 2 takes away most of the skin, and 0 leaves it.</param>
/// <param name="Between">In m, how wide the swirls are of a pass in between, that breaks up the large smooth shapes before the small detail comes. About as wide as those shapes. 0 leaves it out. The first pass already made swirls this wide, so these are extra, for the look.</param>
public sealed record DetailDials(int Finer = 4, double Strength = 10, double Billows = 0, double Follows = 3, double Unmixed = 0, double Between = 0, int Seed = 1);

/// <summary>
/// The second pass. The first one already knows how the fire goes, so this only has to carry its heat and soot along in
/// smaller cells, without pressure, burning or sound. Swirls that were too small for the first pass are added to
/// its wind, as strong as the eddies were there (the idea of Kim, Thuerey, James and Gross). They only push: the fire
/// rolls up in them by itself. They go along with the wind too, or the detail would stand still while the fire goes by.
///
/// For each small cell it goes back along the wind to where that bit was in the last frame. What is wider than the
/// largest swirl is kept the same as in the first pass, so the large shape stays. Where the first pass used small cells it
/// already made the wide swirls itself, and only the narrow ones are added.
/// </summary>
public sealed class Detail(DetailDials dials)
{
    /// <summary>The pass in between has the cells of the first one. In turbulence the speed of swirls goes up with the third root of how wide they are.</summary>
    Detail? between;
    bool isBetween;

    const int Tile = 64, PerSwirl = 8; // cells of the pattern of swirls, and how many of them one swirl is wide
    const int Trips = 4;               // parts that the way back is divided in
    const float Cold = 288.15f;

    /// <summary>A box of cells with some numbers in each one.</summary>
    sealed class Box(Vec3 low, double cell, int wide, int high, int deep, int kinds)
    {
        public readonly Vec3 Low = low;
        public readonly double Cell = cell;
        public readonly int Wide = wide, High = high, Deep = deep, Kinds = kinds;
        public readonly float[] All = new float[wide * high * deep * kinds];

        /// <summary>Between the middles of the cells around a place. Outside of the box it's what's at the edge.</summary>
        public void Look(double px, double py, double pz, Span<float> to)
        {
            double x = Math.Clamp((px - Low.X) / Cell - 0.5, 0, Wide - 1.001), y = Math.Clamp((py - Low.Y) / Cell - 0.5, 0, High - 1.001), z = Math.Clamp((pz - Low.Z) / Cell - 0.5, 0, Deep - 1.001);
            int i = (int)x, j = (int)y, k = (int)z, at = Kinds * (i + Wide * (j + High * k)), up = Kinds * Wide, deeper = up * High;
            float a = (float)(x - i), b = (float)(y - j), c = (float)(z - k);
            for (int q = 0; q < to.Length; q++, at++)
            {
                float low = (All[at] * (1 - a) + All[at + Kinds] * a) * (1 - b) + (All[at + up] * (1 - a) + All[at + up + Kinds] * a) * b;
                float top = (All[at + deeper] * (1 - a) + All[at + deeper + Kinds] * a) * (1 - b) + (All[at + deeper + up] * (1 - a) + All[at + deeper + up + Kinds] * a) * b;
                to[q] = low * (1 - c) + top * c;
            }
        }

        /// <summary>The same with a curve through four cells in each direction, which blurs far less. It can't get higher or lower than the cells next to the place.</summary>
        public void LookSharp(double px, double py, double pz, Span<float> to)
        {
            double x = (px - Low.X) / Cell - 0.5, y = (py - Low.Y) / Cell - 0.5, z = (pz - Low.Z) / Cell - 0.5;
            int i = (int)Math.Floor(x), j = (int)Math.Floor(y), k = (int)Math.Floor(z);
            if (i < 1 || j < 1 || k < 1 || i > Wide - 3 || j > High - 3 || k > Deep - 3) { Look(px, py, pz, to); return; }
            Span<float> wx = stackalloc float[4], wy = stackalloc float[4], wz = stackalloc float[4];
            Curve((float)(x - i), wx); Curve((float)(y - j), wy); Curve((float)(z - k), wz);
            for (int q = 0; q < to.Length; q++)
            {
                float sum = 0, least = float.MaxValue, most = float.MinValue;
                for (int c = 0; c < 4; c++)
                    for (int b = 0; b < 4; b++)
                    {
                        int at = Kinds * (i - 1 + Wide * (j - 1 + b + High * (k - 1 + c))) + q;
                        float one = All[at + Kinds], two = All[at + 2 * Kinds];
                        sum += wz[c] * wy[b] * (wx[0] * All[at] + wx[1] * one + wx[2] * two + wx[3] * All[at + 3 * Kinds]);
                        if (b is 1 or 2 && c is 1 or 2) (least, most) = (Math.Min(least, Math.Min(one, two)), Math.Max(most, Math.Max(one, two)));
                    }
                to[q] = Math.Clamp(sum, least, most);
            }
        }

        static void Curve(float t, Span<float> w)
        {
            w[0] = t * (-0.5f + t * (1 - 0.5f * t));
            w[1] = 1 + t * t * (-2.5f + 1.5f * t);
            w[2] = t * (0.5f + t * (2 - 1.5f * t));
            w[3] = t * t * (-0.5f + 0.5f * t);
        }

        /// <summary>Does something with every cell: its number, and the place of its middle.</summary>
        public void Each(Action<int, Vec3> what) => Parallel.For(0, High * Deep, row =>
        {
            for (int x = 0, i = row * Wide; x < Wide; x++, i++)
                what(i, Low + new Vec3(x + 0.5, row % High + 0.5, row / High + 0.5) * Cell);
        });

        /// <summary>The most there is around each cell, this many cells to each side.</summary>
        public Box Most(int reach)
        {
            var box = this;
            for (int axis = 0; axis < 3; axis++)
            {
                var from = box;
                var to = new Box(Low, Cell, Wide, High, Deep, Kinds);
                int length = axis == 0 ? Wide : axis == 1 ? High : Deep, cells = axis == 0 ? 1 : axis == 1 ? Wide : Wide * High;
                Parallel.For(0, Wide * High * Deep, i =>
                {
                    int at = i / cells % length;
                    for (int q = 0; q < Kinds; q++)
                    {
                        float most = 0;
                        for (int n = Math.Max(0, at - reach); n <= Math.Min(length - 1, at + reach); n++) most = Math.Max(most, from.All[Kinds * (i + (n - at) * cells) + q]);
                        to.All[Kinds * i + q] = most;
                    }
                });
                box = to;
            }
            return box;
        }

        /// <summary>The average of what's around each cell, this many cells to each side. Three times, so it's round.</summary>
        public Box Smooth(int reach)
        {
            var box = this;
            for (int n = 0; n < 3; n++)
                for (int axis = 0; axis < 3; axis++)
                {
                    var from = box;
                    var to = new Box(Low, Cell, Wide, High, Deep, Kinds);
                    int length = axis == 0 ? Wide : axis == 1 ? High : Deep, stride = Kinds * (axis == 0 ? 1 : axis == 1 ? Wide : Wide * High);
                    int inner = axis == 0 ? High : Wide, outer = axis == 2 ? High : Deep;
                    int innerStride = Kinds * (axis == 0 ? Wide : 1), outerStride = Kinds * (axis == 2 ? Wide : Wide * High);
                    Parallel.For(0, outer, o =>
                    {
                        for (int l = 0; l < inner; l++)
                            for (int q = 0; q < Kinds; q++)
                            {
                                int start = o * outerStride + l * innerStride + q;
                                double sum = 0;
                                for (int c = 0; c < Math.Min(reach, length); c++) sum += from.All[start + c * stride];
                                for (int c = 0; c < length; c++)
                                {
                                    if (c + reach < length) sum += from.All[start + (c + reach) * stride];
                                    if (c - reach - 1 >= 0) sum -= from.All[start + (c - reach - 1) * stride];
                                    to.All[start + c * stride] = (float)Math.Max(0, sum / (2 * reach + 1)); // outside of the box there's nothing
                                }
                            }
                    });
                    box = to;
                }
            return box;
        }
    }

    readonly float[] swirls = Swirls(dials.Seed);
    Frame? last;
    Box? fire, lastBase, lastWind, lastPlaces;
    readonly int[] turn = [-1, -1];
    readonly Vec3[] shift = new Vec3[2];

    /// <summary>The next frame of the first pass, in order. Gives it back in small cells.</summary>
    public Frame Next(Frame frame)
    {
        if (frame.Fire is not { } f) { (last, fire) = (null, null); return frame; }
        if (f.Flow == null) throw new InvalidOperationException("These frames don't have the wind in them. Calculate the fire again, because older runs didn't save it");
        if (dials.Between > 0)
        {
            between ??= new(dials with { Finer = 1, Billows = dials.Between, Strength = dials.Strength * Math.Cbrt(dials.Between / (4 * f.Cell)), Unmixed = 0, Between = 0, Seed = dials.Seed + 1000 }) { isBetween = true };
            frame = between.Next(frame);
            f = frame.Fire!;
        }
        if (isBetween) f = WithRoom(f, (int)Math.Round(dials.Billows / f.Cell / 2) + 2);
        // Heat above cold air and soot, and then the wind
        var given = new Box(f.Low, f.Cell, f.Wide, f.High, f.Deep, 2);
        var wind = new Box(f.Low, f.Cell, f.Wide, f.High, f.Deep, 4);
        Parallel.For(0, f.Wide * f.High * f.Deep, i =>
        {
            given.All[2 * i] = Math.Max(0, (float)f.Values[2 * i] - Cold);
            given.All[2 * i + 1] = (float)f.Values[2 * i + 1];
            for (int q = 0; q < 4; q++) wind.All[4 * i + q] = (float)f.Flow![4 * i + q];
        });
        // 0 K is a wall. Nothing comes out of it, and what's next to it doesn't count what's in it
        var walls = new bool[f.Wide * f.High * f.Deep];
        bool walled = false;
        for (int i = 0; i < walls.Length; i++) walled |= walls[i] = f.Values[2 * i] == Half.Zero;
        var now = new Box(f.Low, f.Cell / dials.Finer, f.Wide * dials.Finer, f.High * dials.Finer, f.Deep * dials.Finer, 2);
        double billows = dials.Billows > 0 ? dials.Billows : 4 * f.Cell;
        // Eight cells that are all the same were one large cell in the first pass
        var large = new Box(f.Low, f.Cell, f.Wide, f.High, f.Deep, 1);
        bool twoSizes = false;
        if (!isBetween) for (int z = 0; z + 1 < f.Deep; z += 2) for (int y = 0; y + 1 < f.High; y += 2) for (int x = 0; x + 1 < f.Wide; x += 2)
        {
            int i = x + f.Wide * (y + f.High * z);
            bool same = f.Flow![4 * i + 3] > Half.Zero;
            for (int n = 1; n < 8 && same; n++)
            {
                int j = i + (n & 1) + f.Wide * ((n >> 1 & 1) + f.High * (n >> 2));
                for (int q = 0; q < 2; q++) same &= f.Values[2 * i + q] == f.Values[2 * j + q];
                for (int q = 0; q < 4; q++) same &= f.Flow[4 * i + q] == f.Flow[4 * j + q];
            }
            if (!same) continue;
            twoSizes = true;
            for (int n = 0; n < 8; n++) large.All[i + (n & 1) + f.Wide * ((n >> 1 & 1) + f.High * (n >> 2))] = 1;
        }
        var places = new Box(f.Low, f.Cell, f.Wide, f.High, f.Deep, 6);
        // The next pass has to go along with the swirls of this one
        var flow = isBetween ? (Half[])f.Flow!.Clone() : null;

        if (fire == null || last == null) now.Each((i, at) => { if (!Wall(at)) { at = Clear(at, f.Cell); given.LookSharp(at.X, at.Y, at.Z, now.All.AsSpan(2 * i, 2)); } });
        else Carry(frame.Time, frame.Time - last.Time);
        if (fire == null) places.Each((i, at) => { for (int n = 0; n < 2; n++) Put(places, i, n, at); });
        (last, fire, lastBase, lastWind, lastPlaces) = (frame, now, given, wind, places);

        var values = new Half[now.All.Length];
        Box? hottest = dials.Unmixed > 0 ? given.Most(2) : null, edges = dials.Unmixed > 0 ? Edges() : null;
        var (old, young) = Weights(frame.Time);
        now.Each((i, at) =>
        {
            if (Wall(at)) return;
            float heat = now.All[2 * i], soot = now.All[2 * i + 1];
            if (hottest != null && heat > 0) Unmix(at, ref heat, ref soot);
            (values[2 * i], values[2 * i + 1]) = ((Half)(Cold + heat), (Half)soot);
        });
        return frame with { Fire = new(now.Low, now.Cell, now.Wide, now.High, now.Deep, values, flow, Ends: f.Ends) };

        // A cell at the edge is partly flame and partly clean air. So that part of the small cells gets all of its heat and
        // soot, and the rest nothing. Together that's as much as it was. Which ones goes along with the wind
        void Unmix(Vec3 at, ref float heat, ref float soot)
        {
            Span<float> most = stackalloc float[2], place = stackalloc float[6], edge = stackalloc float[1];
            edges!.Look(at.X, at.Y, at.Z, edge);
            float apart = edge[0];
            if (apart < 0.01f) return;
            hottest!.Look(at.X, at.Y, at.Z, most);
            float part = Math.Clamp(heat / Math.Max(most[0], 1), 0.05f, 1);
            if (part > 0.98f) return;
            places.Look(at.X, at.Y, at.Z, place);
            double chance = 0;
            for (int o = 0; o < 2; o++)
            {
                double scale = PerSwirl * (1 << o) / billows;
                chance += (Swirl(new Vec3(place[0], place[1], place[2]) * scale + shift[0]).X * old + Swirl(new Vec3(place[3], place[4], place[5]) * scale + shift[1]).X * young) * (o == 0 ? 0.8 : 0.6);
            }
            // From 0 to 1, with each as often as the others
            chance = 1 / (1 + Math.Exp(-1.7 * Math.Sqrt(3) * chance));
            double on = Math.Clamp((part - chance) / 0.15 + 0.5, 0, 1);
            heat += (float)(apart * (heat / part * on - heat));
            soot += (float)(apart * (soot / part * on - soot));
        }

        // How far flame and air are apart in each cell of the first pass, from 0 to 1. The usual estimate for what's too
        // small for the cells: it varies as much as the square of what changes from one cell to the next
        Box Edges()
        {
            var box = new Box(f.Low, f.Cell, f.Wide, f.High, f.Deep, 1);
            int[] size = [f.Wide, f.High, f.Deep], stride = [1, f.Wide, f.Wide * f.High];
            Parallel.For(0, box.All.Length, i =>
            {
                float heat = given.All[2 * i], most = hottest!.All[2 * i];
                if (walls[i] || heat <= 0 || most < 50) return;
                int reach = large.All[i] > 0 ? 2 : 1; // to the next cell, also where those are twice as large
                double varies = 0, part = heat / most;
                for (int axis = 0; axis < 3; axis++)
                {
                    int at = i / stride[axis] % size[axis];
                    double changes = (Heat(at + reach, i + reach * stride[axis], axis) - Heat(at - reach, i - reach * stride[axis], axis)) / 2 / most;
                    varies += changes * changes;
                }
                box.All[i] = (float)Math.Clamp(dials.Unmixed * varies / Math.Max(part * (1 - part), 0.05), 0, 1);
                float Heat(int at, int other, int axis) => at < 0 || at >= size[axis] || walls[other] ? heat : given.All[2 * other];
            });
            return box;
        }

        (double, double) Weights(double time)
        {
            double phase = time / (2 * dials.Follows), a = Weight(phase), b = Weight(phase + 0.5), all = Math.Sqrt(a * a + b * b);
            return (a / all, b / all);
            static double Weight(double phase) => 1 - Math.Abs(2 * (phase - Math.Floor(phase)) - 1);
        }

        void Carry(double time, double step)
        {
            // The pattern gets stretched by the wind, so it starts again now and then. There are two, and one is always strong while the other one starts
            double life = 2 * dials.Follows;
            bool[] fresh = new bool[2];
            for (int n = 0; n < 2; n++)
            {
                double phase = time / life + 0.5 * n;
                fresh[n] = (int)phase != turn[n];
                turn[n] = (int)phase;
                if (fresh[n]) { var random = new Random(dials.Seed * 7919 + 2 * turn[n] + n); shift[n] = new Vec3(random.NextDouble(), random.NextDouble(), random.NextDouble()) * 1000; }
            }
            var (first, second) = Weights(time);
            places.Each((i, at) =>
            {
                Span<float> w = stackalloc float[4], old = stackalloc float[6];
                Vec3 from = at;
                for (int n = 0; n < Trips; n++) from = Go(from, Wind(from, (n + 0.5) / Trips, w) * (step / Trips));
                lastPlaces!.Look(from.X, from.Y, from.Z, old);
                bool inside = from.X > lastPlaces.Low.X && from.Y > lastPlaces.Low.Y && from.Z > lastPlaces.Low.Z && from.X < lastPlaces.Low.X + lastPlaces.Wide * lastPlaces.Cell
                    && from.Y < lastPlaces.Low.Y + lastPlaces.High * lastPlaces.Cell && from.Z < lastPlaces.Low.Z + lastPlaces.Deep * lastPlaces.Cell;
                for (int n = 0; n < 2; n++) Put(places, i, n, fresh[n] ? at : inside ? new(old[3 * n], old[3 * n + 1], old[3 * n + 2]) : from);
            });

            // Octaves of swirls, each half as wide. In real turbulence their speed goes down with the third root of that
            // The first one is only for where the first pass had large cells
            double widest = 2 * billows;
            int octaves = Math.Max(1, (int)Math.Floor(Math.Log2(billows / (3 * now.Cell))) + 1) + 1;
            double[] inSmall = Parts(1), inLarge = Parts(0);
            double[] Parts(int from)
            {
                double[] parts = [.. Enumerable.Range(0, octaves).Select(o => o < from ? 0 : Math.Pow(0.5, (o - from) / 3.0))];
                double all = Math.Sqrt(parts.Sum(p => p * p));
                return [.. parts.Select(p => p * dials.Strength / all)];
            }
            now.Each((i, at) =>
            {
                Span<float> w = stackalloc float[4], place = stackalloc float[6], wide = stackalloc float[1];
                Vec3 from = at;
                if (Wall(at)) return;
                places.Look(at.X, at.Y, at.Z, place);
                wind.Look(at.X, at.Y, at.Z, w);
                Vec3 push = default;
                large.Look(at.X, at.Y, at.Z, wide);
                if (w[3] > 0.01f && dials.Strength > 0)
                    for (int o = wide[0] > 0 ? 0 : 1; o < octaves; o++)
                    {
                        double scale = PerSwirl * (1 << o) / widest, part = inSmall[o] + (inLarge[o] - inSmall[o]) * wide[0];
                        push += Swirl(new Vec3(place[0], place[1], place[2]) * scale + shift[0]) * (first * part);
                        push += Swirl(new Vec3(place[3], place[4], place[5]) * scale + shift[1]) * (second * part);
                    }
                push *= w[3];
                if (flow != null) (flow[4 * i], flow[4 * i + 1], flow[4 * i + 2]) = ((Half)(w[0] + push.X), (Half)(w[1] + push.Y), (Half)(w[2] + push.Z));
                for (int n = 0; n < Trips; n++) from = Go(from, (Wind(from, (n + 0.5) / Trips, w) + push) * (step / Trips));
                from = Clear(from, now.Cell);
                fire!.LookSharp(from.X, from.Y, from.Z, now.All.AsSpan(2 * i, 2));
            });

            // What's wider than the largest swirl has to stay as it was
            var mine = new Box(f.Low, f.Cell, f.Wide, f.High, f.Deep, 2);
            Parallel.For(0, mine.High * mine.Deep, row =>
            {
                int finer = dials.Finer;
                for (int x = 0; x < mine.Wide; x++)
                    for (int q = 0; q < 2; q++)
                    {
                        double sum = 0;
                        for (int c = 0; c < finer; c++) for (int b = 0; b < finer; b++) for (int a = 0; a < finer; a++)
                            sum += now.All[2 * (x * finer + a + now.Wide * (row % mine.High * finer + b + now.High * (row / mine.High * finer + c))) + q];
                        mine.All[2 * (x + row * mine.Wide) + q] = (float)(sum / (finer * finer * finer));
                    }
            });
            int reach = Math.Max(1, (int)Math.Round(billows / f.Cell / 2));
            Box wanted = given.Smooth(reach), have = mine.Smooth(reach), near = given.Most(1), around = given.Most(reach + 1);
            Box? wanted2 = twoSizes ? given.Smooth(2 * reach) : null, have2 = twoSizes ? mine.Smooth(2 * reach) : null, around2 = twoSizes ? given.Most(2 * reach + 1) : null;
            float follow = (float)(1 - Math.Exp(-step / dials.Follows));
            now.Each((i, at) =>
            {
                Span<float> want = stackalloc float[2], has = stackalloc float[2], exact = stackalloc float[2], most = stackalloc float[2], far = stackalloc float[2], part = stackalloc float[1], other = stackalloc float[2];
                if (Wall(at)) return;
                wanted.Look(at.X, at.Y, at.Z, want);
                have.Look(at.X, at.Y, at.Z, has);
                Vec3 free = Clear(at, f.Cell);
                given.Look(free.X, free.Y, free.Z, exact);
                near.Look(at.X, at.Y, at.Z, most);
                around.Look(at.X, at.Y, at.Z, far);
                large.Look(at.X, at.Y, at.Z, part);
                float amount = part[0];
                if (amount > 0)
                {
                    Toward(wanted2!, want, other);
                    Toward(have2!, has, other);
                    Toward(around2!, far, other);
                }
                void Toward(Box box, Span<float> value, Span<float> other)
                {
                    box.Look(at.X, at.Y, at.Z, other);
                    for (int q = 0; q < 2; q++) value[q] += (other[q] - value[q]) * amount;
                }
                most[1] = far[1]; // smoke may bulge out as far as a billow
                if (isBetween) most[0] = far[0]; // and here the fire too, or its large shapes stay as they were
                for (int q = 0; q < 2; q++)
                {
                    float value = now.All[2 * i + q] * Math.Clamp(want[q] / Math.Max(has[q], 1e-6f), 0.5f, 2);
                    // New fire can't come from making nothing larger. A dent that a swirl made has to stay, so only where nearly nothing is left
                    float much = Math.Max(follow, 1 - Math.Clamp(8 * has[q] / Math.Max(want[q], 1e-6f), 0, 1));
                    // It can't get hotter or blacker than the first pass is around there. A flash that's a bit too hot fills the whole picture
                    now.All[2 * i + q] = Math.Clamp(value + (exact[q] - value) * much, 0, Math.Max(0, Math.Max(most[q], exact[q])));
                }
            });
        }

        bool Wall(Vec3 at)
        {
            if (!walled) return false;
            int x = (int)Math.Floor((at.X - f.Low.X) / f.Cell), y = (int)Math.Floor((at.Y - f.Low.Y) / f.Cell), z = (int)Math.Floor((at.Z - f.Low.Z) / f.Cell);
            return x >= 0 && y >= 0 && z >= 0 && x < f.Wide && y < f.High && z < f.Deep && walls[x + f.Wide * (y + f.High * z)];
        }

        // Back along the wind, and not in to a wall
        Vec3 Go(Vec3 from, Vec3 by) => Wall(from - by) ? from : from - by;

        // Between the middle of a cell and a wall everything is like in that middle
        Vec3 Clear(Vec3 at, double cell)
        {
            if (!walled) return at;
            Vec3 a = (at - f.Low) * (1 / cell), middle = f.Low + new Vec3(Math.Floor(a.X) + 0.5, Math.Floor(a.Y) + 0.5, Math.Floor(a.Z) + 0.5) * cell;
            return new(
                Wall(middle with { X = middle.X + Math.Sign(at.X - middle.X) * cell }) ? middle.X : at.X,
                Wall(middle with { Y = middle.Y + Math.Sign(at.Y - middle.Y) * cell }) ? middle.Y : at.Y,
                Wall(middle with { Z = middle.Z + Math.Sign(at.Z - middle.Z) * cell }) ? middle.Z : at.Z);
        }

        Vec3 Wind(Vec3 at, double back, Span<float> w)
        {
            wind.Look(at.X, at.Y, at.Z, w);
            Vec3 late = new(w[0], w[1], w[2]);
            lastWind!.Look(at.X, at.Y, at.Z, w);
            return late * (1 - back) + new Vec3(w[0], w[1], w[2]) * back;
        }
    }

    /// <summary>The same fire with more cold air around it, so what gets pushed out doesn't stop at a flat side. Nothing goes below the ground.</summary>
    static Volume WithRoom(Volume f, int cells)
    {
        int under = Math.Clamp((int)Math.Round(f.Low.Y / f.Cell), 0, cells), wide = f.Wide + 2 * cells, high = f.High + under + cells, deep = f.Deep + 2 * cells;
        Half[] values = new Half[2 * wide * high * deep], flow = new Half[4 * wide * high * deep];
        Parallel.For(0, high * deep, row =>
        {
            int y = row % high - under, z = row / high - cells;
            for (int n = 0; n < wide; n++)
            {
                int x = n - cells, to = n + row * wide, from = Math.Clamp(x, 0, f.Wide - 1) + f.Wide * (Math.Clamp(y, 0, f.High - 1) + f.High * Math.Clamp(z, 0, f.Deep - 1));
                bool inside = x >= 0 && y >= 0 && z >= 0 && x < f.Wide && y < f.High && z < f.Deep;
                (values[2 * to], values[2 * to + 1]) = inside ? (f.Values[2 * from], f.Values[2 * from + 1]) : ((Half)Cold, Half.Zero);
                for (int q = 0; q < 4; q++) flow[4 * to + q] = f.Flow![4 * from + q];
            }
        });
        return new(f.Low - new Vec3(cells, under, cells) * f.Cell, f.Cell, wide, high, deep, values, flow);
    }

    static void Put(Box box, int i, int n, Vec3 at) => (box.All[6 * i + 3 * n], box.All[6 * i + 3 * n + 1], box.All[6 * i + 3 * n + 2]) = ((float)at.X, (float)at.Y, (float)at.Z);

    Vec3 Swirl(Vec3 at)
    {
        int i = (int)Math.Floor(at.X), j = (int)Math.Floor(at.Y), k = (int)Math.Floor(at.Z);
        float a = (float)(at.X - i), b = (float)(at.Y - j), c = (float)(at.Z - k), x = 0, y = 0, z = 0;
        for (int n = 0; n < 8; n++)
        {
            float part = ((n & 1) > 0 ? a : 1 - a) * ((n & 2) > 0 ? b : 1 - b) * ((n & 4) > 0 ? c : 1 - c);
            int p = 3 * ((i + (n & 1) & Tile - 1) + Tile * ((j + (n >> 1 & 1) & Tile - 1) + Tile * (k + (n >> 2) & Tile - 1)));
            x += part * swirls[p]; y += part * swirls[p + 1]; z += part * swirls[p + 2];
        }
        return new(x, y, z);
    }

    /// <summary>A block of swirls that fits to itself on all sides. They only turn and never press, because they're the curl of something random. Together they're 1 m/s.</summary>
    internal static float[] Swirls(int seed)
    {
        const int Random = 2 * Tile / PerSwirl;
        var random = new Random(seed);
        var dots = Enumerable.Range(0, 3 * Random * Random * Random).Select(_ => 2 * random.NextDouble() - 1).ToArray();
        var turns = new double[3 * Tile * Tile * Tile];
        double[,] weights = new double[Tile, 4];
        for (int n = 0; n < Tile; n++)
        {
            double t = (double)n * Random / Tile % 1;
            (weights[n, 0], weights[n, 1], weights[n, 2], weights[n, 3]) = ((1 - t) * (1 - t) * (1 - t) / 6, (4 - 6 * t * t + 3 * t * t * t) / 6, (1 + 3 * t + 3 * t * t - 3 * t * t * t) / 6, t * t * t / 6);
        }
        Parallel.For(0, Tile, z =>
        {
            for (int y = 0; y < Tile; y++) for (int x = 0; x < Tile; x++) for (int n = 0; n < 64; n++)
            {
                double part = weights[x, n & 3] * weights[y, n >> 2 & 3] * weights[z, n >> 4];
                int from = (x * Random / Tile + (n & 3)) % Random + Random * ((y * Random / Tile + (n >> 2 & 3)) % Random + Random * ((z * Random / Tile + (n >> 4)) % Random));
                for (int q = 0; q < 3; q++) turns[3 * (x + Tile * (y + Tile * z)) + q] += part * dots[3 * from + q];
            }
        });
        var all = new float[turns.Length];
        double sum = 0;
        for (int z = 0; z < Tile; z++) for (int y = 0; y < Tile; y++) for (int x = 0; x < Tile; x++)
        {
            double D(int q, int dx, int dy, int dz) => At(q, x + dx, y + dy, z + dz) - At(q, x - dx, y - dy, z - dz);
            double u = D(2, 0, 1, 0) - D(1, 0, 0, 1), v = D(0, 0, 0, 1) - D(2, 1, 0, 0), w = D(1, 1, 0, 0) - D(0, 0, 1, 0);
            int i = 3 * (x + Tile * (y + Tile * z));
            (all[i], all[i + 1], all[i + 2]) = ((float)u, (float)v, (float)w);
            sum += u * u + v * v + w * w;
        }
        float one = (float)(1 / Math.Sqrt(sum / (Tile * Tile * Tile)));
        for (int i = 0; i < all.Length; i++) all[i] *= one;
        return all;
        double At(int q, int x, int y, int z) => turns[3 * ((x & Tile - 1) + Tile * ((y & Tile - 1) + Tile * (z & Tile - 1))) + q];
    }
}
