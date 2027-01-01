using NJFLab.Simulator;
using Xunit;

namespace NJFLab.Tests;

/// <summary>Working out eight cells at once has to give the same as one at a time. Only the rounding may differ.</summary>
public class LanesTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public void EightAtOnceIsTheSame(int coarser, bool walls)
    {
        Air one = Run(false), eight = Run(true);
        var (wide, high, deep) = one.FineSize;
        Assert.Equal(one.CellsNow, eight.CellsNow);
        double most = 0;
        for (int z = 0; z < deep; z++) for (int y = 0; y < high; y++) for (int x = 0; x < wide; x++)
        {
            var (hot, soot) = one.FineFireAt(x, y, z);
            var (hot2, soot2) = eight.FineFireAt(x, y, z);
            most = Math.Max(most, Math.Max(Math.Abs(hot2 / hot - 1), Math.Abs(soot2 - soot)));
        }
        Assert.True(most < 1e-8, $"It's {most} off");
        Assert.Equal(1, one.Energy().Moving / eight.Energy().Moving, 1e-9);
        Assert.Equal(one.Left, eight.Left, 1e-6 * 4e6);
        Assert.Equal(one.Mass(), eight.Mass(), 1e-9 * one.Mass());

        // A hot ball next to a wall with a hole in it, with a mirror, the ground and the end of the scene close by
        Air Run(bool eightAtOnce)
        {
            var air = new Air(20 / coarser, 16 / coarser, 20 / coarser, 0.5 * coarser, [Edge.Mirror, Edge.Wall, Edge.Still], [Edge.Still, Edge.Still, Edge.Still], fuel: Fuel.Kerosene)
                { Coarser = coarser, EightAtOnce = eightAtOnce };
            if (walls) air.Block(at => at.X is > 6 and < 6.5 && !(at.Y is > 2 and < 4 && at.Z is > 4 and < 6) || at.Y > 6.5 && at.X < 3);
            air.AddBall(new(4, 3, 5), 1.2, 0.5, 4e6);
            for (int n = 0; n < 60; n++) air.Advance(0.5, 1);
            return air;
        }
    }
}
