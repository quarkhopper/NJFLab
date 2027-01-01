using NJFLab.Simulator;
using Xunit;
using Xunit.Abstractions;

namespace NJFLab.Tests;

/// <summary>The graphics card has to give the same as the processor, as far as its 7 digits go. And nothing may get lost there.</summary>
public class GraphicsTests(ITestOutputHelper output)
{
    /// <summary>When many threads ask at once, each has to wait until all results are back from the card.</summary>
    [Fact]
    public void ManyThreadsGetTheSameAir()
    {
        const int N = 64;
        Edge[] still = [Edge.Still, Edge.Still, Edge.Still];
        var air = new Air(N, N, N, 0.5, still, still, fuel: Fuel.Kerosene) { OnGraphics = true };
        air.AddFuel(N / 2, N / 2, N / 2, 0.1, 1e6);
        for (int turn = 0; turn < 20; turn++)
        {
            air.Advance(0.5, 1);
            var found = new double[N * N];
            Parallel.For(0, N * N, n => found[n] = air.FireAt(n % N, n / N, N / 2).Temperature);
            for (int n = 0; n < N * N; n++) Assert.Equal(air.FireAt(n % N, n / N, N / 2).Temperature, found[n]);
        }
    }
    /// <summary>The checks with a known answer have to come out the same on the card.</summary>
    [Theory]
    [InlineData("tube", 0.01)]
    [InlineData("bounce", 0.02)]
    [InlineData("blast", 0.4)]
    public void ShocksAreTheSameOnTheCard(string name, double cell)
    {
        IScene scene = name == "tube" ? new TubeScene() : name == "bounce" ? new BounceScene() : new BlastScene();
        var dials = scene.Standard.With("airCell", cell);
        RunResult one = scene.Run(dials.With("graphics", 0)), card = scene.Run(dials.With("graphics", 1));
        foreach (var (a, b) in one.Numbers.Zip(card.Numbers))
        {
            output.WriteLine($"{a.Name}: {a.Value} and {b.Value} {a.Unit}");
            Assert.Equal(a.Value, b.Value, a.Name.StartsWith("Diff") ? 0.2 : Math.Max(1e-3, 0.002 * Math.Abs(a.Value)));
        }
    }

    [Theory]
    [InlineData(false, 0, 0)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 1, 0)]
    [InlineData(true, 0, 0.3)]
    public void TheCardAgreesWithTheProcessor(bool walls, double backscatter, double slowSound)
    {
        var (one, bits, found) = Run(false);
        var (card, bitsThere, went) = Run(true);
        double heat = 0, soot = 0, bomb = 0, all = 0, allSoot = 0, allBomb = 0;
        for (int z = 0; z < one.Deep; z++) for (int y = 0; y < one.High; y++) for (int x = 0; x < one.Wide; x++)
        {
            var (hot, black) = one.FireAt(x, y, z);
            var (hot2, black2) = card.FireAt(x, y, z);
            heat += Math.Abs(hot - hot2);
            all += Math.Abs(hot - 288.15);
            soot += Math.Abs(black - black2);
            allSoot += black;
            bomb += Math.Abs(one.FromBombAt(x, y, z) - card.FromBombAt(x, y, z));
            allBomb += one.FromBombAt(x, y, z);
        }
        output.WriteLine($"Off by: heat {heat / all:E2}, soot {soot / allSoot:E2}, from the bomb {bomb / allBomb:E2}");
        output.WriteLine($"Processor: steps {one.Steps}, time {one.Time}, burned {one.Burned}, glowed {one.Glowed}, left {one.Left}, lifted {one.Lifted}, drops {bits.Mass}, gone {bits.Gone}, mass {one.Mass()}, slower {one.Slower}");
        output.WriteLine($"Card:      steps {card.Steps}, time {card.Time}, burned {card.Burned}, glowed {card.Glowed}, left {card.Left}, lifted {card.Lifted}, drops {bitsThere.Mass}, gone {bitsThere.Gone}, mass {card.Mass()}, slower {card.Slower}");
        double fuel = one.FuelLeft() + one.Burned + bits.Mass + bits.Gone, fuelThere = card.FuelLeft() + card.Burned + bitsThere.Mass + bitsThere.Gone; // some blows out of the scene
        output.WriteLine($"Found part of the energy on the card: {went} instead of {found}, and fuel {fuelThere} instead of {fuel}");

        Assert.InRange(heat / all, 0, 0.01);
        Assert.InRange(soot / allSoot, 0, 0.01);
        Assert.InRange(bomb / allBomb, 0, 0.01);
        Assert.InRange(card.Burned / one.Burned, 0.998, 1.002);
        Assert.InRange(card.Glowed / one.Glowed, 0.998, 1.002);
        Assert.InRange(card.Mass() / one.Mass(), 0.9999, 1.0001);
        Assert.InRange(bitsThere.Mass / bits.Mass, 0.998, 1.002);
        Assert.Equal(found, went, 0.001); // a wall that appears takes the air that it covers, so that isn't 1 then
        if (!walls) Assert.InRange(went, 0.999, 1.001);
        Assert.InRange(fuelThere / fuel, 0.9999, 1.0001);

        // Fuel that burns next to a wall with a hole in it, with a mirror, the ground and the end of the scene close by
        (Air, FuelBits, double Found) Run(bool onGraphics)
        {
            var air = new Air(20, 18, 21, 0.5, [Edge.Mirror, Edge.Wall, Edge.Still], [Edge.Still, Edge.Still, Edge.Still], fuel: Fuel.Kerosene)
                { OnGraphics = onGraphics, Backscatter = backscatter, SlowSound = slowSound };
            if (walls) air.Block(Wall);
            Vec3 middle = new(3.5, 3, 5);
            var (moving0, heat0) = air.Energy();
            air.AddBall(middle, 1, 0.1, 4e5);
            var bits = new FuelBits(air, 2000, 2, 0.001, 1, (a, b, c) =>
            {
                Vec3 way = new(2 * a - 1, 2 * b - 1, 2 * c - 1);
                return (middle + way * 0.5, way * 60);
            });
            double thrown = bits.Moving + 4e5;
            bool late = !walls;
            while (air.Time < 0.15)
            {
                if (!late && air.Time > 0.07)
                {
                    air.Block(at => Wall(at) || at.X is > 2 and < 4 && at.Y is > 5 and < 5.5); // and a shelf that wasn't there before
                    late = true;
                }
                double before = air.Time;
                air.Advance(0.5, 0.15);
                bits.Advance(air.Time - before);
            }
            var (moving, heat) = air.Energy();
            bool Wall(Vec3 at) => at.X is > 6 and < 6.5 && !(at.Y is > 2 and < 4 && at.Z is > 4 and < 6) || at.Y > 6.5 && at.X < 3;
            return (air, bits, (moving - moving0 + heat - heat0 + bits.Moving + bits.MovingGone + air.Glowed + air.Left) / (thrown + air.BurnedHeat + air.Lifted + bits.Fell));
        }
    }
}