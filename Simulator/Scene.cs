namespace NJFLab.Simulator;

/// <summary>
/// A number a run comes up with. With <paramref name="Exact"/> there's a known answer to compare with.
/// <paramref name="Settles"/> says if it has to settle when the resolution gets finer. Changes smaller than
/// <paramref name="Enough"/> (a part of the number) count as settled.
/// </summary>
public sealed record Number(string Name, string Unit, double Value, double? Exact = null, bool Settles = true, double Enough = 5e-4);

/// <summary>Lines to draw: what the scene looks like at one moment, in meters, seen from the side.</summary>
public sealed record Picture(string Moment, IReadOnlyList<(double X, double Y)[]> Lines, Map? Map = null);

/// <summary>How much there is of something at each place, from 0 to 1, row by row from the bottom. <paramref name="Scale"/> says what that means.</summary>
public sealed record Map(int Wide, int High, float[] Values, string Scale);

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
    /// <summary>The dials to start from. Seconds are fine for a fire, and far too long for a knock.</summary>
    Dials Standard { get; }
    /// <summary>Calculates the scene. If somebody wants the frames, they're handed over one by one.</summary>
    RunResult Run(Dials dials, Action<Frame>? save = null);
}

public static class Scenes
{
    public static readonly IScene[] All = [new BeamScene(), new KnockScene(), new PullScene(), new TubeScene(), new BounceScene(), new BlastScene(), new FireballScene(), new RoomScene(), new PushScene(), new WallScene(), new PlacedScene()];

    public static IScene Find(string name) =>
        All.FirstOrDefault(s => s.Name == name)
        ?? throw new ArgumentException($"There's no scene called '{name}'. There is: {string.Join(", ", All.Select(s => s.Name))}");

    /// <summary>Dials that somebody set, and that this scene does nothing with.</summary>
    public static IEnumerable<string> Unused(IScene scene, Dials dials) => dials.Changed.Where(d => !scene.Uses.Contains(d)).Order();
}
