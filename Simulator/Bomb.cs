namespace NJFLab.Simulator;

/// <summary>
/// TNT that just went off: hot gas with the size, the mass and the energy of the explosive. In a flat slice
/// it's a bar that goes through the whole slice.
/// </summary>
public static class Bomb
{
    public const double EnergyPerKilo = 4.184e6; // J, how much "a kilo of TNT" is agreed to be
    const double Density = 1630;                 // kg/m3

    public static double Radius(double kilos) => Math.Cbrt(kilos / Density * 3 / (4 * Math.PI));

    /// <param name="copies">How many times this scene is there. It's 8 with mirrors on three sides, and the bomb in the corner.</param>
    public static void Put(Air air, Vec3 at, double kilos, int copies = 1)
    {
        const int Fine = 12; // how many places in each direction are looked at, to see how much of a cell is bomb
        bool flat = air.Deep == 1, bar = flat && !air.Round;
        double radius = bar ? Math.Sqrt(kilos / air.Depth / Density / Math.PI) : Radius(kilos);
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
        foreach (var (x, y, z, part) in parts)
            if (part > 0) air.Add(x, y, z, kilos / copies * part / all, kilos * EnergyPerKilo / copies * part / all);

        (int, int) Range(double middle, int cells) =>
            (Math.Max(0, (int)Math.Floor((middle - radius) / air.Cell)), Math.Min(cells, (int)Math.Ceiling((middle + radius) / air.Cell)));
    }
}
