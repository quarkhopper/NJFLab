namespace NJFLab.Simulator;

/// <summary>
/// Condensation. Air can hold less water when it gets colder, and what's too much turns to fog. Behind a shock the pressure
/// drops below normal for a moment, and that cools the air by a few degrees. In damp air that's enough for a white cloud.
/// Burned fuel has a lot of water in it too. It follows from the heat, the pressure and where the air came from, so
/// nothing flows along for it, and it changes nothing in the air: the heat that fog gives back is only counted for the fog itself.
/// </summary>
public static class Fog
{
    const double Dry = 0.622;       // how heavy water vapor is, against air
    const double Gives = 2.47e6;    // J/kg, the heat it gives back when it turns to drops
    const double VaporGas = 461.5;  // J/kgK
    const double Takes = 1005;      // J/kgK
    public const double FromFuel = 1.25; // kg of water from each kg of petrol or jet fuel that burns

    /// <summary>The pressure (Pa) at which water vapor turns to drops, at this temperature (K). The Magnus formula.</summary>
    static double Full(double temperature)
    {
        double c = Math.Max(temperature - 273.15, -80);
        return 611.2 * Math.Exp(17.62 * c / (243.12 + c));
    }

    /// <summary>How much water (kg) each kg of air can hold as vapor.</summary>
    public static double Holds(double temperature, double pressure)
    {
        double full = Full(temperature);
        return full < pressure / 2 ? Dry * full / (pressure - full) : double.PositiveInfinity;
    }

    /// <summary>The part of each kg of air that's drops, if it has this much water in it.</summary>
    public static double Of(double water, double temperature, double pressure)
    {
        double holds = Holds(temperature, pressure);
        // Drops give back heat, and that lets the air hold some more again
        return water <= holds ? 0 : (water - holds) / (1 + Gives * Gives * holds / (Takes * VaporGas * temperature * temperature));
    }
}

public sealed partial class Air
{
    /// <summary>How damp the still air is: 1 is as much water as it can hold, and 0 is dry. Only for the fog.</summary>
    public double Humidity { get; init; }
    /// <summary>1 is as much fog as in reality. More is for the look, and counts the same everywhere.</summary>
    public double FogTimes { get; init; } = 1;

    /// <summary>Drops of water in a cell, in kg/m3.</summary>
    double FogIn(int i)
    {
        double d = now[0][i], moving = (now[1][i] * now[1][i] + now[2][i] * now[2][i] + now[3][i] * now[3][i]) / (2 * d);
        double pressure = slow * (G - 1) * (now[4][i] - moving), temperature = Temperature(i);
        if (pressure <= 0 || temperature > 373) return 0;
        double water = Humidity * Fog.Holds(288.15, Gas.Still.Pressure) * (1 - now[5][i] / d) + Fog.FromFuel * Math.Max(0, now[5][i] - now[6][i] - now[8][i]) / d;
        return FogTimes * d * Fog.Of(water, temperature, pressure);
    }
    double FineFogAt(int x, int y, int z)
    {
        if (fine == null) return FogIn(Index(x, y, z));
        int i = Index(x / Coarser, y / Coarser, z / Coarser);
        return split[i] ? fine.FineFogAt(x, y, z) : FogIn(i);
    }
}