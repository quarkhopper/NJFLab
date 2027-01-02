using System.Runtime.InteropServices;

namespace NJFLab.Simulator;

/// <summary>What a wall is made of, for walls that break. Strength is for pulling (Pa), and the crack energy is in J for each m2 of crack.</summary>
/// <param name="Thick">How thick a wall of it usually is (m). Imported models are hollow, so nothing in them says it.</param>
/// <param name="Panel">What's built from panels or frames holds together in parts about this large (m), and lets go where those are fixed to each other. 0 for what isn't.</param>
public sealed record Stuff(string Name, double Stiffness, double Density, double Strength, double CrackEnergy, double Thick, double Panel = 0)
{
    // From memory, in round numbers, for ordinary walls and not for the pure material. So brick is as weak as its mortar, a roof weighs as
    // much as its tiles and beams together, and wood is a frame with boards, that lets go at the nails. Brick, concrete and glass are set so that a
    // wall of 4 x 2.5 m and a pane of 1 x 1.25 m give way at the pressures in table 5.145 of Glasstone and Dolan (1977). Glass itself is far stronger,
    // but a real pane starts to crack at a scratch on its edge
    static readonly Stuff[] all =
    [
        new("Brick", 6e9, 1800, 0.6e6, 40, 0.25), new("Concrete", 30e9, 2400, 1e6, 100, 0.2), new("Stone", 10e9, 2200, 0.6e6, 60, 0.35), new("Plaster", 6e9, 1700, 0.4e6, 40, 0.22),
        new("Wood", 3e9, 450, 1.5e6, 2000, 0.1, 2.5), new("Roof tiles", 2e9, 900, 0.5e6, 200, 0.1, 2.5), new("Metal", 200e9, 7800, 200e6, 1e5, 0.005, 3), new("Glass", 70e9, 2500, 3e6, 8, 0.006),
    ];
    public static Stuff Of(string name) => all.FirstOrDefault(s => s.Name == name) ?? all[0];
}

/// <summary>
/// Walls of a whole building that can break. A wall is a lot of stiff pieces, and where two of them touch, four places hold them together: two
/// across the wall and two along it, so it also bends and twists. Each place stretches, lets go when it's pulled as hard as the material can take,
/// and uses up the energy of the crack while it opens (the same law as in Cracks.cs). Which ones let go follows from the forces.
///
/// The pieces themselves don't bend, and that makes it hundreds of times faster than the tetrahedra of MovingSolid. What's given up: cracks only
/// run between pieces, so none of them is smaller than that, and nothing gets crushed.
///
/// All of it runs on the graphics card, next to the air, so nothing has to go back and forth. The laws are in Pieces.hlsl, and this sets it up.
/// </summary>
public sealed class Pieces(Graphics g, double size)
{
    const double Gravity = 9.81;
    /// <summary>Nothing carries sound faster than this (m/s). Glass and steel would need far shorter steps, and it doesn't show if they're less stiff.</summary>
    const double Fastest = 2500;
    const double Damps = 0.03;  // how much of the springing fades, as a part of what stops it at once. An assumption
    static readonly double Out = 1 / Math.Sqrt(12); // two places there bend as easily as the whole section

    [StructLayout(LayoutKind.Sequential)]
    struct Values
    {
        public int Pieces, Joints, Buckets, AirWide, AirHigh, AirDeep;
        public float Large, Tick, AirSlow, AirCell, ZeroX, ZeroY, ZeroZ;
        public int Carries;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Three(Vec3 a) { public float X = (float)a.X, Y = (float)a.Y, Z = (float)a.Z; public readonly Vec3 Vec => new(X, Y, Z); }
    [StructLayout(LayoutKind.Sequential)] struct Four { public float X, Y, Z, W; }
    [StructLayout(LayoutKind.Sequential)] struct Piece { public Three Far, Rest; public Four Turn; public Three Speed, Spin; }
    [StructLayout(LayoutKind.Sequential)] struct About { public Three Place, Sunk, Normal; public float Mass, Inertia, Thick; public int Held, First, Last; }
    [StructLayout(LayoutKind.Sequential)] struct Joint { public int A, B; public Three Way, Arm, Up, Side; public float Area, Stiff, Slips, First, Last, Apart, Damp; }
    [StructLayout(LayoutKind.Sequential)] struct Crack { public Four Opened, Later; public float Energy, Faded, Holds; public int Gone; }
    [StructLayout(LayoutKind.Sequential)] struct Pulls { public Three Push, TurnA, TurnB; }
    [StructLayout(LayoutKind.Sequential)] struct Hits { public Three Push, Turn; }
    [StructLayout(LayoutKind.Sequential)] struct Spot { public int X, Y, Z; }

    readonly List<Vec3> at = [], normal = [];
    readonly List<Stuff> stuff = [];
    readonly List<double> mass = [];
    readonly List<bool> held = [];
    readonly List<Joint> joints = [];
    Vec3[] sunk = [], outside = [];
    double[] inertia = [];
    Piece[] pieces = [];
    Crack[] cracks = [];
    Values values;
    Graphics.List now = null!, info = null!, jointList = null!, crackList = null!, pulls = null!, heads = null!, nexts = null!, cellars = null!, hits = null!, touching = null!, blows = null!, totals = null!, sides = null!, leaving = null!, moves = null!;
    int steps;
    double bumped, standing;

    public int Count => at.Count;
    public double Step { get; private set; }
    public double Time { get; private set; }
    /// <summary>Where it was put, before it sank in to its own weight.</summary>
    public Vec3 Place(int n) => at[n];
    public Vec3 Normal(int n) => normal[n];
    public double Mass(int n) => mass[n];
    public double Thick(int n) => stuff[n].Thick;
    public bool Held(int n) => held[n];
    /// <summary>Materials of which the cracks take more energy than they really do, because the pieces are too large to follow them.</summary>
    public readonly HashSet<string> TooLarge = [];

    // What follows is as it was at the last Fetch
    public Vec3 At(int n) => Was(n) + Moved(n);
    /// <summary>Where it stood before anything hit it.</summary>
    public Vec3 Was(int n) => at[n] + sunk[n];
    public Vec3 Moved(int n) => pieces[n].Far.Vec + pieces[n].Rest.Vec - sunk[n];
    /// <summary>How far a piece is from where it stood.</summary>
    public double Away(int n) => Length(Moved(n));
    /// <summary>A quaternion.</summary>
    public (float X, float Y, float Z, float W) Turn(int n) => (pieces[n].Turn.X, pieces[n].Turn.Y, pieces[n].Turn.Z, pieces[n].Turn.W);

    /// <summary>In J, like all that follows.</summary>
    public double Moving => pieces.Select((p, n) => (mass[n] * Vec3.Dot(p.Speed.Vec, p.Speed.Vec) + inertia[n] * Vec3.Dot(p.Spin.Vec, p.Spin.Vec)) / 2).Sum();
    public double Cracked => cracks.Sum(c => (double)c.Energy);
    /// <summary>What the joints hold, like a spring, since it stood still.</summary>
    public double StretchedMore => cracks.Sum(c => (double)c.Holds) - standing;
    /// <summary>What springing back, bumping and rubbing took.</summary>
    public double Faded => bumped + cracks.Sum(c => (double)c.Faded);
    /// <summary>What came from falling.</summary>
    public double Fell { get; private set; }
    /// <summary>What the loads put in.</summary>
    public double Pushed { get; private set; }
    public int Broken => cracks.Count(c => c.Gone != 0);
    public int Joints => joints.Count;
    /// <summary>How much of the weight wasn't carried yet when it started, on average.</summary>
    public double Unsettled { get; private set; }

    static double Length(Vec3 a) => Math.Sqrt(Vec3.Dot(a, a));

    /// <param name="across">The way through the wall.</param>
    /// <param name="area">How much wall this piece is (m2).</param>
    public int Add(Vec3 place, Vec3 across, Stuff of, double area, bool holds)
    {
        at.Add(place);
        normal.Add(across);
        stuff.Add(of);
        mass.Add(area * of.Thick * of.Density);
        held.Add(holds);
        return at.Count - 1;
    }

    /// <summary>Two pieces next to each other.</summary>
    /// <param name="strength">How strong it is there, compared with the material, and the same for the energy that a crack takes.</param>
    public void Join(int a, int b, double strength = 1, double energy = 1)
    {
        Vec3 way = at[b] - at[a];
        double far = Length(way);
        way *= 1 / far;
        // As weak as the weakest of the two, and as thin as the thinnest. So a window lets go of the wall around it first
        Stuff one = stuff[a], two = stuff[b], weak = one.Strength < two.Strength ? one : two;
        double thick = Math.Min(one.Thick, two.Thick), stiffness = Math.Min(Math.Min(one.Stiffness, two.Stiffness), Math.Min(one.Density, two.Density) * Fastest * Fastest);
        // The thickness of the wall at this side. Where the wall goes on through this side, any way across is as good
        Vec3 through = normal[a] + normal[b] * Math.Sign(Vec3.Dot(normal[a], normal[b]) + 1e-9);
        through -= way * Vec3.Dot(through, way);
        if (Length(through) < 0.3) through = Math.Abs(way.Y) < 0.9 ? new(0, 1, 0) : new(1, 0, 0);
        through -= way * Vec3.Dot(through, way);
        through *= 1 / Length(through);
        double opening = 2 * weak.CrackEnergy * energy / (weak.Strength * strength), stiff = stiffness / far, first = weak.Strength * strength / stiff;
        if (opening < first) TooLarge.Add(weak.Name);
        joints.Add(new()
        {
            A = a, B = b, Way = new(way), Arm = new(way * (far / 2)), Up = new(through * (thick * Out)), Side = new(Vec3.Cross(way, through) * (size * Out)),
            Area = (float)(size * thick / 4), Stiff = (float)stiff, Slips = (float)(0.4 * stiff), First = (float)first, Last = (float)opening, Apart = (float)(Math.Min(size, thick) / 2),
        });
    }

    /// <summary>After this nothing can be added. It finds out how the building carries its own weight, so it stands still until something hits it.</summary>
    public void Stand()
    {
        int n = Count;
        (sunk, outside) = (new Vec3[n], new Vec3[n]);
        pieces = [.. Enumerable.Range(0, n).Select(_ => new Piece { Turn = new() { W = 1 } })];
        cracks = [.. joints.Select(_ => new Crack { Later = new() { X = 1, Y = 1, Z = 1, W = 1 } })];
        inertia = [.. Enumerable.Range(0, n).Select(i => mass[i] * (size * size + Thick(i) * Thick(i)) / 12)];
        if (n == 0) return;
        // What isn't connected to the ground stays where it is, like a lamp in a model that hangs in the air
        int[] of = Clusters();
        var stands = Enumerable.Range(0, n).Where(i => held[i]).Select(i => of[i]).ToHashSet();
        for (int i = 0; i < n; i++) if (!stands.Contains(of[i])) held[i] = true;

        // As long as a knock takes through the thinnest way, with some room
        double stiffest = 0;
        double[] gives = new double[n], rolls = new double[n];
        for (int j = 0; j < joints.Count; j++)
        {
            var b = joints[j];
            Vec3 arm = b.Arm.Vec, up = b.Up.Vec, side = b.Side.Vec;
            double k = 4 * b.Area * b.Stiff, bends = 4 * b.Area * (b.Stiff * (Vec3.Dot(up, up) + Vec3.Dot(side, side)) + b.Slips * Vec3.Dot(arm, arm));
            gives[b.A] += k; gives[b.B] += k; rolls[b.A] += bends; rolls[b.B] += bends;
            double both = held[b.A] || held[b.B] ? Math.Min(mass[b.A], mass[b.B]) : mass[b.A] * mass[b.B] / (mass[b.A] + mass[b.B]);
            b.Damp = (float)(Damps * 2 * Math.Sqrt(b.Stiff * both / (4 * b.Area)));
            joints[j] = b;
        }
        for (int i = 0; i < n; i++) stiffest = Math.Max(stiffest, Math.Max(gives[i] / mass[i], rolls[i] / inertia[i]));
        Step = stiffest == 0 ? 1e-4 : Math.Min(0.6 / Math.Sqrt(stiffest), 1e-3);

        ToCard();
        Settle();
    }

    void ToCard()
    {
        int n = Count, many = joints.Count, buckets = 64;
        while (buckets < 2 * n) buckets *= 2;
        values = new() { Pieces = n, Joints = many, Buckets = buckets, Large = (float)size, Tick = (float)Step };
        (now, info, blows, totals, hits) = (g.Make<Piece>(n), g.Make<About>(n), g.Make<Four>(n), g.Make<Three>(n), g.Make<Hits>(n));
        (jointList, crackList, pulls, touching) = (g.Make<Joint>(many), g.Make<Crack>(many), g.Make<Pulls>(many), g.Make<int>(2 * many));
        (heads, nexts, cellars, sides) = (g.Make<uint>(buckets), g.Make<uint>(n), g.Make<Spot>(n), g.Make<int>(6 * n));
        (leaving, moves) = (g.Make<uint>(1), g.Make<Two>((n + 63) / 64));
        g.Send<Piece>(now, pieces);
        SendInfo();
        if (many == 0) return;
        g.Send<Joint>(jointList, [.. joints]);
        g.Send<Crack>(crackList, cracks);
    }
    [StructLayout(LayoutKind.Sequential)] struct Two { public float X, Y; }

    void SendInfo()
    {
        // The joints of each piece, with a minus if it's the second one
        var mine = Enumerable.Range(0, Count).Select(_ => new List<int>()).ToArray();
        for (int j = 0; j < joints.Count; j++) { mine[joints[j].A].Add(j + 1); mine[joints[j].B].Add(-j - 1); }
        int first = 0;
        g.Send<About>(info, [.. mine.Select((list, i) => new About
        {
            Place = new(at[i]), Sunk = new(sunk[i]), Normal = new(normal[i]), Mass = (float)mass[i], Inertia = (float)inertia[i], Thick = (float)Thick(i), Held = held[i] ? 1 : 0, First = first, Last = first += list.Count,
        })]);
        if (joints.Count > 0) g.Send<int>(touching, [.. mine.SelectMany(l => l)]);
    }

    int Groups(int many) => (many + 63) / 64;

    /// <summary>It sinks in to its own weight. Each time it moves fastest it's halfway, so stopping there gets it to rest quickly.</summary>
    void Settle()
    {
        const int Between = 4;
        if (joints.Count > 0)
        {
            values.Carries = 1;
            g.Set(values);
            double had = 0;
            for (int s = 0; s < 30000; s += Between)
            {
                for (int k = 0; k < Between; k++) Once();
                var (moving, lacks) = Measure();
                if (moving >= had) { had = moving; continue; }
                g.Run("Stop", [], [now], Groups(Count));
                had = 0;
                if (s < 200) continue;
                // From a standstill, the speed after one step says how much of the weight isn't carried
                Once();
                (_, lacks) = Measure();
                Unsettled = lacks / held.Count(h => !h);
                if (Unsettled < 1e-3) break;
            }
            g.Run("Stop", [], [now], Groups(Count));
            g.Run("Keep", [now, info, jointList], [crackList], Groups(joints.Count));
            values.Carries = 0;
        }
        g.Clear(totals);
        Fetch();
        for (int i = 0; i < Count; i++) sunk[i] = pieces[i].Far.Vec + pieces[i].Rest.Vec;
        SendInfo();
        standing = cracks.Sum(c => (double)c.Holds);
        (Fell, Pushed, bumped) = (0, 0, 0);

        void Once()
        {
            g.Run("Pull", [now, info, jointList], [crackList, pulls], Groups(joints.Count));
            g.Run("Move", [hits, info, touching, pulls, hits, blows], [now, totals], Groups(Count)); // it doesn't read the first
        }
        (double Moving, double Lacks) Measure()
        {
            g.Run("Watch", [now, info], [moves], Groups(Count));
            var all = new Two[Groups(Count)];
            g.Fetch<Two>(moves, all);
            return (all.Sum(a => (double)a.X), all.Sum(a => (double)a.Y));
        }
    }

    /// <summary>The pushes of AddLoad, until the next time.</summary>
    public void SendLoad() => g.Send<Four>(blows, [.. outside.Select(o => new Four { X = (float)o.X, Y = (float)o.Y, Z = (float)o.Z })]);
    public void ClearLoad() => Array.Clear(outside);
    public void AddLoad(int n, Vec3 push) => outside[n] += push;

    /// <param name="open">Six for each piece: the open cell on that side, or -1. The first is -2 if the piece is out of its place.</param>
    internal void SendSides(int[] open) { if (Count > 0) g.Send<int>(sides, open); }

    /// <summary>The air pushes on it, as it is now on the card.</summary>
    /// <param name="zero">Where the middle of the scene is, from the corner of the air.</param>
    internal void Blow(Graphics.List a, Graphics.List b, double slow, double cell, int wide, int high, int deep, Vec3 zero)
    {
        if (Count == 0) return;
        (values.AirWide, values.AirHigh, values.AirDeep, values.AirSlow, values.AirCell) = (wide, high, deep, (float)slow, (float)cell);
        (values.ZeroX, values.ZeroY, values.ZeroZ) = ((float)zero.X, (float)zero.Y, (float)zero.Z);
        g.Set(values);
        g.Run("Blow", [now, info, a, b, sides], [blows], Groups(Count));
    }

    /// <summary>Goes on until this time.</summary>
    public void Advance(double until)
    {
        if (Count == 0) { Time = until; return; }
        g.Set(values);
        for (; Time < until - 1e-12; Time += Step, steps++)
        {
            // In between nothing gets further than the room there is between touching and a cell
            if (steps % 4 == 0)
            {
                g.Clear(heads);
                g.Run("Sort", [now, info], [heads, nexts, cellars], Groups(Count));
            }
            if (joints.Count > 0) g.Run("Pull", [now, info, jointList], [crackList, pulls], Groups(joints.Count));
            g.Run("Hit", [now, info, heads, nexts, cellars], [hits], Groups(Count));
            g.Run("Move", [hits, info, touching, pulls, hits, blows], [now, totals], Groups(Count)); // it doesn't read the first
            if (steps % 4096 == 4095) TakeTotals();
        }
    }

    /// <summary>If more pieces left their place than those that are known.</summary>
    internal bool SomeLeft()
    {
        if (Count == 0) return false;
        g.Set(values);
        g.Clear(leaving);
        g.Run("Leave", [now, info, sides], [leaving], Groups(Count));
        Span<uint> many = stackalloc uint[1];
        g.Fetch(leaving, many);
        return many[0] > 0;
    }

    /// <summary>Often enough, because numbers on the card have few digits.</summary>
    void TakeTotals()
    {
        var all = new Three[Count];
        g.Fetch<Three>(totals, all);
        g.Clear(totals);
        foreach (var s in all) { Fell += s.X; Pushed += s.Y; bumped += s.Z; }
    }

    /// <summary>Gets everything back from the card.</summary>
    public void Fetch()
    {
        if (Count == 0) return;
        g.Fetch<Piece>(now, pieces);
        if (joints.Count > 0) g.Fetch<Crack>(crackList, cracks);
        TakeTotals();
    }

    /// <summary>Which pieces still hang together: a number for each.</summary>
    public int[] Clusters()
    {
        var root = Enumerable.Range(0, Count).ToArray();
        int Root(int n) { while (root[n] != n) n = root[n] = root[root[n]]; return n; }
        for (int j = 0; j < joints.Count; j++) if (cracks[j].Gone == 0) root[Root(joints[j].A)] = Root(joints[j].B);
        return [.. root.Select((_, n) => Root(n))];
    }
}
