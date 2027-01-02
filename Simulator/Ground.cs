namespace NJFLab.Simulator;

/// <summary>
/// What the ground is made of, and the dust that wind can take from it. All for each m2, so the size of the cells doesn't matter.
/// Dust has two kinds of grains: fine ones hang in the air, and coarse ones soon fall back.
/// </summary>
/// <param name="Fine">How much fine dust lies loose, in kg/m2, and <paramref name="Coarse"/> is the same for the coarse grains.</param>
/// <param name="FineSize">How wide those grains are, in m.</param>
/// <param name="Grain">How heavy a grain is, in kg/m3.</param>
/// <param name="Rough">How high above the ground the wind stops, in m.</param>
/// <param name="Starts">How fast the wind has to rub over it before grains come loose, in m/s. The wind itself is then 10 to 30 times as fast.</param>
/// <param name="Gives">How much dust goes up for each kg of sand that the wind drives along the ground, in 1/m.</param>
public sealed record Ground(string Name, double Fine, double Coarse, double FineSize, double CoarseSize, double Grain, double Rough, double Starts, double Gives)
{
    /// <summary>Dry, loose soil. How much lies loose and how much it gives are assumptions.</summary>
    public static readonly Ground Soil = new("soil", 0.3, 1, 20e-6, 200e-6, 2650, 0.005, 0.25, 0.1);

    /// <summary>How fast a grain falls through still air, in m/s. Its weight is as large as the drag of a small ball then (Schiller and Naumann).</summary>
    public double Falls(double wide)
    {
        const double Thin = 1.8e-5;
        double speed = 1e-3;
        for (int n = 0; n < 100; n++)
        {
            double reynolds = Gas.Still.Density * speed * wide / Thin, drag = 24 / reynolds * (1 + 0.15 * Math.Pow(reynolds, 0.687));
            speed = (speed + Math.Sqrt(4 * 9.81 * Grain * wide / (3 * drag * Gas.Still.Density))) / 2;
        }
        return speed;
    }
}
