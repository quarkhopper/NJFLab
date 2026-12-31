namespace NJFLab.Simulator;

/// <summary>Test 1: a beam that's fixed on one side bends by P x L^3 / (3 x E x I).</summary>
public sealed class BeamScene : IScene
{
    // 40 times as long as it's high: the formula is for long beams, and leaves out that a beam shears a bit too
    const double Length = 4, Height = 0.1, FullWidth = 0.1, FullLoad = 10;
    static readonly Material Stuff = Material.Concrete;

    public string Name => "beam";
    public string What => $"A concrete beam of {Length} m long and {Height} x {FullWidth} m thick, fixed on the left, with {FullLoad} N pulling down the right end";
    public IReadOnlySet<string> Uses { get; } = new HashSet<string> { "solidSize", "slice", "seed" };

    public Dials Standard { get; } = new();

    public RunResult Run(Dials dials, Action<Frame>? save = null)
    {
        double width = dials.Slice > 0 ? Math.Min(dials.Slice, FullWidth) : FullWidth;
        double load = FullLoad * width / FullWidth; // a slice carries its own part of the load

        var mesh = TetMesh.Block(new(Length, Height, width), dials.SolidSize, dials.Seed);
        var solid = new ElasticSolid(mesh, Stuff);
        var held = mesh.Points.Select(p => p.X == 0).ToArray();
        var forces = EndLoad(mesh, load);
        var (moved, rounds) = solid.Rest(forces, held);

        // The bend is the average over the end, where each part counts for as much as it's pulled
        double bend = ElasticSolid.Dot(forces, moved) / load;
        double inSolid = solid.Forces(moved, new double[solid.Size]);
        double bending = width * Height * Height * Height / 12;
        double exact = load * Length * Length * Length / (3 * Stuff.Stiffness * bending);
        double shearing = load * Length / (5.0 / 6 * Stuff.Shear * width * Height);

        return new(
            [
                new("Bend of the end", "mm", bend * 1000, exact * 1000),
                new("Tetrahedra", "", mesh.Count, Settles: false),
                new("Rounds to come to rest", "", rounds, Settles: false),
            ],
            0.5 * load * bend, [("Bent into the beam", inSolid)],
            [SideView(mesh, moved)],
            [
                $"The formula leaves out shear. That adds about {Dials.Text(100 * shearing / exact)}% here, so the last few hundredths of a percent aren't a mistake of the simulation.",
                "The beam is at rest, so there's no time in this scene and only one moment to show.",
            ]);
    }

    /// <summary>Spreads the load evenly over the end. For these elements that's a third of each triangle on each middle point.</summary>
    static double[] EndLoad(TetMesh mesh, double load)
    {
        var forces = new double[mesh.Points.Length * 3];
        double area = 0;
        for (int t = 0; t < mesh.Count; t++)
            for (int away = 0; away < 4; away++)
            {
                var corners = Enumerable.Range(0, 4).Where(c => c != away).ToArray();
                if (corners.Any(c => mesh.Points[mesh.Tets[t * 10 + c]].X != Length)) continue;
                Vec3 a = mesh.Points[mesh.Tets[t * 10 + corners[0]]];
                Vec3 cross = Vec3.Cross(mesh.Points[mesh.Tets[t * 10 + corners[1]]] - a, mesh.Points[mesh.Tets[t * 10 + corners[2]]] - a);
                double triangle = Math.Sqrt(Vec3.Dot(cross, cross)) / 2;
                area += triangle;
                for (int m = 0; m < 6; m++)
                    if (TetMesh.Edges[m].A != away && TetMesh.Edges[m].B != away)
                        forces[mesh.Tets[t * 10 + 4 + m] * 3 + 1] -= triangle / 3;
            }
        for (int i = 0; i < forces.Length; i++) forces[i] *= load / area;
        return forces;
    }

    /// <summary>The edges of the tetrahedra on the front, with the bend made larger so it can be seen.</summary>
    static Picture SideView(TetMesh mesh, double[] moved)
    {
        double most = moved.Max(Math.Abs), larger = 0.5 / most;
        var lines = new List<(double, double)[]>();
        var seen = new HashSet<int>();
        for (int t = 0; t < mesh.Count; t++)
            for (int m = 0; m < 6; m++)
            {
                int a = mesh.Tets[t * 10 + TetMesh.Edges[m].A], b = mesh.Tets[t * 10 + TetMesh.Edges[m].B], middle = mesh.Tets[t * 10 + 4 + m];
                if (mesh.Points[a].Z == 0 && mesh.Points[b].Z == 0 && seen.Add(middle)) lines.Add([At(a), At(middle), At(b)]);
            }
        return new($"At rest, bend drawn {larger:0} times larger", lines);

        (double, double) At(int p) => (mesh.Points[p].X + larger * moved[p * 3], mesh.Points[p].Y + larger * moved[p * 3 + 1]);
    }
}
