namespace NJFLab.Simulator;

/// <summary>
/// One saved moment. <paramref name="Points"/> has x, y and z of each point in meters, where it is now.
/// <paramref name="Tets"/> has 4 corners for each tetrahedron. Those change when it cracks: tetrahedra
/// that let go of each other don't share points anymore.
///
/// In a file it's: "NJF1", the time (double), how many points and tetrahedra (int), then both lists
/// (float and int). All little-endian.
/// </summary>
public sealed record Frame(double Time, float[] Points, int[] Tets)
{
    public void Save(string file)
    {
        using var to = new BinaryWriter(File.Create(file));
        to.Write("NJF1"u8);
        to.Write(Time);
        to.Write(Points.Length / 3);
        to.Write(Tets.Length / 4);
        foreach (float x in Points) to.Write(x);
        foreach (int p in Tets) to.Write(p);
    }

    public static Frame Load(string file)
    {
        using var from = new BinaryReader(File.OpenRead(file));
        if (!from.ReadBytes(4).AsSpan().SequenceEqual("NJF1"u8)) throw new InvalidDataException($"{file} isn't a frame of NJFLab");
        double time = from.ReadDouble();
        var points = new float[from.ReadInt32() * 3];
        var tets = new int[from.ReadInt32() * 4];
        for (int i = 0; i < points.Length; i++) points[i] = from.ReadSingle();
        for (int i = 0; i < tets.Length; i++) tets[i] = from.ReadInt32();
        return new(time, points, tets);
    }
}

/// <summary>Hands over a frame each time one is due.</summary>
sealed class FrameClock(Dials dials, Action<Frame>? save)
{
    int next;
    public void Tick(MovingSolid solid)
    {
        if (save == null || solid.Time < next / dials.FramesPerSecond) return;
        save(solid.Frame());
        next = (int)Math.Floor(solid.Time * dials.FramesPerSecond) + 1;
    }
}
