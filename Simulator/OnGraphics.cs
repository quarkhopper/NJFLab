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
    bool changed = true, ahead; // something was changed here, or the card is further than what's here
    (int X, int Y, int Z) watch;

    /// <summary>Keeps an eye on the pressure in a cell. Asking for the air itself after each step would be slow.</summary>
    public void Watch(int x, int y, int z) => watch = (x, y, z);
    /// <summary>The highest pressure (Pa) that the watched cell had at the start of any step.</summary>
    public double HighestWatched { get; private set; }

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
        public int Second, Lifts, Axis, Watch, Drops;
        public float Seconds;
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
        public readonly Graphics.List Covered, Stirs, Swirls, Books, Stats, Shade, Gain, Rays, Slots;
        public Values Values;
        public bool Shone;

        public Card(Air air)
        {
            using var file = typeof(Air).Assembly.GetManifestResourceStream("Air.hlsl")!;
            Graphics = new(new StreamReader(file).ReadToEnd());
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
            Swirls = Graphics.Make<Three>(64 * 64 * 64);
            if (air.Backscatter > 0) Graphics.Send<Three>(Swirls, MemoryMarshal.Cast<float, Three>(Detail.Swirls(air.Seed)));
            Values = new()
            {
                Wide = air.Wide, High = air.High, Deep = air.Deep, Groups = Groups, Cell = (float)air.Cell, Slow = (float)air.slow,
                LowX = (int)air.low[0], LowY = (int)air.low[1], LowZ = (int)air.low[2], HighX = (int)air.high[0], HighY = (int)air.high[1], HighZ = (int)air.high[2],
                MirrorX = air.mirror[0] ? 1 : 0, MirrorZ = air.mirror[2] ? 1 : 0, Lifts = air.Lifts ? 1 : 0,
                Heat = (float)air.Fuel!.Heat, Needs = (float)air.Fuel.Oxygen, SootBefore = (float)air.Fuel.SootBefore, SootAfter = (float)air.Fuel.SootAfter,
                SootBurns = (float)air.SootBurns, Backscatter = (float)air.Backscatter, Watch = air.Index(air.watch.X, air.watch.Y, air.watch.Z),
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
        if (Coarser > 1) throw new InvalidOperationException("The graphics card only does one size of cells for now, so 'sizes' has to be 1");
        if (Fuel == null || round || size.Any(n => n < 4) || Walls is { Fixed: false }) throw new InvalidOperationException("The graphics card only does whole scenes with fuel, and walls that stand still");
        card = new(this);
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
                for (int q = 0; q < 4; q++) b[4 * i + q] = (float)now[4 + q][i];
                c[i] = (float)now[8][i];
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
    void Home()
    {
        if (!ahead) return;
        ahead = false;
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
                for (int q = 0; q < 4; q++) now[4 + q][i] = b[4 * i + q];
                now[8][i] = c[i];
            }
        });
        TakeBooks();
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
        Glowed += Sum(rays, 0, c.Lines);
    }

    double LongestStepOnCard()
    {
        var c = card!;
        c.All("Look", c.Now, [null, null, null, null, c.Stats]);
        Span<uint> stats = stackalloc uint[8];
        c.Graphics.Fetch(c.Stats, stats);
        c.Graphics.Clear(c.Stats);
        float Value(uint bits) => BitConverter.UInt32BitsToSingle(bits);
        if (stats[4] != 0 || stats[0] == 0) throw new InvalidOperationException($"The air has no pressure left somewhere at {Dials.Text(Time)} s: the time step isn't stable");
        (wind, pressureOff) = (Math.Sqrt(Value(stats[1])), Value(stats[2]));
        HighestWatched = Math.Max(HighestWatched, Value(stats[5]));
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
        c.All("Go", [.. c.Now, c.Covered], [.. c.Next, c.Books]);
        v.Second = 1;
        c.All("Go", [.. c.Next, c.Covered], [.. c.Now, c.Books]);
        if (Backscatter > 0)
        {
            pushes ??= new Random(Seed);
            (v.WideX, v.WideY, v.WideZ, v.NarrowX, v.NarrowY, v.NarrowZ) = (pushes.Next(64), pushes.Next(64), pushes.Next(64), pushes.Next(64), pushes.Next(64), pushes.Next(64));
            (v.Turn, v.Sign) = (pushes.Next(3), pushes.Next(2) * 2 - 1);
        }
        c.All("Stir", [.. c.Now, c.Covered, c.Swirls], [.. c.Next, null, c.Stirs]);
        c.All("Burn", [.. c.Next, c.Covered, c.Stirs], [.. c.Now, c.Books]);
        Time += step;
        Steps++;
        ahead = true;
        if (Time >= nextGlow)
        {
            v.Seconds = (float)(Time - lastGlow);
            lastGlow = Time;
            c.All("Shine", [.. c.Now, c.Covered], [null, null, null, null, null, c.Shade, c.Gain]);
            for (int axis = 0; axis < 3; axis++)
            {
                v.Axis = axis;
                c.Graphics.Set(v);
                int inner = axis == 0 ? High : Wide, outer = axis == 2 ? High : Deep;
                c.Graphics.Run("Ray", [.. c.Now, c.Covered], [null, null, null, null, null, c.Shade, c.Gain, c.Rays], (inner + 7) / 8, (outer + 7) / 8);
            }
            c.All("Take", [], [null, c.Now[1], null, null, c.Stats, null, c.Gain]);
            c.Shone = true;
        }
        if (Steps % 64 == 0) TakeBooks();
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
