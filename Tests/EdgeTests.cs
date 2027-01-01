using NJFLab.Simulator;
using Xunit;

namespace NJFLab.Tests;

/// <summary>A wave that gets to the end of the scene has to be gone for good. When it came back, the whole fire swelled and shrank with it.</summary>
public class EdgeTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AWaveThatLeavesDoesntComeBack(bool eightAtOnce, bool onGraphics)
    {
        double back = Returns(eightAtOnce, onGraphics);
        // A wave that hits the edge at a slant still bounces a bit. With less for the jump in speed it was 85%
        Assert.True(back < 0.1, $"{100 * back:0.0}% of the wave comes back");
    }

    /// <summary>How strong the pressure in the middle still is once the wave is out, as a part of what went past the edge.</summary>
    static double Returns(bool eightAtOnce, bool onGraphics)
    {
        const int Cells = 40;
        var air = new Air(Cells, Cells, Cells, 0.5, [Edge.Still, Edge.Still, Edge.Still], [Edge.Still, Edge.Still, Edge.Still], fuel: Fuel.Kerosene) { EightAtOnce = eightAtOnce, OnGraphics = onGraphics };
        air.AddBall(new(10, 10, 10), 2, 0, 3e5);
        double passed = 0, after = 0;
        while (air.Time < 0.1)
        {
            air.Advance(0.5, 0.1);
            // It's at the edge after 10 m, and would be back in the middle after 30 m
            if (air.Time < 0.04) passed = Math.Max(passed, Off(Cells - 2));
            if (air.Time > 0.06) after = Math.Max(after, Off(Cells / 2));
        }
        return after / passed;
        double Off(int x) => Math.Abs(air[x, Cells / 2, Cells / 2].Pressure / Gas.Still.Pressure - 1);
    }
}