using NJFLab.Simulator;
using Xunit;

namespace NJFLab.Tests;

/// <summary>Walls that get hot, against known answers and measured wood.</summary>
public class BurningTests
{
    static readonly Graphics Card = new(Air.Programs());
    static Pieces Board(string of, double burning = 1)
    {
        var p = new Pieces(Card, 0.3);
        p.Add(new(0, 5, 0), new(0, 1, 0), Stuff.Of(of) with { Thick = 0.3 }, 0.09, true);
        p.Stand();
        p.SendSides([-1, -1, -1, -1, -1, -1]);
        p.Kindle(burning, 0, 43e6);
        return p;
    }

    /// <summary>The surface of something thick gets 2 q sqrt(t / pi k rho c) hotter. Here the light that it gives back counts too, so the light is weak.</summary>
    [Theory, InlineData("Brick", 0.01), InlineData("Brick", 0.1), InlineData("Brick", 1), InlineData("Concrete", 0.3), InlineData("Wood", 0.03), InlineData("Wood", 1), InlineData("Metal", 0.3)]
    public void HeatsUpAsFastAsItShould(string of, double time)
    {
        const double Light = 2000;
        var h = Hot.Of(Stuff.Of(of));
        var p = Board(of);
        p.Shine(Light, time / 200, 200);
        double exact = 2 * 0.88 * Light * Math.Sqrt(time / (Math.PI * h.Carries * h.Holds));
        Assert.InRange((p.Front(0).Hot - 288.15) / exact, 0.9, 1.15);
        Assert.InRange(p.HeatIn(0) / (0.88 * Light * time), 0.95, 1.001);
    }

    /// <summary>Southern pine and redwood, from table 2 of Tran and White (1992): how long it takes to catch fire, in s, with this much heat in W/m2.</summary>
    [Theory, InlineData(34e3, 16, 50), InlineData(46e3, 3, 15), InlineData(51e3, 3, 10)]
    public void WoodCatchesFireWhenItShould(double light, double soonest, double latest)
    {
        var p = Board("Wood");
        double time = 0;
        for (; p.Front(0).Gone == 0 && time < 200; time += 0.2) p.Shine(light, 0.01, 20);
        Assert.InRange(time, soonest, latest);
    }

    /// <summary>It gives off a lot of gas at first, and less when there's char on it. Red oak at 54 kW/m2 gave 200 kW/m2 of fire at first, and about 110 in the end (Tran and White, figure 6).</summary>
    [Fact]
    public void CharKeepsTheHeatOut()
    {
        var p = Board("Wood");
        double had = 0, most = 0, last = 0;
        string all = "";
        for (int s = 5; s <= 120; s += 5)
        {
            p.Shine(54e3, 0.01, 500);
            last = (p.Front(0).Gone - had) / 5 * 14e3; // kW/m2
            had = p.Front(0).Gone;
            most = Math.Max(most, last);
            all += $"\n{s} s: {last:0} kW/m2, {p.Front(0).Hot - 273:0} C";
        }
        Assert.True(most is > 150 and < 260 && last is > 80 and < 150, all);
    }

    /// <summary>A board in a closed room full of hot air. What it takes is what the air loses, and the air gets what it gives.</summary>
    [Theory, InlineData("Wood", 1700, 0), InlineData("Brick", 1700, 0), InlineData("Wood", 1700, 0.1)]
    public void NothingGetsLostBetweenWallsAndAir(string of, double hot, double edge)
    {
        const int N = 12;
        const double Cell = 0.25;
        Edge[] shut = [Edge.Wall, Edge.Wall, Edge.Wall];
        var air = new Air(N, N, N, Cell, shut, shut, fuel: Fuel.Kerosene) { OnGraphics = true };
        air.Fill((_, _, _) => new Gas(1.225 * 288.15 / hot, default, 101325));
        air.Block(at => (int)(at.X / Cell) == 6);
        var p = new Pieces(air.OwnCard(), Cell);
        for (int n = 0; n < N * N; n++) p.Add(new(6.5 * Cell, (n % N + 0.5) * Cell, (n / N + 0.5) * Cell), new(1, 0, 0), Stuff.Of(of), Cell * Cell, true);
        p.Stand();
        var sides = new int[6 * p.Count];
        Array.Fill(sides, -1);
        for (int n = 0; n < p.Count; n++) (sides[6 * n], sides[6 * n + 1]) = (5 + N * (n % N + N * (n / N)), 7 + N * (n % N + N * (n / N)));
        p.SendSides(sides);
        p.Kindle(1, 0, 43e6);
        p.Bare(edge);
        p.Lamp = 3e5;
        air.KeepLight();
        double mass = air.Mass(), heat = air.Energy().Heat + air.Energy().Moving;
        while (air.Time < 0.5)
        {
            air.Advance(0.5, 0.5);
            air.Push(p, default);
            p.Advance(air.Time);
        }
        p.FetchHeat();
        var (fuel, smoke) = p.GaveOff;
        double now = air.Energy().Heat + air.Energy().Moving, should = heat - p.FromWind.Counted + air.BurnedHeat + air.Lifted - air.Glowed;
        string all = $"{p.FromWind.All:0} J from the wind, {fuel:0.00000} kg of fuel, {smoke:0.00000} kg of smoke, {air.BurnedHeat:0} J burned, {air.Glowed:0} J glowed, hottest {p.Hottest - 273:0} C. Mass {air.Mass() - mass:0.000000} kg more. Energy {now - heat:0} J, should be {should - heat:0} J";
        Assert.True(p.FromWind.All > 1000 && Math.Abs(now - should) < 0.01 * p.FromWind.All && Math.Abs(air.Mass() - mass - fuel - smoke) < 3e-5 + 0.01 * (fuel + smoke) && (of != "Wood" || fuel > 0.01), all);
    }
}
