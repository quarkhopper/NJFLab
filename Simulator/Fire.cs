namespace NJFLab.Simulator;

/// <summary>
/// Something that burns. Heat is in J for each kg, and oxygen in kg for each kg. Soot is the part of its mass
/// that's soot before it burns, and the part that turns to soot when it burns without air to spare.
/// </summary>
public sealed record Fuel(double Heat, double Oxygen, double SootBefore, double SootAfter)
{
    /// <summary>Like petrol and jet fuel.</summary>
    public static readonly Fuel Kerosene = new(43e6, 3.4, 0, 0.08);
    /// <summary>What's left of TNT after it went off: soot and gas that still burns. All of it together gives 14.5 MJ/kg.</summary>
    public static readonly Fuel Tnt = new(14.5e6 - Bomb.EnergyPerKilo, 0.74, 0.2, 0.02);
}

/// <summary>
/// The fire. Two more things flow along with the air: how much of it came out of the bomb, and how much of that
/// can still burn. The oxygen follows from those. Soot forms where fuel burns with too little air. It keeps its heat and
/// the oxygen it needs, until it burns as well. That's off by default (SootBurns).
///
/// Fuel burns as fast as it gets mixed with air, and doesn't need a spark. Eddies do that. Those that are smaller
/// than a cell have their own store of energy (Yoshizawa). It comes from air that gets sheared and from drops that
/// fly through it, and fades to heat. They spread the fuel to the next cell, and mix it within one (Magnussen). Soot glows, and
/// takes up the glow of other soot, along lines in six directions. Hot air gets lifted by the cold air around it.
/// </summary>
public sealed partial class Air
{
    const double OxygenInAir = 0.232;
    const double Mixing = 4;            // from Magnussen: how fast eddies mix fuel and air, against how fast they fade
    const double Drags = 0.094;         // from Yoshizawa: how well small eddies pass on speed
    const double Fades = 1.048;         // and how fast they turn to heat
    const double Spreading = 2;         // they spread heat and fuel twice as well as speed
    const double Gravity = 9.81;        // m/s2
    const double Glowing = 5.670e-8;    // W/m2K4
    const double SootDensity = 1800;    // kg/m3
    const double SootShade = 1331;      // how much soot takes up, for each m and K, times the part of the room it fills

    const double SootHeat = 32.8e6;     // J/kg, what soot gives when it burns
    const double SootNeeds = 2.67;      // kg of oxygen for each kg of soot
    const double SootSize = 3e-8;       // m, how wide the small balls are that soot is made of

    readonly bool[] mirror = new bool[3];
    double[] gain = [], glow = [], shade = [], shear = [], stirs = [];
    double lastGlow, nextGlow;

    /// <summary>Fuel in kg, and heat in J, that burned.</summary>
    public double Burned { get { Home(); return burnedHere + (fine?.Burned ?? 0); } }
    double burnedHere, liftedHere, heatHere;
    public double BurnedHeat { get { Home(); return heatHere + (fine?.BurnedHeat ?? 0); } }
    /// <summary>How fast hot soot burns in air: 1 is like measured soot, and at 0 it stays forever.</summary>
    public double SootBurns { get; init; }
    /// <summary>Energy in J that left as light and heat rays.</summary>
    public double Glowed { get { Home(); return glowedHere + (fine?.Glowed ?? 0); } }
    double glowedHere;
    /// <summary>Energy in J from hot air being lifted.</summary>
    public double Lifted { get { Home(); return liftedHere + (fine?.Lifted ?? 0); } }

    /// <summary>In K. Hot air takes more energy to heat up than cold air, and that's counted here.</summary>
    double Temperature(int i)
    {
        double d = now[0][i], moving = (now[1][i] * now[1][i] + now[2][i] * now[2][i] + now[3][i] * now[3][i]) / (2 * d);
        const double Cold = 288.15, Takes = 1005, More = 0.065;
        double heat = slow * G * (now[4][i] - moving) / d - Takes * Cold;
        return heat < 0 ? Cold + heat / Takes : Cold + (Math.Sqrt(Takes * Takes + 4 * More * heat) - Takes) / (2 * More);
    }

    double Soot(int i) => Fuel == null ? 0 : now[8][i] + Fuel.SootBefore * now[6][i];

    /// <summary>Temperature (K) and soot (kg/m3) in a cell.</summary>
    public (double Temperature, double Soot) FireAt(int x, int y, int z) { Home(); return (Temperature(Index(x, y, z)), Soot(Index(x, y, z))); }

    /// <summary>Mass from the bomb in a cell, in kg/m3.</summary>
    public double FromBombAt(int x, int y, int z) { Home(); return Fuel == null ? 0 : now[5][Index(x, y, z)]; }

    /// <summary>False in scenes where up and down should be the same.</summary>
    public bool Lifts { get; init; } = true;

    /// <summary>Puts fuel (kg) in a cell, with this much energy (J) in it, apart from what it gives when it burns and from its speed.</summary>
    public void AddFuel(int x, int y, int z, double mass, double energy, Vec3 speed = default)
    {
        if (Fuel == null) throw new InvalidOperationException("This air was made without fuel");
        int i = Index(x, y, z);
        Add(x, y, z, mass, energy + mass * Vec3.Dot(speed, speed) / 2);
        now[1][i] += mass * speed.X / Room(x);
        now[2][i] += mass * speed.Y / Room(x);
        now[3][i] += mass * speed.Z / Room(x);
        now[5][i] += mass / Room(x);
        now[6][i] += mass / Room(x);
    }

    /// <summary>The fire as it's saved: only the part where there's something to see. <paramref name="zero"/> is the place that becomes 0 in x and z.</summary>
    public Volume? Picture(Vec3 zero)
    {
        Home();
        const double LeastSoot = 2e-6, LeastFog = 1e-5, LeastDust = 1e-4; // kg/m3. Even 20 m of that takes away less than about 5% of the light
        bool foggy = false, dusty = false;
        var dustIn = Dust();
        int times = fine == null ? 1 : Coarser;
        Air finest = Finest;
        int[] low = [Wide, High, Deep], top = [-1, -1, -1];
        for (int i = 0; i < count; i++)
        {
            if (Covered(i)) continue;
            bool fogHere = Humidity > 0 && FogIn(i) >= LeastFog;
            bool dustHere = dustIn != null && dustIn[i] >= LeastDust;
            if (!fogHere && !dustHere && Soot(i) < LeastSoot) continue;
            foggy |= fogHere;
            dusty |= dustHere;
            int[] at = [i % Wide, i / Wide % High, i / Wide / High];
            for (int axis = 0; axis < 3; axis++) (low[axis], top[axis]) = (Math.Min(low[axis], at[axis]), Math.Max(top[axis], at[axis]));
        }
        if (top[0] < 0) return null;
        // One empty cell around it, so it doesn't end with a hard edge
        for (int axis = 0; axis < 3; axis++) (low[axis], top[axis]) = (Math.Max(0, low[axis] - 1), Math.Min(size[axis] - 1, top[axis] + 1));
        int wide = times * (top[0] - low[0] + 1), high = times * (top[1] - low[1] + 1), deep = times * (top[2] - low[2] + 1);
        var values = new Half[2 * wide * high * deep];
        var flow = new Half[4 * wide * high * deep];
        var fog = foggy ? new Half[wide * high * deep] : null;
        var dust = dusty ? new Half[wide * high * deep] : null;
        Parallel.For(0, deep, z =>
        {
            for (int y = 0; y < high; y++)
                for (int x = 0; x < wide; x++)
                {
                    int to = 2 * (x + wide * (y + high * z));
                    if (finest.Covered(finest.Index(times * low[0] + x, times * low[1] + y, times * low[2] + z))) continue;
                    var (hot, soot) = FineFireAt(times * low[0] + x, times * low[1] + y, times * low[2] + z);
                    (values[to], values[to + 1]) = ((Half)hot, (Half)(1000 * soot));
                    if (fog != null) fog[to / 2] = (Half)(1000 * FineFogAt(times * low[0] + x, times * low[1] + y, times * low[2] + z));
                    if (dust != null) dust[to / 2] = (Half)(1000 * dustIn![Index(low[0] + x, low[1] + y, low[2] + z)]);
                    var (wind, eddies) = FineFlowAt(times * low[0] + x, times * low[1] + y, times * low[2] + z);
                    (flow[2 * to], flow[2 * to + 1], flow[2 * to + 2], flow[2 * to + 3]) = ((Half)wind.X, (Half)wind.Y, (Half)wind.Z, (Half)eddies);
                }
        });
        double[] from = [zero.X, 0, zero.Z];
        var ends = new float[6];
        for (int axis = 0; axis < 3; axis++)
            (ends[axis], ends[axis + 3]) = (this.low[axis] == Edge.Still ? (float)-from[axis] : float.NegativeInfinity, this.high[axis] == Edge.Still ? (float)(size[axis] * Cell - from[axis]) : float.PositiveInfinity);
        return new(new(low[0] * Cell - zero.X, low[1] * Cell, low[2] * Cell - zero.Z), Cell / times, wide, high, deep, values, flow, fog, dust, ends);
    }
    /// <summary>The cell at a place, or -1 if that isn't in the scene.</summary>
    internal int CellAt(Vec3 at)
    {
        int x = (int)Math.Floor(at.X / Cell), y = (int)Math.Floor(at.Y / Cell), z = (int)Math.Floor(at.Z / Cell);
        if (x < 0 || y < 0 || z < 0 || x >= Wide || y >= High || z >= Deep) return -1;
        int i = Index(x, y, z);
        return split.Length > 0 && split[i] ? count + fine!.CellAt(at) : i; // the fine ones are counted after these
    }

    /// <summary>What a drop notices of the air. Oxygen is in kg for each kg.</summary>
    internal (double Density, Vec3 Speed, double Temperature, double Oxygen) Around(int i)
    {
        if (i >= count) return fine!.Around(i - count);
        double d = now[0][i];
        return (d, new Vec3(now[1][i], now[2][i], now[3][i]) * (1 / d), Temperature(i), Math.Max(0, Oxygen(i) / d));
    }

    /// <summary>In kg/m3. What came from the bomb had none in it, and what burned took some.</summary>
    double Oxygen(int i) => OxygenInAir * (now[0][i] - now[5][i]) - Fuel!.Oxygen * (now[5][i] - now[6][i]) + SootNeeds * now[8][i];

    /// <summary>Vapor (kg) of a drop, and what it loses of its push (kg m/s) and energy (J).</summary>
    internal void Give(int i, double vapor, Vec3 push, double energy)
    {
        if (i >= count) { fine!.Give(i - count, vapor, push, energy); return; }
        double each = 1 / Room(i % Wide);
        now[0][i] += vapor * each;
        double before = Moving(i, now[0][i] - vapor * each);
        now[1][i] += push.X * each;
        now[2][i] += push.Y * each;
        now[3][i] += push.Z * each;
        // What doesn't move the air as a whole is in the wakes of the drops
        double moves = Moving(i, now[0][i]) - before, wakes = Math.Max(0, energy * each - moves);
        now[4][i] += energy * each - wakes;
        now[7][i] += wakes;
        now[5][i] += vapor * each;
        now[6][i] += vapor * each;
    }

    double Moving(int i, double density) => (now[1][i] * now[1][i] + now[2][i] * now[2][i] + now[3][i] * now[3][i]) / (2 * density);

    /// <summary>Drops go through a mirror as if they come from the other side, and stay on the ground.</summary>
    internal void Bounce(Vec3 before, ref Vec3 place, ref Vec3 speed)
    {
        if (Blocked(place) ? !Blocked(before) : !Reaches(before, place))
        {
            // It sticks to the wall, and can still slide along it
            Vec3 at = before;
            if (Blocked(at with { X = place.X })) speed = speed with { X = 0 }; else at = at with { X = place.X };
            if (Blocked(at with { Y = place.Y })) speed = speed with { Y = 0 }; else at = at with { Y = place.Y };
            if (Blocked(at with { Z = place.Z })) speed = speed with { Z = 0 }; else at = at with { Z = place.Z };
            place = at;
        }
        else if (Blocked(place))
        {
            // A wall came over it, and takes it along to the nearest open place
            double one = FineCell;
            for (int n = 1; n <= 4; n++)
                foreach (Vec3 way in new Vec3[] { new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1) })
                    if (CellAt(place + way * (n * one)) >= 0 && !Blocked(place + way * (n * one))) { (place, speed) = (place + way * (n * one), default); n = 5; break; }
        }
        if (place.X < 0 && mirror[0]) (place, speed) = (place with { X = -place.X }, speed with { X = -speed.X });
        if (place.Z < 0 && mirror[2]) (place, speed) = (place with { Z = -place.Z }, speed with { Z = -speed.Z });
        if (place.Y < 0 && low[1] == Edge.Wall) (place, speed) = (place with { Y = 0 }, default);
    }

    /// <summary>
    /// If a drop can go straight to an open place in a cell next to this one. Where two walls only touch with an edge or a corner, air can't get
    /// through, and a drop shouldn't either. So there has to be a way around through cells that share a side.
    /// </summary>
    bool Reaches(Vec3 was, Vec3 to)
    {
        if (fine == null && Walls == null || CellAt(was) == CellAt(to)) return true;
        bool x = !Blocked(was with { X = to.X }), y = !Blocked(was with { Y = to.Y }), z = !Blocked(was with { Z = to.Z });
        bool xy = !Blocked(to with { Z = was.Z }), xz = !Blocked(to with { Y = was.Y }), yz = !Blocked(to with { X = was.X });
        return x && (xy || xz) || y && (xy || yz) || z && (xz || yz);
    }

    /// <summary>Fuel that didn't burn yet, in kg.</summary>
    public double FuelLeft() => Fuel == null ? 0 : Total(6);
    /// <summary>All mass that came from the bomb, in kg.</summary>
    public double FromBomb() => Fuel == null ? 0 : Total(5);

    double Total(int what)
    {
        Home();
        return ElasticSolid.SumChunks(count, (from, to) =>
        {
            double sum = 0;
            for (int i = from; i < to; i++) if (!Skip(i)) sum += now[what][i] * Room(i % Wide);
            return sum;
        }) + (fine?.Total(what) ?? 0);
    }

    bool HasBomb(int i) => now[5][i] > 1e-9;

    /// <summary>If there's something from the bomb here or right next to it.</summary>
    bool Near(int i)
    {
        if (HasBomb(i)) return true;
        int x = i % Wide, y = i / Wide % High, z = i / Wide / High, layer = Wide * High;
        return x > 0 && HasBomb(i - 1) || x < Wide - 1 && HasBomb(i + 1) || y > 0 && HasBomb(i - Wide) || y < High - 1 && HasBomb(i + Wide)
            || z > 0 && HasBomb(i - layer) || z < Deep - 1 && HasBomb(i + layer);
    }

    /// <summary>Energy goes in to the small eddies where the air is sheared, and fades to heat. Only near what's from the bomb.</summary>
    void Stir(double step)
    {
        if (shear.Length == 0) (shear, stirs) = (new double[count + Pad], new double[count + Pad]);
        Parallel.For(0, Deep * High, row =>
        {
            if (Idle(row)) return;
            var (lo, hi) = On(row);
            for (int x = lo, i = row * Wide + lo; x < hi; x++, i++)
            {
                shear[i] = !Skip(i) && Near(i) ? Shear(x, row % High, row / High) : 0;
                stirs[i] = 0;
                double d = now[0][i], had = Math.Max(0, now[7][i] / d);
                if (Skip(i) || shear[i] == 0 && had == 0) continue;
                // Still air gets its first eddies as if they were already as strong as this shear keeps up
                double steady = Drags / Fades * Cell * Cell * shear[i] * shear[i];
                double more = Drags * Cell * Math.Sqrt(Math.Max(had, steady)) * shear[i] * shear[i] * step;
                more = Math.Min(more, 0.1 * (now[4][i] - Moving(i, d)) / d);
                double fast = Math.Sqrt(had + more);
                fast /= 1 + Fades * fast * step / (2 * Cell);
                double has = fast * fast;
                now[4][i] -= d * has - now[7][i];
                now[7][i] = d * has;
                stirs[i] = fast / Cell;
            }
        });
    }

    /// <summary>
    /// Eddies that are too small for the cells still mix what's next to each other: fuel, heat and speed. Only where
    /// there's something from the bomb, the rest of the air does fine without.
    /// </summary>
    void Mix(double step)
    {
        if (Wideable) { MixWide(step); return; }
        int[] stride = [1, Wide, Wide * High];
        ElasticSolid.SumChunks(Deep * High, (from, to) =>
        {
            Span<double> here = stackalloc double[8], there = stackalloc double[8], sum = stackalloc double[8];
            for (int row = from; row < to; row++)
                for (int x = 0, i = row * Wide; x < Wide && !Idle(row); x++, i++)
                {
                    sum.Clear();
                    if (!Skip(i) && Near(i))
                    {
                        Each(i, here);
                        for (int axis = 0; axis < 3; axis++)
                            for (int side = -1; side <= 1; side += 2)
                            {
                                int at = i / stride[axis] % size[axis] + side, other = i + side * stride[axis];
                                if (at < 0 || at >= size[axis] || Skip(other) || !HasBomb(i) && !HasBomb(other)) continue;
                                double open = Walls == null || Walls.Fixed ? 1 : 1 - Walls.Share[axis][Math.Min(i, other)];
                                if (round && axis == 0) open *= (x + (side > 0 ? 1 : 0)) / (x + 0.5);
                                double flow = open * Drags * (now[0][i] * stirs[i] + now[0][other] * stirs[other]) / 2 * step;
                                Each(other, there);
                                for (int q = 0; q < 8; q++) sum[q] += (q is < 3 or 6 ? 1 : Spreading) * flow * (there[q] - here[q]);
                            }
                    }
                    for (int q = 0; q < 8; q++) change[q + 1][i] = sum[q];
                }
            return 0;
        }, 32);
        Parallel.For(0, Deep * High * 8, part =>
        {
            int q = part % 8 + 1;
            if (Idle(part / 8)) return;
            for (int i = part / 8 * Wide; i < (part / 8 + 1) * Wide; i++) now[q][i] += change[q][i];
        });

        // For each kg: the three speeds, the energy with the work of the pressure, what's from the bomb, fuel, the eddies, and soot
        void Each(int i, Span<double> all)
        {
            double d = now[0][i], moving = (now[1][i] * now[1][i] + now[2][i] * now[2][i] + now[3][i] * now[3][i]) / (2 * d);
            (all[0], all[1], all[2]) = (now[1][i] / d, now[2][i] / d, now[3][i] / d);
            all[3] = (now[4][i] + (G - 1) * (now[4][i] - moving)) / d;
            (all[4], all[5], all[6], all[7]) = (now[5][i] / d, now[6][i] / d, now[7][i] / d, now[8][i] / d);
        }
    }

    void Burn(double step)
    {
        var (fuel, soot, heat) = (now[6], now[8], now[4]);
        var locked = new object();
        ElasticSolid.SumChunks(Deep * High, (from, to) =>
        {
            double sum = 0, warm = 0;
            for (int row = from; row < to; row++)
                for (int x = On(row).From, i = row * Wide + x; x < On(row).To; x++, i++)
                {
                    if (fuel[i] < 1e-12 && soot[i] < 1e-12 || Skip(i)) continue;
                    double oxygen = Oxygen(i), mixes = Mixing * Fades * stirs[i], gives = 0;
                    if (oxygen <= 0) continue;
                    if (fuel[i] >= 1e-12)
                    {
                        double burns = Math.Min(fuel[i], oxygen / Fuel!.Oxygen) * (1 - Math.Exp(-mixes * step));
                        // Fuel with more than enough air around it burns clean
                        double rich = Math.Min(1, fuel[i] * Fuel.Oxygen / oxygen), left = burns * Fuel.SootAfter * rich;
                        fuel[i] -= burns;
                        soot[i] += left;
                        oxygen -= burns * Fuel.Oxygen - left * SootNeeds;
                        gives = burns * Fuel.Heat - left * SootHeat;
                        sum += burns * Room(x);
                    }
                    if (SootBurns > 0 && soot[i] >= 1e-12 && oxygen > 0 && mixes > 0)
                    {
                        // It has to get mixed with air, and then the oxygen has to get in to it. The slowest one counts most
                        double hot = Temperature(i), takes = SootBurns * 6 / (SootDensity * SootSize) * SootRate(hot, oxygen / 0.032 * 8.314 * hot / 101325);
                        double burns = takes > 0 ? Math.Min(soot[i], oxygen / SootNeeds) * (1 - Math.Exp(-step / (1 / mixes + 1 / takes))) : 0;
                        soot[i] -= burns;
                        gives += burns * SootHeat;
                    }
                    heat[i] += gives / slow;
                    warm += gives * Room(x);
                }
            lock (locked) { burnedHere += sum; heatHere += warm; setAside += warm * (1 - 1 / slow); }
            return 0;
        }, 32);
    }

    /// <summary>How fast oxygen eats the surface of soot, in kg for each m2 and second (Nagle and Strickland-Constable). Pressure of the oxygen is in atm.</summary>
    static double SootRate(double hot, double oxygen)
    {
        if (hot < 800) return 0; // takes minutes, or longer
        double a = 20 * Math.Exp(-15100 / hot), b = 4.46e-3 * Math.Exp(-7640 / hot), t = 1.51e5 * Math.Exp(-48800 / hot), z = 21.3 * Math.Exp(2060 / hot);
        double part = 1 / (1 + t / (b * oxygen));
        return 120 * (part * a * oxygen / (1 + z * oxygen) + b * oxygen * (1 - part));
    }
    /// <summary>How fast the air is sheared, in 1/s. Air that's only pressed together doesn't count.</summary>
    double Shear(int x, int y, int z)
    {
        int i = Index(x, y, z);
        Vec3 dx = Change(0, x, 1, Cell), dy = Change(1, y, Wide, Cell), dz = Change(2, z, Wide * High, Cell);
        if (round) dz = new(0, 0, now[1][i] / now[0][i] / ((x + 0.5) * Cell));
        double third = (dx.X + dy.Y + dz.Z) / 3, a = dx.X - third, b = dy.Y - third, c = dz.Z - third;
        double xy = dx.Y + dy.X, yz = dy.Z + dz.Y, zx = dz.X + dx.Z;
        return Math.Sqrt(2 * (a * a + b * b + c * c) + xy * xy + yz * yz + zx * zx);

        Vec3 Change(int axis, int at, int stride, double cell)
        {
            if (size[axis] == 1) return default;
            int low = at > 0 ? i - stride : i, high = at < size[axis] - 1 ? i + stride : i;
            return (Speed(high) - Speed(low)) * (1 / (cell * ((high - low) / stride)));
        }
        Vec3 Speed(int n) => new Vec3(now[1][n], now[2][n], now[3][n]) * (1 / now[0][n]);
    }

    /// <summary>Still air carries itself, so only what's lighter or heavier than that gets pushed.</summary>
    void Lift(double step) => liftedHere += ElasticSolid.SumChunks(Deep * High, (from, to) =>
    {
        double sum = 0;
        for (int row = from; row < to; row++)
            for (int i = row * Wide + On(row).From; i < row * Wide + On(row).To; i++)
            {
                double push = (Gas.Still.Density - now[0][i]) * Gravity * step;
                if (push == 0 || Skip(i)) continue;
                double work = push * (now[2][i] + push / 2) / now[0][i];
                now[2][i] += push;
                now[4][i] += work;
                sum += work * Room(i % Wide);
            }
        return sum;
    }, 32);

    /// <summary>The cells that light goes through: twice as large as the smallest ones, also where those aren't worked out.</summary>
    Air Light => fine?.fine == null ? this : fine.Light;

    /// <summary>The cell that's worked out, here or in larger ones.</summary>
    (Air, int) Above(int i) => Active(i) ? (this, i) : coarse!.Above(coarse.Index(i % Wide / 2, i / Wide % High / 2, i / Wide / High / 2));
    /// <summary>
    /// Light and heat rays. They change much slower than the air moves, so they're only worked out again after a
    /// time in which no cell can lose more than a small part of its heat.
    /// </summary>
    void Glow(double at)
    {
        if (round || at < nextGlow) return;
        double time = at - lastGlow;
        lastGlow = at;
        if (gain.Length == 0) (gain, glow, shade) = (new double[count], new double[count], new double[count]);
        Array.Clear(gain);
        const double Cold = 288.15;
        ElasticSolid.SumChunks(count, (from, to) =>
        {
            for (int i = from; i < to; i++)
            {
                var (from1, n) = Above(i);
                double soot = Covered(i) ? 0 : from1.Soot(n), hot = soot > 1e-9 ? from1.Temperature(n) : 0;
                // Two thirds, because six directions together have to give what a small part gives to all sides
                if (split.Length > 0 && split[i]) { (shade[i], glow[i]) = ShadeOfFine(i); continue; }
                shade[i] = soot > 1e-9 ? 1 - Math.Exp(-2.0 / 3 * SootShade * soot / SootDensity * hot * Cell) : 0;
                glow[i] = soot > 1e-9 ? Glowing * (hot * hot * hot * hot - Cold * Cold * Cold * Cold) : 0;
            }
            return 0;
        });
        double away = 0;
        for (int axis = 0; axis < 3; axis++)
        {
            if (size[axis] == 1) continue;
            int length = size[axis], stride = axis == 0 ? 1 : axis == 1 ? Wide : Wide * High;
            int outer = axis == 2 ? High : Deep, inner = axis == 0 ? High : Wide;
            int outerStride = axis == 2 ? Wide : Wide * High, innerStride = axis == 0 ? Wide : 1;
            bool bounce = mirror[axis];
            away += (axis == 2 ? Cell : Depth) * Cell * ElasticSolid.SumChunks(outer * inner, (from, to) =>
            {
                double lost = 0;
                for (int line = from; line < to; line++)
                {
                    int start = line / inner * outerStride + line % inner * innerStride;
                    double ray = 0;
                    for (int c = length - 1, i = start + c * stride; c >= 0; c--, i -= stride) Pass(i, axis, ref ray, ref lost);
                    if (!bounce) { lost += ray; ray = 0; }
                    for (int c = 0, i = start; c < length; c++, i += stride) Pass(i, axis, ref ray, ref lost);
                    lost += ray;
                }
                return lost;
            }, 64);
        }
        glowedHere += away * time;
        setAside -= away * time * (1 - 1 / slow);
        double soonest = double.MaxValue;
        for (Air a = this; a.coarse != null; a = a.coarse) a.coarse.GainOfFine();
        for (Air? a = this; a != null; a = a.coarse) soonest = Math.Min(soonest, a.TakeLight(time));
        nextGlow = at + Math.Min(0.02 * soonest, 1e-3);

        void Pass(int i, int axis, ref double ray, ref double lost)
        {
            if (Covered(i)) { lost += ray; ray = 0; return; } // a wall takes it
            double takes = (ray - glow[i]) * shade[i];
            gain[i] += takes;
            ray -= takes;
            if (inWay.Length == 0 || inWay[axis][i] == 0) return;
            lost += inWay[axis][i] * ray; // small cells in it are a wall
            ray *= 1 - inWay[axis][i];
        }
    }

    /// <summary>What the light gave to the small cells counts for a large one that isn't split.</summary>
    void GainOfFine()
    {
        if (gain.Length == 0) gain = new double[count];
        ElasticSolid.SumChunks(count, (from, to) =>
        {
            for (int i = from; i < to; i++)
            {
                double sum = 0;
                for (int n = 0; n < 8; n++) sum += fine!.gain[Small(i, n)];
                gain[i] = sum / 4; // they're half as large, so for each m3 it counts double
            }
            return 0;
        });
    }

    /// <summary>Gives back how long until a cell would be cold.</summary>
    double TakeLight(double time)
    {
        double soonest = double.MaxValue;
        bool isLight = fine?.fine == null;
        var locked = new object();
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, count), () => double.MaxValue, (range, _, soon) =>
        {
            for (int i = range.Item1; i < range.Item2; i++)
            {
                if (gain[i] == 0 || !Active(i)) continue;
                if (split.Length > 0 && split[i]) { if (isLight) soon = Math.Min(soon, GiveToFine(i, time)); continue; }
                double change = gain[i] / Cell / slow;
                soon = Math.Min(soon, now[4][i] / Math.Abs(change));
                now[4][i] += change * time;
            }
            return soon;
        }, soon => { lock (locked) soonest = Math.Min(soonest, soon); });
        return soonest;
    }
}
