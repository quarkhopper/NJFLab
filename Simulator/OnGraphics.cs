using System.Runtime.InteropServices;

namespace NJFLab.Simulator;

/// <summary>
/// The same air and fire on the graphics card. That has far faster memory, and memory is what the processor waits for. The sums are in
/// Air.hlsl, and this is what runs them. It counts with 7 digits instead of 16, and GraphicsTests compares the two.
///
/// The air stays on the card, and only comes back when somebody asks for it, like to save a frame. For now it's for one size
/// of cells and walls that stand still, with fuel.
/// </summary>
public sealed partial class Air
{
    /// <summary>Work it out on the graphics card.</summary>
    public bool OnGraphics { get; init; }
    Card? card;
    bool changed = true, fetching; // something was changed here, or the card's results are on their way
    volatile bool ahead; // the card is further than what's here

    /// <summary>The pressure (Pa) at a few places. In each step that's a lot faster than asking for the air itself, when that's on the card.</summary>
    public double[] PressuresAt(Vec3[] places)
    {
        if (!ahead) return [.. places.Select(PressureAt)];
        var c = card!;
        var around = places.SelectMany(p => Around(p)).ToArray();
        if (c.Places == null || c.Places.Bytes != 4 * around.Length)
        {
            c.Places?.Dispose();
            c.Pressures?.Dispose();
            (c.Places, c.Pressures) = (c.Graphics.Make<int>(around.Length), c.Graphics.Make<float>(around.Length));
        }
        c.Graphics.Send<int>(c.Places, [.. around.Select(a => a.Cell)]);
        c.Values.Places = around.Length;
        c.Graphics.Set(c.Values);
        c.Graphics.Run("Measure", [.. c.Now, c.Covered, c.Places], [null, null, null, null, c.Pressures], (around.Length + 7) / 8);
        var found = new float[around.Length];
        c.Graphics.Fetch<float>(c.Pressures!, found);
        return [.. places.Select((_, n) => Enumerable.Range(8 * n, 8).Sum(k => around[k].Part * found[k]))];
    }

    /// <summary>Everything that runs on the card.</summary>
    public static string Programs() => string.Concat(new[] { "Air.hlsl", "Pieces.hlsl", "Burning.hlsl" }.Select(name => { using var file = typeof(Air).Assembly.GetManifestResourceStream(name)!; return new StreamReader(file).ReadToEnd(); }));

    /// <summary>For walls that break, next to the air.</summary>
    public Graphics OwnCard()
    {
        if (changed) SendAir();
        return card!.Graphics;
    }
    public void Push(Pieces walls, Vec3 zero)
    {
        if (changed) SendAir();
        walls.Blow(card!.Now[0], card.Now[1], card.Covered, slow, Cell, Wide, High, Deep, zero, Time);
        if (light != null) walls.Heat(card.Now[0], card.Now[1], card.Now[2], card.Covered, light, carried?.Now);
        ahead = true;
    }

    Graphics.List? light; // what shines in to each cell, if somebody wants to know
    /// <summary>From now on it keeps how much light comes in to each cell, and what stands in it gets hot (Pieces.Kindle).</summary>
    public void KeepLight() => light ??= OwnCard().Make<uint>(3 * count);

    Graphics.List? asked, answers;
    Graphics.List Ask(int[] cells)
    {
        if (changed) SendAir();
        var c = card!;
        if (asked == null || asked.Bytes < 4 * cells.Length)
        {
            asked?.Dispose();
            answers?.Dispose();
            int room = cells.Length + cells.Length / 4 + 64;
            (asked, answers) = (c.Graphics.Make<int>(room), c.Graphics.Make<float>(5 * room));
        }
        var all = new int[asked.Bytes / 4];
        cells.CopyTo(all, 0);
        c.Graphics.Send<int>(asked, all);
        c.Values.Places = cells.Length;
        c.Graphics.Set(c.Values);
        return asked;
    }
    float[] Answers()
    {
        var all = new float[answers!.Bytes / 4];
        card!.Graphics.Fetch<float>(answers, all);
        return all;
    }

    /// <summary>Cells that each have an open one next to them.</summary>
    double OpenOnCard(List<int> cells)
    {
        var list = Ask([.. cells]);
        var c = card!;
        // First all of them get their air, and only then they count as open, so none gets it from another one that isn't ready
        c.Graphics.Run("Fill", [c.Stirs, c.Stirs, c.Stirs, c.Covered, list], [.. c.Now, null, answers], (cells.Count + 63) / 64);
        c.Graphics.Run("Free", [c.Stirs, c.Stirs, c.Stirs, c.Stirs, list], [null, null, null, null, null, c.Covered], (cells.Count + 63) / 64);
        foreach (int i in cells) Walls!.Covered[i] = false;
        ahead = true;
        return Answers().Take(cells.Count).Sum(e => (double)e) * Room(0);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Values
    {
        public int Wide, High, Deep, Groups;
        public float Cell, Step, Slow, Part;
        public int LowX, LowY, LowZ, HighX, HighY, HighZ;
        public int MirrorX, MirrorZ;
        public float Heat, Needs, SootBefore, SootAfter, SootBurns, Backscatter;
        public int WideX, WideY, WideZ, NarrowX, NarrowY, NarrowZ, Turn;
        public float Sign;
        public int Second, Lifts, Axis, Places, Drops;
        public float Seconds, Depth;
        public float Falls0, Falls1, Falls2, Falls3, Weighs0, Weighs1, Weighs2, Weighs3, Rough, Starts, Gives, Calm;
    }

    // Not tuples, because C# may put room between the values of those
    [StructLayout(LayoutKind.Sequential)] struct Two { public float A, B; }
    [StructLayout(LayoutKind.Sequential)] struct Three { public float A, B, C; }
    [StructLayout(LayoutKind.Sequential)] struct Four { public float A, B, C, D; }
    [StructLayout(LayoutKind.Sequential)] struct Gift { public float X, Y, Z, Vapor, Work; }

    /// <summary>What's on the card.</summary>
    sealed class Card
    {
        public readonly Graphics Graphics;
        public readonly int X, Y, Z, Groups, Lines; // groups of cells along each axis, and lines of light
        public readonly Graphics.List[] Now, Next;
        public readonly Graphics.List Covered, Stirs, Swirls, Books, Stats, Shade, Gain, Rays, Slots, Stirred, Awake;
        public Graphics.List? Places, Pressures;
        public Values Values;
        public bool Shone;

        public Card(Air air)
        {
            Graphics = new(Programs());
            (X, Y, Z) = ((air.Wide + 7) / 8, (air.High + 7) / 8, (air.Deep + 3) / 4);
            Groups = X * Y * Z;
            Lines = Math.Max(air.Wide * Math.Max(air.High, air.Deep), air.High * air.Deep);
            (Now, Next) = (Lists(), Lists());
            Covered = Graphics.Make<uint>(air.count);
            Stirs = Graphics.Make<float>(air.count);
            Gain = Graphics.Make<float>(air.count);
            Shade = Graphics.Make<Two>(air.count);
            Slots = Graphics.Make<uint>(air.count);
            Books = Graphics.Make<float>(5 * Groups);
            Rays = Graphics.Make<float>(2 * Lines);
            Stats = Graphics.Make<uint>(8);
            (Stirred, Awake) = (Graphics.Make<uint>(Groups), Graphics.Make<uint>(Groups));
            Swirls = Graphics.Make<Three>(64 * 64 * 64);
            if (air.Backscatter > 0) Graphics.Send<Three>(Swirls, MemoryMarshal.Cast<float, Three>(Detail.Swirls(air.Seed)));
            var fuel = air.Fuel ?? new(0, 0, 0, 0);
            Values = new()
            {
                Wide = air.Wide, High = air.High, Deep = air.Deep, Groups = Groups, Cell = (float)air.Cell, Depth = (float)air.Depth, Slow = (float)air.slow,
                LowX = (int)air.low[0], LowY = (int)air.low[1], LowZ = (int)air.low[2], HighX = (int)air.high[0], HighY = (int)air.high[1], HighZ = (int)air.high[2],
                MirrorX = air.mirror[0] ? 1 : 0, MirrorZ = air.mirror[2] ? 1 : 0, Lifts = air.Lifts ? 1 : 0,
                Heat = (float)fuel.Heat, Needs = (float)fuel.Oxygen, SootBefore = (float)fuel.SootBefore, SootAfter = (float)fuel.SootAfter,
                SootBurns = (float)air.SootBurns, Backscatter = (float)air.Backscatter, Calm = (float)air.Calm,
            };

            Graphics.List[] Lists() => [Graphics.Make<Four>(air.count), Graphics.Make<Four>(air.count), Graphics.Make<float>(air.count)];
        }

        /// <summary>Runs a program for all cells, with the values as they are now.</summary>
        public void All(string program, Graphics.List[] read, Graphics.List?[] write)
        {
            Graphics.Set(Values);
            Graphics.Run(program, read, write, X, Y, Z);
        }
    }

    void StartCard()
    {
        if (Coarser > 1) throw new InvalidOperationException("The graphics card only does one size of cells for now, so 'sizes' has to be 1, or 'graphics' 0");
        if (round || Walls is { Fixed: false }) throw new InvalidOperationException("The graphics card doesn't do round slices or walls that move yet, so 'graphics' has to be 0");
        if (size.Any(n => n is 2 or 3) || Fuel != null && size.Any(n => n == 1)) throw new InvalidOperationException("The graphics card only does fuel in a whole scene, and scenes of at least 4 cells. So 'graphics' has to be 0");
        card = new(this);
        StartCarrying(card);
    }

    /// <summary>Air that's slower than this (m/s), and hardly off in pressure, sleeps until something next to it moves. Only on the card. 0 works everything out.</summary>
    public double Calm { get; init; }

    /// <summary>Which part of the air was worked out, on average over the steps.</summary>
    public double Awake => looked == 0 ? 1 : awake / looked;
    double awake;
    int looked;
    void CountAwake()
    {
        var groups = new uint[card!.Groups];
        card.Graphics.Fetch<uint>(card.Awake, groups);
        awake += groups.Count(a => a != 0) / (double)groups.Length;
        looked++;
    }

    /// <summary>Brings the air to the card.</summary>
    void SendAir()
    {
        if (card == null) StartCard();
        var a = new float[4 * count];
        var b = new float[4 * count];
        var c = new float[count];
        var covered = new uint[count];
        Parallel.For(0, Deep, z =>
        {
            for (int i = z * Wide * High; i < (z + 1) * Wide * High; i++)
            {
                for (int q = 0; q < 4; q++) a[4 * i + q] = (float)now[q][i];
                for (int q = 4; q < Math.Min(8, kinds); q++) b[4 * i + q - 4] = (float)now[q][i];
                if (kinds > 8) c[i] = (float)now[8][i];
                covered[i] = Covered(i) ? 1u : 0;
            }
        });
        var g = card!.Graphics;
        g.Send<Four>(card.Now[0], MemoryMarshal.Cast<float, Four>(a));
        g.Send<Four>(card.Now[1], MemoryMarshal.Cast<float, Four>(b));
        g.Send<float>(card.Now[2], c);
        g.Send<uint>(card.Covered, covered);
        changed = false;
    }

    /// <summary>Gets the air back from the card, if that went on since the last time. Everything that reads the air asks this first.</summary>
    internal void Home()
    {
        if (!ahead) return;
        // Many threads can ask at once. One gets it, and the others wait until all of it is here
        lock (size)
        {
            if (!ahead || fetching) return;
            fetching = true;
            var a = new float[4 * count];
            var b = new float[4 * count];
            var c = new float[count];
            var g = card!.Graphics;
            g.Fetch(card.Now[0], MemoryMarshal.Cast<float, Four>(a.AsSpan()));
            g.Fetch(card.Now[1], MemoryMarshal.Cast<float, Four>(b.AsSpan()));
            g.Fetch<float>(card.Now[2], c);
            Parallel.For(0, Deep, z =>
            {
                for (int i = z * Wide * High; i < (z + 1) * Wide * High; i++)
                {
                    for (int q = 0; q < 4; q++) now[q][i] = a[4 * i + q];
                    for (int q = 4; q < Math.Min(8, kinds); q++) now[q][i] = b[4 * i + q - 4];
                    if (kinds > 8) now[8][i] = c[i];
                }
            });
            TakeBooks();
            (ahead, fetching) = (false, false);
        }
    }

    /// <summary>Somebody is going to change the air here, so the card needs it again.</summary>
    void Change()
    {
        Home();
        changed = true;
    }

    /// <summary>Adds up what the card kept since the last time. Often enough, because its numbers have few digits.</summary>
    void TakeBooks()
    {
        var c = card!;
        float[] books = new float[5 * c.Groups], rays = new float[2 * c.Lines];
        c.Graphics.Fetch<float>(c.Books, books);
        c.Graphics.Fetch<float>(c.Rays, rays);
        c.Graphics.Clear(c.Books);
        c.Graphics.Clear(c.Rays);
        double Sum(float[] list, int part, int length) { double sum = 0; for (int i = part * length; i < (part + 1) * length; i++) sum += list[i]; return sum; }
        leftHere += Sum(books, 0, c.Groups);
        burnedHere += Sum(books, 1, c.Groups);
        heatHere += Sum(books, 2, c.Groups);
        setAside += Sum(books, 3, c.Groups) - Sum(rays, 1, c.Lines);
        liftedHere += Sum(books, 4, c.Groups);
        glowedHere += Sum(rays, 0, c.Lines);
    }

    double LongestStepOnCard()
    {
        var c = card!;
        c.All("Look", c.Now, [null, null, null, null, c.Stats, c.Stirred]);
        if (Calm > 0) c.Graphics.Run("Wake", [c.Stirred], [c.Awake], (c.X + 7) / 8, (c.Y + 7) / 8, (c.Z + 3) / 4);
        Span<uint> stats = stackalloc uint[8];
        c.Graphics.Fetch(c.Stats, stats);
        c.Graphics.Clear(c.Stats);
        float Value(uint bits) => BitConverter.UInt32BitsToSingle(bits);
        if (stats[4] != 0 || stats[0] == 0) throw new InvalidOperationException($"The air has no pressure left somewhere at {Dials.Text(Time)} s: the time step isn't stable");
        (wind, pressureOff) = (Math.Sqrt(Value(stats[1])), Value(stats[2]));
        if (c.Shone)
        {
            nextGlow = lastGlow + Math.Min(0.02 / Math.Max(Value(stats[3]), 1e-9), 1e-3);
            c.Shone = false;
        }
        return Cell / Value(stats[0]);
    }

    void DivideOnCard(double part, double by)
    {
        var c = card!;
        c.Values.Part = (float)part;
        c.All("Divide", [c.Now[0], c.Stirs, c.Stirs, c.Covered], [null, c.Now[1], null, c.Books]); // it doesn't read the second and third
        slow = by;
        c.Values.Slow = (float)by;
    }

    void StepOnCard(double step)
    {
        var c = card!;
        ref var v = ref c.Values;
        v.Step = (float)step;
        v.Second = 0;
        c.All("Go", [.. c.Now, c.Covered, c.Awake], [.. c.Next, c.Books]);
        v.Second = 1;
        c.All("Go", [.. c.Next, c.Covered, c.Awake], [.. c.Now, c.Books]);
        if (Fuel != null) BurnOnCard(step);
        Time += step;
        Steps++;
        ahead = true;
        if (Fuel != null && Time >= nextGlow) ShineOnCard();
        if (Steps % 64 == 0) { TakeBooks(); if (Calm > 0) CountAwake(); }
    }

    void BurnOnCard(double step)
    {
        var c = card!;
        ref var v = ref c.Values;
        if (Backscatter > 0)
        {
            pushes ??= new Random(Seed);
            (v.WideX, v.WideY, v.WideZ, v.NarrowX, v.NarrowY, v.NarrowZ) = (pushes.Next(64), pushes.Next(64), pushes.Next(64), pushes.Next(64), pushes.Next(64), pushes.Next(64));
            (v.Turn, v.Sign) = (pushes.Next(3), pushes.Next(2) * 2 - 1);
        }
        Graphics.List[] dust = carried == null ? [] : [carried.Now];
        c.All("Stir", [.. c.Now, c.Covered, c.Swirls, .. dust], [.. c.Next, null, c.Stirs]);
        c.All("Burn", [.. c.Next, c.Covered, c.Stirs, .. dust], [.. c.Now, c.Books]);
        CarryOnCard();
    }

    void ShineOnCard()
    {
        var c = card!;
        ref var v = ref c.Values;
        v.Seconds = (float)(Time - lastGlow);
        lastGlow = Time;
        c.All("Shine", [.. c.Now, c.Covered], [null, null, null, null, null, c.Shade, c.Gain]);
        for (int axis = 0; axis < 3; axis++)
        {
            v.Axis = axis;
            c.Graphics.Set(v);
            int inner = axis == 0 ? High : Wide, outer = axis == 2 ? High : Deep;
            c.Graphics.Run("Ray", [.. c.Now, c.Covered], [null, null, light, null, null, c.Shade, c.Gain, c.Rays], (inner + 7) / 8, (outer + 7) / 8);
        }
        c.All("Take", [], [null, c.Now[1], null, null, c.Stats, null, c.Gain]);
        c.Shone = true;
    }

    /// <summary>A drop like it's on the card.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Drop { public float X, Y, Z, Mass, SpeedX, SpeedY, SpeedZ, Size, Drops, Fell; public int Gone, Cell; }

    /// <summary>Drops that fly on the card.</summary>
    internal sealed class DropsOnCard
    {
        readonly Air air;
        readonly Graphics.List bits, gifts, sums;
        readonly int count;

        public DropsOnCard(Air air, Drop[] drops)
        {
            if (air.card == null) air.StartCard();
            var g = air.card!.Graphics;
            (this.air, count) = (air, drops.Length);
            bits = g.Make<Drop>(count);
            gifts = g.Make<Gift>(count);
            sums = g.Make<uint>(10 * count);
            g.Send<Drop>(bits, drops);
        }

        public void Advance(double step)
        {
            if (air.changed) air.SendAir();
            var c = air.card!;
            c.Values.Drops = count;
            c.Values.Step = (float)step;
            c.Graphics.Set(c.Values);
            int groups = (count + 63) / 64;
            c.Graphics.Run("Fly", [.. c.Now, c.Covered], [null, null, null, bits, gifts, c.Slots], groups);
            c.Graphics.Run("AddUp", [], [null, null, null, bits, gifts, c.Slots, sums], groups);
            c.Graphics.Run("Give", [], [c.Now[0], c.Now[1], null, bits, null, c.Slots, sums], groups);
            air.ahead = true;
        }

        public void Fetch(Drop[] drops) => air.card!.Graphics.Fetch<Drop>(bits, drops);
    }
}
