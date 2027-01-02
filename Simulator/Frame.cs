namespace NJFLab.Simulator;

/// <summary>
/// The fire at one moment, in cubes of <paramref name="Cell"/> m. <paramref name="Low"/> is the corner where it starts.
/// <paramref name="Values"/> has the temperature (K) and the soot (g/m3) of each one, x first, then y, then z. 0 K is a wall.
/// <paramref name="Flow"/> has the wind in x, y and z and the speed of the small eddies (all m/s). The second pass needs those, and the picture doesn't.
/// <paramref name="Fog"/> has the drops of water in each one (g/m3), and <paramref name="Dust"/> the dust (g/m3, as if all of it was fine).
/// <paramref name="Ends"/> is where the scene ends and things can leave: the lowest x, y and z, and then the highest. It's infinite where there's a wall or a mirror.
/// </summary>
public sealed record Volume(Vec3 Low, double Cell, int Wide, int High, int Deep, Half[] Values, Half[]? Flow = null, Half[]? Fog = null, Half[]? Dust = null, float[]? Ends = null);

/// <summary>
/// One saved moment. <paramref name="Points"/> has x, y and z of each point in meters, where it is now.
/// <paramref name="Tets"/> has 4 corners for each tetrahedron. Those change when it cracks: tetrahedra
/// that let go of each other don't share points anymore.
///
/// In a file it's: "NJF2", the time (double), how many points and tetrahedra (int), then both lists
/// (float and int). Then the fire: how many cubes in x, y and z (int, all 0 without fire), the corner and the size
/// of a cube (4 floats), and the values (half). All little-endian. "NJF1" is the same without the fire, and "NJF3" has
/// the flow (half) after it. "NJF4" has the fog (half) after that, and "NJF5" always has the fog and then the dust (half).
/// After all that come the ends of the scene (6 floats), if they're known.
/// </summary>
/// <param name="Shards">How buildings are cut, with the first frame, and the shards of what split since the frame before.</param>
/// <param name="Moved">Where their pieces are now (Breaking.Moved).</param>
/// <param name="Forces">What pushes and pulls on them (Pieces.Forces).</param>
/// <param name="Burnt">How hot they are and how far they burned (Pieces.Burnt), in a file that ends with .njh.</param>
public sealed record Frame(double Time, float[] Points, int[] Tets, Volume? Fire = null, Shards? Shards = null, float[]? Moved = null, float[]? Forces = null, float[]? Burnt = null)
{
    /// <summary>Saves it, with what broke in files next to it: "shards.njs" once, a ".njs" with the new shards if something split, and a ".njp" and a ".njl" with the forces for each frame. The frame itself only gets its name
    /// once all of it is there, because somebody may be watching.</summary>
    public void SaveAll(string file)
    {
        Shards?.Save(Shards.First == 0 ? Path.Combine(Path.GetDirectoryName(file)!, "shards.njs") : Path.ChangeExtension(file, ".njs"));
        if (Moved != null) File.WriteAllBytes(Path.ChangeExtension(file, ".njp"), System.Runtime.InteropServices.MemoryMarshal.AsBytes(Moved.AsSpan()).ToArray());
        if (Forces != null) File.WriteAllBytes(Path.ChangeExtension(file, ".njl"), System.Runtime.InteropServices.MemoryMarshal.AsBytes(Forces.AsSpan()).ToArray());
        if (Burnt != null) File.WriteAllBytes(Path.ChangeExtension(file, ".njh"), System.Runtime.InteropServices.MemoryMarshal.AsBytes(Burnt.AsSpan()).ToArray());
        Save(file + ".part");
        File.Move(file + ".part", file, overwrite: true);
    }

    public void Save(string file)
    {
        using var to = new BinaryWriter(File.Create(file));
        to.Write(Fire?.Flow == null ? "NJF2"u8 : Fire.Dust != null ? "NJF5"u8 : Fire.Fog == null ? "NJF3"u8 : "NJF4"u8);
        to.Write(Time);
        to.Write(Points.Length / 3);
        to.Write(Tets.Length / 4);
        foreach (float x in Points) to.Write(x);
        foreach (int p in Tets) to.Write(p);
        var f = Fire ?? new(default, 0, 0, 0, 0, []);
        to.Write(f.Wide);
        to.Write(f.High);
        to.Write(f.Deep);
        foreach (double x in new[] { f.Low.X, f.Low.Y, f.Low.Z, f.Cell }) to.Write((float)x);
        to.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(f.Values.AsSpan()));
        if (f.Flow != null) to.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(f.Flow.AsSpan()));
        var fog = f.Fog ?? (f.Dust == null ? null : new Half[f.Dust.Length]);
        if (f.Flow != null && fog != null) to.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(fog.AsSpan()));
        if (f.Flow != null && f.Dust != null) to.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(f.Dust.AsSpan()));
        foreach (float x in f.Ends ?? []) to.Write(x);
    }

    public static Frame Load(string file)
    {
        using var from = new BinaryReader(File.OpenRead(file));
        byte[] kind = from.ReadBytes(4);
        bool old = kind.AsSpan().SequenceEqual("NJF1"u8), dusts = kind.AsSpan().SequenceEqual("NJF5"u8), fogs = dusts || kind.AsSpan().SequenceEqual("NJF4"u8), flows = fogs || kind.AsSpan().SequenceEqual("NJF3"u8);
        if (!old && !flows && !kind.AsSpan().SequenceEqual("NJF2"u8)) throw new InvalidDataException($"{file} isn't a frame of NJFLab");
        double time = from.ReadDouble();
        var points = new float[from.ReadInt32() * 3];
        var tets = new int[from.ReadInt32() * 4];
        for (int i = 0; i < points.Length; i++) points[i] = from.ReadSingle();
        for (int i = 0; i < tets.Length; i++) tets[i] = from.ReadInt32();
        if (old) return new(time, points, tets);
        int wide = from.ReadInt32(), high = from.ReadInt32(), deep = from.ReadInt32();
        Vec3 low = new(from.ReadSingle(), from.ReadSingle(), from.ReadSingle());
        double cell = from.ReadSingle();
        if (wide == 0) return new(time, points, tets);
        var values = new Half[2 * wide * high * deep];
        from.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(values.AsSpan()));
        var flow = flows ? new Half[4 * wide * high * deep] : null;
        if (flow != null) from.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(flow.AsSpan()));
        var fog = fogs ? new Half[wide * high * deep] : null;
        if (fog != null) from.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(fog.AsSpan()));
        var dust = dusts ? new Half[wide * high * deep] : null;
        if (dust != null) from.BaseStream.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(dust.AsSpan()));
        float[]? ends = null;
        if (from.BaseStream.Length - from.BaseStream.Position >= 24) { ends = new float[6]; for (int n = 0; n < 6; n++) ends[n] = from.ReadSingle(); }
        return new(time, points, tets, new(low, cell, wide, high, deep, values, flow, fog, dust, ends));
    }
}

/// <summary>Hands over a frame each time one is due.</summary>
sealed class FrameClock(Dials dials, Action<Frame>? save)
{
    int next;
    public void Tick(MovingSolid solid) => Tick(solid.Time, solid.Frame);
    public void Tick(double time, Func<Frame> make)
    {
        if (save == null || time < next / dials.FramesPerSecond) return;
        save(make());
        next = (int)Math.Floor(time * dials.FramesPerSecond) + 1;
    }
}
