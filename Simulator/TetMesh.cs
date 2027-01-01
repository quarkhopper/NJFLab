namespace NJFLab.Simulator;

public readonly record struct Vec3(double X, double Y, double Z)
{
    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3 Cross(Vec3 a, Vec3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    public static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
}

/// <summary>
/// Tetrahedra with 10 points: 4 corners and the middle of each of the 6 edges. With only
/// the corners an element can't bend, and a beam made of those is far too stiff.
/// </summary>
public sealed class TetMesh
{
    /// <summary>Which two corners each middle point (4 to 9) is between.</summary>
    public static readonly (int A, int B)[] Edges = [(0, 1), (0, 2), (0, 3), (1, 2), (1, 3), (2, 3)];

    public required Vec3[] Points { get; init; }
    /// <summary>10 for each tetrahedron: the corners first, then the middles in the order of <see cref="Edges"/>.</summary>
    public required int[] Tets { get; init; }
    public int Count => Tets.Length / 10;

    public double Volume(int tet)
    {
        int o = tet * 10;
        Vec3 a = Points[Tets[o]];
        return Vec3.Dot(Points[Tets[o + 1]] - a, Vec3.Cross(Points[Tets[o + 2]] - a, Points[Tets[o + 3]] - a)) / 6;
    }

    /// <summary>
    /// A block that starts at <paramref name="at"/>, in irregular tetrahedra of about
    /// <paramref name="elementSize"/>. Points on the outside only slide along it, so the shape stays exact.
    /// With <paramref name="lean"/>, everything inside leans over: that much in x for each meter in y, halfway along.
    /// </summary>
    public static TetMesh Block(Vec3 size, double elementSize, int seed, double lean = 0, Vec3 at = default)
    {
        const double irregular = 0.2; // how far points move, as part of the distance between them
        int nx = Cells(size.X), ny = Cells(size.Y), nz = Cells(size.Z);
        var random = new Random(seed);
        var points = new List<Vec3>();
        for (int k = 0; k <= nz; k++)
            for (int j = 0; j <= ny; j++)
                for (int i = 0; i <= nx; i++)
                {
                    double x = Place(i, nx, size.X), y = Place(j, ny, size.Y), z = Place(k, nz, size.Z);
                    points.Add(new(i == 0 || i == nx ? x : x + lean * (y - size.Y / 2) * Math.Sin(Math.PI * x / size.X), y, z));
                }

        // Each box is cut into the 6 tetrahedra around its diagonal: one for each order of going along x, y and z
        int[] step = [1, nx + 1, (nx + 1) * (ny + 1)];
        int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        var middles = new Dictionary<(int, int), int>();
        var tets = new List<int>(nx * ny * nz * 60);
        var c = new int[4];
        for (int k = 0; k < nz; k++)
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                    foreach (var order in orders)
                    {
                        c[0] = i + j * step[1] + k * step[2];
                        for (int n = 0; n < 3; n++) c[n + 1] = c[n] + step[order[n]];
                        Vec3 a = points[c[0]];
                        double volume = Vec3.Dot(points[c[1]] - a, Vec3.Cross(points[c[2]] - a, points[c[3]] - a));
                        if (volume < 0) (c[2], c[3]) = (c[3], c[2]);
                        tets.AddRange(c);
                        foreach (var (from, to) in Edges) tets.Add(Middle(c[from], c[to]));
                    }

        var mesh = new TetMesh { Points = [.. points.Select(p => p + at)], Tets = [.. tets] };
        double smallest = size.X * size.Y * size.Z / mesh.Count * 0.01;
        for (int t = 0; t < mesh.Count; t++)
            if (mesh.Volume(t) < smallest) throw new InvalidOperationException($"Tetrahedron {t} is flat");
        return mesh;

        int Cells(double length) => Math.Max(1, (int)Math.Round(length / elementSize));

        double Place(int n, int cells, double length)
        {
            if (n == 0) return 0;
            if (n == cells) return length;
            return length / cells * (n + irregular * (2 * random.NextDouble() - 1));
        }

        int Middle(int a, int b)
        {
            var key = a < b ? (a, b) : (b, a);
            if (middles.TryGetValue(key, out int found)) return found;
            points.Add((points[a] + points[b]) * 0.5);
            return middles[key] = points.Count - 1;
        }
    }
}
