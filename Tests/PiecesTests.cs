using NJFLab.Simulator;
using Xunit;

namespace NJFLab.Tests;

/// <summary>Walls of stiff pieces against known answers.</summary>
public class PiecesTests
{
    static readonly Graphics Card = new(Air.Programs());
    static void Go(Pieces p, double until)
    {
        p.SendLoad();
        p.Advance(until);
        p.Fetch();
    }
    static readonly Stuff Wall = new("Test", 6e9, 1800, 0.4e6, 40, 0.25);

    /// <summary>A strip of wall that lies flat, held on one side.</summary>
    static Pieces Strip(double size, int length, int wide, Stuff of, bool bothEnds = false, double high = 10)
    {
        var p = new Pieces(Card, size);
        for (int z = 0; z < wide; z++)
            for (int x = 0; x < length; x++) p.Add(new(x * size, high, z * size), new(0, 1, 0), of, size * size, x == 0 || bothEnds && x == length - 1);
        for (int z = 0; z < wide; z++)
            for (int x = 0; x < length; x++)
            {
                if (x < length - 1) p.Join(x + length * z, x + 1 + length * z);
                if (z < wide - 1) p.Join(x + length * z, x + length * (z + 1));
            }
        return p;
    }

    /// <summary>It sinks by w L^4 / 8 E I under its own weight.</summary>
    [Theory, InlineData(0.25, 13, 0.1), InlineData(0.125, 25, 0.06)]
    public void BendsAsMuchAsABeam(double size, int count, double off)
    {
        var strong = Wall with { Strength = 1e12 };
        var p = Strip(size, count, 1, strong);
        p.Stand();
        // The first piece is held in its middle, and the last half sticks out
        double length = (count - 1) * size, weight = 1800 * 0.25 * size * 9.81, bends = 6e9 * size * Math.Pow(0.25, 3) / 12, exact = weight * Math.Pow(length, 4) / (8 * bends);
        Assert.InRange((10 - p.Was(count - 1).Y) / exact, 1 - off, 1 + 3 * off);
    }

    /// <summary>It breaks at its strength, and takes the energy of one crack.</summary>
    [Theory, InlineData(0.25), InlineData(0.125)]
    public void BreaksAtItsStrength(double size)
    {
        // It hangs straight down, so its weight only pulls and doesn't bend it
        int count = (int)(1 / size) + 1;
        var p = new Pieces(Card, size);
        for (int n = 0; n < count; n++) p.Add(new(0, 10 - n * size, 0), new(0, 0, 1), Wall, size * size, n == 0);
        for (int n = 1; n < count; n++) p.Join(n - 1, n);
        p.Stand();
        double area = size * 0.25, highest = 0;
        // Pulled harder and harder, slowly enough that it's the same everywhere
        for (double pull = 0; p.Broken == 0 && pull < 1e6; pull += 1e3)
        {
            p.ClearLoad();
            p.AddLoad(count - 1, new(0, -pull * area, 0));
            Go(p, p.Time + 2e-4);
            highest = pull;
        }
        Assert.InRange(highest + 1800 * 9.81, 0.38e6, 0.44e6);
        Assert.Equal(1, p.Broken);
        Assert.InRange(p.Cracked, 0.9 * 40 * area, 1.6 * 40 * area);
    }

    /// <summary>What carries itself stands still, and what's thrown around keeps its energy.</summary>
    [Theory, InlineData(5e4), InlineData(1e5), InlineData(2e5), InlineData(1e6)]
    public void EnergyAddsUp(double blast)
    {
        var p = Strip(0.25, 17, 9, Wall, bothEnds: true, high: 3);
        p.Stand();
        Assert.InRange(p.Unsettled, 0, 0.01);
        Go(p, 0.05);
        Assert.Equal(0, p.Broken);
        Assert.All(Enumerable.Range(0, p.Count), n => Assert.InRange(p.Away(n), 0, 1e-4));
        // A blast of 5 ms from below
        for (int n = 0; n < p.Count; n++) p.AddLoad(n, new(0, blast * 0.0625, 0));
        Go(p, p.Time + 0.005);
        p.ClearLoad();
        Check(0.02);
        Go(p, 3);
        Check(0.02);
        Assert.True(p.Broken > 50);
        // By now it lies on the ground, and doesn't go through it
        for (int n = 0; n < p.Count; n++) if (!p.Held(n)) Assert.True(p.At(n).Y > -0.02);

        void Check(double off)
        {
            double went = p.Pushed + p.Fell, has = p.Moving + p.StretchedMore + p.Cracked + p.Faded;
            Assert.InRange(has / went, 1 - off, 1 + off);
        }
    }

    /// <summary>The same wall with pieces half as large breaks at about the same push.</summary>
    [Fact]
    public void HardlyDependsOnTheSize()
    {
        double Breaks(double size)
        {
            int across = (int)Math.Round(3 / size) + 1;
            double low = 1e3, high = 2e5;
            for (int n = 0; n < 7; n++)
            {
                double push = Math.Sqrt(low * high);
                var p = Strip(size, across, across, Wall, bothEnds: true, high: 20);
                p.Stand();
                for (int i = 0; i < p.Count; i++) p.AddLoad(i, new(0, push * size * size, 0));
                Go(p, 0.1);
                if (p.Away(across / 2 + across * (across / 2)) > 0.1) high = push; else low = push;
            }
            return Math.Sqrt(low * high);
        }
        double coarse = Breaks(0.5), fine = Breaks(0.25);
        Assert.InRange(coarse / fine, 0.6, 1.7);
    }

    /// <summary>
    /// A wall of 4 x 2.5 m or a pane of 1 x 1.25 m, held all around, gives way at the pressure of table 5.145 in Glasstone and Dolan (1977): 0.5 to 1 psi
    /// for windows, 3 to 10 for brick and 1.5 to 5.5 for concrete without steel. That's the pressure beside the blast, and a wall that faces it gets twice as much.
    /// </summary>
    [Theory, InlineData("Glass", 1, 1.25, 0.5, 1.1), InlineData("Brick", 4, 2.5, 3, 10), InlineData("Concrete", 4, 2.5, 1.5, 5.5)]
    public void GivesWayAtMeasuredPressures(string name, double wide, double high, double least, double most)
    {
        bool Gone(double psi)
        {
            var p = new Pieces(Card, 0.25);
            int w = (int)(wide / 0.25) + 1, h = (int)(high / 0.25) + 1;
            for (int n = 0; n < w * h; n++) p.Add(new(n % w * 0.25, 1 + n / w * 0.25, 0), new(0, 0, 1), Stuff.Of(name), 0.0625, n % w == 0 || n % w == w - 1 || n < w || n >= w * h - w);
            for (int n = 0; n < w * h; n++)
            {
                if (n % w < w - 1) p.Join(n, n + 1);
                if (n + w < w * h) p.Join(n, n + w);
            }
            p.Stand();
            for (int n = 0; n < w * h; n++) p.AddLoad(n, new(0, 0, 2 * psi * 6895 * 0.0625));
            Go(p, 0.12);
            return Enumerable.Range(0, w * h).Count(n => p.Away(n) > 0.1) > w * h / 4;
        }
        Assert.False(Gone(least));
        Assert.True(Gone(most));
    }

    /// <summary>A loose piece that hits the ground harder splits finer, tough wood less than brick, and no weight or energy gets lost.</summary>
    [Fact]
    public void SplitsFinerWhenHitHarder()
    {
        (int Bits, double Off) Falls(string name, double speed)
        {
            var p = new Pieces(Card, 0.4);
            // One that's held, and one that's torn off it by a push that gives it this speed
            p.Add(new(0, 1.3, 0), new(0, 0, 1), Stuff.Of(name), 0.16, true);
            p.Add(new(0.4, 1.3, 0), new(0, 0, 1), Stuff.Of(name), 0.16, false);
            p.Join(0, 1);
            p.Stand();
            double mass = p.Mass(1), until = 2e-4;
            p.AddLoad(1, new(0, -speed * mass / until, 0));
            Go(p, until);
            p.ClearLoad();
            p.Shatter(n => false);
            p.SendLoad();
            int bits = 1; // at the first hit, because later they also split each other
            while (p.Time < 0.8)
            {
                Go(p, p.Time + 0.004);
                var bursts = p.Shatter(n => p.At(n).Y < 0.5); // only what the ground does to it
                if (bits == 1 && bursts.Count > 0) bits = bursts[0].Spots.Length;
            }
            var left = Enumerable.Range(1, p.Count - 1).Where(n => !p.Split(n)).ToList();
            Assert.Equal(mass, left.Sum(p.Mass), 1e-9 * mass);
            double went = p.Pushed + p.Fell;
            return (bits, (p.Moving + p.StretchedMore + p.Cracked + p.Faded) / went - 1);
        }
        var (slow, a) = Falls("Brick", 1);
        var (fast, b) = Falls("Brick", 20);
        var (wood, c) = Falls("Wood", 1);
        Assert.True(slow > 1);
        Assert.True(fast > 1.2 * slow, $"{fast} and {slow}");
        Assert.True(wood < slow, $"{wood} and {slow}");
        foreach (double off in new[] { a, b, c }) Assert.InRange(off, -0.02, 0.02);
    }

    /// <summary>What loose pieces lose to the air, the air gets: as much momentum and as much energy. Also with many of them in one cell.</summary>
    [Theory, InlineData(1), InlineData(20)]
    public void LoosePiecesPushTheAir(int layers)
    {
        const int N = 24;
        const double Fast = 60;
        Edge[] shut = [Edge.Wall, Edge.Wall, Edge.Wall];
        var air = new Air(N, N, N, 1, shut, shut, fuel: Fuel.Kerosene) { OnGraphics = true };
        air.Fill((_, _, _) => Gas.Still);
        var p = new Pieces(air.OwnCard(), 1);
        for (int n = 0; n < 9 * layers; n++) p.Add(new(10.5 + n % 3, 12.5, 10.5 + n / 3 % 3 + 1e-3 * (n / 9)), new(0, 0, 1), Stuff.Of("Glass"), 1, false);
        // They hang on a post that's held, and get torn off
        int count = p.Count, post = p.Add(new(9.5, 11.5, 11.5), new(0, 0, 1), Stuff.Of("Glass"), 1, true);
        for (int n = 0; n < count; n++) p.Join(n, post);
        p.Stand();
        for (int n = 0; n < count; n++) p.AddLoad(n, new(0, 0, Fast * p.Mass(n) / 1e-3));
        Go(p, 1e-3);
        p.ClearLoad();
        p.SendLoad();
        var sides = new int[6 * count + 6];
        sides[6 * count] = -1;
        for (int n = 0; n < count; n++) sides[6 * n] = -2;
        p.SendSides(sides);

        double had = Speeds(), energy = air.Energy().Moving + air.Energy().Heat, pushed = p.Pushed;
        while (air.Time < 0.02)
        {
            air.Advance(0.5, 0.02);
            air.Push(p, default);
            p.Advance(air.Time);
        }
        p.Fetch();
        double lost = had - Speeds(), got = 0, more = air.Energy().Moving + air.Energy().Heat - energy, gave = pushed - p.Pushed;
        for (int z = 0; z < N; z++)
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++) { var a = air[x, y, z]; got += a.Density * a.Speed.Z; }
        string all = $"{layers} layers: momentum {lost} and {got}, energy {gave} and {more}";
        Assert.True(lost > 0.001 * had, all);
        Assert.True(Math.Abs(got / lost - 1) < 1e-3, all);
        Assert.True(Math.Abs(more / gave - 1) < 3e-3, all);

        double Speeds() => Enumerable.Range(0, count).Sum(n => p.Mass(n) * p.Speed(n).Z);
    }

    /// <summary>What's only held by a weak joint stays until something pushes harder than that, and then it goes.</summary>
    [Theory, InlineData(0.5, false), InlineData(2, true)]
    public void AWeakGripLetsGo(double times, bool goes)
    {
        var p = new Pieces(Card, 0.5);
        p.Add(new(0, 3, 0), new(0, 0, 1), Stuff.Of("Wood"), 0.25, true);
        p.Add(new(0, 3.5, 0), new(0, 0, 1), Stuff.Of("Wood"), 0.25, false);
        p.Join(0, 1);
        p.Stand();
        p.Loosen([0, 1], 1e4); // 2500 N
        p.AddLoad(0, new(2500 * times, 0, 0));
        p.SendLoad();
        p.Advance(0.05);
        p.Fetch();
        Assert.Equal(goes, p.Away(0) > 0.01);
    }

    /// <summary>An arm that hangs on its elbow swings down like a pendulum, stays on, and loses no energy that isn't counted.</summary>
    [Fact]
    public void ALimbSwingsOnItsJoint()
    {
        var p = new Pieces(Card, 0.1);
        Vec3 elbow = new(0.05, 3, 0);
        p.Add(new(0, 3, 0), new(0, 0, 1), Stuff.Of("Pork"), 0.01, true);
        for (int n = 1; n < 4; n++) p.Add(new(0.1 * n, 3, 0), new(0, 0, 1), Stuff.Of("Pork"), 0.01, false);
        for (int n = 0; n < 4; n++) p.Limb(n, n == 0 ? 1 : 2, n == 0 ? 0 : 1);
        p.Hang(0, 1, elbow, 1, 0.1);
        p.Join(1, 2);
        p.Join(2, 3);
        p.Stand();
        p.AddLoad(3, new(0, -300, 0));
        p.SendLoad();
        p.Advance(0.1);
        p.ClearLoad();
        p.SendLoad();
        double lowest = 3, longest = 0;
        for (double t = 0.11; t < 0.6; t += 0.01)
        {
            p.Advance(t);
            p.Fetch();
            Vec3 at = p.Place(3) + p.Moved(3) - elbow;
            (lowest, longest) = (Math.Min(lowest, at.Y), Math.Max(longest, Math.Abs(Math.Sqrt(Vec3.Dot(at, at)) - 0.25)));
        }
        double went = p.Pushed + p.Fell, has = p.Moving + p.StretchedMore + p.Cracked + p.Faded;
        Assert.True(lowest < -0.24 && longest < 0.01 && Math.Abs(went - has) < 0.03 * went, $"lowest {lowest:0.000} m, {longest:0.0000} m longer, went {went:0.000} J, has {has:0.000} J");
    }

    /// <summary>A roof that falls flat squeezes the air out from under it: out of the sides has to come what it sweeps, less what leaks through.</summary>
    [Theory, InlineData(0.5), InlineData(0.25)]
    public void AFallingRoofBlowsTheAirOut(double cell)
    {
        const double Wide = 6, Fast = 8, From = 3;
        int n = (int)(14 / cell), m = (int)(Wide / cell), low = (n - m) / 2;
        Edge[] ground = [Edge.Still, Edge.Wall, Edge.Still], still = [Edge.Still, Edge.Still, Edge.Still];
        var air = new Air(n, n / 2, n, cell, ground, still, fuel: Fuel.Kerosene) { OnGraphics = true };
        air.Fill((_, _, _) => Gas.Still);
        var p = new Pieces(air.OwnCard(), cell);
        Vec3 zero = new(0, 0, 0);
        for (int i = 0; i < m * m; i++) p.Add(new((low + i % m + 0.5) * cell, From, (low + i / m + 0.5) * cell), new(0, 1, 0), Stuff.Of("Roof tiles"), cell * cell, false);
        int post = p.Add(new((low - 0.5) * cell, From, (low + 0.5) * cell), new(0, 1, 0), Stuff.Of("Roof tiles"), cell * cell, true);
        for (int i = 0; i < m * m; i++) p.Join(i, post);
        p.Stand();
        for (int i = 0; i < post; i++) p.AddLoad(i, new(0, -Fast * p.Mass(i) / 1e-3, 0));
        Go(p, 1e-3);
        p.ClearLoad();
        p.SendLoad();
        var sides = new int[6 * p.Count];
        for (int i = 0; i < post; i++) sides[6 * i] = -2;
        sides[6 * post] = -1;
        p.SendSides(sides);
        string all = "";
        double part = 0;
        foreach (double until in new[] { 0.05, 0.1, 0.15, 0.2, 0.25 })
        {
            while (air.Time < until)
            {
                air.Advance(0.5, until);
                air.Push(p, zero);
                p.Advance(air.Time);
            }
            p.Fetch();
            double high = p.At(m * m / 2 + m / 2).Y, falls = -p.Speed(m * m / 2 + m / 2).Y, comes = 0;
            for (int y = 0; (y + 0.5) * cell < high; y++)
                for (int k = low; k < low + m; k++)
                    comes += (air[low + m, y, k].Speed.X - air[low - 1, y, k].Speed.X + air[k, y, low + m].Speed.Z - air[k, y, low - 1].Speed.Z) * cell * cell;
            part = comes / (falls * Wide * Wide);
            all += $"\n{until} s: {high:0.00} m high, falls {falls:0.0} m/s, out of the sides comes {100 * part:0}%, and the wind at the ground is {air[low + m, 0, n / 2].Speed.X:0.0} m/s";
        }
        Assert.True(part is > 0.4 and < 1.1, all);
    }
}