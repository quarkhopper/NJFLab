using NJFLab.Simulator;
using Xunit;
using Xunit.Abstractions;

namespace NJFLab.Tests;

public class DustTests(ITestOutputHelper output)
{
    /// <summary>A sand grain of 0.2 mm falls about 1 m/s, and dust of 0.02 mm a few cm/s.</summary>
    [Fact]
    public void GrainsFallAsFastAsRealOnes()
    {
        Assert.InRange(Ground.Soil.Falls(200e-6), 0.7, 1.7);
        Assert.InRange(Ground.Soil.Falls(20e-6), 0.025, 0.04);
    }

    /// <summary>Fire in a closed room blows dust around. What's gone from the ground has to be in the air, and the energy has to add up.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void NoDustGetsLost(double times)
    {
        Edge[] walls = [Edge.Wall, Edge.Wall, Edge.Wall];
        var air = new Air(32, 24, 32, 0.25, walls, walls, fuel: Fuel.Kerosene) { OnGraphics = true, Ground = Ground.Soil, DustTimes = times };
        air.Block(at => at.X is > 5 and < 6 && at.Y < 1);
        var (moving0, heat0) = air.Energy();
        air.AddBall(new(3, 2, 4), 0.8, 0.5, 2e6);
        double all = times * (Ground.Soil.Fine + Ground.Soil.Coarse) * 8 * 8, most = 0;
        while (air.Time < 0.3)
        {
            air.Advance(0.5, 0.3);
            if (air.Steps % 50 == 0) most = Math.Max(most, air.DustMass().Flies);
        }
        var (flies, lies) = air.DustMass();
        var (moving, heat) = air.Energy();
        double found = (moving - moving0 + heat - heat0 + air.Glowed + air.Left) / (2e6 + air.BurnedHeat + air.Lifted);
        output.WriteLine($"{flies:0.000} kg flies, at most {most:0.000}, {lies:0.000} lies, and there was {all:0.000}. Energy {found}");
        Assert.True(most > 0.01);
        Assert.InRange((flies + lies) / all, 0.9999, 1.0001);
        Assert.InRange(found, 0.998, 1.002);
    }
}