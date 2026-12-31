using NJFLab.Simulator;

namespace NJFLab.Tests;

public class BeamTests
{
    static readonly IScene Beam = Scenes.Find("beam");
    static Number Bend(Dials dials) => Beam.Run(dials).Numbers[0];

    [Fact]
    public void Gets_closer_to_the_exact_answer_at_each_resolution()
    {
        var (climbs, _) = Ladder.Run(Beam, new Dials(), 3, _ => { });
        var climb = Assert.Single(climbs);
        Assert.All(Ladder.Judge(climb), v => Assert.True(v.Good, v.Text));
        var finest = climb.Values("Bend of the end")[^1];
        Assert.InRange(finest.Value / finest.Exact!.Value, 0.998, 1.002);
    }

    [Fact]
    public void The_same_seed_gives_exactly_the_same_run()
    {
        Assert.Equal(Bend(new Dials()).Value, Bend(new Dials()).Value);
        Assert.NotEqual(Bend(new Dials()).Value, Bend(new Dials().With("seed", 2)).Value);
    }
}

/// <summary>In a class of its own, because classes are tested at the same time.</summary>
public class SliceTests
{
    [Fact]
    public void A_slice_bends_like_the_whole_beam()
    {
        var beam = Scenes.Find("beam");
        var dials = new Dials().With("solidSize", 0.05);
        double slice = beam.Run(dials.With("slice", 0.02)).Numbers[0].Value;
        Assert.InRange(slice / beam.Run(dials).Numbers[0].Value, 0.99, 1.01);
    }
}

public class SolidTests
{
    static readonly TetMesh Block = TetMesh.Block(new(1, 0.6, 0.4), 0.2, 3);

    [Fact]
    public void Tetrahedra_fill_the_block() =>
        Assert.Equal(0.24, Enumerable.Range(0, Block.Count).Sum(Block.Volume), 12);

    [Fact]
    public void Moving_and_turning_takes_no_force()
    {
        // A small turn around z, and a move
        var (force, energy) = Hold(p => new(1e-3 - 1e-4 * p.Y, 2e-3 + 1e-4 * p.X, 3e-3));
        Assert.All(force, f => Assert.InRange(f, -0.01, 0.01)); // stretching it as much takes about 1e5 N
        Assert.InRange(energy, -1e-6, 1e-6);
    }

    [Fact]
    public void Even_stretching_has_the_exact_energy()
    {
        // Stretched along x, and not allowed to get thinner: the stress is (lambda + 2 mu) x strain
        const double strain = 1e-4;
        var (_, energy) = Hold(p => new(strain * p.X, 0, 0));
        double exact = 0.5 * (Material.Concrete.Lambda + 2 * Material.Concrete.Shear) * strain * strain * 0.24;
        Assert.Equal(1, energy / exact, 10);
    }

    static (double[] Forces, double Energy) Hold(Func<Vec3, Vec3> move)
    {
        var solid = new ElasticSolid(Block, Material.Concrete);
        var forces = new double[solid.Size];
        double energy = solid.Forces([.. Block.Points.Select(move).SelectMany(v => new[] { v.X, v.Y, v.Z })], forces);
        return (forces, energy);
    }
}

/// <summary>The scenes that move, each in a class of its own so they're tested at the same time.</summary>
public class KnockTests
{
    [Fact]
    public void Travels_at_the_speed_of_sound()
    {
        var scene = Scenes.Find("knock");
        var result = scene.Run(scene.Standard.With("solidSize", 0.025).With("slice", 0.025));
        Assert.InRange(result.Numbers[0].Value / result.Numbers[0].Exact!.Value, 0.995, 1.005);
        Assert.Equal(1, result.EnergyOut.Sum(e => e.Joule) / result.EnergyIn, 6);
    }
}

public class PullTests
{
    [Theory]
    [InlineData(0.05, 0.1), InlineData(0.05, 0.05)]
    public void Breaks_at_its_strength_with_the_right_energy(double stronger, double size) => Check(stronger, size);

    internal static void Check(double stronger, double size)
    {
        var scene = new PullScene(stronger);
        var result = scene.Run(scene.Standard.With("solidSize", size).With("slice", 0.05).With("duration", 0.01));
        var by = result.Numbers.ToDictionary(n => n.Name);
        Assert.InRange(by["Strength"].Value, 2.95, 3.1);
        Assert.InRange(by["Energy of the crack"].Value, 95, 106);
        Assert.Equal(2, by["Pieces"].Value);
        Assert.Equal(1, result.EnergyOut.Sum(e => e.Joule) / result.EnergyIn, 6);
    }
}

public class EvenPullTests
{
    /// <summary>It lets go nearly everywhere at once, and still only the one real crack may cost anything.</summary>
    [Fact]
    public void Evenly_strong_block_takes_the_same_energy() => PullTests.Check(0, 0.05);
}

public class AirTests
{
    static RunResult Run(string scene, params (string, double)[] set)
    {
        var found = Scenes.Find(scene);
        return found.Run(set.Aggregate(found.Standard, (d, s) => d.With(s.Item1, s.Item2)));
    }

    static void Close(Number n, double part) => Assert.True(Math.Abs(n.Value / n.Exact!.Value - 1) < part, $"{n.Name} is {n.Value} and should be {n.Exact}");

    static void KeepsEnergy(RunResult r) => Assert.Equal(1, r.EnergyOut.Sum(e => e.Joule) / r.EnergyIn, 9);

    [Fact]
    public void Shock_tube_is_like_the_exact_answer()
    {
        var result = Run("tube", ("airCell", 0.0025));
        Close(result.Numbers[0], 0.003);
        Close(result.Numbers[1], 0.001);
        Assert.InRange(result.Numbers[2].Value, 0, 0.2);
        KeepsEnergy(result);
    }

    [Fact]
    public void Shock_bounces_off_a_wall()
    {
        var result = Run("bounce", ("airCell", 0.005));
        Close(result.Numbers[0], 0.005);
        Close(result.Numbers[1], 0.01);
        KeepsEnergy(result);
    }

    [Fact]
    public void Blast_is_like_the_measured_ones()
    {
        var result = Run("blast", ("airCell", 0.1), ("slice", 1));
        foreach (var n in result.Numbers.Where(n => n.Exact > 0)) Close(n, n.Unit == "ms" ? 0.05 : 0.3); // the top is cut off with cells this large
        KeepsEnergy(result);
    }

    [Fact]
    public void The_curves_are_those_of_Kingery_and_Bulmash()
    {
        // The curve they're a version of, for 1 m/kg^(1/3): U = -0.2144, and that in the polynomial of figure 4 in the paper
        double u = -0.214362789151;
        double[] c = [2.611368669, -1.69012801396, 0.00804973591951, 0.336743114941, -0.00516226351334, -0.0809228619858, -0.00478507266747, 0.00793030472242, 0.0007684469735];
        double kilopascal = Math.Pow(10, c.Reverse().Aggregate(0.0, (sum, x) => sum * u + x));
        Assert.InRange(Run("blast", ("airCell", 0.8), ("slice", 1)).Numbers[0].Exact!.Value / kilopascal, 0.99, 1.01);
    }

    /// <summary>The same in every direction, and still air stays exactly still.</summary>
    [Fact]
    public void Does_not_care_about_directions()
    {
        Edge[] walls = [Edge.Wall, Edge.Wall, Edge.Wall];
        var air = new Air(12, 12, 12, 0.1, walls, walls);
        air.Add(3, 3, 3, 1, 1e6);
        for (int i = 0; i < 6; i++) air.Advance(0.5, 1);
        for (int a = 0; a < 12; a++)
            for (int b = 0; b < 12; b++)
            {
                Assert.Equal(1, air[a, b, 5].Pressure / air[b, 5, a].Pressure, 9);
                Assert.Equal(1, air[a, b, 5].Pressure / air[5, a, b].Pressure, 9);
            }
        var calm = new Air(12, 12, 1, 0.1, walls, walls, round: true);
        for (int i = 0; i < 6; i++) calm.Advance(0.5, 1);
        Assert.Equal(Gas.Still.Pressure, calm[0, 5, 0].Pressure, 6);
        Assert.Equal(default, calm[0, 5, 0].Speed);
    }
}

public class FrameTests
{
    [Fact]
    public void Comes_back_from_a_file_the_same()
    {
        string file = Path.GetTempFileName();
        try
        {
            var frame = new Frame(0.25, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], [0, 1, 2, 3]);
            frame.Save(file);
            var back = Frame.Load(file);
            Assert.Equal(frame.Time, back.Time);
            Assert.Equal(frame.Points, back.Points);
            Assert.Equal(frame.Tets, back.Tets);
        }
        finally { File.Delete(file); }
    }
}

public class DialTests
{
    [Fact]
    public void Dials_that_do_nothing_are_reported() =>
        Assert.Equal(["airCell"], Scenes.Unused(Scenes.Find("beam"), new Dials().With("airCell", 0.2).With("solidSize", 0.2)));

    [Theory]
    [InlineData("nothing", 1), InlineData("solidSize", 0), InlineData("solidSize", -1), InlineData("stepSafety", 1.5), InlineData("seed", 1.5)]
    public void Impossible_values_are_refused(string name, double value) =>
        Assert.Throws<ArgumentException>(() => new Dials().With(name, value));
}
