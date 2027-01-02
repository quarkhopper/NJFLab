using NJFLab.Simulator;
namespace NJFLab.Tests;

public class FogTests
{
    /// <summary>From tables for the weather: at normal pressure a kg of air can hold 10.6 g of water at 15 C, 5.4 g at 5 C and 3.8 g at 0 C.</summary>
    [Theory]
    [InlineData(15, 10.6)]
    [InlineData(5, 5.4)]
    [InlineData(0, 3.8)]
    public void AirHoldsAsMuchWaterAsInTheTables(double celsius, double grams) => Assert.InRange(1000 * Fog.Holds(273.15 + celsius, 101325), grams * 0.98, grams * 1.02);

    [Fact]
    public void FogComesWhenDampAirGetsColdAndNotBefore()
    {
        double water = 0.9 * Fog.Holds(288.15, 101325); // that turns to fog below 13.4 C
        Assert.Equal(0, Fog.Of(water, 273.15 + 14, 101325));
        Assert.True(Fog.Of(water, 273.15 + 13, 101325) > 0);
        // The pressure drops by 10%, so the air cools by 8.5 K
        double cold = 288.15 * Math.Pow(0.9, 0.4 / 1.4);
        Assert.InRange(Fog.Of(water, cold, 0.9 * 101325), 0.0009, 0.0021);
    }

    [Theory]
    [InlineData(95, 0.95, 1)]
    [InlineData(100, 0.99, 1)]
    [InlineData(300, 0.99, 3)]
    public void AboveAHundredPercentOnlyTheFogGrows(double percent, double damp, double times)
    {
        var dials = new Dials().With("humidity", percent);
        Assert.Equal((damp, times), (dials.Humidity, dials.FogTimes));
    }

    [Fact]
    public void AirAtRestStaysClear()
    {
        var air = new Air(8, 8, 8, 0.5, [Edge.Wall, Edge.Wall, Edge.Wall], [Edge.Wall, Edge.Wall, Edge.Wall], fuel: Fuel.Kerosene) { Humidity = 0.99 };
        for (int n = 0; n < 50; n++) air.Advance(0.8, 1);
        Assert.Null(air.Picture(default));
    }
}