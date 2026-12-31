namespace NJFLab.Simulator;

/// <summary>
/// A number a run comes up with. With <paramref name="Exact"/> there's a known answer to compare with.
/// <paramref name="Settles"/> says if it has to settle when the resolution gets finer.
/// </summary>
public sealed record Number(string Name, string Unit, double Value, double? Exact = null, bool Settles = true);

/// <summary>Lines to draw: what the scene looks like at one moment, in meters, seen from the side.</summary>
public sealed record Picture(string Moment, IReadOnlyList<(double X, double Y)[]> Lines);

public sealed record RunResult(
    IReadOnlyList<Number> Numbers,
    double EnergyIn, IReadOnlyList<(string Where, double Joule)> EnergyOut,
    IReadOnlyList<Picture> Pictures,
    IReadOnlyList<string> Notes);

public interface IScene
{
    string Name { get; }
    string What { get; }
    /// <summary>The dials that do something here. The others are reported, and not silently ignored.</summary>
    IReadOnlySet<string> Uses { get; }
    RunResult Run(Dials dials);
}

public static class Scenes
{
    public static readonly IScene[] All = [new BeamScene()];

    public static IScene Find(string name) =>
        All.FirstOrDefault(s => s.Name == name)
        ?? throw new ArgumentException($"There's no scene called '{name}'. There is: {string.Join(", ", All.Select(s => s.Name))}");

    /// <summary>Dials that somebody set, and that this scene does nothing with.</summary>
    public static IEnumerable<string> Unused(IScene scene, Dials dials) => dials.Changed.Where(d => !scene.Uses.Contains(d)).Order();
}
