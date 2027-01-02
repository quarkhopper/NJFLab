using NJFLab.Simulator;
using Xunit;
using Xunit.Abstractions;

namespace NJFLab.Tests;

public class PlacedTests(ITestOutputHelper output)
{
    static readonly Dials Small = new PlacedScene().Standard.With("airCell", 0.5).With("fuelBits", 20000).With("duration", 0.3).With("framesPerSecond", 10);

    /// <summary>Two bombs and a turned wall, left and right of the middle. Nothing gets lost, and everything is where it was placed.</summary>
    [Fact]
    public void ThingsAreWhereTheyWerePlaced()
    {
        var frames = new List<Frame>();
        var result = new PlacedScene([new(Kind.Bomb, "A", X: -6, Y: 3, Fuel: 5), new(Kind.Bomb, "B", X: 6, Y: 3, Z: 4, Fuel: 10), new(Kind.Box, "Wall", Y: 0, Wide: 0.2, High: 4, Deep: 6, Turn: 30)]).Run(Small, frames.Add);
        foreach (var n in result.Numbers) output.WriteLine($"{n.Name}: {n.Value} {n.Unit}");
        Assert.InRange(result.EnergyOut.Sum(e => e.Joule) / result.EnergyIn, 0.998, 1.002);
        Assert.InRange(result.Numbers.First(n => n.Name == "Fuel that got lost").Value, -0.1, 0.1);
        Assert.True(frames.Count > 2);

        var first = frames[1].Fire!;
        float Hottest(double x, double y, double z)
        {
            float most = 0;
            for (int i = 0; i < first.Wide * first.High * first.Deep; i++)
            {
                Vec3 at = first.Low + new Vec3(i % first.Wide + 0.5, i / first.Wide % first.High + 0.5, i / first.Wide / first.High + 0.5) * first.Cell - new Vec3(x, y, z);
                if (Vec3.Dot(at, at) < 1) most = Math.Max(most, (float)first.Values[2 * i]);
            }
            return most;
        }
        Assert.True(Hottest(-6, 3, 0) > 1000);
        Assert.True(Hottest(6, 3, 4) > 1000);
        var xs = frames[0].Points.Where((_, n) => n % 3 == 0).ToArray();
        var ys = frames[0].Points.Where((_, n) => n % 3 == 1).ToArray();
        Assert.InRange(xs.Min(), -2.6f, -1);
        Assert.InRange(xs.Max(), 1, 2.6f);
        Assert.Equal(4, ys.Max(), 0.3);
    }

    /// <summary>The second bomb only shows up at its own moment, and then everything still adds up.</summary>
    [Theory, InlineData(0), InlineData(1)]
    public void ABombCanGoOffLater(int graphics)
    {
        var frames = new List<Frame>();
        var result = new PlacedScene([new(Kind.Bomb, "Second", X: 8, Y: 4, Fuel: 10, Delay: 0.15), new(Kind.Bomb, "First", X: -8, Y: 4, Fuel: 5, Delay: 0.02)]).Run(Small.With("graphics", graphics).With("framesPerSecond", 20), frames.Add);
        foreach (var n in result.Numbers) output.WriteLine($"{n.Name}: {n.Value} {n.Unit}");
        output.WriteLine($"Energy out / in: {result.EnergyOut.Sum(e => e.Joule) / result.EnergyIn}");
        Assert.InRange(result.EnergyOut.Sum(e => e.Joule) / result.EnergyIn, 0.998, 1.002);
        Assert.InRange(result.Numbers.First(n => n.Name == "Fuel that got lost").Value, -0.1, 0.1);
        float Hottest(Frame frame, double x)
        {
            float most = 0;
            var f = frame.Fire!;
            for (int i = 0; i < f.Wide * f.High * f.Deep; i++) if (Math.Abs(f.Low.X + (i % f.Wide + 0.5) * f.Cell - x) < 2) most = Math.Max(most, (float)f.Values[2 * i]);
            return most;
        }
        Assert.True(Hottest(frames.First(f => f.Time > 0.09), -8) > 1000);
        Assert.True(Hottest(frames.First(f => f.Time > 0.09), 8) < 400);
        Assert.True(Hottest(frames.First(f => f.Time > 0.19), 8) > 1000);
    }

    [Fact]
    public void ItSaysWhatIsWrong()
    {
        Assert.Contains("after the end", Assert.Throws<ArgumentException>(() => new PlacedScene([new(Kind.Bomb, "A", Y: 7), new(Kind.Bomb, "B", Y: 7, Delay: 1)]).Run(Small)).Message);
        Assert.Contains("no bomb", Assert.Throws<ArgumentException>(() => new PlacedScene([new(Kind.Box, "A")]).Run(Small)).Message);
        Assert.Contains("too close", Assert.Throws<ArgumentException>(() => new PlacedScene([new(Kind.Bomb, "A", Y: 2), new(Kind.Box, "B", Wide: 4, High: 4, Deep: 4)]).Run(Small)).Message);
        Assert.Contains("million cells", Assert.Throws<ArgumentException>(() => new PlacedScene([new(Kind.Bomb, "A", Y: 7, Fuel: 1e6)]).Run(Small)).Message);
    }
}
