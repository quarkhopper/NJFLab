namespace NJFLab.Simulator;

/// <summary>
/// TNT that just went off: hot gas with the size, the mass and the energy of the explosive. In a flat slice
/// it's a bar that goes through the whole slice. In air where things burn, it keeps burning.
/// </summary>
public static class Bomb
{
    public const double EnergyPerKilo = 4.184e6; // J, how much "a kilo of TNT" is agreed to be
    const double Density = 1630;                 // kg/m3

    public static double Radius(double kilos) => Math.Cbrt(kilos / Density * 3 / (4 * Math.PI));

    /// <param name="copies">How many times this scene is there. It's 8 with mirrors on three sides, and the bomb in the corner.</param>
    public static void Put(Air air, Vec3 at, double kilos, int copies = 1)
    {
        bool bar = air.Deep == 1 && !air.Round;
        foreach (var (x, y, z, part) in Parts(air, at, bar ? Math.Sqrt(kilos / air.Depth / Density / Math.PI) : Radius(kilos)))
        {
            double mass = kilos / copies * part;
            if (air.Fuel == null) air.Add(x, y, z, mass, mass * EnergyPerKilo);
            else air.AddFuel(x, y, z, mass, mass * EnergyPerKilo);
        }
    }

    /// <summary>Which part of a ball is in each cell. That only counts what's inside of the scene, and is 1 together.</summary>
    internal static List<(int X, int Y, int Z, double Part)> Parts(Air air, Vec3 at, double radius)
    {
        const int Fine = 12; // how many places in each direction are looked at, to see how much of a cell is in the ball
        bool flat = air.Deep == 1;
        var (x0, x1) = Range(at.X, air.Wide);
        var (y0, y1) = Range(at.Y, air.High);
        var (z0, z1) = flat ? (0, 1) : Range(at.Z, air.Deep);
        var parts = new List<(int X, int Y, int Z, double Part)>();
        for (int z = z0; z < z1; z++)
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    double inside = 0;
                    for (int n = 0; n < Fine * Fine * (flat ? 1 : Fine); n++)
                    {
                        double px = (x + (n % Fine + 0.5) / Fine) * air.Cell - at.X, py = (y + (n / Fine % Fine + 0.5) / Fine) * air.Cell - at.Y;
                        double pz = flat ? 0 : (z + (n / Fine / Fine + 0.5) / Fine) * air.Cell - at.Z;
                        if (px * px + py * py + pz * pz < radius * radius) inside += air.Round ? px : 1;
                    }
                    parts.Add((x, y, z, inside));
                }
        double all = parts.Sum(p => p.Part);
        return [.. parts.Where(p => p.Part > 0).Select(p => p with { Part = p.Part / all })];

        (int, int) Range(double middle, int cells) =>
            (Math.Max(0, (int)Math.Floor((middle - radius) / air.Cell)), Math.Min(cells, (int)Math.Ceiling((middle + radius) / air.Cell)));
    }
}
